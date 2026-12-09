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

    /// <summary>
    /// The call frame this error was raised in, when it surfaced inside a user
    /// function body, or <see langword="null"/> for a top-level error. Set once, by
    /// the innermost <c>ApplyUserFunction</c> frame, so the rendered message names a
    /// single function and call line (spec §13).
    /// </summary>
    public CallFrame? CallSite { get; init; }

    /// <summary>
    /// Returns a copy of this error stamped with <paramref name="frame"/> when it does
    /// not already carry one; otherwise returns this error unchanged (the innermost
    /// frame wins). Preserves kind, span, message, hint, and suggestion.
    /// </summary>
    /// <param name="frame">The call frame to attach.</param>
    /// <returns>The error with a call frame.</returns>
    public CalcError WithCallSite(CallFrame frame) =>
        CallSite is not null
            ? this
            : new CalcError(Kind, Span, Message, Hint, Suggestion) { CallSite = frame };

    /// <summary>
    /// Returns a copy whose span names <paramref name="fileName"/> unless an inner
    /// operation has already attributed the error to a file. The innermost file wins.
    /// </summary>
    /// <param name="fileName">Canonical path of the source file being evaluated.</param>
    /// <returns>The error attributed to its originating file.</returns>
    public CalcError WithFileName(string fileName) =>
        Span.FileName is not null
            ? this
            : new CalcError(
                Kind,
                Span with { FileName = fileName },
                Message,
                Hint,
                Suggestion)
            { CallSite = CallSite };

    /// <summary>
    /// Returns a copy whose line numbers are shifted by <paramref name="lineOffset"/> when
    /// the error belongs to the current source (no nested <see cref="SourceSpan.FileName"/>).
    /// Used by chunked script evaluation to map chunk-local line numbers back to the full script.
    /// </summary>
    /// <param name="lineOffset">Zero-based line offset to add to 1-based line numbers.</param>
    /// <returns>The error with adjusted line coordinates.</returns>
    public CalcError WithLineOffset(int lineOffset)
    {
        if (lineOffset <= 0 || Span.FileName is not null)
        {
            return this;
        }

        var shiftedSpan = Span.Line > 0 ? Span with { Line = Span.Line + lineOffset } : Span;
        var shiftedCallSite = CallSite is { CallLine: > 0 } cs
            ? cs with { CallLine = cs.CallLine + lineOffset }
            : CallSite;

        return new CalcError(Kind, shiftedSpan, Message, Hint, Suggestion)
        {
            CallSite = shiftedCallSite,
        };
    }
}
