using System.Text;

using Calc.Core.Ast;

namespace Calc.Core.Errors;

/// <summary>
/// Renders a <see cref="CalcError"/> to the user-facing form the CLI and REPL
/// print. The kind is shown in kebab-case; the line number is omitted for
/// single-line (<c>-e</c>) input and included for file input.
/// When a source string is supplied via the two-argument overload, a spec §13
/// caret block (echoed source line + <c>^</c> underline) is inserted beneath the
/// message when the error carries a real source location.
/// </summary>
public static class ErrorFormatter
{
    /// <summary>
    /// Formats an error as <c>Error[{kind}] at col {col}: {message}</c>
    /// (or <c>... at line {line}, col {col}: ...</c> when the line is not 1).
    /// When the error carries a hint, it is appended on an indented second line
    /// (<c>  hint: {hint}</c>). When the error has a call frame, that frame
    /// appears between the message and the hint.
    /// </summary>
    /// <param name="error">The error to render.</param>
    /// <returns>The rendered, user-facing message.</returns>
    public static string Format(CalcError error) => FormatCore(error, null);

    /// <summary>
    /// Formats an error including the spec §13 caret block (echoed source line + caret)
    /// when the error carries a real location (<see cref="SourceSpan.Line"/> &gt; 0) and
    /// <paramref name="source"/> contains that line. Falls back to the source-less form
    /// (message, optional call frame, optional hint) for <see cref="SourceSpan.None"/>
    /// spans, missing source, or out-of-range lines.
    /// </summary>
    /// <param name="error">The error to render.</param>
    /// <param name="source">The full source text the error was raised from (may be multi-line).</param>
    /// <returns>The rendered, user-facing message.</returns>
    public static string Format(CalcError error, string source) => FormatCore(error, source);

    // Shared core: source == null is the source-less path (back-compat single-arg overload).
    private static string FormatCore(CalcError error, string? source)
    {
        var span = error.Span;
        // Line == 0 is the SourceSpan.None sentinel ("no specific location"); omit location text.
        var location = span switch
        {
            { FileName: { } file, Line: > 0 } => $" at {file}:{span.Line}:{span.Column}",
            { FileName: { } file } => $" at {file}",
            { Line: 0 } => string.Empty,
            { Line: 1 } => $" at col {span.Column}",
            _ => $" at line {span.Line}, col {span.Column}",
        };
        // Location present → "Error[kind] at col N: message". No location (SourceSpan.None,
        // file-level errors like file-not-found / unsupported-format) → "Error[kind] message"
        // with a single space, matching spec §11 (no colon without a location).
        var separator = location.Length == 0 ? " " : ": ";
        var message = $"Error[{KindToken(error.Kind)}]{location}{separator}{error.Message}";

        var builder = new StringBuilder(message);

        // Caret block (spec §13 / engineering-design §7.2 {context line with caret}) renders
        // immediately under the message, before the call frame and hint. Only appears when a
        // source string is supplied and the span references a real line.
        // A caller formatting an outer script does not hold the nested file's source;
        // suppress a misleading caret against that unrelated text when FileName is set.
        if (span.FileName is null
            && source is not null
            && CaretBlock(span, source) is { } caretBlock)
        {
            builder.Append(Environment.NewLine).Append(caretBlock);
        }

        // When the error surfaced inside a user function body, the call frame renders
        // on its own indented line between the caret block and the hint (spec §13):
        //   in function 'f', called at line 4
        if (error.CallSite is { } frame)
        {
            builder.Append(Environment.NewLine)
                   .Append($"  in function '{frame.FunctionName}', called at line {frame.CallLine}");
        }

        // A hint, when present, renders on the final indented line (spec §13).
        if (error.Hint is { } hint)
        {
            builder.Append(Environment.NewLine).Append($"  hint: {hint}");
        }

        return builder.ToString();
    }

    // Builds the two-line caret block ("  {echoed line}\n  {indent}^^^") for a located
    // span, or null when no block applies (None span, line out of range). Positions are
    // 1-based; the 2-space prefix mirrors the hint/frame indentation. Length 0 (end-of-input)
    // underlines a single character.
    private static string? CaretBlock(SourceSpan span, string source)
    {
        if (span.Line <= 0 || span.Column < 1)
        {
            return null;
        }

        var lines = source.Replace("\r\n", "\n").Split('\n');
        if (span.Line > lines.Length)
        {
            return null;
        }

        var line = lines[span.Line - 1];
        var indent = new string(' ', span.Column - 1);
        var caret = new string('^', Math.Max(1, span.Length));
        return $"  {line}{Environment.NewLine}  {indent}{caret}";
    }

    /// <summary>
    /// Converts an <see cref="ErrorKind"/> to its kebab-case token
    /// (e.g. <see cref="ErrorKind.DivisionByZero"/> -> <c>division-by-zero</c>).
    /// </summary>
    /// <param name="kind">The error kind.</param>
    /// <returns>The kebab-case rendering of the kind.</returns>
    public static string KindToken(ErrorKind kind)
    {
        var name = kind.ToString();
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var ch = name[i];
            if (char.IsUpper(ch) && i > 0)
            {
                sb.Append('-');
            }

            sb.Append(char.ToLowerInvariant(ch));
        }

        return sb.ToString();
    }
}
