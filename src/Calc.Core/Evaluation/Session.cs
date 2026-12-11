using System.Collections.Immutable;
using System.Globalization;
using System.Threading;
using Calc.Core.Errors;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Evaluation;

/// <summary>
/// A stateful evaluation session: evaluates source lines against a persistent
/// environment so <c>let</c> bindings and <c>ans</c> survive across calls. This is
/// the REPL's evaluation seam. It has zero I/O dependencies (Calc.Core boundary);
/// reading input and printing output belong to Calc.Repl.
/// </summary>
public sealed class Session
{
    /// <summary>The reserved last-result name, hidden from <c>:vars</c> listings.</summary>
    private const string AnsName = "ans";

    // One shared unit registry lives for the lifetime of the session so that
    // user-defined units (registered by the parser) are visible to the evaluator's
    // BuildUnitDimension on the very same call and on subsequent REPL lines.
    private readonly UnitRegistry _units = new();
    private Evaluator _evaluator;
    private Environment _environment = Environment.Empty;

    internal UnitRegistry Units => _units;
    internal Evaluator CurrentEvaluator => _evaluator;
    internal Environment CurrentEnvironment
    {
        get => _environment;
        set => _environment = value;
    }

    // Per-file binding provenance: canonical path → names introduced by that file's
    // last load. Used by MergeImport to clear prior bindings from a file before
    // re-introducing fresh ones (behavior 7: reload clears only the file's bindings).
    private readonly Dictionary<string, ImmutableHashSet<string>> _fileBindings = new();

    /// <summary>
    /// The current session settings (precision, angle mode, integer base, and
    /// future complex/strict placeholders). Changed by the <c>Set*</c> mutators.
    /// </summary>
    public CalcSettings Settings { get; private set; } = CalcSettings.Default;

    /// <summary>Updates the significant-digit precision for all subsequent evaluations.</summary>
    /// <param name="precision">The new precision (must be ≥ 1 — enforced by the REPL command layer).</param>
    public void SetPrecision(int precision) => Settings = Settings with { Precision = precision };

    /// <summary>Updates the angle interpretation mode for trig functions.</summary>
    /// <param name="mode">The new angle mode.</param>
    public void SetAngleMode(AngleMode mode) => Settings = Settings with { AngleMode = mode };

    /// <summary>Updates the display radix for integer scalars (2, 8, 10, or 16).</summary>
    /// <param name="integerBase">The new base (validated by the REPL command layer).</param>
    public void SetIntegerBase(int integerBase) => Settings = Settings with { IntegerBase = integerBase };

    /// <summary>Toggles complex-number support. When <see langword="false"/>, operations that
    /// would implicitly promote a real to complex (e.g. <c>sqrt(-1)</c>) raise
    /// <see cref="Errors.ErrorKind.Domain"/> instead (spec §12, P5-007).</summary>
    /// <param name="enabled"><c>true</c> to allow complex results, <c>false</c> to disable.</param>
    public void SetComplex(bool enabled) => Settings = Settings with { Complex = enabled };

    /// <summary>Toggles strict mode (spec §12): no implicit complex promotion, dimensionless/angle
    /// trig input, incompatible-unit comparison errors, and underflow warnings (P5-007).</summary>
    /// <param name="enabled"><see langword="true"/> to enable strict mode, <see langword="false"/> to disable.</param>
    public void SetStrict(bool enabled) => Settings = Settings with { Strict = enabled };

    /// <summary>Replaces the entire settings snapshot in one shot — the seam the CLI uses to
    /// seed angle mode, integer base, precision, and complex support before a batch run.</summary>
    /// <param name="settings">The settings snapshot to apply.</param>
    public void ApplySettings(CalcSettings settings) => Settings = settings;

    /// <summary>Creates a session with a persistent value environment AND unit registry,
    /// so both <c>let</c> bindings and <c>unit</c> definitions survive across lines.</summary>
    public Session() => _evaluator = new Evaluator(_units);

    /// <summary>
    /// The most recent <see cref="PlotValue"/> produced by a statement in this session,
    /// or <see langword="null"/> if no plot has been evaluated yet. Backs <c>:plot-save</c>.
    /// </summary>
    public PlotValue? LastPlot { get; private set; }

    /// <summary>
    /// Registers an SVG writer callback so <c>saveSvg path plot</c> can persist SVG files
    /// through <c>Calc.IO</c> without introducing any I/O into <c>Calc.Core</c>.
    /// </summary>
    /// <param name="writer">Callback receiving <c>(path, svgContent)</c>, or <see langword="null"/> to disable.</param>
    public void SetSvgWriter(Action<string, string>? writer) =>
        _evaluator = _evaluator.WithSvgWriter(writer);

    /// <summary>
    /// Registers an import resolver so that <c>load "PATH"</c> statements in source
    /// can call into <c>Calc.IO</c> without violating the Core I/O boundary.
    /// The resolver receives the path string from the load statement and returns an
    /// <see cref="ImportResult"/> carrying the canonical path and the column bindings.
    /// When unset, evaluating a <c>load</c> statement raises
    /// <see cref="ErrorKind.UnsupportedFormat"/>.
    /// </summary>
    /// <param name="resolver">The resolver delegate (must not be null).</param>
    public void SetImportResolver(Func<string, ImportResult> resolver) =>
        _evaluator = _evaluator.WithImportResolver(resolver, MergeImportInto);

