using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Functions;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Presentation;
using Calc.Core.Types;
using Calc.Core.Units;
using CalcEnv = Calc.Core.Evaluation.Environment;
using CalcProgram = Calc.Core.Ast.Program;

namespace Calc.Lsp;

/// <summary>
/// Pure, single-document semantic analyzer for <c>.calc</c> source files.
/// Performs statement-by-statement lexing, parsing (with error recovery), semantic
/// token classification, symbol indexing, and optional timeout-guarded evaluation
/// for live hover values and inline evaluation hints.
/// </summary>
public static class DocumentAnalyzer
{
    /// <summary>Ordered semantic token type names advertised in the LSP legend.</summary>
    public static readonly ImmutableArray<string> SemanticTokenTypeNames =
    [
        "comment",
        "keyword",
        "number",
        "string",
        "operator",
        "type",
        "function",
        "variable",
        "parameter",
    ];

    /// <summary>Ordered semantic token modifier names advertised in the LSP legend.</summary>
    public static readonly ImmutableArray<string> SemanticTokenModifierNames =
    [
        "declaration",
        "readonly",
        "defaultLibrary",
    ];

    private static readonly IReadOnlyDictionary<string, (string Signature, string Description)> HigherOrderDocs =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["map"] = ("map fn vec", "Applies `fn` to each element of `vec` and returns a new vector."),
            ["filter"] = ("filter pred vec", "Returns elements of `vec` for which `pred` evaluates to `true`."),
            ["reduce"] = ("reduce fn init vec", "Folds `vec` left-to-right starting from `init` using binary function `fn`."),
            ["zipWith"] = ("zipWith fn a b", "Combines corresponding elements of vectors `a` and `b` using binary function `fn`."),
            ["sortBy"] = ("sortBy keyFn vec", "Returns `vec` sorted ascending by the key computed via `keyFn`."),
            ["deriv"] = ("deriv f x", "Numerical first derivative `f'(x)` via Richardson-extrapolated central differences; preserves physical units (`U/V`)."),
            ["deriv2"] = ("deriv2 f x", "Numerical second derivative `f''(x)` via Richardson-extrapolated central differences; preserves physical units (`U/V^2`)."),
            ["grad"] = ("grad f v0", "Numerical gradient vector `∇f(v0)` of a scalar function at vector `v0`; preserves physical units (`U/V`)."),
            ["integrate"] = ("integrate f a b", "Adaptive Gauss–Kronrod G7/K15 definite integral `∫_a^b f(x) dx`; preserves physical units (`U*V`)."),
            ["root"] = ("root f a b", "Finds a bracketed root of `f(x) = 0` on `[a, b]` using Brent's method; preserves physical units."),
            ["minimize"] = ("minimize f a b", "Finds a local minimizer of `f(x)` on `[a, b]` using Brent's golden-section/parabolic search; preserves physical units."),
            ["fsolve"] = ("fsolve f x0", "Solves scalar or vector nonlinear equation `F(x) = 0` from initial guess `x0` via damped Newton iteration."),
            ["rk4"] = ("rk4 f t0 y0 t1 steps", "Fixed-step 4th-order Runge–Kutta ODE solver returning final state `y(t1)` for scalar or coupled vector `y0`."),
            ["rk4Trace"] = ("rk4Trace f t0 y0 t1 steps", "Fixed-step RK4 ODE solver returning trajectory record `{ t, y }` with `steps + 1` points."),
            ["ode"] = ("ode f t0 y0 t1", "Adaptive Dormand–Prince RK45 solver for scalar or coupled vector ODEs `y' = f(t, y)`, returning `{ t, y }`."),
            ["plot"] = ("plot f a b", "Samples `f(x)` linearly across `[a, b]` and returns a Braille/SVG plot; preserves physical units."),
            ["semilogx"] = ("semilogx f a b", "Samples `f(x)` logarithmically on X across `[a, b]` (`a > 0`); preserves physical units."),
            ["loglog"] = ("loglog f a b", "Samples positive `f(x)` on log-log axes across `[a, b]` (`a > 0`); preserves physical units."),
            ["bode"] = ("bode H fMin fMax", "Evaluates complex/real transfer function `H(f)` across `[fMin, fMax]` and produces a 2-panel Bode plot (Magnitude dB + unwrapped Phase deg)."),
            ["autodiff"] = ("autodiff fn x", "Forward-mode automatic differentiation of scalar function `fn` at `x`, returning `{ value, deriv }` to full decimal precision with units."),
            ["adGrad"] = ("adGrad fn v0", "Exact forward-mode gradient vector of scalar function `fn(v)` at vector `v0` (with unit `unit(fn)/unit(v0)`)."),
            ["adJacobian"] = ("adJacobian fn v0", "Exact forward-mode Jacobian matrix of vector function `fn(v)` at vector `v0` (`J[i, j] = d(fn_i)/d(v_j)`)."),
        };

    private static readonly string[] Keywords =
    [
        "let", "unit", "withUnit", "load", "if", "then", "else", "for", "in", "true", "false", "NaN",
    ];

    private static readonly (string Name, string Detail, string Docs)[] Directives =
    [
        (":precision", ":precision N", "Sets significant-digit precision for subsequent statements (positive integer)."),
        (":angle", ":angle rad|deg|grad", "Sets trig angle mode for subsequent statements."),
        (":base", ":base 2|8|10|16", "Sets integer display radix for subsequent statements."),
    ];

    /// <summary>
    /// Analyzes <paramref name="source"/> and returns an immutable queryable
    /// <see cref="AnalyzedDocument"/> snapshot.
    /// </summary>
    /// <param name="source">Full text of the <c>.calc</c> document.</param>
    /// <param name="options">Optional analysis/evaluation settings.</param>
    /// <param name="importResolver">Optional <c>load</c> resolver for data/script files.</param>
    /// <param name="cancellation">External cancellation token (e.g. superseded edit).</param>
    /// <returns>The analyzed document snapshot.</returns>
    public static AnalyzedDocument Analyze(
        string source,
        LspOptions? options = null,
        Func<string, ImportResult>? importResolver = null,
        CancellationToken cancellation = default)
    {
        options ??= LspOptions.Default;
        var normalized = source.Replace("\r\n", "\n");
        var lines = normalized.Split('\n');

        var units = new UnitRegistry();
        var builtinUnitNames = new HashSet<string>(units.Names, StringComparer.Ordinal);
        var env = CalcEnv.Empty;
        var settings = CalcSettings.Default;

        var tokenMap = new Dictionary<(int Line, int Character), SemanticToken>();
        var occurrences = new List<TokenOccurrence>();
        var diagnostics = ImmutableArray.CreateBuilder<DiagnosticItem>();
        var symbols = ImmutableArray.CreateBuilder<SymbolInfo>();
        var inlayHints = ImmutableArray.CreateBuilder<InlayHintItem>();
        var previewItems = ImmutableArray.CreateBuilder<PreviewItem>();

        var userVariables = new Dictionary<string, UserBindingRecord>(StringComparer.Ordinal);
        var userFunctions = new Dictionary<string, UserFunctionRecord>(StringComparer.Ordinal);
        var userUnits = new Dictionary<string, UserUnitRecord>(StringComparer.Ordinal);

        // Emit comment tokens directly from the source lines so `#` comments and `#!calc`
        // headers are available for full semantic highlighting.
        CollectComments(lines, tokenMap);

        var evalTimedOut = false;
        var fileBindings = new Dictionary<string, ImmutableHashSet<string>>(StringComparer.Ordinal);

        CalcEnv MergeImportInto(
            CalcEnv currentEnv,
            string canonicalPath,
            ImmutableArray<(string Name, CalcValue Value)> bindings)
        {
            if (fileBindings.TryGetValue(canonicalPath, out var prior))
            {
                foreach (var oldName in prior)
                {
                    currentEnv = currentEnv.Unbind(oldName);
                }
            }

            var introduced = ImmutableHashSet<string>.Empty;
            foreach (var (bName, bVal) in bindings)
            {
                currentEnv = currentEnv.Bind(bName, bVal);
                introduced = introduced.Add(bName);
            }

            fileBindings[canonicalPath] = introduced;
            return currentEnv;
        }

        foreach (var chunk in SplitStatements(lines))
        {
            if (cancellation.IsCancellationRequested)
            {
                break;
            }

            var lineOffset = chunk.StartLine - 1;
            var trimmedChunk = chunk.Text.TrimStart();

            if (trimmedChunk.StartsWith(':'))
            {
                AnalyzeDirective(chunk, lines, ref settings, tokenMap, diagnostics);
                continue;
            }

            IReadOnlyList<Token> lexed;
            try
            {
                lexed = new Lexer(chunk.Text).Tokenize();
            }
            catch (CalcError lexErr)
            {
                diagnostics.Add(ToDiagnostic(lexErr.WithLineOffset(lineOffset), lines));
                continue;
            }

            // Seed baseline lexical semantic tokens (numbers, strings, operators, hard keywords).
            EmitBaseLexicalTokens(lexed, lineOffset, tokenMap);

            var knownBindings = new HashSet<string>(userVariables.Keys, StringComparer.Ordinal);
            knownBindings.UnionWith(userFunctions.Keys);
            knownBindings.UnionWith(env.BoundNames);

            var knownCallables = new HashSet<string>(userFunctions.Keys, StringComparer.Ordinal);
            knownCallables.UnionWith(env.CallableNames);

            CalcProgram program;
            try
            {
                var parser = new Parser(lexed, units, knownBindings, knownCallables);
                program = parser.ParseProgram();
            }
            catch (CalcError parseErr)
            {
                diagnostics.Add(ToDiagnostic(parseErr.WithLineOffset(lineOffset), lines));
                continue;
            }

            var ctx = new WalkContext(
                lexed,
                lineOffset,
                units,
                builtinUnitNames,
                userVariables,
                userFunctions,
                userUnits,
                tokenMap,
                occurrences,
                symbols);

            foreach (var stmt in program.Statements)
            {
                WalkStatement(stmt, ctx, ImmutableDictionary<string, LspRange>.Empty);

                if (evalTimedOut || cancellation.IsCancellationRequested)
                {
                    continue;
                }

                if (stmt is LoadStatement && (importResolver is null || options.EvaluateLoads == LoadEvaluationMode.Off))
                {
                    continue;
                }

                using var evalCts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                if (options.EvalTimeoutMs > 0)
                {
                    evalCts.CancelAfter(options.EvalTimeoutMs);
                }

                var evaluator = new Evaluator(
                    units,
                    options.EvaluateLoads == LoadEvaluationMode.Off ? null : importResolver,
                    MergeImportInto,
                    evalCts.Token,
                    settings.AngleMode,
                    settings.Complex,
                    settings.Strict,
                    settings.UnitsEnabled,
                    settings.UseFloat64);

                try
                {
                    var singleProgram = new CalcProgram([stmt]);
                    var (values, nextEnv, warnings) = evaluator.EvaluateProgramWithWarnings(singleProgram, env);
                    env = nextEnv;

                    foreach (var warning in warnings)
                    {
                        var warnRange = ToRange(
                            new SourceSpan(chunk.StartLine, 1, Math.Max(1, lines[chunk.StartLine - 1].Length)),
                            lines);
                        diagnostics.Add(new DiagnosticItem(warnRange, DiagnosticSeverity.Warning, "warning", warning.Message));
                    }

                    // Record evaluated values for hover, inlay hints, and live preview.
                    if (stmt is LetBinding letBinding && env.TryLookup(letBinding.Name, out var boundVal) && boundVal is not null)
                    {
                        if (userVariables.TryGetValue(letBinding.Name, out var rec))
                        {
                            userVariables[letBinding.Name] = rec with { Value = boundVal };
                        }

                        previewItems.Add(BuildPreviewItem(
                            chunk.StartLine - 1, chunk.Text.Trim(), letBinding.Name, boundVal, settings));

                        if (options.InlineResults)
                        {
                            var formatted = FormatInlineValue(boundVal, settings);
                            var endLine = FindStatementEndLine(chunk, lines);
                            var tooltip = boundVal is PlotValue pv
                                ? $"{letBinding.Name} = <plot: {pv.Summary}>"
                                : $"{letBinding.Name} = {ValueFormatter.Format(boundVal, settings.Precision, settings.Notation, settings.IntegerBase)}";
                            inlayHints.Add(new InlayHintItem(
                                new LspPosition(endLine, lines[endLine].Length),
                                $"  # => {formatted}",
                                tooltip));
                        }
                    }
                    else if (stmt is LoadStatement)
                    {
                        // Register any newly imported data columns as known variables.
                        foreach (var (bName, bVal) in env.Bindings)
                        {
                            if (bName != "ans" && !userVariables.ContainsKey(bName) && !userFunctions.ContainsKey(bName))
                            {
                                var stmtRange = ToRange(stmt.Span, lineOffset, lines);
                                userVariables[bName] = new UserBindingRecord(bName, stmtRange, bVal);
                            }
                        }
                    }
                    else if (stmt is not FunctionDefinition and not UnitDefinition && values.Length > 0)
                    {
                        var val = values[^1];
                        previewItems.Add(BuildPreviewItem(
                            chunk.StartLine - 1, chunk.Text.Trim(), null, val, settings));

                        if (options.InlineResults)
                        {
                            var formatted = FormatInlineValue(val, settings);
                            var endLine = FindStatementEndLine(chunk, lines);
                            var tooltip = val is PlotValue pv
                                ? $"<plot: {pv.Summary}>"
                                : ValueFormatter.Format(val, settings.Precision, settings.Notation, settings.IntegerBase);
                            inlayHints.Add(new InlayHintItem(
                                new LspPosition(endLine, lines[endLine].Length),
                                $"  # => {formatted}",
                                tooltip));
                        }
                    }
                }
                catch (CalcError evalErr)
                {
                    var located = evalErr.WithLineOffset(lineOffset);
                    if (located.Kind == ErrorKind.Timeout)
                    {
                        evalTimedOut = true;
                        var timeoutRange = ToRange(new SourceSpan(chunk.StartLine, 1, Math.Max(1, lines[chunk.StartLine - 1].Length)), lines);
                        diagnostics.Add(new DiagnosticItem(
                            timeoutRange,
                            DiagnosticSeverity.Warning,
                            "timeout",
                            $"live evaluation timed out after {options.EvalTimeoutMs} ms; remaining expressions were not evaluated"));
                    }
                    else
                    {
                        diagnostics.Add(ToDiagnostic(located, lines));
                        previewItems.Add(new PreviewItem(
                            chunk.StartLine - 1,
                            chunk.Text.Trim(),
                            null,
                            "error",
                            ErrorFormatter.Format(located)));
                    }
                }
                catch (OperationCanceledException)
                {
                    evalTimedOut = true;
                }
            }
        }

        var sortedTokens = tokenMap.Values
            .OrderBy(t => t.Line)
            .ThenBy(t => t.Character)
            .ToImmutableArray();

        var notebookResolver = options.EvaluateLoads == LoadEvaluationMode.Off ? null : importResolver;
        var notebookTimeoutMs = options.EvalTimeoutMs;
        var preCanceled = cancellation.IsCancellationRequested;
        var notebook = new Lazy<CalcDocument>(() =>
            DocumentBuilder.Build(
                source,
                importResolver: notebookResolver,
                cancellation: preCanceled ? new CancellationToken(true) : CancellationToken.None,
                evalTimeoutMs: notebookTimeoutMs));

        return new AnalyzedDocument(
            lines,
            sortedTokens,
            diagnostics.ToImmutable(),
            symbols.ToImmutable(),
            inlayHints.ToImmutable(),
            previewItems.ToImmutable(),
            notebook,
            occurrences.ToImmutableArray(),
            units,
            settings,
            userVariables.ToImmutableDictionary(StringComparer.Ordinal),
            userFunctions.ToImmutableDictionary(StringComparer.Ordinal),
            userUnits.ToImmutableDictionary(StringComparer.Ordinal));
    }

    private static void AnalyzeDirective(
        StatementChunk chunk,
        string[] lines,
        ref CalcSettings settings,
        Dictionary<(int, int), SemanticToken> tokenMap,
        ImmutableArray<DiagnosticItem>.Builder diagnostics)
    {
        var line0 = chunk.StartLine - 1;
        var raw = chunk.Text;
        var hashIdx = raw.IndexOf('#');
        var codePart = hashIdx >= 0 ? raw[..hashIdx] : raw;
        var startCol = 0;
        while (startCol < codePart.Length && char.IsWhiteSpace(codePart[startCol]))
        {
            startCol++;
        }

        var parts = codePart.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return;
        }

        var dirName = parts[0];
        tokenMap[(line0, startCol)] = new SemanticToken(line0, startCol, dirName.Length, SemanticTokenKind.Keyword);

        var span = new SourceSpan(chunk.StartLine, startCol + 1, Math.Max(1, codePart.Trim().Length));
        var arg = parts.Length > 1 ? parts[1] : null;
        if (parts.Length > 2)
        {
            diagnostics.Add(new DiagnosticItem(
                ToRange(span, lines),
                DiagnosticSeverity.Error,
                "parse",
                $"unexpected extra argument to {dirName}"));
            return;
        }

        switch (dirName)
        {
            case ":precision":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p >= 1)
                {
                    settings = settings with { Precision = p };
                }
                else
                {
                    diagnostics.Add(new DiagnosticItem(
                        ToRange(span, lines),
                        DiagnosticSeverity.Error,
                        "parse",
                        ":precision expects a positive integer (>= 1)"));
                }

                break;

            case ":angle":
                var angle = arg switch
                {
                    "rad" => AngleMode.Radians,
                    "deg" => AngleMode.Degrees,
                    "grad" => AngleMode.Gradians,
                    _ => (AngleMode?)null,
                };
                if (angle is { } mode)
                {
                    settings = settings with { AngleMode = mode };
                }
                else
                {
                    diagnostics.Add(new DiagnosticItem(
                        ToRange(span, lines),
                        DiagnosticSeverity.Error,
                        "parse",
                        ":angle expects one of rad, deg, grad"));
                }

                break;

            case ":base":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var radix)
                    && radix is 2 or 8 or 10 or 16)
                {
                    settings = settings with { IntegerBase = radix };
                }
                else
                {
                    diagnostics.Add(new DiagnosticItem(
                        ToRange(span, lines),
                        DiagnosticSeverity.Error,
                        "parse",
                        ":base expects one of 2, 8, 10, 16"));
                }

                break;

            default:
                diagnostics.Add(new DiagnosticItem(
                    ToRange(span, lines),
                    DiagnosticSeverity.Error,
                    "parse",
                    $"unknown batch directive '{dirName}'; supported directives: :precision, :angle, :base"));
                break;
        }
    }

    private static void CollectComments(string[] lines, Dictionary<(int, int), SemanticToken> tokenMap)
    {
        for (var lineIdx = 0; lineIdx < lines.Length; lineIdx++)
        {
            var line = lines[lineIdx];
            var inString = false;
            for (var col = 0; col < line.Length; col++)
            {
                var ch = line[col];
                if (ch == '"')
                {
                    inString = !inString;
                }
                else if (ch == '#' && !inString)
                {
                    tokenMap[(lineIdx, col)] = new SemanticToken(
                        lineIdx,
                        col,
                        line.Length - col,
                        SemanticTokenKind.Comment);
                    break;
                }
            }
        }
    }

    private static void EmitBaseLexicalTokens(
        IReadOnlyList<Token> tokens,
        int lineOffset,
        Dictionary<(int, int), SemanticToken> tokenMap)
    {
        foreach (var tok in tokens)
        {
            if (tok.Span.Line <= 0 || tok.Span.Length <= 0)
            {
                continue;
            }

            var line0 = lineOffset + tok.Span.Line - 1;
            var char0 = Math.Max(0, tok.Span.Column - 1);

            SemanticTokenKind? kind = tok.Kind switch
            {
                TokenKind.Let or TokenKind.If or TokenKind.Then or TokenKind.Else
                    or TokenKind.For or TokenKind.In or TokenKind.True or TokenKind.False
                    or TokenKind.NaN => SemanticTokenKind.Keyword,
                TokenKind.Integer or TokenKind.Float or TokenKind.Complex => SemanticTokenKind.Number,
                TokenKind.String => SemanticTokenKind.String,
                TokenKind.Equals or TokenKind.FatArrow or TokenKind.Arrow
                    or TokenKind.EqualEqual or TokenKind.BangEqual
                    or TokenKind.Less or TokenKind.LessEqual or TokenKind.Greater or TokenKind.GreaterEqual
                    or TokenKind.AmpAmp or TokenKind.PipePipe or TokenKind.Bang
                    or TokenKind.Plus or TokenKind.Minus or TokenKind.Star or TokenKind.Slash
                    or TokenKind.Caret or TokenKind.Percent or TokenKind.DotDot
                    or TokenKind.PipeForward or TokenKind.Dot or TokenKind.PlusMinus
                    or TokenKind.DotStar or TokenKind.DotSlash or TokenKind.DotCaret
                    or TokenKind.DotPlus or TokenKind.DotMinus => SemanticTokenKind.Operator,
                TokenKind.Underscore => SemanticTokenKind.Parameter,
                _ => null,
            };

            if (kind is { } k)
            {
                tokenMap[(line0, char0)] = new SemanticToken(line0, char0, tok.Span.Length, k);
            }
        }
    }

    private static void WalkStatement(
        Expr stmt,
        WalkContext ctx,
        ImmutableDictionary<string, LspRange> localParams)
    {
        switch (stmt)
        {
            case LetBinding letBinding:
                {
                    // Walk RHS in the outer scope BEFORE adding the new binding (matches evaluator).
                    WalkExpr(letBinding.Value, ctx, localParams);

                    var nameToken = FindIdentifierAfter(ctx.Tokens, letBinding.Span, letBinding.Name);
                    var nameRange = nameToken is { } nt
                        ? ToRange(nt.Span, ctx.LineOffset)
                        : ToRange(letBinding.Span, ctx.LineOffset);
                    var fullRange = ToRange(letBinding.Span, ctx.LineOffset);

                    SetToken(ctx.TokenMap, nameRange, SemanticTokenKind.Variable, SemanticTokenModifiers.Declaration);
                    ctx.Occurrences.Add(new TokenOccurrence(nameRange, letBinding.Name, OccurrenceKind.Variable));

                    ctx.UserVariables[letBinding.Name] = new UserBindingRecord(letBinding.Name, nameRange, null);
                    ctx.UserFunctions.Remove(letBinding.Name);
                    ctx.Symbols.Add(new SymbolInfo(letBinding.Name, SymbolKind.Variable, "let", fullRange, nameRange));
                    break;
                }

            case FunctionDefinition fnDef:
                {
                    var headerTokens = FindFunctionHeaderTokens(ctx.Tokens, fnDef);
                    var nameRange = headerTokens.NameSpan is { } ns
                        ? ToRange(ns, ctx.LineOffset)
                        : ToRange(fnDef.Span, ctx.LineOffset);
                    var fullRange = ToRange(fnDef.Span, ctx.LineOffset);

                    SetToken(ctx.TokenMap, nameRange, SemanticTokenKind.Function, SemanticTokenModifiers.Declaration);
                    ctx.Occurrences.Add(new TokenOccurrence(nameRange, fnDef.Name, OccurrenceKind.UserFunction));

                    var paramScope = localParams;
                    for (var i = 0; i < fnDef.Parameters.Length; i++)
                    {
                        var pName = fnDef.Parameters[i];
                        if (i < headerTokens.ParamSpans.Count)
                        {
                            var pRange = ToRange(headerTokens.ParamSpans[i], ctx.LineOffset);
                            SetToken(ctx.TokenMap, pRange, SemanticTokenKind.Parameter, SemanticTokenModifiers.Declaration);
                            ctx.Occurrences.Add(new TokenOccurrence(pRange, pName, OccurrenceKind.Parameter, pRange));
                            paramScope = paramScope.SetItem(pName, pRange);
                        }
                        else
                        {
                            paramScope = paramScope.SetItem(pName, nameRange);
                        }
                    }

                    // Register function before walking body so recursive self-calls highlight as Function.
                    var sig = $"let {fnDef.Name} {string.Join(' ', fnDef.Parameters)} = ...";
                    ctx.UserFunctions[fnDef.Name] = new UserFunctionRecord(fnDef.Name, fnDef.Parameters, nameRange);
                    ctx.UserVariables.Remove(fnDef.Name);
                    ctx.Symbols.Add(new SymbolInfo(fnDef.Name, SymbolKind.Function, sig, fullRange, nameRange));

                    var bodyScope = paramScope;
                    foreach (var bodyStmt in fnDef.Body.Statements)
                    {
                        if (bodyStmt is LetBinding local)
                        {
                            WalkExpr(local.Value, ctx, bodyScope);
                            if (FindIdentifierAfter(ctx.Tokens, local.Span, local.Name) is { } lTok)
                            {
                                var lRange = ToRange(lTok.Span, ctx.LineOffset);
                                SetToken(ctx.TokenMap, lRange, SemanticTokenKind.Variable, SemanticTokenModifiers.Declaration);
                                ctx.Occurrences.Add(new TokenOccurrence(lRange, local.Name, OccurrenceKind.Parameter, lRange));
                                bodyScope = bodyScope.SetItem(local.Name, lRange);
                            }
                        }
                        else if (bodyStmt is FunctionDefinition nestedFn)
                        {
                            var nestedHeader = FindFunctionHeaderTokens(ctx.Tokens, nestedFn);
                            var nestedNameRange = nestedHeader.NameSpan is { } nns
                                ? ToRange(nns, ctx.LineOffset)
                                : ToRange(nestedFn.Span, ctx.LineOffset);
                            SetToken(ctx.TokenMap, nestedNameRange, SemanticTokenKind.Function, SemanticTokenModifiers.Declaration);
                            bodyScope = bodyScope.SetItem(nestedFn.Name, nestedNameRange);
                            WalkExpr(nestedFn.Body.Return, ctx, bodyScope);
                        }
                    }

                    WalkExpr(fnDef.Body.Return, ctx, bodyScope);
                    break;
                }

            case UnitDefinition unitDef:
                {
                    // Soft keyword `unit`
                    if (FindIdentifierAt(ctx.Tokens, unitDef.Span, "unit") is { } unitKw)
                    {
                        SetToken(ctx.TokenMap, ToRange(unitKw.Span, ctx.LineOffset), SemanticTokenKind.Keyword);
                    }

                    var nameRange = FindIdentifierAfter(ctx.Tokens, unitDef.Span, unitDef.Name) is { } nameTok
                        ? ToRange(nameTok.Span, ctx.LineOffset)
                        : ToRange(unitDef.Span, ctx.LineOffset);
                    var fullRange = ToRange(unitDef.Span, ctx.LineOffset);

                    SetToken(ctx.TokenMap, nameRange, SemanticTokenKind.Type, SemanticTokenModifiers.Declaration);
                    ctx.Occurrences.Add(new TokenOccurrence(nameRange, unitDef.Name, OccurrenceKind.Unit));

                    WalkExpr(unitDef.Coefficient, ctx, localParams);
                    WalkUnitExpr(unitDef.Definition, ctx);

                    ctx.UserUnits[unitDef.Name] = new UserUnitRecord(unitDef.Name, nameRange, unitDef.Definition.DisplayName);
                    ctx.Symbols.Add(new SymbolInfo(
                        unitDef.Name,
                        SymbolKind.Unit,
                        $"unit {unitDef.Name}",
                        fullRange,
                        nameRange));
                    break;
                }

            case LoadStatement loadStmt:
                {
                    if (FindIdentifierAt(ctx.Tokens, loadStmt.Span, "load") is { } loadKw)
                    {
                        SetToken(ctx.TokenMap, ToRange(loadKw.Span, ctx.LineOffset), SemanticTokenKind.Keyword);
                    }

                    break;
                }

            default:
                WalkExpr(stmt, ctx, localParams);
                break;
        }
    }

    private static void WalkExpr(
        Expr expr,
        WalkContext ctx,
        ImmutableDictionary<string, LspRange> localParams)
    {
        switch (expr)
        {
            case Identifier id:
                {
                    var range = ToRange(id.Span, ctx.LineOffset);
                    if (localParams.TryGetValue(id.Name, out var paramDef))
                    {
                        SetToken(ctx.TokenMap, range, SemanticTokenKind.Parameter);
                        ctx.Occurrences.Add(new TokenOccurrence(range, id.Name, OccurrenceKind.Parameter, paramDef));
                    }
                    else if (ctx.UserFunctions.ContainsKey(id.Name))
                    {
                        SetToken(ctx.TokenMap, range, SemanticTokenKind.Function);
                        ctx.Occurrences.Add(new TokenOccurrence(range, id.Name, OccurrenceKind.UserFunction));
                    }
                    else if (ctx.UserVariables.ContainsKey(id.Name))
                    {
                        SetToken(ctx.TokenMap, range, SemanticTokenKind.Variable);
                        ctx.Occurrences.Add(new TokenOccurrence(range, id.Name, OccurrenceKind.Variable));
                    }
                    else if (BuiltinFunctions.TryGetInfo(id.Name, out _) || HigherOrderFunctions.IsHigherOrder(id.Name))
                    {
                        SetToken(ctx.TokenMap, range, SemanticTokenKind.Function, SemanticTokenModifiers.DefaultLibrary);
                        ctx.Occurrences.Add(new TokenOccurrence(range, id.Name, OccurrenceKind.BuiltinFunction));
                    }
                    else if (Constants.Lookup(id.Name) is not null)
                    {
                        SetToken(
                            ctx.TokenMap,
                            range,
                            SemanticTokenKind.Variable,
                            SemanticTokenModifiers.Readonly | SemanticTokenModifiers.DefaultLibrary);
                        ctx.Occurrences.Add(new TokenOccurrence(range, id.Name, OccurrenceKind.Constant));
                    }
                    else
                    {
                        SetToken(ctx.TokenMap, range, SemanticTokenKind.Variable);
                        ctx.Occurrences.Add(new TokenOccurrence(range, id.Name, OccurrenceKind.Variable));
                    }

                    break;
                }

            case UnaryOp u:
                WalkExpr(u.Operand, ctx, localParams);
                break;

            case BinaryOp b:
                WalkExpr(b.Left, ctx, localParams);
                WalkExpr(b.Right, ctx, localParams);
                break;

            case IfExpr i:
                WalkExpr(i.Condition, ctx, localParams);
                WalkExpr(i.Then, ctx, localParams);
                WalkExpr(i.Else, ctx, localParams);
                break;

            case FunctionApplication app:
                WalkExpr(app.Callee, ctx, localParams);
                WalkExpr(app.Argument, ctx, localParams);
                break;

            case UnitAttachment ua:
                WalkExpr(ua.Value, ctx, localParams);
                WalkUnitExpr(ua.Unit, ctx);
                break;

            case UnitConversion uc:
                WalkExpr(uc.Value, ctx, localParams);
                WalkUnitExpr(uc.TargetUnit, ctx);
                break;

            case WithUnit wu:
                if (FindIdentifierAt(ctx.Tokens, wu.Span, "withUnit") is { } withUnitKw)
                {
                    SetToken(ctx.TokenMap, ToRange(withUnitKw.Span, ctx.LineOffset), SemanticTokenKind.Keyword);
                }

                WalkUnitExpr(wu.Unit, ctx);
                WalkExpr(wu.Value, ctx, localParams);
                break;

            case VectorLiteral vl:
                foreach (var el in vl.Elements)
                {
                    WalkExpr(el, ctx, localParams);
                }

                break;

            case MatrixLiteral ml:
                foreach (var row in ml.RowsExprs)
                {
                    foreach (var el in row)
                    {
                        WalkExpr(el, ctx, localParams);
                    }
                }

                break;

            case RangeLiteral rl:
                WalkExpr(rl.Start, ctx, localParams);
                WalkExpr(rl.End, ctx, localParams);
                if (rl.Step is not null)
                {
                    WalkExpr(rl.Step, ctx, localParams);
                }

                break;

            case Indexing idx:
                WalkExpr(idx.Collection, ctx, localParams);
                WalkExpr(idx.Index, ctx, localParams);
                if (idx.SecondIndex is not null)
                {
                    WalkExpr(idx.SecondIndex, ctx, localParams);
                }

                break;

            case PipelineExpr pipe:
                WalkExpr(pipe.Left, ctx, localParams);
                WalkExpr(pipe.Right, ctx, localParams);
                break;

            case RecordLiteral rec:
                foreach (var (_, valExpr, keySpan) in rec.Fields)
                {
                    if (keySpan.Line > 0)
                    {
                        var keyRange = ToRange(keySpan, ctx.LineOffset);
                        SetToken(ctx.TokenMap, keyRange, SemanticTokenKind.Variable, SemanticTokenModifiers.Declaration);
                    }

                    WalkExpr(valExpr, ctx, localParams);
                }

                break;

            case FieldAccess fa:
                {
                    WalkExpr(fa.Target, ctx, localParams);
                    var fieldRange = ToRange(fa.FieldSpan, ctx.LineOffset);
                    var accessPath = TryBuildFieldAccessPath(fa);
                    var isPhys = accessPath is not null
                        && accessPath.StartsWith("phys.", StringComparison.Ordinal)
                        && !ctx.UserVariables.ContainsKey("phys");
                    var modifiers = isPhys
                        ? SemanticTokenModifiers.Readonly | SemanticTokenModifiers.DefaultLibrary
                        : SemanticTokenModifiers.None;
                    SetToken(ctx.TokenMap, fieldRange, SemanticTokenKind.Variable, modifiers);
                    if (accessPath is not null)
                    {
                        ctx.Occurrences.Add(new TokenOccurrence(fieldRange, accessPath, OccurrenceKind.Field));
                    }

                    break;
                }

            case ArrowLambda lambda:
                {
                    var nextParams = localParams;
                    var paramSpans = FindLambdaParamTokens(ctx.Tokens, lambda);
                    for (var i = 0; i < lambda.Params.Length; i++)
                    {
                        var pName = lambda.Params[i];
                        if (i < paramSpans.Count)
                        {
                            var pRange = ToRange(paramSpans[i], ctx.LineOffset);
                            SetToken(ctx.TokenMap, pRange, SemanticTokenKind.Parameter, SemanticTokenModifiers.Declaration);
                            ctx.Occurrences.Add(new TokenOccurrence(pRange, pName, OccurrenceKind.Parameter, pRange));
                            nextParams = nextParams.SetItem(pName, pRange);
                        }
                        else
                        {
                            // Synthetic underscore lambda parameter (e.g. `_ * 2`).
                            nextParams = nextParams.SetItem(pName, ToRange(lambda.Span, ctx.LineOffset));
                        }
                    }

                    WalkExpr(lambda.Body, ctx, nextParams);
                    break;
                }

            case Comprehension comp:
                {
                    var nextParams = localParams;
                    var clauseParamSpans = FindComprehensionVarTokens(ctx.Tokens, comp);
                    for (var i = 0; i < comp.Clauses.Length; i++)
                    {
                        var clause = comp.Clauses[i];
                        WalkExpr(clause.Source, ctx, nextParams);

                        if (i < clauseParamSpans.Count)
                        {
                            var vRange = ToRange(clauseParamSpans[i], ctx.LineOffset);
                            SetToken(ctx.TokenMap, vRange, SemanticTokenKind.Parameter, SemanticTokenModifiers.Declaration);
                            ctx.Occurrences.Add(new TokenOccurrence(vRange, clause.Variable, OccurrenceKind.Parameter, vRange));
                            nextParams = nextParams.SetItem(clause.Variable, vRange);
                        }
                        else
                        {
                            nextParams = nextParams.SetItem(clause.Variable, ToRange(comp.Span, ctx.LineOffset));
                        }
                    }

                    if (comp.Filter is not null)
                    {
                        WalkExpr(comp.Filter, ctx, nextParams);
                    }

                    WalkExpr(comp.Body, ctx, nextParams);
                    break;
                }

            case NumberLiteral or ComplexLiteral or BooleanLiteral or NaNLiteral or StringLiteral:
                break;
        }
    }

    private static void WalkUnitExpr(UnitExpr unitExpr, WalkContext ctx)
    {
        foreach (var factor in unitExpr.Factors)
        {
            if (factor.Span.Line <= 0)
            {
                continue;
            }

            // UnitFactor.Span includes any trailing `^exp`; narrow to just the unit identifier name.
            var nameSpan = factor.Span with { Length = factor.Name.Length };
            var range = ToRange(nameSpan, ctx.LineOffset);
            var isCustom = ctx.UserUnits.ContainsKey(factor.Name);
            var modifiers = isCustom ? SemanticTokenModifiers.None : SemanticTokenModifiers.DefaultLibrary;
            SetToken(ctx.TokenMap, range, SemanticTokenKind.Type, modifiers);
            ctx.Occurrences.Add(new TokenOccurrence(range, factor.Name, OccurrenceKind.Unit));
        }
    }

    private static void SetToken(
        Dictionary<(int, int), SemanticToken> tokenMap,
        LspRange range,
        SemanticTokenKind kind,
        SemanticTokenModifiers modifiers = SemanticTokenModifiers.None)
    {
        var len = Math.Max(1, range.End.Character - range.Start.Character);
        tokenMap[(range.Start.Line, range.Start.Character)] =
            new SemanticToken(range.Start.Line, range.Start.Character, len, kind, modifiers);
    }

    private static Token? FindIdentifierAt(IReadOnlyList<Token> tokens, SourceSpan startSpan, string name)
    {
        foreach (var tok in tokens)
        {
            if (tok.Kind == TokenKind.Identifier
                && tok.Lexeme == name
                && tok.Span.Line == startSpan.Line
                && tok.Span.Column == startSpan.Column)
            {
                return tok;
            }
        }

        return null;
    }

    private static Token? FindIdentifierAfter(IReadOnlyList<Token> tokens, SourceSpan startSpan, string name)
    {
        foreach (var tok in tokens)
        {
            if (tok.Kind == TokenKind.Identifier
                && tok.Lexeme == name
                && (tok.Span.Line > startSpan.Line
                    || (tok.Span.Line == startSpan.Line && tok.Span.Column >= startSpan.Column)))
            {
                return tok;
            }
        }

        return null;
    }

    private static (SourceSpan? NameSpan, List<SourceSpan> ParamSpans) FindFunctionHeaderTokens(
        IReadOnlyList<Token> tokens,
        FunctionDefinition fnDef)
    {
        var paramSpans = new List<SourceSpan>();
        SourceSpan? nameSpan = null;
        var seenLet = false;

        foreach (var tok in tokens)
        {
            if (tok.Span.Line < fnDef.Span.Line
                || (tok.Span.Line == fnDef.Span.Line && tok.Span.Column < fnDef.Span.Column))
            {
                continue;
            }

            if (!seenLet)
            {
                if (tok.Kind == TokenKind.Let)
                {
                    seenLet = true;
                }

                continue;
            }

            if (tok.Kind == TokenKind.Equals)
            {
                break;
            }

            if (tok.Kind == TokenKind.Identifier)
            {
                if (nameSpan is null && tok.Lexeme == fnDef.Name)
                {
                    nameSpan = tok.Span;
                }
                else if (nameSpan is not null && paramSpans.Count < fnDef.Parameters.Length
                    && tok.Lexeme == fnDef.Parameters[paramSpans.Count])
                {
                    paramSpans.Add(tok.Span);
                }
            }
        }

        return (nameSpan, paramSpans);
    }

    private static List<SourceSpan> FindLambdaParamTokens(IReadOnlyList<Token> tokens, ArrowLambda lambda)
    {
        var result = new List<SourceSpan>();
        if (lambda.Params.Length == 0 || lambda.Params[0].StartsWith('_'))
        {
            return result;
        }

        // Locate the first `->` at or after lambda.Span and match parameter tokens immediately preceding it.
        var arrowIdx = -1;
        for (var i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            if (tok.Kind == TokenKind.Arrow
                && (tok.Span.Line > lambda.Span.Line
                    || (tok.Span.Line == lambda.Span.Line && tok.Span.Column >= lambda.Span.Column)))
            {
                arrowIdx = i;
                break;
            }
        }

        if (arrowIdx < 0)
        {
            return result;
        }

        var matched = new Stack<SourceSpan>();
        var pIdx = lambda.Params.Length - 1;
        for (var i = arrowIdx - 1; i >= 0 && pIdx >= 0; i--)
        {
            var tok = tokens[i];
            if (tok.Kind == TokenKind.Identifier && tok.Lexeme == lambda.Params[pIdx])
            {
                matched.Push(tok.Span);
                pIdx--;
            }
            else if (tok.Kind is TokenKind.LParen or TokenKind.Comma)
            {
                if (tok.Kind == TokenKind.LParen)
                {
                    break;
                }
            }
        }

        while (matched.Count > 0)
        {
            result.Add(matched.Pop());
        }

        return result;
    }

    private static List<SourceSpan> FindComprehensionVarTokens(IReadOnlyList<Token> tokens, Comprehension comp)
    {
        var result = new List<SourceSpan>();
        var clauseIdx = 0;

        for (var i = 0; i + 1 < tokens.Count && clauseIdx < comp.Clauses.Length; i++)
        {
            var tok = tokens[i];
            if (tok.Span.Line < comp.Span.Line
                || (tok.Span.Line == comp.Span.Line && tok.Span.Column < comp.Span.Column))
            {
                continue;
            }

            if (tok.Kind == TokenKind.For
                && tokens[i + 1].Kind == TokenKind.Identifier
                && tokens[i + 1].Lexeme == comp.Clauses[clauseIdx].Variable)
            {
                result.Add(tokens[i + 1].Span);
                clauseIdx++;
            }
        }

        return result;
    }

    private static string FormatInlineValue(CalcValue value, CalcSettings settings)
    {
        if (value is PlotValue pv)
        {
            var summary = $"<plot: {pv.Summary}>";
            return summary.Length <= 64 ? summary : summary[..63] + "…";
        }

        var formatted = ValueFormatter.Format(value, settings.Precision, settings.Notation, settings.IntegerBase);
        var singleLine = formatted.Replace("\r\n", " ").Replace('\n', ' ');
        const int maxLen = 64;
        return singleLine.Length <= maxLen ? singleLine : singleLine[..(maxLen - 1)] + "…";
    }

    private static PreviewItem BuildPreviewItem(
        int line, string expression, string? bindingName, CalcValue value, CalcSettings settings)
    {
        var kind = value switch
        {
            IntegerValue or ScalarValue or NaNValue => "scalar",
            UncertainValue => "uncertain",
            ComplexValue => "complex",
            VectorValue => "vector",
            MatrixValue => "matrix",
            RecordValue => "record",
            PlotValue => "plot",
            StringValue => "string",
            BooleanValue => "boolean",
            FunctionValue => "function",
            _ => "scalar",
        };

        var unit = value.Unit?.DisplayName;
        if (value is PlotValue pv)
        {
            return new PreviewItem(
                line, expression, bindingName, kind, pv.Summary, unit, null, pv.RenderSvg());
        }

        ImmutableArray<ImmutableArray<string>>? matrixRows = null;
        if (value is MatrixValue m && m.Rows <= 50 && m.Cols <= 50)
        {
            var rowsBuilder = ImmutableArray.CreateBuilder<ImmutableArray<string>>(m.Rows);
            for (var r = 0; r < m.Rows; r++)
            {
                var rowBuilder = ImmutableArray.CreateBuilder<string>(m.Cols);
                for (var c = 0; c < m.Cols; c++)
                {
                    var cell = m.At(r, c);
                    var cellText = ValueFormatter.Format(cell, settings.Precision, settings.Notation, settings.IntegerBase);
                    rowBuilder.Add(cellText);
                }

                rowsBuilder.Add(rowBuilder.MoveToImmutable());
            }

            matrixRows = rowsBuilder.MoveToImmutable();
        }

        var text = ValueFormatter.Format(value, settings.Precision, settings.Notation, settings.IntegerBase);
        return new PreviewItem(line, expression, bindingName, kind, text, unit, matrixRows, null);
    }

    private static int FindStatementEndLine(StatementChunk chunk, string[] lines)
    {
        var endLine = Math.Clamp(chunk.EndLine - 1, 0, Math.Max(0, lines.Length - 1));
        while (endLine > chunk.StartLine - 1 && string.IsNullOrWhiteSpace(lines[endLine]))
        {
            endLine--;
        }

        return endLine;
    }

    private static DiagnosticItem ToDiagnostic(CalcError error, string[] lines)
    {
        var range = ToRange(error.Span, lines);
        var code = ErrorFormatter.KindToken(error.Kind);
        var msg = error.Hint is null ? error.Message : $"{error.Message} ({error.Hint})";
        return new DiagnosticItem(range, DiagnosticSeverity.Error, code, msg, error.Hint, error.Suggestion);
    }

    private static LspRange ToRange(SourceSpan span, int lineOffset, string[]? lines = null)
    {
        var adjusted = span.Line > 0 ? span with { Line = span.Line + lineOffset } : span;
        return ToRange(adjusted, lines);
    }

    private static LspRange ToRange(SourceSpan span, string[]? lines = null)
    {
        var line0 = Math.Max(0, span.Line - 1);
        if (lines is not null && line0 >= lines.Length)
        {
            line0 = Math.Max(0, lines.Length - 1);
        }

        var col0 = Math.Max(0, span.Column - 1);
        var len = Math.Max(1, span.Length);

        if (lines is not null && line0 < lines.Length)
        {
            var lineLen = lines[line0].Length;
            col0 = Math.Min(col0, lineLen);
            var endCol = Math.Min(col0 + len, Math.Max(lineLen, col0 + 1));
            return new LspRange(new LspPosition(line0, col0), new LspPosition(line0, endCol));
        }

        return new LspRange(new LspPosition(line0, col0), new LspPosition(line0, col0 + len));
    }

    private static IEnumerable<StatementChunk> SplitStatements(string[] lines)
    {
        var buffer = new StringBuilder();
        var chunkStartLine = 1;

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNumber = i + 1;
            var line = lines[i];

            if (buffer.Length == 0)
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
                {
                    continue;
                }

                if (line.TrimStart().StartsWith(':'))
                {
                    yield return new StatementChunk(line, lineNumber, lineNumber);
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
            if (InputCompleteness.Classify(accumulated) != Completeness.Complete)
            {
                continue;
            }

            yield return new StatementChunk(accumulated, chunkStartLine, lineNumber);
            buffer.Clear();
        }

        if (buffer.Length > 0)
        {
            var remainder = buffer.ToString();
            if (!string.IsNullOrWhiteSpace(remainder))
            {
                yield return new StatementChunk(remainder, chunkStartLine, lines.Length);
            }
        }
    }

    internal static string FormatDimension(UnitDimension dim)
    {
        var parts = new List<string>();
        AddDim(parts, "L", dim.Length);
        AddDim(parts, "M", dim.Mass);
        AddDim(parts, "T", dim.Time);
        AddDim(parts, "I", dim.Current);
        AddDim(parts, "Θ", dim.Temperature);
        AddDim(parts, "N", dim.Amount);
        AddDim(parts, "J", dim.Luminosity);
        AddDim(parts, "A", dim.Angle);
        AddDim(parts, "D", dim.Data);
        return parts.Count == 0 ? "dimensionless" : $"[{string.Join(" · ", parts)}]";

        static void AddDim(List<string> list, string symbol, int exp)
        {
            if (exp == 0)
            {
                return;
            }

            list.Add(exp == 1 ? symbol : $"{symbol}^{exp}");
        }
    }

    internal static IReadOnlyList<(string Name, string Detail, string Docs)> GetDirectiveEntries() => Directives;

    internal static IReadOnlyList<string> GetKeywords() => Keywords;

    internal static bool TryGetHigherOrderDoc(string name, out (string Signature, string Description) doc) =>
        HigherOrderDocs.TryGetValue(name, out doc);

    private static string? TryBuildFieldAccessPath(FieldAccess fa)
    {
        var segments = new List<string> { fa.FieldName };
        var current = fa.Target;
        while (current is FieldAccess nested)
        {
            segments.Add(nested.FieldName);
            current = nested.Target;
        }

        if (current is not Identifier root)
        {
            return null;
        }

        segments.Add(root.Name);
        segments.Reverse();
        return string.Join('.', segments);
    }

    private readonly record struct StatementChunk(string Text, int StartLine, int EndLine);

    private sealed class WalkContext(
        IReadOnlyList<Token> tokens,
        int lineOffset,
        UnitRegistry units,
        HashSet<string> builtinUnitNames,
        Dictionary<string, UserBindingRecord> userVariables,
        Dictionary<string, UserFunctionRecord> userFunctions,
        Dictionary<string, UserUnitRecord> userUnits,
        Dictionary<(int, int), SemanticToken> tokenMap,
        List<TokenOccurrence> occurrences,
        ImmutableArray<SymbolInfo>.Builder symbols)
    {
        public IReadOnlyList<Token> Tokens { get; } = tokens;
        public int LineOffset { get; } = lineOffset;
        public UnitRegistry Units { get; } = units;
        public HashSet<string> BuiltinUnitNames { get; } = builtinUnitNames;
        public Dictionary<string, UserBindingRecord> UserVariables { get; } = userVariables;
        public Dictionary<string, UserFunctionRecord> UserFunctions { get; } = userFunctions;
        public Dictionary<string, UserUnitRecord> UserUnits { get; } = userUnits;
        public Dictionary<(int, int), SemanticToken> TokenMap { get; } = tokenMap;
        public List<TokenOccurrence> Occurrences { get; } = occurrences;
        public ImmutableArray<SymbolInfo>.Builder Symbols { get; } = symbols;
    }
}

