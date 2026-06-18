using System.Text;

namespace Calc.IO;

/// <summary>
/// Splits delimited text (CSV/TSV) into rows of fields, honoring RFC-4180
/// quoting: double-quoted fields may contain the delimiter, line breaks, and escaped
/// quotes (<c>""</c>). Strips a leading UTF-8/UTF-16 BOM. Handles LF, CRLF, and mixed
/// line endings. Pure text -&gt; rows; no type inference, no header logic.
/// </summary>
internal static class DelimitedTextReader
{
    // State machine states
    private enum State
    {
        StartOfField,
        InUnquoted,
        InQuoted,
        AfterClosingQuote,
    }

    /// <summary>
    /// Parses the full text into rows. Each row is the list of unescaped field strings
    /// (surrounding quotes removed, <c>""</c> collapsed to <c>"</c>). Returns an empty
    /// list for empty input; drops a single trailing empty record from a final line break.
    /// </summary>
    /// <param name="text">The full file text (may begin with a BOM, any line endings).</param>
    /// <param name="delimiter">Field separator character (e.g. <c>','</c> or <c>'\t'</c>).</param>
    /// <returns>List of rows; each row is an array of unescaped field strings.</returns>
    internal static List<string[]> ReadRows(string text, char delimiter)
    {
        if (string.IsNullOrEmpty(text))
            return [];

        // Strip a leading BOM (U+FEFF — UTF-8 BOM as char or UTF-16 BOM).
        var startIndex = 0;
        if (text.Length > 0 && text[0] == '﻿')
            startIndex = 1;

        var rows = new List<string[]>();
        var currentRow = new List<string>();
        var fieldBuffer = new StringBuilder();
        var state = State.StartOfField;

        var i = startIndex;
        while (i < text.Length)
        {
            var ch = text[i];

            switch (state)
            {
                case State.StartOfField:
                    if (ch == '"')
                    {
                        state = State.InQuoted;
                        i++;
                    }
                    else if (ch == delimiter)
                    {
                        // Empty field
                        currentRow.Add(string.Empty);
                        i++;
                    }
                    else if (ch == '\n')
                    {
                        // End of row (unquoted LF)
                        currentRow.Add(string.Empty);
                        rows.Add([.. currentRow]);
                        currentRow.Clear();
                        i++;
                    }
                    else if (ch == '\r')
                    {
                        // End of row (unquoted CR, might be followed by LF)
                        currentRow.Add(string.Empty);
                        rows.Add([.. currentRow]);
                        currentRow.Clear();
                        i++;
                        if (i < text.Length && text[i] == '\n')
                            i++; // consume the LF of CRLF
                    }
                    else
                    {
                        fieldBuffer.Append(ch);
                        state = State.InUnquoted;
                        i++;
                    }
                    break;

                case State.InUnquoted:
                    if (ch == delimiter)
                    {
                        currentRow.Add(fieldBuffer.ToString());
                        fieldBuffer.Clear();
                        state = State.StartOfField;
                        i++;
                    }
                    else if (ch == '\n')
                    {
                        currentRow.Add(fieldBuffer.ToString());
                        fieldBuffer.Clear();
                        rows.Add([.. currentRow]);
                        currentRow.Clear();
                        state = State.StartOfField;
                        i++;
                    }
                    else if (ch == '\r')
                    {
                        currentRow.Add(fieldBuffer.ToString());
                        fieldBuffer.Clear();
                        rows.Add([.. currentRow]);
                        currentRow.Clear();
                        state = State.StartOfField;
                        i++;
                        if (i < text.Length && text[i] == '\n')
                            i++; // consume the LF of CRLF
                    }
                    else
                    {
                        fieldBuffer.Append(ch);
                        i++;
                    }
                    break;

                case State.InQuoted:
                    if (ch == '"')
                    {
                        // Either end of quoted field or escaped quote ("")
                        state = State.AfterClosingQuote;
                        i++;
                    }
                    else
                    {
                        // Any character (including delimiter, LF, CR) stays in the field
                        fieldBuffer.Append(ch);
                        i++;
                        // Preserve CRLF inside a quoted field as-is
                        // (already appended the \r; the \n will be appended on next iteration)
                    }
                    break;

                case State.AfterClosingQuote:
                    if (ch == '"')
                    {
                        // "" inside quotes = escaped quote
                        fieldBuffer.Append('"');
                        state = State.InQuoted;
                        i++;
                    }
                    else if (ch == delimiter)
                    {
                        currentRow.Add(fieldBuffer.ToString());
                        fieldBuffer.Clear();
                        state = State.StartOfField;
                        i++;
                    }
                    else if (ch == '\n')
                    {
                        currentRow.Add(fieldBuffer.ToString());
                        fieldBuffer.Clear();
                        rows.Add([.. currentRow]);
                        currentRow.Clear();
                        state = State.StartOfField;
                        i++;
                    }
                    else if (ch == '\r')
                    {
                        currentRow.Add(fieldBuffer.ToString());
                        fieldBuffer.Clear();
                        rows.Add([.. currentRow]);
                        currentRow.Clear();
                        state = State.StartOfField;
                        i++;
                        if (i < text.Length && text[i] == '\n')
                            i++; // consume the LF of CRLF
                    }
                    else
                    {
                        // Non-standard: trailing garbage after closing quote; treat as unquoted
                        fieldBuffer.Append(ch);
                        state = State.InUnquoted;
                        i++;
                    }
                    break;
            }
        }

        // End of input: flush any pending field and row
        var finalField = state switch
        {
            State.StartOfField => null, // no pending field content
            _ => fieldBuffer.ToString(),
        };

        if (currentRow.Count > 0 || finalField is not null)
        {
            if (finalField is not null)
                currentRow.Add(finalField);
            else
                currentRow.Add(string.Empty);

            // If this is just a trailing empty row (single empty field, no data), drop it.
            // This handles files ending with "\n": the last "\n" creates a StartOfField
            // transition that produces an empty last row with one empty field.
            if (currentRow.Count == 1 && currentRow[0].Length == 0 && state == State.StartOfField)
            {
                // Trailing empty row from a final newline — drop it.
            }
            else
            {
                rows.Add([.. currentRow]);
            }
        }

        return rows;
    }
}
