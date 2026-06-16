namespace Calc.Core.Evaluation;

/// <summary>
/// Shared numeric helpers used by both <see cref="Evaluator"/> and
/// <see cref="Calc.Core.Functions.BuiltinFunctions"/>. All members are
/// pure functions with no I/O dependencies (Calc.Core boundary).
/// </summary>
internal static class MathHelpers
{
    /// <summary>
    /// The epsilon used when snapping a double component to the nearest integer.
    /// Set to 1e-10: well inside the relative error of <see langword="double"/>
    /// trig functions (≈ 1 ULP ≈ 2.2e-16 × value) while large enough to catch
    /// practical arithmetic noise for reasonable magnitudes.
    /// </summary>
    internal const double SnapEpsilon = 1e-10;

    /// <summary>
    /// Snap a double-precision value to the nearest <see langword="decimal"/>
    /// integer when the value is within <see cref="SnapEpsilon"/> of that integer.
    /// This prevents floating-point noise (e.g. <c>6.1e-17</c> from
    /// <c>sqrt(-1)</c> via polar form) from appearing in formatted output.
    /// </summary>
    /// <param name="value">The double value to snap.</param>
    /// <returns>
    /// The nearest integer as a <see langword="decimal"/> if within epsilon;
    /// otherwise <paramref name="value"/> cast to <see langword="decimal"/>.
    /// </returns>
    internal static decimal SnapToInteger(double value)
    {
        var rounded = Math.Round(value);
        return Math.Abs(value - rounded) < SnapEpsilon ? (decimal)rounded : (decimal)value;
    }
}
