using System.Collections.Immutable;
using Calc.Core.Evaluation;
using Calc.Core.Functions;
using Calc.IO;

namespace Calc.Repl;

/// <summary>
/// Pure, console-independent tab-completion engine. Accepts <c>(text, caret)</c> and
/// returns a <see cref="CompletionResult"/> describing which candidates match and what
/// text to insert. Candidate sources:
/// <list type="bullet">
///   <item>Built-in function names (<see cref="BuiltinFunctions.Names"/>)</item>
///   <item>Built-in constant names (<see cref="Constants.Names"/>)</item>
///   <item>Live session binding names (<see cref="Session.BindingNames"/>)</item>
///   <item>Unit registry names (<see cref="Session.UnitNames"/>), gated to unit position</item>
///   <item>REPL command names (<see cref="ReplCommands.CommandNames"/>), gated to command position</item>
///   <item>Filesystem paths via <see cref="IFileSystem"/>, gated to <c>:load</c>/<c>:watch</c></item>
/// </list>
/// Performance note: the candidate sets are small (functions ~120, units ~60, commands 16,
/// bindings typically &lt; 50). An ordinal <see cref="string.StartsWith(string, StringComparison)"/>
/// filter per source is O(n) over a few hundred items — imperceptible at interactive speeds —
/// so we use prefix-filtering over sorted lists rather than a trie. This deliberately
/// deviates from the engineering §12 "trie" note, which explicitly frames trie-building as
/// a deferred optimisation ("defer tab-completion trie building until first tab press").
/// </summary>
public sealed class Completer
{
    private readonly Session _session;
    private readonly IFileSystem _fileSystem;
    private readonly IReadOnlyList<string> _commandNames;

    /// <summary>
    /// Creates a completer backed by the given session, filesystem, and command list.
    /// </summary>
    /// <param name="session">Live session for binding and unit names.</param>
    /// <param name="fileSystem">Filesystem for path completion after <c>:load</c>/<c>:watch</c>.</param>
    /// <param name="commandNames">REPL command names; defaults to <see cref="ReplCommands.CommandNames"/>.</param>
    public Completer(Session session, IFileSystem fileSystem,
        IReadOnlyList<string>? commandNames = null)
    {
        _session = session;
        _fileSystem = fileSystem;
        _commandNames = commandNames ?? ReplCommands.CommandNames;
    }

    /// <summary>
    /// Primary unit-test vehicle: pure, console-independent completion.
    /// </summary>
    /// <param name="text">The full text of the current input line.</param>
    /// <param name="caret">The caret position (0-based index into <paramref name="text"/>).</param>
    /// <returns>A <see cref="CompletionResult"/> describing candidates and what to insert.</returns>
    public CompletionResult Complete(string text, int caret)
    {
        // Clamp caret to valid range.
        caret = Math.Clamp(caret, 0, text.Length);

        // Locate the active token: maximal run of non-whitespace ending at caret.
        var tokenStart = caret;
        while (tokenStart > 0 && !char.IsWhiteSpace(text[tokenStart - 1]))
            tokenStart--;

        var tokenLength = caret - tokenStart;
        var prefix = text[tokenStart..caret];

        // Empty prefix: no-op (avoid dumping ~180 names). Behavior 7 edge case.
        if (prefix.Length == 0)
            return CompletionResult.None(tokenStart, tokenLength, prefix);

        // Determine context by analysing the full text before the caret.
        var textBeforeCaret = text[..caret];
        var trimmed = textBeforeCaret.TrimStart();

        // Context 1: Command position — text starts with ':' and the active token IS
        // the first token (no whitespace yet after it, meaning caret is inside token).
        if (trimmed.StartsWith(':') && !trimmed[..^prefix.Length].TrimStart().Contains(' '))
        {
            var candidates = FilterPrefix(prefix, _commandNames);
            return BuildResult(candidates, tokenStart, tokenLength, prefix);
        }

        // Context 2: Path position — first token is ':load', ':watch', or ':plot-save' and caret is
        // in the argument region (after a space following the command).
        var firstToken = GetFirstToken(textBeforeCaret);
        if ((firstToken is ":load" or ":watch" or ":plot-save") && prefix != firstToken)
        {
            return CompletePath(prefix, tokenStart, tokenLength);
        }

        // Context 2.5: Record member-access position (`phys.`, `phys.h`, `res.q`).
        var lastDot = prefix.LastIndexOf('.');
        if (lastDot > 0)
        {
            var targetPath = prefix[..lastDot];
            var fieldPrefix = prefix[(lastDot + 1)..];
            var fields = _session.GetRecordFieldNames(targetPath)
                .Where(f => fieldPrefix.Length == 0 || f.StartsWith(fieldPrefix, StringComparison.Ordinal))
                .OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => $"{targetPath}.{f}")
                .ToImmutableArray();
            if (!fields.IsEmpty)
            {
                return BuildResult(fields, tokenStart, tokenLength, prefix);
            }
        }

        // Context 3: Unit position — the character(s) immediately before the active
        // token (after trimming a single space) are a numeric literal, the '=>'
        // conversion operator, or the keyword 'withUnit'.
        if (IsUnitPosition(textBeforeCaret, tokenStart))
        {
            var candidates = FilterPrefix(prefix, _session.UnitNames);
            return BuildResult(candidates, tokenStart, tokenLength, prefix);
        }

