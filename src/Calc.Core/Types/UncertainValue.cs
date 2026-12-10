namespace Calc.Core.Types;

/// <summary>
/// A first-class real measurement with independent first-order Gaussian uncertainty
/// <c>v ± σ</c> (<c>σ ≥ 0</c>), optionally carrying a physical <see cref="CalcValue.Unit"/>.
/// Propagates through arithmetic, unit conversions, and differentiable built-in
/// functions via quadrature of first-order partial derivatives.
/// </summary>
/// <param name="Value">Nominal value in the default 28-digit decimal engine.</param>
/// <param name="Error">Non-negative absolute uncertainty (<c>σ ≥ 0</c>) in the decimal engine.</param>
/// <param name="IsFloat">Whether the nominal value is float-origin.</param>
/// <param name="Binary64Value">Authoritative IEEE-754 binary64 nominal value when <c>--float64</c> is active.</param>
/// <param name="Binary64Error">Authoritative IEEE-754 binary64 uncertainty when <c>--float64</c> is active.</param>
public sealed record UncertainValue(
    decimal Value,
    decimal Error,
    bool IsFloat = true,
    double? Binary64Value = null,
    double? Binary64Error = null) : CalcValue;
