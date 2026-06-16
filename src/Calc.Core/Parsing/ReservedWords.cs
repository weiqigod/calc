using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Core.Parsing;

/// <summary>
/// The single source of truth for words that may not be used as user identifiers
/// (binding names, function names, or parameter names). See spec §"Reserved Words".
/// A bare <c>_</c> is also reserved (the lambda placeholder, spec §"Identifiers").
/// Built-in function names (sin, cos, …) are NOT reserved — they may be shadowed
/// with a warning, handled in the evaluator, not here.
/// </summary>
public static class ReservedWords
{
    /// <summary>The reserved keywords and special names (spec §"Reserved Words"),
    /// plus the bare lambda placeholder <c>_</c>.</summary>
    public static readonly ImmutableHashSet<string> All = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "let", "if", "then", "else", "for", "in",
        "true", "false", "ans", "unit", "load", "NaN", "_");

    /// <summary>Whether <paramref name="name"/> is a reserved word.</summary>
    public static bool IsReserved(string name) => All.Contains(name);

    /// <summary>
    /// Throws <see cref="ErrorKind.ReservedWord"/> when <paramref name="name"/> is
    /// reserved; otherwise returns it unchanged so call sites can use it inline.
    /// </summary>
    /// <param name="name">The candidate identifier.</param>
    /// <param name="span">The source location to anchor the error to.</param>
    /// <returns><paramref name="name"/> when it is not reserved.</returns>
    /// <exception cref="CalcError">The name is reserved.</exception>
    public static string Validate(string name, SourceSpan span)
    {
        if (!IsReserved(name))
        {
            return name;
        }

        var (description, hint) = name switch
        {
            "_" => ("the lambda placeholder", "'_' is the lambda placeholder; choose a different name"),
            "ans" => ("a reserved name", "'ans' holds the last result; choose a different name"),
            "NaN" => ("a reserved literal", "'NaN' is the not-a-number value; choose a different name"),
            _ => ("a reserved keyword", $"'{name}' is a keyword; choose a different name"),
        };

        throw new CalcError(
            ErrorKind.ReservedWord, span,
            $"'{name}' is {description} and cannot be used as an identifier",
            hint: hint);
    }
}
