namespace Calc.Repl;

/// <summary>
/// Reads one physical line of REPL input, writing the prompt first.
/// Returns the line without the terminating newline, or <see langword="null"/> at EOF.
/// </summary>
public interface ILineReader
{
    /// <summary>
    /// Writes <paramref name="prompt"/> to output, reads one line (without the terminating
    /// newline), and returns it. Returns <see langword="null"/> at end-of-input.
    /// </summary>
    /// <param name="prompt">The prompt string to write before reading.</param>
    string? ReadLine(string prompt);
}
