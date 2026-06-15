using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// An immutable, snapshot-able mapping of bound names to values. Binding returns a
/// <em>new</em> environment rather than mutating, so shadowing is a new binding and
/// any prior environment stays valid (the substrate <c>:undo</c> will build on).
/// This type has zero I/O dependencies (Calc.Core boundary).
/// </summary>
public sealed record Environment
{
    private readonly ImmutableDictionary<string, CalcValue> _bindings;

    /// <summary>An environment with no bindings.</summary>
    public static readonly Environment Empty = new(ImmutableDictionary<string, CalcValue>.Empty);

    private Environment(ImmutableDictionary<string, CalcValue> bindings) => _bindings = bindings;

    /// <summary>
    /// Returns a new environment with <paramref name="name"/> bound to
    /// <paramref name="value"/>, shadowing any existing binding of that name.
    /// </summary>
    /// <param name="name">The name to bind.</param>
    /// <param name="value">The value to associate with the name.</param>
    /// <returns>A new environment containing the new binding.</returns>
    public Environment Bind(string name, CalcValue value) =>
        new(_bindings.SetItem(name, value));

    /// <summary>The names currently bound in this environment (for did-you-mean).</summary>
    public IEnumerable<string> BoundNames => _bindings.Keys;

    /// <summary>
    /// Tries to resolve a name without throwing. Returns <see langword="true"/> and
    /// sets <paramref name="value"/> when the name is bound; otherwise returns
    /// <see langword="false"/> and sets <paramref name="value"/> to
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="name">The name to look up.</param>
    /// <param name="value">The bound value, or <see langword="null"/> on miss.</param>
    /// <returns><see langword="true"/> when the name is bound.</returns>
    public bool TryLookup(string name, out CalcValue? value) =>
        _bindings.TryGetValue(name, out value);

    /// <summary>Resolves a name to its value.</summary>
    /// <param name="name">The name to look up.</param>
    /// <param name="span">The source location, for error reporting.</param>
    /// <returns>The value bound to the name.</returns>
    /// <exception cref="CalcError"><see cref="ErrorKind.Undefined"/> when unbound.</exception>
    public CalcValue Lookup(string name, SourceSpan span)
    {
        if (_bindings.TryGetValue(name, out var value))
        {
            return value;
        }

        var suggestion = DidYouMean(name);
        throw new CalcError(
            ErrorKind.Undefined,
            span,
            $"undefined variable '{name}'",
            hint: suggestion is null ? null : $"did you mean '{suggestion}'?",
            suggestion: suggestion);
    }

    // Returns the closest bound name within Levenshtein distance 2 (engineering §7.3),
    // or null when no such name exists.
    private string? DidYouMean(string name)
    {
        string? best = null;
        var bestDist = int.MaxValue;
        foreach (var candidate in _bindings.Keys)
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

    // Standard iterative two-row Levenshtein distance.
    private static int Levenshtein(string a, string b)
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
}
