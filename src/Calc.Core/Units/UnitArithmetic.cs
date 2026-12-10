using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Core.Units;

/// <summary>
/// Combines unit dimensions for the arithmetic operators (engineering §5.3). Pure —
/// no I/O. Returns the result dimension (null ⇒ dimensionless) and any scale fix-up
/// that the caller must fold into the numeric magnitude. Raises
/// <see cref="CalcError"/> with <see cref="ErrorKind.UnitMismatch"/> for incompatible
/// operands, anchored at the operator span supplied by the caller.
/// </summary>
public static class UnitArithmetic
{
    /// <summary>
    /// Combines dimensions for additive operators (<c>+</c> / <c>-</c>): requires equal
    /// dimension vectors. Returns the LEFT unit (result adopts the left-hand unit, spec §6)
    /// plus the factor that converts the RIGHT magnitude to the left's scale (1 when
    /// scales already match). <paramref name="isAdd"/> only flavours the mismatch
    /// message/hint.
    /// </summary>
    /// <param name="left">The left operand's unit dimension (null = dimensionless).</param>
    /// <param name="right">The right operand's unit dimension (null = dimensionless).</param>
    /// <param name="isAdd">True for addition, false for subtraction (affects error message).</param>
    /// <param name="operatorSpan">Source span of the operator, used to anchor the error.</param>
    /// <returns>The result unit (left) and the scale factor to apply to the right magnitude.</returns>
    public static (UnitDimension? Unit, decimal RightScaleFactor) CombineAdditive(
        UnitDimension? left, UnitDimension? right, bool isAdd, SourceSpan operatorSpan)
    {
        // Fast path: both dimensionless.
        if (left is null && right is null)
        {
            return (null, 1m);
        }

        // One dimensioned, one not: mismatch.
        if (left is null || right is null)
        {
            var hasUnit = left ?? right!.Value;
            var summary = UnitNaming.DimensionSummary(hasUnit);
            var verb = isAdd ? "add" : "subtract";
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"cannot {verb} {CategoryPrefix(hasUnit)}{summary} and dimensionless [1]",
                hint: $"convert compatible units before {(isAdd ? "adding" : "subtracting")}");
        }

        var l = left.Value;
        var r = right.Value;

