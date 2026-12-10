using System.Collections.Generic;

namespace Calc.Core.Functions;

/// <summary>
/// The set of higher-order built-ins (map, filter, reduce, zipWith, sortBy, …) that
/// receive their function argument as an un-evaluated AST node (engineering §5.4). Unlike
/// <see cref="BuiltinFunctions"/>, these cannot pre-evaluate every argument: a lambda
/// is not a value (spec §8a). The evaluator special-cases these names before normal
/// builtin dispatch. Recognized but NOT reserved — shadowable (spec §1578). Zero I/O.
/// </summary>
public static class HigherOrderFunctions
{
    private static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "map", "filter", "reduce", "zipWith", "sortBy",
            "autodiff", "adGrad", "adJacobian",
        };

    /// <summary>Whether <paramref name="name"/> is a higher-order built-in.</summary>
    public static bool IsHigherOrder(string name) => All.Contains(name);

    /// <summary>The higher-order built-in names (for did-you-mean and tests).</summary>
    public static IEnumerable<string> Names => All;
}
