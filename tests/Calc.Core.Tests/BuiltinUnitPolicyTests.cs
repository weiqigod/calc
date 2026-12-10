using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Functions;

namespace Calc.Core.Tests;

/// <summary>
/// Unit policy audit for every built-in function. The README promises that a
/// dimensional mistake is "an error, not a silent bug", so each built-in must make
/// an explicit, tested decision about unit-bearing input. It can:
/// <list type="bullet">
///   <item><b>preserve</b> the unit (<c>abs</c>, <c>floor</c>, <c>sort</c>, <c>mean</c>),</item>
///   <item><b>transform</b> it algebraically (<c>sqrt</c> halves exponents, <c>det</c> raises to n),</item>
///   <item><b>return a dimensionless value</b> by definition (<c>sign</c>, <c>length</c>, <c>atan2</c>),</item>
///   <item><b>convert compatible units first</b> when it combines several arguments (<c>hypot</c>, <c>min</c>), or</item>
///   <item><b>reject</b> the input with <see cref="ErrorKind.UnitMismatch"/>.</item>
/// </list>
/// Silently dropping the unit, or comparing raw magnitudes of <c>m</c> and <c>cm</c>,
/// is never an acceptable outcome.
/// <para>
/// <see cref="EveryBuiltin_HasAnExplicitUnitPolicy"/> enumerates
/// <see cref="BuiltinFunctions.Names"/>, so adding a built-in without deciding its
/// unit behaviour here fails the build.
/// </para>
/// <para>
/// Results whose numeric formatting depends on the implementation (float promotion
/// after a unit conversion) are pinned through <c>=&gt; unit</c>, which always
/// renders a float. A dimensionless result therefore fails loudly with
/// <c>unit-mismatch</c> instead of passing by accident.
/// </para>
/// </summary>
public sealed class BuiltinUnitPolicyTests
{
    private const string V = "([3,1,2] m)";
    private const string M = "([1,2;3,4] m)";