    /// <summary>
    /// Merges imported column bindings into the current scope, clearing any bindings
    /// previously introduced by <paramref name="canonicalPath"/> (so reloading the
    /// same file replaces rather than accumulates its columns — spec §11 behavior 7).
    /// Used by the data-only load path (<see cref="ScriptLoader.ExecuteData"/> via
    /// <c>Calc.IO</c>) which owns the <c>Session._environment</c> field directly.
    /// </summary>
    /// <param name="canonicalPath">The canonical (absolute) path of the data file.</param>
    /// <param name="bindings">The name/value pairs to introduce.</param>
    public void MergeImport(
        string canonicalPath,
        ImmutableArray<(string Name, CalcValue Value)> bindings) =>
        _environment = MergeImportInto(_environment, canonicalPath, bindings);

    /// <summary>
    /// Pure-ish merge: applies the same unbind-old/bind-new logic as
    /// <see cref="MergeImport"/> but operates on a passed-in <paramref name="env"/>
    /// and returns the result instead of mutating the field. Used as the
    /// <c>mergeAction</c> delegate wired into <see cref="Evaluator.WithImportResolver"/>
    /// so that the evaluator's functional <c>env → next</c> snapshot pipeline carries
    /// the Unbind calls through to <c>Session.Evaluate</c>'s commit
    /// (<c>_environment = next</c>), keeping behavior-7 correct on the in-script/REPL
    /// <c>load</c> path (the bug was: <c>next</c> derived from <c>before</c> overwrote
    /// <c>MergeImport</c>'s Unbind changes).
    /// </summary>
    /// <param name="env">The environment to merge into.</param>
    /// <param name="canonicalPath">The canonical (absolute) path of the data file.</param>
    /// <param name="bindings">The name/value pairs to introduce.</param>
    /// <returns>The environment after applying the merge.</returns>
    internal Environment MergeImportInto(
        Environment env,
        string canonicalPath,
        ImmutableArray<(string Name, CalcValue Value)> bindings)
    {
        // Clear bindings introduced by the last load of this specific file.
        if (_fileBindings.TryGetValue(canonicalPath, out var priorNames))
        {
            foreach (var name in priorNames)
            {
                env = env.Unbind(name);
            }
        }

        // Introduce the fresh bindings and record provenance.
        var newNames = ImmutableHashSet<string>.Empty;
        foreach (var (name, value) in bindings)
        {
            env = env.Bind(name, value);
            newNames = newNames.Add(name);
        }

        _fileBindings[canonicalPath] = newNames;
        return env;
    }

    // Undo history: each entry is the environment that existed *before* a committed,
    // state-changing submission (or a :clear). :undo pops the most recent. Immutable
    // Environment makes a "snapshot" a free reference copy (engineering §781).
    private readonly Stack<Environment> _undo = new();

    /// <summary>
    /// Evaluates one source fragment using the session's current <see cref="Settings"/>
    /// (precision, angle mode, integer base). This is the REPL entry point — changes
    /// made by <c>:precision</c>, <c>:angle</c>, and <c>:base</c> are automatically
    /// picked up by this overload without the caller needing to pass anything explicitly.
    /// </summary>
    /// <param name="source">The line (or multi-statement fragment) to evaluate.</param>
    /// <returns>
    /// The formatted output (one result per line, empty for binding-only or blank
    /// input) and, on failure, the captured <see cref="CalcError"/>.
    /// </returns>
    public SessionResult Evaluate(string source) =>
        Evaluate(source, Settings.Precision, Settings.Notation);

