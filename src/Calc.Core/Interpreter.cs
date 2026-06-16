using System.Collections.Immutable;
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
    /// <returns>The formatted result, or the empty string for empty input.</returns>
    /// <exception cref="CalcError">The input could not be lexed, parsed, or evaluated.</exception>
    public static string Run(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return string.Empty;
        }

        var units = new UnitRegistry();
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens, units).ParseProgram();
        var values = new Evaluator(units).EvaluateProgram(program);

        // One formatted result per statement, one per line. A program with no
        // evaluable statements (only comments/separators) yields the empty string,
        // so the CLI prints nothing.
        return string.Join('\n', values.Select(v => ValueFormatter.Format(v)));
    }

    /// <summary>
    /// Evaluates a source expression, capturing any <see cref="CalcError"/> in the
    /// result rather than throwing. Warnings (e.g. built-in shadowing) are collected
    /// in <see cref="RunResult.SafeWarnings"/>.
    /// </summary>
    /// <param name="source">The expression to evaluate.</param>
    /// <returns>The output, any captured error, and any non-fatal warnings.</returns>
    public static RunResult TryRun(string source)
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
            var evaluator = new Evaluator(units);
            var (values, _, warnings) = evaluator.EvaluateProgramWithWarnings(program, Evaluation.Environment.Empty);
            var output = string.Join('\n', values.Select(v => ValueFormatter.Format(v)));
            return new RunResult(output, null, warnings);
        }
        catch (CalcError error)
        {
            return new RunResult(string.Empty, error);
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