    /// <summary>Default-mode cases where the built-in accepts unit-bearing input.</summary>
    public static readonly TheoryData<string, string, string> Accepts = new()
    {
        // ── elementary ────────────────────────────────────────────────────────
        // sqrt/cbrt are x^(1/2), x^(1/3): exponents divide when they divide evenly
        // (stdev already does this for variance's squared unit).
        { "sqrt", "sqrt (4 m^2)", "2 m" },
        { "sqrt", "sqrt (9 m^2/s^2)", "3 m/s" },
        { "cbrt", "cbrt (8 m^3)", "2 m" },
        { "abs", "abs (-3 m)", "3 m" },
        // sign is -1/0/1 by definition: dimensionless.
        { "sign", "sign (-3 m)", "-1" },
        // floor/ceil preserve the unit, consistent with round.
        { "floor", "floor (2.5 m)", "2 m" },
        { "ceil", "ceil (2.5 m)", "3 m" },
        { "round", "round (2.567 m)", "3 m" },
        { "round", "round (2.567 m) 1", "2.6 m" },

        // ── trig / exp / log (default mode) ──────────────────────────────────
        // Spec §12: only --strict requires a dimensionless argument, so the
        // default mode accepts and uses the magnitude. Strict cases are below.
        { "sin", "sin (90 deg)", "1" },
        { "sin", "sin (1 m)", "0.841470984808" },
        { "cos", "cos (1 m)", "0.540302305868" },
        { "tan", "tan (1 m)", "1.55740772465" },
        { "asin", "asin (0.5 m)", "0.523598775598" },
        { "acos", "acos (0.5 m)", "1.0471975512" },
        { "atan", "atan (1 m)", "0.785398163397" },
        { "exp", "exp (1 m)", "2.71828182846" },
        { "ln", "ln (1 m)", "0" },
        { "log", "log (10 m)", "1" },
        { "log10", "log10 (10 m)", "1" },

        // ── multi-argument math: convert compatible units before combining ───
        // atan2 is a ratio y/x, so it is dimensionless and must be scale-invariant.
        { "atan2", "atan2 (1 m) (1 m)", "0.785398163397" },
        { "atan2", "atan2 (1 m) (100 cm)", "0.785398163397" },
        { "hypot", "(hypot (3 m) (4 m)) => m", "5.0 m" },
        { "hypot", "(hypot (3 m) (400 cm)) => m", "5.0 m" },
        { "clamp", "clamp (5 m) (1 m) (3 m)", "3 m" },
        { "clamp", "(clamp (5 m) (100 cm) (300 cm)) => m", "3.0 m" },
        { "lerp", "(lerp (0 m) (10 m) 0.5) => m", "5.0 m" },
        { "lerp", "(lerp (0 m) (1000 cm) 0.5) => m", "5.0 m" },
        { "rem", "(rem (7 m) (3 m)) => m", "1.0 m" },
        { "rem", "(rem (7 m) (300 cm)) => m", "1.0 m" },

        // ── temperature ──────────────────────────────────────────────────────
        { "toK", "toK (0 degC)", "273.15 K" },
        { "toCelsius", "toCelsius (273.15 K)", "0 degC" },
        { "toFahrenheit", "toFahrenheit (0 degC)", "32 degF" },

        // ── collections: structure-only operations preserve the container unit ─
        { "transpose", $"transpose {M}", "[1, 3; 2, 4] m" },
        { "shape", $"shape {V}", "[3]" },
        { "length", $"length {V}", "3" },
        { "first", $"first {V}", "3 m" },
        { "last", $"last {V}", "2 m" },
        { "reverse", $"reverse {V}", "[2, 1, 3] m" },
        { "take", $"take 2 {V}", "[3, 1] m" },
        { "drop", $"drop 1 {V}", "[1, 2] m" },
        { "sort", $"sort {V}", "[1, 2, 3] m" },
        { "unique", "unique ([1,1,2] m)", "[1, 2] m" },
        { "zip", $"zip {V} ([4,5,6] s)", "[3 m, 4 s; 1 m, 5 s; 2 m, 6 s]" },
        { "flatten", $"flatten {M}", "[1, 2, 3, 4] m" },
        // contains is membership by ==, so it converts compatible units.
        { "contains", $"contains {V} (1 m)", "true" },
        { "contains", $"contains {V} (100 cm)", "true" },
        { "contains", $"contains {V} (5 m)", "false" },

        // ── linear algebra: units transform algebraically ────────────────────
        { "det", $"det {M}", "-2.0 m^2" },
        { "inv", $"inv {M}", "[-2, 1; 1.5, -0.5] m^-1" },
        { "norm", "norm ([3,4] m)", "5.0 m" },
        { "dot", "dot ([1,2] m) ([3,4] s)", "11 m*s" },
        { "dot", "(dot ([1,2] m) ([300,400] cm)) => m^2", "11.0 m^2" },
        { "cross", "cross ([1,0,0] m) ([0,1,0] s)", "[0, 0, 1] m*s" },
        // A x = b with A in m and b in N gives x in N/m.
        { "solve", "solve ([2,1;5,3] m) ([4,7] N)", "[5, -6] N/m" },

        // ── calculus ─────────────────────────────────────────────────────────
        { "trapz", "trapz ([0, 1, 2] s) ([0, 5, 10] m/s)", "10 m" },
        { "trapz", "trapz ([0, 2] m) ([0, 10] N)", "10 J" },

        // ── statistics ───────────────────────────────────────────────────────
        { "sum", $"sum {V}", "6 m" },
        { "mean", $"mean {V}", "2 m" },
        { "count", $"count {V}", "3" },
        { "min", $"min {V}", "1 m" },
        { "min", "min (1 m) (50 cm)", "50 cm" },
        { "max", $"max {V}", "3 m" },
        { "max", "max (1 m) (50 cm)", "1 m" },
        { "median", $"median {V}", "2 m" },
        { "variance", $"variance {V}", "1 m^2" },
        { "stdev", $"stdev {V}", "1 m" },
        { "nansum", $"nansum {V}", "6 m" },
        { "nanmean", $"nanmean {V}", "2 m" },
        { "nanmedian", $"nanmedian {V}", "2 m" },
        { "nanstdev", $"nanstdev {V}", "1 m" },

        // ── construction ─────────────────────────────────────────────────────
        { "linspace", "linspace (0 m) (1 m) 3", "[0, 0.5, 1] m" },
        { "linspace", "(linspace (0 m) (100 cm) 3) => cm", "[0, 50, 100] cm" },

        // ── Phase 6: complex dissection & polar forms ────────────────────────
        { "re", "re ((3+4i) Ohm)", "3 Ohm" },
        { "re", "re (5 m)", "5 m" },
        { "im", "im ((3+4i) Ohm)", "4 Ohm" },
        { "im", "im (5 m)", "0 m" },
        { "conj", "conj ((3+4i) Ohm)", "(3-4i) Ohm" },
        { "arg", "arg ((1+1i) Ohm)", "0.785398163397" },
        { "polar", "polar (5 Ohm) (90 deg)", "(0+5i) Ohm" },

        // ── Phase 6: rounding & Euclidean modulo ─────────────────────────────
        { "trunc", "trunc (3.7 m)", "3 m" },
        { "fract", "fract (3.7 m)", "0.7 m" },
        { "mod", "(mod (-1 m) (300 cm)) => m", "2.0 m" },

        // ── Phase 6: extended descriptive & bivariate statistics ─────────────
        { "percentile", $"percentile 50 {V}", "2 m" },
        { "quantile", $"quantile 0.5 {V}", "2 m" },
        { "iqr", $"iqr {V}", "1 m" },
        { "cov", "cov ([1,2,3] m) ([2,4,6] s)", "2 m*s" },
        { "corr", "corr ([1,2,3] m) ([2,4,6] s)", "1" },
        { "cumsum", $"cumsum {V}", "[3, 4, 6] m" },
        { "diff", $"diff {V}", "[-2, 1] m" },
        { "weightedMean", "weightedMean ([1,3] kg) ([1,3] m)", "2.5 m" },
        // ── Phase 9: records & PRNG ──────────────────────────────────────────
        { "keys", "keys { a: 1 m, b: 2 s }", "[a, b]" },
        { "randUniform", "(randUniform 1 (5 m) (500 cm)) => m", "[5] m" },

        // ── Phase 8: linear algebra, polynomials & signal processing ─────────
        { "trace", $"trace {M}", "5 m" },
        { "diag", "diag ([2, 3] m)", "[2, 0; 0, 3] m" },
        { "diag", $"diag {M}", "[1, 4] m" },
        { "outer", "outer ([1, 2] N) ([3, 4] m)", "[3, 4; 6, 8] J" },
        { "hstack", "hstack ([1; 2] m) ([300; 400] cm)", "[1, 3; 2, 4] m" },
        { "vstack", "vstack ([1, 2] m) ([300, 400] cm)", "[1, 2; 3, 4] m" },
        { "submatrix", $"submatrix {M} 0 1 0 2", "[1, 2] m" },
        { "norm", "norm ([3, 0; 0, 4] m)", "5.0 m" },
        { "qr", "(qr ([3, 0; 0, 4] m)).r", "[3, 0; 0, 4] m" },
        { "chol", "chol ([4, 0; 0, 9] m^2)", "[2, 0; 0, 3] m" },
        { "lstsq", "lstsq ([2, 0; 0, 4] s) ([6, 8] m)", "[3, 2] m/s" },
        { "eigvals", "eigvals ([3, 0; 0, 1] N)", "[3, 1] N" },
        { "eig", "(eig ([3, 0; 0, 1] N)).values", "[3, 1] N" },
        { "svd", "(svd ([5, 0; 0, 2] m)).s", "[5, 2] m" },
        { "pinv", "pinv ([2, 0; 0, 4] m)", "[0.5, 0; 0, 0.25] m^-1" },
        { "rank", $"rank {M}", "2" },
        { "cond", "cond ([10, 0; 0, 2] m)", "5" },
        { "conjTranspose", "conjTranspose ([1+2i, 3; 4, 5-6i] Ohm)", "[1-2i, 4; 3, 5+6i] Ohm" },
        { "ctranspose", "ctranspose ([1+2i, 3; 4, 5-6i] Ohm)", "[1-2i, 4; 3, 5+6i] Ohm" },
        { "polyval", "polyval ([1, 0, 1] V) 2", "5 V" },
        { "polyder", "polyder ([1, 2, 3] m)", "[2, 2] m" },
        { "polyint", "polyint ([3, 2, 1] m)", "[1, 1, 1, 0] m" },
        { "polyroots", "polyroots ([1, -3, 2] m)", "[2, 1]" },
        { "polyfit", "polyfit [0, 1, 2] ([1, 3, 5] m) 1", "[2, 1] m" },
        { "fft", "fft ([1, 1, 1, 1] V)", "[4, 0, 0, 0] V" },
        { "ifft", "ifft ([4, 0, 0, 0] V)", "[1, 1, 1, 1] V" },
        { "fftfreq", "fftfreq 4 (0.25 s)", "[0, 1, -2, -1] Hz" },
        { "convolve", "convolve ([1, 2] V) ([3, 4] A)", "[3, 10, 8] W" },

        // ── Phase 11: uncertainty propagation ────────────────────────────────
        { "pm", "pm (10 m) (5 cm)", "10 ± 0.05 m" },
        { "pm", "pm 10 (0.1 m)", "10 ± 0.1 m" },
        { "nominal", "nominal (10 +- 0.1 m)", "10 m" },
        { "uncertainty", "uncertainty (10 +- 0.1 m)", "0.1 m" },
        { "relErr", "relErr (10 +- 0.1 m)", "0.01" },
    };

