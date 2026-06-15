using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Repl;

/// <summary>
/// The interactive read-eval-print loop. Reads a line, evaluates it against a
/// persistent <see cref="Session"/>, writes any result to <c>output</c> and any
/// error to <c>error</c>, and continues until end-of-input (EOF / Ctrl-D), which
/// returns exit code 0. Errors never end the loop.
/// </summary>
public sealed class ReplEngine
{
    /// <summary>The fixed prompt for this slice (rad angle mode, precision 12).</summary>
    public const string Prompt = "calc(rad, p=12)> ";

    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly IHistorySink _history;

    /// <summary>Creates a REPL engine over the given streams and history sink.</summary>
    public ReplEngine(TextReader input, TextWriter output, TextWriter error, IHistorySink history)
    {
        _input = input;
        _output = output;
        _error = error;
        _history = history;
    }

    /// <summary>Runs the loop until EOF. Returns process exit code 0.</summary>
    public int Run()
    {
        var session = new Session();
        while (true)
        {
            _output.Write(Prompt);
            _output.Flush();

            var line = _input.ReadLine();
            if (line is null)
            {
                _output.WriteLine();   // tidy newline after the dangling prompt at EOF
                return 0;              // EOF / Ctrl-D → clean exit
            }

            if (!string.IsNullOrWhiteSpace(line))
            {
                _history.Append(line); // persist non-blank inputs only
            }

            var result = session.Evaluate(line);
            if (result.Error is { } err)
            {
                _error.WriteLine(ErrorFormatter.Format(err));
            }
            else if (result.Output.Length > 0)
            {
                _output.WriteLine(result.Output);
            }
        }
    }
}