        // Context 4: Identifier position (default) — built-in functions, constants,
        // and live session bindings.
        var identCandidates = FilterPrefix(prefix,
            BuiltinFunctions.Names
                .Concat(HigherOrderFunctions.Names)
                .Concat(Constants.Names)
                .Concat(_session.BindingNames)
                .OrderBy(n => n, StringComparer.Ordinal));
        return BuildResult(identCandidates, tokenStart, tokenLength, prefix);
    }

    // ---------- private helpers ----------

    /// <summary>
    /// Path completion for :load/:watch argument position.
    /// Splits the prefix into a directory part and a partial filename, lists the
    /// directory via IFileSystem, and filters by the partial filename prefix.
    /// Relative paths (e.g. <c>./RE</c>) and absolute paths are both supported.
    /// </summary>
    private CompletionResult CompletePath(string prefix, int tokenStart, int tokenLength)
    {
        // Resolve the directory to list and the filename prefix to filter by.
        var dirPart = Path.GetDirectoryName(prefix) ?? string.Empty;
        var filePart = Path.GetFileName(prefix);

        // Determine the directory to enumerate.
        var dirToList = dirPart.Length == 0 ? "." : dirPart;
        var fullDir = _fileSystem.GetFullPath(dirToList);

        // List entries from IFileSystem; empty on missing/inaccessible dirs.
        IEnumerable<string> entries;
        if (_fileSystem.DirectoryExists(fullDir))
            entries = _fileSystem.EnumerateEntries(fullDir);
        else
            entries = [];

        // Build candidates: filter by partial filename, then reconstruct the path
        // prefix so candidates include the directory part.
        var prefix2 = filePart;
        var candidates = entries
            .Select(e => Path.GetFileName(e) ?? e)
            .Where(name => name.StartsWith(prefix2, StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => string.IsNullOrEmpty(dirPart) ? name : dirPart + "/" + name)
            .ToImmutableArray();

        return BuildResult(candidates, tokenStart, tokenLength, prefix);
    }

    /// <summary>
    /// Returns <see langword="true"/> when the active token is immediately preceded
    /// (ignoring a single space) by a numeric literal, the <c>=&gt;</c> conversion
    /// operator, or the keyword <c>withUnit</c>.
    /// </summary>
    private static bool IsUnitPosition(string textBeforeCaret, int tokenStart)
    {
        // Drop the active token, then right-trim whitespace to find the preceding text.
        var before = textBeforeCaret[..tokenStart].TrimEnd();
        if (before.Length == 0) return false;

        // Check for '=>' operator.
        if (before.EndsWith("=>", StringComparison.Ordinal)) return true;

        // Check for 'withUnit' keyword.
        if (before.EndsWith("withUnit", StringComparison.Ordinal)) return true;

        // Check for a trailing numeric literal (integer or decimal).
        // Walk backward over digits and at most one decimal point.
        var i = before.Length - 1;
        var hasDigit = false;
        var hasDot = false;
        while (i >= 0 && (char.IsAsciiDigit(before[i]) || (before[i] == '.' && !hasDot)))
        {
            if (before[i] == '.') hasDot = true;
            else hasDigit = true;
            i--;
        }

        return hasDigit;
    }

    /// <summary>Returns the first whitespace-delimited token from <paramref name="text"/>.</summary>
    private static string GetFirstToken(string text)
    {
        var t = text.TrimStart();
        var space = t.IndexOf(' ');
        return space < 0 ? t : t[..space];
    }

    /// <summary>
    /// Filters <paramref name="candidates"/> to those starting with <paramref name="prefix"/>
    /// (ordinal comparison) and returns them as a sorted immutable array.
    /// </summary>
    private static ImmutableArray<string> FilterPrefix(string prefix, IEnumerable<string> candidates) =>
        candidates
            .Where(c => c.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(c => c, StringComparer.Ordinal)
            .Distinct(StringComparer.Ordinal)
            .ToImmutableArray();

    /// <summary>
    /// Applies the single/multi/no-match policy and returns a <see cref="CompletionResult"/>.
    /// <list type="bullet">
    ///   <item>0 candidates → None (leave line untouched).</item>
    ///   <item>1 candidate → Insert = full candidate.</item>
    ///   <item>N candidates → Insert = longest common prefix (≥ query).</item>
    /// </list>
    /// </summary>
    private static CompletionResult BuildResult(
        ImmutableArray<string> candidates, int tokenStart, int tokenLength, string prefix)
    {
        if (candidates.IsEmpty)
            return CompletionResult.None(tokenStart, tokenLength, prefix);

        if (candidates.Length == 1)
            return new CompletionResult(candidates, tokenStart, tokenLength, candidates[0]);

        // Multiple candidates: insert the longest common prefix.
        var lcp = LongestCommonPrefix(candidates);
        return new CompletionResult(candidates, tokenStart, tokenLength, lcp);
    }

    /// <summary>
    /// Computes the longest common prefix of all strings in <paramref name="candidates"/>
    /// using ordinal character comparison.
    /// </summary>
    private static string LongestCommonPrefix(ImmutableArray<string> candidates)
    {
        var first = candidates[0];
        var length = first.Length;
        for (var i = 1; i < candidates.Length; i++)
        {
            var other = candidates[i];
            var shared = 0;
            while (shared < length && shared < other.Length
                   && first[shared] == other[shared])
                shared++;
            length = shared;
        }

        return first[..length];
    }
}