    /// <summary>
    /// Evaluates one source fragment against this session's environment, advancing
    /// it (bindings/<c>ans</c>) on success. On a modelled failure the environment is
    /// left unchanged and the error is returned rather than thrown.
    /// </summary>
    /// <param name="source">The line (or multi-statement fragment) to evaluate.</param>
    /// <param name="precision">Significant digits for decimal scalars (default <see cref="ValueFormatter.DefaultPrecision"/>).</param>
    /// <param name="notation">Number-formatting notation mode (default <see cref="NotationMode.Auto"/>).</param>
    /// <param name="cancellation">Token used to interrupt long-running evaluations (default: no limit).</param>
    /// <param name="showExpr">Whether to label printable bindings and expressions in text output.</param>
    /// <returns>
    /// The formatted output (one result per line, empty for binding-only or blank
    /// input) and, on failure, the captured <see cref="CalcError"/>.
    /// </returns>
    public SessionResult Evaluate(string source,
        int precision = ValueFormatter.DefaultPrecision,
        NotationMode notation = NotationMode.Auto,
        CancellationToken cancellation = default,
        bool showExpr = false)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return new SessionResult(string.Empty, null);
        }

        try
        {
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, _units, _environment.BoundNames,
                _environment.CallableNames).ParseProgram();
            var before = _environment;
            // Use a per-call evaluator copy bound to the token and the current angle mode;
            // never persist the token into _evaluator so the session's persistent state is
            // unaffected. The integer base and precision are applied at format time.
            var evaluator = _evaluator
                .WithCancellation(cancellation)
                .WithAngleMode(Settings.AngleMode)
                .WithComplexStrict(Settings.Complex, Settings.Strict)
                .WithUnitsEnabled(Settings.UnitsEnabled)
                .WithFloat64(Settings.UseFloat64);
            var resultItems = evaluator.EvaluateProgramItems(program, before, out var next);
            var outputs = ImmutableArray.CreateBuilder<string>();
            PlotValue? lastPlot = LastPlot;
            foreach (var (node, value, bindingName) in resultItems)
            {
                if (value is PlotValue plotVal)
                {
                    lastPlot = plotVal;
                }

                if (bindingName is not null)
                {
                    if (showExpr && value is not null and not FunctionValue)
                    {
                        var formattedBinding = ValueFormatter.Format(
                            value, precision, notation, Settings.IntegerBase);
                        outputs.Add(formattedBinding.Contains('\n')
                            ? $"{bindingName} =\n{formattedBinding}"
                            : $"{bindingName} = {formattedBinding}");
                    }

                    continue;
                }

                if (value is null)
                {
                    continue;
                }

                var formatted = ValueFormatter.Format(
                    value, precision, notation, Settings.IntegerBase);
                outputs.Add(showExpr
                    ? (formatted.Contains('\n')
                        ? $"{SourceSlice(source, node.Span)} =\n{formatted}"
                        : $"{SourceSlice(source, node.Span)} = {formatted}")
                    : formatted);
            }

            // Push the prior environment only when the submission actually changed it,
            // so blank/no-op lines never accumulate undo entries (reference compare is
            // valid: Bind returns a new record, identity differs on any real change).
            if (!ReferenceEquals(next, before))
            {
                _undo.Push(before);
            }

            _environment = next; // commit only on success
            LastPlot = lastPlot;
            return new SessionResult(
                string.Join('\n', outputs),
                null,
                evaluator.Warnings);
        }
        catch (CalcError error)
        {
            return new SessionResult(string.Empty, error);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return new SessionResult(string.Empty,
                new CalcError(ErrorKind.Timeout, Ast.SourceSpan.None, "evaluation timed out"));
        }
    }

    /// <summary>
    /// The user bindings in this session as printable summaries, in definition order,
    /// excluding the reserved <c>ans</c>. Rebinding a name moves it to the newest
    /// position. Backs the <c>:vars</c> command.
    /// </summary>
    public IReadOnlyList<BindingSummary> Bindings =>
        _environment.Bindings
            .Where(b => b.Name != AnsName)
            .Select(b => BindingSummary.From(b.Name, b.Value))
            .ToList();

    /// <summary>
    /// Reports the runtime type name of <paramref name="expression"/> evaluated against
    /// the current environment, WITHOUT committing any binding, <c>ans</c>, or undo
    /// state. Backs the REPL <c>:type</c> command. A modelled failure (e.g. an
    /// undefined name) is returned as the <c>Error</c>, not thrown.
    /// </summary>
    /// <param name="expression">The expression to inspect.</param>
    /// <returns>The type name on success, or the captured <see cref="CalcError"/>.</returns>
    public TypeResult TypeOf(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return new TypeResult(null,
                new CalcError(ErrorKind.Parse, default, "expected an expression after :type"));
        }

        try
        {
            var tokens = new Lexer(expression).Tokenize();
            var program = new Parser(tokens, _units, _environment.BoundNames,
                _environment.CallableNames).ParseProgram();

            // Special case: a bare identifier that resolves to a FunctionValue in the
            // current environment. The normal evaluator raises ArityError for a
            // zero-argument application, but :type should report the function's type
            // rather than failing with arity. We short-circuit here before evaluation.
            if (program.Statements.Length == 1
                && program.Statements[0] is Ast.Identifier id
                && _environment.TryLookup(id.Name, out var lookedUp)
                && lookedUp is Types.FunctionValue)
            {
                return new TypeResult(Types.TypeName.Of(lookedUp), null);
            }

            // Evaluate against a SNAPSHOT of the environment; never assign to _environment,
            // so :type is a pure inspection (no binding, no ans, no undo entry).
            var (values, _, _) = _evaluator.EvaluateProgramWithWarnings(program, _environment);
            if (values.Length == 0)
            {
                // A binding-only fragment has no value to type (e.g. `:type let x = 1`).
                return new TypeResult(null,
                    new CalcError(ErrorKind.Type, default,
                        ":type requires an expression that produces a value"));
            }

            // Last value is the expression's result (mirrors how Evaluate prints).
            return new TypeResult(Types.TypeName.Of(values[^1]), null);
        }
        catch (CalcError error)
        {
            return new TypeResult(null, error);
        }
    }

    /// <summary>
    /// Built-in unit categories and their members (spec §6), in catalog order.
    /// Backs the REPL <c>:units</c> command listing.
    /// </summary>
    public IReadOnlyList<(string Category, IReadOnlyList<string> Members)> UnitCategories =>
        _units.BuiltinCategories
            .Select(c => (c.Category, c.Members))
            .ToList();

    /// <summary>
    /// User-defined unit names registered in this session via <c>unit NAME = …</c>,
    /// in name order. Backs the REPL <c>:units</c> command listing.
    /// </summary>
    public IReadOnlyList<string> UserDefinedUnits => _units.UserDefinedNames.ToList();

    /// <summary>
    /// All resolvable unit names (built-in catalog + user-defined) in ordinal order.
    /// Used by tab completion to offer unit names in unit position.
    /// </summary>
    public IReadOnlyList<string> UnitNames =>
        _units.Names.OrderBy(n => n, StringComparer.Ordinal).ToList();

    /// <summary>
    /// The user binding names in this session, excluding the reserved <c>ans</c>,
    /// in name order. Used by the script loader to diff names before/after a load.
    /// </summary>
    public IReadOnlyList<string> BindingNames =>
        _environment.Bindings
            .Where(b => b.Name != AnsName)
            .Select(b => b.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Resolves a dotted target path (e.g. <c>"phys"</c>, <c>"res"</c>, or <c>"r.inner"</c>)
    /// to the field names of its <see cref="RecordValue"/>, or an empty sequence if the path
    /// does not resolve to a record. Used by REPL tab completion.
    /// </summary>
    /// <param name="targetPath">The dotted variable or constant path before the trailing dot.</param>
    /// <returns>The record's field names in insertion order, or empty.</returns>
    public IEnumerable<string> GetRecordFieldNames(string targetPath)
    {
        if (string.IsNullOrEmpty(targetPath))
        {
            return [];
        }

        var parts = targetPath.Split('.');
        CalcValue? current;
        if (_environment.TryLookup(parts[0], out var bound))
        {
            current = bound;
        }
        else
        {
            current = Functions.Constants.Lookup(parts[0]);
        }

        for (var i = 1; i < parts.Length && current is RecordValue rec; i++)
        {
            current = rec.TryGetField(parts[i], out var next) ? next : null;
        }

        return current is RecordValue finalRec ? finalRec.FieldNames : [];
    }

    /// <summary>
    /// Evaluates a multi-statement source in order, committing each statement on success
    /// and stopping at the first failure. A partial load leaves the session at the last
    /// successfully committed statement. Used by the script loader to implement the
    /// "K of N bindings loaded (stopped at first error)" behaviour.
    /// </summary>
    /// <param name="source">The script source to evaluate statement by statement.</param>
    /// <returns>The first error encountered, or <see langword="null"/> on full success.</returns>
    public CalcError? LoadSource(string source)
    {
        var result = EvaluateScript(source);
        return result.Errors.IsDefaultOrEmpty ? null : result.Errors[0];
    }

    /// <summary>
    /// Evaluates a batch script statement by statement, applying the supported
    /// <c>:precision</c>, <c>:angle</c>, and <c>:base</c> directives to subsequent
    /// statements. Stops at the first error while retaining earlier successful state.
    /// </summary>
    /// <param name="source">The complete batch script source.</param>
    /// <param name="cancellation">Token used to interrupt evaluation.</param>
    /// <param name="showExpr">Whether to label printable bindings and expressions in text output.</param>
    /// <returns>Outputs, the first error if any, and non-fatal warnings.</returns>
    public SessionBatchResult EvaluateScript(
        string source,
        CancellationToken cancellation = default,
        bool showExpr = false) =>
        EvaluateScriptCore(
            source,
            Settings.Precision,
            Settings.Notation,
            cancellation,
            showExpr,
            continueOnError: false);

    /// <summary>
    /// Evaluates a multi-statement source in order, committing each statement on success
    /// and CONTINUING past failures, collecting each statement's output and every error.
    /// Statement granularity is newline/completeness-based (same chunking as
    /// <see cref="LoadSource"/>): a parse error in one chunk is isolated to that chunk, so
    /// statements before and after still evaluate. Bindings committed by a successful chunk
    /// remain in scope for later chunks. Used by the CLI <c>--continue</c> text path.
    /// </summary>
    /// <param name="source">The script source to evaluate statement by statement.</param>
    /// <param name="precision">Significant digits for decimal scalars (default <see cref="ValueFormatter.DefaultPrecision"/>).</param>
    /// <param name="notation">Number-formatting notation mode (default <see cref="NotationMode.Auto"/>).</param>
    /// <param name="cancellation">Token used to interrupt evaluation.</param>
    /// <param name="showExpr">Whether to label printable bindings and expressions in text output.</param>
    /// <returns>All outputs and all collected errors in source order.</returns>
    public SessionBatchResult EvaluateContinue(string source,
        int precision = ValueFormatter.DefaultPrecision,
        NotationMode notation = NotationMode.Auto,
        CancellationToken cancellation = default,
        bool showExpr = false) =>
        EvaluateScriptCore(source, precision, notation, cancellation, showExpr, continueOnError: true);

    private SessionBatchResult EvaluateScriptCore(
        string source,
        int precision,
        NotationMode notation,
        CancellationToken cancellation,
        bool showExpr,
        bool continueOnError)
    {
        var outputs = ImmutableArray.CreateBuilder<string>();
        var errors = ImmutableArray.CreateBuilder<CalcError>();
        var warnings = ImmutableArray.CreateBuilder<CalcWarning>();

        foreach (var (chunk, startLine) in SplitStatements(source))
        {
            var lineOffset = startLine - 1;
            var (isDirective, directiveError) = ApplyBatchDirective(chunk);
            if (isDirective)
            {
                if (directiveError is { } error)
                {
                    errors.Add(error.WithLineOffset(lineOffset));
                    if (!continueOnError)
                    {
                        break;
                    }
                }
                else
                {
                    // :precision mutates Settings; keep the explicit formatting argument
                    // in sync for the following Evaluate calls. Angle/base are read from
                    // Settings directly by Evaluate and ValueFormatter.
                    precision = Settings.Precision;
                }

                continue;
            }

            var r = Evaluate(chunk, precision, notation, cancellation, showExpr); // commits env on success
            if (r.Error is { } err)
            {
                var located = err.WithLineOffset(lineOffset);
                // A timeout is process-fatal: stop the batch immediately (not collected-and-continued).
                if (located.Kind == ErrorKind.Timeout)
                {
                    return new SessionBatchResult(
                        outputs.ToImmutable(),
                        ImmutableArray.Create(located),
                        warnings.Count == 0 ? default : warnings.ToImmutable());
                }

                errors.Add(located);
                if (!continueOnError)
                {
                    break;
                }

                continue;
            }

            warnings.AddRange(r.SafeWarnings);
            if (r.Output.Length > 0) outputs.Add(r.Output);
        }

        return new SessionBatchResult(
            outputs.ToImmutable(),
            errors.ToImmutable(),
            warnings.Count == 0 ? default : warnings.ToImmutable());
    }

    // Parses the small directive subset that has batch meaning. REPL inspection and
    // lifecycle commands (:vars, :undo, :load, ...) are intentionally rejected here.
    private (bool IsDirective, CalcError? Error) ApplyBatchDirective(string source)
    {
        var trimmed = source.Trim();
        if (!trimmed.StartsWith(':'))
        {
            return (false, null);
        }

        var separator = trimmed.IndexOfAny([' ', '\t']);
        var name = separator < 0 ? trimmed : trimmed[..separator];
        var argument = separator < 0 ? string.Empty : trimmed[(separator + 1)..].Trim();
        var span = new Ast.SourceSpan(1, 1, Math.Max(1, name.Length));

        switch (name)
        {
            case ":precision":
                if (int.TryParse(argument, NumberStyles.Integer, CultureInfo.InvariantCulture, out var precision)
                    && precision >= 1)
                {
                    SetPrecision(precision);
                    return (true, null);
                }

                return (true, new CalcError(
                    ErrorKind.Parse,
                    span,
                    ":precision expects a positive integer (>= 1)"));

            case ":angle":
                var angle = argument switch
                {
                    "rad" => AngleMode.Radians,
                    "deg" => AngleMode.Degrees,
                    "grad" => AngleMode.Gradians,
                    _ => (AngleMode?)null,
                };
                if (angle is { } angleMode)
                {
                    SetAngleMode(angleMode);
                    return (true, null);
                }

                return (true, new CalcError(
                    ErrorKind.Parse,
                    span,
                    ":angle expects one of rad, deg, grad"));

            case ":base":
                if (int.TryParse(argument, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integerBase)
                    && integerBase is 2 or 8 or 10 or 16)
                {
                    SetIntegerBase(integerBase);
                    return (true, null);
                }

                return (true, new CalcError(
                    ErrorKind.Parse,
                    span,
                    ":base expects one of 2, 8, 10, 16"));

            default:
                return (true, new CalcError(
                    ErrorKind.Parse,
                    span,
                    $"unknown batch directive '{name}'; supported directives: :precision, :angle, :base"));
        }
    }

    /// <summary>
    /// JSON-mode counterpart of <see cref="EvaluateContinue"/>: drives the same chunking,
    /// merges every chunk's result items and errors into one <see cref="JsonRunResult"/>
    /// (multi-error <c>errors</c> array), and continues past failures. Used by the CLI
    /// <c>--continue --format json</c> path.
    /// </summary>
    /// <param name="source">The script source to evaluate statement by statement.</param>
    /// <param name="precision">Significant digits for decimal scalars.</param>
    /// <param name="showExpr">When true, emit let/function bindings as items.</param>
    /// <param name="notation">Number-formatting notation mode (default <see cref="NotationMode.Auto"/>).</param>
    /// <returns>A merged <see cref="JsonRunResult"/> with all results and all errors.</returns>
    public JsonRunResult EvaluateJsonContinue(
        string source,
        int precision = ValueFormatter.DefaultPrecision,
        bool showExpr = false,
        NotationMode notation = NotationMode.Auto,
        CancellationToken cancellation = default) =>
        EvaluateJsonScriptCore(
            source,
            precision,
            showExpr,
            notation,
            cancellation,
            continueOnError: true);

    /// <summary>
    /// Evaluates a JSON-output batch script statement by statement, applying supported
    /// setting directives and stopping at the first error.
    /// </summary>
    /// <param name="source">The complete batch script source.</param>
    /// <param name="showExpr">Whether binding statements should be included as result items.</param>
    /// <param name="cancellation">Token used to interrupt evaluation.</param>
    /// <returns>A structured result using the final script precision, angle, and notation.</returns>
    public JsonRunResult EvaluateJsonScript(
        string source,
        bool showExpr = false,
        CancellationToken cancellation = default) =>
        EvaluateJsonScriptCore(
            source,
            Settings.Precision,
            showExpr,
            Settings.Notation,
            cancellation,
            continueOnError: false);

    private JsonRunResult EvaluateJsonScriptCore(
        string source,
        int precision,
        bool showExpr,
        NotationMode notation,
        CancellationToken cancellation,
        bool continueOnError)
    {
        var items = ImmutableArray.CreateBuilder<JsonResultItem>();
        var errors = ImmutableArray.CreateBuilder<CalcError>();
        var warnings = ImmutableArray.CreateBuilder<CalcWarning>();

        foreach (var (chunk, startLine) in SplitStatements(source))
        {
            var lineOffset = startLine - 1;
            var (isDirective, directiveError) = ApplyBatchDirective(chunk);
            if (isDirective)
            {
                if (directiveError is { } error)
                {
                    var located = error.WithLineOffset(lineOffset);
                    if (!continueOnError)
                    {
                        return new JsonRunResult(
                            items.ToImmutable(),
                            located,
                            precision,
                            Settings.AngleLabel,
                            warnings.Count == 0 ? default : warnings.ToImmutable(),
                            Notation: notation);
                    }

                    errors.Add(located);
                }
                else
                {
                    precision = Settings.Precision;
                }

                continue;
            }

            var jr = EvaluateJson(chunk, precision, showExpr, notation, cancellation); // commits env on success
            items.AddRange(jr.SafeResults);
            warnings.AddRange(jr.SafeWarnings);
            if (jr.Error is { } err)
            {
                var located = err.WithLineOffset(lineOffset);
                // A timeout is process-fatal: stop the batch immediately.
                if (located.Kind == ErrorKind.Timeout)
                {
                    return new JsonRunResult(
                        items.ToImmutable(), located, precision, Settings.AngleLabel,
                        warnings.Count == 0 ? default : warnings.ToImmutable(),
                        Notation: notation);
                }

                if (!continueOnError)
                {
                    return new JsonRunResult(
                        items.ToImmutable(), located, precision, Settings.AngleLabel,
                        warnings.Count == 0 ? default : warnings.ToImmutable(),
                        Notation: notation);
                }

                errors.Add(located);
            }
        }

        return new JsonRunResult(
            items.ToImmutable(), null, precision, Settings.AngleLabel,
            warnings.Count == 0 ? default : warnings.ToImmutable(),
            continueOnError ? errors.ToImmutable() : default,
            notation);
    }

    // Split a multi-statement source into complete-chunk strings using newline/completeness
    // boundaries. Blank/comment lines at statement start are skipped. Multi-line function
    // bodies are accumulated until InputCompleteness.Classify reports Complete. A trailing
    // non-blank remainder is yielded even if it never reaches Complete (so the evaluator
    // can surface a meaningful error for the fragment).
    // Shared by LoadSource, EvaluateContinue, and EvaluateJsonContinue so chunk semantics
    // are identical across all three callers.
    private static IEnumerable<(string Text, int StartLine)> SplitStatements(string source)
    {
        var lines = source.Split('\n');
        var buffer = new System.Text.StringBuilder();
        var chunkStartLine = 1;

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNumber = i + 1;
            var line = lines[i].TrimEnd('\r'); // strip Windows CR if present

            if (buffer.Length == 0)
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
                {
                    continue; // skip blank/comment lines at statement start
                }

                if (line.TrimStart().StartsWith(':'))
                {
                    yield return (line, lineNumber);
                    continue;
                }

                chunkStartLine = lineNumber;
                buffer.Append(line);
            }
            else
            {
                buffer.Append('\n').Append(line);
            }

            var accumulated = buffer.ToString();
            var completeness = InputCompleteness.Classify(accumulated);
            if (completeness != Parsing.Completeness.Complete)
            {
                continue; // accumulate more lines (e.g. indented function body)
            }

            yield return (accumulated, chunkStartLine);
            buffer.Clear();
        }

        // Yield any trailing remainder (e.g. a single-line expression with no trailing newline).
        if (buffer.Length > 0)
        {
            var remainder = buffer.ToString();
            if (!string.IsNullOrWhiteSpace(remainder))
            {
                yield return (remainder, chunkStartLine);
            }
        }
    }

    /// <summary>
    /// Evaluates a trailing fragment in JSON mode against this session's live environment
    /// and unit registry, committing bindings/<c>ans</c> on success. Used by the CLI
    /// <c>-f</c> data + <c>-e --format json</c> path so that imported bindings (from
    /// prior <c>-f</c> data files) are in scope. Mirrors
    /// <see cref="Interpreter.TryRunJson"/> but uses the session's persistent state
    /// instead of a fresh environment. Errors are captured into the returned
    /// <see cref="JsonRunResult"/>, not thrown.
    /// </summary>
    /// <param name="source">The fragment to evaluate.</param>
    /// <param name="precision">Significant digits for decimal scalars.</param>
    /// <param name="showExpr">When true, emit let/function bindings as items.</param>
    /// <param name="notation">Number-formatting notation mode (default <see cref="NotationMode.Auto"/>).</param>
    /// <returns>A <see cref="JsonRunResult"/> ready for JSON serialisation.</returns>
    public JsonRunResult EvaluateJson(
        string source,
        int precision = ValueFormatter.DefaultPrecision,
        bool showExpr = false,
        NotationMode notation = NotationMode.Auto,
        CancellationToken cancellation = default)
    {
        var angleLabel = Settings.AngleLabel;

        if (string.IsNullOrWhiteSpace(source))
        {
            return new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, null, precision, angleLabel,
                Notation: notation);
        }

        try
        {
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, _units, _environment.BoundNames,
                _environment.CallableNames).ParseProgram();
            var before = _environment;
            // Per-call evaluator copy bound to the cancellation token, session angle mode,
            // and complex/strict toggles. Must chain all to match the text Evaluate path.
            var evaluator = _evaluator
                .WithCancellation(cancellation)
                .WithAngleMode(Settings.AngleMode)
                .WithComplexStrict(Settings.Complex, Settings.Strict)
                .WithUnitsEnabled(Settings.UnitsEnabled)
                .WithFloat64(Settings.UseFloat64);

            var resultItems = evaluator.EvaluateProgramItems(program, before, out var next);
            var items = ImmutableArray.CreateBuilder<JsonResultItem>();
            PlotValue? lastPlot = LastPlot;

            foreach (var (node, value, bindingName) in resultItems)
            {
                if (value is PlotValue plotVal)
                {
                    lastPlot = plotVal;
                }

                if (bindingName is not null)
                {
                    // A let binding or function definition. FunctionValue bindings have no
                    // JSON-serialisable value, so skip them (same guard as Interpreter.TryRunJson).
                    if (showExpr && value is not null and not FunctionValue)
                    {
                        items.Add(new JsonResultItem(bindingName, null, value));
                    }
                }
                else if (value is not null)
                {
                    // Bare expression: recover the source text via the statement's span.
                    items.Add(new JsonResultItem(null, SourceSlice(source, node.Span), value));
                }
            }

            // Push undo snapshot only if the environment actually changed.
            if (!ReferenceEquals(next, before))
            {
                _undo.Push(before);
            }

            _environment = next; // commit only on success
            LastPlot = lastPlot;
            return new JsonRunResult(items.ToImmutable(), null, precision, angleLabel,
                evaluator.Warnings, Notation: notation);
        }
        catch (CalcError error)
        {
            return new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, error, precision, angleLabel,
                Notation: notation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return new JsonRunResult(ImmutableArray<JsonResultItem>.Empty,
                new CalcError(ErrorKind.Timeout, Ast.SourceSpan.None, "evaluation timed out"),
                precision, angleLabel, Notation: notation);
        }
    }

    // Slice the original source for a statement's span (mirrors Interpreter.SourceSlice).
    // Falls back to the trimmed source when the span is the None sentinel.
    private static string SourceSlice(string source, Ast.SourceSpan span)
    {
        if (span.Line <= 0 || span.Length <= 0)
        {
            return source.Trim();
        }

        var offset = LineColumnToOffset(source, span.Line, span.Column);
        var length = Math.Min(span.Length, source.Length - offset);

        if (offset > 0 && source[offset - 1] == '(')
        {
            offset--;
            length = Math.Min(length + 1, source.Length - offset);
            var afterSlice = offset + length;
            if (afterSlice < source.Length && source[afterSlice] == ')')
            {
                length++;
            }
        }

        return source.Substring(offset, length);
    }

    // Convert a 1-based line/column position to a zero-based character offset in source.
    private static int LineColumnToOffset(string source, int line, int column)
    {
        var lineStart = 0;
        var currentLine = 1;
        while (currentLine < line && lineStart < source.Length)
        {
            var nl = source.IndexOf('\n', lineStart);
            if (nl < 0)
            {
                break;
            }

            lineStart = nl + 1;
            currentLine++;
        }

        var offset = lineStart + Math.Max(0, column - 1);
        return Math.Min(offset, source.Length);
    }

    /// <summary>
    /// Clears all user bindings and <c>ans</c> (so referencing any prior name now
    /// raises <see cref="ErrorKind.Undefined"/>). The pre-clear environment is pushed
    /// onto the undo stack, so <c>:undo</c> restores it. Backs the <c>:clear</c> command.
    /// </summary>
    public void Clear()
    {
        if (!ReferenceEquals(_environment, Environment.Empty))
        {
            _undo.Push(_environment);
        }

        _environment = Environment.Empty;
    }

    /// <summary>
    /// Reverts the last state-changing submission (or <c>:clear</c>): restores the
    /// environment that preceded it, so a shadowed value is recovered or a fresh
    /// binding is unbound. Backs the <c>:undo</c> command.
    /// </summary>
    /// <returns><see langword="true"/> when there was something to undo.</returns>
    public bool TryUndo()
    {
        if (_undo.Count == 0)
        {
            return false;
        }

        _environment = _undo.Pop();
        return true;
    }
}

