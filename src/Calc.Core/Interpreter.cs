using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Units;

namespace Calc.Core;

/// <summary>
/// The single evaluation pipeline (lex -> parse -> evaluate -> format) shared by
/// the CLI and the golden-test seam, so their output is byte-identical.
/// </summary>
public static class Interpreter
{
    /// <summary>
    /// Evaluates a source expression and returns its formatted result. Empty or
    /// whitespace-only input returns the empty string.
    /// </summary>
    /// <param name="source">The expression to evaluate.</param>
    /// <param name="precision">Significant digits for decimal scalars (default <see cref="Evaluation.ValueFormatter.DefaultPrecision"/>).</param>
    /// <param name="notation">Number-formatting notation mode (default <see cref="Evaluation.NotationMode.Auto"/>).</param>
    /// <param name="cancellation">Token used to interrupt long-running evaluations (default: no limit).</param>
    /// <returns>The formatted result, or the empty string for empty input.</returns>
    /// <exception cref="CalcError">The input could not be lexed, parsed, or evaluated.</exception>
    public static string Run(string source,
        int precision = Evaluation.ValueFormatter.DefaultPrecision,
        Evaluation.NotationMode notation = Evaluation.NotationMode.Auto,
        CancellationToken cancellation = default)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return string.Empty;
        }

        try
        {
            var units = new UnitRegistry();
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, units).ParseProgram();
            var values = new Evaluator(units).WithCancellation(cancellation).EvaluateProgram(program);

            // One formatted result per statement, one per line. A program with no
            // evaluable statements (only comments/separators) yields the empty string,
            // so the CLI prints nothing.
            return string.Join('\n', values.Select(v => ValueFormatter.Format(v, precision, notation)));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw new CalcError(ErrorKind.Timeout, SourceSpan.None, "evaluation timed out");
        }
    }

    /// <summary>
    /// Evaluates <paramref name="source"/> and returns a structured result for JSON output:
    /// one item per bare expression (and per let/function when <paramref name="showExpr"/> is
    /// <see langword="true"/>), preserving source text and units. Errors are captured, not thrown.
    /// </summary>
    /// <param name="source">The expression or program source to evaluate.</param>
    /// <param name="precision">Significant digits for decimal scalars (default 12).</param>
    /// <param name="angle">The angle unit in effect (<c>"rad"</c> or <c>"deg"</c>).</param>
    /// <param name="showExpr">When <see langword="true"/>, emit let/function bindings as
    /// <c>{"name":…,"value":…}</c> items; when <see langword="false"/> (default) bindings
    /// are silent (spec §10 line 1105).</param>
    /// <param name="notation">Number-formatting notation mode (default <see cref="Evaluation.NotationMode.Auto"/>).</param>
    /// <returns>A <see cref="JsonRunResult"/> ready for serialisation by <see cref="Evaluation.JsonOutputFormatter"/>.</returns>
    public static JsonRunResult TryRunJson(
        string source,
        int precision = Evaluation.ValueFormatter.DefaultPrecision,
        string angle = "rad",
        bool showExpr = false,
        Evaluation.NotationMode notation = Evaluation.NotationMode.Auto,
        CancellationToken cancellation = default)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, null, precision, angle,
                Notation: notation);
        }

        try
        {
            var units = new UnitRegistry();
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, units).ParseProgram();
            var evaluator = new Evaluation.Evaluator(units).WithCancellation(cancellation);
            var items = ImmutableArray.CreateBuilder<JsonResultItem>();

            foreach (var (node, value, bindingName) in evaluator.EvaluateProgramItems(program))
            {
                if (bindingName is not null)
                {
                    // A let binding or function definition. FunctionValue bindings have no
                    // JSON-serialisable value (JsonValueFormatter guards against them with an
                    // intentional throw), so skip them rather than letting the formatter blow
                    // up — emitting a function reference in JSON output is out of spec (§10).
                    if (showExpr && value is not null and not Types.FunctionValue)
                    {
                        items.Add(new JsonResultItem(bindingName, null, value));
                    }
                }
                else if (value is not null)
                {
                    // A bare expression: recover the source text via the statement's span.
                    items.Add(new JsonResultItem(null, SourceSlice(source, node.Span), value));
                }
            }

            return new JsonRunResult(items.ToImmutable(), null, precision, angle,
                evaluator.Warnings, Notation: notation);
        }
        catch (CalcError error)
        {
            return new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, error, precision, angle,
                Notation: notation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return new JsonRunResult(ImmutableArray<JsonResultItem>.Empty,
                new CalcError(ErrorKind.Timeout, SourceSpan.None, "evaluation timed out"),
                precision, angle, Notation: notation);
        }
    }

    // Slice the original source for a statement's span (line/col are 1-based; Length is chars).
    // Falls back to the trimmed source when the span is the None sentinel (line 0 or length 0).
    private static string SourceSlice(string source, SourceSpan span)
    {
        if (span.Line <= 0 || span.Length <= 0)
        {
            return source.Trim();
        }

        var offset = LineColumnToOffset(source, span.Line, span.Column);
        var length = Math.Min(span.Length, source.Length - offset);

        // ParseAtom's LParen arm returns the inner expression node directly (Parser.cs:772-774),
        // so a parenthesized expression's span starts just after '(' — the leading '(' is lost.
        // Recover it: if the char immediately before the computed offset is '(', extend left by one.
        // When a unit follows the closing ')' (e.g. "(3+4i) Ohm"), the outer statement node's
        // span.Length already includes ')' and the unit. For a bare "(expr)" with no trailing unit,
        // the span ends just before ')'; in that case, also extend right over the ')'.
        if (offset > 0 && source[offset - 1] == '(')
        {
            offset--;
            length = Math.Min(length + 1, source.Length - offset);
            // If the slice now ends just before ')', include the ')' too.
            var afterSlice = offset + length;
            if (afterSlice < source.Length && source[afterSlice] == ')')
            {
                length++;
            }
        }

        return source.Substring(offset, length);
    }

    // Convert a 1-based line/column position to a zero-based character offset in source.
    // Builds a per-line start table by scanning newlines. If the line is beyond the last
    // line (sentinel spans), clamps to the end so Substring does not throw.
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

        // column is 1-based; clamp so we never exceed source length.
        var offset = lineStart + Math.Max(0, column - 1);
        return Math.Min(offset, source.Length);
    }

    /// <summary>
    /// Evaluates a source expression, capturing any <see cref="CalcError"/> in the
    /// result rather than throwing. Warnings (e.g. built-in shadowing) are collected
    /// in <see cref="RunResult.SafeWarnings"/>.
    /// </summary>
    /// <param name="source">The expression to evaluate.</param>
    /// <param name="precision">Significant digits for decimal scalars (default <see cref="Evaluation.ValueFormatter.DefaultPrecision"/>).</param>
    /// <param name="notation">Number-formatting notation mode (default <see cref="Evaluation.NotationMode.Auto"/>).</param>
    /// <param name="cancellation">Token used to interrupt long-running evaluations (default: no limit).</param>
    /// <returns>The output, any captured error, and any non-fatal warnings.</returns>
    public static RunResult TryRun(string source,
        int precision = Evaluation.ValueFormatter.DefaultPrecision,
        Evaluation.NotationMode notation = Evaluation.NotationMode.Auto,
        CancellationToken cancellation = default)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return new RunResult(string.Empty, null);
        }

        try
        {
            var units = new UnitRegistry();
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, units).ParseProgram();
            var evaluator = new Evaluator(units).WithCancellation(cancellation);
            var (values, _, warnings) = evaluator.EvaluateProgramWithWarnings(program, Evaluation.Environment.Empty);
            var output = string.Join('\n', values.Select(v => ValueFormatter.Format(v, precision, notation)));
            return new RunResult(output, null, warnings);
        }
        catch (CalcError error)
        {
            return new RunResult(string.Empty, error);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return new RunResult(string.Empty,
                new CalcError(ErrorKind.Timeout, SourceSpan.None, "evaluation timed out"));
        }
    }
}

