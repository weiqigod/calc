namespace Calc.Core.Types;

/// <summary>
/// Internal forward-mode automatic differentiation dual number
/// <c>a + bε</c> (<c>ε² = 0</c>), carrying an optional physical unit dimension.
/// Flows transparently through arithmetic, elementary built-ins, <c>let</c>
/// bindings, closures, conditionals, vectors, and matrices during
/// <c>autodiff</c>, <c>adGrad</c>, and <c>adJacobian</c> evaluation.
/// </summary>
/// <param name="Value">Primal value in the default 28-digit decimal engine.</param>
/// <param name="Deriv">First-order tangent (derivative) in the decimal engine.</param>
/// <param name="Binary64Value">Authoritative IEEE-754 binary64 primal value when <c>--float64</c> is active.</param>
/// <param name="Binary64Deriv">Authoritative IEEE-754 binary64 tangent when <c>--float64</c> is active.</param>
internal sealed record DualValue(
    decimal Value,
    decimal Deriv,
    double? Binary64Value = null,
    double? Binary64Deriv = null) : CalcValue;
