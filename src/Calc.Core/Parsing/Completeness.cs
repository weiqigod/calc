namespace Calc.Core.Parsing;

/// <summary>
/// The continuation verdict for a REPL input buffer: whether it forms a complete
/// program, or why it is incomplete. Drives the REPL's prompt (main vs. <c>....&gt;</c>)
/// and its blank-line handling (submit vs. cancel).
/// </summary>
public enum Completeness
{
    /// <summary>The buffer parses as a complete program; evaluate it now.</summary>
    Complete,

    /// <summary>
    /// The buffer ends mid-expression — an unclosed bracket, a trailing operator,
    /// an <c>if</c>/<c>then</c> without <c>else</c>, a <c>let … =</c> header before
    /// any body line, or an explicit trailing backslash. A blank line here cancels
    /// the input.
    /// </summary>
    ContinueExpression,

    /// <summary>
    /// The buffer has opened an indented function body and is collecting its lines
    /// (off-side rule, spec §8). A blank line at the outer level submits the buffer.
    /// </summary>
    ContinueBody,
}
