using System.Collections.Generic;
using System.Collections.Immutable;
using Calc.Core.Errors;

namespace Calc.Core.Functions;

/// <summary>
/// The set of higher-order built-ins (<c>map</c>, <c>filter</c>, <c>reduce</c>,
/// <c>zipWith</c>, <c>sortBy</c>, plus Phase 7 numerical calculus, root-finding, and ODE
/// solvers: <c>deriv</c>, <c>deriv2</c>, <c>grad</c>, <c>integrate</c>, <c>root</c>,
/// <c>minimize</c>, <c>fsolve</c>, <c>rk4</c>, <c>rk4Trace</c>, <c>ode</c>) that accept
/// function arguments. The evaluator dispatches these names via callable binding so
/// lambdas, user functions, closures, builtins, and record-field callables all work.
/// Recognized but NOT reserved — shadowable (spec §1578). Zero I/O.
/// </summary>
public static class HigherOrderFunctions
{
    private static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "map", "filter", "reduce", "zipWith", "sortBy",
            "deriv", "deriv2", "grad", "integrate",
            "root", "minimize", "fsolve",
            "rk4", "rk4Trace", "ode",
            "plot", "semilogx", "loglog", "bode",
            "autodiff", "adGrad", "adJacobian",
        };

    private static readonly IReadOnlyDictionary<string, BuiltinFunctions.BuiltinInfo> Info =
        new Dictionary<string, BuiltinFunctions.BuiltinInfo>(StringComparer.Ordinal)
        {
            ["map"] = new("2", "Applies fn to each element of vec or matrix and returns a new collection.",
                new(["fn", "coll"], 2), "higher-order"),
            ["filter"] = new("2", "Returns elements of vec for which predicate pred evaluates to true.",
                new(["pred", "vec"], 2), "higher-order"),
            ["reduce"] = new("3", "Folds vec left-to-right starting from init using binary function fn.",
                new(["fn", "init", "vec"], 3), "higher-order"),
            ["zipWith"] = new("3", "Combines corresponding elements of equal-length vectors a and b using binary function fn.",
                new(["fn", "a", "b"], 3), "higher-order"),
            ["sortBy"] = new("2", "Returns vec sorted ascending by the key computed via keyFn.",
                new(["keyFn", "vec"], 2), "higher-order"),
            ["deriv"] = new("2", "Numerical first derivative f'(x) via Richardson-extrapolated central differences. Preserves units (U/V).",
                new(["f", "x"], 2), "calculus"),
            ["deriv2"] = new("2", "Numerical second derivative f''(x) via Richardson-extrapolated central differences. Preserves units (U/V^2).",
                new(["f", "x"], 2), "calculus"),
            ["grad"] = new("2", "Numerical gradient vector ∇f(v0) of a scalar function at vector v0. Preserves units (U/V).",
                new(["f", "v0"], 2), "calculus"),
            ["integrate"] = new("3", "Definite integral ∫_a^b f(x) dx via adaptive Gauss-Kronrod G7/K15 quadrature. Preserves units (U*V).",
                new(["f", "a", "b"], 3), "calculus"),
            ["root"] = new("3", "Finds a root of f(x) = 0 on bracket [a, b] via Brent's method (requires opposite signs at endpoints). Preserves units.",
                new(["f", "a", "b"], 3), "calculus"),
            ["minimize"] = new("3", "Finds a local minimizer of f(x) on [a, b] via Brent's golden-section/parabolic search. Preserves units.",
                new(["f", "a", "b"], 3), "calculus"),
            ["fsolve"] = new("2", "Solves scalar or vector nonlinear equation F(x) = 0 from initial guess x0 via damped Newton iteration. Preserves units.",
                new(["f", "x0"], 2), "calculus"),
            ["rk4"] = new("5", "Integrates y' = f(t, y) from t0 to t1 in fixed RK4 steps (scalar or vector y0) and returns final state y(t1).",
                new(["f", "t0", "y0", "t1", "steps"], 5), "calculus"),
            ["rk4Trace"] = new("5", "Integrates y' = f(t, y) from t0 to t1 in fixed RK4 steps and returns trajectory record { t, y }.",
                new(["f", "t0", "y0", "t1", "steps"], 5), "calculus"),
            ["ode"] = new("4", "Adaptive Dormand-Prince RK45 solver for scalar or coupled vector ODEs y' = f(t, y) on [t0, t1]; returns { t, y }.",
                new(["f", "t0", "y0", "t1"], 4), "calculus"),
            ["plot"] = new("3", "Samples f(x) linearly across [a, b] and renders a high-resolution Unicode Braille / SVG plot. Preserves axis units.",
                new(["f", "a", "b"], 3), "plotting"),
            ["semilogx"] = new("3", "Samples f(x) logarithmically on X across [a, b] (a > 0) and renders a semilog-X plot. Preserves axis units.",
                new(["f", "a", "b"], 3), "plotting"),
            ["loglog"] = new("3", "Samples positive f(x) logarithmically on both X and Y across [a, b] (a > 0). Preserves axis units.",
                new(["f", "a", "b"], 3), "plotting"),
            ["bode"] = new("3", "Evaluates transfer function H(f) across [fMin, fMax] and renders a 2-panel Bode plot (Magnitude dB + unwrapped Phase deg).",
                new(["H", "fMin", "fMax"], 3), "plotting"),
            ["autodiff"] = new("2", "Forward-mode automatic differentiation of f at x; returns { value, deriv } to full decimal precision with units (U/V).",
                new(["f", "x"], 2), "calculus"),
            ["adGrad"] = new("2", "Exact forward-mode gradient vector ∇f(v0) of a scalar function at vector v0 with units (U/V).",
                new(["f", "v0"], 2), "calculus"),
            ["adJacobian"] = new("2", "Exact forward-mode Jacobian matrix J[i, j] = ∂f_i/∂v_j of vector function f at vector v0 with units (U/V).",
                new(["f", "v0"], 2), "calculus"),
        };

    /// <summary>Whether <paramref name="name"/> is a higher-order built-in.</summary>
    public static bool IsHigherOrder(string name) => All.Contains(name);

    /// <summary>The higher-order built-in names (for did-you-mean and tests).</summary>
    public static IEnumerable<string> Names => All;

    /// <summary>Looks up display metadata for a higher-order built-in.</summary>
    /// <param name="name">The higher-order built-in name.</param>
    /// <param name="info">The metadata on success, or <see langword="null"/> on failure.</param>
    /// <returns><see langword="true"/> when <paramref name="name"/> is a higher-order built-in.</returns>
    public static bool TryGetInfo(string name, out BuiltinFunctions.BuiltinInfo info) =>
        Info.TryGetValue(name, out info!);

    /// <summary>Renders the call signature of a higher-order built-in, e.g. <c>ode(f, t0, y0, t1)</c>.</summary>
    /// <param name="name">The higher-order built-in name.</param>
    /// <returns>The rendered signature string.</returns>
    public static string RenderSignature(string name)
    {
        if (!Info.TryGetValue(name, out var entry))
        {
            throw new InvalidOperationException($"'{name}' is not a higher-order built-in");
        }

        var args = string.Join(", ", entry.Signature.Parameters);
        return $"{name}({args})";
    }

    /// <summary>Returns the nearest higher-order built-in name within Levenshtein distance 2, or null.</summary>
    /// <param name="name">The name typed by the user.</param>
    public static string? ClosestHigherOrder(string name) =>
        StringDistance.ClosestMatch(name, All);
}
