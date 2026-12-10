using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Functions;
using Calc.Core.Lexing;
using Calc.Core.Numerics;
using Calc.Core.Parsing;
using Calc.Core.Plotting;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Evaluation;

/// <summary>
/// Walks an expression tree and computes its <see cref="CalcValue"/>. Integer
/// operands stay integer-typed for <c>+ - *</c> (falling back to a decimal scalar
/// on overflow); division always yields a <see cref="ScalarValue"/>. Relational
/// operators (<c>== != &lt; &lt;= &gt; &gt;=</c>) always yield a
/// <see cref="BooleanValue"/>.
/// </summary>
public sealed class Evaluator
{
    // Accumulated warnings for the current EvaluateProgramWithWarnings call.
    // Reset at the start of each top-level program evaluation; nested body
    // evaluations share the same collector so nested shadows are captured too.
    private readonly ImmutableArray<CalcWarning>.Builder _warnings =
        ImmutableArray.CreateBuilder<CalcWarning>();

    // P5-011: Spec §17 soft performance thresholds — advisory warnings emitted to stderr
    // without affecting exit codes. Three thresholds: collection size, file size, recursion depth.

    /// <summary>Spec §17: collections over this size get an advisory performance note (P5-011).
    /// Distinct from the 1,000,000-element hard limit enforced in construction built-ins / EvalRange.</summary>
    private const int PerfCollectionThreshold = 10_000;

    /// <summary>Spec §17: user-function call chains over this depth get a single advisory warning (P5-011).</summary>
    private const int PerfRecursionThreshold = 500;

    /// <summary>Spec §17 hard cap on user-function call depth. Exceeding it raises
    /// <see cref="ErrorKind.RecursionLimit"/> rather than letting the .NET call stack
    /// overflow with an uncatchable StackOverflowException (P5-012).</summary>
    private const int MaxRecursionDepth = 1000;

    /// <summary>Dedup set for performance warnings, scoped to one top-level evaluation
    /// (cleared alongside _warnings). Same message text → emitted once per program run.</summary>
    private readonly HashSet<string> _seenPerfWarnings = new(StringComparer.Ordinal);

    /// <summary>Current depth of nested user-function calls in the active top-level evaluation.
    /// Reset to 0 at the start of each EvaluateProgramWithWarnings call.</summary>
    private int _callDepth;

    /// <summary>Whether the stack-depth advisory has already been emitted in this top-level evaluation.
    /// Reset to false at the start of each EvaluateProgramWithWarnings call.</summary>
    private bool _stackWarned;

    /// <summary>Active deterministic PRNG state for the current evaluation, synchronized
    /// from/to <see cref="Environment.RngState"/> so <c>:undo</c> and error rollbacks are automatic.</summary>
    private PrngState _rngState = PrngState.Default;

    // Shared unit registry: the parser registers user-defined units into the SAME
    // instance during parsing, so the evaluator's dimension assembly resolves them.
    // The parameterless constructor creates a fresh registry (built-ins only);
    // the overload accepts a caller-owned registry that carries user-defined units.
    private readonly UnitRegistry _units;

    // Optional import resolver: called by LoadStatement handling to cross the Core/IO
    // boundary without a direct dependency. Null when load is not available (the
    // one-shot Interpreter path). See Session.SetImportResolver.
    private readonly Func<string, ImportResult>? _importResolver;

    // Optional merge-back function: called after the resolver to fold imported bindings
    // into the Session's per-file provenance map and return the updated environment.
    // Takes (currentEnv, canonicalPath, bindings) and returns the environment after
    // applying unbinds (old file bindings removed) and binds (new columns added).
    // Returning the environment keeps the functional env→next snapshot discipline intact
    // and eliminates the dual-write that previously allowed stale bindings to survive
    // a second load of the same file. The Session wires this together with the import
    // resolver via SetImportResolver / WithImportResolver.
    private readonly Func<Environment, string, ImmutableArray<(string Name, CalcValue Value)>, Environment>? _mergeAction;

    // Optional cancellation token: checked at the top of Evaluate (the hot-path chokepoint)
    // and throttled inside EvalRange so that long-running reductions and large range
    // materialisations can be interrupted by --timeout or SIGINT. On the default (no
    // --timeout) path, CancellationToken.None means the single IsCancellationRequested
    // field read is effectively free.
    private readonly CancellationToken _cancellation;

    // The angle mode for trig functions. Defaults to Radians (no conversion).
    // Updated per-call when the Session's CalcSettings change.
    private readonly AngleMode _angleMode;

    // Complex-number promotion toggle (spec §12). Default true (baseline behavior).
    // When false, operations that would promote a real to complex (e.g. sqrt(-1)) raise
    // Error[domain] instead. Set via --complex off or :complex off.
    private readonly bool _complex = true;

    // Strict-mode toggle (spec §12 §1556): no implicit complex promotion, dimensionless/angle
    // trig input, incompatible-unit comparison errors, underflow warnings. Default false.
    // Set via --strict or :strict on.
    private readonly bool _strict;

    // Unit-system toggle (spec section 3). Syntax is still parsed when false, but unit
    // attachment/conversion seams discard metadata so arithmetic is dimensionless.
    private readonly bool _unitsEnabled;

    // Alternate real-number engine (spec section 3). The parser, units, errors, and
    // value hierarchy stay shared; only real arithmetic and rendering use binary64.
    private readonly bool _useFloat64;

    // Optional SVG file writer callback wired by Calc.IO / Calc.Cli / Calc.Repl via
    // Session.SetSvgWriter so `saveSvg path plot` can persist files without violating
    // Calc.Core's zero-I/O boundary.
    private readonly Action<string, string>? _svgWriter;

    /// <summary>Creates an evaluator with its own fresh unit registry (built-ins only).</summary>
    public Evaluator() : this(new UnitRegistry()) { }

    /// <summary>Creates an evaluator over a shared unit registry (carries user units).</summary>
    /// <param name="units">The registry shared with the parser for this pipeline.</param>
    public Evaluator(UnitRegistry units) : this(units, null, null) { }

    /// <summary>
    /// Creates an evaluator over a shared unit registry with an optional import resolver.
    /// </summary>
    /// <param name="units">The registry shared with the parser for this pipeline.</param>
    /// <param name="importResolver">
    /// Delegate to resolve a <c>load</c> path into an <see cref="ImportResult"/>, or
    /// <see langword="null"/> when the load statement is unavailable (e.g. the one-shot
    /// <c>-e</c>/<c>stdin</c> path).
    /// </param>
    /// <param name="mergeAction">
    /// Function to merge imported bindings into the session's per-file provenance map
    /// and return the updated <see cref="Environment"/>. Receives the current environment,
    /// canonical path, and bindings; applies unbinds for any prior load of the same path
    /// and binds the fresh columns. Must be non-null when <paramref name="importResolver"/>
    /// is non-null.
    /// </param>
    /// <param name="cancellation">
    /// Token used to interrupt long-running evaluations (e.g. <c>--timeout</c> or SIGINT).
    /// Defaults to <see cref="CancellationToken.None"/> (no limit).
    /// </param>
    /// <param name="angleMode">
    /// The angle interpretation mode for trig functions (default <see cref="AngleMode.Radians"/>).
    /// </param>
    /// <param name="complex">
    /// Whether complex-number promotion is enabled (default <see langword="true"/>).
    /// When <see langword="false"/>, operations that would promote a real to complex
    /// (e.g. <c>sqrt(-1)</c>) raise <see cref="ErrorKind.Domain"/> instead.
    /// </param>
    /// <param name="strict">
    /// Whether strict mode is enabled (default <see langword="false"/>). In strict mode:
    /// no implicit complex promotion; exp/log/trig require dimensionless (or angle) input;
    /// underflow to zero emits a <see cref="CalcWarning"/>.
    /// </param>
    /// <param name="unitsEnabled">
    /// Whether unit attachments and conversions retain dimensional metadata.
    /// </param>
    public Evaluator(
        UnitRegistry units,
        Func<string, ImportResult>? importResolver,
        Func<Environment, string, ImmutableArray<(string Name, CalcValue Value)>, Environment>? mergeAction,
        CancellationToken cancellation = default,
        AngleMode angleMode = AngleMode.Radians,
        bool complex = true,
        bool strict = false,
        bool unitsEnabled = true,
        bool useFloat64 = false,
        Action<string, string>? svgWriter = null)
    {
        _units = units;
        _importResolver = importResolver;
        _mergeAction = mergeAction;
        _cancellation = cancellation;
        _angleMode = angleMode;
        _complex = complex;
        _strict = strict;
        _unitsEnabled = unitsEnabled;
        _useFloat64 = useFloat64;
        _svgWriter = svgWriter;
    }

    /// <summary>
    /// Returns a new <see cref="Evaluator"/> identical to this one but with the given
    /// import resolver and merge-back action wired in. Used by
    /// <see cref="Session.SetImportResolver"/> to update the session's evaluator without
    /// replacing the shared unit registry.
    /// </summary>
    /// <param name="resolver">The import resolver delegate.</param>
    /// <param name="mergeAction">The merge-back function (takes env + path + bindings, returns updated env).</param>
    /// <returns>A new evaluator with the resolver configured.</returns>
    internal Evaluator WithImportResolver(
        Func<string, ImportResult> resolver,
        Func<Environment, string, ImmutableArray<(string Name, CalcValue Value)>, Environment> mergeAction) =>
        new(_units, resolver, mergeAction, _cancellation, _angleMode, _complex, _strict, _unitsEnabled, _useFloat64, _svgWriter);

    /// <summary>
    /// Returns a copy of this evaluator with the given SVG writer callback wired in,
    /// preserving all other evaluator state.
    /// </summary>
    /// <param name="writer">Callback receiving <c>(path, svgContent)</c>, or <see langword="null"/>.</param>
    /// <returns>A new evaluator with the SVG writer configured.</returns>
    internal Evaluator WithSvgWriter(Action<string, string>? writer) =>
        new(_units, _importResolver, _mergeAction, _cancellation, _angleMode, _complex, _strict, _unitsEnabled, _useFloat64, writer);

    /// <summary>
    /// Returns a copy of this evaluator bound to <paramref name="cancellation"/>,
    /// preserving the unit registry, import resolver, and angle mode.
    /// </summary>
    /// <param name="cancellation">The cancellation token to bind.</param>
    /// <returns>A new evaluator with the token configured.</returns>
    internal Evaluator WithCancellation(CancellationToken cancellation) =>
        new(_units, _importResolver, _mergeAction, cancellation, _angleMode, _complex, _strict, _unitsEnabled, _useFloat64, _svgWriter);

    /// <summary>
    /// Returns a copy of this evaluator with the given angle mode, preserving all other fields.
    /// Used by <see cref="Session"/> to thread `:angle` settings into evaluation.
    /// </summary>
    /// <param name="mode">The angle mode to apply to trig functions.</param>
    /// <returns>A new evaluator with the angle mode configured.</returns>
    internal Evaluator WithAngleMode(AngleMode mode) =>
        new(_units, _importResolver, _mergeAction, _cancellation, mode, _complex, _strict, _unitsEnabled, _useFloat64, _svgWriter);

    /// <summary>
    /// Returns a copy of this evaluator with the given complex-promotion and strict-mode
    /// toggles, preserving all other fields. Used by <see cref="Session"/> to thread
    /// <c>--complex</c>/<c>--strict</c> (and the <c>:complex</c>/<c>:strict</c> REPL
    /// settings) into evaluation.
    /// </summary>
    /// <param name="complex">
    /// Whether complex-number promotion is enabled. <see langword="false"/> causes
    /// operations that would implicitly promote a real to complex to raise
    /// <see cref="Errors.ErrorKind.Domain"/> instead.
    /// </param>
    /// <param name="strict">
    /// Whether strict mode is enabled. In strict mode: no implicit complex promotion;
    /// exp/log/trig require dimensionless (or angle-unit) input; underflow to zero emits
    /// a <see cref="Errors.CalcWarning"/>.
    /// </param>
    /// <returns>A new evaluator with the complex and strict toggles configured.</returns>
    internal Evaluator WithComplexStrict(bool complex, bool strict) =>
        new(_units, _importResolver, _mergeAction, _cancellation, _angleMode, complex, strict, _unitsEnabled, _useFloat64, _svgWriter);

    /// <summary>
    /// Returns a copy with unit evaluation enabled or disabled while preserving all
    /// other evaluator state.
    /// </summary>
    /// <param name="enabled">Whether attachments and conversions carry unit metadata.</param>
    /// <returns>A new evaluator with the unit-system toggle configured.</returns>
    internal Evaluator WithUnitsEnabled(bool enabled) =>
        new(_units, _importResolver, _mergeAction, _cancellation, _angleMode, _complex, _strict, enabled, _useFloat64, _svgWriter);

    /// <summary>
    /// Returns a copy using the selected real-number engine while preserving all
    /// parser/evaluator state.
    /// </summary>
    /// <param name="enabled">Whether to use IEEE-754 binary64 arithmetic.</param>
    /// <returns>A new evaluator with the numeric engine configured.</returns>
    internal Evaluator WithFloat64(bool enabled) =>
        new(_units, _importResolver, _mergeAction, _cancellation, _angleMode, _complex, _strict, _unitsEnabled, enabled, _svgWriter);

    /// <summary>
    /// Evaluates every statement in <paramref name="program"/> starting from
    /// <paramref name="env"/>, returning one value per non-binding statement, the
    /// final environment, and any warnings collected during evaluation.
    /// </summary>
    /// <param name="program">The parsed program.</param>
    /// <param name="env">The starting environment (bindings visible to this program).</param>
    /// <returns>
    /// The values of non-binding statements, the resulting environment, and any
    /// <see cref="CalcWarning"/> instances collected during evaluation.
    /// </returns>
    public (ImmutableArray<CalcValue> Values, Environment Environment, ImmutableArray<CalcWarning> Warnings)
        EvaluateProgramWithWarnings(Ast.Program program, Environment env)
    {
        _warnings.Clear();
        _seenPerfWarnings.Clear();
        _callDepth = 0;
        _stackWarned = false;
        _rngState = env.RngState;
        var results = ImmutableArray.CreateBuilder<CalcValue>(program.Statements.Length);
        foreach (var statement in program.Statements)
        {
            var value = EvaluateStatement(statement, ref env);
            if (value is not null)
            {
                results.Add(value);
            }
        }

        return (results.ToImmutable(), env, _warnings.ToImmutable());
    }

    /// <summary>
    /// Evaluates every statement in <paramref name="program"/> starting from
    /// <paramref name="env"/>, returning one value per non-binding statement and the
    /// final environment (so a caller can carry <c>let</c> bindings and <c>ans</c>
    /// into the next program — the REPL session seam). Warnings are discarded.
    /// </summary>
    /// <param name="program">The parsed program.</param>
    /// <param name="env">The starting environment (bindings visible to this program).</param>
    /// <returns>The values of non-binding statements and the resulting environment.</returns>
    public (ImmutableArray<CalcValue> Values, Environment Environment) EvaluateProgram(
        Ast.Program program, Environment env)
    {
        var (values, next, _) = EvaluateProgramWithWarnings(program, env);
        return (values, next);
    }

    /// <summary>
    /// Evaluates every statement in a program, in order, and returns one value per
    /// evaluable statement. <c>let</c> bindings are silent — they advance the
    /// environment but produce no output. An empty program yields an empty result.
    /// Uses an empty starting environment; the final environment is discarded.
    /// Used by the one-shot <see cref="Interpreter"/> path. Warnings are discarded.
    /// </summary>
    /// <param name="program">The parsed program.</param>
    /// <returns>The value of each non-binding statement, in source order.</returns>
    public ImmutableArray<CalcValue> EvaluateProgram(Ast.Program program) =>
        EvaluateProgram(program, Environment.Empty).Values;

    /// <summary>
    /// Evaluates every statement in <paramref name="program"/> starting from an empty
    /// environment, yielding one item per statement in source order. Each item carries
    /// the statement node, the value it produced (null for bindings and unit definitions),
    /// and the binding name if the statement was a <c>let</c> or function definition.
    /// Warnings are collected into <see cref="Warnings"/> after the iteration completes.
    /// Used by <see cref="Interpreter.TryRunJson"/> to pair values with their source text
    /// while preserving per-statement metadata (name-vs-expr, ordering).
    /// </summary>
    /// <param name="program">The parsed program.</param>
    /// <returns>Sequence of (node, value-or-null, binding-name-or-null) in source order.</returns>
    internal IEnumerable<(Ast.Expr Node, CalcValue? Value, string? BindingName)>
        EvaluateProgramItems(Ast.Program program)
    {
        _warnings.Clear();
        _seenPerfWarnings.Clear();
        _callDepth = 0;
        _stackWarned = false;
        var env = Environment.Empty;
        _rngState = env.RngState;
        foreach (var statement in program.Statements)
        {
            string? bindingName = null;
            CalcValue? bindingValue = null;

            if (statement is UnitDefinition unitDef)
            {
                RegisterUserUnit(unitDef);
                yield return (statement, null, null);
                continue;
            }

            if (statement is FunctionDefinition funcDef)
            {
                var guardedName = GuardName(funcDef.Name, funcDef.Span);
                WarnIfShadowsBuiltin(guardedName);
                var function = new Types.FunctionValue(funcDef.Name, funcDef.Parameters, funcDef.Body, env);
                env = env.Bind(guardedName, function);
                bindingName = guardedName;
                bindingValue = function;
                yield return (statement, bindingValue, bindingName);
                continue;
            }

            if (statement is LetBinding binding)
            {
                var guardedName = GuardName(binding.Name, binding.Span);
                WarnIfShadowsBuiltin(guardedName);
                var value = Evaluate(binding.Value, env);
                env = env.WithRngState(_rngState).Bind(guardedName, value);
                bindingName = guardedName;
                bindingValue = value;
                yield return (statement, bindingValue, bindingName);
                continue;
            }

            if (statement is LoadStatement loadStmt)
            {
                EvaluateLoad(loadStmt, ref env);
                yield return (statement, null, null);
                continue;
            }

            // Bare expression: evaluate, update ans, yield.
            var result = Evaluate(statement, env);
            env = env.WithRngState(_rngState).Bind(AnsName, result);
            yield return (statement, result, null);
        }
    }

    /// <summary>
    /// Evaluates every statement in <paramref name="program"/> starting from
    /// <paramref name="env"/>, yielding one item per statement in source order and
    /// tracking the resulting environment through <paramref name="finalEnv"/>. Used by
    /// <see cref="Session.EvaluateJson"/> so that imported bindings are in scope and
    /// new bindings can be committed after success.
    /// </summary>
    /// <param name="program">The parsed program.</param>
    /// <param name="env">The starting environment (imported bindings / session state).</param>
    /// <param name="finalEnv">Receives the environment after all statements run.</param>
    /// <returns>Sequence of (node, value-or-null, binding-name-or-null) in source order.</returns>
    internal IEnumerable<(Ast.Expr Node, CalcValue? Value, string? BindingName)>
        EvaluateProgramItems(Ast.Program program, Environment env, out Environment finalEnv)
    {
        // Enumerate and materialise into an array so we know finalEnv before returning.
        // This is a session-level path (called once per EvaluateJson, not in a hot loop),
        // so the extra allocation is not a performance concern.
        _warnings.Clear();
        _seenPerfWarnings.Clear();
        _callDepth = 0;
        _stackWarned = false;
        _rngState = env.RngState;
        var items = ImmutableArray.CreateBuilder<(Ast.Expr, CalcValue?, string?)>();
        foreach (var statement in program.Statements)
        {
            string? bindingName = null;
            CalcValue? bindingValue = null;

            if (statement is UnitDefinition unitDef)
            {
                RegisterUserUnit(unitDef);
                items.Add((statement, null, null));
                continue;
            }

            if (statement is FunctionDefinition funcDef)
            {
                var guardedName = GuardName(funcDef.Name, funcDef.Span);
                WarnIfShadowsBuiltin(guardedName);
                var function = new Types.FunctionValue(funcDef.Name, funcDef.Parameters, funcDef.Body, env);
                env = env.Bind(guardedName, function);
                bindingName = guardedName;
                bindingValue = function;
                items.Add((statement, bindingValue, bindingName));
                continue;
            }

            if (statement is LetBinding binding)
            {
                var guardedName = GuardName(binding.Name, binding.Span);
                WarnIfShadowsBuiltin(guardedName);
                var value = Evaluate(binding.Value, env);
                env = env.WithRngState(_rngState).Bind(guardedName, value);
                bindingName = guardedName;
                bindingValue = value;
                items.Add((statement, bindingValue, bindingName));
                continue;
            }

            if (statement is LoadStatement loadStmt)
            {
                EvaluateLoad(loadStmt, ref env);
                items.Add((statement, null, null));
                continue;
            }

            // Bare expression: evaluate, update ans, add.
            var result = Evaluate(statement, env);
            env = env.WithRngState(_rngState).Bind(AnsName, result);
            items.Add((statement, result, null));
        }

        finalEnv = env;
        return items.ToImmutable();
    }

    /// <summary>Non-fatal warnings collected by the last <see cref="EvaluateProgramItems"/> call.</summary>
    internal ImmutableArray<CalcWarning> Warnings => _warnings.ToImmutable();

    /// <summary>The reserved last-result name. Updated by every bare expression;
    /// never bindable by the user (spec §11, §12 "ans Semantics").</summary>
    private const string AnsName = "ans";

    // Evaluates one statement. A let binding or function definition advances the env
    // reference and returns null (silent) and does NOT update `ans`; any other (bare)
    // expression returns its value and is recorded as the new `ans` (spec §12).
    private CalcValue? EvaluateStatement(Expr statement, ref Environment env)
    {
        // A `unit` definition is silent (no value, no `ans` update) and advances the
        // shared unit registry, not the value environment. Registration here is
        // idempotent when the registry is shared with the parser, and is the sole
        // registration when an Evaluator owns its registry (standalone unit tests or
        // the one-shot Interpreter path where both parser and evaluator share a registry).
        if (statement is UnitDefinition unitDef)
        {
            RegisterUserUnit(unitDef);
            return null;
        }

        if (statement is FunctionDefinition def)
        {
            // Closure captures the environment *before* this name is bound, so the
            // function cannot see itself → recursion raises Undefined (spec §12).
            var guardedName = GuardName(def.Name, def.Span);
            WarnIfShadowsBuiltin(guardedName);
            var function = new Types.FunctionValue(def.Name, def.Parameters, def.Body, env);
            env = env.Bind(guardedName, function);
            return null;
        }

        if (statement is LetBinding binding)
        {
            // RHS is evaluated in the environment BEFORE the new binding is added,
            // so `let x = x + 1` sees the prior x (spec/task behaviour). `let` does
            // not touch `ans`.
            var guardedName = GuardName(binding.Name, binding.Span);
            WarnIfShadowsBuiltin(guardedName);
            var value = Evaluate(binding.Value, env);
            env = env.WithRngState(_rngState).Bind(guardedName, value);
            return null;
        }

        if (statement is LoadStatement loadStmt)
        {
            // Silent — like LetBinding: advances the scope (via the merge callback)
            // but returns no value and does not touch `ans`.
            EvaluateLoad(loadStmt, ref env);
            return null;
        }

        // A bare expression both yields a value AND becomes the new `ans`, sourced
        // from the environment via normal identifier lookup on subsequent statements.
        var result = Evaluate(statement, env);
        env = env.WithRngState(_rngState).Bind(AnsName, result);
        return result;
    }

    // Evaluate a `load "PATH"` statement. Calls the import resolver (if wired) to
    // fetch bindings from Calc.IO without creating a direct dependency. The merge
    // callback folds them into the session's per-file provenance map and into `env`.
    private void EvaluateLoad(LoadStatement loadStmt, ref Environment env)
    {
        if (_importResolver is null)
        {
            // The one-shot Interpreter path (e.g. -e "load \"x.csv\"") has no resolver.
            // Raise a modelled error so the feature is invisible-not-broken outside the
            // REPL/script path (spec: "load is not available in this context").
            throw new CalcError(
                ErrorKind.UnsupportedFormat,
                loadStmt.Span,
                "load is not available in this context",
                hint: "use the REPL (:load) or a .calc script to load data files");
        }

        // Resolve through the injected delegate (Calc.IO wires this). A data file
        // returns bindings; a nested .calc file returns source plus a child resolver.
        var importResult = _importResolver(loadStmt.Path);
        _warnings.AddRange(importResult.SafeWarnings);

        if (importResult.ScriptSource is { } scriptSource)
        {
            if (importResult.NestedResolver is null || _mergeAction is null)
            {
                throw new InvalidOperationException(
                    "a script ImportResult requires both a nested resolver and merge action");
            }

            try
            {
                var tokens = new Lexer(scriptSource).Tokenize();
                var program = new Parser(
                    tokens,
                    _units,
                    env.BoundNames,
                    env.CallableNames).ParseProgram();
                var nestedEvaluator = WithImportResolver(
                    importResult.NestedResolver,
                    _mergeAction);
                var (_, nestedEnvironment, nestedWarnings) =
                    nestedEvaluator.EvaluateProgramWithWarnings(program, env.WithRngState(_rngState));
                env = nestedEnvironment;
                _rngState = nestedEnvironment.RngState;
                _warnings.AddRange(nestedWarnings);
            }
            catch (CalcError error)
            {
                // Preserve a deeper nested file attribution if one is already present.
                throw error.WithFileName(importResult.CanonicalPath);
            }

            return;
        }

        // Merge-back through the function wired by Session.SetImportResolver; this
        // updates the per-file provenance map (unbinding old columns from the prior
        // load of the same file, binding fresh ones) and returns the new environment.
        // Using the returned value keeps the functional env→next snapshot discipline
        // intact: Session.Evaluate commits `_environment = next` where `next` is the
        // env returned from EvaluateProgramWithWarnings, so the Unbind calls from
        // MergeImport now survive the commit rather than being overwritten by a stale
        // `next` derived from `before` (behavior 7 fix).
        // ! justified: _mergeAction is always non-null when _importResolver is non-null
        // (they are set together in WithImportResolver and Session.SetImportResolver).
        env = _mergeAction!(env, importResult.CanonicalPath, importResult.Bindings);
    }

    /// <summary>Evaluates an expression to a runtime value.</summary>
    /// <param name="expr">The expression to evaluate.</param>
    /// <param name="env">The current environment for name resolution.</param>
    /// <returns>The computed value.</returns>
    public CalcValue Evaluate(Expr expr, Environment env)
    {
        // Cancellation chokepoint: every recursive hot path (reduce/map/filter/zipWith/
        // comprehension/user-function body, via ApplyCallable) funnels through here, so one
        // check gives per-operation granularity. On the default (no --timeout) path this is a
        // single non-volatile field read + branch — effectively free.
        _cancellation.ThrowIfCancellationRequested();
        return expr switch
        {
            // A literal may exceed decimal while remaining finite in binary64. The raw
            // lexeme is retained by the parser so the alternate engine can accept it.
            NumberLiteral { IsOverflow: true } n when _useFloat64 =>
                ParseFloat64Literal(n),
            // Out-of-decimal-range float literal (e.g. 1e308) in the default engine:
            // raise Overflow before arithmetic so the error anchors at the literal.
            NumberLiteral { IsOverflow: true } n => throw new CalcError(
                ErrorKind.Overflow,
                n.Span,
                "result exceeds representable range",
                hint: "the decimal engine caps magnitudes near 7.9e28"),
            NumberLiteral { RawText: not null } n when _useFloat64 =>
                ParseFloat64Literal(n),
            NumberLiteral { IsInteger: true } n => new IntegerValue((long)n.Value),
            // IsFloat: true for decimal-point literals (3.7) → ScalarValue that renders with
            // a decimal point. IsFloat: false for oversized integer literals (no decimal
            // point) → prints bare like a regular integer (existing path).
            NumberLiteral n when _useFloat64 =>
                CreateFloat64((double)n.Value, n.IsFloat, n.Span),
            NumberLiteral n => new ScalarValue(n.Value, IsFloat: n.IsFloat),
            ComplexLiteral c when _useFloat64 => ParseFloat64ComplexLiteral(c),
            ComplexLiteral { IsOverflow: true } c => throw new CalcError(
                ErrorKind.Overflow,
                c.Span,
                "complex literal exceeds the decimal engine's representable range",
                hint: "use --float64 for binary64 complex components"),
            ComplexLiteral c => new ComplexValue(c.Real, c.Imaginary),
            BooleanLiteral b => new BooleanValue(b.Value),
            NaNLiteral => new NaNValue(),
            StringLiteral s => new StringValue(s.Value),
            Identifier id => ResolveName(id, env),
            FunctionApplication app => EvaluateApplication(app, env),
            UnaryOp u => EvaluateUnary(u, env),
            BinaryOp b => EvaluateBinary(b, env),
            IfExpr ife => EvaluateIf(ife, env),
            UnitAttachment ua => EvaluateUnitAttachment(ua, env),
            UnitConversion uc => EvaluateUnitConversion(uc, env),
            WithUnit wu => EvaluateWithUnit(wu, env),
            VectorLiteral vec => EvalVector(vec, env),
            MatrixLiteral mat => EvalMatrix(mat, env),
            RangeLiteral range => EvalRange(range, env),
            Comprehension comp => EvalComprehension(comp, env),
            Indexing idx => EvalIndexing(idx, env),
            PipelineExpr pipe => EvaluatePipeline(pipe, env),
            RecordLiteral rec => EvalRecord(rec, env),
            FieldAccess fa => EvalFieldAccess(fa, env),
            ArrowLambda lambda => Types.FunctionValue.CreateLambda(lambda.Params, lambda.Body, env),

            // A UnitExpr reaching Evaluate directly is a programmer bug: it is an internal
            // AST node that must only appear as UnitAttachment.Unit or UnitConversion.TargetUnit
            // and must never be evaluated independently.
            UnitExpr => throw new InvalidOperationException(
                "UnitExpr is an internal AST node and must only appear as UnitAttachment.Unit; it must not be evaluated directly"),
            // A UnitDefinition reaching Evaluate directly is a programmer bug: definitions
            // flow through EvaluateStatement, never the expression path.
            UnitDefinition => throw new InvalidOperationException(
                "UnitDefinition must be evaluated via EvaluateStatement, not Evaluate"),
            // A LetBinding reaching Evaluate directly is a programmer bug: bindings flow
            // through EvaluateStatement, never the expression path.
            LetBinding => throw new InvalidOperationException(
                "LetBinding must be evaluated via EvaluateStatement, not Evaluate"),
            // A FunctionDefinition reaching Evaluate directly is a programmer bug:
            // definitions flow through EvaluateStatement, never the expression path.
            FunctionDefinition => throw new InvalidOperationException(
                "FunctionDefinition must be evaluated via EvaluateStatement, not Evaluate"),
            // A LoadStatement reaching Evaluate directly is a programmer bug: load statements
            // flow through EvaluateStatement, never the expression path.
            LoadStatement => throw new InvalidOperationException(
                "LoadStatement must be evaluated via EvaluateStatement, not Evaluate"),
            // Program is a container node, not a value-producing expression. It must
            // be evaluated via EvaluateProgram, never passed to Evaluate directly.
            Ast.Program => throw new InvalidOperationException(
                "Program node must be evaluated via EvaluateProgram, not Evaluate"),
            _ => throw new InvalidOperationException($"unhandled expression node {expr.GetType().Name}"),
        };
    }

