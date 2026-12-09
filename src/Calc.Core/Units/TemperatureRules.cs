using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Core.Units;

/// <summary>
/// Return value of <see cref="TemperatureRules.ApplyAdditive"/>: the result unit
/// and the scale factor to apply to the right operand before performing the numeric
/// addition or subtraction.
/// </summary>
/// <param name="Unit">The result unit dimension, or <see langword="null"/> for dimensionless.</param>
/// <param name="RightScaleFactor">Factor to multiply the right operand's magnitude by before the operation.</param>
/// <param name="RightOffset">Additive offset to apply to the scaled right operand (non-zero for cross-scale absolute temperature subtraction).</param>
public readonly record struct UnitResolution(
    UnitDimension? Unit,
    decimal RightScaleFactor,
    decimal RightOffset = 0m);

/// <summary>
/// Temperature-specific arithmetic rules for absolute scales (degC, degF) under
/// <c>+ - *</c> (spec §6, lines 466–473). Absolute temperatures carry a non-zero
/// <see cref="UnitDimension.Offset"/>; difference units (deltaC, deltaF, K) carry
/// Offset 0 and are handled by the generic <see cref="UnitArithmetic"/> path.
/// Pure — no I/O. Lives in Calc.Core.
/// </summary>
public static class TemperatureRules
{
    /// <summary>
    /// True when the unit is a pure-temperature dimension (Temperature == 1, all other
    /// exponents 0) with a non-zero offset — i.e. an ABSOLUTE scale (degC / degF).
    /// deltaC / deltaF / K (Offset 0) are NOT absolute by this rule.
    /// </summary>
    /// <param name="unit">The unit to classify, or <see langword="null"/> for dimensionless.</param>
    /// <returns><see langword="true"/> if the unit is an absolute temperature scale.</returns>
    public static bool IsAbsolute(UnitDimension? unit) =>
        unit is { } u && u.Offset != 0m && IsPureTemperature(u);