internal enum OccurrenceKind
{
    Variable,
    UserFunction,
    BuiltinFunction,
    Constant,
    Unit,
    Parameter,
    Field,
}

internal readonly record struct TokenOccurrence(
    LspRange Range,
    string Name,
    OccurrenceKind Kind,
    LspRange? LocalDefinition = null);

internal sealed record UserBindingRecord(string Name, LspRange DefinitionRange, CalcValue? Value);

internal sealed record UserFunctionRecord(
    string Name,
    ImmutableArray<string> Parameters,
    LspRange DefinitionRange);

internal sealed record UserUnitRecord(string Name, LspRange DefinitionRange, string DefinitionText);

/// <summary>
/// Immutable analysis result for a single <c>.calc</c> document, serving LSP queries
/// (semantic tokens, hover, completions, go-to-definition, symbols, inlay hints, code actions).
/// </summary>
public sealed class AnalyzedDocument
{
    private readonly string[] _lines;
    private readonly Lazy<CalcDocument> _notebook;
    private readonly ImmutableArray<TokenOccurrence> _occurrences;
    private readonly UnitRegistry _units;
    private readonly CalcSettings _settings;
    private readonly ImmutableDictionary<string, UserBindingRecord> _userVariables;
    private readonly ImmutableDictionary<string, UserFunctionRecord> _userFunctions;
    private readonly ImmutableDictionary<string, UserUnitRecord> _userUnits;

