namespace Calc.Core.Types;

/// <summary>
/// A complex number carried as two <see cref="decimal"/> components (exact
/// base-10, matching the real value model). Produced by complex literals
/// (<c>3+4i</c>, <c>5i</c>), by promotion when a real operand meets a complex
/// one, and by sqrt/power promotion of a negative real base (spec §12).
/// A zero-imaginary complex collapses to a real on display (see
/// <see cref="Calc.Core.Evaluation.ValueFormatter"/>).
/// </summary>
/// <param name="Real">The real component.</param>
/// <param name="Imaginary">The imaginary component (coefficient of <c>i</c>).</param>
public sealed record ComplexValue(decimal Real, decimal Imaginary) : CalcValue;
