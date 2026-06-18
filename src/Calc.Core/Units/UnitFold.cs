namespace Calc.Core.Units;

using Calc.Core.Ast;

/// <summary>
/// Folds a parsed <see cref="UnitExpr"/> factor list into a single
/// <see cref="UnitDimension"/>, mirroring the evaluator's <c>withUnit</c> fold
/// (engineering §5.5). The single-atomic special case preserves offsets for
/// temperature units (degC/degF/K), exactly as <c>Evaluator.BuildUnitDimension</c>.
/// DisplayName is taken verbatim from the UnitExpr and is the caller's responsibility
/// to normalise via <see cref="UnitRegistry.NormalizeDisplayName"/> if desired.
/// </summary>
public static class UnitFold
{
    /// <summary>
    /// Builds a <see cref="UnitDimension"/> from a parsed unit expression.
    /// </summary>
    /// <param name="unitExpr">The parsed unit expression (non-empty factors).</param>
    /// <param name="units">The registry used to resolve base-unit names.</param>
    /// <returns>The combined dimension with <c>DisplayName</c> from the expression.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown (explicitly) when <paramref name="unitExpr"/> has no factors —
    /// a programmer bug; the parser always produces at least one factor.
    /// </exception>
    public static UnitDimension Build(UnitExpr unitExpr, UnitRegistry units)
    {
        // Programmer-bug guard: the parser always produces at least one factor.
        if (unitExpr.Factors.IsDefaultOrEmpty)
        {
            throw new InvalidOperationException(
                "UnitExpr has no factors; the parser must produce at least one.");
        }

        // Special case: a single atomic factor with exponent +1. Preserves the Offset
        // so temperature units (degC, degF, K) carry their offset correctly — the same
        // special case as Evaluator.BuildUnitDimension.
        if (unitExpr.Factors is [{ Exponent: 1 } only])
        {
            // ! justified: the parser already validated all unit names via ParseUnitAtom.
            var resolved = units.Resolve(only.Name)!.Value;
            return resolved with { DisplayName = unitExpr.DisplayName };
        }

        UnitDimension? acc = null;
        foreach (var factor in unitExpr.Factors)
        {
            // ! justified: parser validation guarantees all names resolve.
            var base_ = units.Resolve(factor.Name)!.Value;
            var raised = base_.Pow(Math.Abs(factor.Exponent));
            var sign = factor.Exponent < 0 ? -1 : 1;

            if (acc is null)
            {
                // First factor: if it's a denominator, start from dimensionless (Scale:1)
                // and divide — the same initialisation as Evaluator.BuildUnitDimension.
                acc = sign > 0
                    ? raised
                    : new UnitDimension(0, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, null).Combine(raised, -1);
            }
            else
            {
                acc = acc.Value.Combine(raised, sign);
            }
        }

        // ! justified: unitExpr.Factors is non-empty (parser requires at least one atom).
        return acc!.Value with { DisplayName = unitExpr.DisplayName };
    }
}
