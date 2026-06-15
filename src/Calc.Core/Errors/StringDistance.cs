namespace Calc.Core.Errors;

/// <summary>
/// String distance utilities for did-you-mean suggestions (engineering §7.3).
/// </summary>
internal static class StringDistance
{
    /// <summary>
    /// Computes the standard iterative two-row Levenshtein edit distance between
    /// <paramref name="a"/> and <paramref name="b"/>.
    /// </summary>
    /// <param name="a">The first string.</param>
    /// <param name="b">The second string.</param>
    /// <returns>The minimum number of single-character edits (insertions,
    /// deletions, substitutions) to transform <paramref name="a"/> into
    /// <paramref name="b"/>.</returns>
    public static int Levenshtein(string a, string b)
    {
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];

        for (var j = 0; j <= b.Length; j++) prev[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var substitution = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(
                    Math.Min(curr[j - 1] + 1, prev[j] + 1),
                    prev[j - 1] + substitution);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[b.Length];
    }

    /// <summary>
    /// Returns the element from <paramref name="candidates"/> with the smallest
    /// Levenshtein distance to <paramref name="name"/> if that distance is ≤ 2;
    /// otherwise returns <see langword="null"/>.
    /// </summary>
    /// <param name="name">The name typed by the user.</param>
    /// <param name="candidates">The pool of valid names to suggest from.</param>
    /// <returns>The closest candidate within edit distance 2, or <see langword="null"/>.</returns>
    public static string? ClosestMatch(string name, IEnumerable<string> candidates)
    {
        string? best = null;
        var bestDist = int.MaxValue;
        foreach (var candidate in candidates)
        {
            var dist = Levenshtein(name, candidate);
            if (dist <= 2 && dist < bestDist)
            {
                best = candidate;
                bestDist = dist;
            }
        }

        return best;
    }
}
