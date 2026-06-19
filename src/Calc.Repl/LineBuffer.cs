using System.Text;

namespace Calc.Repl;

/// <summary>
/// Pure mutable buffer for the interactive line editor: tracks the typed text and
/// the caret position. All editing operations are O(n) in the buffer length (small
/// interactive inputs, so this is acceptable). Console I/O is intentionally absent —
/// this type is pure and fully unit-testable.
/// </summary>
public sealed class LineBuffer
{
    private readonly StringBuilder _text = new();
    private int _caret;

    /// <summary>The current buffer text.</summary>
    public string Text => _text.ToString();

    /// <summary>The current caret position (0 = before first character).</summary>
    public int Caret => _caret;

    /// <summary>Inserts <paramref name="ch"/> at the current caret position and advances the caret.</summary>
    public void Insert(char ch)
    {
        _text.Insert(_caret, ch);
        _caret++;
    }

    /// <summary>
    /// Removes the character immediately before the caret. Does nothing when the caret
    /// is at position 0.
    /// </summary>
    public void Backspace()
    {
        if (_caret > 0)
        {
            _text.Remove(_caret - 1, 1);
            _caret--;
        }
    }

    /// <summary>Moves the caret one position to the left; clamps at 0.</summary>
    public void MoveLeft()
    {
        if (_caret > 0) _caret--;
    }

    /// <summary>Moves the caret one position to the right; clamps at the end of the buffer.</summary>
    public void MoveRight()
    {
        if (_caret < _text.Length) _caret++;
    }

    /// <summary>
    /// Applies a <see cref="CompletionResult"/> to the buffer: replaces the span
    /// <c>[result.ReplaceStart, result.ReplaceStart + result.ReplaceLength)</c> with
    /// <c>result.Insert</c> and positions the caret at the end of the inserted text.
    /// </summary>
    public void ApplyCompletion(CompletionResult result)
    {
        _text.Remove(result.ReplaceStart, result.ReplaceLength);
        _text.Insert(result.ReplaceStart, result.Insert);
        _caret = result.ReplaceStart + result.Insert.Length;
    }

    /// <summary>Resets the buffer to empty and the caret to position 0.</summary>
    public void Clear()
    {
        _text.Clear();
        _caret = 0;
    }
}