    internal AnalyzedDocument(
        string[] lines,
        ImmutableArray<SemanticToken> semanticTokens,
        ImmutableArray<DiagnosticItem> diagnostics,
        ImmutableArray<SymbolInfo> symbols,
        ImmutableArray<InlayHintItem> inlayHints,
        ImmutableArray<PreviewItem> previewItems,
        Lazy<CalcDocument> notebook,
        ImmutableArray<TokenOccurrence> occurrences,
        UnitRegistry units,
        CalcSettings settings,
        ImmutableDictionary<string, UserBindingRecord> userVariables,
        ImmutableDictionary<string, UserFunctionRecord> userFunctions,
        ImmutableDictionary<string, UserUnitRecord> userUnits)
    {
        _lines = lines;
        SemanticTokens = semanticTokens;
        Diagnostics = diagnostics;
        Symbols = symbols;
        InlayHints = inlayHints;
        PreviewItems = previewItems;
        _notebook = notebook;
        _occurrences = occurrences;
        _units = units;
        _settings = settings;
        _userVariables = userVariables;
        _userFunctions = userFunctions;
        _userUnits = userUnits;
    }

    /// <summary>All classified semantic tokens in ascending source order.</summary>
    public ImmutableArray<SemanticToken> SemanticTokens { get; }