    /// <summary>Default-mode cases where the built-in must reject unit-bearing input.</summary>
    public static readonly TheoryData<string, string, ErrorKind> Rejects = new()
    {
        // Odd exponents cannot be halved: mirrors (4 m)^0.5 → unit-mismatch.
        { "sqrt", "sqrt (4 m)", ErrorKind.UnitMismatch },
        { "cbrt", "cbrt (8 m)", ErrorKind.UnitMismatch },
        // Decimal places are a count, not a quantity.
        { "round", "round (2.567 m) (1 m)", ErrorKind.UnitMismatch },

        // Incompatible dimensions in a multi-argument function.
        { "atan2", "atan2 (1 m) (1 s)", ErrorKind.UnitMismatch },
        { "hypot", "hypot (3 m) (4 s)", ErrorKind.UnitMismatch },
        { "clamp", "clamp (5 m) 1 3", ErrorKind.UnitMismatch },
        { "clamp", "clamp (5 m) (1 s) (3 s)", ErrorKind.UnitMismatch },
        { "lerp", "lerp (0 m) (10 s) 0.5", ErrorKind.UnitMismatch },
        { "lerp", "lerp (0 m) (10 m) (0.5 s)", ErrorKind.UnitMismatch },
        { "rem", "rem (7 m) (3 s)", ErrorKind.UnitMismatch },
        { "min", "min (1 m) (5 s)", ErrorKind.UnitMismatch },
        { "max", "max (1 m) (5 s)", ErrorKind.UnitMismatch },
        { "linspace", "linspace (0 m) (1 s) 3", ErrorKind.UnitMismatch },
        // Spec §12: comparing incompatible dimensions raises unit-mismatch.
        { "contains", $"contains {V} (1 s)", ErrorKind.UnitMismatch },
        { "contains", $"contains {V} 1", ErrorKind.UnitMismatch },

        // Integer-domain functions: a quantity is not an integer.
        { "gcd", "gcd (6 m) (4 m)", ErrorKind.UnitMismatch },
        { "lcm", "lcm (6 m) (4 m)", ErrorKind.UnitMismatch },
        { "factorial", "factorial (3 m)", ErrorKind.UnitMismatch },
        { "nCr", "nCr (5 m) 2", ErrorKind.UnitMismatch },
        { "nPr", "nPr (5 m) 2", ErrorKind.UnitMismatch },

        // Counts and sizes are dimensionless.
        { "take", $"take (2 m) {V}", ErrorKind.UnitMismatch },
        { "drop", $"drop (1 m) {V}", ErrorKind.UnitMismatch },
        { "zeros", "zeros (3 m)", ErrorKind.UnitMismatch },
        { "ones", "ones (3 m)", ErrorKind.UnitMismatch },
        { "identity", "identity (2 m)", ErrorKind.UnitMismatch },
        { "linspace", "linspace 0 1 (3 m)", ErrorKind.UnitMismatch },

        // Temperature conversions accept absolute temperatures only.
        { "toK", "toK (5 m)", ErrorKind.UnitMismatch },
        { "toCelsius", "toCelsius (5 m)", ErrorKind.UnitMismatch },
        { "toFahrenheit", "toFahrenheit (5 m)", ErrorKind.UnitMismatch },

        // Boolean aggregation: the element type is wrong before units matter.
        { "any", $"any {V}", ErrorKind.Type },
        { "all", $"all {V}", ErrorKind.Type },

        // ── Phase 6: dimensionless-only functions ────────────────────────────
        { "polar", "polar 5 (1 m)", ErrorKind.UnitMismatch },
        { "sinh", "sinh (1 m)", ErrorKind.UnitMismatch },
        { "cosh", "cosh (1 m)", ErrorKind.UnitMismatch },
        { "tanh", "tanh (1 m)", ErrorKind.UnitMismatch },
        { "asinh", "asinh (1 m)", ErrorKind.UnitMismatch },
        { "acosh", "acosh (2 m)", ErrorKind.UnitMismatch },
        { "atanh", "atanh (0.5 m)", ErrorKind.UnitMismatch },
        { "log2", "log2 (8 m)", ErrorKind.UnitMismatch },
        { "logb", "logb (2 m) 8", ErrorKind.UnitMismatch },
        { "logb", "logb 2 (8 m)", ErrorKind.UnitMismatch },
        { "mod", "mod (7 m) (3 s)", ErrorKind.UnitMismatch },
        { "gamma", "gamma (5 m)", ErrorKind.UnitMismatch },
        { "lgamma", "lgamma (5 m)", ErrorKind.UnitMismatch },
        { "erf", "erf (1 m)", ErrorKind.UnitMismatch },
        { "erfc", "erfc (1 m)", ErrorKind.UnitMismatch },
        { "beta", "beta (2 m) 3", ErrorKind.UnitMismatch },
        { "bitAnd", "bitAnd (5 m) 3", ErrorKind.UnitMismatch },
        { "bitOr", "bitOr (5 m) 3", ErrorKind.UnitMismatch },
        { "bitXor", "bitXor (5 m) 3", ErrorKind.UnitMismatch },
        { "bitNot", "bitNot (5 m)", ErrorKind.UnitMismatch },
        { "shl", "shl (1 m) 2", ErrorKind.UnitMismatch },
        { "shr", "shr (4 m) 1", ErrorKind.UnitMismatch },
        { "popcount", "popcount (5 m)", ErrorKind.UnitMismatch },
        { "percentile", $"percentile (50 m) {V}", ErrorKind.UnitMismatch },
        { "quantile", $"quantile (0.5 m) {V}", ErrorKind.UnitMismatch },
        { "normPdf", "normPdf (0 m) 0 1", ErrorKind.UnitMismatch },
        { "normCdf", "normCdf (0 m) 0 1", ErrorKind.UnitMismatch },
        { "normInv", "normInv (0.5 m) 0 1", ErrorKind.UnitMismatch },
        { "binomPmf", "binomPmf (3 m) 10 0.5", ErrorKind.UnitMismatch },
        { "poissonPmf", "poissonPmf (3 m) 2", ErrorKind.UnitMismatch },
        { "tCdf", "tCdf (1 m) 5", ErrorKind.UnitMismatch },
        { "keys", "keys (5 m)", ErrorKind.Type },
        { "randSeed", "randSeed (42 m)", ErrorKind.UnitMismatch },
        { "rand", "rand (5 m)", ErrorKind.UnitMismatch },
        { "randUniform", "randUniform 5 (1 m) (2 s)", ErrorKind.UnitMismatch },
        { "randNorm", "randNorm 5 (1 m) (1 s)", ErrorKind.UnitMismatch },

        // ── Phase 8: unit rejections ─────────────────────────────────────────
        { "hstack", "hstack ([1; 2] m) ([3; 4] s)", ErrorKind.UnitMismatch },
        { "vstack", "vstack ([1, 2] m) ([3, 4] s)", ErrorKind.UnitMismatch },
        { "submatrix", $"submatrix {M} (0 m) 1 0 1", ErrorKind.UnitMismatch },
        { "chol", "chol ([4, 0; 0, 9] m)", ErrorKind.UnitMismatch },
        { "polyval", "polyval [1, 0, 1] (2 m)", ErrorKind.UnitMismatch },
        { "polyfit", "polyfit ([0, 1, 2] s) [1, 3, 5] 1", ErrorKind.UnitMismatch },
        { "polyfit", "polyfit [0, 1, 2] [1, 3, 5] (1 m)", ErrorKind.UnitMismatch },
        { "fftfreq", "fftfreq (4 m) (1 s)", ErrorKind.UnitMismatch },
        { "hann", "hann (5 m)", ErrorKind.UnitMismatch },
        { "hamming", "hamming (5 m)", ErrorKind.UnitMismatch },

        // ── Phase 10: plotting & SVG export unit/type policies ───────────────
        { "plotXY", "plotXY (1 m) [1, 2]", ErrorKind.Type },
        { "hist", "hist ([1, 2, 3] m) (2 m)", ErrorKind.UnitMismatch },
        { "plotMulti", "plotMulti [0, 1] [[1, 2] m, [3, 4] s]", ErrorKind.UnitMismatch },
        { "saveSvg", "saveSvg (1 m) (plotXY [0, 1] [0, 1])", ErrorKind.Type },

        // ── Phase 11: uncertainty unit rejections ────────────────────────────
        { "pm", "pm (10 m) (0.1 s)", ErrorKind.UnitMismatch },
        { "pm", "pm (10 m) 0.1", ErrorKind.UnitMismatch },
    };

