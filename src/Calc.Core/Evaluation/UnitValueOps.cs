namespace Calc.Core.Evaluation;

using Calc.Core.Errors;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

/// <summary>
/// Stamps a declared unit (parsed from text) onto a dimensionless value, reusing
/// the same lexer → unit-parser → fold → normalize path that backs <c>withUnit</c>.
/// Used by data import (spec §11 vars-seed). Scalars, integers, and vectors are
/// supported; the unit applies to the whole value (shared unit for vectors).
/// </summary>
public static class UnitValueOps
{
    /// <summary>
    /// Returns <paramref name="value"/> with the dimension parsed from
    /// <paramref name="unitText"/> attached. DisplayName is normalized to a canonical
    /// derived unit when one matches (e.g. <c>kg*m/s^2</c> → <c>N</c>), otherwise
    /// the verbatim spelling is kept.
    /// </summary>
    /// <param name="value">The value to attach a unit to.</param>
    /// <param name="unitText">The unit expression text (e.g. <c>"m/s^2"</c>, <c>"s"</c>).</param>
    /// <param name="units">The registry used to resolve unit names.</param>
    /// <returns>A new value record with the parsed unit dimension attached.</returns>
    /// <exception cref="CalcError">
    /// <see cref="ErrorKind.UnknownUnit"/> or <see cref="ErrorKind.Parse"/> for an
    /// invalid unit string, matching the behaviour of <c>withUnit</c>.
    /// </exception>
    public static CalcValue AttachUnit(CalcValue value, string unitText, UnitRegistry units)
    {
        var tokens = new Lexer(unitText).Tokenize();
        var expr = new Parser(tokens, units).ParseUnitExpression();
        var dimension = UnitFold.Build(expr, units);
        var displayName = units.NormalizeDisplayName(dimension) ?? dimension.DisplayName;
        return value with { Unit = dimension with { DisplayName = displayName } };
    }
}