    /// <summary>All parse, runtime, unit, and advisory diagnostics.</summary>
    public ImmutableArray<DiagnosticItem> Diagnostics { get; }

    /// <summary>Top-level symbols declared in the document.</summary>
    public ImmutableArray<SymbolInfo> Symbols { get; }

    /// <summary>Inline evaluation result hints.</summary>
    public ImmutableArray<InlayHintItem> InlayHints { get; }

    /// <summary>Evaluated statement entries rendered by the VS Code live preview panel.</summary>
    public ImmutableArray<PreviewItem> PreviewItems { get; }

    /// <summary>
    /// Evaluated notebook document model containing prose blocks, directives, MathML/LaTeX equations,
    /// rich typed outputs, and non-fatal diagnostics, built lazily on first access.
    /// </summary>
    public CalcDocument Notebook => _notebook.Value;

    /// <summary>
    /// Encodes <see cref="SemanticTokens"/> into the flat LSP delta-encoded integer array
    /// (<c>[deltaLine, deltaStartChar, length, tokenType, tokenModifiers, ...]</c>).
    /// </summary>
    public int[] GetSemanticTokensData()
    {
        var data = new int[SemanticTokens.Length * 5];
        var prevLine = 0;
        var prevChar = 0;
        var idx = 0;

        foreach (var tok in SemanticTokens)
        {
            var deltaLine = tok.Line - prevLine;
            var deltaChar = deltaLine == 0 ? tok.Character - prevChar : tok.Character;
            data[idx++] = deltaLine;
            data[idx++] = deltaChar;
            data[idx++] = tok.Length;
            data[idx++] = (int)tok.Kind;
            data[idx++] = (int)tok.Modifiers;
            prevLine = tok.Line;
            prevChar = tok.Character;
        }

        return data;
    }