        // Check dimension compatibility (same exponent vector).
        if (!AreDimensionsCompatible(l, r))
        {
            var leftSummary = UnitNaming.DimensionSummary(l);
            var rightSummary = UnitNaming.DimensionSummary(r);
            var verb = isAdd ? "add" : "subtract";
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"cannot {verb} {CategoryPrefix(l)}{leftSummary} and {CategoryPrefix(r)}{rightSummary}",
                hint: $"convert compatible units before {(isAdd ? "adding" : "subtracting")}");
        }

        // Same dimension: convert right to left's scale (factor = right.Scale / left.Scale).
        var scaleFactor = l.Scale == r.Scale ? 1m : r.Scale / l.Scale;
        return (l, scaleFactor);
    }

    /// <summary>
    /// Combines dimensions for multiplicative operators (<c>*</c> with sign +1,
    /// <c>/</c> with sign −1): adds/subtracts exponent vectors. Returns the combined
    /// dimension with a reconstructed compound <see cref="UnitDimension.DisplayName"/>,
    /// OR (null unit, scaleFixup) when every exponent cancels to zero — in which case
    /// the residual scale ratio is returned so the caller folds it into the magnitude.
    /// When <paramref name="registry"/> is supplied, the display name is replaced by
    /// the canonical derived-unit name when vector+scale match exactly (engineering
    /// §6.2 step 1, e.g. kg*m/s^2 → "N"), else by the plain base-unit name when the
    /// leftover reduces to a single SI base dimension at base scale (P2-013, e.g.
    /// m/s^2 × s^2 → "m").
    /// </summary>
    /// <param name="left">The left operand's unit dimension (null = dimensionless).</param>
    /// <param name="right">The right operand's unit dimension (null = dimensionless).</param>
    /// <param name="sign">+1 for multiplication, -1 for division.</param>
    /// <param name="operatorSpan">Source span of the operator (reserved for future errors).</param>
    /// <param name="registry">
    /// Optional unit registry used for derived-unit display normalization. Pass
    /// <see langword="null"/> (the default) to keep the compound spelling unchanged.
    /// </param>
    /// <returns>The result unit and any scale fixup to apply to the magnitude.</returns>
    public static (UnitDimension? Unit, decimal MagnitudeScaleFixup) CombineMultiplicative(
        UnitDimension? left, UnitDimension? right, int sign, SourceSpan operatorSpan,
        UnitRegistry? registry = null)
    {
        // Both dimensionless: nothing to combine.
        if (left is null && right is null)
        {
            return (null, 1m);
        }

        // One side is dimensionless: return the other (or its negation for division).
        if (left is null)
        {
            var r = right!.Value;
            if (sign < 0)
            {
                // null / unit → 1/unit (invert the dimension); prefer a canonical derived-unit
                // name (e.g. 1/s → Hz) when registered, else "1/<unit>".
                var invertedName = r.DisplayName ?? UnitNaming.DimensionSummary(r);
                var inverted = r with
                {
                    Length = -r.Length,
                    Mass = -r.Mass,
                    Time = -r.Time,
                    Current = -r.Current,
                    Temperature = -r.Temperature,
                    Amount = -r.Amount,
                    Luminosity = -r.Luminosity,
                    Angle = -r.Angle,
                    Data = -r.Data,
                    Scale = 1m / r.Scale,
                    Offset = 0m,
                    DisplayName = null
                };
                var normalizedName = registry?.NormalizeDisplayName(inverted)
                    ?? UnitNaming.Divide("1", invertedName);
                return (inverted with { DisplayName = normalizedName }, 1m);
            }

            return (r, 1m);
        }

        if (right is null)
        {
            // unit * null or unit / null → unit unchanged
            return (left.Value, 1m);
        }

        var l = left.Value;
        var rv = right.Value;
        var combined = l.Combine(rv, sign);

        // Check if all exponents cancelled to zero (dimensionless collapse).
        if (IsDimensionless(combined))
        {
            // The residual scale ratio is the scale of the combined dimension.
            var fixup = combined.Scale;
            return (null, fixup);
        }

        // Reconstruct display name from operand spellings.
        var leftName = l.DisplayName ?? UnitNaming.DimensionSummary(l);
        var rightName = rv.DisplayName ?? UnitNaming.DimensionSummary(rv);
        var compoundName = sign > 0
            ? UnitNaming.Multiply(leftName, rightName)
            : UnitNaming.Divide(leftName, rightName);

        // Prefer a canonical derived-unit name (engineering §6.2 step 1); else a plain
        // base-unit name when the leftover reduces to a single SI base dimension at
        // base scale (P2-013, e.g. Length^1 @ scale 1 → "m"); else fall back to the
        // compound spelling for genuinely-compound leftovers (engineering §6.2 step 2).
        var displayName = registry?.NormalizeDisplayName(combined)
            ?? registry?.NormalizeBaseUnitName(combined)
            ?? compoundName;

        return (combined with { DisplayName = displayName }, 1m);
    }

    /// <summary>
    /// Combines dimensions for the power operator (<c>^</c>): a unit-bearing base
    /// requires a dimensionless INTEGER exponent. Returns the base dimension raised to
    /// <paramref name="exponentValue"/> with a reconstructed
    /// <see cref="UnitDimension.DisplayName"/>, or null when the base is dimensionless.
    /// Raises <see cref="ErrorKind.UnitMismatch"/> when the base carries a unit and
    /// the exponent is non-integer, or when the exponent itself carries a unit.
    /// </summary>
    /// <param name="baseUnit">The base operand's unit dimension (null = dimensionless).</param>
    /// <param name="exponentUnit">The exponent operand's unit dimension (must be null).</param>
    /// <param name="exponentValue">The numeric value of the exponent.</param>
    /// <param name="operatorSpan">Source span of the operator, used to anchor any error.</param>
    /// <returns>The result unit dimension, or null when dimensionless.</returns>
    public static UnitDimension? CombinePower(
        UnitDimension? baseUnit,
        UnitDimension? exponentUnit,
        decimal exponentValue,
        SourceSpan operatorSpan)
    {
        // A unit-bearing exponent is never valid (exponent must be dimensionless).
        if (exponentUnit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                "the exponent must be dimensionless; a unit-bearing exponent is not representable",
                hint: "use a plain number as the exponent");
        }

        // Dimensionless base: unit channel is unchanged (existing behaviour, no error).
        if (baseUnit is null)
        {
            return null;
        }

        // Unit-bearing base: exponent must be an integer.
        if (exponentValue != Math.Truncate(exponentValue))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"a non-integer exponent ({exponentValue.ToString(System.Globalization.CultureInfo.InvariantCulture)}) cannot be applied to a unit-bearing value; "
                    + "fractional unit powers are not representable",
                hint: "use an integer exponent, or strip the unit before raising to a fractional power");
        }

        var exp = (int)exponentValue;
        var raised = baseUnit.Value.Pow(exp);

        // Check if the result is dimensionless (exponent 0).
        if (IsDimensionless(raised))
        {
            return null;
        }

        var baseName = baseUnit.Value.DisplayName ?? UnitNaming.DimensionSummary(baseUnit.Value);
        return raised with { DisplayName = UnitNaming.Power(baseName, exp) };
    }

    /// <summary>
    /// Combines a unit dimension for an integer root (<c>sqrt</c> with root 2, <c>cbrt</c>
    /// with root 3): divides every dimension exponent by <paramref name="root"/> when all
    /// exponents are evenly divisible, otherwise raises <see cref="ErrorKind.UnitMismatch"/>
    /// (mirroring fractional power rejection). Returns the rooted dimension and any scale
    /// fix-up to multiply into the numeric magnitude.
    /// </summary>
    /// <param name="baseUnit">The operand's unit dimension (null = dimensionless).</param>
    /// <param name="root">The positive integer root degree (2 for sqrt, 3 for cbrt).</param>
    /// <param name="operatorSpan">Source span of the call, used to anchor any error.</param>
    /// <param name="registry">Optional unit registry for scale resolution and display normalization.</param>
    /// <returns>The rooted unit dimension and any magnitude scale fix-up.</returns>
    public static (UnitDimension? Unit, decimal MagnitudeScaleFixup) CombineRoot(
        UnitDimension? baseUnit,
        int root,
        SourceSpan operatorSpan,
        UnitRegistry? registry = null)
    {
        if (baseUnit is null)
        {
            return (null, 1m);
        }

        var d = baseUnit.Value;
        if (d.Offset != 0m)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"cannot take root {root} of an offset temperature unit ({d.DisplayName})",
                hint: "convert to kelvin (toK) before taking roots");
        }

        if (d.Length % root != 0 || d.Mass % root != 0 || d.Time % root != 0 ||
            d.Current % root != 0 || d.Temperature % root != 0 || d.Amount % root != 0 ||
            d.Luminosity % root != 0 || d.Angle % root != 0 || d.Data % root != 0)
        {
            var summary = UnitNaming.DimensionSummary(d);
            throw new CalcError(
                ErrorKind.UnitMismatch,
                operatorSpan,
                $"cannot take root {root} of {CategoryPrefix(d)}{summary}; fractional unit powers are not representable",
                hint: $"every dimension exponent must be divisible by {root}");
        }

        var rootedExponents = new UnitDimension(
            Length: d.Length / root,
            Mass: d.Mass / root,
            Time: d.Time / root,
            Current: d.Current / root,
            Temperature: d.Temperature / root,
            Amount: d.Amount / root,
            Luminosity: d.Luminosity / root,
            Angle: d.Angle / root,
            Data: d.Data / root,
            Scale: 1m,
            Offset: 0m,
            DisplayName: null);

        if (IsDimensionless(rootedExponents))
        {
            return (null, 1m);
        }

        if (d.DisplayName is { } displayName
            && UnitNaming.TryRoot(displayName, root, out var rootedName, out var factors)
            && TryComputeFactorScale(factors, registry, out var exactScale))
        {
            var rooted = rootedExponents with { Scale = exactScale };
            var preferredName = registry?.NormalizeDisplayName(rooted)
                ?? registry?.NormalizeBaseUnitName(rooted)
                ?? rootedName;
            return (rooted with { DisplayName = preferredName }, 1m);
        }

        // Atomic derived unit whose spelling cannot be split by factor exponents
        // (e.g. ha = 10000 m^2): fold the root of its scale into the numeric magnitude
        // and express the result in the normalized SI unit.
        var siName = registry?.NormalizeDisplayName(rootedExponents)
            ?? registry?.NormalizeBaseUnitName(rootedExponents)
            ?? UnitNaming.SiBaseName(rootedExponents);
        var scaleRoot = root switch
        {
            2 => Math.Sqrt((double)d.Scale),
            3 => Math.Cbrt((double)d.Scale),
            _ => Math.Pow((double)d.Scale, 1.0 / root),
        };
        var fixup = d.Scale == 1m
            ? 1m
            : decimal.Parse(
                scaleRoot.ToString("G15", System.Globalization.CultureInfo.InvariantCulture),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture);
        return (rootedExponents with { DisplayName = siName }, fixup);
    }

    private static bool TryComputeFactorScale(
        IReadOnlyList<(string Name, int Exponent)> factors,
        UnitRegistry? registry,
        out decimal scale)
    {
        scale = 1m;
        if (registry is null)
        {
            return false;
        }

        foreach (var (name, exp) in factors)
        {
            if (registry.Resolve(name) is not { } resolved)
            {
                return false;
            }

            var absExp = Math.Abs(exp);
            for (var i = 0; i < absExp; i++)
            {
                scale = exp > 0 ? scale * resolved.Scale : scale / resolved.Scale;
            }
        }

        return scale > 0m;
    }

    // True when all nine base-dimension exponents are zero.
    private static bool IsDimensionless(in UnitDimension dim) =>
        dim.Length == 0 && dim.Mass == 0 && dim.Time == 0 &&
        dim.Current == 0 && dim.Temperature == 0 && dim.Amount == 0 &&
        dim.Luminosity == 0 && dim.Angle == 0 && dim.Data == 0;

    // True when two dimensions share the same exponent vector.
    private static bool AreDimensionsCompatible(in UnitDimension a, in UnitDimension b) =>
        a.Length == b.Length && a.Mass == b.Mass && a.Time == b.Time &&
        a.Current == b.Current && a.Temperature == b.Temperature && a.Amount == b.Amount &&
        a.Luminosity == b.Luminosity && a.Angle == b.Angle && a.Data == b.Data;

    // Human-readable category name for a dimension, used in mismatch messages.
    // Returns empty string for compound/uncategorised dimensions; use
    // <see cref="CategoryPrefix"/> when embedding in a format string.
    private static string DimensionCategory(in UnitDimension dim)
    {
        // Single-base dimensions have a recognised name.
        if (dim.Length == 1 && IsOnlyLength(dim)) { return "length"; }
        if (dim.Mass == 1 && IsOnlyMass(dim)) { return "mass"; }
        if (dim.Time == 1 && IsOnlyTime(dim)) { return "time"; }
        if (dim.Current == 1 && IsOnlyCurrent(dim)) { return "electric current"; }
        if (dim.Temperature == 1 && IsOnlyTemperature(dim)) { return "temperature"; }
        if (dim.Amount == 1 && IsOnlyAmount(dim)) { return "amount"; }
        if (dim.Luminosity == 1 && IsOnlyLuminosity(dim)) { return "luminosity"; }

        // Compound or uncategorised: no category name, bracket summary suffices.
        return string.Empty;
    }

    // Returns "<category> " (with trailing space) when a category name exists,
    // or "" when the dimension is compound/uncategorised. Use this in format
    // strings immediately before the bracket summary to avoid double spaces.
    private static string CategoryPrefix(in UnitDimension dim)
    {
        var cat = DimensionCategory(dim);
        return cat.Length > 0 ? cat + " " : string.Empty;
    }

    private static bool IsOnlyLength(in UnitDimension d) =>
        d.Mass == 0 && d.Time == 0 && d.Current == 0 && d.Temperature == 0 &&
        d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyMass(in UnitDimension d) =>
        d.Length == 0 && d.Time == 0 && d.Current == 0 && d.Temperature == 0 &&
        d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyTime(in UnitDimension d) =>
        d.Length == 0 && d.Mass == 0 && d.Current == 0 && d.Temperature == 0 &&
        d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyCurrent(in UnitDimension d) =>
        d.Length == 0 && d.Mass == 0 && d.Time == 0 && d.Temperature == 0 &&
        d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyTemperature(in UnitDimension d) =>
        d.Length == 0 && d.Mass == 0 && d.Time == 0 && d.Current == 0 &&
        d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyAmount(in UnitDimension d) =>
        d.Length == 0 && d.Mass == 0 && d.Time == 0 && d.Current == 0 &&
        d.Temperature == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyLuminosity(in UnitDimension d) =>
        d.Length == 0 && d.Mass == 0 && d.Time == 0 && d.Current == 0 &&
        d.Temperature == 0 && d.Amount == 0 && d.Angle == 0 && d.Data == 0;
}