    /// <summary>Spec §12 "Strict Mode": transcendental functions need dimensionless input.</summary>
    public static readonly TheoryData<string, string, ErrorKind> StrictRejects = new()
    {
        { "sin", "sin (0.5 m)", ErrorKind.UnitMismatch },
        { "cos", "cos (0.5 m)", ErrorKind.UnitMismatch },
        { "tan", "tan (0.5 m)", ErrorKind.UnitMismatch },
        { "asin", "asin (0.5 m)", ErrorKind.UnitMismatch },
        { "acos", "acos (0.5 m)", ErrorKind.UnitMismatch },
        { "atan", "atan (0.5 m)", ErrorKind.UnitMismatch },
        { "exp", "exp (0.5 m)", ErrorKind.UnitMismatch },
        { "ln", "ln (0.5 m)", ErrorKind.UnitMismatch },
        { "log", "log (0.5 m)", ErrorKind.UnitMismatch },
        { "log10", "log10 (0.5 m)", ErrorKind.UnitMismatch },
    };

    /// <summary>
    /// <c>contains</c> is defined as membership by <c>==</c>, so equality must honour
    /// spec §12 "Comparisons with Units" the same way the ordering operators do.
    /// </summary>
    public static readonly TheoryData<string, string> EqualityAccepts = new()
    {
        { "1 m == 100 cm", "true" },
        { "1 m != 100 cm", "false" },
        { "1 m == 1 m", "true" },
        { "1 m == 2 m", "false" },
    };

