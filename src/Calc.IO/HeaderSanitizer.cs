using System.Text;

namespace Calc.IO;

/// <summary>
/// Converts raw CSV/TSV header text into a valid calc identifier
/// (engineering §9.1, refined by spec §11): trim, spaces and hyphens become
/// underscores, non-ASCII characters are stripped, the result is lowercased, and a
/// leading digit gets an underscore prefix. Spec wins on lowercasing (spec §11 golden
/// shows "Sensor ID" → sensor_id, not Sensor_ID).
/// </summary>
internal static class HeaderSanitizer
{
    /// <summary>
    /// Sanitizes one header. Returns the empty string when nothing survives
    /// (the caller substitutes a positional fallback name such as <c>column_3</c>).
    /// </summary>
    /// <param name="raw">The raw header cell text from the CSV/TSV file.</param>
    /// <returns>A valid calc identifier, or an empty string if no ASCII characters survived.</returns>
    internal static string Sanitize(string raw)
    {
        var trimmed = raw.Trim();
        var sb = new StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            if (ch is ' ' or '-') sb.Append('_');
            else if (char.IsAsciiLetterOrDigit(ch) || ch == '_') sb.Append(ch);
            // else: drop (non-ASCII, punctuation, other symbols)
        }

        var result = sb.ToString().ToLowerInvariant();
        if (result.Length > 0 && char.IsAsciiDigit(result[0])) result = "_" + result;
        return result;
    }
}
