using System.Text;

namespace Calc.Repl;

/// <summary>
/// Interactive (TTY-only) <see cref="ILineReader"/> that intercepts key-by-key input
/// via <see cref="Console.ReadKey"/> to support Tab completion. Constructed only when
/// <c>!Console.IsInputRedirected</c> (enforced by the caller).
/// <para>
/// Handles: printable characters, Backspace, LeftArrow, RightArrow, UpArrow/DownArrow
/// history recall, Home, End, Tab (→ <see cref="Completer"/>), Enter (submit), and Ctrl-D at an empty buffer (EOF).
/// Escape clears the current line. All other keys are ignored.
/// </para>
/// <para>
/// Degrades gracefully: if <see cref="Console.ReadKey"/> throws
/// <see cref="InvalidOperationException"/> (e.g. the process is not attached to a
/// console), falls back to <c>Console.In.ReadLine()</c> and prints no prompt — the
/// safest possible degradation.
/// </para>
/// </summary>
public sealed class InteractiveLineReader(
    TextWriter output,
    Completer completer,
    IReadOnlyList<string>? retainedHistory = null) : ILineReader
{
    private readonly HistoryNavigator _history = new(retainedHistory ?? []);

    /// <inheritdoc />
    public string? ReadLine(string prompt)
    {
        try
        {
            return ReadWithReadKey(prompt);
        }
        catch (InvalidOperationException)
        {
            // Input is redirected or no console is available: fall back silently.
            return Console.In.ReadLine();
        }
    }

    private string? ReadWithReadKey(string prompt)
    {
        // Write the prompt (no newline) and flush immediately.
        output.Write(prompt);
        output.Flush();

        var buffer = new LineBuffer();
        // Track the last set of candidates for display after Tab.
        IReadOnlyList<string>? lastCandidates = null;

        while (true)
        {
            var key = Console.ReadKey(intercept: true);

            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    // Submit the line.
                    _history.Commit(buffer.Text);
                    output.WriteLine();
                    return buffer.Text;

                case ConsoleKey.D when key.Modifiers == ConsoleModifiers.Control:
                    // Ctrl-D: EOF if the buffer is empty; otherwise ignore (like bash).
                    if (buffer.Text.Length == 0)
                    {
                        output.WriteLine();
                        return null;
                    }
                    break;

                case ConsoleKey.Backspace:
                    if (buffer.Caret > 0)
                    {
                        buffer.Backspace();
                        // Move cursor left, overwrite with space, move left again.
                        output.Write("\b \b");
                    }
                    lastCandidates = null;
                    break;

                case ConsoleKey.LeftArrow:
                    if (buffer.Caret > 0)
                    {
                        buffer.MoveLeft();
                        output.Write("\b");
                    }
                    lastCandidates = null;
                    break;

                case ConsoleKey.RightArrow:
                    if (buffer.Caret < buffer.Text.Length)
                    {
                        // Write the character under the caret (advances cursor).
                        output.Write(buffer.Text[buffer.Caret]);
                        buffer.MoveRight();
                    }
                    lastCandidates = null;
                    break;

                case ConsoleKey.UpArrow:
                    if (_history.Previous(buffer.Text) is { } previous)
                    {
                        ReplaceLine(buffer, previous);
                    }
                    lastCandidates = null;
                    break;

                case ConsoleKey.DownArrow:
                    if (_history.Next() is { } next)
                    {
                        ReplaceLine(buffer, next);
                    }
                    lastCandidates = null;
                    break;

                case ConsoleKey.Home:
                    // Move cursor to start of line.
                    while (buffer.Caret > 0)
                    {
                        buffer.MoveLeft();
                        output.Write("\b");
                    }
                    lastCandidates = null;
                    break;

                case ConsoleKey.End:
                    // Move cursor to end of line.
                    while (buffer.Caret < buffer.Text.Length)
                    {
                        output.Write(buffer.Text[buffer.Caret]);
                        buffer.MoveRight();
                    }
                    lastCandidates = null;
                    break;

                case ConsoleKey.Escape:
                    // Clear the current line.
                    ClearLine(buffer);
                    lastCandidates = null;
                    break;

                case ConsoleKey.Tab:
                    lastCandidates = HandleTab(buffer, lastCandidates, prompt);
                    break;

                default:
                    // Printable characters only (ignore control characters).
                    if (!char.IsControl(key.KeyChar))
                    {
                        buffer.Insert(key.KeyChar);
                        output.Write(key.KeyChar);

                        // If caret is not at the end, redraw the tail of the line.
                        if (buffer.Caret < buffer.Text.Length)
                        {
                            var tail = buffer.Text[buffer.Caret..];
                            output.Write(tail);
                            // Move cursor back to the caret position.
                            output.Write(new string('\b', tail.Length));
                        }
                        lastCandidates = null;
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Handles a Tab key press: runs the completer, applies the result, and if there
    /// are multiple candidates, prints them below the current line then redraws the
    /// prompt and buffer.
    /// </summary>
    /// <returns>The candidate list (for tracking whether a second Tab should show all).</returns>
    private IReadOnlyList<string>? HandleTab(LineBuffer buffer, IReadOnlyList<string>? _, string prompt)
    {
        var result = completer.Complete(buffer.Text, buffer.Caret);

        if (result.Candidates.IsEmpty)
        {
            // No match: ring the bell.
            output.Write('\a');
            return null;
        }

        // Apply the completion (common prefix or full single match).
        var previousText = buffer.Text;
        var previousCaret = buffer.Caret;
        buffer.ApplyCompletion(result);

        // Redraw: erase the old text on this line, then print the new text.
        var erasePrevious = new string('\b', previousCaret) + new string(' ', previousText.Length)
            + new string('\b', previousText.Length);
        output.Write(erasePrevious);
        output.Write(buffer.Text);

        // If caret is not at end, move it back to position.
        if (buffer.Caret < buffer.Text.Length)
            output.Write(new string('\b', buffer.Text.Length - buffer.Caret));

        // Multiple candidates: show them on a new line, then redraw prompt+buffer.
        if (result.Candidates.Length > 1)
        {
            output.WriteLine();
            output.WriteLine(string.Join("  ", result.Candidates));
            output.Write(prompt);
            output.Write(buffer.Text);
            // Reposition cursor.
            if (buffer.Caret < buffer.Text.Length)
                output.Write(new string('\b', buffer.Text.Length - buffer.Caret));
        }

        return result.Candidates;
    }

    /// <summary>Erases all characters on the current line and resets the buffer.</summary>
    private void ClearLine(LineBuffer buffer)
    {
        // Move to start.
        output.Write(new string('\b', buffer.Caret));
        // Overwrite all characters with spaces.
        output.Write(new string(' ', buffer.Text.Length));
        // Move back to start.
        output.Write(new string('\b', buffer.Text.Length));
        buffer.Clear();
    }

    private void ReplaceLine(LineBuffer buffer, string replacement)
    {
        ClearLine(buffer);
        foreach (var character in replacement)
        {
            buffer.Insert(character);
        }
        output.Write(replacement);
    }
}
