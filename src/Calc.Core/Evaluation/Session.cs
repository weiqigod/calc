using Calc.Core.Errors;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// A stateful evaluation session: evaluates source lines against a persistent
/// environment so <c>let</c> bindings and <c>ans</c> survive across calls. This is
/// the REPL's evaluation seam. It has zero I/O dependencies (Calc.Core boundary);
/// reading input and printing output belong to Calc.Repl.
/// </summary>
public sealed class Session
{
    private readonly Evaluator _evaluator = new();
    private Environment _environment = Environment.Empty;

    /// <summary>
    /// Evaluates one source fragment against this session's environment, advancing
    /// it (bindings/<c>ans</c>) on success. On a modelled failure the environment is
    /// left unchanged and the error is returned rather than thrown.
    /// </summary>
    /// <param name="source">The line (or multi-statement fragment) to evaluate.</param>
    /// <returns>
    /// The formatted output (one result per line, empty for binding-only or blank
    /// input) and, on failure, the captured <see cref="CalcError"/>.
    /// </returns>
    public SessionResult Evaluate(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return new SessionResult(string.Empty, null);
        }

        try
        {
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens).ParseProgram();
            var (values, next) = _evaluator.EvaluateProgram(program, _environment);
            _environment = next; // commit only on success
            return new SessionResult(
                string.Join('\n', values.Select(v => ValueFormatter.Format(v))),
                null);
        }
        catch (CalcError error)
        {
            return new SessionResult(string.Empty, error);
        }
    }
}

/// <summary>The outcome of <see cref="Session.Evaluate"/>.</summary>
/// <param name="Output">Formatted result, or empty for binding-only/blank input.</param>
/// <param name="Error">The captured failure, or <see langword="null"/> on success.</param>
public sealed record SessionResult(string Output, CalcError? Error);
