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
    /// <summary>The reserved last-result name, hidden from <c>:vars</c> listings.</summary>
    private const string AnsName = "ans";

    private readonly Evaluator _evaluator = new();
    private Environment _environment = Environment.Empty;

    // Undo history: each entry is the environment that existed *before* a committed,
    // state-changing submission (or a :clear). :undo pops the most recent. Immutable
    // Environment makes a "snapshot" a free reference copy (engineering §781).
    private readonly Stack<Environment> _undo = new();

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
            var before = _environment;
            var (values, next) = _evaluator.EvaluateProgram(program, before);

            // Push the prior environment only when the submission actually changed it,
            // so blank/no-op lines never accumulate undo entries (reference compare is
            // valid: Bind returns a new record, identity differs on any real change).
            if (!ReferenceEquals(next, before))
            {
                _undo.Push(before);
            }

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

    /// <summary>
    /// The user bindings in this session as printable summaries, in name order,
    /// excluding the reserved <c>ans</c>. Backs the <c>:vars</c> command.
    /// </summary>
    public IReadOnlyList<BindingSummary> Bindings =>
        _environment.Bindings
            .Where(b => b.Name != AnsName)
            .OrderBy(b => b.Name, StringComparer.Ordinal)
            .Select(b => BindingSummary.From(b.Name, b.Value))
            .ToList();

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

/// <summary>The outcome of <see cref="Session.Evaluate"/>.</summary>
/// <param name="Output">Formatted result, or empty for binding-only/blank input.</param>
/// <param name="Error">The captured failure, or <see langword="null"/> on success.</param>
public sealed record SessionResult(string Output, CalcError? Error);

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
        FunctionValue fn => new BindingSummary(
            name,
            $"function ({fn.Parameters.Length} {(fn.Parameters.Length == 1 ? "param" : "params")})"),
        _ => new BindingSummary(name, ValueFormatter.Format(value)),
    };
}
