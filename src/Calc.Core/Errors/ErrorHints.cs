namespace Calc.Core.Errors;

/// <summary>
/// Canonical hint strings for spec §13 errors, kept in one place so wording stays
/// consistent across every throw site (P5-002). These render after the message on a
/// "  hint: {text}" line via <see cref="ErrorFormatter"/>.
/// </summary>
internal static class ErrorHints
{
    /// <summary>Hint for <see cref="ErrorKind.Domain"/> non-negative-integer failures.</summary>
    public const string NonNegativeInteger =
        "this function is defined only for non-negative integers";

    /// <summary>Hint for <see cref="ErrorKind.EmptyCollection"/> failures.</summary>
    public const string EmptyCollection =
        "supply at least one element, or guard against empty input";

    /// <summary>Hint for <see cref="ErrorKind.Arity"/> failures.</summary>
    public const string Arity =
        "check the number of arguments against the function's signature";
}
