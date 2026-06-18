using System.Text;

namespace Calc.Core.Errors;

/// <summary>
/// Renders a <see cref="CalcError"/> to the single-line form the CLI and REPL
/// print. The kind is shown in kebab-case; the line number is omitted for
/// single-line (<c>-e</c>) input and included for file input.
/// </summary>
public static class ErrorFormatter
{
    /// <summary>
    /// Formats an error as <c>Error[{kind}] at col {col}: {message}</c>
    /// (or <c>... at line {line}, col {col}: ...</c> when the line is not 1).
    /// When the error carries a hint, it is appended on an indented second line
    /// (<c>  hint: {hint}</c>).
    /// </summary>
    /// <param name="error">The error to render.</param>
    /// <returns>The rendered, user-facing message.</returns>
    public static string Format(CalcError error)
    {
        var span = error.Span;
        // Line == 0 is the SourceSpan.None sentinel ("no specific location"); omit location text.
        var location = span.Line == 0
            ? string.Empty
            : span.Line == 1
                ? $" at col {span.Column}"
                : $" at line {span.Line}, col {span.Column}";
        // Location present → "Error[kind] at col N: message". No location (SourceSpan.None,
        // file-level errors like file-not-found / unsupported-format) → "Error[kind] message"
        // with a single space, matching spec §11 (no colon without a location).
        var separator = span.Line == 0 ? " " : ": ";
        var message = $"Error[{KindToken(error.Kind)}]{location}{separator}{error.Message}";

        var builder = new StringBuilder(message);

        // When the error surfaced inside a user function body, the call frame renders
        // on its own indented line between the message and the hint (spec §13):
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
