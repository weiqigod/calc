using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;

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

        var tokens = new Lexer(source).Tokenize();
        var ast = new Parser(tokens).ParseProgram();
        var value = new Evaluator().Evaluate(ast);
        return ValueFormatter.Format(value);
    }

    /// <summary>
    /// Evaluates a source expression, capturing any <see cref="CalcError"/> in the
    /// result rather than throwing.
    /// </summary>
    /// <param name="source">The expression to evaluate.</param>
    /// <returns>The output and, on failure, the captured error.</returns>
    public static RunResult TryRun(string source)
    {
        try
        {
            return new RunResult(Run(source), null);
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
public readonly record struct RunResult(string Output, CalcError? Error);