    /// <summary>Equality across incompatible dimensions, mirroring <c>1 m &lt; 1 s</c>.</summary>
    public static readonly TheoryData<string> EqualityRejects = new()
    {
        "1 m == 1 s",
        "1 m != 1 s",
        "1 m == 1",
    };

    [Fact]
    public void EveryBuiltin_HasAnExplicitUnitPolicy()
    {
        var covered = Accepts.Select(row => (string)row[0])
            .Concat(Rejects.Select(row => (string)row[0]))
            .ToHashSet(StringComparer.Ordinal);

        var missing = BuiltinFunctions.Names
            .Where(name => !covered.Contains(name))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            missing.Length == 0,
            "built-ins with no unit policy in BuiltinUnitPolicyTests: "
            + string.Join(", ", missing));
    }

    [Fact]
    public void PolicyTables_NameOnlyRealBuiltins_AndCallThem()
    {
        var rows = Accepts.Select(row => ((string)row[0], (string)row[1]))
            .Concat(Rejects.Select(row => ((string)row[0], (string)row[1])))
            .Concat(StrictRejects.Select(row => ((string)row[0], (string)row[1])));

        foreach (var (name, source) in rows)
        {
            Assert.True(BuiltinFunctions.IsBuiltin(name), $"'{name}' is not a built-in");
            Assert.Contains(name + " ", source, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Accepts))]
    public void Builtin_UnitBearingInput_ProducesDimensionallyCorrectResult(
        string builtin, string source, string expected)
    {
        var result = new Session().Evaluate(source);

        Assert.True(
            result.Error is null,
            $"{builtin}: '{source}' raised {result.Error?.Kind}: {result.Error?.Message}");
        Assert.Equal(expected, result.Output);
    }

    [Theory]
    [MemberData(nameof(Rejects))]
    public void Builtin_UnitBearingInput_RaisesModeledError(
        string builtin, string source, ErrorKind expected)
    {
        var result = new Session().Evaluate(source);

        Assert.True(
            result.Error is not null,
            $"{builtin}: '{source}' should raise {expected} but returned '{result.Output}'");
        Assert.Equal(expected, result.Error.Kind);
    }

    [Theory]
    [MemberData(nameof(StrictRejects))]
    public void Builtin_StrictMode_RejectsDimensionedArgument(
        string builtin, string source, ErrorKind expected)
    {
        var session = new Session();
        session.SetStrict(true);

        var result = session.Evaluate(source);

        Assert.True(
            result.Error is not null,
            $"{builtin}: '{source}' under --strict should raise {expected} but returned '{result.Output}'");
        Assert.Equal(expected, result.Error.Kind);
    }

    [Theory]
    [MemberData(nameof(EqualityAccepts))]
    public void Equality_CompatibleUnits_ConvertsBeforeComparing(string source, string expected)
    {
        var result = new Session().Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Theory]
    [MemberData(nameof(EqualityRejects))]
    public void Equality_IncompatibleDimensions_RaisesUnitMismatch(string source)
    {
        var result = new Session().Evaluate(source);

        Assert.True(
            result.Error is not null,
            $"'{source}' should raise UnitMismatch but returned '{result.Output}'");
        Assert.Equal(ErrorKind.UnitMismatch, result.Error.Kind);
    }
}
