namespace Calc.Core.Errors;

/// <summary>
/// A non-fatal advisory surfaced to the user (e.g. shadowing a built-in
/// function name). Warnings never affect the exit code.
/// </summary>
/// <param name="Kind">A short kebab-case category, e.g. <c>shadow</c>.</param>
/// <param name="Message">The human-readable advisory text.</param>
public sealed record CalcWarning(string Kind, string Message)
{
    /// <summary>Renders as <c>Warning[{kind}] {message}</c> for stderr.</summary>
    public override string ToString() => $"Warning[{Kind}] {Message}";
}