/// <summary>
/// The outcome of a <see cref="Session.EvaluateContinue"/> batch run: every successful
/// statement's formatted output (in source order) plus every collected error (in source order).
/// Unlike <see cref="SessionResult"/>, evaluation does not stop at the first error.
/// </summary>
/// <param name="Outputs">Formatted outputs from each successful statement, in source order.</param>
/// <param name="Errors">All errors collected across statements, in source order.</param>
/// <param name="Warnings">Non-fatal warnings collected during evaluation, or <see langword="default"/>.</param>
public sealed record SessionBatchResult(
    ImmutableArray<string> Outputs,
    ImmutableArray<CalcError> Errors,
    ImmutableArray<CalcWarning> Warnings = default)
{
    /// <summary>Warnings as a never-null array (treats the uninitialized default as empty).</summary>
    public ImmutableArray<CalcWarning> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : Warnings;
}

/// <summary>The outcome of <see cref="Session.Evaluate"/>.</summary>
/// <param name="Output">Formatted result, or empty for binding-only/blank input.</param>
/// <param name="Error">The captured failure, or <see langword="null"/> on success.</param>
/// <param name="Warnings">Non-fatal warnings collected during evaluation, or <see langword="default"/>.</param>
public sealed record SessionResult(
    string Output,
    CalcError? Error,
    ImmutableArray<CalcWarning> Warnings = default)
{
    /// <summary>Warnings as a never-null array (treats the uninitialized default as empty).</summary>
    public ImmutableArray<CalcWarning> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : Warnings;
}

