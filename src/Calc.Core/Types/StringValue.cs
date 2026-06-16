namespace Calc.Core.Types;

/// <summary>
/// A display-only string value. Produced by a double-quoted string literal.
/// Strings support only equality (<c>==</c>/<c>!=</c>); every ordering,
/// arithmetic, and unit operation on a string raises
/// <see cref="Errors.ErrorKind.Type"/>. Strings can be bound with <c>let</c>,
/// returned from functions and conditionals, and held by <c>ans</c>
/// (spec §12 "String Literals").
/// </summary>
/// <param name="Value">The string's character content (no surrounding quotes).</param>
public sealed record StringValue(string Value) : CalcValue;
