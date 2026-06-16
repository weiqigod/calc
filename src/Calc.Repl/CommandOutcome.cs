namespace Calc.Repl;

/// <summary>What the loop should do after a meta-command, plus any text to emit.</summary>
/// <param name="Output">Text for stdout (empty when none).</param>
/// <param name="Error">Text for stderr (empty when none).</param>
/// <param name="Exit">When <see langword="true"/>, the loop should end (clean exit 0).</param>
public sealed record CommandOutcome(string Output, string Error, bool Exit)
{
    /// <summary>A successful command that prints <paramref name="output"/> and continues.</summary>
    public static CommandOutcome Ok(string output) => new(output, string.Empty, false);

    /// <summary>A failed command that prints <paramref name="error"/> to stderr and continues.</summary>
    public static CommandOutcome Fail(string error) => new(string.Empty, error, false);

    /// <summary>The <c>:quit</c> command: end the loop with a clean exit.</summary>
    public static CommandOutcome Quit() => new(string.Empty, string.Empty, true);
}
