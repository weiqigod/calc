using Calc.Core.Types;

namespace Calc.Core.Functions;

/// <summary>
/// The built-in mathematical constants (spec §4). Stored at ~28-digit decimal
/// precision so higher <c>--precision</c> settings render more digits; at the
/// default precision 12 they format to the documented values (e.g. <c>pi</c> →
/// <c>3.14159265359</c>). Each is a <see cref="ScalarValue"/> with
/// <c>IsFloat = true</c> so it renders with a decimal point.
/// </summary>
public static class Constants
{
    // 28-29 significant digits (decimal's full range). Values are exact decimal
    // truncations of the irrationals; FormatFloat rounds to the active precision.
    private static readonly IReadOnlyDictionary<string, ScalarValue> Table =
        new Dictionary<string, ScalarValue>
        {
            ["pi"]  = new(3.1415926535897932384626433833m, IsFloat: true),
            ["tau"] = new(6.2831853071795864769252867666m, IsFloat: true),
            ["e"]   = new(2.7182818284590452353602874714m, IsFloat: true),
            ["phi"] = new(1.6180339887498948482045868344m, IsFloat: true),
        };

    /// <summary>The names of all built-in constants (for did-you-mean and tests).</summary>
    public static IEnumerable<string> Names => Table.Keys;

    /// <summary>Resolves a constant by name, or returns <see langword="null"/>.</summary>
    public static ScalarValue? Lookup(string name) =>
        Table.TryGetValue(name, out var value) ? value : null;
}
