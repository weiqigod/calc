namespace Calc.Repl;

/// <summary>
/// The default <see cref="ILineReader"/> implementation: writes the prompt to
/// <paramref name="output"/> then delegates to <c>input.ReadLine()</c>.
/// This is byte-identical to the original <c>_output.Write(prompt); _input.ReadLine()</c>
/// path in <see cref="ReplEngine"/>, so all existing <c>StringReader</c>-driven tests
/// and piped-input integration tests remain unaffected.
/// </summary>
public sealed class ReadLineReader(TextReader input, TextWriter output) : ILineReader
{
    /// <inheritdoc />
    public string? ReadLine(string prompt)
    {
        output.Write(prompt);
        output.Flush();
        return input.ReadLine();
    }
}