    // Attach the resolved compound dimension to the inner value. The dimension's
    // DisplayName comes from the parsed UnitExpr so output echoes the source spelling.
    private CalcValue EvaluateUnitAttachment(UnitAttachment node, Environment env)
    {
        var value = Evaluate(node.Value, env);
        if (!_unitsEnabled)
        {
            return value with { Unit = null };
        }

        if (value is BooleanValue or StringValue or FunctionValue or RecordValue or PlotValue
            || (value is VectorValue vec && !vec.IsPackedNumeric && vec.Elements.Any(
                e => e is BooleanValue or StringValue or VectorValue or MatrixValue or FunctionValue or RecordValue or PlotValue))
            || (value is MatrixValue mat && !mat.IsPackedNumeric && mat.Elements.Any(
                e => e is BooleanValue or StringValue or VectorValue or MatrixValue or FunctionValue or RecordValue or PlotValue)))
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Unit.Span,
                $"cannot attach unit '{node.Unit.DisplayName}' to a {TypeName.Of(value)}",
                hint: "units can only be attached to numeric values or numeric collections");
        }

        if (value.Unit is { } existing)
        {
            throw new CalcError(
                ErrorKind.AlreadyHasUnit,
                node.Unit.Span,
                $"value already has unit '{existing.DisplayName}'; cannot attach '{node.Unit.DisplayName}'",
                hint: "use '=>' to convert between compatible units");
        }

        var dimension = BuildUnitDimension(node.Unit);   // never null: parser already resolved every atom
        return value with { Unit = dimension };
    }

    // Stamp a unit onto a dimensionless value WITHOUT converting its magnitude
    // (spec §1663-1671). Steps:
    //   1. Evaluate the value argument.
    //   2. Reject a value that already carries a unit → AlreadyHasUnit (spec §417-422).
    //   3. Reject a non-numeric value (boolean/string/complex/NaN/vector) → Type: a unit
    //      on a non-number is ill-typed; per-element vector units are deferred (P3+).
    //   4. Build the dimension from the UnitExpr and prefer a canonical derived-unit
    //      name (kg*m/s^2 → N) via NormalizeDisplayName, else the verbatim spelling.
    //   5. Attach with no magnitude change.
    private CalcValue EvaluateWithUnit(WithUnit node, Environment env)
    {
        var value = Evaluate(node.Value, env);
        if (!_unitsEnabled)
        {
            return value with { Unit = null };
        }

        if (value.Unit is { } existing)
        {
            throw new CalcError(
                ErrorKind.AlreadyHasUnit,
                node.Unit.Span,
                $"value already has unit '{existing.DisplayName}'; cannot attach '{node.Unit.DisplayName}'",
                hint: "withUnit stamps a unit onto a dimensionless value; this value already has one");
        }

        if (value is BooleanValue or StringValue or ComplexValue or NaNValue or RecordValue or FunctionValue or PlotValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Unit.Span,
                "withUnit can only attach a unit to a number or a vector of numbers",
                hint: "the value passed to withUnit must be dimensionless");
        }

        var dimension = BuildUnitDimension(node.Unit);
        var displayName = _units.NormalizeDisplayName(dimension) ?? dimension.DisplayName;
        var stamped = dimension with { DisplayName = displayName };

        // Shared-unit vector model: the unit lives on VectorValue.Unit; elements stay
        // bare/dimensionless. The guard above (value.Unit is { }) already catches a
        // vector whose shared Unit is already set (AlreadyHasUnit). A per-element unit
        // on any element cannot arise for CSV columns but is rejected for safety.
        if (value is VectorValue vec)
        {
            return vec with { Unit = stamped };
        }

        return value with { Unit = stamped };
    }

    // Convert a unit-bearing value to a compatible target unit (engineering §5.5, spec §6).
    // Steps:
    //   1. Evaluate the source value.
    //   2. Guard non-numeric sources (boolean, string, complex, NaN) — raise ErrorKind.Type.
    //   3. Require the source to carry a unit; a dimensionless source → UnitMismatch.
    //   4. Build the target dimension from the parsed UnitExpr.
    //   5. Require equal dimension vectors — raise UnitMismatch with
    //      "cannot convert <src-category> to <tgt-category>" otherwise.
    //   6. magnitude × (source.Scale / target.Scale); stamp the target DisplayName.
    // Offset/temperature blocking (degC/degF) is deferred to P2-008; this slice handles
    // only pure multiplicative conversions.
    private CalcValue EvaluateUnitConversion(UnitConversion node, Environment env)
    {
        var value = Evaluate(node.Value, env);
        if (!_unitsEnabled)
        {
            return value with { Unit = null };
        }

        // Guard non-numeric source types: boolean/string/complex/NaN left of '=>' is a
        // type error, not a unit-mismatch (the user's intent with e.g. `true => m` is
        // unclear, and ToDecimal would produce a programmer-bug InvalidOperationException).
        if (value is BooleanValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.TargetUnit.Span,
                "the left side of '=>' must be a number, not a boolean",
                hint: "use a numeric expression with a unit, e.g. '10 ft => m'");
        }

        if (value is StringValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.TargetUnit.Span,
                "the left side of '=>' must be a number, not a string",
                hint: "strings are display-only and cannot be converted to units");
        }

        if (value is ComplexValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.TargetUnit.Span,
                "the left side of '=>' must be a real number, not a complex number",
                hint: "unit conversion is defined for real scalars only");
        }

        if (value is NaNValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.TargetUnit.Span,
                "the left side of '=>' must be a number, not NaN",
                hint: "NaN has no unit and cannot be converted");
        }

        if (value is RecordValue or FunctionValue or PlotValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.TargetUnit.Span,
                $"the left side of '=>' must be a number, not a {TypeName.Of(value)}",
                hint: "unit conversion is defined for numeric values only");
        }

        var target = BuildUnitDimension(node.TargetUnit);

        if (value.Unit is not { } source)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                node.TargetUnit.Span,
                $"cannot convert dimensionless [1] to {UnitNaming.CategoryName(target)}",
                hint: "the left side of '=>' must carry a unit to convert");
        }

        // Engineering §5.5 step 3: '=>' is purely multiplicative and cannot apply an
        // additive offset, so a value on an ABSOLUTE temperature scale (degC/degF,
        // Offset != 0) cannot be converted with '=>'. Steer the user to the dedicated
        // offset-aware functions. deltaC/deltaF (Offset 0) are unaffected and keep
        // their '=>' path (P2-009).
        if (source.Offset != 0m)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                node.TargetUnit.Span,
                $"cannot use '=>' on an absolute temperature ({source.DisplayName})",
                hint: "use toK, toCelsius, or toFahrenheit for offset temperature conversions");
        }

        if (target.Offset != 0m)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                node.TargetUnit.Span,
                $"cannot use '=>' to convert to an absolute temperature ({target.DisplayName})",
                hint: "use toK, toCelsius, or toFahrenheit for offset temperature conversions");
        }

        if (!_units.AreDimensionsCompatible(source, target))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                node.TargetUnit.Span,
                $"cannot convert {UnitNaming.CategoryName(source)} to {UnitNaming.CategoryName(target)}",
                hint: "convert only between units of the same dimension");
        }

        // Unit-bearing vector: convert each element, pass NaN through unchanged
        // (mirrors NormalizeVectorUnits). The offset and AreDimensionsCompatible
        // guards above apply to vectors identically via the shared VectorValue.Unit.
        if (value is VectorValue vec)
        {
            var factor = source.Scale / target.Scale;
            if (vec.IsPackedInt64)
            {
                var src = vec.AsInt64Span();
                var dst = new decimal[src.Length];
                for (var i = 0; i < src.Length; i++)
                {
                    if (!vec.IsNaNAt(i))
                    {
                        dst[i] = src[i] * factor;
                    }
                }

                return VectorValue.FromDecimals(
                    System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                    isFloat: false,
                    vec.NaNBits,
                    vec.NaNCount) with
                {
                    Unit = target,
                };
            }

            if (vec.IsPackedDecimal)
            {
                var src = vec.AsDecimalSpan();
                var dst = new decimal[src.Length];
                for (var i = 0; i < src.Length; i++)
                {
                    if (!vec.IsNaNAt(i))
                    {
                        dst[i] = src[i] * factor;
                    }
                }

                return VectorValue.FromDecimals(
                    System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                    isFloat: false,
                    vec.NaNBits,
                    vec.NaNCount) with
                {
                    Unit = target,
                };
            }

            if (vec.IsPackedFloat64)
            {
                var src = vec.AsFloat64Span();
                var dst = new double[src.Length];
                var dFactor = (double)factor;
                for (var i = 0; i < src.Length; i++)
                {
                    var v = src[i];
                    if (double.IsNaN(v))
                    {
                        dst[i] = double.NaN;
                    }
                    else
                    {
                        var scaled = v * dFactor;
                        if (!double.IsFinite(scaled))
                        {
                            throw new CalcError(
                                ErrorKind.Overflow,
                                node.TargetUnit.Span,
                                "result exceeds representable range",
                                hint: "the float64 engine rejects Infinity; reduce the input magnitude");
                        }

                        dst[i] = scaled;
                    }
                }

                return VectorValue.WrapFloat64s(dst, vec.PackedIsFloat) with { Unit = target };
            }

            var converted = vec.Elements
                .Select(e => e switch
                {
                    NaNValue => e,
                    DualValue => ScaleValue(e, factor),
                    UncertainValue => ScaleValue(e, factor),
                    ScalarValue { Binary64Value: { } d } s =>
                        CreateFloat64(d * (double)factor, s.IsFloat, node.TargetUnit.Span),
                    _ => MakeDimensionlessElement(ToDecimal(e) * factor),
                })
                .ToImmutableArray();
            return vec with { Elements = converted, Unit = target };
        }

        if (value is MatrixValue mat)
        {
            var factor = source.Scale / target.Scale;
            if (mat.TryGetPackedInt64Span(out var mi64))
            {
                var dst = new decimal[mi64.Length];
                var hasNaN = mat.HasNaN;
                for (var i = 0; i < mi64.Length; i++)
                {
                    if (!hasNaN || !mat.IsNaNAt(i))
                    {
                        dst[i] = mi64[i] * factor;
                    }
                }

                return MatrixValue.FromDecimals(
                    mat.Rows,
                    mat.Cols,
                    System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                    isFloat: false,
                    mat.NaNBits,
                    mat.NaNCount) with
                {
                    Unit = target,
                };
            }

            if (mat.TryGetPackedDecimalSpan(out var mdec))
            {
                var dst = new decimal[mdec.Length];
                var hasNaN = mat.HasNaN;
                for (var i = 0; i < mdec.Length; i++)
                {
                    if (!hasNaN || !mat.IsNaNAt(i))
                    {
                        dst[i] = mdec[i] * factor;
                    }
                }

                return MatrixValue.FromDecimals(
                    mat.Rows,
                    mat.Cols,
                    System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                    isFloat: false,
                    mat.NaNBits,
                    mat.NaNCount) with
                {
                    Unit = target,
                };
            }

            if (mat.TryGetPackedFloat64Span(out var mf64))
            {
                var dst = new double[mf64.Length];
                var dFactor = (double)factor;
                for (var i = 0; i < mf64.Length; i++)
                {
                    var v = mf64[i];
                    if (double.IsNaN(v))
                    {
                        dst[i] = double.NaN;
                    }
                    else
                    {
                        var scaled = v * dFactor;
                        if (!double.IsFinite(scaled))
                        {
                            throw new CalcError(
                                ErrorKind.Overflow,
                                node.TargetUnit.Span,
                                "result exceeds representable range",
                                hint: "the float64 engine rejects Infinity; reduce the input magnitude");
                        }

                        dst[i] = scaled;
                    }
                }

                return MatrixValue.WrapFloat64s(mat.Rows, mat.Cols, dst, mat.PackedIsFloat) with { Unit = target };
            }

            var converted = mat.Elements
                .Select(e => e switch
                {
                    NaNValue => e,
                    DualValue => ScaleValue(e, factor),
                    UncertainValue => ScaleValue(e, factor),
                    ScalarValue { Binary64Value: { } d } s =>
                        CreateFloat64(d * (double)factor, s.IsFloat, node.TargetUnit.Span),
                    _ => MakeDimensionlessElement(ToDecimal(e) * factor),
                })
                .ToImmutableArray();
            return MatrixValue.FromElements(mat.Rows, mat.Cols, converted) with { Unit = target };
        }

        if (value is DualValue or UncertainValue)
        {
            var factor = source.Scale / target.Scale;
            return ScaleValue(value, factor) with { Unit = target };
        }

        if (value is ScalarValue { Binary64Value: { } binary } scalar)
        {
            return CreateFloat64(
                binary * (double)(source.Scale / target.Scale),
                scalar.IsFloat,
                node.TargetUnit.Span)
                with
            {
                Unit = target,
            };
        }

        var magnitude = ToDecimal(value) * (source.Scale / target.Scale);
        return new ScalarValue(magnitude, IsFloat: true) { Unit = target };
    }

    // Fold the factor list into one dimension vector. Each atom resolves through the
    // registry (guaranteed to succeed — the parser rejected unknown units), then is
    // raised to its absolute exponent power and combined with the sign of the factor.
    // DisplayName is taken verbatim from the UnitExpr so output echoes the source.
    private UnitDimension BuildUnitDimension(UnitExpr unitExpr)
    {
        // Special case: a single atomic factor with exponent +1 (the only shape an
        // offset temperature unit ever takes — degC, degF, K). Pow/Combine zero the
        // Offset, so for any other shape the offset is correctly dropped (an offset on
        // a compound or powered dimension is meaningless). Preserving it here is what
        // lets '20 degC' carry its 273.15 offset into '=>' blocking and the temperature
        // functions. For non-offset units (m, kg, etc.) the resolved record already has
        // Offset 0, so this is a no-op for them and preserves backward compatibility.
        if (unitExpr.Factors is [{ Exponent: 1 } only])
        {
            // ! justified: the parser already validated all unit names (same as below).
            var resolved = _units.Resolve(only.Name)!.Value;
            return resolved with { DisplayName = unitExpr.DisplayName };
        }

        UnitDimension? acc = null;
        foreach (var factor in unitExpr.Factors)
        {
            // Resolve is guaranteed to succeed: the parser rejected unknown units already.
            var base_ = _units.Resolve(factor.Name)!.Value;
            var raised = base_.Pow(Math.Abs(factor.Exponent));
            var sign = factor.Exponent < 0 ? -1 : 1;

            if (acc is null)
            {
                // First factor: if denominator, start from dimensionless (1,0,0...,Scale:1) and divide.
                acc = sign > 0
                    ? raised
                    : new UnitDimension(0, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, null).Combine(raised, -1);
            }
            else
            {
                acc = acc.Value.Combine(raised, sign);
            }
        }

        return acc!.Value with { DisplayName = unitExpr.DisplayName };
    }

    // Register a user-defined unit into the evaluator's shared registry. The parser
    // already registered it during parse (so parse-time resolution works), but when
    // an Evaluator owns its own registry (standalone tests, or when evaluating
    // statement-by-statement in Session via LoadSource), this re-registers so later
    // statements in the same EvaluateProgram call resolve the new unit. Re-registration
    // into a shared registry is idempotent (same name, same dimension).
    private void RegisterUserUnit(UnitDefinition unitDef)
    {
        // Fold the definition's UnitExpr into a single dimension, applying the
        // leading coefficient as an extra scale multiplier. Mirrors the parser's
        // ComputeUnitDefinitionDimension but uses the evaluator's (shared) registry
        // so resolution picks up any units already registered in this session.
        UnitDimension? acc = null;
        foreach (var factor in unitDef.Definition.Factors)
        {
            // ! justified: the parser already validated all names against the registry.
            var base_ = _units.Resolve(factor.Name)!.Value;
            var raised = base_.Pow(Math.Abs(factor.Exponent));
            var sign = factor.Exponent < 0 ? -1 : 1;

            if (acc is null)
            {
                acc = sign > 0
                    ? raised
                    : new UnitDimension(0, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, null).Combine(raised, -1);
            }
            else
            {
                acc = acc.Value.Combine(raised, sign);
            }
        }

        // ! justified: unitDef.Definition.Factors is non-empty (the parser requires at least one unit atom).
        var dim = acc!.Value;

        // Fold the constant-foldable coefficient expression to a real scale. Evaluated
        // against Environment.Empty so only literals + built-in constants (pi, e, tau,
        // phi, via the Constants fallback inside ResolveName) and arithmetic
        // participate — user `let` bindings are intentionally out of scope (spec §6
        // coefficients are constant; see plan P2-014 for the rationale). Division-by-zero,
        // overflow, and non-numeric-coefficient errors surface here as a CalcError
        // (exit 3), not a crash.
        var coefficient = CoerceUnitCoefficient(
            Evaluate(unitDef.Coefficient, Environment.Empty), unitDef.Coefficient.Span);

        var registered = dim with
        {
            Scale = dim.Scale * coefficient,
            DisplayName = unitDef.Name,
            Offset = 0m,
        };

        _units.RegisterUnit(unitDef.Name, registered);
    }

    // A unit coefficient must fold to a real, dimensionless scalar. A unit-bearing value
    // (e.g. a stray withUnit or unit-suffixed sub-expression), a complex value, NaN, or
    // any non-number is rejected with a Type error rather than silently producing a
    // wrong scale.
    private static decimal CoerceUnitCoefficient(CalcValue value, SourceSpan span) => value switch
    {
        IntegerValue { Unit: null } i => i.Value,
        ScalarValue { Unit: null } s => s.Value,
        IntegerValue or ScalarValue => throw new CalcError(ErrorKind.Type, span,
            "a unit coefficient must be dimensionless",
            hint: "put the unit after the coefficient, e.g. '2 rad/s' not '(2 rad) /s'"),
        _ => throw new CalcError(ErrorKind.Type, span,
            "a unit coefficient must be a real number",
            hint: "use a real-valued constant expression for the coefficient"),
    };

    // Resolve a bare name: a user binding wins, then a built-in constant, then a
    // first-class higher-order or built-in function reference, else undefined.
    private static CalcValue ResolveName(Identifier id, Environment env)
    {
        if (env.TryLookup(id.Name, out var bound) && bound is not null)
        {
            return bound;
        }

        if (Constants.Lookup(id.Name) is { } constant)
        {
            return constant;
        }

        if (HigherOrderFunctions.IsHigherOrder(id.Name))
        {
            return Types.FunctionValue.CreateHigherOrder(id.Name);
        }

        if (BuiltinFunctions.IsBuiltin(id.Name))
        {
            return Types.FunctionValue.CreateBuiltin(id.Name);
        }

        // Build a did-you-mean suggestion over user bindings, constants, and builtins.
        throw BuildUndefinedError(id.Name, id.Span, env);
    }

    private CalcValue EvaluatePipeline(PipelineExpr pipe, Environment env)
    {
        // Evaluate left-to-right: compute the piped value first, then feed it as the
        // final argument to the RHS callable or partial application.
        var pipedValue = Evaluate(pipe.Left, env);
        EnterCall(pipe.OperatorSpan);
        try
        {
            var (head, leadingArgs) = pipe.Right is FunctionApplication rightApp
                ? Flatten(rightApp)
                : (pipe.Right, ImmutableArray<Expr>.Empty);

            if (head is Identifier callee)
            {
                if (env.TryLookup(callee.Name, out var bound))
                {
                    if (bound is Types.FunctionValue fn)
                    {
                        var evaluatedArgs = EvaluateArgsWithTrailing(leadingArgs, pipedValue, env);
                        return ApplyFunctionValue(fn, evaluatedArgs, pipe.OperatorSpan);
                    }

                    throw new CalcError(
                        ErrorKind.Type, pipe.OperatorSpan,
                        $"'{callee.Name}' is a value, not a function and cannot be applied",
                        hint: "only functions (user-defined or built-in) can be applied to arguments");
                }

                if (HigherOrderFunctions.IsHigherOrder(callee.Name))
                {
                    return EvaluateHigherOrderWithTrailing(callee.Name, leadingArgs, pipedValue, pipe.OperatorSpan, env);
                }

                if (BuiltinFunctions.IsBuiltin(callee.Name))
                {
                    var evaluatedArgs = EvaluateArgsWithTrailing(leadingArgs, pipedValue, env);
                    return InvokeBuiltin(callee.Name, evaluatedArgs, pipe.OperatorSpan);
                }

                if (Constants.Lookup(callee.Name) is not null)
                {
                    throw new CalcError(
                        ErrorKind.Type, pipe.OperatorSpan,
                        $"'{callee.Name}' is a value, not a function and cannot be applied",
                        hint: "only functions (user-defined or built-in) can be applied to arguments");
                }

                throw BuildUnknownFunctionError(callee.Name, pipe.OperatorSpan, env);
            }

            var targetValue = Evaluate(head, env);
            if (targetValue is Types.FunctionValue targetFn)
            {
                var evaluatedArgs = EvaluateArgsWithTrailing(leadingArgs, pipedValue, env);
                return ApplyFunctionValue(targetFn, evaluatedArgs, pipe.OperatorSpan);
            }

            throw new CalcError(
                ErrorKind.Type, pipe.OperatorSpan,
                "the right-hand side of '|>' must be a function and cannot be applied",
                hint: "pipe into a function, built-in, or lambda, e.g. x |> sqrt or xs |> map (_ * 2)");
        }
        finally
        {
            ExitCall();
        }
    }

    private ImmutableArray<CalcValue> EvaluateArgsWithTrailing(
        ImmutableArray<Expr> leadingArgs, CalcValue trailingValue, Environment env)
    {
        var builder = ImmutableArray.CreateBuilder<CalcValue>(leadingArgs.Length + 1);
        foreach (var argExpr in leadingArgs)
        {
            builder.Add(Evaluate(argExpr, env));
        }

        builder.Add(trailingValue);
        return builder.MoveToImmutable();
    }

    private CalcValue EvaluateHigherOrderWithTrailing(
        string name, ImmutableArray<Expr> leadingArgs, CalcValue trailingValue, SourceSpan span, Environment env)
    {
        var totalArgs = leadingArgs.Length + 1;
        if (IsPhase7HigherOrder(name))
        {
            if (leadingArgs.IsEmpty)
            {
                throw new CalcError(
                    ErrorKind.Arity, span,
                    $"'{name}' requires {Phase7ExpectedArity(name)} arguments, got {totalArgs}",
                    hint: ErrorHints.Arity);
            }

            var restBuilder = ImmutableArray.CreateBuilder<CalcValue>(totalArgs - 1);
            for (var i = 1; i < leadingArgs.Length; i++)
            {
                restBuilder.Add(Evaluate(leadingArgs[i], env));
            }

            restBuilder.Add(trailingValue);
            return EvaluatePhase7HigherOrder(name, leadingArgs[0], restBuilder.MoveToImmutable(), span, env);
        }

        if (name is "reduce" or "zipWith")
        {
            if (totalArgs != 3)
            {
                throw new CalcError(
                    ErrorKind.Arity, span,
                    $"'{name}' requires 3 arguments (a function and two operands), got {totalArgs}",
                    hint: ErrorHints.Arity);
            }

            return name switch
            {
                "reduce" => EvalReduce(leadingArgs[0], Evaluate(leadingArgs[1], env), trailingValue, span, env),
                "zipWith" => EvalZipWith(leadingArgs[0], Evaluate(leadingArgs[1], env), trailingValue, span, env),
                _ => throw new InvalidOperationException($"'{name}' is not a ternary higher-order built-in"),
            };
        }

        if (totalArgs != 2)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'{name}' requires 2 arguments (a function and a collection), got {totalArgs}",
                hint: ErrorHints.Arity);
        }

        return name switch
        {
            "map" => EvalMap(leadingArgs[0], trailingValue, span, env),
            "filter" => EvalFilter(leadingArgs[0], trailingValue, span, env),
            "sortBy" => EvalSortBy(leadingArgs[0], trailingValue, span, env),
            "autodiff" => EvalAutodiff(leadingArgs[0], trailingValue, span, env),
            "adGrad" => EvalAdGrad(leadingArgs[0], trailingValue, span, env),
            "adJacobian" => EvalAdJacobian(leadingArgs[0], trailingValue, span, env),
            _ => throw new InvalidOperationException($"'{name}' is not a higher-order built-in"),
        };
    }

    private CalcValue InvokeBuiltin(string name, ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (name == "saveSvg")
        {
            return InvokeSaveSvg(args, span);
        }

        var builtinResult = RandomFunctions.IsRandomBuiltin(name)
            ? RandomFunctions.Apply(name, args, span, ref _rngState, _useFloat64)
            : BuiltinFunctions.Apply(
                name,
                args,
                span,
                _angleMode,
                _complex,
                _strict,
                _useFloat64,
                _cancellation,
                _units);
        WarnIfLargeCollection(builtinResult);
        return builtinResult;
    }

    private CalcValue InvokeSaveSvg(ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length != 2)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'saveSvg' requires 2 arguments (path, plot), got {args.Length}",
                hint: ErrorHints.Arity);
        }

        if (args[0] is not StringValue pathVal)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"saveSvg path must be a string, got {NumericsHelpers.DescribeType(args[0])}");
        }

        if (string.IsNullOrWhiteSpace(pathVal.Value))
        {
            throw new CalcError(ErrorKind.Domain, span, "saveSvg path cannot be empty");
        }

        if (args[1] is not PlotValue plotVal)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"saveSvg second argument must be a plot, got {NumericsHelpers.DescribeType(args[1])}");
        }

        if (_svgWriter is null)
        {
            throw new CalcError(
                ErrorKind.Runtime, span,
                "saveSvg is not available in this environment (SVG file writer is not configured)");
        }

        try
        {
            _svgWriter(pathVal.Value, plotVal.RenderSvg());
        }
        catch (CalcError err) when (err.Span.Line == 0)
        {
            throw new CalcError(err.Kind, span, err.Message, err.Hint, err.Suggestion)
            {
                CallSite = err.CallSite,
            };
        }

        return pathVal;
    }

    private CalcValue ApplyFunctionValue(
        Types.FunctionValue fn, ImmutableArray<CalcValue> argValues, SourceSpan calleeSpan)
    {
        switch (fn.Kind)
        {
            case FunctionKind.Builtin:
                return InvokeBuiltin(fn.Name, argValues, calleeSpan);

            case FunctionKind.HigherOrder:
                return ApplyHigherOrderValues(fn.Name, argValues, calleeSpan);

            default:
                {
                    var expected = fn.Parameters.Length;
                    if (argValues.Length < expected)
                    {
                        throw ArityError(fn, argValues.Length, calleeSpan);
                    }

                    var body = fn.Body
                        ?? throw new InvalidOperationException("user/lambda FunctionValue without Body");
                    var scope = fn.Closure;
                    for (var i = 0; i < expected; i++)
                    {
                        scope = scope.Bind(fn.Parameters[i], argValues[i]);
                    }

                    CalcValue result;
                    try
                    {
                        foreach (var statement in body.Statements)
                        {
                            scope = EvaluateBodyStatement(statement, scope);
                        }

                        result = Evaluate(body.Return, scope);
                    }
                    catch (CalcError error)
                    {
                        var frameName = fn.Kind == FunctionKind.Lambda ? "<lambda>" : fn.Name;
                        throw error.WithCallSite(new CallFrame(frameName, calleeSpan.Line));
                    }

                    if (argValues.Length == expected)
                    {
                        return result;
                    }

                    // Multi-stage application: a function returning a closure consumes the
                    // remaining arguments (`make_adder 5 3` ≡ `(make_adder 5) 3`). If the
                    // return value is not a function, report over-application as ArityError.
                    if (result is Types.FunctionValue nextFn)
                    {
                        EnterCall(calleeSpan);
                        try
                        {
                            var remaining = argValues.RemoveRange(0, expected);
                            return ApplyFunctionValue(nextFn, remaining, calleeSpan);
                        }
                        finally
                        {
                            ExitCall();
                        }
                    }

                    throw ArityError(fn, argValues.Length, calleeSpan);
                }
        }
    }

    private CalcValue ApplyHigherOrderValues(
        string name, ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (IsPhase7HigherOrder(name))
        {
            return ApplyPhase7HigherOrderValues(name, args, span);
        }

        if (name is "reduce" or "zipWith")
        {
            if (args.Length != 3)
            {
                throw new CalcError(
                    ErrorKind.Arity, span,
                    $"'{name}' requires 3 arguments (a function and two operands), got {args.Length}",
                    hint: ErrorHints.Arity);
            }

            if (args[0] is not Types.FunctionValue fn2)
            {
                throw new CalcError(
                    ErrorKind.Type, span,
                    "the first argument to reduce/zipWith must be a 2-argument function or lambda",
                    hint: "pass a lambda (x y -> ...) or a named 2-parameter function");
            }

            return name switch
            {
                "reduce" => EvalReduceValue(fn2, args[1], args[2], span),
                "zipWith" => EvalZipWithValue(fn2, args[1], args[2], span),
                _ => throw new InvalidOperationException($"'{name}' is not a ternary higher-order built-in"),
            };
        }

        if (args.Length != 2)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'{name}' requires 2 arguments (a function and a collection), got {args.Length}",
                hint: ErrorHints.Arity);
        }

        if (args[0] is not Types.FunctionValue fn1)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                "the first argument to map/filter/sortBy must be a function or lambda",
                hint: "pass a lambda (x -> ...), an underscore form (_ * 2), or a named function");
        }

        return name switch
        {
            "map" => EvalMapValue(fn1, args[1], span),
            "filter" => EvalFilterValue(fn1, args[1], span),
            "sortBy" => EvalSortByValue(fn1, args[1], span),
            "autodiff" => EvalAutodiffValue(fn1, args[1], span),
            "adGrad" => EvalAdGradValue(fn1, args[1], span),
            "adJacobian" => EvalAdJacobianValue(fn1, args[1], span),
            _ => throw new InvalidOperationException($"'{name}' is not a higher-order built-in"),
        };
    }

    private CalcValue EvaluateApplication(FunctionApplication app, Environment env)
    {
        EnterCall(app.CalleeSpan);
        try
        {
            // Flatten App(App(f, a), b) → head=f, args=[a, b].
            var (head, args) = Flatten(app);

            if (head is Identifier callee)
            {
                // A user-defined binding takes priority over (shadows) a builtin of the
                // same name, consistent with let-bindings shadowing constants elsewhere.
                if (env.TryLookup(callee.Name, out var bound))
                {
                    if (bound is Types.FunctionValue fn)
                    {
                        if (fn.Kind is FunctionKind.User or FunctionKind.Lambda && args.Length < fn.Parameters.Length)
                        {
                            throw ArityError(fn, args.Length, app.CalleeSpan);
                        }

                        var evalArgs = EvaluateArgs(args, env);
                        return ApplyFunctionValue(fn, evalArgs, app.CalleeSpan);
                    }

                    throw new CalcError(
                        ErrorKind.Type, app.CalleeSpan,
                        $"'{callee.Name}' is a value, not a function and cannot be applied",
                        hint: "only functions (user-defined or built-in) can be applied to arguments");
                }

                // Fast path for unshadowed higher-order built-ins (map/filter/reduce/zipWith/sortBy).
                if (HigherOrderFunctions.IsHigherOrder(callee.Name))
                {
                    return EvaluateHigherOrder(callee.Name, args, app.CalleeSpan, env);
                }

                if (BuiltinFunctions.IsBuiltin(callee.Name))
                {
                    return InvokeBuiltin(callee.Name, EvaluateArgs(args, env), app.CalleeSpan);
                }

                if (Constants.Lookup(callee.Name) is not null)
                {
                    throw new CalcError(
                        ErrorKind.Type, app.CalleeSpan,
                        $"'{callee.Name}' is a value, not a function and cannot be applied",
                        hint: "only functions (user-defined or built-in) can be applied to arguments");
                }

                throw BuildUnknownFunctionError(callee.Name, app.CalleeSpan, env);
            }

            // General first-class callable head: `(make_adder 5) 3`, `(x -> x * 2) 5`,
            // `r.fn 3`, `fns[0] 3`, etc.
            var headValue = Evaluate(head, env);
            if (headValue is Types.FunctionValue firstClassFn)
            {
                return ApplyFunctionValue(firstClassFn, EvaluateArgs(args, env), app.CalleeSpan);
            }

            throw new CalcError(
                ErrorKind.Type, app.CalleeSpan,
                "this value is not a function and cannot be applied");
        }
        finally
        {
            ExitCall();
        }
    }

    private ImmutableArray<CalcValue> EvaluateArgs(ImmutableArray<Expr> args, Environment env)
    {
        if (args.Length == 1)
        {
            return [Evaluate(args[0], env)];
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(args.Length);
        foreach (var argExpr in args)
        {
            builder.Add(Evaluate(argExpr, env));
        }

        return builder.MoveToImmutable();
    }

    // Flatten a left-nested application chain into its head and ordered arguments.
    private static (Expr Head, ImmutableArray<Expr> Args) Flatten(FunctionApplication app)
    {
        if (app.Callee is not FunctionApplication)
        {
            return (app.Callee, [app.Argument]);
        }

        var args = new List<Expr>();
        Expr node = app;
        while (node is FunctionApplication a)
        {
            args.Add(a.Argument);
            node = a.Callee;
        }

        args.Reverse(); // collected innermost-last; restore source order
        return (node, args.ToImmutableArray());
    }

    // Count every callable path, not only named user functions. This covers built-ins,
    // higher-order built-ins, ordinary user calls, and nested calls in argument position.
    // ApplyCallable/ApplyCallable2 use the same guard for lambda and named callbacks.
    private void EnterCall(SourceSpan span)
    {
        _callDepth++;
        if (_callDepth > MaxRecursionDepth)
        {
            _callDepth--;
            throw new CalcError(
                ErrorKind.RecursionLimit,
                span,
                $"recursion depth exceeded {MaxRecursionDepth} levels (spec §17 hard limit)",
                hint: "the call chain is too deep to evaluate; check for unbounded or excessively nested calls");
        }

        if (_callDepth > PerfRecursionThreshold && !_stackWarned)
        {
            _stackWarned = true;
            _warnings.Add(new CalcWarning(
                "performance",
                $"recursion depth exceeded {PerfRecursionThreshold} levels (hard limit 1000); deep call chains may be slow"));
        }
    }

    private void ExitCall() => _callDepth--;

    // Evaluate one body statement, returning the extended scope. A local 'let' binds
    // a value; a nested 'let f …' binds a FunctionValue whose closure is the current
    // body scope (so it is callable later in the body, never outside it, and — like
    // a top-level def — cannot see itself, so nested recursion is Undefined).
    private Environment EvaluateBodyStatement(Expr statement, Environment scope)
    {
        if (statement is FunctionDefinition def)
        {
            var guardedName = GuardName(def.Name, def.Span);
            WarnIfShadowsBuiltin(guardedName);
            return scope.Bind(guardedName, new Types.FunctionValue(def.Name, def.Parameters, def.Body, scope));
        }

        if (statement is LetBinding binding)
        {
            var guardedName = GuardName(binding.Name, binding.Span);
            WarnIfShadowsBuiltin(guardedName);
            return scope.Bind(guardedName, Evaluate(binding.Value, scope));
        }

        throw new InvalidOperationException(
            $"unexpected body statement node {statement.GetType().Name}");
    }

    // Dispatch a higher-order built-in. reduce/zipWith are ternary (function, X, Y);
    // map/filter/sortBy are binary (function, collection). The function argument is
    // always an un-evaluated Expr (ArrowLambda or Identifier naming a FunctionValue).
    private CalcValue EvaluateHigherOrder(
        string name, ImmutableArray<Expr> args, SourceSpan span, Environment env)
    {
        if (IsPhase7HigherOrder(name))
        {
            var expected = Phase7ExpectedArity(name);
            if (args.Length != expected)
            {
                throw new CalcError(
                    ErrorKind.Arity, span,
                    $"'{name}' requires {expected} arguments, got {args.Length}",
                    hint: ErrorHints.Arity);
            }

            var restBuilder = ImmutableArray.CreateBuilder<CalcValue>(args.Length - 1);
            for (var i = 1; i < args.Length; i++)
            {
                restBuilder.Add(Evaluate(args[i], env));
            }

            return EvaluatePhase7HigherOrder(name, args[0], restBuilder.MoveToImmutable(), span, env);
        }

        // reduce/zipWith are ternary: (function, X, Y). Handle them before the binary
        // path so their arity guard and argument evaluation differ from map/filter/sortBy.
        if (name is "reduce" or "zipWith")
        {
            if (args.Length != 3)
            {
                throw new CalcError(
                    ErrorKind.Arity, span,
                    $"'{name}' requires 3 arguments (a function and two operands), got {args.Length}",
                    hint: ErrorHints.Arity);
            }

            return name switch
            {
                "reduce" => EvalReduce(args[0], Evaluate(args[1], env), Evaluate(args[2], env), span, env),
                "zipWith" => EvalZipWith(args[0], Evaluate(args[1], env), Evaluate(args[2], env), span, env),
                _ => throw new InvalidOperationException($"'{name}' is not a ternary higher-order built-in"),
            };
        }

        // map/filter/sortBy are binary: (function, collection).
        if (args.Length != 2)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'{name}' requires 2 arguments (a function and a collection), got {args.Length}",
                hint: ErrorHints.Arity);
        }

        var fnArg = args[0];
        var collection = Evaluate(args[1], env);

        return name switch
        {
            "map" => EvalMap(fnArg, collection, span, env),
            "filter" => EvalFilter(fnArg, collection, span, env),
            "sortBy" => EvalSortBy(fnArg, collection, span, env),
            "autodiff" => EvalAutodiff(fnArg, collection, span, env),
            "adGrad" => EvalAdGrad(fnArg, collection, span, env),
            "adJacobian" => EvalAdJacobian(fnArg, collection, span, env),
            _ => throw new InvalidOperationException($"'{name}' is not a higher-order built-in"),
        };
    }

    // map f coll: apply f to each element. On a vector → vector; on a matrix →
    // element-wise, shape preserved (spec §7, engineering §14.2). A non-collection
    // second argument is a Type error.
    private CalcValue EvalMap(Expr fnArg, CalcValue collection, SourceSpan span, Environment env)
    {
        switch (collection)
        {
            case VectorValue v:
                {
                    var builder = ImmutableArray.CreateBuilder<CalcValue>(v.Elements.Length);
                    foreach (var element in v.Elements)
                    {
                        // Re-attach shared unit so the lambda body sees unit-bearing elements
                        // (spec §8a). The completed result is normalized below so homogeneous
                        // unit results use the shared-container representation (P3-024).
                        builder.Add(ApplyCallable(fnArg, ReattachElementUnit(v, element), span, env));
                    }

                    return NormalizeMappedVectorUnits(builder.MoveToImmutable(), span);
                }

            case MatrixValue m:
                {
                    var builder = ImmutableArray.CreateBuilder<CalcValue>(m.Count);
                    for (var i = 0; i < m.Count; i++)
                    {
                        var element = m.ElementAt(i);
                        var input = m.Unit is { } unit
                            ? element with { Unit = unit }
                            : element;
                        builder.Add(ApplyCallable(fnArg, input, span, env));
                    }

                    return NormalizeMatrixUnits(
                        builder.MoveToImmutable(), m.Rows, m.Cols, span);
                }

            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"map requires a vector or matrix, not a {TypeName.Of(collection)}",
                    hint: "map applies a function to each element, e.g. map (_ * 2) [1, 2, 3]");
        }
    }

    // filter pred coll: keep vector elements where pred returns a true BooleanValue.
    // A non-boolean predicate result is a Type error. Matrices have no defined filter
    // shape → Type.
    private CalcValue EvalFilter(Expr fnArg, CalcValue collection, SourceSpan span, Environment env)
    {
        if (collection is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"filter requires a vector, not a {TypeName.Of(collection)}",
                hint: "filter keeps the vector elements a predicate accepts, e.g. filter (_ > 0) [-1, 0, 1]");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>();
        foreach (var element in v.Elements)
        {
            // Re-attach the shared unit so the predicate sees unit-bearing elements (P3-019).
            // The element ADDED to the result stays bare; the shared unit is preserved on
            // the result vector via `v with { Elements = ... }` below.
            var verdict = ApplyCallable(fnArg, ReattachElementUnit(v, element), span, env);
            if (verdict is not BooleanValue boolean)
            {
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"filter's predicate must return a boolean, not a {TypeName.Of(verdict)}",
                    hint: "use a comparison, e.g. filter (_ > 0) [-1, 0, 1]");
            }

            if (boolean.Value)
            {
                builder.Add(element);
            }
        }

        // Preserve the shared unit — kept elements are the original bare magnitudes;
        // `v with { Elements = ... }` restores VectorValue.Unit on the result (P3-019).
        return v with { Elements = builder.ToImmutable() };
    }

    // reduce f init coll: left fold. acc starts at init; for each element e,
    // acc = f(acc, e). reduce f init [] → init unchanged (engineering §14.4).
    private CalcValue EvalReduce(
        Expr fnArg, CalcValue init, CalcValue collection, SourceSpan span, Environment env)
    {
        if (collection is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"reduce requires a vector, not a {TypeName.Of(collection)}",
                hint: "reduce folds a 2-argument function over a vector, e.g. reduce (x y -> x + y) 0 [1, 2, 3]");
        }

        var acc = init;
        foreach (var element in v.Elements)
        {
            acc = ApplyCallable2(
                fnArg, acc, ReattachElementUnit(v, element), span, env);
        }

        return acc;
    }

    // zipWith f a b: result[i] = f(a[i], b[i]). Unequal lengths → DimensionMismatch.
    private CalcValue EvalZipWith(
        Expr fnArg, CalcValue first, CalcValue second, SourceSpan span, Environment env)
    {
        if (first is not VectorValue a)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"zipWith requires two vectors; the first argument is a {TypeName.Of(first)}",
                hint: "zipWith combines two vectors element-by-element, e.g. zipWith (x y -> x + y) [1, 2] [3, 4]");
        }

        if (second is not VectorValue b)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"zipWith requires two vectors; the second argument is a {TypeName.Of(second)}",
                hint: "zipWith combines two vectors element-by-element, e.g. zipWith (x y -> x + y) [1, 2] [3, 4]");
        }

        if (a.Elements.Length != b.Elements.Length)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"zipWith requires equal-length vectors, but got lengths {a.Elements.Length} and {b.Elements.Length}",
                hint: "both vectors must have the same number of elements");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(a.Elements.Length);
        for (var i = 0; i < a.Elements.Length; i++)
        {
            builder.Add(ApplyCallable2(
                fnArg,
                ReattachElementUnit(a, a.Elements[i]),
                ReattachElementUnit(b, b.Elements[i]),
                span,
                env));
        }

        return NormalizeMappedVectorUnits(builder.MoveToImmutable(), span);
    }

    // sortBy keyFn coll: stable ascending sort by the computed key keyFn(element).
    // Keys are compared with the same unit-aware ordering as `<`. LINQ OrderBy is stable.
    private CalcValue EvalSortBy(Expr fnArg, CalcValue collection, SourceSpan span, Environment env)
    {
        if (collection is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"sortBy requires a vector, not a {TypeName.Of(collection)}",
                hint: "sortBy orders a vector by a computed key, e.g. sortBy (_ * -1) [3, 1, 4]");
        }

        // Schwartzian transform: compute each key exactly once, then stable-sort.
        var keyed = new (CalcValue Element, CalcValue Key)[v.Elements.Length];
        for (var i = 0; i < v.Elements.Length; i++)
        {
            // Re-attach shared unit so the key function sees unit-bearing elements (P3-019).
            // The element in the result tuple stays bare; the shared unit is preserved via
            // `v with { Elements = sorted }` below.
            keyed[i] = (v.Elements[i], ApplyCallable(fnArg, ReattachElementUnit(v, v.Elements[i]), span, env));
        }

        var sorted = keyed
            .OrderBy(pair => pair.Key, new SortKeyComparer(this, span))
            .Select(pair => pair.Element)
            .ToImmutableArray();

        // Preserve the shared unit on the reordered result (P3-019).
        return v with { Elements = sorted };
    }

    // Apply a 1-argument callable to one element value in a child environment. The
    // callable is one of: an inline ArrowLambda (incl. desugared underscore lambda),
    // an Identifier resolving to a 1-parameter FunctionValue, or a built-in name.
    // Higher-order functions accept built-in names as callable references without
    // turning built-ins into general first-class runtime values. Environment bindings
    // are checked first so a user-defined name continues to shadow the built-in.
    private CalcValue ApplyCallable(Expr fnArg, CalcValue element, SourceSpan span, Environment env)
    {
        EnterCall(span);
        try
        {
            return ApplyCallableCore(fnArg, element, span, env);
        }
        finally
        {
            ExitCall();
        }
    }

    private CalcValue ApplyCallableCore(
        Expr fnArg, CalcValue element, SourceSpan span, Environment env)
    {
        switch (fnArg)
        {
            case ArrowLambda lambda:
                if (lambda.Params.Length != 1)
                {
                    throw new CalcError(
                        ErrorKind.Arity, span,
                        $"this lambda takes {lambda.Params.Length} arguments, but a 1-argument function is required here",
                        hint: "map, filter, and sortBy pass one element at a time; use a single-parameter lambda");
                }

                return Evaluate(lambda.Body, env.Bind(lambda.Params[0], element));

            case Identifier id when env.TryLookup(id.Name, out var bound) && bound is Types.FunctionValue calledFn:
                return ApplyCallback1Value(calledFn, element, span);

            case Identifier id when
                !env.TryLookup(id.Name, out _)
                && BuiltinFunctions.IsBuiltin(id.Name):
                return InvokeBuiltin(id.Name, ImmutableArray.Create(element), span);

            // Unknown identifier (not in scope): this is an Undefined name, not a Type
            // error. Reuse the shared did-you-mean machinery so `map mapp [..]` suggests
            // `map`. Must precede the general expression evaluation fallback.
            case Identifier id when !env.TryLookup(id.Name, out _) && Constants.Lookup(id.Name) is null:
                throw BuildUndefinedError(id.Name, span, env);

            default:
                {
                    var evaluated = Evaluate(fnArg, env);
                    if (evaluated is Types.FunctionValue dynamicFn)
                    {
                        return ApplyCallback1Value(dynamicFn, element, span);
                    }

                    throw new CalcError(
                        ErrorKind.Type, span,
                        "the first argument to map/filter/sortBy must be a function or lambda",
                        hint: "pass a lambda (x -> ...), an underscore form (_ * 2), or a named function");
                }
        }
    }

    private CalcValue ApplyCallback1Value(Types.FunctionValue calledFn, CalcValue element, SourceSpan span)
    {
        if (calledFn.Kind is FunctionKind.User or FunctionKind.Lambda && calledFn.Parameters.Length != 1)
        {
            var label = calledFn.Kind == FunctionKind.Lambda ? "this lambda" : $"'{calledFn.Name}'";
            throw new CalcError(
                ErrorKind.Arity, span,
                $"{label} requires {calledFn.Parameters.Length} arguments, but a 1-argument function is required here",
                hint: ErrorHints.Arity);
        }

        return ApplyFunctionValue(calledFn, ImmutableArray.Create(element), span);
    }

    private CalcValue EvalMapValue(Types.FunctionValue fn, CalcValue collection, SourceSpan span)
    {
        switch (collection)
        {
            case VectorValue v:
                {
                    var builder = ImmutableArray.CreateBuilder<CalcValue>(v.Elements.Length);
                    foreach (var element in v.Elements)
                    {
                        EnterCall(span);
                        try
                        {
                            builder.Add(ApplyCallback1Value(fn, ReattachElementUnit(v, element), span));
                        }
                        finally
                        {
                            ExitCall();
                        }
                    }

                    return NormalizeMappedVectorUnits(builder.MoveToImmutable(), span);
                }

            case MatrixValue m:
                {
                    var builder = ImmutableArray.CreateBuilder<CalcValue>(m.Count);
                    for (var i = 0; i < m.Count; i++)
                    {
                        var element = m.ElementAt(i);
                        var input = m.Unit is { } unit ? element with { Unit = unit } : element;
                        EnterCall(span);
                        try
                        {
                            builder.Add(ApplyCallback1Value(fn, input, span));
                        }
                        finally
                        {
                            ExitCall();
                        }
                    }

                    return NormalizeMatrixUnits(builder.MoveToImmutable(), m.Rows, m.Cols, span);
                }

            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"map requires a vector or matrix, not a {TypeName.Of(collection)}",
                    hint: "map applies a function to each element, e.g. map (_ * 2) [1, 2, 3]");
        }
    }

    private CalcValue EvalFilterValue(Types.FunctionValue fn, CalcValue collection, SourceSpan span)
    {
        if (collection is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"filter requires a vector, not a {TypeName.Of(collection)}",
                hint: "filter keeps the vector elements a predicate accepts, e.g. filter (_ > 0) [-1, 0, 1]");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>();
        foreach (var element in v.Elements)
        {
            CalcValue verdict;
            EnterCall(span);
            try
            {
                verdict = ApplyCallback1Value(fn, ReattachElementUnit(v, element), span);
            }
            finally
            {
                ExitCall();
            }

            if (verdict is not BooleanValue boolean)
            {
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"filter's predicate must return a boolean, not a {TypeName.Of(verdict)}",
                    hint: "use a comparison, e.g. filter (_ > 0) [-1, 0, 1]");
            }

            if (boolean.Value)
            {
                builder.Add(element);
            }
        }

        return v with { Elements = builder.ToImmutable() };
    }

    private CalcValue EvalSortByValue(Types.FunctionValue fn, CalcValue collection, SourceSpan span)
    {
        if (collection is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"sortBy requires a vector, not a {TypeName.Of(collection)}",
                hint: "sortBy orders a vector by a computed key, e.g. sortBy (_ * -1) [3, 1, 4]");
        }

        var keyed = new (CalcValue Element, CalcValue Key)[v.Elements.Length];
        for (var i = 0; i < v.Elements.Length; i++)
        {
            EnterCall(span);
            try
            {
                keyed[i] = (v.Elements[i], ApplyCallback1Value(fn, ReattachElementUnit(v, v.Elements[i]), span));
            }
            finally
            {
                ExitCall();
            }
        }

        var sorted = keyed
            .OrderBy(pair => pair.Key, new SortKeyComparer(this, span))
            .Select(pair => pair.Element)
            .ToImmutableArray();

        return v with { Elements = sorted };
    }

    private CalcValue EvalReduceValue(Types.FunctionValue fn, CalcValue init, CalcValue collection, SourceSpan span)
    {
        if (collection is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"reduce requires a vector, not a {TypeName.Of(collection)}",
                hint: "reduce folds a 2-argument function over a vector, e.g. reduce (x y -> x + y) 0 [1, 2, 3]");
        }

        var acc = init;
        foreach (var element in v.Elements)
        {
            EnterCall(span);
            try
            {
                acc = ApplyCallback2Value(fn, acc, ReattachElementUnit(v, element), span);
            }
            finally
            {
                ExitCall();
            }
        }

        return acc;
    }

    private CalcValue EvalZipWithValue(Types.FunctionValue fn, CalcValue first, CalcValue second, SourceSpan span)
    {
        if (first is not VectorValue a)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"zipWith requires two vectors; the first argument is a {TypeName.Of(first)}",
                hint: "zipWith combines two vectors element-by-element, e.g. zipWith (x y -> x + y) [1, 2] [3, 4]");
        }

        if (second is not VectorValue b)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"zipWith requires two vectors; the second argument is a {TypeName.Of(second)}",
                hint: "zipWith combines two vectors element-by-element, e.g. zipWith (x y -> x + y) [1, 2] [3, 4]");
        }

        if (a.Elements.Length != b.Elements.Length)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"zipWith requires equal-length vectors, but got lengths {a.Elements.Length} and {b.Elements.Length}",
                hint: "both vectors must have the same number of elements");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(a.Elements.Length);
        for (var i = 0; i < a.Elements.Length; i++)
        {
            EnterCall(span);
            try
            {
                builder.Add(ApplyCallback2Value(
                    fn,
                    ReattachElementUnit(a, a.Elements[i]),
                    ReattachElementUnit(b, b.Elements[i]),
                    span));
            }
            finally
            {
                ExitCall();
            }
        }

        return NormalizeMappedVectorUnits(builder.MoveToImmutable(), span);
    }

    // -------------------------------------------------------------------------
    // Phase 11 (P11-001): Forward-mode Automatic Differentiation (`autodiff`,
    // `adGrad`, `adJacobian`) powered by DualValue tangents.
    // -------------------------------------------------------------------------

    private CalcValue EvalAutodiff(Expr fnArg, CalcValue point, SourceSpan span, Environment env) =>
        RunAutodiff(arg => ApplyCallable(fnArg, arg, span, env), point, span);

    private CalcValue EvalAutodiffValue(Types.FunctionValue fn, CalcValue point, SourceSpan span) =>
        RunAutodiff(arg => InvokeCallback1Guarded(fn, arg, span), point, span);

    private CalcValue EvalAdGrad(Expr fnArg, CalcValue point, SourceSpan span, Environment env) =>
        RunAdGrad(arg => ApplyCallable(fnArg, arg, span, env), point, span);

    private CalcValue EvalAdGradValue(Types.FunctionValue fn, CalcValue point, SourceSpan span) =>
        RunAdGrad(arg => InvokeCallback1Guarded(fn, arg, span), point, span);

    private CalcValue EvalAdJacobian(Expr fnArg, CalcValue point, SourceSpan span, Environment env) =>
        RunAdJacobian(arg => ApplyCallable(fnArg, arg, span, env), point, span);

    private CalcValue EvalAdJacobianValue(Types.FunctionValue fn, CalcValue point, SourceSpan span) =>
        RunAdJacobian(arg => InvokeCallback1Guarded(fn, arg, span), point, span);

    private CalcValue InvokeCallback1Guarded(Types.FunctionValue fn, CalcValue arg, SourceSpan span)
    {
        EnterCall(span);
        try
        {
            return ApplyCallback1Value(fn, arg, span);
        }
        finally
        {
            ExitCall();
        }
    }

    private RecordValue RunAutodiff(Func<CalcValue, CalcValue> invoke, CalcValue point, SourceSpan span)
    {
        if (point is DualValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "nested autodiff is not supported; dual numbers carry a single tangent");
        }

        if (point is not (IntegerValue or ScalarValue))
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                $"autodiff requires a real scalar point, got a {TypeName.Of(point)}",
                hint: "pass a real number (with optional unit), e.g. autodiff (x -> x^2) 3");
        }

        var useFloat64 = _useFloat64 || HasBinary64(point);
        var seeded = SeedDual(point, useFloat64, span);
        var result = invoke(seeded);

        var (valOut, derivOut) = ExtractAutodiffPair(result, point.Unit, useFloat64, span);
        return new RecordValue(
            ImmutableArray.Create<(string Key, CalcValue Value)>(
                ("value", valOut),
                ("deriv", derivOut)));
    }

    private VectorValue RunAdGrad(Func<CalcValue, CalcValue> invoke, CalcValue point, SourceSpan span)
    {
        var vec = RequireRealPointVector(point, "adGrad", span);
        var n = vec.Length;
        var useFloat64 = _useFloat64 || HasBinary64(vec);
        var partials = ImmutableArray.CreateBuilder<CalcValue>(n);

        for (var j = 0; j < n; j++)
        {
            _cancellation.ThrowIfCancellationRequested();
            var seededVec = SeedVectorAt(vec, j, useFloat64, span);
            var res = invoke(seededVec);
            var (_, deriv) = ExtractAutodiffPair(res, vec.Unit, useFloat64, span, "adGrad");
            partials.Add(deriv);
        }

        return NormalizeMappedVectorUnits(partials.MoveToImmutable(), span);
    }

    private MatrixValue RunAdJacobian(Func<CalcValue, CalcValue> invoke, CalcValue point, SourceSpan span)
    {
        var vec = RequireRealPointVector(point, "adJacobian", span);
        var n = vec.Length;
        var useFloat64 = _useFloat64 || HasBinary64(vec);

        var cols = new ImmutableArray<CalcValue>[n];
        var m = -1;

        for (var j = 0; j < n; j++)
        {
            _cancellation.ThrowIfCancellationRequested();
            var seededVec = SeedVectorAt(vec, j, useFloat64, span);
            var res = invoke(seededVec);

            if (res is not VectorValue outVec)
            {
                throw new CalcError(
                    ErrorKind.Type,
                    span,
                    $"adJacobian requires a vector-valued function, got a {TypeName.Of(res)}",
                    hint: "use adGrad for scalar-valued functions of a vector");
            }

            if (outVec.Length == 0)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "adJacobian requires a non-empty output vector");
            }

            if (m < 0)
            {
                m = outVec.Length;
            }
            else if (outVec.Length != m)
            {
                throw new CalcError(
                    ErrorKind.DimensionMismatch,
                    span,
                    $"adJacobian output vector length changed from {m} to {outVec.Length} across passes");
            }

            var colBuilder = ImmutableArray.CreateBuilder<CalcValue>(m);
            for (var i = 0; i < m; i++)
            {
                var elem = ReattachElementUnit(outVec, outVec.ElementAt(i));
                var (_, deriv) = ExtractAutodiffPair(elem, vec.Unit, useFloat64, span, "adJacobian");
                colBuilder.Add(deriv);
            }

            cols[j] = colBuilder.MoveToImmutable();
        }

        // Transpose column passes into row-major m x n matrix cells.
        var cells = ImmutableArray.CreateBuilder<CalcValue>(m * n);
        for (var i = 0; i < m; i++)
        {
            for (var j = 0; j < n; j++)
            {
                cells.Add(cols[j][i]);
            }
        }

        return NormalizeMatrixUnits(cells.MoveToImmutable(), m, n, span);
    }

    private static VectorValue RequireRealPointVector(CalcValue point, string fnName, SourceSpan span)
    {
        if (point is not VectorValue vec)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                $"{fnName} requires a vector point, got a {TypeName.Of(point)}",
                hint: $"pass a numeric vector, e.g. {fnName} (v -> ...) [1, 2]");
        }

        if (vec.Length == 0)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                $"{fnName} requires a non-empty point vector");
        }

        for (var i = 0; i < vec.Length; i++)
        {
            var elem = vec.ElementAt(i);
            if (elem is not (IntegerValue or ScalarValue))
            {
                throw new CalcError(
                    ErrorKind.Type,
                    span,
                    $"{fnName} requires a vector of real numbers; element {i} is a {TypeName.Of(elem)}");
            }
        }

        return vec;
    }

    private static DualValue SeedDual(CalcValue scalar, bool useFloat64, SourceSpan span)
    {
        if (useFloat64 || HasBinary64(scalar))
        {
            var v = ToFloat64Operand(scalar, span);
            return DualMath.CreateFloat64Dual(v, 1d, span) with { Unit = scalar.Unit };
        }

        return new DualValue(ToDecimal(scalar), 1m) { Unit = scalar.Unit };
    }

    private static VectorValue SeedVectorAt(VectorValue vec, int index, bool useFloat64, SourceSpan span)
    {
        var elements = ImmutableArray.CreateBuilder<CalcValue>(vec.Length);
        for (var k = 0; k < vec.Length; k++)
        {
            var elem = vec.ElementAt(k);
            if (k == index)
            {
                elements.Add(SeedDual(elem with { Unit = null }, useFloat64, span));
            }
            else if (useFloat64 && elem is not ScalarValue { Binary64Value: not null })
            {
                elements.Add(CreateFloat64(ToFloat64Operand(elem, span), isFloat: false, span));
            }
            else
            {
                elements.Add(elem);
            }
        }

        return new VectorValue(elements.MoveToImmutable()) { Unit = vec.Unit };
    }

    private (CalcValue Value, CalcValue Deriv) ExtractAutodiffPair(
        CalcValue result,
        UnitDimension? inputUnit,
        bool useFloat64,
        SourceSpan span,
        string fnName = "autodiff")
    {
        var (derivUnit, derivFixup) = Units.UnitArithmetic.CombineMultiplicative(
            result.Unit, inputUnit, sign: -1, span, _units);

        if (result is NaNValue)
        {
            return (result, new NaNValue { Unit = derivUnit });
        }

        if (result is DualValue dual)
        {
            var isFloat64 = useFloat64 || dual.Binary64Value is not null;
            if (isFloat64)
            {
                var (bv, bd) = DualMath.AsFloat64Dual(dual);
                var valOut = CreateFloat64(bv, isFloat: false, span) with { Unit = result.Unit };
                var derivOut = CreateFloat64(bd * (double)derivFixup, isFloat: false, span) with { Unit = derivUnit };
                return (valOut, derivOut);
            }

            try
            {
                var valOut = MakeDimensionlessElement(dual.Value) with { Unit = result.Unit };
                var derivOut = MakeDimensionlessElement(dual.Deriv * derivFixup) with { Unit = derivUnit };
                return (valOut, derivOut);
            }
            catch (OverflowException)
            {
                throw new CalcError(ErrorKind.Overflow, span, "derivative exceeds representable range");
            }
        }

        if (result is IntegerValue or ScalarValue)
        {
            var isFloat64 = useFloat64 || HasBinary64(result);
            var zeroDeriv = (isFloat64
                ? (CalcValue)CreateFloat64(0d, isFloat: false, span)
                : new IntegerValue(0)) with
            {
                Unit = derivUnit,
            };
            return (result, zeroDeriv);
        }

        throw new CalcError(
            ErrorKind.Type,
            span,
            $"{fnName} requires a real scalar output, got a {TypeName.Of(result)}",
            hint: "differentiated functions must return real numbers (or a real vector for adJacobian)");
    }

    private static CalcValue UnwrapDualPrimal(DualValue dual) =>
        dual.Binary64Value is { } bv
            ? new ScalarValue(dual.Value, IsFloat: false, bv) { Unit = dual.Unit }
            : new ScalarValue(dual.Value, IsFloat: false) { Unit = dual.Unit };

    private static CalcValue UnwrapUncertainNominal(CalcValue value) => value switch
    {
        UncertainValue { Binary64Value: { } bv } u =>
            new ScalarValue(u.Value, u.IsFloat, bv) { Unit = u.Unit },
        UncertainValue u =>
            new ScalarValue(u.Value, u.IsFloat) { Unit = u.Unit },
        _ => value,
    };

    // Apply a 2-argument callable to two element values in a child environment.
    // Mirror of ApplyCallable for the binary callables used by reduce and zipWith.
    private CalcValue ApplyCallable2(
        Expr fnArg, CalcValue first, CalcValue second, SourceSpan span, Environment env)
    {
        EnterCall(span);
        try
        {
            return ApplyCallable2Core(fnArg, first, second, span, env);
        }
        finally
        {
            ExitCall();
        }
    }

    private CalcValue ApplyCallable2Core(
        Expr fnArg, CalcValue first, CalcValue second, SourceSpan span, Environment env)
    {
        switch (fnArg)
        {
            case ArrowLambda lambda:
                if (lambda.Params.Length != 2)
                {
                    throw new CalcError(
                        ErrorKind.Arity, span,
                        $"this lambda takes {lambda.Params.Length} arguments, but a 2-argument function is required here",
                        hint: "reduce and zipWith pass two values; use a two-parameter lambda, e.g. (x y -> x + y)");
                }

                var lambdaScope = env.Bind(lambda.Params[0], first).Bind(lambda.Params[1], second);
                return Evaluate(lambda.Body, lambdaScope);

            case Identifier id when env.TryLookup(id.Name, out var bound) && bound is Types.FunctionValue calledFn:
                return ApplyCallback2Value(calledFn, first, second, span);

            case Identifier id when
                !env.TryLookup(id.Name, out _)
                && BuiltinFunctions.IsBuiltin(id.Name):
                return InvokeBuiltin(id.Name, ImmutableArray.Create(first, second), span);

            // Unknown identifier (not in scope): Undefined, not Type.
            // Reuse the shared did-you-mean machinery so `reduce nope 0 [..]` suggests
            // a close match. Must precede the default arm.
            case Identifier id when !env.TryLookup(id.Name, out _) && Constants.Lookup(id.Name) is null:
                throw BuildUndefinedError(id.Name, span, env);

            default:
                {
                    var evaluated = Evaluate(fnArg, env);
                    if (evaluated is Types.FunctionValue dynamicFn)
                    {
                        return ApplyCallback2Value(dynamicFn, first, second, span);
                    }

                    throw new CalcError(
                        ErrorKind.Type, span,
                        "the first argument to reduce/zipWith must be a 2-argument function or lambda",
                        hint: "pass a lambda (x y -> ...) or a named 2-parameter function");
                }
        }
    }

    private CalcValue ApplyCallback2Value(
        Types.FunctionValue calledFn, CalcValue first, CalcValue second, SourceSpan span)
    {
        if (calledFn.Kind is FunctionKind.User or FunctionKind.Lambda && calledFn.Parameters.Length != 2)
        {
            var label = calledFn.Kind == FunctionKind.Lambda ? "this lambda" : $"'{calledFn.Name}'";
            throw new CalcError(
                ErrorKind.Arity, span,
                $"{label} requires {calledFn.Parameters.Length} arguments, but a 2-argument function is required here",
                hint: ErrorHints.Arity);
        }

        return ApplyFunctionValue(calledFn, ImmutableArray.Create(first, second), span);
    }

    // -------------------------------------------------------------------------
    // Phase 7: Numerical calculus, root-finding, optimization, and ODE dispatch
    // -------------------------------------------------------------------------

    private static bool IsPhase7HigherOrder(string name) => name is
        "deriv" or "deriv2" or "grad" or "integrate" or
        "root" or "minimize" or "fsolve" or
        "rk4" or "rk4Trace" or "ode" or
        "plot" or "semilogx" or "loglog" or "bode";

    private static int Phase7ExpectedArity(string name) => name switch
    {
        "deriv" or "deriv2" or "grad" or "fsolve" => 2,
        "integrate" or "root" or "minimize" or "plot" or "semilogx" or "loglog" or "bode" => 3,
        "ode" => 4,
        "rk4" or "rk4Trace" => 5,
        _ => throw new InvalidOperationException($"'{name}' is not a Phase 7/10 higher-order function"),
    };

    private CalcValue EvaluatePhase7HigherOrder(
        string name,
        Expr fnArg,
        ImmutableArray<CalcValue> restArgs,
        SourceSpan span,
        Environment env)
    {
        var expected = Phase7ExpectedArity(name);
        if (restArgs.Length + 1 != expected)
        {
            throw new CalcError(
                ErrorKind.Arity,
                span,
                $"'{name}' requires {expected} arguments, got {restArgs.Length + 1}",
                hint: ErrorHints.Arity);
        }

        if (name is "rk4" or "rk4Trace" or "ode")
        {
            var fn2 = BindBinaryCallable(fnArg, name, span, env);
            return DispatchPhase7Binary(name, fn2, restArgs, span);
        }

        var fn1 = BindUnaryCallable(fnArg, name, span, env);
        return DispatchPhase7Unary(name, fn1, restArgs, span);
    }

    private CalcValue ApplyPhase7HigherOrderValues(
        string name,
        ImmutableArray<CalcValue> args,
        SourceSpan span)
    {
        var expected = Phase7ExpectedArity(name);
        if (args.Length != expected)
        {
            throw new CalcError(
                ErrorKind.Arity,
                span,
                $"'{name}' requires {expected} arguments, got {args.Length}",
                hint: ErrorHints.Arity);
        }

        var rest = args.RemoveAt(0);
        if (name is "rk4" or "rk4Trace" or "ode")
        {
            var fn2 = BindBinaryCallable(args[0], name, span);
            return DispatchPhase7Binary(name, fn2, rest, span);
        }

        var fn1 = BindUnaryCallable(args[0], name, span);
        return DispatchPhase7Unary(name, fn1, rest, span);
    }

    private CalcValue DispatchPhase7Unary(
        string name,
        Func<CalcValue, CalcValue> fn,
        ImmutableArray<CalcValue> restArgs,
        SourceSpan span) => name switch
        {
            "deriv" => NumericalCalculus.Deriv(fn, restArgs[0], _units, _useFloat64, span, _cancellation),
            "deriv2" => NumericalCalculus.Deriv2(fn, restArgs[0], _units, _useFloat64, span, _cancellation),
            "grad" => NumericalCalculus.Grad(fn, restArgs[0], _units, _useFloat64, span, _cancellation),
            "integrate" => NumericalCalculus.Integrate(fn, restArgs[0], restArgs[1], _units, _useFloat64, span, _cancellation),
            "root" => RootFinding.Root(fn, restArgs[0], restArgs[1], _useFloat64, span, _cancellation),
            "minimize" => RootFinding.Minimize(fn, restArgs[0], restArgs[1], _useFloat64, span, _cancellation),
            "fsolve" => RootFinding.Fsolve(fn, restArgs[0], _useFloat64, span, _cancellation),
            "plot" => PlotFunctions.Plot(fn, restArgs[0], restArgs[1], _useFloat64, span, _cancellation),
            "semilogx" => PlotFunctions.SemilogX(fn, restArgs[0], restArgs[1], _useFloat64, span, _cancellation),
            "loglog" => PlotFunctions.LogLog(fn, restArgs[0], restArgs[1], _useFloat64, span, _cancellation),
            "bode" => PlotFunctions.Bode(fn, restArgs[0], restArgs[1], _useFloat64, span, _cancellation),
            _ => throw new InvalidOperationException($"'{name}' is not a unary-callback Phase 7/10 function"),
        };

    private CalcValue DispatchPhase7Binary(
        string name,
        Func<CalcValue, CalcValue, CalcValue> fn,
        ImmutableArray<CalcValue> restArgs,
        SourceSpan span) => name switch
        {
            "rk4" => OdeSolvers.Rk4(
                fn, restArgs[0], restArgs[1], restArgs[2], restArgs[3],
                _units, _useFloat64, span, _cancellation, w => _warnings.Add(w)),
            "rk4Trace" => OdeSolvers.Rk4Trace(
                fn, restArgs[0], restArgs[1], restArgs[2], restArgs[3],
                _units, _useFloat64, span, _cancellation, w => _warnings.Add(w)),
            "ode" => OdeSolvers.Ode(
                fn, restArgs[0], restArgs[1], restArgs[2],
                _units, _useFloat64, span, _cancellation),
            _ => throw new InvalidOperationException($"'{name}' is not a binary-callback Phase 7 function"),
        };

    private Func<CalcValue, CalcValue> BindUnaryCallable(
        Expr fnArg, string opName, SourceSpan span, Environment env)
    {
        switch (fnArg)
        {
            case ArrowLambda lambda:
                if (lambda.Params.Length != 1)
                {
                    throw new CalcError(
                        ErrorKind.Arity,
                        span,
                        $"this lambda takes {lambda.Params.Length} arguments, but '{opName}' requires a 1-argument function",
                        hint: ErrorHints.Arity);
                }

                return arg =>
                {
                    EnterCall(span);
                    try
                    {
                        return Evaluate(lambda.Body, env.Bind(lambda.Params[0], arg));
                    }
                    finally
                    {
                        ExitCall();
                    }
                };

            case Identifier id when env.TryLookup(id.Name, out var bound) && bound is not null:
                return BindUnaryCallable(bound, opName, span);

            case Identifier id when BuiltinFunctions.IsBuiltin(id.Name):
                return arg =>
                {
                    EnterCall(span);
                    try
                    {
                        return InvokeBuiltin(id.Name, ImmutableArray.Create(arg), span);
                    }
                    finally
                    {
                        ExitCall();
                    }
                };

            case Identifier id when Constants.Lookup(id.Name) is null && !HigherOrderFunctions.IsHigherOrder(id.Name):
                throw BuildUndefinedError(id.Name, span, env);

            default:
                return BindUnaryCallable(Evaluate(fnArg, env), opName, span);
        }
    }

    private Func<CalcValue, CalcValue> BindUnaryCallable(
        CalcValue fnVal, string opName, SourceSpan span)
    {
        if (fnVal is not Types.FunctionValue calledFn)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                $"the first argument to '{opName}' must be a 1-argument function or lambda",
                hint: "pass a lambda (x -> ...), an underscore form, a named function, or a built-in");
        }

        if (calledFn.Kind is FunctionKind.User or FunctionKind.Lambda && calledFn.Parameters.Length != 1)
        {
            var label = calledFn.Kind == FunctionKind.Lambda ? "this lambda" : $"'{calledFn.Name}'";
            throw new CalcError(
                ErrorKind.Arity,
                span,
                $"{label} requires {calledFn.Parameters.Length} arguments, but '{opName}' requires a 1-argument function",
                hint: ErrorHints.Arity);
        }

        return arg =>
        {
            EnterCall(span);
            try
            {
                return ApplyCallback1Value(calledFn, arg, span);
            }
            finally
            {
                ExitCall();
            }
        };
    }

    private Func<CalcValue, CalcValue, CalcValue> BindBinaryCallable(
        Expr fnArg, string opName, SourceSpan span, Environment env)
    {
        switch (fnArg)
        {
            case ArrowLambda lambda:
                if (lambda.Params.Length != 2)
                {
                    throw new CalcError(
                        ErrorKind.Arity,
                        span,
                        $"this lambda takes {lambda.Params.Length} arguments, but '{opName}' requires a 2-argument function (t, y)",
                        hint: "use a two-parameter lambda, e.g. (t y -> -y)");
                }

                return (first, second) =>
                {
                    EnterCall(span);
                    try
                    {
                        var scope = env.Bind(lambda.Params[0], first).Bind(lambda.Params[1], second);
                        return Evaluate(lambda.Body, scope);
                    }
                    finally
                    {
                        ExitCall();
                    }
                };

            case Identifier id when env.TryLookup(id.Name, out var bound) && bound is not null:
                return BindBinaryCallable(bound, opName, span);

            case Identifier id when BuiltinFunctions.IsBuiltin(id.Name):
                return (first, second) =>
                {
                    EnterCall(span);
                    try
                    {
                        return InvokeBuiltin(id.Name, ImmutableArray.Create(first, second), span);
                    }
                    finally
                    {
                        ExitCall();
                    }
                };

            case Identifier id when Constants.Lookup(id.Name) is null && !HigherOrderFunctions.IsHigherOrder(id.Name):
                throw BuildUndefinedError(id.Name, span, env);

            default:
                return BindBinaryCallable(Evaluate(fnArg, env), opName, span);
        }
    }

    private Func<CalcValue, CalcValue, CalcValue> BindBinaryCallable(
        CalcValue fnVal, string opName, SourceSpan span)
    {
        if (fnVal is not Types.FunctionValue calledFn)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                $"the first argument to '{opName}' must be a 2-argument function or lambda",
                hint: "pass a two-parameter lambda (t y -> ...) or a named 2-parameter function");
        }

        if (calledFn.Kind is FunctionKind.User or FunctionKind.Lambda && calledFn.Parameters.Length != 2)
        {
            var label = calledFn.Kind == FunctionKind.Lambda ? "this lambda" : $"'{calledFn.Name}'";
            throw new CalcError(
                ErrorKind.Arity,
                span,
                $"{label} requires {calledFn.Parameters.Length} arguments, but '{opName}' requires a 2-argument function",
                hint: ErrorHints.Arity);
        }

        return (first, second) =>
        {
            EnterCall(span);
            try
            {
                return ApplyCallback2Value(calledFn, first, second, span);
            }
            finally
            {
                ExitCall();
            }
        };
    }

    // Defensive backstop: validates name against the full reserved set via the shared
    // policy. The parser already rejects reserved names at parse time (P1-021), so
    // this guard mainly protects direct callers of Evaluate() and future parse paths.
    private static string GuardName(string name, SourceSpan span) =>
        ReservedWords.Validate(name, span);

    // Emits a shadow warning when the name being bound equals a built-in function name
    // (regular builtins via BuiltinFunctions) or a higher-order built-in such as
    // map/filter (via HigherOrderFunctions). Spec §1578 explicitly names map in the list
    // of built-in function names that produce this warning.
    // Called at bind/define time, once per shadowing statement (not per call site).
    private void WarnIfShadowsBuiltin(string name)
    {
        if (BuiltinFunctions.IsBuiltin(name) || HigherOrderFunctions.IsHigherOrder(name))
        {
            _warnings.Add(new CalcWarning("shadow", $"'{name}' shadows a built-in function"));
        }
    }

    /// <summary>
    /// P5-011: emit a deduplicated advisory <see cref="CalcWarning"/> of kind <c>"performance"</c>
    /// when <paramref name="value"/> is a collection larger than <see cref="PerfCollectionThreshold"/>.
    /// Dedup is by exact message text; duplicate text within the same top-level evaluation is silently
    /// dropped so two <c>sum(zeros(20000))</c> calls produce only one warning.
    /// </summary>
    private void WarnIfLargeCollection(CalcValue value)
    {
        string? message = value switch
        {
            VectorValue v when v.Length > PerfCollectionThreshold
                => $"vector has {v.Length} elements (over {PerfCollectionThreshold}); operations may be slow",
            MatrixValue m when (long)m.Rows * m.Cols > PerfCollectionThreshold
                => $"matrix has {m.Rows}×{m.Cols} elements (over {PerfCollectionThreshold}); operations may be slow",
            _ => null,
        };
        if (message is null) return;
        if (_seenPerfWarnings.Add(message))
            _warnings.Add(new CalcWarning("performance", message));
    }

    private static CalcError ArityError(Types.FunctionValue fn, int argumentCount, SourceSpan span)
    {
        var n = fn.Parameters.Length;
        var noun = n == 1 ? "argument" : "arguments";
        return new CalcError(
            ErrorKind.Arity, span,
            $"'{fn.Name}' requires {n} {noun}, got {argumentCount}",
            hint: Errors.ErrorHints.Arity);
    }

    // Build an Undefined CalcError for a name that is neither a user binding, a
    // constant, nor a builtin. The did-you-mean suggestion spans all four namespaces
    // (user bindings, constants, builtins, and higher-order names like map/filter/reduce/zipWith/sortBy).
    private static CalcError BuildUndefinedError(string name, SourceSpan span, Environment env)
    {
        var candidates = env.BoundNames
            .Concat(Constants.Names)
            .Concat(BuiltinFunctions.Names)
            .Concat(HigherOrderFunctions.Names);

        var best = StringDistance.Suggest(name, candidates);

        // DYM moves into the message (§13 inline form); hint is not used for this site.
        var message = best is null
            ? $"undefined name '{name}'"
            : $"undefined name '{name}'; did you mean '{best}'?";

        return new CalcError(ErrorKind.Undefined, span, message, suggestion: best);
    }

    // Build an Undefined CalcError for the call-position specifically, using "unknown function"
    // wording per spec §13 line 1756 and the P5-002 observable.
    private static CalcError BuildUnknownFunctionError(string name, SourceSpan span, Environment env)
    {
        var candidates = env.BoundNames
            .Concat(Constants.Names)
            .Concat(BuiltinFunctions.Names)
            .Concat(HigherOrderFunctions.Names);

        var best = StringDistance.Suggest(name, candidates);

        var message = best is null
            ? $"unknown function '{name}'"
            : $"unknown function '{name}'; did you mean '{best}'?";

        return new CalcError(ErrorKind.Undefined, span, message, suggestion: best);
    }

    // Evaluate the condition (which must be a boolean), then evaluate and return
    // ONLY the chosen branch — the untaken branch is never evaluated, so
    // `if true then 1 else 1/0` returns 1 without a division-by-zero error.
    private CalcValue EvaluateIf(IfExpr node, Environment env)
    {
        var condition = Evaluate(node.Condition, env);
        if (condition is not BooleanValue boolean)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Condition.Span,
                "if condition must be a boolean",
                hint: "use a comparison (e.g. x > 0) or a true/false value");
        }

        return Evaluate(boolean.Value ? node.Then : node.Else, env);
    }

    private CalcValue EvaluateUnary(UnaryOp node, Environment env)
    {
        var operand = Evaluate(node.Operand, env);
        return node.Op switch
        {
            UnaryOperator.Negate => NegatePreservingUnit(operand, node.OperatorSpan),
            UnaryOperator.Not => operand switch
            {
                BooleanValue b => new BooleanValue(!b.Value),
                _ => throw new CalcError(
                    ErrorKind.Type,
                    node.OperatorSpan,
                    "logical not requires a boolean operand",
                    hint: "'!' applies to true/false values, not numbers"),
            },
            _ => throw new InvalidOperationException($"unhandled unary operator {node.Op}"),
        };
    }

    // Negate the magnitude and preserve the unit dimension (D7: -(5 m) → -5 m).
    private static CalcValue NegatePreservingUnit(CalcValue operand, SourceSpan operatorSpan)
    {
        var negated = operand switch
        {
            IntegerValue i => NegateInteger(i.Value),
            ScalarValue { Binary64Value: { } d } s =>
                (CalcValue)new ScalarValue(-s.Value, s.IsFloat, -d),
            ScalarValue s => (CalcValue)new ScalarValue(-s.Value, s.IsFloat),
            DualValue { Binary64Value: { } bv, Binary64Deriv: { } bd } d =>
                new DualValue(-d.Value, -d.Deriv, -bv, -bd),
            DualValue d => new DualValue(-d.Value, -d.Deriv),
            UncertainValue { Binary64Value: { } bv, Binary64Error: { } be } u =>
                new UncertainValue(-u.Value, u.Error, u.IsFloat, -bv, be),
            UncertainValue u => new UncertainValue(-u.Value, u.Error, u.IsFloat),
            ComplexValue { Binary64Real: { } real, Binary64Imaginary: { } imaginary } c =>
                CreateFloat64Complex(-real, -imaginary, operatorSpan),
            ComplexValue c => new ComplexValue(-c.Real, -c.Imaginary),
            NaNValue => new NaNValue(),          // -NaN is NaN (IEEE)
            BooleanValue => throw new CalcError(
                ErrorKind.Type,
                operatorSpan,
                "cannot negate a boolean",
                hint: "negation applies to numbers, not booleans"),
            StringValue => throw new CalcError(
                ErrorKind.Type,
                operatorSpan,
                "cannot negate a string",
                hint: "negation applies to numbers, not strings"),
            RecordValue or FunctionValue or PlotValue => throw new CalcError(
                ErrorKind.Type,
                operatorSpan,
                $"cannot negate a {TypeName.Of(operand)}",
                hint: "negation applies to numbers only"),
            _ => throw new InvalidOperationException($"non-numeric operand {operand.GetType().Name}"),
        };

        // Preserve the unit dimension on the negated result (D7).
        return operand.Unit is not null ? negated with { Unit = operand.Unit } : negated;
    }

    // Scale a numeric value by a decimal factor (used for unit-scale conversion in
    // additive arithmetic, e.g. converting m to km before addition). Returns a
    // ScalarValue when the result is non-integer, otherwise preserves IntegerValue.
    private static CalcValue ScaleValue(CalcValue value, decimal factor)
    {
        if (value is DualValue dual)
        {
            if (dual is { Binary64Value: { } bv, Binary64Deriv: { } bd })
            {
                return DualMath.CreateFloat64Dual(
                    bv * (double)factor,
                    bd * (double)factor,
                    SourceSpan.None);
            }

            return new DualValue(dual.Value * factor, dual.Deriv * factor);
        }

        if (value is UncertainValue uncertain)
        {
            if (uncertain is { Binary64Value: { } bv, Binary64Error: { } be })
            {
                return DualMath.CreateFloat64Uncertain(
                    bv * (double)factor,
                    be * Math.Abs((double)factor),
                    SourceSpan.None);
            }

            return new UncertainValue(
                uncertain.Value * factor,
                uncertain.Error * Math.Abs(factor),
                uncertain.IsFloat);
        }

        if (value is ScalarValue { Binary64Value: { } binary } scalar)
        {
            return CreateFloat64(
                binary * (double)factor,
                scalar.IsFloat,
                SourceSpan.None);
        }

        var magnitude = ToDecimal(value) * factor;
        // Preserve integer typing only when the factor is exactly 1 (no-op).
        // Any other factor produces a decimal, so treat as scalar.
        if (factor == 1m && value is IntegerValue)
        {
            return value;
        }

        return new ScalarValue(
            magnitude,
            IsFloat: value is ScalarValue { IsFloat: true });
    }

    private static CalcValue ScaleAndOffsetValue(CalcValue value, decimal factor, decimal offset)
    {
        if (offset == 0m)
        {
            return ScaleValue(value, factor);
        }

        if (value is DualValue dual)
        {
            // NEVER add temperature offset to the derivative!
            if (dual is { Binary64Value: { } bv, Binary64Deriv: { } bd })
            {
                return DualMath.CreateFloat64Dual(
                    bv * (double)factor + (double)offset,
                    bd * (double)factor,
                    SourceSpan.None);
            }

            return new DualValue(dual.Value * factor + offset, dual.Deriv * factor);
        }

        if (value is UncertainValue uncertain)
        {
            // NEVER add temperature offset to the uncertainty!
            if (uncertain is { Binary64Value: { } bv, Binary64Error: { } be })
            {
                return DualMath.CreateFloat64Uncertain(
                    bv * (double)factor + (double)offset,
                    be * Math.Abs((double)factor),
                    SourceSpan.None);
            }

            return new UncertainValue(
                uncertain.Value * factor + offset,
                uncertain.Error * Math.Abs(factor),
                uncertain.IsFloat);
        }

        if (value is ScalarValue { Binary64Value: { } binary } scalar)
        {
            return CreateFloat64(
                binary * (double)factor + (double)offset,
                scalar.IsFloat,
                SourceSpan.None);
        }

        var magnitude = ToDecimal(value) * factor + offset;
        return new ScalarValue(
            magnitude,
            IsFloat: value is ScalarValue { IsFloat: true });
    }

    private static (UnitDimension? Unit, decimal RightFactor) CombineModuloUnits(
        UnitDimension? left, UnitDimension? right, SourceSpan operatorSpan)
    {
        if (left is { Offset: not 0m } || right is { Offset: not 0m })
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "modulo is not defined on offset temperature scales",
                hint: "use a temperature difference (deltaC, deltaF) or convert to kelvin first");
        }

        return Units.UnitArithmetic.CombineAdditive(left, right, isAdd: false, operatorSpan);
    }

    private static decimal SnapTemperatureResidual(decimal value, decimal referenceScale)
    {
        var tolerance = 1e-24m * Math.Max(1m, referenceScale);
        if (Math.Abs(value) <= tolerance)
        {
            return 0m;
        }

        if (value >= decimal.MinValue / 2m && value <= decimal.MaxValue / 2m)
        {
            var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
            if (Math.Abs(value - rounded) <= tolerance)
            {
                return rounded;
            }
        }

        return value;
    }

    // Negation overflows only at long.MinValue (no positive counterpart); promote it
    // to a decimal scalar to match the integer-arithmetic overflow contract.
    private static CalcValue NegateInteger(long value)
    {
        try
        {
            return new IntegerValue(checked(-value));
        }
        catch (OverflowException)
        {
            return new ScalarValue(-(decimal)value);
        }
    }

    // && / ||: evaluate the left operand (must be boolean), then short-circuit.
    //   false && _  => false      true  || _  => true
    // Otherwise the result is the right operand, which must also be a boolean.
    private CalcValue EvaluateLogical(BinaryOp node, Environment env)
    {
        var left = RequireBoolean(Evaluate(node.Left, env), node.OperatorSpan);

        // Short-circuit: && stops on a false left; || stops on a true left.
        // The right operand is not evaluated (or type-checked) in either of these cases.
        if (node.Op == BinaryOperator.And && !left)
        {
            return new BooleanValue(false);
        }

        if (node.Op == BinaryOperator.Or && left)
        {
            return new BooleanValue(true);
        }

        // The result is decided by the right operand (also required to be a boolean).
        var right = RequireBoolean(Evaluate(node.Right, env), node.OperatorSpan);
        return new BooleanValue(right);
    }

    // Coerce a logical operand to bool, or raise a type error at the operator span.
    private static bool RequireBoolean(CalcValue value, SourceSpan operatorSpan) => value switch
    {
        BooleanValue b => b.Value,
        _ => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "logical operators require boolean operands",
            hint: "use a comparison (e.g. x > 0) or a true/false value"),
    };

    private CalcValue EvaluateBinary(BinaryOp node, Environment env)
    {
        // Logical operators short-circuit: the right operand is evaluated only when
        // the left does not already decide the result. This must run before the eager
        // evaluation below so `false && (1/0 == 0)` never touches the division.
        if (node.Op is BinaryOperator.And or BinaryOperator.Or)
        {
            return EvaluateLogical(node, env);
        }

        var left = Evaluate(node.Left, env);
        var right = Evaluate(node.Right, env);

        // Phase 11 (P11-002): `val +- err` / `val ± err` Gaussian uncertainty constructor.
        if (node.Op == BinaryOperator.PlusMinus)
        {
            return DualMath.MakeUncertain(left, right, node.OperatorSpan, _useFloat64);
        }

        // Relational operators yield a boolean and short-circuit the arithmetic
        // paths below. Equality (==/!=) compares numbers by value and booleans by
        // value; ordering (< <= > >=) is numbers-only. Type mismatches raise
        // ErrorKind.Type — this is what turns the chained `(1 < 2) < 3` into the
        // documented comparison-chaining error (spec §1474).
        if (node.Op is BinaryOperator.Eq or BinaryOperator.Ne
            or BinaryOperator.Lt or BinaryOperator.Le
            or BinaryOperator.Gt or BinaryOperator.Ge)
        {
            return EvaluateRelational(node.Op, left, right, node.OperatorSpan);
        }

        // Matrix arithmetic (engineering §5.3): M * M = matmul; M * scalar / scalar * M and
        // M / scalar = broadcast; dotted ops (.* ./ .^ .+ .-) are shape-checked elementwise.
        // A matrix combined with a vector under '*' is a DimensionMismatch (no auto-promotion).
        // Routed before the vector guard so a MatrixValue never falls through to the scalar/
        // ToDecimalOperand path.
        if (left is MatrixValue || right is MatrixValue)
        {
            return EvaluateMatrixBinary(left, right, node.Op, node.OperatorSpan);
        }

        // Vector arithmetic: + - * / are elementwise (vector⊕vector, length-checked) or
        // scalar-broadcast (scalar⊕vector, vector⊕scalar). Any other binary operator on a
        // vector operand is a type error (^ % and friends are undefined on vectors here, and
        // raising a modelled error keeps the always-runnable contract instead of crashing in
        // ToDecimalOperand). Dotted operators (.* ./ .^), matrix matmul, the dot product, and
        // unit-bearing vectors are deferred (P3-002 scope / P3-019).
        if (left is VectorValue || right is VectorValue)
        {
            if (node.Op is BinaryOperator.Add or BinaryOperator.Sub
                or BinaryOperator.Mul or BinaryOperator.Div)
            {
                return EvaluateVectorBinary(left, right, node.Op, node.OperatorSpan);
            }

            if (node.Op is BinaryOperator.DotMul or BinaryOperator.DotDiv or BinaryOperator.DotPow
                or BinaryOperator.DotAdd or BinaryOperator.DotSub)
            {
                return EvaluateElementwise(left, right, node.Op, node.OperatorSpan, _complex, _strict);
            }

            throw new CalcError(
                ErrorKind.Type,
                node.OperatorSpan,
                $"operator '{OperatorText(node.Op)}' is not defined on vectors",
                hint: "vectors support elementwise + - and scalar broadcasting for + - * /");
        }

        // Dotted/elementwise operators (.* ./ .^ .+ .-) are defined only on vector
        // and matrix operands; those cases were fully dispatched by the matrix and
        // vector guards above. Reaching here means both operands are scalar-family
        // values — raise a modelled type error rather than falling through to
        // IntegerArithmetic/DecimalArithmeticChecked, whose operator switches would
        // otherwise throw an internal InvalidOperationException (programmer-bug leak)
        // for inputs such as `2 .* 3`. Runs before the NaN short-circuit so that
        // e.g. `NaN .* 2` is a type error, not NaN.
        if (node.Op is BinaryOperator.DotMul or BinaryOperator.DotDiv or BinaryOperator.DotPow
            or BinaryOperator.DotAdd or BinaryOperator.DotSub)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.OperatorSpan,
                $"operator '{OperatorText(node.Op)}' requires a vector or matrix operand",
                hint: "elementwise operators (.* ./ .^ .+ .-) apply to vectors and matrices, not scalars");
        }

        // String type guard: a string operand in arithmetic is always a type error
        // (spec §12: "strings cannot participate in arithmetic"), with NO exception
        // for NaN operands. This MUST run before the NaN dominance short-circuit
        // below, so that `"a" + NaN` raises ErrorKind.Type rather than returning NaN.
        // Calling ToDecimalOperand on a StringValue surfaces the CalcError immediately.
        if (left is StringValue)
        {
            ToDecimalOperand(left, node.OperatorSpan);
        }

        if (right is StringValue)
        {
            ToDecimalOperand(right, node.OperatorSpan);
        }

        // Boolean type guard: a boolean operand in arithmetic is always a type error.
        // This MUST run before ANY unit-dimension combination logic so that e.g.
        // `true + 5 m` raises ErrorKind.Type (not ErrorKind.UnitMismatch). Without
        // this guard the additive unit check (`CombineAdditive(null, m, ...)`) fires
        // first and incorrectly reports a unit mismatch instead of a type error.
        // Mirrors the string guard above; also protects the additive (`+`/`-`), Mul,
        // Div, Pow, and Mod paths uniformly — so a type error is NEVER masked by a
        // unit-mismatch error regardless of which operator is in play.
        if (left is BooleanValue)
        {
            ToDecimalOperand(left, node.OperatorSpan);
        }

        if (right is BooleanValue)
        {
            ToDecimalOperand(right, node.OperatorSpan);
        }

        if (left is RecordValue or FunctionValue or PlotValue)
        {
            ToDecimalOperand(left, node.OperatorSpan);
        }

        if (right is RecordValue or FunctionValue or PlotValue)
        {
            ToDecimalOperand(right, node.OperatorSpan);
        }

        // NaN dominates arithmetic: any arithmetic operator with a NaN operand yields
        // NaN, regardless of the other operand. This runs BEFORE the division and modulo
        // zero-guards so `NaN / 0` → NaN (IEEE: an operand that is already not-a-number
        // has no division to reject). Relational operators are handled above with their
        // own IEEE rules, so they never reach here.
        //
        // P2-015: the result unit is no longer dropped. CombineNaNUnit mirrors the
        // per-operator unit combination the non-NaN branches below use, so a NaN operand
        // never silently drops a unit (spec §12/§"Special Values") and a genuine
        // incompatible-unit combination still raises UnitMismatch (e.g. `NaN m + 5 s`).
        if (left is NaNValue || right is NaNValue)
        {
            return new NaNValue { Unit = CombineNaNUnit(left, right, node.Op, node.OperatorSpan) };
        }

        // Phase 11 (P11-001 / P11-002): forward-mode dual numbers & Gaussian uncertainty propagation.
        if (left is DualValue || right is DualValue)
        {
            return DualMath.ApplyDualBinary(left, right, node.Op, node.OperatorSpan, _useFloat64, _units);
        }

        if (left is UncertainValue || right is UncertainValue)
        {
            return DualMath.ApplyUncertainBinary(left, right, node.Op, node.OperatorSpan, _useFloat64, _units);
        }

        // Complex arithmetic and promotion: if either operand is complex, run the
        // operation in the complex domain (the real operand is promoted to a+0i).
        // This must be hoisted ABOVE the Div/Mod/Pow guards so that a complex
        // operand does not reach ToDecimalOperand (which would throw a programmer-bug
        // InvalidOperationException on an unhandled ComplexValue). Covers + - * /
        // for ComplexValue (spec §12). Mod and Pow on complex raise ErrorKind.Domain.
        // The unit channel is combined IN PARALLEL with the numeric arithmetic using
        // the same UnitArithmetic helpers as the real paths (spec §6).
        if (left is ComplexValue || right is ComplexValue)
        {
            var complexResult = (_useFloat64 || HasBinary64(left) || HasBinary64(right))
                ? ComplexArithmeticFloat64(
                    ToFloat64Complex(left, node.OperatorSpan),
                    ToFloat64Complex(right, node.OperatorSpan),
                    node.Op,
                    node.OperatorSpan)
                : ComplexArithmetic(
                    ToComplex(left, node.OperatorSpan),
                    ToComplex(right, node.OperatorSpan),
                    node.Op,
                    node.OperatorSpan);

            return CombineComplexUnit(left, right, node.Op, node.OperatorSpan, complexResult);
        }

        // The alternate engine (or any operand carrying a Binary64Value, e.g. sub-decimal
        // CODATA constants like phys.h) shares all dispatch, type, unit, and error checks
        // above, then performs real scalar arithmetic in IEEE-754 binary64.
        if (_useFloat64 || HasBinary64(left) || HasBinary64(right))
        {
            return EvaluateFloat64Binary(left, right, node.Op, node.OperatorSpan);
        }

        // Division is never integer division: it always yields a decimal scalar.
        if (node.Op == BinaryOperator.Div)
        {
            // Unit check FIRST: incompatible dimensions raise before we inspect divisor.
            var (divUnit, divFixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: -1, node.OperatorSpan, _units);

            var divisor = ToDecimalOperand(right, node.OperatorSpan);
            if (divisor == 0m)
            {
                throw new CalcError(
                    ErrorKind.DivisionByZero,
                    node.OperatorSpan,
                    "division by zero",
                    hint: "check that the divisor is non-zero");
            }

            var divResult = new ScalarValue(
                ToDecimalOperand(left, node.OperatorSpan) / divisor * divFixup, IsFloat: true);
            var divFinal = divResult with { Unit = divUnit };
            // P5-007: strict underflow advisory — non-fatal warning when result rounds to zero.
            WarnIfUnderflow(divFinal, left, right, node.Op);
            return divFinal;
        }

        // Floored modulo: result takes the sign of the divisor (spec §5).
        // Reconcile compatible non-offset units and preserve the left unit.
        if (node.Op == BinaryOperator.Mod)
        {
            ToDecimalOperand(left, node.OperatorSpan);
            var divisor = ToDecimalOperand(right, node.OperatorSpan);
            var (modUnit, rightFactor) = CombineModuloUnits(left.Unit, right.Unit, node.OperatorSpan);
            if (divisor == 0m)
            {
                throw new CalcError(
                    ErrorKind.DivisionByZero,
                    node.OperatorSpan,
                    "modulo by zero",
                    hint: "check that the divisor is non-zero");
            }

            var effectiveRight = rightFactor == 1m ? right : ScaleValue(right, rightFactor);
            return Modulo(left, effectiveRight) with { Unit = modUnit };
        }

        // Power: a negative exponent yields a float; otherwise an exact integer
        // (promoted to a scalar on long overflow). Unit check runs before numeric dispatch.
        if (node.Op == BinaryOperator.Pow)
        {
            // Validate operand types before delegating (booleans must not reach Power).
            ToDecimalOperand(left, node.OperatorSpan);
            var expValue = ToDecimalOperand(right, node.OperatorSpan);

            // Unit-dimension check: raises UnitMismatch for non-integer or unit-bearing exponent.
            var powUnit = Units.UnitArithmetic.CombinePower(
                left.Unit, right.Unit, expValue, node.OperatorSpan);

            var powResult = Power(left, right, node.OperatorSpan, _complex, _strict);
            var powFinal = powResult with { Unit = powUnit };
            // P5-007: strict underflow advisory.
            WarnIfUnderflow(powFinal, left, right, node.Op);
            return powFinal;
        }

        // Additive operators + and -: unit check first (may raise UnitMismatch),
        // then the numeric path with the scale-adjusted right operand.
        if (node.Op is BinaryOperator.Add or BinaryOperator.Sub)
        {
            var isAdd = node.Op == BinaryOperator.Add;

            // Temperature rule (spec §6): absolute±difference→absolute, absolute−absolute→
            // difference, absolute+absolute→error. Returns null when no absolute temperature
            // is involved → fall through to the generic additive path (unchanged for all
            // non-temperature units, deltaC, and K).
            var tempAdd = Units.TemperatureRules.ApplyAdditive(
                left.Unit, right.Unit, isAdd, node.OperatorSpan, _units);

            var (addUnit, rightFactor, rightOffset) = tempAdd is { } t
                ? (t.Unit, t.RightScaleFactor, t.RightOffset)
                : Units.UnitArithmetic.CombineAdditive(left.Unit, right.Unit, isAdd, node.OperatorSpan) switch
                {
                    var (u, f) => (u, f, 0m),
                };

            // When scales or offsets differ, pre-transform the right operand before numeric add/sub.
            // Same-scale/zero-offset leaves the integer path untouched.
            var effectiveRight = rightFactor == 1m && rightOffset == 0m
                ? right
                : ScaleAndOffsetValue(right, rightFactor, rightOffset);
            var addResult = IntegerOrDecimalArithmetic(left, effectiveRight, node.Op, node.OperatorSpan);
            if (rightOffset != 0m && addResult is ScalarValue scalarAdd)
            {
                var snapped = SnapTemperatureResidual(
                    scalarAdd.Value,
                    Math.Abs(ToDecimal(left)) + Math.Abs(ToDecimal(effectiveRight)));
                addResult = scalarAdd with { Value = snapped };
            }

            return addResult with { Unit = addUnit };
        }

        // Multiplication: unit check first, then numeric path.
        if (node.Op == BinaryOperator.Mul)
        {
            // Temperature rule (spec §6): scaling an absolute temperature by a
            // dimensionless value is meaningless → reject. Difference units and all
            // other products fall through unchanged.
            Units.TemperatureRules.RejectIfScalingAbsolute(left.Unit, right.Unit, node.OperatorSpan);

            var (mulUnit, mulFixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: +1, node.OperatorSpan, _units);

            var mulResult = IntegerOrDecimalArithmetic(left, right, node.Op, node.OperatorSpan);
            // When full dimension cancellation occurs (mulUnit == null), the residual scale
            // ratio is returned as mulFixup (e.g. inverted_km × m → fixup = 0.001).
            // Apply it to the magnitude, mirroring the Div path.
            var mulScaled = mulFixup == 1m ? mulResult : ScaleValue(mulResult, mulFixup);
            var mulFinal = mulScaled with { Unit = mulUnit };
            // P5-007: strict underflow advisory — non-fatal warning when result rounds to zero.
            WarnIfUnderflow(mulFinal, left, right, node.Op);
            return mulFinal;
        }

        // Two integers stay integer-typed unless the result overflows long.
        if (left is IntegerValue leftInt && right is IntegerValue rightInt)
        {
            return IntegerArithmetic(leftInt.Value, rightInt.Value, node.Op, node.OperatorSpan);
        }

        // Any scalar operand promotes both to decimal. Booleans raise a type error here.
        return new ScalarValue(DecimalArithmeticChecked(
            ToDecimalOperand(left, node.OperatorSpan),
            ToDecimalOperand(right, node.OperatorSpan),
            node.Op,
            node.OperatorSpan));
    }

    private CalcValue EvaluateFloat64Binary(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
    {
        var a = ToFloat64Operand(left, operatorSpan);
        var b = ToFloat64Operand(right, operatorSpan);
        var isFloat = left is ScalarValue { IsFloat: true }
            || right is ScalarValue { IsFloat: true }
            || op is BinaryOperator.Div or BinaryOperator.Pow;

        if (op == BinaryOperator.Div)
        {
            var (unit, fixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: -1, operatorSpan, _units);
            if (b == 0d)
            {
                throw new CalcError(
                    ErrorKind.DivisionByZero,
                    operatorSpan,
                    "division by zero",
                    hint: "check that the divisor is non-zero");
            }

            var result = CreateFloat64(a / b * (double)fixup, isFloat: true, operatorSpan)
                with
            {
                Unit = unit,
            };
            WarnIfUnderflow(result, left, right, op);
            return result;
        }

        if (op == BinaryOperator.Mod)
        {
            var (modUnit, rightFactor) = CombineModuloUnits(left.Unit, right.Unit, operatorSpan);
            if (b == 0d)
            {
                throw new CalcError(
                    ErrorKind.DivisionByZero,
                    operatorSpan,
                    "modulo by zero",
                    hint: "check that the divisor is non-zero");
            }

            var scaledB = b * (double)rightFactor;
            return CreateFloat64(a - Math.Floor(a / scaledB) * scaledB, isFloat, operatorSpan)
                with
            {
                Unit = modUnit,
            };
        }

        if (op == BinaryOperator.Pow)
        {
            var exponent = Float64ExponentAsDecimal(b, operatorSpan);
            var unit = Units.UnitArithmetic.CombinePower(
                left.Unit, right.Unit, exponent, operatorSpan);

            if (a < 0d && b != Math.Truncate(b))
            {
                if (!_complex || _strict)
                {
                    throw new CalcError(ErrorKind.Domain, operatorSpan,
                        "a negative base with a fractional exponent requires complex mode",
                        hint: "enable complex mode (--complex on) or omit --strict");
                }

                var promoted = Float64ComplexPow(a, b, operatorSpan);
                return promoted with { Unit = unit };
            }

            var result = CreateFloat64(Math.Pow(a, b), isFloat: true, operatorSpan)
                with
            {
                Unit = unit,
            };
            WarnIfUnderflow(result, left, right, op);
            return result;
        }

        if (op is BinaryOperator.Add or BinaryOperator.Sub)
        {
            var isAdd = op == BinaryOperator.Add;
            var temperature = Units.TemperatureRules.ApplyAdditive(
                left.Unit, right.Unit, isAdd, operatorSpan, _units);
            var (unit, rightFactor, rightOffset) = temperature is { } t
                ? (t.Unit, t.RightScaleFactor, t.RightOffset)
                : Units.UnitArithmetic.CombineAdditive(
                    left.Unit, right.Unit, isAdd, operatorSpan) switch
                {
                    var (u, f) => (u, f, 0m),
                };
            double magnitude;
            if (rightOffset != 0m)
            {
                // Cross-scale absolute temperature subtraction: compute in decimal scale/offset
                // if representable, or double fallback, avoiding 1e-15 ULP artifacts around 0.
                var adjusted = b * (double)rightFactor + (double)rightOffset;
                magnitude = isAdd ? a + adjusted : a - adjusted;
                if (Math.Abs(magnitude) < 1e-12 * Math.Max(1d, Math.Abs(a) + Math.Abs(adjusted)))
                {
                    magnitude = 0d;
                }
            }
            else
            {
                var adjustedRight = b * (double)rightFactor;
                magnitude = isAdd ? a + adjustedRight : a - adjustedRight;
            }

            return CreateFloat64(magnitude, isFloat, operatorSpan) with { Unit = unit };
        }

        if (op == BinaryOperator.Mul)
        {
            Units.TemperatureRules.RejectIfScalingAbsolute(
                left.Unit, right.Unit, operatorSpan);
            var (unit, fixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: +1, operatorSpan, _units);
            var result = CreateFloat64(a * b * (double)fixup, isFloat, operatorSpan)
                with
            {
                Unit = unit,
            };
            WarnIfUnderflow(result, left, right, op);
            return result;
        }

        throw new InvalidOperationException($"non-arithmetic operator {op} in float64 path");
    }

    private static decimal Float64ExponentAsDecimal(double value, SourceSpan operatorSpan)
    {
        try
        {
            return (decimal)value;
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow,
                operatorSpan,
                "exponent exceeds the supported unit-algebra range");
        }
    }

    // -------------------------------------------------------------------------
    // P5-007: strict-mode float-underflow advisory (spec §1534, §1562).
    // decimal has no denormals, so "underflow" = a Mul/Div/Pow result that rounds
    // to exactly zero from two non-zero operands. The warning is non-fatal: the
    // zero result is still returned; exit code stays 0. Only active in strict mode.
    // -------------------------------------------------------------------------

    private void WarnIfUnderflow(CalcValue result, CalcValue left, CalcValue right, BinaryOperator op)
    {
        if (!_strict) return;
        if (op is not (BinaryOperator.Mul or BinaryOperator.Div or BinaryOperator.Pow)) return;
        if (IsZeroMagnitude(result) && !IsZeroMagnitude(left) && !IsZeroMagnitude(right))
        {
            _warnings.Add(new Errors.CalcWarning("underflow", "result underflowed to zero"));
        }
    }

    // Checks whether the numeric magnitude of a value is exactly zero.
    // Returns false for complex/vector/matrix/NaN/boolean — only scalars trigger the underflow rule.
    private static bool IsZeroMagnitude(CalcValue v) => v switch
    {
        IntegerValue i => i.Value == 0,
        ScalarValue { Binary64Value: { } d } => d == 0d,
        ScalarValue s => s.Value == 0m,
        _ => false,
    };

    // P2-015: the unit a NaN-dominated binary result carries. Mirrors the per-operator unit
    // combination of the non-NaN branches above so a NaN operand never silently drops a unit
    // nor suppresses a genuine UnitMismatch.
    //   - Additive (+/-): result adopts left.Unit ?? right.Unit. The full additive
    //     compatibility check (including the temperature rules) only runs when BOTH operands
    //     carry a unit — CombineAdditive itself treats "one side null" as an unconditional
    //     mismatch, which would wrongly reject `NaN + 5 m` (spec: NaN + x → NaN, §"Special
    //     Values"). See AdditiveNaNUnit.
    //   - Multiplicative (*): combine dimension vectors exactly like the non-NaN '*' path,
    //     including the absolute-temperature scaling rejection.
    //   - Div: same CombineMultiplicative call the non-NaN Div path uses (sign: -1); this
    //     runs before the divisor is inspected, so `NaN / 0` still short-circuits to NaN
    //     here rather than reaching the DivisionByZero guard.
    //   - Pow: mirrors the non-NaN unit check via CombinePower. The exponent-unit-nullity
    //     check runs unconditionally — even when the exponent itself is NaN — so a
    //     unit-bearing NaN exponent (e.g. `5 ^ NaN kg`) still raises UnitMismatch exactly
    //     like the non-NaN control `5 ^ 2 m` does (P2-015 review finding #1). Only the
    //     magnitude-dependent integer-exponent check is skipped when the exponent is NaN,
    //     since a decimal value cannot be extracted from a NaN operand. See PowNaNUnit.
    //   - Mod (and anything else): unit-dropping, matching the non-NaN Modulo path, which
    //     also keeps `NaN % 0 → NaN` rather than reaching the modulo-by-zero guard.
    private UnitDimension? CombineNaNUnit(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan) => op switch
        {
            BinaryOperator.Add or BinaryOperator.Sub =>
                AdditiveNaNUnit(left.Unit, right.Unit, op == BinaryOperator.Add, operatorSpan),
            BinaryOperator.Mul => MultiplicativeNaNUnit(left.Unit, right.Unit, operatorSpan),
            BinaryOperator.Div => Units.UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: -1, operatorSpan, _units).Unit,
            BinaryOperator.Pow => PowNaNUnit(left.Unit, right, operatorSpan),
            _ => null, // Mod (and any future arithmetic operator): unit-dropping.
        };

    // Additive result unit for a NaN operand (see CombineNaNUnit remarks). A mismatch is
    // only checked when BOTH sides carry a unit; a bare NaN adopts whichever unit the other
    // side has, so `NaN + 5 m` and `5 m + NaN` both succeed as `NaN m`.
    private UnitDimension? AdditiveNaNUnit(
        UnitDimension? left, UnitDimension? right, bool isAdd, SourceSpan operatorSpan)
    {
        if (left is null || right is null)
        {
            return left ?? right;
        }

        var tempAdd = Units.TemperatureRules.ApplyAdditive(left, right, isAdd, operatorSpan, _units);
        return tempAdd is { } t
            ? t.Unit
            : Units.UnitArithmetic.CombineAdditive(left, right, isAdd, operatorSpan).Unit;
    }

    // Multiplicative result unit for a NaN operand. Rejects scaling an absolute temperature,
    // matching the non-NaN '*' path (RejectIfScalingAbsolute throws or returns false; the
    // return value is discarded exactly as the non-NaN Mul branch above does).
    private UnitDimension? MultiplicativeNaNUnit(
        UnitDimension? left, UnitDimension? right, SourceSpan operatorSpan)
    {
        Units.TemperatureRules.RejectIfScalingAbsolute(left, right, operatorSpan);
        return Units.UnitArithmetic.CombineMultiplicative(
            left, right, sign: +1, operatorSpan, _units).Unit;
    }

    // Power result unit for a NaN operand (see CombineNaNUnit remarks; P2-015 review
    // finding #1). UnitArithmetic.CombinePower checks the exponent's unit-nullity BEFORE
    // it ever reads the exponent's magnitude, so that check runs unconditionally here too
    // — even when the exponent operand is NaN — otherwise a unit-bearing NaN exponent
    // (e.g. `5 ^ NaN kg`) would silently suppress a genuine UnitMismatch that the non-NaN
    // control `5 ^ 2 m` already raises. A NaN exponent's magnitude cannot be extracted
    // (ToDecimalOperand throws for NaNValue), so a dummy 0m stands in for it; CombinePower
    // never reads exponentValue before throwing when the exponent carries a unit, so 0m is
    // inert there. When the exponent is dimensionless, 0m makes CombinePower treat it as
    // `base^0` (always dimensionless), which reproduces the pre-fix "drop the unit" result
    // for a dimensionless NaN exponent (`5 ^ NaN`, `NaN ^ 2`, `2 ^ NaN`, `(5 m) ^ NaN` all
    // unaffected). A non-NaN exponent uses its real extracted value, unchanged from before.
    private UnitDimension? PowNaNUnit(UnitDimension? leftUnit, CalcValue right, SourceSpan operatorSpan) =>
        Units.UnitArithmetic.CombinePower(
            leftUnit,
            right.Unit,
            right is NaNValue ? 0m : ToDecimalOperand(right, operatorSpan),
            operatorSpan);

    private static CalcValue IntegerArithmetic(long left, long right, BinaryOperator op, SourceSpan operatorSpan)
    {
        try
        {
            var result = checked(op switch
            {
                BinaryOperator.Add => left + right,
                BinaryOperator.Sub => left - right,
                BinaryOperator.Mul => left * right,
                _ => throw new InvalidOperationException($"non-integer operator {op} in integer path"),
            });
            return new IntegerValue(result);
        }
        catch (OverflowException)
        {
            // Integer overflowed long range: promote to decimal scalar. Two long values
            // can produce a product beyond decimal.MaxValue (≈7.9e28) — for example
            // long.MinValue^2 ≈ 8.5e37 — so route through DecimalArithmeticChecked so
            // that a subsequent decimal overflow is also surfaced as a user error.
            return new ScalarValue(DecimalArithmeticChecked(left, right, op, operatorSpan));
        }
    }

    // Compute integer-or-decimal arithmetic for + - * without unit attachment.
    // Chooses the integer path when both operands are IntegerValue; otherwise falls
    // back to decimal. Used by the unit-aware Add/Mul paths to share the numeric logic.
    private static CalcValue IntegerOrDecimalArithmetic(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
    {
        if (left is IntegerValue li && right is IntegerValue ri)
        {
            return IntegerArithmetic(li.Value, ri.Value, op, operatorSpan);
        }

        return new ScalarValue(DecimalArithmeticChecked(
            ToDecimalOperand(left, operatorSpan),
            ToDecimalOperand(right, operatorSpan),
            op,
            operatorSpan));
    }

    // Division of two numeric values: always a float ScalarValue (spec "Numeric Type
    // Promotion"), with a zero divisor raised as DivisionByZero at the operator span.
    // Dimensionless — vectors carry no unit this slice (unit-bearing vectors are P3-019),
    // so the unit channel handled by the scalar Div branch is intentionally absent here.
    private static CalcValue DivideScalars(CalcValue left, CalcValue right, SourceSpan operatorSpan)
    {
        var divisor = ToDecimalOperand(right, operatorSpan);
        if (divisor == 0m)
        {
            throw new CalcError(
                ErrorKind.DivisionByZero,
                operatorSpan,
                "division by zero",
                hint: "check that the divisor is non-zero");
        }

        return new ScalarValue(ToDecimalOperand(left, operatorSpan) / divisor, IsFloat: true);
    }

    // Apply one of the four vector-supported operators (+ - * /) to a pair of scalar-ish
    // element values, reusing the canonical scalar arithmetic so integer-vs-float typing,
    // the .0 display contract, division-by-zero, NaN propagation, and the non-numeric Type
    // error are identical to scalar arithmetic. Caller guarantees op is one of + - * /.
    private static CalcValue ApplyScalarBinary(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan,
        bool useFloat64 = false)
    {
        // NaN dominance, mirroring EvaluateBinary. Vector/matrix elements are dimensionless
        // (the shared unit lives on the container, which runs the unit-mismatch check before
        // delegating here), so left.Unit ?? right.Unit is null today; kept for structural
        // consistency with the scalar path and for future per-element units (P3-019).
        if (left is NaNValue || right is NaNValue)
        {
            return new NaNValue { Unit = left.Unit ?? right.Unit };
        }

        if (left is DualValue || right is DualValue)
        {
            return DualMath.ApplyDualElementBinary(left, right, op, operatorSpan, useFloat64);
        }

        if (left is UncertainValue || right is UncertainValue)
        {
            return DualMath.ApplyUncertainElementBinary(left, right, op, operatorSpan, useFloat64);
        }

        if (useFloat64 || HasBinary64(left) || HasBinary64(right))
        {
            return ApplyFloat64Element(left, right, op, operatorSpan);
        }

        return op switch
        {
            BinaryOperator.Add or BinaryOperator.Sub or BinaryOperator.Mul
                => IntegerOrDecimalArithmetic(left, right, op, operatorSpan),
            BinaryOperator.Div => DivideScalars(left, right, operatorSpan),
            _ => throw new InvalidOperationException(
                $"operator {op} is not a vector elementwise operator"),
        };
    }

    private static CalcValue ApplyFloat64Element(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
    {
        var a = ToFloat64Operand(left, operatorSpan);
        var b = ToFloat64Operand(right, operatorSpan);
        var isFloat = left is ScalarValue { IsFloat: true }
            || right is ScalarValue { IsFloat: true }
            || op is BinaryOperator.Div or BinaryOperator.Pow;

        if (op == BinaryOperator.Div && b == 0d)
        {
            throw new CalcError(
                ErrorKind.DivisionByZero,
                operatorSpan,
                "division by zero",
                hint: "check that the divisor is non-zero");
        }

        var result = op switch
        {
            BinaryOperator.Add => a + b,
            BinaryOperator.Sub => a - b,
            BinaryOperator.Mul => a * b,
            BinaryOperator.Div => a / b,
            BinaryOperator.Pow => Math.Pow(a, b),
            _ => throw new InvalidOperationException(
                $"operator {op} is not a float64 element operator"),
        };
        return CreateFloat64(result, isFloat, operatorSpan);
    }

    // Elementwise vector arithmetic with scalar broadcasting (spec §7, engineering §5.3).
    //   V ⊕ V  → elementwise for + and -; unequal lengths raise DimensionMismatch.
    //            V ⊕ V for * and / is a type error this slice (use '.*' / 'dot', deferred).
    //   S ⊕ V  → broadcast the scalar over every element.
    //   V ⊕ S  → broadcast the scalar over every element.
    // Each element pair is combined by ApplyScalarBinary, so per-element typing and errors
    // match scalar arithmetic exactly. Per-element units (none arise yet) flow through
    // ApplyScalarBinary; a unit on the vector itself is never produced by the parser (P3-019).
    private CalcValue EvaluateVectorBinary(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
    {
        if (left is VectorValue lv && right is VectorValue rv)
        {
            // Vector⊕vector is elementwise only for + and -. * and / between two vectors are
            // ambiguous (dot vs matmul vs elementwise .*) and deferred — raise a clear type error.
            if (op is not (BinaryOperator.Add or BinaryOperator.Sub))
            {
                throw new CalcError(
                    ErrorKind.Type,
                    operatorSpan,
                    $"operator '{OperatorText(op)}' between two vectors is not defined",
                    hint: "use '.*' for elementwise multiply or 'dot' for the dot product (coming soon)");
            }

            if (lv.Elements.Length != rv.Elements.Length)
            {
                throw new CalcError(
                    ErrorKind.DimensionMismatch,
                    operatorSpan,
                    $"cannot apply '{OperatorText(op)}' to vectors of length "
                    + $"{lv.Elements.Length} and {rv.Elements.Length}",
                    hint: "elementwise operations require vectors of the same length");
            }

            // Unit compatibility per the scalar +/- rule (spec §6, §7). Reuses CombineAdditive
            // so vector⊕vector and scalar⊕scalar share ONE unit-mismatch path. Result adopts
            // the left vector's unit; the right vector is pre-scaled to the left's scale.
            var (resultUnit, rightFactor) = Units.UnitArithmetic.CombineAdditive(
                lv.Unit, rv.Unit, isAdd: op == BinaryOperator.Add, operatorSpan);

            var builder = ImmutableArray.CreateBuilder<CalcValue>(lv.Elements.Length);
            for (var i = 0; i < lv.Elements.Length; i++)
            {
                // NaN dominates regardless; skip scaling it (ToDecimal(NaN) would throw).
                var rightElem = rightFactor == 1m || rv.Elements[i] is NaNValue
                    ? rv.Elements[i]
                    : ScaleValue(rv.Elements[i], rightFactor);
                builder.Add(ApplyScalarBinary(
                    lv.Elements[i], rightElem, op, operatorSpan, _useFloat64));
            }

            return resultUnit is { } u
                ? new VectorValue(builder.MoveToImmutable()) { Unit = u }
                : new VectorValue(builder.MoveToImmutable());
        }

        // Exactly one operand is a vector → broadcast the other operand across every element.
        // The cast is safe: the caller's guard guarantees exactly one side is `VectorValue`.
        // The other operand may be any non-vector `CalcValue`; non-numeric types
        // (`MatrixValue`, `ComplexValue`, etc.) raise a type error inside `ApplyScalarBinary`.
        var (vector, scalar, vectorOnLeft) = left is VectorValue v
            ? (v, right, true)
            : ((VectorValue)right, left, false);

        UnitDimension? broadcastResultUnit;
        var magnitudeFixup = 1m;
        var effectiveScalar = scalar;
        if (op is BinaryOperator.Add or BinaryOperator.Sub)
        {
            var scalarFactor = 1m;
            (broadcastResultUnit, scalarFactor) = Units.UnitArithmetic.CombineAdditive(
                vector.Unit, scalar.Unit, isAdd: op == BinaryOperator.Add, operatorSpan);
            if (scalarFactor != 1m && scalar is not NaNValue)
            {
                effectiveScalar = ScaleValue(scalar, scalarFactor);
            }
        }
        else if (op is BinaryOperator.Mul or BinaryOperator.Div)
        {
            (broadcastResultUnit, magnitudeFixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit,
                right.Unit,
                sign: op == BinaryOperator.Mul ? +1 : -1,
                operatorSpan,
                _units);
        }
        else if (op == BinaryOperator.Pow)
        {
            broadcastResultUnit = CombineBroadcastPowerUnit(
                left, right, vector, scalar, vectorOnLeft, operatorSpan);
        }
        else
        {
            broadcastResultUnit = vector.Unit;
        }

        var outBuilder = ImmutableArray.CreateBuilder<CalcValue>(vector.Elements.Length);
        foreach (var element in vector.Elements)
        {
            // Preserve operand order so non-commutative ops (-, /) broadcast correctly:
            //   [a] - s → a - s ;  s - [a] → s - a.
            var (l, r) = vectorOnLeft
                ? (element, effectiveScalar)
                : (effectiveScalar, element);
            var output = op == BinaryOperator.Pow
                ? ApplyElementBinary(
                    l, r, op, operatorSpan, _complex, _strict, _useFloat64)
                : ApplyScalarBinary(l, r, op, operatorSpan, _useFloat64);
            if (magnitudeFixup != 1m && output is not NaNValue)
            {
                output = ScaleValue(output, magnitudeFixup);
            }

            outBuilder.Add(output);
        }

        return new VectorValue(outBuilder.MoveToImmutable()) { Unit = broadcastResultUnit };
    }

    private static UnitDimension? CombineBroadcastPowerUnit(
        CalcValue left,
        CalcValue right,
        VectorValue vector,
        CalcValue scalar,
        bool vectorOnLeft,
        SourceSpan operatorSpan)
    {
        if (vectorOnLeft)
        {
            return Units.UnitArithmetic.CombinePower(
                vector.Unit,
                scalar.Unit,
                UnitExponent(scalar, operatorSpan),
                operatorSpan);
        }

        if (vector.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "the exponent must be dimensionless; a unit-bearing vector exponent is not representable",
                hint: "use a dimensionless exponent vector");
        }

        if (scalar.Unit is null)
        {
            return null;
        }

        if (vector.Elements.IsEmpty)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "cannot infer one result unit from an empty exponent vector",
                hint: "raise a unit-bearing scalar to one integer scalar exponent");
        }

        var exponent = UnitExponent(vector.Elements[0], operatorSpan);
        if (vector.Elements.Skip(1).Any(
                element => UnitExponent(element, operatorSpan) != exponent))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "a unit-bearing scalar raised to different vector exponents would have heterogeneous units",
                hint: "use one shared integer exponent");
        }

        return Units.UnitArithmetic.CombinePower(
            left.Unit, right.Unit, exponent, operatorSpan);
    }

    private static decimal UnitExponent(CalcValue value, SourceSpan span)
    {
        if (value is ScalarValue { Binary64Value: { } binary })
        {
            if (!double.IsFinite(binary) || binary < (double)decimal.MinValue
                || binary > (double)decimal.MaxValue)
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    "the exponent is outside the representable unit-power range");
            }

            return (decimal)binary;
        }

        return ToDecimalOperand(value, span);
    }

    // Dispatch matrix binary operations. Dotted ops go to EvaluateElementwise; '*' on two
    // matrices does matmul; '*' with a vector raises DimensionMismatch; '*' or '/' with a
    // scalar broadcasts. Any other operator on a matrix is a modelled type error.
    private CalcValue EvaluateMatrixBinary(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
    {
        // Dotted operators: shape-checked elementwise with scalar broadcast.
        if (op is BinaryOperator.DotMul or BinaryOperator.DotDiv or BinaryOperator.DotPow
                or BinaryOperator.DotAdd or BinaryOperator.DotSub)
        {
            return EvaluateElementwise(left, right, op, operatorSpan, _complex, _strict);
        }

        if (op == BinaryOperator.Mul)
        {
            if (left is MatrixValue lm && right is MatrixValue rm)
            {
                return MatrixMultiply(lm, rm, operatorSpan);
            }

            if (left is VectorValue || right is VectorValue)
            {
                throw new CalcError(
                    ErrorKind.DimensionMismatch,
                    operatorSpan,
                    "'*' is matrix multiply; a matrix and a vector have incompatible shapes",
                    hint: "use '.*' for elementwise, or reshape the vector into a matrix");
            }

            // M * scalar or scalar * M → broadcast.
            return BroadcastMatrixScalar(
                left, right, op, operatorSpan, _complex, _strict, _useFloat64);
        }

        if (op == BinaryOperator.Div
            && left is MatrixValue && right is not (MatrixValue or VectorValue))
        {
            // M / scalar → broadcast (scalar / M is undefined).
            return BroadcastMatrixScalar(
                left, right, op, operatorSpan, _complex, _strict, _useFloat64);
        }

        throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            $"operator '{OperatorText(op)}' is not defined on matrices",
            hint: "matrices support '*' (matmul) and elementwise '.* ./ .^ .+ .-'");
    }

    // Naive O(n³) matrix multiply (engineering §12 item 2). Inner dimensions must agree.
    private CalcValue MatrixMultiply(MatrixValue a, MatrixValue b, SourceSpan operatorSpan)
    {
        if (a.Cols != b.Rows)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch,
                operatorSpan,
                $"cannot multiply a {a.Rows}×{a.Cols} matrix by a {b.Rows}×{b.Cols} matrix",
                hint: "the left matrix's column count must equal the right matrix's row count");
        }

        var (resultUnit, magnitudeFixup) = Units.UnitArithmetic.CombineMultiplicative(
            a.Unit, b.Unit, sign: +1, operatorSpan, _units);
        var useFloat64MatMul = _useFloat64 || HasBinary64(a) || HasBinary64(b);

        // Packed numeric fast paths (cache-friendly i-k-j traversal, zero per-cell boxing).
        if (a.IsPackedNumeric && b.IsPackedNumeric)
        {
            var rows = a.Rows;
            var inner = a.Cols;
            var cols = b.Cols;

            if (!useFloat64MatMul && a.TryGetPackedInt64Span(out var ai64) && b.TryGetPackedInt64Span(out var bi64)
                && !a.HasNaN && !b.HasNaN)
            {
                try
                {
                    var result = new long[rows * cols];
                    checked
                    {
                        for (var i = 0; i < rows; i++)
                        {
                            var aRow = i * inner;
                            var cRow = i * cols;
                            for (var k = 0; k < inner; k++)
                            {
                                var aik = ai64[aRow + k];
                                if (aik == 0L)
                                {
                                    continue;
                                }

                                var bRow = k * cols;
                                for (var j = 0; j < cols; j++)
                                {
                                    result[cRow + j] += aik * bi64[bRow + j];
                                }
                            }
                        }
                    }

                    return FinalizeMatrixUnit(
                        MatrixValue.WrapInt64s(rows, cols, result),
                        resultUnit,
                        magnitudeFixup,
                        operatorSpan);
                }
                catch (OverflowException)
                {
                    // Fall through to decimal packed matmul below.
                }
            }

            if (useFloat64MatMul)
            {
                var aFlat = ExtractPackedFloat64Flat(a);
                var bFlat = ExtractPackedFloat64Flat(b);
                var isFloat = (a.IsPackedDecimal || a.IsPackedFloat64 ? a.PackedIsFloat : false)
                    || (b.IsPackedDecimal || b.IsPackedFloat64 ? b.PackedIsFloat : false);
                var result = new double[rows * cols];
                for (var i = 0; i < rows; i++)
                {
                    var aRow = i * inner;
                    var cRow = i * cols;
                    for (var k = 0; k < inner; k++)
                    {
                        var aik = aFlat[aRow + k];
                        var bRow = k * cols;
                        for (var j = 0; j < cols; j++)
                        {
                            result[cRow + j] += aik * bFlat[bRow + j];
                        }
                    }
                }

                for (var idx = 0; idx < result.Length; idx++)
                {
                    var v = result[idx];
                    if (double.IsInfinity(v))
                    {
                        throw new CalcError(
                            ErrorKind.Overflow,
                            operatorSpan,
                            "result exceeds representable range",
                            hint: "the float64 engine rejects Infinity; reduce the input magnitude");
                    }

                    if (v == 0d)
                    {
                        result[idx] = 0d;
                    }
                }

                return FinalizeMatrixUnit(
                    MatrixValue.WrapFloat64s(rows, cols, result, isFloat),
                    resultUnit,
                    magnitudeFixup,
                    operatorSpan);
            }

            if (!a.HasNaN && !b.HasNaN)
            {
                var aFlat = ExtractPackedDecimalFlat(a);
                var bFlat = ExtractPackedDecimalFlat(b);
                var isFloat = (a.IsPackedDecimal && a.PackedIsFloat)
                    || (b.IsPackedDecimal && b.PackedIsFloat);
                var result = new decimal[rows * cols];
                try
                {
                    for (var i = 0; i < rows; i++)
                    {
                        var aRow = i * inner;
                        var cRow = i * cols;
                        for (var k = 0; k < inner; k++)
                        {
                            var aik = aFlat[aRow + k];
                            if (aik == 0m)
                            {
                                continue;
                            }

                            var bRow = k * cols;
                            for (var j = 0; j < cols; j++)
                            {
                                result[cRow + j] += aik * bFlat[bRow + j];
                            }
                        }
                    }
                }
                catch (OverflowException)
                {
                    throw new CalcError(
                        ErrorKind.Overflow,
                        operatorSpan,
                        "matrix multiplication overflowed decimal range");
                }

                return FinalizeMatrixUnit(
                    MatrixValue.WrapDecimals(rows, cols, result, isFloat),
                    resultUnit,
                    magnitudeFixup,
                    operatorSpan);
            }
        }

        var elems = ImmutableArray.CreateBuilder<CalcValue>(a.Rows * b.Cols);
        var hasSpecialMatMul = (!a.IsPackedNumeric && a.Elements.Any(e => e is ComplexValue or DualValue or UncertainValue))
            || (!b.IsPackedNumeric && b.Elements.Any(e => e is ComplexValue or DualValue or UncertainValue));
        if (useFloat64MatMul && !hasSpecialMatMul)
        {
            for (var i = 0; i < a.Rows; i++)
            {
                for (var j = 0; j < b.Cols; j++)
                {
                    var accumulator = 0d;
                    var isFloat = false;
                    for (var k = 0; k < a.Cols; k++)
                    {
                        var left = a.At(i, k);
                        var right = b.At(k, j);
                        accumulator += ToFloat64Operand(left, operatorSpan)
                            * ToFloat64Operand(right, operatorSpan);
                        isFloat |= left is ScalarValue { IsFloat: true }
                            || right is ScalarValue { IsFloat: true };
                    }

                    elems.Add(CreateFloat64(accumulator, isFloat, operatorSpan));
                }
            }

            return FinalizeMatrixUnit(
                MatrixValue.FromElements(a.Rows, b.Cols, elems.MoveToImmutable()),
                resultUnit,
                magnitudeFixup,
                operatorSpan);
        }

        for (var i = 0; i < a.Rows; i++)
        {
            for (var j = 0; j < b.Cols; j++)
            {
                CalcValue acc = new IntegerValue(0);
                for (var k = 0; k < a.Cols; k++)
                {
                    var prod = ApplyElementBinary(a.At(i, k), b.At(k, j), BinaryOperator.Mul, operatorSpan, useFloat64: useFloat64MatMul);
                    acc = ApplyElementBinary(acc, prod, BinaryOperator.Add, operatorSpan, useFloat64: useFloat64MatMul);
                }

                elems.Add(acc);
            }
        }

        return FinalizeMatrixUnit(
            MatrixValue.FromElements(a.Rows, b.Cols, elems.MoveToImmutable()),
            resultUnit,
            magnitudeFixup,
            operatorSpan);
    }

    private static double[] ExtractPackedFloat64Flat(MatrixValue m)
    {
        if (m.TryGetPackedFloat64Span(out var f64))
        {
            return f64.ToArray();
        }

        var dst = new double[m.Count];
        var hasNaN = m.HasNaN;
        if (m.TryGetPackedDecimalSpan(out var dec))
        {
            for (var i = 0; i < dec.Length; i++)
            {
                dst[i] = hasNaN && m.IsNaNAt(i) ? double.NaN : (double)dec[i];
            }

            return dst;
        }

        var i64 = m.AsInt64Span();
        for (var i = 0; i < i64.Length; i++)
        {
            dst[i] = hasNaN && m.IsNaNAt(i) ? double.NaN : i64[i];
        }

        return dst;
    }

    private static decimal[] ExtractPackedDecimalFlat(MatrixValue m)
    {
        if (m.TryGetPackedDecimalSpan(out var dec))
        {
            return dec.ToArray();
        }

        var dst = new decimal[m.Count];
        if (m.TryGetPackedInt64Span(out var i64))
        {
            for (var i = 0; i < i64.Length; i++)
            {
                dst[i] = i64[i];
            }

            return dst;
        }

        var f64 = m.AsFloat64Span();
        for (var i = 0; i < f64.Length; i++)
        {
            dst[i] = (decimal)f64[i];
        }

        return dst;
    }

    private static MatrixValue FinalizeMatrixUnit(
        MatrixValue matrix, UnitDimension? unit, decimal magnitudeFixup, SourceSpan span = default)
    {
        if (magnitudeFixup == 1m)
        {
            return matrix with { Unit = unit };
        }

        if (matrix.TryGetPackedFloat64Span(out var f64))
        {
            var dst = new double[f64.Length];
            var dFactor = (double)magnitudeFixup;
            for (var i = 0; i < f64.Length; i++)
            {
                var v = f64[i];
                if (double.IsNaN(v))
                {
                    dst[i] = double.NaN;
                }
                else
                {
                    var scaled = v * dFactor;
                    if (!double.IsFinite(scaled))
                    {
                        throw new CalcError(ErrorKind.Overflow, span, "result exceeds representable range");
                    }

                    dst[i] = scaled;
                }
            }

            return MatrixValue.WrapFloat64s(matrix.Rows, matrix.Cols, dst, matrix.PackedIsFloat) with { Unit = unit };
        }

        if (matrix.TryGetPackedDecimalSpan(out var dec))
        {
            var dst = new decimal[dec.Length];
            var hasNaN = matrix.HasNaN;
            for (var i = 0; i < dec.Length; i++)
            {
                if (!hasNaN || !matrix.IsNaNAt(i))
                {
                    dst[i] = dec[i] * magnitudeFixup;
                }
            }

            return MatrixValue.FromDecimals(
                matrix.Rows,
                matrix.Cols,
                System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                matrix.PackedIsFloat,
                matrix.NaNBits,
                matrix.NaNCount) with
            {
                Unit = unit,
            };
        }

        if (matrix.TryGetPackedInt64Span(out var i64))
        {
            var dst = new decimal[i64.Length];
            var hasNaN = matrix.HasNaN;
            for (var i = 0; i < i64.Length; i++)
            {
                if (!hasNaN || !matrix.IsNaNAt(i))
                {
                    dst[i] = i64[i] * magnitudeFixup;
                }
            }

            return MatrixValue.FromDecimals(
                matrix.Rows,
                matrix.Cols,
                System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                isFloat: false,
                matrix.NaNBits,
                matrix.NaNCount) with
            {
                Unit = unit,
            };
        }

        var elements = matrix.Elements
            .Select(element => element is NaNValue
                ? element
                : ScaleValue(element, magnitudeFixup))
            .ToImmutableArray();
        return MatrixValue.FromElements(matrix.Rows, matrix.Cols, elements) with { Unit = unit };
    }

    // Broadcast a scalar across all elements of a matrix, preserving operand order for
    // non-commutative ops (M / s vs s / M). Each element is processed via ApplyElementBinary.
    // complex/strict are threaded through to PowerElement for the P5-007 domain-error gate.
    private CalcValue BroadcastMatrixScalar(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan,
        bool complex = true, bool strict = false, bool useFloat64 = false)
    {
        var (matrix, scalar, matrixOnLeft) = left is MatrixValue m
            ? (m, right, true)
            : ((MatrixValue)right, left, false);

        UnitDimension? resultUnit;
        var magnitudeFixup = 1m;
        var effectiveScalar = scalar;
        if (op is BinaryOperator.Add or BinaryOperator.Sub
            or BinaryOperator.DotAdd or BinaryOperator.DotSub)
        {
            var scalarFactor = 1m;
            (resultUnit, scalarFactor) = Units.UnitArithmetic.CombineAdditive(
                matrix.Unit,
                scalar.Unit,
                isAdd: op is BinaryOperator.Add or BinaryOperator.DotAdd,
                operatorSpan);
            if (scalarFactor != 1m && scalar is not NaNValue)
            {
                effectiveScalar = ScaleValue(scalar, scalarFactor);
            }
        }
        else if (op is BinaryOperator.Mul or BinaryOperator.Div
            or BinaryOperator.DotMul or BinaryOperator.DotDiv)
        {
            (resultUnit, magnitudeFixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit,
                right.Unit,
                sign: op is BinaryOperator.Mul or BinaryOperator.DotMul ? +1 : -1,
                operatorSpan,
                _units);
        }
        else if (op is BinaryOperator.Pow or BinaryOperator.DotPow)
        {
            resultUnit = CombineMatrixBroadcastPowerUnit(
                left, right, matrix, scalar, matrixOnLeft, operatorSpan);
        }
        else
        {
            resultUnit = matrix.Unit;
        }

        if (matrix.IsPackedNumeric
            && effectiveScalar is IntegerValue or ScalarValue
            && op is BinaryOperator.Add or BinaryOperator.Sub or BinaryOperator.Mul or BinaryOperator.Div
                or BinaryOperator.DotAdd or BinaryOperator.DotSub or BinaryOperator.DotMul or BinaryOperator.DotDiv)
        {
            return BroadcastPackedMatrixScalar(
                matrix, effectiveScalar, matrixOnLeft, op, resultUnit, magnitudeFixup,
                operatorSpan, useFloat64 || HasBinary64(matrix) || HasBinary64(effectiveScalar));
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(matrix.Count);
        for (var i = 0; i < matrix.Count; i++)
        {
            var element = matrix.ElementAt(i);
            var (l, r) = matrixOnLeft
                ? (element, effectiveScalar)
                : (effectiveScalar, element);

            var output = ApplyElementBinary(
                l, r, op, operatorSpan, complex, strict, useFloat64);
            if (magnitudeFixup != 1m && output is not NaNValue)
            {
                output = ScaleValue(output, magnitudeFixup);
            }

            builder.Add(output);
        }

        return MatrixValue.FromElements(matrix.Rows, matrix.Cols, builder.MoveToImmutable()) with
        {
            Unit = resultUnit,
        };
    }

    private static MatrixValue BroadcastPackedMatrixScalar(
        MatrixValue matrix,
        CalcValue scalar,
        bool matrixOnLeft,
        BinaryOperator op,
        UnitDimension? resultUnit,
        decimal magnitudeFixup,
        SourceSpan operatorSpan,
        bool useFloat64)
    {
        var count = matrix.Count;
        var isDiv = op is BinaryOperator.Div or BinaryOperator.DotDiv;
        var isAdd = op is BinaryOperator.Add or BinaryOperator.DotAdd;
        var isSub = op is BinaryOperator.Sub or BinaryOperator.DotSub;
        var isFloat = isDiv
            || ((matrix.IsPackedDecimal || matrix.IsPackedFloat64) && matrix.PackedIsFloat)
            || scalar is ScalarValue { IsFloat: true };

        if (useFloat64)
        {
            var sVal = scalar switch
            {
                IntegerValue iv => (double)iv.Value,
                ScalarValue { Binary64Value: { } b } => b,
                ScalarValue sv => (double)sv.Value,
                _ => throw new InvalidOperationException("unexpected scalar"),
            };
            var src = ExtractPackedFloat64Flat(matrix);
            var dst = new double[count];
            var dFix = (double)magnitudeFixup;
            for (var i = 0; i < count; i++)
            {
                var mVal = src[i];
                if (double.IsNaN(mVal))
                {
                    dst[i] = double.NaN;
                    continue;
                }

                var l = matrixOnLeft ? mVal : sVal;
                var r = matrixOnLeft ? sVal : mVal;
                if (isDiv && r == 0d)
                {
                    throw new CalcError(ErrorKind.DivisionByZero, operatorSpan, "division by zero");
                }

                var v = isAdd ? l + r : isSub ? l - r : isDiv ? l / r : l * r;
                if (magnitudeFixup != 1m)
                {
                    v *= dFix;
                }

                if (!double.IsFinite(v))
                {
                    throw new CalcError(
                        ErrorKind.Overflow,
                        operatorSpan,
                        "result exceeds representable range",
                        hint: "the float64 engine rejects Infinity; reduce the input magnitude");
                }

                dst[i] = v == 0d ? 0d : v;
            }

            return MatrixValue.WrapFloat64s(matrix.Rows, matrix.Cols, dst, isFloat) with { Unit = resultUnit };
        }

        // Exact int64 fast path when both operands are int64 and op is not div.
        if (!isDiv && !isFloat && magnitudeFixup == 1m && matrix.TryGetPackedInt64Span(out var mi64) && scalar is IntegerValue siv)
        {
            try
            {
                var sLong = siv.Value;
                var dst = new long[count];
                var hasNaN = matrix.HasNaN;
                checked
                {
                    for (var i = 0; i < count; i++)
                    {
                        if (hasNaN && matrix.IsNaNAt(i))
                        {
                            continue;
                        }

                        var l = matrixOnLeft ? mi64[i] : sLong;
                        var r = matrixOnLeft ? sLong : mi64[i];
                        dst[i] = isAdd ? l + r : isSub ? l - r : l * r;
                    }
                }

                return MatrixValue.FromInt64s(
                    matrix.Rows,
                    matrix.Cols,
                    System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                    matrix.NaNBits,
                    matrix.NaNCount) with
                {
                    Unit = resultUnit,
                };
            }
            catch (OverflowException)
            {
                // Fall through to decimal path below.
            }
        }

        var sDec = scalar is IntegerValue iv2 ? (decimal)iv2.Value : ((ScalarValue)scalar).Value;
        var mDec = ExtractPackedDecimalFlat(matrix);
        var dDst = new decimal[count];
        var mHasNaN = matrix.HasNaN;
        try
        {
            for (var i = 0; i < count; i++)
            {
                if (mHasNaN && matrix.IsNaNAt(i))
                {
                    continue;
                }

                var l = matrixOnLeft ? mDec[i] : sDec;
                var r = matrixOnLeft ? sDec : mDec[i];
                if (isDiv && r == 0m)
                {
                    throw new CalcError(ErrorKind.DivisionByZero, operatorSpan, "division by zero");
                }

                var v = isAdd ? l + r : isSub ? l - r : isDiv ? l / r : l * r;
                if (magnitudeFixup != 1m)
                {
                    v *= magnitudeFixup;
                }

                dDst[i] = v == 0m ? 0m : v;
            }
        }
        catch (OverflowException)
        {
            throw new CalcError(ErrorKind.Overflow, operatorSpan, "arithmetic overflow");
        }

        return MatrixValue.FromDecimals(
            matrix.Rows,
            matrix.Cols,
            System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dDst),
            isFloat,
            matrix.NaNBits,
            matrix.NaNCount) with
        {
            Unit = resultUnit,
        };
    }

    private static UnitDimension? CombineMatrixBroadcastPowerUnit(
        CalcValue left,
        CalcValue right,
        MatrixValue matrix,
        CalcValue scalar,
        bool matrixOnLeft,
        SourceSpan operatorSpan)
    {
        if (matrixOnLeft)
        {
            return Units.UnitArithmetic.CombinePower(
                matrix.Unit,
                scalar.Unit,
                UnitExponent(scalar, operatorSpan),
                operatorSpan);
        }

        if (matrix.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "the exponent must be dimensionless; a unit-bearing matrix exponent is not representable",
                hint: "use a dimensionless exponent matrix");
        }

        if (scalar.Unit is null)
        {
            return null;
        }

        if (matrix.Elements.IsEmpty)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "cannot infer one result unit from an empty exponent matrix",
                hint: "raise a unit-bearing scalar to one integer scalar exponent");
        }

        var exponent = UnitExponent(matrix.Elements[0], operatorSpan);
        if (matrix.Elements.Skip(1).Any(
                element => UnitExponent(element, operatorSpan) != exponent))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "a unit-bearing scalar raised to different matrix exponents would have heterogeneous units",
                hint: "use one shared integer exponent");
        }

        return Units.UnitArithmetic.CombinePower(
            left.Unit, right.Unit, exponent, operatorSpan);
    }

    // Shape-checked elementwise ops for the dotted operators (.* ./ .^ .+ .-), over
    // matrices and vectors, with scalar broadcast on either side. Both-collection requires
    // identical shape; a matrix mixed with a vector is a DimensionMismatch. Each element
    // pair flows through ApplyElementBinary.
    // complex/strict are threaded through to PowerElement for the P5-007 domain-error gate.
    private CalcValue EvaluateElementwise(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan,
        bool complex = true, bool strict = false)
    {
        switch (left, right)
        {
            case (MatrixValue lm, MatrixValue rm):
                if (lm.Rows != rm.Rows || lm.Cols != rm.Cols)
                {
                    throw new CalcError(
                        ErrorKind.DimensionMismatch, operatorSpan,
                        $"cannot apply '{OperatorText(op)}' to a {lm.Rows}×{lm.Cols} and a {rm.Rows}×{rm.Cols} matrix",
                        hint: "elementwise operations require matrices of the same shape");
                }

                UnitDimension? matrixResultUnit = null;
                var matrixRightFactor = 1m;
                var matrixMagnitudeFixup = 1m;
                if (op is BinaryOperator.DotAdd or BinaryOperator.DotSub)
                {
                    (matrixResultUnit, matrixRightFactor) =
                        Units.UnitArithmetic.CombineAdditive(
                            lm.Unit,
                            rm.Unit,
                            isAdd: op == BinaryOperator.DotAdd,
                            operatorSpan);
                }
                else if (op is BinaryOperator.DotMul or BinaryOperator.DotDiv)
                {
                    (matrixResultUnit, matrixMagnitudeFixup) =
                        Units.UnitArithmetic.CombineMultiplicative(
                            lm.Unit,
                            rm.Unit,
                            sign: op == BinaryOperator.DotMul ? +1 : -1,
                            operatorSpan,
                            _units);
                }
                else if (op == BinaryOperator.DotPow)
                {
                    matrixResultUnit = CombineMatrixElementwisePowerUnit(
                        lm.Unit, rm, operatorSpan);
                }

                if (lm.IsPackedNumeric && rm.IsPackedNumeric
                    && op is BinaryOperator.DotAdd or BinaryOperator.DotSub
                        or BinaryOperator.DotMul or BinaryOperator.DotDiv)
                {
                    return CombinePackedMatrixElementwise(
                        lm, rm, op, matrixResultUnit, matrixRightFactor, matrixMagnitudeFixup,
                        operatorSpan, _useFloat64 || HasBinary64(lm) || HasBinary64(rm));
                }

                var mBuilder = ImmutableArray.CreateBuilder<CalcValue>(lm.Count);
                for (var idx = 0; idx < lm.Count; idx++)
                {
                    var rightElem = rm.ElementAt(idx);
                    var rightElement = matrixRightFactor == 1m
                        || rightElem is NaNValue
                            ? rightElem
                            : ScaleValue(rightElem, matrixRightFactor);
                    var output = ApplyElementBinary(
                        lm.ElementAt(idx), rightElement, op, operatorSpan,
                        complex, strict, _useFloat64);
                    if (matrixMagnitudeFixup != 1m && output is not NaNValue)
                    {
                        output = ScaleValue(output, matrixMagnitudeFixup);
                    }

                    mBuilder.Add(output);
                }

                return MatrixValue.FromElements(lm.Rows, lm.Cols, mBuilder.MoveToImmutable()) with
                {
                    Unit = matrixResultUnit,
                };

            case (VectorValue lv, VectorValue rv):
                if (lv.Elements.Length != rv.Elements.Length)
                {
                    throw new CalcError(
                        ErrorKind.DimensionMismatch, operatorSpan,
                        $"cannot apply '{OperatorText(op)}' to vectors of length {lv.Elements.Length} and {rv.Elements.Length}",
                        hint: "elementwise operations require vectors of the same length");
                }

                return CombineVectorElementwise(lv, rv, op, operatorSpan, complex, strict);

            case (MatrixValue, _) when right is not VectorValue:
                return BroadcastMatrixScalar(
                    left, right, op, operatorSpan, complex, strict, _useFloat64);   // M .op scalar

            case (_, MatrixValue) when left is not VectorValue:
                return BroadcastMatrixScalar(
                    left, right, op, operatorSpan, complex, strict, _useFloat64);   // scalar .op M

            case (VectorValue, _) when right is not MatrixValue:
                return BroadcastVectorScalar(
                    left, right, op, operatorSpan, complex, strict, _useFloat64);   // V .op scalar

            case (_, VectorValue) when left is not MatrixValue:
                return BroadcastVectorScalar(
                    left, right, op, operatorSpan, complex, strict, _useFloat64);   // scalar .op V

            default:
                // Matrix mixed with vector under a dotted op → dimension mismatch.
                throw new CalcError(
                    ErrorKind.DimensionMismatch, operatorSpan,
                    $"cannot apply '{OperatorText(op)}' to a {TypeName.Of(left)} and a {TypeName.Of(right)}",
                    hint: "elementwise operations require matching collection shapes");
        }
    }

    private static MatrixValue CombinePackedMatrixElementwise(
        MatrixValue lm,
        MatrixValue rm,
        BinaryOperator op,
        UnitDimension? resultUnit,
        decimal rightFactor,
        decimal magnitudeFixup,
        SourceSpan operatorSpan,
        bool useFloat64)
    {
        var count = lm.Count;
        var isDiv = op == BinaryOperator.DotDiv;
        var isAdd = op == BinaryOperator.DotAdd;
        var isSub = op == BinaryOperator.DotSub;
        var isFloat = isDiv
            || ((lm.IsPackedDecimal || lm.IsPackedFloat64) && lm.PackedIsFloat)
            || ((rm.IsPackedDecimal || rm.IsPackedFloat64) && rm.PackedIsFloat);

        if (useFloat64)
        {
            var lFlat = ExtractPackedFloat64Flat(lm);
            var rFlat = ExtractPackedFloat64Flat(rm);
            var dst = new double[count];
            var dRight = (double)rightFactor;
            var dFix = (double)magnitudeFixup;
            for (var i = 0; i < count; i++)
            {
                var l = lFlat[i];
                var r = rFlat[i];
                if (double.IsNaN(l) || double.IsNaN(r))
                {
                    dst[i] = double.NaN;
                    continue;
                }

                if (rightFactor != 1m)
                {
                    r *= dRight;
                }

                if (isDiv && r == 0d)
                {
                    throw new CalcError(ErrorKind.DivisionByZero, operatorSpan, "division by zero");
                }

                var v = isAdd ? l + r : isSub ? l - r : isDiv ? l / r : l * r;
                if (magnitudeFixup != 1m)
                {
                    v *= dFix;
                }

                if (!double.IsFinite(v))
                {
                    throw new CalcError(
                        ErrorKind.Overflow,
                        operatorSpan,
                        "result exceeds representable range",
                        hint: "the float64 engine rejects Infinity; reduce the input magnitude");
                }

                dst[i] = v == 0d ? 0d : v;
            }

            return MatrixValue.WrapFloat64s(lm.Rows, lm.Cols, dst, isFloat) with { Unit = resultUnit };
        }

        if (!isDiv && !isFloat && rightFactor == 1m && magnitudeFixup == 1m
            && lm.TryGetPackedInt64Span(out var li64) && rm.TryGetPackedInt64Span(out var ri64))
        {
            try
            {
                var dst = new long[count];
                var anyNaN = lm.HasNaN || rm.HasNaN;
                ulong[]? nanBits = anyNaN ? new ulong[(count + 63) >> 6] : null;
                var nanCount = 0;
                checked
                {
                    for (var i = 0; i < count; i++)
                    {
                        if (anyNaN && (lm.IsNaNAt(i) || rm.IsNaNAt(i)))
                        {
                            nanBits![i >> 6] |= 1UL << (i & 63);
                            nanCount++;
                            continue;
                        }

                        var l = li64[i];
                        var r = ri64[i];
                        dst[i] = isAdd ? l + r : isSub ? l - r : l * r;
                    }
                }

                return MatrixValue.WrapInt64s(lm.Rows, lm.Cols, dst, nanBits, nanCount) with { Unit = resultUnit };
            }
            catch (OverflowException)
            {
                // Fall through to decimal path.
            }
        }

        var lDec = ExtractPackedDecimalFlat(lm);
        var rDec = ExtractPackedDecimalFlat(rm);
        var dDst = new decimal[count];
        var dAnyNaN = lm.HasNaN || rm.HasNaN;
        ulong[]? dNanBits = dAnyNaN ? new ulong[(count + 63) >> 6] : null;
        var dNanCount = 0;
        try
        {
            for (var i = 0; i < count; i++)
            {
                if (dAnyNaN && (lm.IsNaNAt(i) || rm.IsNaNAt(i)))
                {
                    dNanBits![i >> 6] |= 1UL << (i & 63);
                    dNanCount++;
                    continue;
                }

                var l = lDec[i];
                var r = rightFactor == 1m ? rDec[i] : rDec[i] * rightFactor;
                if (isDiv && r == 0m)
                {
                    throw new CalcError(ErrorKind.DivisionByZero, operatorSpan, "division by zero");
                }

                var v = isAdd ? l + r : isSub ? l - r : isDiv ? l / r : l * r;
                if (magnitudeFixup != 1m)
                {
                    v *= magnitudeFixup;
                }

                dDst[i] = v == 0m ? 0m : v;
            }
        }
        catch (OverflowException)
        {
            throw new CalcError(ErrorKind.Overflow, operatorSpan, "arithmetic overflow");
        }

        return MatrixValue.WrapDecimals(lm.Rows, lm.Cols, dDst, isFloat, dNanBits, dNanCount) with { Unit = resultUnit };
    }

    private static UnitDimension? CombineMatrixElementwisePowerUnit(
        UnitDimension? baseUnit,
        MatrixValue exponentMatrix,
        SourceSpan operatorSpan)
    {
        if (exponentMatrix.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "the exponent must be dimensionless");
        }

        if (baseUnit is null)
        {
            return null;
        }

        if (exponentMatrix.Elements.IsEmpty)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "cannot infer one result unit from an empty exponent matrix",
                hint: "use one integer scalar exponent");
        }

        var exponent = UnitExponent(exponentMatrix.Elements[0], operatorSpan);
        var result = Units.UnitArithmetic.CombinePower(
            baseUnit, exponentMatrix.Unit, exponent, operatorSpan);
        if (exponentMatrix.Elements.Skip(1).Any(
                element => UnitExponent(element, operatorSpan) != exponent))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "different elementwise exponents would produce heterogeneous matrix units",
                hint: "use one shared integer exponent for a unit-bearing matrix");
        }

        return result;
    }

    // P3-022: elementwise vector⊕vector for a DOTTED operator, computing the CONTAINER-level
    // result unit, mirroring EvaluateVectorBinary's non-dotted vv path (Evaluator.cs:1969-2014)
    // so dotted and non-dotted arithmetic share ONE unit-combination rule.
    //   .+ .-  -> CombineAdditive: equal dimensions required (UnitMismatch otherwise); result
    //             adopts the LEFT unit; right elements are pre-scaled to the left's scale.
    //   .* ./  -> CombineMultiplicative: exponent vectors add/subtract; derived-unit display
    //             normalization via the registry; a magnitude fix-up is folded in on full
    //             dimension cancellation (mirrors the scalar '*' path, Evaluator.cs:1824-1831).
    //   .^     -> unchanged, unit-less (unit-bearing base under .^ is out of scope here).
    private CalcValue CombineVectorElementwise(
        VectorValue lv, VectorValue rv, BinaryOperator op, SourceSpan operatorSpan,
        bool complex, bool strict)
    {
        UnitDimension? resultUnit = null;
        var rightFactor = 1m;      // additive: pre-scale right elements into the left's scale
        var magnitudeFixup = 1m;   // multiplicative: fold residual scale on full cancellation

        if (op is BinaryOperator.DotAdd or BinaryOperator.DotSub)
        {
            (resultUnit, rightFactor) = Units.UnitArithmetic.CombineAdditive(
                lv.Unit, rv.Unit, isAdd: op == BinaryOperator.DotAdd, operatorSpan);
        }
        else if (op is BinaryOperator.DotMul or BinaryOperator.DotDiv)
        {
            (resultUnit, magnitudeFixup) = Units.UnitArithmetic.CombineMultiplicative(
                lv.Unit, rv.Unit, sign: op == BinaryOperator.DotMul ? +1 : -1, operatorSpan, _units);
        }
        else if (op == BinaryOperator.DotPow)
        {
            resultUnit = CombineElementwisePowerUnit(lv.Unit, rv, operatorSpan);
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(lv.Elements.Length);
        for (var i = 0; i < lv.Elements.Length; i++)
        {
            // NaN dominates regardless; skip scaling it (ToDecimal(NaN) would throw).
            var rightElem = rightFactor == 1m || rv.Elements[i] is NaNValue
                ? rv.Elements[i]
                : ScaleValue(rv.Elements[i], rightFactor);

            var elem = ApplyElementBinary(
                lv.Elements[i], rightElem, op, operatorSpan,
                complex, strict, _useFloat64);

            if (magnitudeFixup != 1m && elem is not NaNValue)
            {
                elem = ScaleValue(elem, magnitudeFixup);
            }

            builder.Add(elem);
        }

        return resultUnit is { } u
            ? new VectorValue(builder.MoveToImmutable()) { Unit = u }
            : new VectorValue(builder.MoveToImmutable());
    }

    private static UnitDimension? CombineElementwisePowerUnit(
        UnitDimension? baseUnit,
        VectorValue exponentVector,
        SourceSpan operatorSpan)
    {
        if (exponentVector.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "the exponent must be dimensionless");
        }

        if (baseUnit is null)
        {
            return null;
        }

        if (exponentVector.Elements.IsEmpty)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "cannot infer one result unit from an empty exponent vector",
                hint: "use one integer scalar exponent");
        }

        var exponent = UnitExponent(exponentVector.Elements[0], operatorSpan);
        var result = Units.UnitArithmetic.CombinePower(
            baseUnit, exponentVector.Unit, exponent, operatorSpan);
        if (exponentVector.Elements.Skip(1).Any(
                element => UnitExponent(element, operatorSpan) != exponent))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "different elementwise exponents would produce heterogeneous collection units",
                hint: "use one shared integer exponent for a unit-bearing collection");
        }

        return result;
    }

    // Broadcast a scalar across all elements of a vector for a dotted operator.
    // Container units are combined once; elements remain dimensionless magnitudes.
    // complex/strict are threaded through to PowerElement for the P5-007 domain-error gate.
    private CalcValue BroadcastVectorScalar(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan,
        bool complex = true, bool strict = false, bool useFloat64 = false)
    {
        var (vector, scalar, vectorOnLeft) = left is VectorValue v
            ? (v, right, true)
            : ((VectorValue)right, left, false);

        UnitDimension? resultUnit;
        var magnitudeFixup = 1m;
        var effectiveScalar = scalar;
        if (op is BinaryOperator.DotAdd or BinaryOperator.DotSub)
        {
            var scalarFactor = 1m;
            (resultUnit, scalarFactor) = Units.UnitArithmetic.CombineAdditive(
                vector.Unit, scalar.Unit, isAdd: op == BinaryOperator.DotAdd, operatorSpan);
            if (scalarFactor != 1m && scalar is not NaNValue)
            {
                effectiveScalar = ScaleValue(scalar, scalarFactor);
            }
        }
        else if (op is BinaryOperator.DotMul or BinaryOperator.DotDiv)
        {
            (resultUnit, magnitudeFixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit,
                right.Unit,
                sign: op == BinaryOperator.DotMul ? +1 : -1,
                operatorSpan,
                _units);
        }
        else if (op == BinaryOperator.DotPow)
        {
            resultUnit = CombineBroadcastPowerUnit(
                left, right, vector, scalar, vectorOnLeft, operatorSpan);
        }
        else
        {
            resultUnit = vector.Unit;
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(vector.Elements.Length);
        foreach (var element in vector.Elements)
        {
            var (l, r) = vectorOnLeft
                ? (element, effectiveScalar)
                : (effectiveScalar, element);

            var output = ApplyElementBinary(
                l, r, op, operatorSpan, complex, strict, useFloat64);
            if (magnitudeFixup != 1m && output is not NaNValue)
            {
                output = ScaleValue(output, magnitudeFixup);
            }

            builder.Add(output);
        }

        return new VectorValue(builder.MoveToImmutable()) { Unit = resultUnit };
    }

    // Apply one elementwise operator to a pair of scalar-ish values. NaN dominates.
    // Dotted operators are mapped to their plain numeric counterparts for the arithmetic
    // path so integer/float typing, division-by-zero, and overflow match scalar arithmetic.
    // complex/strict are threaded through to PowerElement for the P5-007 domain-error gate.
    private static CalcValue ApplyElementBinary(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan,
        bool complex = true, bool strict = false, bool useFloat64 = false)
    {
        // NaN dominance, mirroring EvaluateBinary/ApplyScalarBinary — see the parity note
        // there. Elements reaching this method are dimensionless today.
        if (left is NaNValue || right is NaNValue)
        {
            return new NaNValue { Unit = left.Unit ?? right.Unit };
        }

        var plainOp = ToPlainOp(op);
        if (left is DualValue || right is DualValue)
        {
            return DualMath.ApplyDualElementBinary(left, right, plainOp, operatorSpan, useFloat64);
        }

        if (left is UncertainValue || right is UncertainValue)
        {
            return DualMath.ApplyUncertainElementBinary(left, right, plainOp, operatorSpan, useFloat64);
        }

        if (left is ComplexValue || right is ComplexValue)
        {
            if (useFloat64 || HasBinary64(left) || HasBinary64(right))
            {
                var leftComplex = ToFloat64Complex(left, operatorSpan);
                var rightComplex = ToFloat64Complex(right, operatorSpan);
                return ComplexArithmeticFloat64(leftComplex, rightComplex, plainOp, operatorSpan);
            }

            return ComplexArithmetic(ToComplex(left, operatorSpan), ToComplex(right, operatorSpan), plainOp, operatorSpan);
        }

        if ((useFloat64 || HasBinary64(left) || HasBinary64(right))
            && (plainOp != BinaryOperator.Pow
                || ToFloat64Operand(left, operatorSpan) >= 0d
                || ToFloat64Operand(right, operatorSpan)
                    == Math.Truncate(ToFloat64Operand(right, operatorSpan))))
        {
            return ApplyFloat64Element(left, right, plainOp, operatorSpan);
        }

        return op switch
        {
            BinaryOperator.Add or BinaryOperator.DotAdd
                or BinaryOperator.Sub or BinaryOperator.DotSub
                or BinaryOperator.Mul or BinaryOperator.DotMul
                => IntegerOrDecimalArithmetic(left, right, ToPlainOp(op), operatorSpan),
            BinaryOperator.Div or BinaryOperator.DotDiv
                => DivideScalars(left, right, operatorSpan),
            BinaryOperator.Pow or BinaryOperator.DotPow
                => PowerElement(left, right, operatorSpan, complex, strict),
            _ => throw new InvalidOperationException($"operator {op} is not an elementwise operator"),
        };
    }

    // Map a dotted operator to its plain numeric counterpart for elementwise arithmetic.
    private static BinaryOperator ToPlainOp(BinaryOperator op) => op switch
    {
        BinaryOperator.DotAdd => BinaryOperator.Add,
        BinaryOperator.DotSub => BinaryOperator.Sub,
        BinaryOperator.DotMul => BinaryOperator.Mul,
        BinaryOperator.DotDiv => BinaryOperator.Div,
        BinaryOperator.DotPow => BinaryOperator.Pow,
        _ => op, // Add, Sub, Mul, Div, Pow pass through unchanged
    };

    // Per-element power with a numeric-operand guard. Power's ToDecimal throws on
    // non-numerics as a programmer bug; validate here to surface a modelled Type error.
    // complex/strict are threaded through to enforce the P5-007 domain-error gate for
    // negative-base fractional exponents in element-wise (.^) operations.
    private static CalcValue PowerElement(
        CalcValue left, CalcValue right, SourceSpan operatorSpan,
        bool complex = true, bool strict = false)
    {
        ToDecimalOperand(left, operatorSpan);   // raises ErrorKind.Type on boolean/string
        ToDecimalOperand(right, operatorSpan);
        return Power(left, right, operatorSpan, complex, strict);
    }

    // Decimal +, -, * with overflow detected and modelled as a user-facing error.
    // Exceeding decimal's range (≈ 7.9e28) is calc's float-overflow point — there
    // is no IEEE Inf in the decimal engine (spec §1494, §1529).
    private static decimal DecimalArithmeticChecked(
        decimal left, decimal right, BinaryOperator op, SourceSpan operatorSpan)
    {
        try
        {
            return DecimalArithmetic(left, right, op);
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow,
                operatorSpan,
                "result exceeds representable range",
                hint: "the decimal engine caps magnitudes near 7.9e28");
        }
    }

    private static decimal DecimalArithmetic(decimal left, decimal right, BinaryOperator op) => op switch
    {
        BinaryOperator.Add => left + right,
        BinaryOperator.Sub => left - right,
        BinaryOperator.Mul => left * right,
        // Div never reaches here: EvaluateBinary returns early for division (with
        // the zero-guard) and the integer-overflow fallback only passes Add/Sub/Mul.
        // Keeping a single guarded source of truth for division.
        _ => throw new InvalidOperationException($"unhandled operator {op}"),
    };

    // Floored modulo: a - floor(a/b) * b. C#'s built-in % is truncated and does NOT
    // match — result here takes the sign of the divisor (spec §5).
    private static CalcValue Modulo(CalcValue left, CalcValue right)
    {
        var a = ToDecimal(left);
        var b = ToDecimal(right);
        var result = a - Math.Floor(a / b) * b;
        return left is IntegerValue && right is IntegerValue
            ? new IntegerValue((long)result)
            : new ScalarValue(result);
    }

    // Power: handles integer and fractional exponents.
    //
    // Fractional exponent path (expDec != truncate(expDec)):
    //   - Positive base: Math.Pow → re-tighten to integer (so 4^0.5 → 2, not 2.0).
    //   - Negative base: polar complex form (so (-1)^0.5 → 0+1i) when complex promotion
    //     is enabled and strict mode is off (P5-007 gate: spec §12, §1500, §1559). When
    //     complex is off or strict is on, this is a domain error.
    //
    // Integer exponent path: unchanged exact decimal path with int overflow guard.
    private static CalcValue Power(
        CalcValue left, CalcValue right, SourceSpan operatorSpan = default,
        bool complex = true, bool strict = false)
    {
        var baseDec = ToDecimal(left);
        var expDec = ToDecimal(right);

        // Non-integer exponent: leave the exact-integer path.
        if (expDec != Math.Truncate(expDec))
        {
            if (baseDec < 0m)
            {
                // P5-007: complex promotion is gated here, mirroring Sqrt. A negative base
                // with a fractional exponent promotes to complex iff complex-on AND not strict
                // (spec §12 §1500 §1559: strict implies no implicit complex promotion;
                // --complex off disables it outright). Raise Error[domain] otherwise.
                if (!complex || strict)
                {
                    throw new CalcError(ErrorKind.Domain, operatorSpan,
                        "a negative base with a fractional exponent requires complex mode",
                        hint: "enable complex mode (--complex on) or omit --strict");
                }

                // Negative base, fractional exponent → complex via polar form.
                return ComplexPow(baseDec, (double)expDec);
            }

            // Non-negative base: use Math.Pow and re-tighten (fixes latent truncation bug).
            return FromDoublePow(Math.Pow((double)baseDec, (double)expDec));
        }

        var exp = (long)expDec; // exponent is an exact integer

        if (exp < 0)
        {
            var denom = IntegerPow(baseDec, -exp); // base^|exp|
            return new ScalarValue(1m / denom, IsFloat: true);
        }

        var magnitude = IntegerPow(baseDec, exp); // 0^0 == 1 by empty product
        var bothIntegers = left is IntegerValue && right is IntegerValue;
        if (!bothIntegers)
        {
            return new ScalarValue(magnitude);
        }

        // Integer^non-negative-integer stays integer-typed unless it overflows long.
        return magnitude >= long.MinValue && magnitude <= long.MaxValue
            ? new IntegerValue((long)magnitude)
            : new ScalarValue(magnitude);
    }

    // Complex power via polar form: base^p = r^p · (cos(pθ) + i·sin(pθ)).
    // Used when the real base is negative and the exponent is fractional
    // (e.g. (-1)^0.5 → 0+1i). Each component is integer-snapped to suppress noise.
    private static CalcValue ComplexPow(decimal realBase, double exp)
    {
        var r = (double)Math.Abs(realBase);   // |base|
        var theta = realBase < 0m ? Math.PI : 0.0;  // arg of negative real = π
        var rp = Math.Pow(r, exp);
        var re = rp * Math.Cos(exp * theta);
        var im = rp * Math.Sin(exp * theta);
        return new ComplexValue(SnapToInteger(re), SnapToInteger(im));
    }

    // Re-tighten a double-backed power result: exact integers become IntegerValue;
    // fractional results become a float ScalarValue. Same idea as FromRoot in
    // BuiltinFunctions but inlined here to avoid a cross-module dependency.
    private static CalcValue FromDoublePow(double result)
    {
        var asDecimal = (decimal)result;
        var doubleIsInteger = result == Math.Truncate(result);
        var scale = (Decimal.GetBits(asDecimal)[3] >> 16) & 0xFF;
        var decimalIsWholeScale0 = scale == 0 && asDecimal == Math.Truncate(asDecimal);
        if ((doubleIsInteger || decimalIsWholeScale0)
            && asDecimal >= long.MinValue && asDecimal <= long.MaxValue)
        {
            return new IntegerValue((long)asDecimal);
        }

        return new ScalarValue(asDecimal, IsFloat: true);
    }

    // Delegate to the shared MathHelpers.SnapToInteger (eliminates duplication
    // with BuiltinFunctions; both are in Calc.Core so the internal helper is
    // accessible without breaching the module boundary).
    private static decimal SnapToInteger(double value) => MathHelpers.SnapToInteger(value);

    // base^exp for exp >= 0 via repeated multiplication (exact on decimal). 0^0 = 1.
    private static decimal IntegerPow(decimal baseValue, long exp)
    {
        var result = 1m;
        for (var i = 0L; i < exp; i++)
        {
            result *= baseValue;
        }

        return result;
    }

    // Promote any numeric value to a ComplexValue (a+0i) for complex arithmetic.
    // A boolean, string, or other non-numeric type raises a type error anchored at the operator.
    private static ComplexValue ToComplex(CalcValue value, SourceSpan operatorSpan) => value switch
    {
        ComplexValue c => c,
        IntegerValue i => new ComplexValue(i.Value, 0m),
        ScalarValue s => new ComplexValue(s.Value, 0m),
        BooleanValue => throw new CalcError(
            ErrorKind.Type, operatorSpan,
            "arithmetic operands must be numbers, not booleans"),
        StringValue => throw new CalcError(
            ErrorKind.Type, operatorSpan,
            "arithmetic operands must be numbers, not strings"),
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };

    private static ComplexValue ToFloat64Complex(
        CalcValue value, SourceSpan operatorSpan) => value switch
        {
            ComplexValue { Binary64Real: not null, Binary64Imaginary: not null } complex => complex,
            ComplexValue complex => CreateFloat64Complex(
                (double)complex.Real,
                (double)complex.Imaginary,
                operatorSpan),
            IntegerValue integer => CreateFloat64Complex(integer.Value, 0d, operatorSpan),
            ScalarValue { Binary64Value: { } binary } =>
                CreateFloat64Complex(binary, 0d, operatorSpan),
            ScalarValue scalar => CreateFloat64Complex((double)scalar.Value, 0d, operatorSpan),
            BooleanValue => throw new CalcError(
                ErrorKind.Type, operatorSpan,
                "arithmetic operands must be numbers, not booleans"),
            StringValue => throw new CalcError(
                ErrorKind.Type, operatorSpan,
                "arithmetic operands must be numbers, not strings"),
            _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
        };

    private static CalcValue ComplexArithmeticFloat64(
        ComplexValue left,
        ComplexValue right,
        BinaryOperator op,
        SourceSpan operatorSpan)
    {
        var (leftReal, leftImaginary) = Float64Components(left);
        var (rightReal, rightImaginary) = Float64Components(right);
        return op switch
        {
            BinaryOperator.Add => CreateFloat64Complex(
                leftReal + rightReal,
                leftImaginary + rightImaginary,
                operatorSpan),
            BinaryOperator.Sub => CreateFloat64Complex(
                leftReal - rightReal,
                leftImaginary - rightImaginary,
                operatorSpan),
            BinaryOperator.Mul => CreateFloat64Complex(
                (leftReal * rightReal) - (leftImaginary * rightImaginary),
                (leftReal * rightImaginary) + (leftImaginary * rightReal),
                operatorSpan),
            BinaryOperator.Div => Float64ComplexDivide(
                leftReal,
                leftImaginary,
                rightReal,
                rightImaginary,
                operatorSpan),
            _ => throw new CalcError(
                ErrorKind.Domain, operatorSpan,
                $"operator '{OperatorText(op)}' is not defined on complex numbers",
                hint: "complex numbers support + - * / in this release"),
        };
    }

    private static ComplexValue Float64ComplexDivide(
        double leftReal,
        double leftImaginary,
        double rightReal,
        double rightImaginary,
        SourceSpan span)
    {
        if (rightReal == 0d && rightImaginary == 0d)
        {
            throw new CalcError(
                ErrorKind.DivisionByZero, span,
                "complex division by zero",
                hint: "check that the divisor is not 0+0i");
        }

        double real;
        double imaginary;
        if (Math.Abs(rightReal) >= Math.Abs(rightImaginary))
        {
            var ratio = rightImaginary / rightReal;
            var denominator = rightReal + (rightImaginary * ratio);
            real = (leftReal + (leftImaginary * ratio)) / denominator;
            imaginary = (leftImaginary - (leftReal * ratio)) / denominator;
        }
        else
        {
            var ratio = rightReal / rightImaginary;
            var denominator = rightImaginary + (rightReal * ratio);
            real = ((leftReal * ratio) + leftImaginary) / denominator;
            imaginary = ((leftImaginary * ratio) - leftReal) / denominator;
        }

        return CreateFloat64Complex(real, imaginary, span);
    }

    private static (double Real, double Imaginary) Float64Components(ComplexValue value) =>
        value is { Binary64Real: { } real, Binary64Imaginary: { } imaginary }
            ? (real, imaginary)
            : ((double)value.Real, (double)value.Imaginary);

    private static ComplexValue Float64ComplexPow(
        double realBase, double exponent, SourceSpan span)
    {
        var radius = Math.Abs(realBase);
        var theta = realBase < 0d ? Math.PI : 0d;
        var poweredRadius = Math.Pow(radius, exponent);
        var real = poweredRadius * Math.Cos(exponent * theta);
        var imaginary = poweredRadius * Math.Sin(exponent * theta);
        var zeroTolerance = Math.Max(1d, poweredRadius) * 1e-15;
        return CreateFloat64Complex(
            Math.Abs(real) <= zeroTolerance ? 0d : SnapBinaryComponent(real),
            Math.Abs(imaginary) <= zeroTolerance ? 0d : SnapBinaryComponent(imaginary),
            span);
    }

    private static double SnapBinaryComponent(double value)
    {
        var nearest = Math.Round(value);
        var tolerance = Math.Max(1d, Math.Abs(value)) * 1e-15;
        return Math.Abs(value - nearest) <= tolerance ? nearest : value;
    }

    // Complex +, -, *, /. Returns a ComplexValue; the formatter collapses zero-imaginary
    // results to a real on display. Mod (%) and Pow (^) on complex are out of scope
    // for this slice and raise ErrorKind.Domain.
    private static CalcValue ComplexArithmetic(
        ComplexValue a, ComplexValue b, BinaryOperator op, SourceSpan operatorSpan) => op switch
        {
            BinaryOperator.Add => new ComplexValue(a.Real + b.Real, a.Imaginary + b.Imaginary),
            BinaryOperator.Sub => new ComplexValue(a.Real - b.Real, a.Imaginary - b.Imaginary),
            BinaryOperator.Mul => new ComplexValue(
                a.Real * b.Real - a.Imaginary * b.Imaginary,
                a.Real * b.Imaginary + a.Imaginary * b.Real),
            BinaryOperator.Div => ComplexDivide(a, b, operatorSpan),
            _ => throw new CalcError(
                ErrorKind.Domain, operatorSpan,
                $"operator '{OperatorText(op)}' is not defined on complex numbers",
                hint: "complex numbers support + - * / in this release"),
        };

    // Complex division using the conjugate: (a · conj(b)) / |b|².
    // Raises ErrorKind.DivisionByZero when the denominator is 0+0i.
    private static CalcValue ComplexDivide(ComplexValue a, ComplexValue b, SourceSpan operatorSpan)
    {
        var denom = b.Real * b.Real + b.Imaginary * b.Imaginary;
        if (denom == 0m)
        {
            throw new CalcError(
                ErrorKind.DivisionByZero, operatorSpan,
                "complex division by zero",
                hint: "check that the divisor is not 0+0i");
        }

        return new ComplexValue(
            (a.Real * b.Real + a.Imaginary * b.Imaginary) / denom,
            (a.Imaginary * b.Real - a.Real * b.Imaginary) / denom);
    }

    // Combine the unit channel for a complex-domain operation, reusing the same
    // UnitArithmetic helpers as the real paths so behaviour is identical:
    //   +/- : CombineAdditive (equal dimensions required → UnitMismatch otherwise;
    //         result adopts the LEFT unit; right magnitude is pre-scaled when scales differ)
    //   * / : CombineMultiplicative (exponent vectors add/subtract; derived-unit
    //         normalization, e.g. Ohm*A → V)
    // Mod/Pow on complex already raised Domain inside ComplexArithmetic, so they
    // never reach this helper. (spec §6)
    private CalcValue CombineComplexUnit(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan, CalcValue complexResult)
    {
        // A non-ComplexValue result would be unusual — guard defensively.
        if (complexResult is not ComplexValue c)
        {
            return complexResult;
        }

        switch (op)
        {
            case BinaryOperator.Add or BinaryOperator.Sub:
                {
                    // CombineAdditive validates dimension equality (UnitMismatch on mismatch)
                    // and returns the LEFT unit + scale factor to apply to RIGHT magnitude.
                    var (unit, rightFactor) = Units.UnitArithmetic.CombineAdditive(
                        left.Unit, right.Unit, op == BinaryOperator.Add, operatorSpan);
                    // Pre-scale the RIGHT complex components into the left's scale when scales differ.
                    var scaled = rightFactor == 1m
                        ? c
                        : _useFloat64
                            ? ScaleFloat64Complex(
                                op, left, right, (double)rightFactor, operatorSpan)
                            : ScaleComplex(op, left, right, rightFactor, operatorSpan);
                    return scaled with { Unit = unit };
                }

            case BinaryOperator.Mul:
                {
                    var (unit, fixup) = Units.UnitArithmetic.CombineMultiplicative(
                        left.Unit, right.Unit, sign: +1, operatorSpan, _units);
                    var fixedUp = fixup == 1m
                        ? c
                        : ScaleComplexResult(c, (double)fixup, fixup, operatorSpan);
                    return fixedUp with { Unit = unit };
                }

            case BinaryOperator.Div:
                {
                    var (unit, fixup) = Units.UnitArithmetic.CombineMultiplicative(
                        left.Unit, right.Unit, sign: -1, operatorSpan, _units);
                    var fixedUp = fixup == 1m
                        ? c
                        : ScaleComplexResult(c, (double)fixup, fixup, operatorSpan);
                    return fixedUp with { Unit = unit };
                }

            default:
                // Mod/Pow on complex already raised Domain inside ComplexArithmetic.
                return complexResult;
        }
    }

    // Re-do a complex add/sub with the RIGHT operand pre-scaled into the left's unit
    // scale (used only when same-dimension operands differ in scale, e.g. km vs m).
    private static ComplexValue ScaleComplex(
        BinaryOperator op, CalcValue left, CalcValue right,
        decimal rightFactor, SourceSpan operatorSpan)
    {
        var l = ToComplex(left, operatorSpan);
        var r = ToComplex(right, operatorSpan);
        var rsReal = r.Real * rightFactor;
        var rsImag = r.Imaginary * rightFactor;
        return op == BinaryOperator.Add
            ? new ComplexValue(l.Real + rsReal, l.Imaginary + rsImag)
            : new ComplexValue(l.Real - rsReal, l.Imaginary - rsImag);
    }

    private static ComplexValue ScaleFloat64Complex(
        BinaryOperator op,
        CalcValue left,
        CalcValue right,
        double rightFactor,
        SourceSpan operatorSpan)
    {
        var l = Float64Components(ToFloat64Complex(left, operatorSpan));
        var r = Float64Components(ToFloat64Complex(right, operatorSpan));
        var rightReal = r.Real * rightFactor;
        var rightImaginary = r.Imaginary * rightFactor;
        return op == BinaryOperator.Add
            ? CreateFloat64Complex(
                l.Real + rightReal,
                l.Imaginary + rightImaginary,
                operatorSpan)
            : CreateFloat64Complex(
                l.Real - rightReal,
                l.Imaginary - rightImaginary,
                operatorSpan);
    }

    private static ComplexValue ScaleComplexResult(
        ComplexValue value,
        double floatFactor,
        decimal decimalFactor,
        SourceSpan span)
    {
        if (value is { Binary64Real: { } real, Binary64Imaginary: { } imaginary })
        {
            return CreateFloat64Complex(real * floatFactor, imaginary * floatFactor, span);
        }

        return new ComplexValue(
            value.Real * decimalFactor,
            value.Imaginary * decimalFactor);
    }

    // Map a BinaryOperator to its display text for error messages.
    private static string OperatorText(BinaryOperator op) => op switch
    {
        BinaryOperator.Add => "+",
        BinaryOperator.Sub => "-",
        BinaryOperator.Mul => "*",
        BinaryOperator.Div => "/",
        BinaryOperator.Mod => "%",
        BinaryOperator.Pow => "^",
        BinaryOperator.Eq => "==",
        BinaryOperator.Ne => "!=",
        BinaryOperator.Lt => "<",
        BinaryOperator.Le => "<=",
        BinaryOperator.Gt => ">",
        BinaryOperator.Ge => ">=",
        BinaryOperator.And => "&&",
        BinaryOperator.Or => "||",
        BinaryOperator.DotMul => ".*",
        BinaryOperator.DotDiv => "./",
        BinaryOperator.DotPow => ".^",
        BinaryOperator.DotAdd => ".+",
        BinaryOperator.DotSub => ".-",
        BinaryOperator.PlusMinus => "+-",
        _ => op.ToString(),
    };

    private static bool HasBinary64(CalcValue value) => value switch
    {
        ScalarValue { Binary64Value: not null } => true,
        DualValue { Binary64Value: not null } => true,
        UncertainValue { Binary64Value: not null } => true,
        ComplexValue { Binary64Real: not null } => true,
        VectorValue { IsPackedFloat64: true } => true,
        VectorValue v when !v.IsPackedNumeric => v.Elements.Any(HasBinary64),
        MatrixValue { IsPackedFloat64: true } => true,
        MatrixValue m when !m.IsPackedNumeric => m.Elements.Any(HasBinary64),
        _ => false,
    };

    private static decimal ToDecimal(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };

    // Build a scalar whose binary64 payload is authoritative. A decimal shadow is
    // retained only while the value fits decimal; this keeps shared non-arithmetic
    // code working without constraining the alternate engine's exponent range.
    private static ScalarValue CreateFloat64(
        double value, bool isFloat, SourceSpan operatorSpan)
    {
        if (!double.IsFinite(value))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                operatorSpan,
                "result exceeds representable range",
                hint: "the float64 engine rejects Infinity; reduce the input magnitude");
        }

        decimal shadow;
        try
        {
            shadow = (decimal)value;
        }
        catch (OverflowException)
        {
            shadow = decimal.Zero;
        }

        return new ScalarValue(shadow, isFloat, value);
    }

    private static ScalarValue ParseFloat64Literal(NumberLiteral literal)
    {
        if (literal.RawText is null
            || !double.TryParse(
                literal.RawText,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var value))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                literal.Span,
                "result exceeds representable range");
        }

        return CreateFloat64(value, isFloat: true, literal.Span);
    }

    private static ComplexValue ParseFloat64ComplexLiteral(ComplexLiteral literal)
    {
        if (literal.RawText is null)
        {
            return CreateFloat64Complex(
                (double)literal.Real,
                (double)literal.Imaginary,
                literal.Span);
        }

        var body = literal.RawText.EndsWith('i')
            ? literal.RawText[..^1]
            : literal.RawText;
        var separator = -1;
        for (var index = 1; index < body.Length; index++)
        {
            if (body[index] is not ('+' or '-'))
            {
                continue;
            }

            if (body[index - 1] is not ('e' or 'E'))
            {
                separator = index;
                break;
            }
        }

        var realText = separator < 0 ? "0" : body[..separator];
        var imaginaryText = separator < 0 ? body : body[separator..];
        if (!double.TryParse(
                realText,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var real)
            || !double.TryParse(
                imaginaryText,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var imaginary))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                literal.Span,
                "complex literal exceeds the float64 engine's representable range");
        }

        return CreateFloat64Complex(real, imaginary, literal.Span);
    }

    private static ComplexValue CreateFloat64Complex(
        double real, double imaginary, SourceSpan span)
    {
        if (!double.IsFinite(real) || !double.IsFinite(imaginary))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "complex result exceeds representable range",
                hint: "the float64 engine rejects infinite complex components");
        }

        return new ComplexValue(
            DecimalShadow(real),
            DecimalShadow(imaginary),
            real,
            imaginary);
    }

    private static decimal DecimalShadow(double value)
    {
        try
        {
            return (decimal)value;
        }
        catch (OverflowException)
        {
            return decimal.Zero;
        }
    }

    private static double ToFloat64Operand(CalcValue value, SourceSpan operatorSpan) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue { Binary64Value: { } d } => d,
        ScalarValue s => (double)s.Value,
        BooleanValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "arithmetic operands must be numbers, not booleans",
            hint: "if/then/else branches can return numbers; remove the boolean operand"),
        StringValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "arithmetic operands must be numbers, not strings",
            hint: "strings are display-only; they support == and != only"),
        RecordValue or FunctionValue or PlotValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            $"arithmetic operands must be numbers, not {TypeName.Of(value)}s",
            hint: "arithmetic operators apply to numeric values only"),
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };

    // Coerce a numeric operand to decimal for the binary-arithmetic path. A boolean
    // or string operand is a user type error (e.g. `true + 1`, `"a" + "b"`), anchored
    // at the operator; any other non-numeric variant is still an impossible-state programmer bug.
    private static decimal ToDecimalOperand(CalcValue value, SourceSpan operatorSpan) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        BooleanValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "arithmetic operands must be numbers, not booleans",
            hint: "if/then/else branches can return numbers; remove the boolean operand"),
        StringValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "arithmetic operands must be numbers, not strings",
            hint: "strings are display-only; they support == and != only"),
        RecordValue or FunctionValue or PlotValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            $"arithmetic operands must be numbers, not {TypeName.Of(value)}s",
            hint: "arithmetic operators apply to numeric values only"),
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };

    // Evaluate a relational operator to a BooleanValue. Equality (==/!=) is defined
    // for two numbers (compared by decimal value, so 5 == 5.0 is true) and for two
    // booleans; a number-vs-boolean equality is a type error. Ordering
    // (< <= > >=) is unit-aware — compatible units are auto-converted to a common
    // scale before comparing (spec §1469); incompatible dimensions raise UnitMismatch
    // (spec §1470). Any boolean operand is a type error (spec §1474).
    private CalcValue EvaluateRelational(
        BinaryOperator op, CalcValue left, CalcValue right, SourceSpan operatorSpan)
    {
        // IEEE NaN comparison semantics (spec §"Special Values"): every comparison
        // involving NaN is false, EXCEPT '!=' which is true. This dominates the
        // boolean/complex/numeric branches below.
        if (left is NaNValue || right is NaNValue)
        {
            return new BooleanValue(op == BinaryOperator.Ne);
        }

        // Phase 11 (P11-001): dual numbers compare by their primal value so piecewise
        // conditionals (`if x > 0 then ...`) flow smoothly through autodiff.
        if (left is DualValue ld)
        {
            left = UnwrapDualPrimal(ld);
        }

        if (right is DualValue rd)
        {
            right = UnwrapDualPrimal(rd);
        }

        if (left is VectorValue or MatrixValue || right is VectorValue or MatrixValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                operatorSpan,
                "collections do not support comparison",
                hint: "compare collection elements explicitly or aggregate them first");
        }

        // Equality is the only relation defined over booleans, strings, and records.
        if (op is BinaryOperator.Eq or BinaryOperator.Ne)
        {
            if (left is RecordValue || right is RecordValue)
            {
                if (left is RecordValue lr && right is RecordValue rr)
                {
                    var equalRec = AreRecordsEqual(lr, rr, operatorSpan);
                    return new BooleanValue(op == BinaryOperator.Eq ? equalRec : !equalRec);
                }

                throw new CalcError(
                    ErrorKind.Type,
                    operatorSpan,
                    "cannot compare a record to a non-record value",
                    hint: "== and != require both operands to be records");
            }

            if (left is PlotValue || right is PlotValue)
            {
                if (left is PlotValue lp && right is PlotValue rp)
                {
                    var equalPlot = lp.Equals(rp);
                    return new BooleanValue(op == BinaryOperator.Eq ? equalPlot : !equalPlot);
                }

                throw new CalcError(
                    ErrorKind.Type,
                    operatorSpan,
                    "cannot compare a plot to a non-plot value",
                    hint: "== and != require both operands to be plots");
            }

            if (left is FunctionValue || right is FunctionValue)
            {
                throw new CalcError(
                    ErrorKind.Type,
                    operatorSpan,
                    "functions do not support comparison",
                    hint: "compare function outputs rather than function values");
            }
            // String equality: two strings compare by ordinal content. A string
            // vs non-string operand is a type error (no cross-type equality).
            if (left is StringValue || right is StringValue)
            {
                if (left is StringValue ls && right is StringValue rs)
                {
                    var equalStr = string.Equals(ls.Value, rs.Value, StringComparison.Ordinal);
                    return new BooleanValue(op == BinaryOperator.Eq ? equalStr : !equalStr);
                }

                throw new CalcError(
                    ErrorKind.Type,
                    operatorSpan,
                    "cannot compare a string to a non-string value",
                    hint: "== and != require both operands to be strings, or both numbers/booleans");
            }

            if (left is BooleanValue lb && right is BooleanValue rb)
            {
                var equal = lb.Value == rb.Value;
                return new BooleanValue(op == BinaryOperator.Eq ? equal : !equal);
            }

            if (left is BooleanValue || right is BooleanValue)
            {
                throw new CalcError(
                    ErrorKind.Type,
                    operatorSpan,
                    "cannot compare a boolean to a number",
                    hint: "== and != require both operands to be numbers or both booleans");
            }

            // Complex equality is well-defined: two complex numbers are equal iff
            // both real AND imaginary parts are equal (after reconciling compatible
            // units). Incompatible or mixed unit/dimensionless operands raise
            // UnitMismatch, matching real comparisons. Ordering operators (< <= > >=)
            // on complex still raise an error (see below).
            if (left is ComplexValue || right is ComplexValue)
            {
                var rightScale = ReconcileEqualityUnitScale(left, right, operatorSpan);
                bool equal;
                if (_useFloat64 || HasBinary64(left) || HasBinary64(right))
                {
                    var lc = Float64Components(ToFloat64Complex(left, operatorSpan));
                    var rc = Float64Components(ToFloat64Complex(right, operatorSpan));
                    var factor = (double)rightScale;
                    equal = lc.Real == rc.Real * factor
                        && lc.Imaginary == rc.Imaginary * factor;
                }
                else
                {
                    var leftComplex = ToComplexForEquality(left, operatorSpan);
                    var rightComplex = ToComplexForEquality(right, operatorSpan);
                    equal = leftComplex.Real == rightComplex.Real * rightScale
                        && leftComplex.Imaginary == rightComplex.Imaginary * rightScale;
                }
                return new BooleanValue(op == BinaryOperator.Eq ? equal : !equal);
            }

            // Phase 11 (P11-002): uncertain equality compares BOTH nominal value and error
            // (after reconciling compatible units; plain scalars carry error 0).
            if (left is UncertainValue || right is UncertainValue)
            {
                var rightScale = ReconcileEqualityUnitScale(left, right, operatorSpan);
                bool equalUnc;
                if (_useFloat64 || HasBinary64(left) || HasBinary64(right))
                {
                    var (lv, le) = DualMath.AsFloat64Uncertain(left);
                    var (rv, re) = DualMath.AsFloat64Uncertain(right);
                    var (fl, fr) = ReconcileFloat64ForComparison(
                        UnwrapUncertainNominal(left), UnwrapUncertainNominal(right), op, operatorSpan);
                    equalUnc = fl == fr && le == re * Math.Abs((double)rightScale);
                }
                else
                {
                    var (_, le) = DualMath.AsDecimalUncertain(left);
                    var (_, re) = DualMath.AsDecimalUncertain(right);
                    var (dl, dr) = ReconcileForComparison(
                        UnwrapUncertainNominal(left), UnwrapUncertainNominal(right), op, operatorSpan);
                    equalUnc = dl == dr && le == re * Math.Abs(rightScale);
                }

                return new BooleanValue(op == BinaryOperator.Eq ? equalUnc : !equalUnc);
            }

            bool numericEqual;
            if (_useFloat64 || HasBinary64(left) || HasBinary64(right))
            {
                var (floatLeft, floatRight) = ReconcileFloat64ForComparison(
                    left, right, op, operatorSpan);
                numericEqual = floatLeft == floatRight;
            }
            else
            {
                var (leftVal, rightVal) = ReconcileForComparison(left, right, op, operatorSpan);
                numericEqual = leftVal == rightVal;
            }
            return new BooleanValue(op == BinaryOperator.Eq ? numericEqual : !numericEqual);
        }

        // Ordering operators are unit-aware. A boolean operand here is the
        // chained-comparison type error (spec §1474): `(1 < 2) < 3` reaches this
        // with a boolean left operand.
        if (left is UncertainValue luUnc)
        {
            left = UnwrapUncertainNominal(luUnc);
        }

        if (right is UncertainValue ruUnc)
        {
            right = UnwrapUncertainNominal(ruUnc);
        }

        if (_useFloat64 || HasBinary64(left) || HasBinary64(right))
        {
            var (floatLeft, floatRight) = ReconcileFloat64ForComparison(
                left, right, op, operatorSpan);
            var floatResult = op switch
            {
                BinaryOperator.Lt => floatLeft < floatRight,
                BinaryOperator.Le => floatLeft <= floatRight,
                BinaryOperator.Gt => floatLeft > floatRight,
                BinaryOperator.Ge => floatLeft >= floatRight,
                _ => throw new InvalidOperationException($"non-relational operator {op}"),
            };
            return new BooleanValue(floatResult);
        }

        var (a, b) = ReconcileForComparison(left, right, op, operatorSpan);
        var result = op switch
        {
            BinaryOperator.Lt => a < b,
            BinaryOperator.Le => a <= b,
            BinaryOperator.Gt => a > b,
            BinaryOperator.Ge => a >= b,
            _ => throw new InvalidOperationException($"non-relational operator {op}"),
        };
        return new BooleanValue(result);
    }

    private (double Left, double Right) ReconcileFloat64ForComparison(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
    {
        var a = ToFloat64Operand(left, operatorSpan);
        var b = ToFloat64Operand(right, operatorSpan);
        var lu = left.Unit;
        var ru = right.Unit;

        if (lu is null && ru is null)
        {
            return (a, b);
        }

        if (lu is null || ru is null)
        {
            var present = lu ?? ru!.Value;
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"cannot compare {UnitNaming.CategoryName(present)} and dimensionless [1]",
                hint: "compare values of the same dimension");
        }

        var l = lu.Value;
        var r = ru.Value;
        if (!_units.AreDimensionsCompatible(l, r))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"cannot compare {UnitNaming.CategoryName(l)} and {UnitNaming.CategoryName(r)}",
                hint: "compare values of the same dimension");
        }

        if (l.Scale == r.Scale && l.Offset == r.Offset)
        {
            return (a, b);
        }

        if (l.Offset != 0m || r.Offset != 0m)
        {
            return (a * (double)l.Scale + (double)l.Offset, b * (double)r.Scale + (double)r.Offset);
        }

        var scaledRight = b * (double)(r.Scale / l.Scale);
        return (a, scaledRight);
    }

    private decimal ReconcileEqualityUnitScale(
        CalcValue left, CalcValue right, SourceSpan operatorSpan)
    {
        var lu = left.Unit;
        var ru = right.Unit;
        if (lu is null && ru is null)
        {
            return 1m;
        }

        if (lu is null || ru is null)
        {
            var present = lu ?? ru!.Value;
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"cannot compare {UnitNaming.CategoryName(present)} and dimensionless [1]",
                hint: "compare values of the same dimension");
        }

        var l = lu.Value;
        var r = ru.Value;
        if (!_units.AreDimensionsCompatible(l, r))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"cannot compare {UnitNaming.CategoryName(l)} and {UnitNaming.CategoryName(r)}",
                hint: "compare values of the same dimension");
        }

        return l.Scale == r.Scale ? 1m : r.Scale / l.Scale;
    }

    /// <summary>
    /// Reconcile two operands for an ordering comparison, applying unit auto-conversion
    /// when both operands are unit-bearing and share a dimension (spec §1469), and raising
    /// <see cref="ErrorKind.UnitMismatch"/> on incompatible or mixed unit/dimensionless
    /// operands (spec §1470). Type errors (booleans, complex, strings) are raised inside
    /// <see cref="ToComparable"/> before any unit logic runs.
    /// </summary>
    /// <param name="left">Left operand value.</param>
    /// <param name="right">Right operand value.</param>
    /// <param name="op">The ordering operator (for the error message only).</param>
    /// <param name="operatorSpan">The source span of the operator (for error anchoring).</param>
    /// <returns>A pair of magnitudes ready for decimal comparison.</returns>
    private (decimal Left, decimal Right) ReconcileForComparison(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
    {
        var a = ToComparable(left, operatorSpan);
        var b = ToComparable(right, operatorSpan);

        var lu = left.Unit;
        var ru = right.Unit;

        if (lu is null && ru is null)
        {
            // Both dimensionless: compare raw magnitudes.
            return (a, b);
        }

        if (lu is null || ru is null)
        {
            // Exactly one operand carries a unit — mixing with dimensionless is UnitMismatch.
            var present = lu ?? ru!.Value;
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"cannot compare {UnitNaming.CategoryName(present)} and dimensionless [1]",
                hint: "compare values of the same dimension");
        }

        var l = lu.Value;
        var r = ru.Value;
        // P5-007: strict comparison branch point. Incompatible-unit comparison errors already
        // fire in ALL modes (not just strict) via this UnitMismatch throw. Strict mode therefore
        // requires no additional gate here — the error is already enforced. This comment marks
        // the branch point per the P5-007 scope requirement.
        if (!_units.AreDimensionsCompatible(l, r))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"cannot compare {UnitNaming.CategoryName(l)} and {UnitNaming.CategoryName(r)}",
                hint: "compare values of the same dimension");
        }

        // Same dimension: identical scale+offset compare directly; offset temperatures
        // compare in kelvin; otherwise scale the right magnitude into the left's unit.
        if (l.Scale == r.Scale && l.Offset == r.Offset)
        {
            return (a, b);
        }

        if (l.Offset != 0m || r.Offset != 0m)
        {
            return (a * l.Scale + l.Offset, b * r.Scale + r.Offset);
        }

        var scaledRight = b * (r.Scale / l.Scale);
        return (a, scaledRight);
    }

    // Coerce a numeric operand to decimal for comparison. A boolean operand has no
    // ordering and raises a type error anchored at the operator — this is the
    // chained-comparison failure (spec §1474). Any other variant is an
    // impossible-state programmer bug.
    private static decimal ToComparable(CalcValue value, SourceSpan operatorSpan) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        BooleanValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "a boolean has no ordering",
            hint: "comparison chaining is unsupported; use `a < b && b < c` instead"),
        ComplexValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "complex numbers have no ordering",
            hint: "use abs() to compare magnitudes, or compare real/imaginary parts separately"),
        StringValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "strings have no ordering",
            hint: "strings support == and != only"),
        RecordValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "records have no ordering",
            hint: "records support == and != only"),
        FunctionValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "functions have no ordering",
            hint: "compare function outputs rather than function values"),
        PlotValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "plots have no ordering",
            hint: "plots support == and != only"),
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };

    // Build a VectorValue by evaluating each element of a VectorLiteral, then normalise
    // element units to the first element's unit (spec §"Vector Display").
    private CalcValue EvalRecord(RecordLiteral node, Environment env)
    {
        if (node.Fields.IsEmpty)
        {
            return RecordValue.Empty;
        }

        var builder = ImmutableArray.CreateBuilder<(string Key, CalcValue Value)>(node.Fields.Length);
        foreach (var (key, valueExpr, _) in node.Fields)
        {
            builder.Add((key, Evaluate(valueExpr, env)));
        }

        return new RecordValue(builder.MoveToImmutable());
    }

    private CalcValue EvalFieldAccess(FieldAccess node, Environment env)
    {
        var target = Evaluate(node.Target, env);
        if (target is not RecordValue record)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.FieldSpan,
                $"cannot access field '{node.FieldName}' on a {TypeName.Of(target)}",
                hint: "field access ('.') is only defined on records");
        }

        if (record.TryGetField(node.FieldName, out var fieldValue))
        {
            return fieldValue;
        }

        var suggestion = StringDistance.Suggest(node.FieldName, record.FieldNames);
        var message = suggestion is null
            ? $"record has no field '{node.FieldName}'"
            : $"record has no field '{node.FieldName}'; did you mean '{suggestion}'?";
        throw new CalcError(ErrorKind.Undefined, node.FieldSpan, message, suggestion: suggestion);
    }

    private bool AreRecordsEqual(RecordValue left, RecordValue right, SourceSpan operatorSpan)
    {
        if (left.Fields.Length != right.Fields.Length)
        {
            return false;
        }

        foreach (var (key, leftVal) in left.Fields)
        {
            if (!right.TryGetField(key, out var rightVal))
            {
                return false;
            }

            if (!AreRecordFieldValuesEqual(leftVal, rightVal, operatorSpan))
            {
                return false;
            }
        }

        return true;
    }

    private bool AreRecordFieldValuesEqual(CalcValue left, CalcValue right, SourceSpan operatorSpan)
    {
        if (left is VectorValue lv && right is VectorValue rv)
        {
            if (lv.Length != rv.Length)
            {
                return false;
            }

            for (var i = 0; i < lv.Length; i++)
            {
                if (!AreRecordFieldValuesEqual(
                    ReattachElementUnit(lv, lv.ElementAt(i)),
                    ReattachElementUnit(rv, rv.ElementAt(i)),
                    operatorSpan))
                {
                    return false;
                }
            }

            return true;
        }

        if (left is MatrixValue lm && right is MatrixValue rm)
        {
            if (lm.Rows != rm.Rows || lm.Cols != rm.Cols)
            {
                return false;
            }

            for (var i = 0; i < lm.Count; i++)
            {
                var leElem = lm.ElementAt(i);
                var reElem = rm.ElementAt(i);
                var le = lm.Unit is { } lu ? leElem with { Unit = lu } : leElem;
                var re = rm.Unit is { } ru ? reElem with { Unit = ru } : reElem;
                if (!AreRecordFieldValuesEqual(le, re, operatorSpan))
                {
                    return false;
                }
            }

            return true;
        }

        if (left.GetType() != right.GetType()
            && !(left is IntegerValue or ScalarValue && right is IntegerValue or ScalarValue)
            && !(left is ComplexValue or IntegerValue or ScalarValue && right is ComplexValue or IntegerValue or ScalarValue))
        {
            return false;
        }

        try
        {
            return ((BooleanValue)EvaluateRelational(BinaryOperator.Eq, left, right, operatorSpan)).Value;
        }
        catch (CalcError err) when (err.Kind is ErrorKind.Type or ErrorKind.UnitMismatch)
        {
            return false;
        }
    }

    private CalcValue EvalVector(VectorLiteral node, Environment env)
    {
        var builder = ImmutableArray.CreateBuilder<CalcValue>(node.Elements.Length);
        foreach (var element in node.Elements)
        {
            builder.Add(Evaluate(element, env));
        }

        var vectorResult = NormalizeVectorUnits(builder.MoveToImmutable(), node.Span);
        WarnIfLargeCollection(vectorResult);
        return vectorResult;
    }

    // Spec §"Vector Display"; engineering §14.1. When the FIRST element carries a unit,
    // every element must carry a dimensionally-compatible unit; each is converted to the
    // first element's unit, its magnitude stripped to dimensionless, and the shared unit
    // moved onto the VectorValue. Incompatible units, mixed dimensionless/unit elements,
    // or absolute-temperature units raise ErrorKind.UnitMismatch anchored at the literal.
    // An empty or fully dimensionless vector is returned unchanged.
    private VectorValue NormalizeVectorUnits(ImmutableArray<CalcValue> elements, SourceSpan span)
    {
        if (elements.IsEmpty || elements.Any(e => e is VectorValue or MatrixValue))
        {
            return new VectorValue(elements);
        }

        if (elements[0].Unit is not { } shared)
        {
            // No leading unit: require ALL elements dimensionless (mixed [1, 2 m] → mismatch).
            foreach (var element in elements)
            {
                if (element.Unit is not null)
                {
                    throw new CalcError(
                        ErrorKind.UnitMismatch,
                        span,
                        "vector mixes dimensionless and unit-bearing elements",
                        hint: "give every element a compatible unit, or none");
                }
            }

            return new VectorValue(elements);
        }

        // '=>'-style normalisation is purely multiplicative; an absolute-temperature scale
        // (degC/degF, Offset != 0) cannot be normalised this way (mirrors EvaluateUnitConversion).
        if (shared.Offset != 0m)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"cannot normalise a vector of absolute temperatures ({shared.DisplayName})",
                hint: "use toK, toCelsius, or toFahrenheit before building the vector");
        }

        var normalized = ImmutableArray.CreateBuilder<CalcValue>(elements.Length);
        foreach (var element in elements)
        {
            if (element.Unit is not { } eu)
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    "vector mixes dimensionless and unit-bearing elements",
                    hint: "give every element a compatible unit, or none");
            }

            if (eu.Offset != 0m)
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    $"cannot normalise a vector of absolute temperatures ({eu.DisplayName})",
                    hint: "use toK, toCelsius, or toFahrenheit before building the vector");
            }

            if (!_units.AreDimensionsCompatible(shared, eu))
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    $"cannot combine {UnitNaming.CategoryName(shared)} and {UnitNaming.CategoryName(eu)} in a vector",
                    hint: "all vector elements must share a compatible unit");
            }

            // NaN propagates through normalisation: a NaN element keeps its NaN-ness and
            // the shared unit is carried on the VectorValue, not the element (e.g.
            // [NaN m, 5 m] -> [NaN, 5] m). ToDecimal cannot represent NaN (programmer-bug),
            // so we guard here and bypass it — consistent with NaN dominance elsewhere.
            if (element is NaNValue)
            {
                normalized.Add(new NaNValue());
                continue;
            }

            if (element is DualValue or UncertainValue)
            {
                normalized.Add(ScaleValue(element, eu.Scale / shared.Scale));
            }
            else if (element is ScalarValue { Binary64Value: { } binary } scalar)
            {
                normalized.Add(CreateFloat64(
                    binary * (double)(eu.Scale / shared.Scale),
                    scalar.IsFloat,
                    span));
            }
            else
            {
                var magnitude = ToDecimal(element) * (eu.Scale / shared.Scale);
                normalized.Add(MakeDimensionlessElement(magnitude));
            }
        }

        return new VectorValue(normalized.MoveToImmutable()) { Unit = shared };
    }

    // Map results normally use the same compatibility/conversion rules as literal
    // vectors. Identical offset units (notably every result of `toCelsius`) are safe to
    // collapse without conversion, though the general literal normalizer correctly
    // rejects conversion between absolute-temperature scales.
    private VectorValue NormalizeMappedVectorUnits(
        ImmutableArray<CalcValue> elements,
        SourceSpan span)
    {
        if (!elements.IsEmpty && elements[0].Unit is { } shared
            && elements.All(element => element.Unit == shared))
        {
            return new VectorValue(elements
                .Select(element => element with { Unit = null })
                .ToImmutableArray())
            {
                Unit = shared,
            };
        }

        return NormalizeVectorUnits(elements, span);
    }

    private MatrixValue NormalizeMatrixUnits(
        ImmutableArray<CalcValue> elements,
        int rows,
        int columns,
        SourceSpan span)
    {
        var normalized = NormalizeMappedVectorUnits(elements, span);
        return MatrixValue.FromElements(rows, columns, normalized.Elements) with
        {
            Unit = normalized.Unit,
        };
    }

    // Produce a unit-free numeric element whose display matches an unconverted literal:
    // an integral magnitude renders bare (300 cm -> 3 m displays "3", not "3.0").
    private static CalcValue MakeDimensionlessElement(decimal magnitude) =>
        magnitude == Math.Truncate(magnitude) && magnitude >= long.MinValue && magnitude <= long.MaxValue
            ? new IntegerValue((long)magnitude)
            : new ScalarValue(magnitude, IsFloat: false);

    // Spec §17: the maximum materialised vector/list size. A range whose length would
    // exceed this raises ErrorKind.Overflow (system-limit) before any allocation.
    private const long MaxCollectionElements = 1_000_000;

    // Materialise a range to a VectorValue of IntegerValue elements (spec §7).
    // Integer endpoints/step only in this slice (float ranges deferred to linspace,
    // P3-004). Semantics: default step 1; zero step → Domain; positive step with
    // start > end (or negative step with start < end) → empty []; inclusive of end
    // when hit exactly, else stops at the last value within the bound; length over
    // MaxCollectionElements → Overflow.
    private CalcValue EvalRange(RangeLiteral node, Environment env)
    {
        var start = RequireRangeInteger(node.Start, env, "range start");
        var end = RequireRangeInteger(node.End, env, "range end");
        var step = node.Step is null ? 1L : RequireRangeInteger(node.Step, env, "range step");

        if (step == 0)
        {
            throw new CalcError(
                ErrorKind.Domain, node.Span,
                "range step must not be zero",
                hint: "a zero step would never reach the end; use a non-zero step");
        }

        var count = RangeLength(start, end, step);
        if (count > MaxCollectionElements)
        {
            throw new CalcError(
                ErrorKind.Overflow, node.Span,
                $"range would produce {count} elements, exceeding the maximum of {MaxCollectionElements}",
                hint: "narrow the range or increase the step");
        }

        var values = new long[(int)count];
        var value = start;
        for (var k = 0; k < values.Length; k++)
        {
            // Throttled check: EvalRange materializes without re-entering Evaluate, so it
            // needs its own observation point. Check every 16384 elements to keep cancellation
            // responsive (≤ a few ms at 1M elements) without per-element overhead.
            if ((k & 0x3FFF) == 0) _cancellation.ThrowIfCancellationRequested();
            values[k] = value;
            value += step;
        }

        var rangeResult = VectorValue.WrapInt64s(values);
        WarnIfLargeCollection(rangeResult);
        return rangeResult;
    }

    // Number of integer values in [start..end] stepping by non-zero `step`, inclusive
    // of the endpoint when hit. Returns 0 when step direction disagrees with the
    // start→end direction. Uses checked arithmetic so a pathological span surfaces as
    // Overflow (via the > MaxCollectionElements guard) rather than wrapping.
    private static long RangeLength(long start, long end, long step)
    {
        if (step > 0 && start > end)
        {
            return 0;
        }

        if (step < 0 && start < end)
        {
            return 0;
        }

        try
        {
            checked
            {
                var span = step > 0 ? end - start : start - end;
                var magnitude = step > 0 ? step : -step;
                return (span / magnitude) + 1;
            }
        }
        catch (OverflowException)
        {
            return long.MaxValue; // forces the > MaxCollectionElements guard to fire
        }
    }

    // Evaluate a range endpoint/step and require an IntegerValue (integer ranges only
    // in this slice; float endpoints are deferred to linspace, P3-004). A non-integer
    // is a Domain error naming which operand failed.
    private long RequireRangeInteger(Expr expr, Environment env, string role)
    {
        var value = Evaluate(expr, env);
        if (value.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, expr.Span,
                $"{role} must be dimensionless",
                hint: "range bounds and step cannot carry a unit");
        }

        if (value is not IntegerValue integer)
        {
            throw new CalcError(
                ErrorKind.Domain, expr.Span,
                $"{role} must be an integer",
                hint: "integer ranges only in this release; use linspace for fractional steps");
        }

        return integer.Value;
    }

    // Build a MatrixValue by evaluating each element row-major. All rows must have
    // the same length; a ragged literal raises DimensionMismatch (spec §7).
    private CalcValue EvalMatrix(MatrixLiteral node, Environment env)
    {
        var rows = node.RowsExprs.Length;
        var cols = node.RowsExprs[0].Length; // ParseVectorLiteral guarantees ≥ 1 row, each ≥ 1 element
        var builder = ImmutableArray.CreateBuilder<CalcValue>(rows * cols);

        for (var r = 0; r < rows; r++)
        {
            var rowExprs = node.RowsExprs[r];
            if (rowExprs.Length != cols)
            {
                throw new CalcError(
                    ErrorKind.DimensionMismatch,
                    node.Span,
                    $"matrix rows must all have the same length; row 1 has {cols} but row {r + 1} has {rowExprs.Length}",
                    hint: "every row in a matrix literal must contain the same number of elements");
            }

            foreach (var element in rowExprs)
            {
                builder.Add(Evaluate(element, env));
            }
        }

        var matrixResult = NormalizeMatrixUnits(
            builder.MoveToImmutable(), rows, cols, node.Span);
        WarnIfLargeCollection(matrixResult);
        return matrixResult;
    }

    // Evaluate a comprehension to a VectorValue (spec §7, §11; engineering §14.3).
    // Each clause binds its loop variable in a CHILD environment (Environment.Bind is
    // non-mutating, so the caller's env is untouched and loop vars never leak — behavior 3).
    // Clauses nest left-to-right: the first clause is the slowest-varying outer loop;
    // inner clauses see outer loop variables (behavior 4). The filter and body see all
    // loop variables. Matrix-producing comprehensions are deferred (out of scope).
    private CalcValue EvalComprehension(Comprehension node, Environment env)
    {
        var results = ImmutableArray.CreateBuilder<CalcValue>();
        ExpandClause(node, clauseIndex: 0, env, results);
        // Re-collapse unit-bearing body results to shared-unit form (P3-019).
        // NormalizeVectorUnits is idempotent for dimensionless results and
        // re-normalises unit-bearing results (e.g. body yields 280 K, 350 K → [..] K).
        var comprehensionResult = NormalizeVectorUnits(results.ToImmutable(), node.Span);
        WarnIfLargeCollection(comprehensionResult);
        return comprehensionResult;
    }

    // Recurse through comprehension clauses left-to-right. At the innermost clause
    // (clauseIndex == Clauses.Length - 1) evaluate the optional filter and then the body.
    // Inner clauses always receive the scope that includes outer loop variables.
    private void ExpandClause(
        Comprehension node, int clauseIndex, Environment env,
        ImmutableArray<CalcValue>.Builder results)
    {
        var clause = node.Clauses[clauseIndex];
        var source = RequireComprehensionSource(clause, env);

        foreach (var element in source.Elements)
        {
            // Re-attach the vector's shared unit to each element before binding. After
            // P3-017 construction-time normalisation unit-bearing vector elements are stored
            // dimensionless; unit-aware predicates, keys, and bodies (spec §8a) need the
            // unit restored so comparisons such as "x > 320 K" work correctly (P3-019).
            var scope = env.Bind(clause.Variable, ReattachElementUnit(source, element));

            if (clauseIndex + 1 < node.Clauses.Length)
            {
                // Not the innermost clause: recurse so the inner clause sees the outer var.
                ExpandClause(node, clauseIndex + 1, scope, results);
                continue;
            }

            // Innermost clause: apply the optional filter, then collect the body result.
            if (node.Filter is { } filter)
            {
                var verdict = Evaluate(filter, scope);
                if (verdict is not BooleanValue predicate)
                    throw new CalcError(
                        ErrorKind.Type, filter.Span,
                        $"comprehension filter must be a boolean, not a {TypeName.Of(verdict)}",
                        hint: "use a comparison, e.g. [x for x in 1..5 if x > 2]");
                if (!predicate.Value) continue;
            }

            results.Add(Evaluate(node.Body, scope));
        }
    }

    // Re-attach a homogeneous-unit vector's shared unit to one element before it is bound
    // to a comprehension loop variable or lambda parameter. After P3-017 construction-time
    // normalisation the elements of a unit-bearing vector are stored dimensionless (the unit
    // rides on VectorValue.Unit); iteration constructs must restore it so unit-aware
    // predicates, keys, and bodies (spec §8a) see "120 km/h", not bare "120". Mirrors
    // BuiltinFunctions.ReattachVectorUnit and the indexing path. NaN receives the shared
    // unit too; NormalizeVectorUnits re-strips it back to bare NaN in its unit-bearing path
    // (see NormalizeVectorUnits NaN handling) when the comprehension result is re-collapsed,
    // so the round-trip is closed and consistent with BuiltinFunctions.ReattachVectorUnit.
    private static CalcValue ReattachElementUnit(VectorValue source, CalcValue element) =>
        source.Unit is { } shared
            ? element with { Unit = shared }
            : element;

    // The source of a 'for' clause must evaluate to a vector (a range materialises to
    // one via EvalRange). Any other type is a Type error naming the offending type.
    private VectorValue RequireComprehensionSource(ComprehensionClause clause, Environment env)
    {
        var source = Evaluate(clause.Source, env);
        if (source is VectorValue vector) return vector;
        throw new CalcError(
            ErrorKind.Type, clause.Source.Span,
            $"comprehension source must be a vector or range, not a {TypeName.Of(source)}",
            hint: "iterate over a range (1..5) or a vector ([1, 2, 3])");
    }

    // Evaluate a postfix indexing expression: collection[index] for a vector, or
    // collection[row, col] for a matrix. Rejects mismatched rank (Type), non-integer
    // indices (Type), and out-of-range/negative indices (IndexOutOfBounds).
    private CalcValue EvalIndexing(Indexing node, Environment env)
    {
        var target = Evaluate(node.Collection, env);

        // Two indices supplied → matrix indexing M[i, j].
        if (node.SecondIndex is { } secondExpr)
        {
            if (target is not MatrixValue matrix)
            {
                throw new CalcError(
                    ErrorKind.Type,
                    node.Collection.Span,
                    $"cannot use 2-D indexing on a {TypeName.Of(target)}; M[i, j] requires a matrix",
                    hint: "use a single index for vectors, e.g. v[0]");
            }

            var row = RequireIndex(node.Index, env);
            var col = RequireIndex(secondExpr, env);

            if (row < 0 || row >= matrix.Rows)
            {
                throw new CalcError(
                    ErrorKind.IndexOutOfBounds, node.Index.Span,
                    $"row index {row} is out of bounds for a {matrix.Rows}×{matrix.Cols} matrix",
                    hint: $"valid row indices are 0 to {matrix.Rows - 1}");
            }

            if (col < 0 || col >= matrix.Cols)
            {
                throw new CalcError(
                    ErrorKind.IndexOutOfBounds, secondExpr.Span,
                    $"column index {col} is out of bounds for a {matrix.Rows}×{matrix.Cols} matrix",
                    hint: $"valid column indices are 0 to {matrix.Cols - 1}");
            }

            var matrixElement = matrix.At((int)row, (int)col);
            return matrix.Unit is { } unit
                ? matrixElement with { Unit = unit }
                : matrixElement;
        }

        // Single index → vector indexing (P3-001 path, unchanged behaviour). A single
        // index on a matrix is a type error in this slice (row-slicing is deferred).
        if (target is MatrixValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Collection.Span,
                "a matrix requires two indices, M[i, j]",
                hint: "use M[row, col] to index a matrix element");
        }

        if (target is not VectorValue vector)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Collection.Span,
                $"cannot index a {TypeName.Of(target)}; indexing requires a vector",
                hint: "indexing is defined for vectors, e.g. [1, 2, 3][0]");
        }

        var i = RequireIndex(node.Index, env);
        if (i < 0 || i >= vector.Length)
        {
            throw new CalcError(
                ErrorKind.IndexOutOfBounds,
                node.Index.Span,
                $"index {i} is out of bounds for a vector of length {vector.Length}",
                hint: vector.IsEmpty
                    ? "the vector is empty"
                    : $"valid indices are 0 to {vector.Length - 1}");
        }

        var element = vector.ElementAt((int)i);

        // A homogeneous-unit vector carries its shared unit on the VectorValue
        // (set in EvalVector / EvaluateUnitAttachment); re-attach it so indexing
        // yields a unit-bearing value (spec §"Vector Display", behavior 4).
        return vector.Unit is { } shared ? element with { Unit = shared } : element;
    }

    // Evaluate an index sub-expression and require an IntegerValue. A non-integer
    // index is a Type error (spec §7: index must be a whole number).
    private long RequireIndex(Expr indexExpr, Environment env)
    {
        var value = Evaluate(indexExpr, env);
        if (value.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                indexExpr.Span,
                "index must be dimensionless",
                hint: "indices cannot carry a unit");
        }

        if (value is not IntegerValue integer)
        {
            throw new CalcError(
                ErrorKind.Type,
                indexExpr.Span,
                "index must be a non-negative integer",
                hint: "use a whole-number index, e.g. v[0] or M[0, 1]");
        }

        return integer.Value;
    }

    // Promote a numeric value to ComplexValue for the == / != component comparison.
    // A boolean has no numeric identity and raises a type error. This is called only
    // after the boolean guard above, so the boolean arm here is a defensive fallback.
    private static ComplexValue ToComplexForEquality(CalcValue value, SourceSpan operatorSpan) => value switch
    {
        ComplexValue c => c,
        IntegerValue i => new ComplexValue(i.Value, 0m),
        ScalarValue s => new ComplexValue(s.Value, 0m),
        _ => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "cannot compare this type for equality"),
    };

    // Orders sortBy keys with the same unit-aware numeric semantics as `<`. A NaN key is
    // a Domain error here because ReconcileForComparison is reached directly, bypassing the
    // NaN short-circuit in EvaluateRelational. Non-numeric keys raise Type via ToComparable.
    private sealed class SortKeyComparer(Evaluator owner, SourceSpan span) : IComparer<CalcValue>
    {
        /// <inheritdoc/>
        public int Compare(CalcValue? x, CalcValue? y)
        {
            if (x is NaNValue || y is NaNValue)
            {
                throw new CalcError(
                    ErrorKind.Domain, span,
                    "sortBy cannot order a NaN key",
                    hint: "the key function produced NaN for an element; filter NaNs out first");
            }

            if (owner._useFloat64
                || x is ScalarValue { Binary64Value: not null }
                || y is ScalarValue { Binary64Value: not null })
            {
                var (fa, fb) = owner.ReconcileFloat64ForComparison(x!, y!, BinaryOperator.Lt, span);
                return fa.CompareTo(fb);
            }

            var (a, b) = owner.ReconcileForComparison(x!, y!, BinaryOperator.Lt, span);
            return a.CompareTo(b);
        }
    }
}