/// <summary>
/// The outcome of <see cref="Session.TypeOf"/>.
/// </summary>
/// <param name="Name">The type name on success, or <see langword="null"/> on failure.</param>
/// <param name="Error">The captured failure, or <see langword="null"/> on success.</param>
public sealed record TypeResult(string? Name, CalcError? Error);

/// <summary>
/// A single <c>:vars</c> row: the binding name and a short rendering of its value.
/// Functions render as <c>function (N param[s])</c>; every other value renders via
/// <see cref="ValueFormatter"/>. Computed in <c>Calc.Core</c> so the REPL needs no
/// knowledge of the value model (boundary stays one-way).
/// </summary>
/// <param name="Name">The bound name.</param>
/// <param name="Summary">The value summary text (no name, no padding).</param>
public sealed record BindingSummary(string Name, string Summary)
{
    /// <summary>Builds a summary for a name/value pair.</summary>
    public static BindingSummary From(string name, CalcValue value) => value switch
    {
        FunctionValue { Kind: FunctionKind.Builtin or FunctionKind.HigherOrder } fn =>
            new BindingSummary(name, $"<builtin {fn.Name}>"),
        FunctionValue fn => new BindingSummary(
            name,
            $"function ({fn.Parameters.Length} {(fn.Parameters.Length == 1 ? "param" : "params")})"),
        PlotValue p => new BindingSummary(name, $"<plot: {p.Summary}>"),
        _ => new BindingSummary(name, SanitizeSingleLine(ValueFormatter.Format(value))),
    };