    /// <summary>Returns Markdown hover information at <paramref name="position"/>, or <see langword="null"/>.</summary>
    public HoverInfo? GetHover(LspPosition position)
    {
        foreach (var occ in _occurrences)
        {
            if (!occ.Range.Contains(position))
            {
                continue;
            }

            return occ.Kind switch
            {
                OccurrenceKind.Unit => BuildUnitHover(occ.Name, occ.Range),
                OccurrenceKind.UserFunction => BuildUserFunctionHover(occ.Name, occ.Range),
                OccurrenceKind.Variable => BuildVariableHover(occ.Name, occ.Range),
                OccurrenceKind.BuiltinFunction => BuildBuiltinHover(occ.Name, occ.Range),
                OccurrenceKind.Constant => BuildConstantHover(occ.Name, occ.Range),
                OccurrenceKind.Field => BuildFieldHover(occ.Name, occ.Range),
                OccurrenceKind.Parameter => new HoverInfo($"```calc\n(parameter) {occ.Name}\n```", occ.Range),
                _ => null,
            };
        }

        return null;
    }

    /// <summary>Returns the definition range of the symbol at <paramref name="position"/>, or <see langword="null"/>.</summary>
    public LspRange? GetDefinition(LspPosition position)
    {
        foreach (var occ in _occurrences)
        {
            if (!occ.Range.Contains(position))
            {
                continue;
            }

            if (occ.LocalDefinition is { } localDef)
            {
                return localDef;
            }

            if (occ.Kind == OccurrenceKind.Variable && _userVariables.TryGetValue(occ.Name, out var v))
            {
                return v.DefinitionRange;
            }

            if (occ.Kind == OccurrenceKind.UserFunction && _userFunctions.TryGetValue(occ.Name, out var f))
            {
                return f.DefinitionRange;
            }

            if (occ.Kind == OccurrenceKind.Unit && _userUnits.TryGetValue(occ.Name, out var u))
            {
                return u.DefinitionRange;
            }
        }

        return null;
    }

