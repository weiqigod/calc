using Calc.Core.Ast;

namespace Calc.Core.Errors;

/// <summary>
/// A user-facing failure. Lexing, parsing, and evaluation throw this; it is
/// caught once at the boundary (the interpreter facade and the CLI) and rendered
/// for the user. It is never used to signal a programmer bug — those stay plain
/// exceptions (CLAUDE.md).
/// </summary>
public sealed class CalcError : Exception
{
    /// <summary>Initializes a new <see cref="CalcError"/>.</summary>
    /// <param name="kind">The failure classification.</param>
    /// <param name="span">Where in the source the failure occurred.</param>
    /// <param name="message">A human-readable description of what went wrong.</param>
    /// <param name="hint">Optional guidance on how to fix the input.</param>
    /// <param name="suggestion">Optional concrete replacement (e.g. a did-you-mean name).</param>
    public CalcError(
        ErrorKind kind,
        SourceSpan span,
        string message,
        string? hint = null,
        string? suggestion = null)
        : base(message)
    {
        Kind = kind;
        Span = span;
        Hint = hint;
        Suggestion = suggestion;
    }

    /// <summary>The failure classification, rendered as kebab-case to the user.</summary>
    public ErrorKind Kind { get; }

    /// <summary>The source location the failure is anchored to.</summary>
    public SourceSpan Span { get; }

    /// <summary>Optional guidance on how to fix the input, or <see langword="null"/>.</summary>
    public string? Hint { get; }

    /// <summary>Optional concrete replacement suggestion, or <see langword="null"/>.</summary>
    public string? Suggestion { get; }
}