    private static string SanitizeSingleLine(string text) =>
        text.IndexOfAny(['\r', '\n']) < 0
            ? text
            : text.Replace("\r\n", "\\n", StringComparison.Ordinal)
                  .Replace("\n", "\\n", StringComparison.Ordinal)
                  .Replace("\r", "\\r", StringComparison.Ordinal);
}

/// <summary>
/// The result of resolving a <c>load</c> statement path through the import resolver.
/// Returned from the resolver delegate registered via <see cref="Session.SetImportResolver"/>
/// and consumed by the evaluator to merge columns or evaluate nested script source.
/// </summary>
/// <param name="CanonicalPath">The canonical (absolute) path of the loaded file.</param>
/// <param name="Bindings">Data-file name/value pairs to introduce into scope.</param>
/// <param name="ScriptSource">Nested <c>.calc</c> source, or <see langword="null"/> for data.</param>
/// <param name="NestedResolver">Resolver scoped to the nested script's directory and load stack.</param>
/// <param name="Warnings">Non-fatal advisories produced while resolving the imported file.</param>
public sealed record ImportResult(
    string CanonicalPath,
    ImmutableArray<(string Name, CalcValue Value)> Bindings,
    string? ScriptSource = null,
    Func<string, ImportResult>? NestedResolver = null,
    ImmutableArray<CalcWarning> Warnings = default)
{
    /// <summary>Warnings as a never-default array.</summary>
    public ImmutableArray<CalcWarning> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : Warnings;
}