    /// <summary>Returns context-aware completion entries for <paramref name="position"/>.</summary>
    public IReadOnlyList<CompletionEntry> GetCompletions(LspPosition position)
    {
        if (position.Line < 0 || position.Line >= _lines.Length)
        {
            return Array.Empty<CompletionEntry>();
        }

        var line = _lines[position.Line];
        var col = Math.Clamp(position.Character, 0, line.Length);
        var beforeCaret = line[..col];

        // Find the active identifier/directive prefix ending at col.
        var tokenStart = col;
        while (tokenStart > 0 && IsCompletionChar(beforeCaret[tokenStart - 1]))
        {
            tokenStart--;
        }

        var prefix = beforeCaret[tokenStart..col];
        var trimmed = beforeCaret.TrimStart();

        // 1. Batch directives (`:precision`, `:angle`, `:base`).
        if (trimmed.StartsWith(':') && !trimmed.Contains(' '))
        {
            return DocumentAnalyzer.GetDirectiveEntries()
                .Where(d => d.Name.StartsWith(prefix, StringComparison.Ordinal))
                .Select(d => new CompletionEntry(d.Name, CompletionKind.Keyword, d.Detail, d.Docs))
                .ToList();
        }

        // 1.5. Record member-access completions (`phys.`, `phys.k`, `rec.f`).
        if (tokenStart > 0 && beforeCaret[tokenStart - 1] == '.')
        {
            var dotPos = tokenStart - 1;
            var pathStart = dotPos;
            while (pathStart > 0 && (char.IsLetterOrDigit(beforeCaret[pathStart - 1])
                                     || beforeCaret[pathStart - 1] is '_' or '.'))
            {
                pathStart--;
            }

            var targetPath = beforeCaret[pathStart..dotPos];
            if (TryResolveRecordPath(targetPath) is { } targetRecord)
            {
                var isPhys = targetPath == "phys" && !_userVariables.ContainsKey("phys");
                var kind = isPhys ? CompletionKind.Constant : CompletionKind.Variable;
                var fieldItems = new List<CompletionEntry>();
                foreach (var (key, val) in targetRecord.Fields)
                {
                    if (prefix.Length > 0 && !key.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var formattedVal = ValueFormatter.Format(val, _settings.Precision, _settings.Notation, _settings.IntegerBase);
                    var docText = $"Type: `{TypeName.Of(val)}`";
                    if (ExtractUnit(val) is { } u)
                    {
                        docText += $" · Dimension: `{DocumentAnalyzer.FormatDimension(u)}`";
                    }

                    fieldItems.Add(new CompletionEntry(key, kind, formattedVal, docText));
                }

                return fieldItems;
            }
        }

        // 2. Unit position (after a numeric literal, `=>`, `withUnit`, or `unit NAME = ...`).
        if (IsUnitContext(beforeCaret, tokenStart))
        {
            return _units.Names
                .OrderBy(n => n, StringComparer.Ordinal)
                .Where(n => prefix.Length == 0 || n.StartsWith(prefix, StringComparison.Ordinal))
                .Select(n =>
                {
                    var dim = _units.Resolve(n);
                    var detail = dim is { } d
                        ? $"unit {DocumentAnalyzer.FormatDimension(d)} (scale {d.Scale.ToString("G", CultureInfo.InvariantCulture)})"
                        : "unit";
                    return new CompletionEntry(n, CompletionKind.Unit, detail);
                })
                .ToList();
        }

        // 3. Default expression position: user bindings, user functions, built-ins, constants, keywords.
        var results = new List<CompletionEntry>();

        foreach (var v in _userVariables.Values.OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            if (prefix.Length > 0 && !v.Name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var detail = v.Value is not null
                ? ValueFormatter.Format(v.Value, _settings.Precision, _settings.Notation, _settings.IntegerBase)
                : "variable";
            results.Add(new CompletionEntry(v.Name, CompletionKind.Variable, detail));
        }

        foreach (var f in _userFunctions.Values.OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            if (prefix.Length > 0 && !f.Name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            results.Add(new CompletionEntry(
                f.Name,
                CompletionKind.Function,
                $"let {f.Name} {string.Join(' ', f.Parameters)}"));
        }

        foreach (var name in BuiltinFunctions.Names.OrderBy(n => n, StringComparer.Ordinal))
        {
            if (prefix.Length > 0 && !name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            if (BuiltinFunctions.TryGetInfo(name, out var info))
            {
                var sig = FormatBuiltinSignature(name, info.Signature);
                results.Add(new CompletionEntry(name, CompletionKind.Function, $"{sig} ({info.Category})", info.Description));
            }
            else
            {
                results.Add(new CompletionEntry(name, CompletionKind.Function, "built-in function"));
            }
        }

        foreach (var name in HigherOrderFunctions.Names.OrderBy(n => n, StringComparer.Ordinal))
        {
            if (prefix.Length > 0 && !name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            if (DocumentAnalyzer.TryGetHigherOrderDoc(name, out var doc))
            {
                results.Add(new CompletionEntry(name, CompletionKind.Function, doc.Signature, doc.Description));
            }
        }

        foreach (var name in Constants.Names.OrderBy(n => n, StringComparer.Ordinal))
        {
            if (prefix.Length > 0 && !name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var val = Constants.Lookup(name);
            var detail = val is not null ? ValueFormatter.Format(val, _settings.Precision) : "constant";
            results.Add(new CompletionEntry(name, CompletionKind.Constant, detail));
        }

        foreach (var kw in DocumentAnalyzer.GetKeywords())
        {
            if (prefix.Length > 0 && !kw.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            results.Add(new CompletionEntry(kw, CompletionKind.Keyword, "keyword"));
        }

        return results;
    }

    /// <summary>Returns Quick Fix code actions for diagnostics intersecting <paramref name="range"/>.</summary>
    public IReadOnlyList<CodeActionItem> GetCodeActions(LspRange range)
    {
        var actions = new List<CodeActionItem>();
        foreach (var diag in Diagnostics)
        {
            if (diag.Suggestion is { Length: > 0 } suggestion && diag.Range.Overlaps(range))
            {
                actions.Add(new CodeActionItem(
                    $"Replace with '{suggestion}'",
                    diag.Range,
                    suggestion,
                    diag));
            }
        }

        return actions;
    }

    /// <summary>Returns inlay hints optionally filtered to <paramref name="visibleRange"/>.</summary>
    public IReadOnlyList<InlayHintItem> GetInlayHints(LspRange? visibleRange = null)
    {
        if (visibleRange is not { } r)
        {
            return InlayHints;
        }

        return InlayHints
            .Where(h => h.Position.Line >= r.Start.Line && h.Position.Line <= r.End.Line)
            .ToList();
    }

    private HoverInfo? BuildVariableHover(string name, LspRange range)
    {
        if (!_userVariables.TryGetValue(name, out var rec))
        {
            return null;
        }

        if (rec.Value is null)
        {
            return new HoverInfo($"```calc\nlet {name}\n```", range);
        }

        var formatted = ValueFormatter.Format(rec.Value, _settings.Precision, _settings.Notation, _settings.IntegerBase);
        var sb = new StringBuilder();
        sb.Append("```calc\nlet ").Append(name).Append(" = ").Append(formatted).Append("\n```");

        var unit = ExtractUnit(rec.Value);
        if (unit is { } u)
        {
            sb.Append("\n\nDimension: `").Append(DocumentAnalyzer.FormatDimension(u)).Append('`');
        }

        return new HoverInfo(sb.ToString(), range);
    }

    private HoverInfo? BuildUserFunctionHover(string name, LspRange range)
    {
        if (!_userFunctions.TryGetValue(name, out var fn))
        {
            return null;
        }

        return new HoverInfo(
            $"```calc\nlet {fn.Name} {string.Join(' ', fn.Parameters)} = ...\n```\n\nUser-defined function ({fn.Parameters.Length} {(fn.Parameters.Length == 1 ? "parameter" : "parameters")}).",
            range);
    }

    private static HoverInfo? BuildBuiltinHover(string name, LspRange range)
    {
        if (BuiltinFunctions.TryGetInfo(name, out var info))
        {
            var sig = FormatBuiltinSignature(name, info.Signature);
            var md = $"```calc\n{sig}\n```\n\n{info.Description}\n\n*Category:* `{info.Category}` · *Arity:* `{info.Arity}`";
            return new HoverInfo(md, range);
        }

        if (DocumentAnalyzer.TryGetHigherOrderDoc(name, out var ho))
        {
            return new HoverInfo($"```calc\n{ho.Signature}\n```\n\n{ho.Description}\n\n*Higher-order built-in*", range);
        }

        return null;
    }

    private HoverInfo? BuildConstantHover(string name, LspRange range)
    {
        var val = Constants.Lookup(name);
        if (val is null)
        {
            return null;
        }

        var formatted = ValueFormatter.Format(val, _settings.Precision);
        return new HoverInfo($"```calc\n{name} = {formatted}\n```\n\nBuilt-in mathematical constant.", range);
    }

    private HoverInfo? BuildFieldHover(string dottedPath, LspRange range)
    {
        var value = TryResolveValuePath(dottedPath);
        if (value is null)
        {
            return null;
        }

        var formatted = ValueFormatter.Format(value, _settings.Precision, _settings.Notation, _settings.IntegerBase);
        var sb = new StringBuilder();
        sb.Append("```calc\n").Append(dottedPath).Append(" = ").Append(formatted).Append("\n```\n\n");
        sb.Append("Type: `").Append(TypeName.Of(value)).Append('`');

        if (ExtractUnit(value) is { } unit)
        {
            sb.Append(" · Dimension: `").Append(DocumentAnalyzer.FormatDimension(unit)).Append('`');
        }

        return new HoverInfo(sb.ToString(), range);
    }

    private RecordValue? TryResolveRecordPath(string dottedPath) =>
        TryResolveValuePath(dottedPath) as RecordValue;

    private CalcValue? TryResolveValuePath(string dottedPath)
    {
        if (string.IsNullOrEmpty(dottedPath))
        {
            return null;
        }

        var parts = dottedPath.Split('.');
        CalcValue? current = null;
        if (_userVariables.TryGetValue(parts[0], out var userVar))
        {
            current = userVar.Value;
        }
        else
        {
            current = Constants.Lookup(parts[0]);
        }

        for (var i = 1; i < parts.Length && current is RecordValue rec; i++)
        {
            current = rec.TryGetField(parts[i], out var next) ? next : null;
        }

        return current;
    }

    private HoverInfo? BuildUnitHover(string name, LspRange range)
    {
        var dim = _units.Resolve(name);
        if (dim is not { } d)
        {
            return null;
        }

        var kindLabel = _userUnits.TryGetValue(name, out var custom)
            ? $"Custom unit (`{custom.DefinitionText}`)"
            : "Built-in unit";

        var sb = new StringBuilder();
        sb.Append("```calc\nunit ").Append(name).Append("\n```\n\n");
        sb.Append(kindLabel).Append("  \n");
        sb.Append("Dimension: `").Append(DocumentAnalyzer.FormatDimension(d)).Append("`  \n");
        sb.Append("SI scale factor: `").Append(d.Scale.ToString("G", CultureInfo.InvariantCulture)).Append('`');
        if (d.Offset != 0m)
        {
            sb.Append(" · Offset: `").Append(d.Offset.ToString("G", CultureInfo.InvariantCulture)).Append(" K`");
        }

        return new HoverInfo(sb.ToString(), range);
    }

    private static UnitDimension? ExtractUnit(CalcValue value) => value switch
    {
        ScalarValue s => s.Unit,
        IntegerValue i => i.Unit,
        ComplexValue c => c.Unit,
        VectorValue v => v.Unit,
        MatrixValue m => m.Unit,
        _ => null,
    };

    private static string FormatBuiltinSignature(string name, BuiltinFunctions.Signature sig)
    {
        if (sig.Parameters.IsDefaultOrEmpty)
        {
            return name;
        }

        var parts = new List<string>(sig.Parameters.Length);
        for (var i = 0; i < sig.Parameters.Length; i++)
        {
            var p = sig.Parameters[i];
            parts.Add(i < sig.RequiredCount ? p : $"[{p}]");
        }

        return $"{name} {string.Join(' ', parts)}";
    }

    private static bool IsCompletionChar(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or ':' or 'µ';

    private static bool IsUnitContext(string beforeCaret, int tokenStart)
    {
        var preceding = beforeCaret[..tokenStart].TrimEnd();
        if (preceding.Length == 0)
        {
            return false;
        }

        if (preceding.EndsWith("=>", StringComparison.Ordinal))
        {
            return true;
        }

        if (preceding.EndsWith("withUnit", StringComparison.Ordinal)
            && (preceding.Length == 8 || !char.IsLetterOrDigit(preceding[^9])))
        {
            return true;
        }

        // After a compound unit separator (`m/`, `kg*`) following a number or `=>`.
        if (preceding[^1] is '/' or '*')
        {
            var left = preceding[..^1].TrimEnd();
            if (left.Length > 0 && (char.IsLetter(left[^1]) || left[^1] == 'µ'))
            {
                var unitIdx = left.LastIndexOf("=>", StringComparison.Ordinal);
                if (unitIdx >= 0)
                {
                    return true;
                }
            }
        }

        // Immediately after a numeric literal (`10 `, `9.8 `).
        if (tokenStart > preceding.Length && char.IsDigit(preceding[^1]))
        {
            return true;
        }

        return false;
    }
}
