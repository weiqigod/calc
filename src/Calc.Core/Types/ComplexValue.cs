namespace Calc.Core.Types;

/// <summary>
/// A complex number carried as two <see cref="decimal"/> compatibility components.
/// When the float64 engine is active, <paramref name="Binary64Real"/> and
/// <paramref name="Binary64Imaginary"/> are authoritative, matching the dual
/// representation used by <see cref="ScalarValue"/>. Produced by complex literals
/// (<c>3+4i</c>, <c>5i</c>), by promotion when a real operand meets a complex
/// one, and by sqrt/power promotion of a negative real base (spec §12).
/// A zero-imaginary complex collapses to a real on display (see
/// <see cref="Calc.Core.Evaluation.ValueFormatter"/>).
/// </summary>
/// <param name="Real">The real component.</param>
/// <param name="Imaginary">The imaginary component (coefficient of <c>i</c>).</param>
/// <param name="Binary64Real">The authoritative binary64 real component, when present.</param>
/// <param name="Binary64Imaginary">The authoritative binary64 imaginary component, when present.</param>
public sealed record ComplexValue(
    decimal Real,
    decimal Imaginary,
    double? Binary64Real = null,
    double? Binary64Imaginary = null) : CalcValue;