/// <summary>The outcome of <see cref="Interpreter.TryRun"/>.</summary>
/// <param name="Output">The formatted result, or the empty string on failure.</param>
/// <param name="Error">The captured failure, or <see langword="null"/> on success.</param>
/// <param name="Warnings">Non-fatal warnings collected during evaluation, or <see langword="default"/>.</param>
public readonly record struct RunResult(
    string Output,
    CalcError? Error,
    ImmutableArray<CalcWarning> Warnings = default)
{
    /// <summary>Warnings as a never-null array (treats the uninitialized default as empty).</summary>
    public ImmutableArray<CalcWarning> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : Warnings;
}

/// <summary>One item in a JSON result array: a let/function binding (Name) or a bare expression (Expr).</summary>
/// <param name="Name">The bound name when the statement was a <c>let</c> or function definition, otherwise <see langword="null"/>.</param>
/// <param name="Expr">The source text slice when the statement was a bare expression, otherwise <see langword="null"/>.</param>
/// <param name="Value">The computed value.</param>
public readonly record struct JsonResultItem(string? Name, string? Expr, Types.CalcValue Value);

/// <summary>The structured outcome consumed by <see cref="Evaluation.JsonOutputFormatter"/>.</summary>
/// <param name="Results">The per-statement result items (empty on error).</param>
/// <param name="Error">The captured failure in fail-fast mode, or <see langword="null"/> on success.</param>
/// <param name="Precision">The number of significant digits used for decimal scalars.</param>
/// <param name="Angle">The angle unit in effect (<c>"rad"</c> or <c>"deg"</c>).</param>
/// <param name="Warnings">Non-fatal warnings collected during evaluation, or <see langword="default"/>.</param>
/// <param name="Errors">All errors collected in <c>--continue</c> mode, or <see langword="default"/>
/// when using fail-fast mode (where <see cref="Error"/> carries the single failure).</param>
/// <param name="Notation">The number-formatting notation mode in effect.</param>
public readonly record struct JsonRunResult(
    ImmutableArray<JsonResultItem> Results,
    CalcError? Error,
    int Precision,
    string Angle,
    ImmutableArray<CalcWarning> Warnings = default,
    ImmutableArray<CalcError> Errors = default,
    Evaluation.NotationMode Notation = Evaluation.NotationMode.Auto)
{
    /// <summary>Warnings as a never-null array.</summary>
    public ImmutableArray<CalcWarning> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : Warnings;

    /// <summary>Results as a never-null array.</summary>
    public ImmutableArray<JsonResultItem> SafeResults =>
        Results.IsDefault ? ImmutableArray<JsonResultItem>.Empty : Results;

    /// <summary>
    /// Every collected error. In fail-fast mode this is the single <see cref="Error"/>
    /// (or empty); in <c>--continue</c> mode it carries all errors collected across statements.
    /// </summary>
    public ImmutableArray<CalcError> SafeErrors =>
        !Errors.IsDefaultOrEmpty ? Errors
        : Error is { } e ? ImmutableArray.Create(e)
        : ImmutableArray<CalcError>.Empty;
}