    /// <summary>
    /// Applies the additive temperature rule for <c>+</c> / <c>-</c> when at least one
    /// operand is an absolute temperature. Returns <see langword="null"/> to signal
    /// "not a temperature-rule case — fall through to the generic additive path".
    /// <list type="bullet">
    ///   <item>absolute + difference → absolute (left unit kept)</item>
    ///   <item>absolute − difference → absolute</item>
    ///   <item>difference + absolute → absolute (right absolute unit)</item>
    ///   <item>absolute − absolute → difference (degC→deltaC, degF→deltaF)</item>
    ///   <item>absolute + absolute → <see cref="ErrorKind.UnitMismatch"/></item>
    ///   <item>no absolute → <see langword="null"/> (fall through)</item>
    /// </list>
    /// </summary>
    /// <param name="left">Left operand unit, or <see langword="null"/> for dimensionless.</param>
    /// <param name="right">Right operand unit, or <see langword="null"/> for dimensionless.</param>
    /// <param name="isAdd"><see langword="true"/> for addition, <see langword="false"/> for subtraction.</param>
    /// <param name="operatorSpan">Source location of the operator for error reporting.</param>
    /// <param name="registry">The unit registry used to resolve difference units.</param>
    /// <returns>A <see cref="UnitResolution"/> describing the result unit and right scale factor,
    /// or <see langword="null"/> when the generic additive path should handle the operation.</returns>
    /// <exception cref="CalcError">Thrown with <see cref="ErrorKind.UnitMismatch"/> when two absolute
    /// temperatures are added.</exception>
    public static UnitResolution? ApplyAdditive(
        UnitDimension? left,
        UnitDimension? right,
        bool isAdd,
        SourceSpan operatorSpan,
        UnitRegistry registry)
    {
        var leftIsAbsolute = IsAbsolute(left);
        var rightIsAbsolute = IsAbsolute(right);

        // Neither operand is an absolute temperature → fall through to generic path.
        if (!leftIsAbsolute && !rightIsAbsolute)
        {
            return null;
        }

        // absolute + absolute is always an error regardless of scale.
        if (leftIsAbsolute && rightIsAbsolute && isAdd)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "cannot add two absolute temperatures",
                hint: "subtract them for a difference, or add a deltaC/deltaF difference");
        }

        // absolute − absolute → difference unit (degC→deltaC, degF→deltaF).
        if (leftIsAbsolute && rightIsAbsolute)
        {
            // left! / right!: both non-null because IsAbsolute(x) returned true above.
            var diffUnit = ToDifferenceUnit(left!.Value, registry);
            // Convert right into left's absolute scale before subtracting:
            //   (x_L * s_L + o_L) - (x_R * s_R + o_R) = s_L * (x_L - (x_R * (s_R/s_L) + (o_R - o_L)/s_L))
            var rightFactor = right!.Value.Scale / left!.Value.Scale;
            var rightOffset = (right!.Value.Offset - left!.Value.Offset) / left!.Value.Scale;
            return new UnitResolution(diffUnit, rightFactor, rightOffset);
        }

        // absolute ± difference → absolute. The absolute unit is kept as the result.
        // absolute on the left: require right to be a pure temperature difference unit.
        if (leftIsAbsolute)
        {
            if (right is not { } rightUnit || !IsPureTemperature(rightUnit))
            {
                var rightDesc = right.HasValue
                    ? UnitNaming.CategoryName(right.Value)
                    : "dimensionless [1]";
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    operatorSpan,
                    $"cannot {(isAdd ? "add" : "subtract")} {rightDesc} {(isAdd ? "to" : "from")} an absolute temperature ({left!.Value.DisplayName})",
                    hint: "use a temperature difference (deltaC, deltaF, or K)");
            }

            // Convert right (difference) into left's scale before numeric add/sub.
            var rightFactor = rightUnit.Scale / left!.Value.Scale;
            return new UnitResolution(left, rightFactor);
        }

        // absolute on the right: difference ± absolute.
        // Require left to be a pure temperature difference unit with matching scale.
        {
            if (left is not { } leftUnit || !IsPureTemperature(leftUnit))
            {
                var leftDesc = left.HasValue
                    ? UnitNaming.CategoryName(left.Value)
                    : "dimensionless [1]";
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    operatorSpan,
                    $"cannot {(isAdd ? "add" : "subtract")} {leftDesc} and an absolute temperature ({right!.Value.DisplayName})",
                    hint: "use a temperature difference (deltaC, deltaF, or K)");
            }

            var absScale = right!.Value.Scale;
            var diffScale = leftUnit.Scale;
            if (diffScale != absScale)
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    operatorSpan,
                    "cannot mix temperature scales when adding a difference to an absolute temperature",
                    hint: "convert the difference to the same scale first (e.g. use deltaC with degC, or deltaF with degF)");
            }

            // Same-scale: rightFactor = 1 (no rescaling needed; magnitudes add directly).
            return new UnitResolution(right, 1m);
        }
    }

    /// <summary>
    /// Applies the multiplicative temperature rule for <c>*</c> when an absolute
    /// temperature is an operand. Scaling an absolute temperature by a dimensionless
    /// value is rejected; difference units and all other products fall through.
    /// </summary>
    /// <param name="left">Left operand unit, or <see langword="null"/> for dimensionless.</param>
    /// <param name="right">Right operand unit, or <see langword="null"/> for dimensionless.</param>
    /// <param name="operatorSpan">Source location of the operator for error reporting.</param>
    /// <returns><see langword="false"/> when this is not a temperature-rule case and the generic
    /// multiplicative path should handle it.</returns>
    /// <exception cref="CalcError">Thrown with <see cref="ErrorKind.UnitMismatch"/> when an
    /// absolute temperature is scaled by a dimensionless value.</exception>
    public static bool RejectIfScalingAbsolute(
        UnitDimension? left,
        UnitDimension? right,
        SourceSpan operatorSpan)
    {
        // If exactly one operand is an absolute temperature and the other is dimensionless → reject.
        var leftIsAbsolute = IsAbsolute(left);
        var rightIsAbsolute = IsAbsolute(right);

        if ((leftIsAbsolute && right is null) || (rightIsAbsolute && left is null))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "scaling an absolute temperature is meaningless",
                hint: "use a deltaC/deltaF difference, or convert to kelvin first");
        }

        return false;
    }

    // ─── Private helpers ──────────────────────────────────────────────────────

    /// <summary>
    /// True when <paramref name="u"/> is a pure temperature dimension:
    /// Temperature == 1 and all other exponents are 0.
    /// </summary>
    private static bool IsPureTemperature(UnitDimension u) =>
        u.Temperature == 1 &&
        u.Length == 0 &&
        u.Mass == 0 &&
        u.Time == 0 &&
        u.Current == 0 &&
        u.Amount == 0 &&
        u.Luminosity == 0 &&
        u.Angle == 0 &&
        u.Data == 0;

    /// <summary>
    /// Returns the difference unit corresponding to an absolute temperature unit.
    /// Maps degC → deltaC, degF → deltaF by looking up "delta" + suffix in the registry.
    /// Falls back to the absolute unit with Offset zeroed if the delta name is not found.
    /// </summary>
    /// <param name="absolute">An absolute temperature unit (Offset != 0).</param>
    /// <param name="registry">The unit registry to resolve delta units from.</param>
    /// <returns>The corresponding difference unit.</returns>
    private static UnitDimension ToDifferenceUnit(UnitDimension absolute, UnitRegistry registry)
    {
        // Map degC → deltaC, degF → deltaF by stripping the "deg" prefix and prepending "delta".
        var displayName = absolute.DisplayName;
        if (displayName is not null && displayName.StartsWith("deg", StringComparison.Ordinal))
        {
            var suffix = displayName["deg".Length..]; // "C" or "F"
            var deltaName = "delta" + suffix;         // "deltaC" or "deltaF"
            var resolved = registry.Resolve(deltaName);
            if (resolved is { } dim)
            {
                return dim with { DisplayName = deltaName };
            }
        }

        // Defensive fallback: clear the offset, preserving scale and exponents.
        return absolute with { Offset = 0m };
    }
}
