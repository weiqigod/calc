namespace Calc.Core.Units;

/// <summary>
/// A unit as a dimension vector over the SI base dimensions plus a scale factor,
/// offset, and display name (engineering §2.2). Dimensionally-equal units share the
/// same exponent vector; <see cref="Scale"/> distinguishes m from km, and
/// <see cref="DisplayName"/> preserves the user's original spelling for output.
/// </summary>
public readonly record struct UnitDimension(
    int Length,
    int Mass,
    int Time,
    int Current,
    int Temperature,
    int Amount,
    int Luminosity,
    int Angle,
    int Data,
    decimal Scale,
    decimal Offset,
    string? DisplayName)
{
    /// <summary>
    /// Combines two dimensions by adding or subtracting the exponent vectors
    /// (add for multiplication, subtract for division) and adjusting the scale.
    /// <see cref="DisplayName"/> is the caller's concern — this method sets it to
    /// <see langword="null"/> on the result; callers should set it via <c>with</c>.
    /// </summary>
    /// <param name="other">The other dimension to combine with.</param>
    /// <param name="sign">+1 to multiply (add exponents), -1 to divide (subtract exponents).</param>
    /// <returns>The combined dimension.</returns>
    public UnitDimension Combine(UnitDimension other, int sign) => new(
        Length: Length + sign * other.Length,
        Mass: Mass + sign * other.Mass,
        Time: Time + sign * other.Time,
        Current: Current + sign * other.Current,
        Temperature: Temperature + sign * other.Temperature,
        Amount: Amount + sign * other.Amount,
        Luminosity: Luminosity + sign * other.Luminosity,
        Angle: Angle + sign * other.Angle,
        Data: Data + sign * other.Data,
        Scale: sign > 0 ? Scale * other.Scale : Scale / other.Scale,
        Offset: 0m,
        DisplayName: null);

    /// <summary>
    /// Raises this dimension to an integer power: each exponent is multiplied by
    /// <paramref name="exponent"/> and <see cref="Scale"/> is raised to that power.
    /// <see cref="DisplayName"/> is cleared; callers must set it via <c>with</c>.
    /// </summary>
    /// <param name="exponent">The integer exponent.</param>
    /// <returns>The dimension raised to the given power.</returns>
    public UnitDimension Pow(int exponent)
    {
        // Compute Scale^exponent correctly:
        //   exponent = 0  → 1
        //   exponent > 0  → start at 1, multiply Scale `exponent` times
        //   exponent < 0  → start at 1, divide by Scale `|exponent|` times
        var scale = 1m;
        var absExp = Math.Abs(exponent);
        for (var i = 0; i < absExp; i++)
        {
            scale = exponent > 0 ? scale * Scale : scale / Scale;
        }

        return new(
            Length: Length * exponent,
            Mass: Mass * exponent,
            Time: Time * exponent,
            Current: Current * exponent,
            Temperature: Temperature * exponent,
            Amount: Amount * exponent,
            Luminosity: Luminosity * exponent,
            Angle: Angle * exponent,
            Data: Data * exponent,
            Scale: scale,
            Offset: 0m,
            DisplayName: null);
    }
}
