namespace Calc.Core.Errors;

/// <summary>
/// String distance utilities for did-you-mean suggestions (engineering §7.3).
/// </summary>
internal static class StringDistance
{
    // Curated common long-forms / misspellings that Levenshtein (<=2) cannot reach but
    // the spec §13 examples require (averge/average -> mean = distance 5; meters -> m = 5).
    // Consulted BEFORE Levenshtein; the target must be a member of the live candidate set
    // to be offered, so a synonym is only suggested when its target is actually valid here.
    private static readonly IReadOnlyDictionary<string, string> Synonyms =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // function synonyms
            ["averge"] = "mean",
            ["average"] = "mean",
            ["avg"] = "mean",
            // unit synonyms (long English forms -> calc symbol)
            ["meters"] = "m",
            ["metres"] = "m",
            ["meter"] = "m",
            ["metre"] = "m",
            ["seconds"] = "s",
            ["second"] = "s",
            ["grams"] = "g",
            ["gram"] = "g",
            ["kilometers"] = "km",
            ["kilometres"] = "km",
        };

    /// <summary>
    /// Returns the best suggestion for <paramref name="name"/> drawn from
    /// <paramref name="candidates"/>: a curated synonym whose target is in the candidate
    /// set if one exists, otherwise the closest Levenshtein match within edit distance 2,
    /// otherwise <see langword="null"/>.
    /// </summary>
    /// <param name="name">The name typed by the user.</param>
    /// <param name="candidates">The pool of valid names to suggest from.</param>
    /// <returns>
    /// A curated synonym target when present in the candidate set; the closest
    /// Levenshtein match within edit distance 2; or <see langword="null"/>.
    /// </returns>
    public static string? Suggest(string name, IEnumerable<string> candidates)
    {
        var set = candidates as ICollection<string> ?? candidates.ToList();
        if (Synonyms.TryGetValue(name, out var syn) && set.Contains(syn))
        {
            return syn;
        }

        return ClosestMatch(name, set);
    }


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
