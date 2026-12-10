using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Numerics;
using Calc.Core.Plotting;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Functions;

/// <summary>
/// The registry of built-in functions (spec §8 "Core Math Functions").
/// Keyed by name; each entry accepts the evaluated argument list and the callee
/// span (for error anchoring) and returns a <see cref="CalcValue"/>. The registry
/// owns arity validation — variadic functions (e.g. <c>round</c>) validate their
/// own argument count and raise <see cref="ErrorKind.Arity"/> on mismatch. Unary
/// functions are wrapped via <see cref="Unary"/> which enforces exactly 1 argument.
/// This type has zero I/O dependencies (Calc.Core boundary).
/// </summary>
public static partial class BuiltinFunctions
{
    private static readonly IReadOnlyDictionary<string, Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue>> Table =
        new Dictionary<string, Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue>>
        {
            // P1-009: core math unary functions
            ["sqrt"] = Unary("sqrt", Sqrt),
            ["cbrt"] = Unary("cbrt", Cbrt),
            ["abs"] = Unary("abs", Abs),
            ["sign"] = Unary("sign", Sign),
            ["floor"] = Unary("floor", Floor),
            ["ceil"] = Unary("ceil", Ceil),
            // P1-010 / P5-005: trig family — angle-aware; table entries use default Radians mode.
            // Non-Radians mode paths are handled in the Apply(name, args, span, angle) overload.
            ["sin"] = Unary("sin", (v, s) => Sin(v, s)),
            ["cos"] = Unary("cos", (v, s) => Cos(v, s)),
            ["tan"] = Unary("tan", (v, s) => Tan(v, s)),
            ["asin"] = Unary("asin", (v, s) => Asin(v, s)),
            ["acos"] = Unary("acos", (v, s) => Acos(v, s)),
            ["atan"] = Unary("atan", (v, s) => Atan(v, s)),
            // P1-010: exponential and logarithm family
            ["exp"] = Unary("exp", (v, s) => Exp(v, s)),
            ["ln"] = Unary("ln", (v, s) => Ln(v, s)),
            ["log"] = Unary("log", (arg, span) => Log10(arg, span, "log")),    // log is base-10 (spec §8)
            ["log10"] = Unary("log10", (arg, span) => Log10(arg, span, "log10")),
            // P1-010: round — variadic: 1 or 2 args
            ["round"] = Round,
            // P1-011: multi-argument math builtins
            // atan2 table entry uses default Radians; non-Radians handled in Apply overload.
            ["atan2"] = Binary("atan2", (y, x, s) => Atan2(y, x, s)),
            ["hypot"] = Binary("hypot", Hypot),
            ["clamp"] = Ternary("clamp", Clamp),
            ["lerp"] = Ternary("lerp", Lerp),
            ["gcd"] = Binary("gcd", Gcd),
            ["lcm"] = Binary("lcm", Lcm),
            ["rem"] = Binary("rem", Rem),
            // P1-012: combinatorics — non-negative integer domain, decimal-range overflow
            ["factorial"] = Unary("factorial", Factorial),
            ["nCr"] = Binary("nCr", Ncr),
            ["nPr"] = Binary("nPr", Npr),
            // P2-008: offset-aware temperature conversions (spec §6, engineering §5.6).
            ["toK"] = Unary("toK", ToKelvin),
            ["toCelsius"] = Unary("toCelsius", ToCelsius),
            ["toFahrenheit"] = Unary("toFahrenheit", ToFahrenheit),
            // P3-005: matrix / collection functions
            ["transpose"] = Unary("transpose", Transpose),
            ["shape"] = Unary("shape", Shape),
            ["length"] = Unary("length", Length),
            // P3-012: collection ops (spec §7)
            ["first"] = Unary("first", First),
            ["last"] = Unary("last", Last),
            ["reverse"] = Unary("reverse", Reverse),
            ["take"] = Binary("take", Take),
            ["drop"] = Binary("drop", Drop),
            // P3-013: collection ops (spec §7)
            ["sort"] = Unary("sort", Sort),
            // P9-002: record utilities
            ["keys"] = Unary("keys", Keys),
            ["unique"] = Unary("unique", Unique),
            ["zip"] = Binary("zip", Zip),
            ["flatten"] = Unary("flatten", Flatten),
            ["contains"] = Binary("contains", Contains),
            // P3-006: linear algebra (spec §7, engineering §12)
            ["det"] = Unary("det", Det),
            ["inv"] = Unary("inv", Inv),
            ["norm"] = Unary("norm", Norm),
            ["dot"] = Binary("dot", Dot),
            ["cross"] = Binary("cross", Cross),
            ["solve"] = Binary("solve", Solve),
            // P3-014: statistics (spec §7)
            ["sum"] = Unary("sum", Sum),
            ["mean"] = Unary("mean", (arg, span) => Mean(arg, span)),
            ["count"] = Unary("count", Count),
            ["min"] = (args, span) => MinMax(args, span, isMin: true),
            ["max"] = (args, span) => MinMax(args, span, isMin: false),
            // P3-015: statistics — median, variance, stdev (spec §7)
            ["median"] = Unary("median", (arg, span) => Median(arg, span)),
            ["variance"] = Unary("variance", Variance),
            ["stdev"] = Unary("stdev", (arg, span) => Stdev(arg, span)),
            // P3-016: NaN-skipping statistics + boolean aggregation (spec §7)
            ["nansum"] = Unary("nansum", NanSum),
            ["nanmean"] = Unary("nanmean", NanMean),
            ["nanmedian"] = Unary("nanmedian", NanMedian),
            ["nanstdev"] = Unary("nanstdev", NanStdev),
            ["any"] = Unary("any", Any),
            ["all"] = Unary("all", All),
            // P3-004: construction functions (spec §7, §17 size limits)
            ["zeros"] = Unary("zeros", Zeros),
            ["ones"] = Unary("ones", Ones),
            ["identity"] = Unary("identity", Identity),
            ["linspace"] = Ternary("linspace", Linspace),
            // P6-001: complex dissection & polar forms
            ["re"] = Unary("re", (v, s) => Re(v, s)),
            ["im"] = Unary("im", (v, s) => Im(v, s)),
            ["conj"] = Unary("conj", (v, s) => Conj(v, s)),
            ["arg"] = Unary("arg", (v, s) => Arg(v, s)),
            ["polar"] = Binary("polar", (r, t, s) => Polar(r, t, s)),
            // P6-002: hyperbolic, log2/logb, trunc/fract/mod
            ["sinh"] = Unary("sinh", (v, s) => Sinh(v, s)),
            ["cosh"] = Unary("cosh", (v, s) => Cosh(v, s)),
            ["tanh"] = Unary("tanh", (v, s) => Tanh(v, s)),
            ["asinh"] = Unary("asinh", (v, s) => Asinh(v, s)),
            ["acosh"] = Unary("acosh", (v, s) => Acosh(v, s)),
            ["atanh"] = Unary("atanh", (v, s) => Atanh(v, s)),
            ["log2"] = Unary("log2", (v, s) => Log2(v, s)),
            ["logb"] = Binary("logb", (b, x, s) => Logb(b, x, s)),
            ["trunc"] = Unary("trunc", (v, s) => Trunc(v, s)),
            ["fract"] = Unary("fract", (v, s) => Fract(v, s)),
            ["mod"] = Binary("mod", (a, b, s) => Mod(a, b, s)),
            // P6-003: special functions
            ["gamma"] = Unary("gamma", (v, s) => Gamma(v, s)),
            ["lgamma"] = Unary("lgamma", (v, s) => Lgamma(v, s)),
            ["erf"] = Unary("erf", (v, s) => Erf(v, s)),
            ["erfc"] = Unary("erfc", (v, s) => Erfc(v, s)),
            ["beta"] = Binary("beta", (a, b, s) => Beta(a, b, s)),
            // P6-004: bitwise & programmer math
            ["bitAnd"] = Binary("bitAnd", BitAnd),
            ["bitOr"] = Binary("bitOr", BitOr),
            ["bitXor"] = Binary("bitXor", BitXor),
            ["bitNot"] = Unary("bitNot", BitNot),
            ["shl"] = Binary("shl", Shl),
            ["shr"] = Binary("shr", Shr),
            ["popcount"] = Unary("popcount", Popcount),
            // P6-005: extended descriptive & bivariate statistics
            ["percentile"] = Binary("percentile", (p, v, s) => Percentile(p, v, s)),
            ["quantile"] = Binary("quantile", (q, v, s) => Quantile(q, v, s)),
            ["iqr"] = Unary("iqr", (v, s) => Iqr(v, s)),
            ["cov"] = Binary("cov", (x, y, s) => Cov(x, y, s)),
            ["corr"] = Binary("corr", (x, y, s) => Corr(x, y, s)),
            ["cumsum"] = Unary("cumsum", (v, s) => Cumsum(v, s)),
            ["diff"] = Unary("diff", (v, s) => Diff(v, s)),
            ["weightedMean"] = Binary("weightedMean", (w, v, s) => WeightedMean(w, v, s)),
            // P6-006: probability distributions
            ["normPdf"] = Ternary("normPdf", (x, mu, sigma, s) => NormPdf(x, mu, sigma, s)),
            ["normCdf"] = Ternary("normCdf", (x, mu, sigma, s) => NormCdf(x, mu, sigma, s)),
            ["normInv"] = Ternary("normInv", (p, mu, sigma, s) => NormInv(p, mu, sigma, s)),
            ["binomPmf"] = Ternary("binomPmf", (k, n, p, s) => BinomPmf(k, n, p, s)),
            ["poissonPmf"] = Binary("poissonPmf", (k, lam, s) => PoissonPmf(k, lam, s)),
            ["tCdf"] = Binary("tCdf", (x, df, s) => TCdf(x, df, s)),
            // P7-002: sampled trapezoidal quadrature
            ["trapz"] = Binary("trapz", (xs, ys, s) => Trapz(xs, ys, s)),
            // P9-004: deterministic PRNG & Monte Carlo (intercepted by Evaluator with session PrngState)
            ["randSeed"] = (args, span) => { var rng = PrngState.Default; return RandomFunctions.Apply("randSeed", args, span, ref rng, useFloat64: false); },
            ["rand"] = (args, span) => { var rng = PrngState.Default; return RandomFunctions.Apply("rand", args, span, ref rng, useFloat64: false); },
            ["randUniform"] = (args, span) => { var rng = PrngState.Default; return RandomFunctions.Apply("randUniform", args, span, ref rng, useFloat64: false); },
            ["randNorm"] = (args, span) => { var rng = PrngState.Default; return RandomFunctions.Apply("randNorm", args, span, ref rng, useFloat64: false); },
            // P8-001: matrix utilities & slicing
            ["trace"] = Unary("trace", (v, s) => MatrixUtilities.Trace(v, s)),
            ["diag"] = Unary("diag", MatrixUtilities.Diag),
            ["outer"] = Binary("outer", (a, b, s) => MatrixUtilities.Outer(a, b, s, registry: Registry)),
            ["hstack"] = Binary("hstack", MatrixUtilities.Hstack),
            ["vstack"] = Binary("vstack", MatrixUtilities.Vstack),
            ["submatrix"] = (args, span) => args.Length == 5
                ? MatrixUtilities.Submatrix(args[0], args[1], args[2], args[3], args[4], span)
                : throw ArityError("submatrix", expected: "5 arguments", got: args.Length, span),
            // P8-002: QR, Cholesky & least squares
            ["qr"] = Unary("qr", (v, s) => MatrixDecompositions.Qr(v, s)),
            ["chol"] = Unary("chol", (v, s) => MatrixDecompositions.Chol(v, s, registry: Registry)),
            ["lstsq"] = Binary("lstsq", (a, b, s) => MatrixDecompositions.Lstsq(a, b, s, registry: Registry)),
            // P8-003: eigenvalues & eigenvectors
            ["eigvals"] = Unary("eigvals", (v, s) => EigenAndSvd.Eigvals(v, s)),
            ["eig"] = Unary("eig", (v, s) => EigenAndSvd.Eig(v, s)),
            // P8-004: singular value decomposition & diagnostics
            ["svd"] = Unary("svd", (v, s) => EigenAndSvd.Svd(v, s)),
            ["pinv"] = Unary("pinv", (v, s) => EigenAndSvd.Pinv(v, s)),
            ["rank"] = Unary("rank", (v, s) => EigenAndSvd.Rank(v, s)),
            ["cond"] = Unary("cond", (v, s) => EigenAndSvd.Cond(v, s)),
            // P8-005: complex matrix algebra
            ["conjTranspose"] = Unary("conjTranspose", (v, s) => ComplexLinearAlgebra.ConjTranspose(v, s)),
            ["ctranspose"] = Unary("ctranspose", (v, s) => ComplexLinearAlgebra.ConjTranspose(v, s)),
            // P8-006: polynomials & curve fitting
            ["polyval"] = Binary("polyval", (c, x, s) => Polynomials.Polyval(c, x, s)),
            ["polyder"] = Unary("polyder", (c, s) => Polynomials.Polyder(c, s)),
            ["polyint"] = Unary("polyint", (c, s) => Polynomials.Polyint(c, s)),
            ["polyroots"] = Unary("polyroots", (c, s) => Polynomials.Polyroots(c, s)),
            ["polyfit"] = Ternary("polyfit", (xs, ys, deg, s) => Polynomials.Polyfit(xs, ys, deg, s)),
            // P8-007: FFT & spectral signal processing
            ["fft"] = Unary("fft", (v, s) => SignalProcessing.Fft(v, s)),
            ["ifft"] = Unary("ifft", (v, s) => SignalProcessing.Ifft(v, s)),
            ["fftfreq"] = Binary("fftfreq", (n, dt, s) => SignalProcessing.Fftfreq(n, dt, s, registry: Registry)),
            ["convolve"] = Binary("convolve", (a, b, s) => SignalProcessing.Convolve(a, b, s, registry: Registry)),
            ["hann"] = Unary("hann", (n, s) => SignalProcessing.Hann(n, s)),
            ["hamming"] = Unary("hamming", (n, s) => SignalProcessing.Hamming(n, s)),
            // P10: plotting & SVG export (saveSvg is intercepted by Evaluator with session SVG writer)
            ["plotXY"] = Binary("plotXY", PlotFunctions.PlotXY),
            ["hist"] = Binary("hist", PlotFunctions.Hist),
            ["plotMulti"] = Binary("plotMulti", PlotFunctions.PlotMulti),
            ["saveSvg"] = Binary("saveSvg", SaveSvgFallback),
            // P11-002: Gaussian uncertainty propagation
            ["pm"] = Binary("pm", (v, e, s) => DualMath.MakeUncertain(v, e, s, useFloat64: false)),
            ["nominal"] = Unary("nominal", (v, s) => NominalValue(v, s, useFloat64: false)),
            ["uncertainty"] = Unary("uncertainty", (v, s) => UncertaintyValue(v, s, useFloat64: false)),
            ["relErr"] = Unary("relErr", (v, s) => RelativeErrorValue(v, s, useFloat64: false)),
        };

    /// <summary>
    /// A structured function signature: ordered parameter names, how many are required
    /// (any beyond that render as optional, e.g. <c>round(x[, places])</c>), and an
    /// optional return-value hint (e.g. <c>"angle"</c>, <c>"value"</c>).
    /// </summary>
    /// <param name="Parameters">Ordered parameter names, e.g. <c>["y", "x"]</c>.</param>
    /// <param name="RequiredCount">How many leading parameters are required.</param>
    /// <param name="ReturnHint">Optional return-value hint, or <see langword="null"/>.</param>
    public sealed record Signature(
        ImmutableArray<string> Parameters,
        int RequiredCount,
        string? ReturnHint = null);

    /// <summary>
    /// Display metadata for a built-in: its arity (a string, since some
    /// built-ins are variadic, e.g. <c>round</c>) and a one-line description.
    /// Backs the REPL <c>:info</c> command.
    /// </summary>
    /// <param name="Arity">Human-facing arity, e.g. <c>"2"</c> or <c>"1 or 2"</c>.</param>
    /// <param name="Description">A short description of the function.</param>
    /// <param name="Signature">The structured call signature (parameter names + return hint).</param>
    /// <param name="Category">The help category, e.g. <c>"trig"</c>, <c>"statistics"</c>.</param>
    public sealed record BuiltinInfo(
        string Arity, string Description, Signature Signature, string Category);

    private static readonly IReadOnlyDictionary<string, BuiltinInfo> Info =
        new Dictionary<string, BuiltinInfo>
        {
            ["sqrt"] = new("1", "Square root. In the default mode, promotes a negative real to complex; in strict or --complex off mode, a negative argument raises Error[domain].",
                new(["x"], 1), "elementary"),
            ["cbrt"] = new("1", "Cube root.",
                new(["x"], 1), "elementary"),
            ["abs"] = new("1", "Absolute value (magnitude for a complex argument).",
                new(["x"], 1), "elementary"),
            ["sign"] = new("1", "Sign of the argument: -1, 0, or 1.",
                new(["x"], 1), "elementary"),
            ["floor"] = new("1", "Largest integer not greater than the argument.",
                new(["x"], 1), "elementary"),
            ["ceil"] = new("1", "Smallest integer not less than the argument.",
                new(["x"], 1), "elementary"),
            ["sin"] = new("1", "Sine. Respects the --angle mode (radians by default).",
                new(["x"], 1), "trig"),
            ["cos"] = new("1", "Cosine. Respects the --angle mode (radians by default).",
                new(["x"], 1), "trig"),
            ["tan"] = new("1", "Tangent. Respects the --angle mode (radians by default).",
                new(["x"], 1), "trig"),
            ["asin"] = new("1", "Inverse sine. Domain [-1, 1].",
                new(["x"], 1), "trig"),
            ["acos"] = new("1", "Inverse cosine. Domain [-1, 1].",
                new(["x"], 1), "trig"),
            ["atan"] = new("1", "Inverse tangent.",
                new(["x"], 1), "trig"),
            ["exp"] = new("1", "e raised to the argument.",
                new(["x"], 1), "exp/log"),
            ["ln"] = new("1", "Natural logarithm. Domain x > 0.",
                new(["x"], 1), "exp/log"),
            ["log"] = new("1", "Base-10 logarithm. Domain x > 0.",
                new(["x"], 1), "exp/log"),
            ["log10"] = new("1", "Base-10 logarithm. Domain x > 0.",
                new(["x"], 1), "exp/log"),
            ["round"] = new("1 or 2", "Round to the nearest integer, or to n decimal places (round-half-even).",
                new(["x", "places"], 1), "rounding"),
            ["atan2"] = new("2", "Quadrant-correct arctangent of y/x. Respects the --angle mode.",
                new(["y", "x"], 2, "angle"), "trig"),
            ["hypot"] = new("2", "sqrt(x^2 + y^2) without intermediate overflow.",
                new(["x", "y"], 2), "trig"),
            ["clamp"] = new("3", "Bound x to the range [lo, hi].",
                new(["x", "lo", "hi"], 3, "value"), "interpolation"),
            ["lerp"] = new("3", "Linear interpolation a + t*(b - a).",
                new(["a", "b", "t"], 3), "interpolation"),
            ["gcd"] = new("2", "Greatest common divisor of two integers.",
                new(["a", "b"], 2), "integer"),
            ["lcm"] = new("2", "Least common multiple of two integers.",
                new(["a", "b"], 2), "integer"),
            ["rem"] = new("2", "Euclidean remainder (always non-negative).",
                new(["a", "b"], 2), "integer"),
            ["factorial"] = new("1", "n! — the product 1·2·…·n. Domain: non-negative integers.",
                new(["n"], 1), "combinatorics"),
            ["nCr"] = new("2", "Combinations (n choose r).",
                new(["n", "r"], 2), "combinatorics"),
            ["nPr"] = new("2", "Permutations of n taken r at a time.",
                new(["n", "r"], 2), "combinatorics"),
            // P2-008: temperature conversions
            ["toK"] = new("1", "Convert an absolute temperature (degC, degF, or K) to kelvin.",
                new(["x"], 1), "temperature"),
            ["toCelsius"] = new("1", "Convert an absolute temperature (K, degF, or degC) to degrees Celsius.",
                new(["x"], 1), "temperature"),
            ["toFahrenheit"] = new("1", "Convert an absolute temperature (K, degC, or degF) to degrees Fahrenheit.",
                new(["x"], 1), "temperature"),
            ["transpose"] = new("1", "Transpose a matrix (swap rows and columns).",
                new(["M"], 1), "linear algebra"),
            ["shape"] = new("1", "Dimensions of a collection: [n] for a vector, [rows, cols] for a matrix.",
                new(["v"], 1), "collections"),
            ["length"] = new("1", "Total number of elements (vector length, or rows×cols for a matrix).",
                new(["v"], 1), "collections"),
            // P3-012: collection ops
            ["first"] = new("1", "First element of a non-empty vector (empty → empty-collection error).",
                new(["v"], 1), "collections"),
            ["last"] = new("1", "Last element of a non-empty vector (empty → empty-collection error).",
                new(["v"], 1), "collections"),
            ["reverse"] = new("1", "A vector with its elements in reverse order.",
                new(["v"], 1), "collections"),
            ["take"] = new("2", "take n v — first n elements of v (clamped; n a non-negative integer).",
                new(["n", "v"], 2), "collections"),
            ["drop"] = new("2", "drop n v — v without its first n elements (clamped; n a non-negative integer).",
                new(["n", "v"], 2), "collections"),
            // P3-013: collection ops
            ["sort"] = new("1", "A vector sorted ascending; unit-bearing vectors normalise to a common unit before comparison.",
                new(["v"], 1), "collections"),
            ["unique"] = new("1", "A vector with duplicate elements removed, first-occurrence order preserved.",
                new(["v"], 1), "collections"),
            ["zip"] = new("2", "zip a b — pair two equal-length vectors into an N×2 matrix.",
                new(["a", "b"], 2), "collections"),
            ["flatten"] = new("1", "Flatten a vector-of-vectors or a matrix into a row-major flat vector.",
                new(["v"], 1), "collections"),
            ["contains"] = new("2", "contains v x — whether vector v contains the element x.",
                new(["v", "x"], 2), "collections"),
            ["keys"] = new("1", "Vector of field names of a record in insertion order.",
                new(["r"], 1), "collections"),
            // P3-006 / P8-001 / P8-005: linear algebra
            ["det"] = new("1", "Determinant of a square real or complex matrix (float-promoted).",
                new(["M"], 1), "linear algebra"),
            ["inv"] = new("1", "Inverse of a non-singular square real or complex matrix.",
                new(["M"], 1), "linear algebra"),
            ["norm"] = new("1", "Euclidean (L2) norm of a vector or Frobenius norm of a matrix (real or complex, float-promoted).",
                new(["x"], 1), "linear algebra"),
            ["dot"] = new("2", "Dot product of two equal-length vectors.",
                new(["v", "w"], 2), "linear algebra"),
            ["cross"] = new("2", "Cross product of two 3-vectors.",
                new(["v", "w"], 2), "linear algebra"),
            ["solve"] = new("2", "Solve the real or complex linear system A x = b by Gaussian elimination.",
                new(["A", "b"], 2), "linear algebra"),
            // P3-014: statistics
            ["sum"] = new("1", "Sum of a vector's elements (0 for an empty vector). Propagates NaN.",
                new(["v"], 1), "statistics"),
            ["mean"] = new("1", "Arithmetic mean of a non-empty vector (float-promoted). Propagates NaN.",
                new(["v"], 1), "statistics"),
            ["count"] = new("1", "Number of non-NaN elements (contrast length, which counts all).",
                new(["v"], 1), "statistics"),
            ["min"] = new("1 vector or 2 scalars", "Minimum: smallest element of a vector, or the smaller of two scalars.",
                new(["v"], 1), "statistics"),
            ["max"] = new("1 vector or 2 scalars", "Maximum: largest element of a vector, or the larger of two scalars.",
                new(["v"], 1), "statistics"),
            // P3-015: statistics
            ["median"] = new("1", "Median of a non-empty vector (middle of the sorted copy; mean of the two middles for even counts). Propagates NaN.",
                new(["v"], 1), "statistics"),
            ["variance"] = new("1", "Sample variance (divisor n-1) of a vector with >= 2 elements (float-promoted); unit-bearing input yields squared units (cm -> cm^2). Propagates NaN.",
                new(["v"], 1), "statistics"),
            ["stdev"] = new("1", "Sample standard deviation: sqrt(variance). Needs >= 2 elements. Propagates NaN.",
                new(["v"], 1), "statistics"),
            // P3-016: NaN-skipping statistics + boolean aggregation
            ["nansum"] = new("1", "Sum of a vector's non-NaN elements (NaN skipped). nansum [] / all-NaN → 0.",
                new(["v"], 1), "statistics"),
            ["nanmean"] = new("1", "Mean of the non-NaN elements (float-promoted). All-NaN → empty-collection error.",
                new(["v"], 1), "statistics"),
            ["nanmedian"] = new("1", "Median of the non-NaN elements. All-NaN → empty-collection error.",
                new(["v"], 1), "statistics"),
            ["nanstdev"] = new("1", "Sample stdev of the non-NaN elements. Needs >= 2 non-NaN elements; all-NaN → empty-collection error.",
                new(["v"], 1), "statistics"),
            ["any"] = new("1", "True when any element of a boolean vector is true (any [] → false). Non-boolean element → type error.",
                new(["v"], 1), "statistics"),
            ["all"] = new("1", "True when all elements of a boolean vector are true (all [] → true). Non-boolean element → type error.",
                new(["v"], 1), "statistics"),
            // P3-004: construction
            ["zeros"] = new("1", "A length-n zero vector. n must be a non-negative integer.",
                new(["n"], 1), "construction"),
            ["ones"] = new("1", "A length-n ones vector. n must be a non-negative integer.",
                new(["n"], 1), "construction"),
            ["identity"] = new("1", "The n×n identity matrix. n must be a non-negative integer (≤ 1000).",
                new(["n"], 1), "construction"),
            ["linspace"] = new("3", "n evenly-spaced points from a to b inclusive. n must be a non-negative integer.",
                new(["a", "b", "n"], 3), "construction"),
            // P6-001: complex dissection & polar forms
            ["re"] = new("1", "Real part of a complex or real number. Preserves units and propagates NaN.",
                new(["z"], 1), "complex"),
            ["im"] = new("1", "Imaginary part of a complex or real number. Preserves units and propagates NaN.",
                new(["z"], 1), "complex"),
            ["conj"] = new("1", "Complex conjugate (real numbers unchanged). Preserves units and propagates NaN.",
                new(["z"], 1), "complex"),
            ["arg"] = new("1", "Phase angle of a complex or real number in the active --angle mode (returns 0 for 0).",
                new(["z"], 1, "angle"), "complex"),
            ["polar"] = new("2", "Construct a complex number r*(cos(theta) + i*sin(theta)). Respects --angle and angle units; preserves unit of r.",
                new(["r", "theta"], 2), "complex"),
            // P6-002: hyperbolic, log2/logb, trunc/fract/mod
            ["sinh"] = new("1", "Hyperbolic sine (real and complex). Dimensionless only.",
                new(["x"], 1), "hyperbolic"),
            ["cosh"] = new("1", "Hyperbolic cosine (real and complex). Dimensionless only.",
                new(["x"], 1), "hyperbolic"),
            ["tanh"] = new("1", "Hyperbolic tangent (real and complex). Dimensionless only.",
                new(["x"], 1), "hyperbolic"),
            ["asinh"] = new("1", "Inverse hyperbolic sine (real and complex). Dimensionless only.",
                new(["x"], 1), "hyperbolic"),
            ["acosh"] = new("1", "Inverse hyperbolic cosine. Domain x >= 1 in real mode; promotes to complex for x < 1 when complex mode is enabled.",
                new(["x"], 1), "hyperbolic"),
            ["atanh"] = new("1", "Inverse hyperbolic tangent. Domain (-1, 1) in real mode; promotes to complex for |x| > 1; poles at -1 and 1.",
                new(["x"], 1), "hyperbolic"),
            ["log2"] = new("1", "Base-2 logarithm. Domain x > 0 in real mode; promotes to complex for x < 0 when complex mode is enabled.",
                new(["x"], 1), "exp/log"),
            ["logb"] = new("2", "Arbitrary-base logarithm ln(x)/ln(base). Requires base > 0, base != 1, and x != 0.",
                new(["base", "x"], 2), "exp/log"),
            ["trunc"] = new("1", "Truncate toward zero (integer part). Preserves units.",
                new(["x"], 1), "rounding"),
            ["fract"] = new("1", "Fractional part x - trunc(x). Preserves units.",
                new(["x"], 1), "rounding"),
            ["mod"] = new("2", "Euclidean non-negative modulo a - |b|*floor(a/|b|), always in [0, |b|). Reconciles compatible units.",
                new(["a", "b"], 2), "integer"),
            // P6-003: special functions
            ["gamma"] = new("1", "Euler Gamma function Γ(x). Exact on positive integers within decimal range; undefined at 0 and negative integers.",
                new(["x"], 1), "special"),
            ["lgamma"] = new("1", "Natural logarithm of |Γ(x)|. Handles large positive arguments without overflowing gamma(x).",
                new(["x"], 1), "special"),
            ["erf"] = new("1", "Gauss error function erf(x). Dimensionless only.",
                new(["x"], 1), "special"),
            ["erfc"] = new("1", "Complementary error function erfc(x) = 1 - erf(x), accurate in the tail without cancellation.",
                new(["x"], 1), "special"),
            ["beta"] = new("2", "Euler Beta function B(a, b) = Γ(a)Γ(b)/Γ(a+b). Dimensionless only.",
                new(["a", "b"], 2), "special"),
            // P6-004: bitwise & programmer math
            ["bitAnd"] = new("2", "Bitwise AND of two 64-bit integers.",
                new(["a", "b"], 2), "bitwise"),
            ["bitOr"] = new("2", "Bitwise OR of two 64-bit integers.",
                new(["a", "b"], 2), "bitwise"),
            ["bitXor"] = new("2", "Bitwise XOR of two 64-bit integers.",
                new(["a", "b"], 2), "bitwise"),
            ["bitNot"] = new("1", "Bitwise NOT (64-bit two's-complement inversion ~a).",
                new(["a"], 1), "bitwise"),
            ["shl"] = new("2", "Left bit shift a << n on 64-bit integers (0 <= n <= 63).",
                new(["a", "n"], 2), "bitwise"),
            ["shr"] = new("2", "Arithmetic right bit shift a >> n on 64-bit signed integers (0 <= n <= 63).",
                new(["a", "n"], 2), "bitwise"),
            ["popcount"] = new("1", "Number of set 1-bits in a non-negative integer.",
                new(["a"], 1), "bitwise"),
            // P6-005: extended descriptive & bivariate statistics
            ["percentile"] = new("2", "Linear-interpolated percentile (type-7) for p in [0, 100]. Preserves units and propagates NaN.",
                new(["p", "v"], 2), "statistics"),
            ["quantile"] = new("2", "Linear-interpolated quantile (type-7) for q in [0, 1]. Preserves units and propagates NaN.",
                new(["q", "v"], 2), "statistics"),
            ["iqr"] = new("1", "Interquartile range quantile(0.75, v) - quantile(0.25, v). Preserves units and propagates NaN.",
                new(["v"], 1), "statistics"),
            ["cov"] = new("2", "Sample covariance (divisor n-1) of two equal-length vectors (>= 2 elements). Multiplies units; propagates NaN.",
                new(["x", "y"], 2), "statistics"),
            ["corr"] = new("2", "Pearson correlation coefficient of two equal-length vectors (>= 2 elements, non-zero variance). Dimensionless.",
                new(["x", "y"], 2), "statistics"),
            ["cumsum"] = new("1", "Cumulative sum vector of the same length. Preserves units and propagates NaN.",
                new(["v"], 1), "statistics"),
            ["diff"] = new("1", "First-difference vector [v[1]-v[0], ...]. Preserves units and propagates NaN.",
                new(["v"], 1), "statistics"),
            ["weightedMean"] = new("2", "Weighted mean sum(w_i * v_i) / sum(w_i) with non-negative weights and positive total weight. Preserves unit of v.",
                new(["w", "v"], 2), "statistics"),
            // P6-006: probability distributions
            ["normPdf"] = new("3", "Normal probability density function at x with mean mu and standard deviation sigma > 0.",
                new(["x", "mu", "sigma"], 3), "probability"),
            ["normCdf"] = new("3", "Normal cumulative distribution function at x with mean mu and standard deviation sigma > 0.",
                new(["x", "mu", "sigma"], 3), "probability"),
            ["normInv"] = new("3", "Inverse normal CDF (probit) for 0 < p < 1 with mean mu and standard deviation sigma > 0.",
                new(["p", "mu", "sigma"], 3), "probability"),
            ["binomPmf"] = new("3", "Binomial probability mass function for integer k, n >= 0, and 0 <= p <= 1 (0 outside [0, n]).",
                new(["k", "n", "p"], 3), "probability"),
            ["poissonPmf"] = new("2", "Poisson probability mass function for integer k and rate lambda >= 0 (0 for k < 0).",
                new(["k", "lambda"], 2), "probability"),
            ["tCdf"] = new("2", "Student's t cumulative distribution function at x with df > 0 degrees of freedom.",
                new(["x", "df"], 2), "probability"),
            // P7-002: sampled trapezoidal quadrature
            ["trapz"] = new("2", "Composite trapezoidal integral of sampled vectors xs and ys (equal length >= 2). Multiplies units (ys.Unit * xs.Unit).",
                new(["xs", "ys"], 2), "calculus"),
            // P9-004: deterministic PRNG & Monte Carlo
            ["randSeed"] = new("1", "Seed the session's deterministic Xoshiro256** PRNG with an integer seed and return the seed.",
                new(["seed"], 1), "probability"),
            ["rand"] = new("1", "Generate a vector of n uniform random samples in [0, 1) from the session PRNG.",
                new(["n"], 1), "probability"),
            ["randUniform"] = new("3", "Generate n uniform random samples in [a, b). Supports compatible units on a and b.",
                new(["n", "a", "b"], 3), "probability"),
            ["randNorm"] = new("3", "Generate n normal (Gaussian) random samples via Box-Muller with mean mu and standard deviation sigma > 0. Supports compatible units.",
                new(["n", "mu", "sigma"], 3), "probability"),
            // P8-001: matrix utilities & slicing
            ["trace"] = new("1", "Sum of main diagonal entries of a square real or complex matrix. Preserves unit.",
                new(["M"], 1), "linear algebra"),
            ["diag"] = new("1", "Build an n×n diagonal matrix from a vector, or extract the main diagonal vector from a matrix. Preserves unit.",
                new(["x"], 1), "linear algebra"),
            ["outer"] = new("2", "Outer product M[i,j] = a[i] * b[j] of two vectors. Multiplies units.",
                new(["a", "b"], 2), "linear algebra"),
            ["hstack"] = new("2", "Horizontally concatenate two matrices with equal rows, a matrix and a column vector, or two vectors. Reconciles compatible units.",
                new(["A", "B"], 2), "linear algebra"),
            ["vstack"] = new("2", "Vertically concatenate two matrices with equal columns, a matrix and a row vector, or two equal-length vectors. Reconciles compatible units.",
                new(["A", "B"], 2), "linear algebra"),
            ["submatrix"] = new("5", "Extract 0-based slice [r0, r1) × [c0, c1) from matrix M (0 <= r0 < r1 <= Rows, 0 <= c0 < c1 <= Cols). Preserves unit.",
                new(["M", "r0", "r1", "c0", "c1"], 5), "linear algebra"),
            // P8-002: QR, Cholesky & least squares
            ["qr"] = new("1", "Reduced Householder QR decomposition returning record { q, r } with q * r ≈ M (q dimensionless, r carries M's unit).",
                new(["M"], 1, "{ q, r }"), "linear algebra"),
            ["chol"] = new("1", "Lower-triangular Cholesky factor L with M = L * L^T for a symmetric positive-definite matrix. Roots unit by 2.",
                new(["M"], 1), "linear algebra"),
            ["lstsq"] = new("2", "Linear least-squares solution minimizing ||A x - b||_2 via Householder QR (SVD minimum-norm fallback for rank-deficient/underdetermined systems).",
                new(["A", "b"], 2), "linear algebra"),
            // P8-003: eigenvalues & eigenvectors
            ["eigvals"] = new("1", "Eigenvalues of a square real matrix (symmetric Jacobi or Francis QR; returns real scalars and complex pairs). Preserves unit.",
                new(["M"], 1), "linear algebra"),
            ["eig"] = new("1", "Eigenvalues and unit-norm right eigenvectors of a square real matrix, returning record { values, vectors }.",
                new(["M"], 1, "{ values, vectors }"), "linear algebra"),
            // P8-004: SVD & diagnostics
            ["svd"] = new("1", "Thin Singular Value Decomposition returning record { u, s, vt } with u * diag(s) * vt ≈ M (s preserves M's unit).",
                new(["M"], 1, "{ u, s, vt }"), "linear algebra"),
            ["pinv"] = new("1", "Moore–Penrose pseudoinverse M^+ via SVD. Carries inverse unit M^-1.",
                new(["M"], 1), "linear algebra"),
            ["rank"] = new("1", "Numerical rank of a matrix (count of singular values above tolerance). Dimensionless integer.",
                new(["M"], 1), "linear algebra"),
            ["cond"] = new("1", "2-norm condition number sigma_max / sigma_min of a full-rank matrix (raises singular-matrix when singular). Dimensionless.",
                new(["M"], 1), "linear algebra"),
            // P8-005: complex matrix algebra
            ["conjTranspose"] = new("1", "Conjugate (Hermitian) transpose M^H of a real or complex matrix. Preserves unit.",
                new(["M"], 1), "linear algebra"),
            ["ctranspose"] = new("1", "Alias for conjTranspose: conjugate (Hermitian) transpose M^H of a real or complex matrix. Preserves unit.",
                new(["M"], 1), "linear algebra"),
            // P8-006: polynomials & curve fitting
            ["polyval"] = new("2", "Evaluate polynomial c = [c_n, ..., c_1, c_0] (descending powers) at scalar, complex, or vector x via Horner's method.",
                new(["c", "x"], 2), "polynomials"),
            ["polyder"] = new("1", "Derivative polynomial of descending-power coefficients c = [c_n, ..., c_0].",
                new(["c"], 1), "polynomials"),
            ["polyint"] = new("1", "Antiderivative polynomial of descending-power coefficients c = [c_n, ..., c_0] with zero integration constant.",
                new(["c"], 1), "polynomials"),
            ["polyroots"] = new("1", "All real and complex roots of polynomial c = [c_n, ..., c_0] via Aberth–Ehrlich simultaneous iteration.",
                new(["c"], 1), "polynomials"),
            ["polyfit"] = new("3", "Least-squares degree-deg polynomial fit to (xs, ys) via scaled Vandermonde QR, returning descending-power coefficients.",
                new(["xs", "ys", "deg"], 3), "polynomials"),
            // P8-007: FFT & spectral signal processing
            ["fft"] = new("1", "Forward Discrete Fourier Transform (O(N log N) radix-2 / Bluestein) of a real or complex vector of any length. Preserves unit.",
                new(["v"], 1), "signal"),
            ["ifft"] = new("1", "Inverse Discrete Fourier Transform (1/N normalized) so ifft (fft v) ≈ v. Preserves unit.",
                new(["v"], 1), "signal"),
            ["fftfreq"] = new("2", "DFT sample frequencies [0, 1, ..., -1] / (n * dt). Carries unit 1/dt (normalizes 1/s to Hz).",
                new(["n", "dt"], 2), "signal"),
            ["convolve"] = new("2", "Full linear convolution of two vectors (length len(a)+len(b)-1; FFT-accelerated for large inputs). Multiplies units.",
                new(["a", "b"], 2), "signal"),
            ["hann"] = new("1", "Symmetric Hann window of length n >= 0.",
                new(["n"], 1), "signal"),
            ["hamming"] = new("1", "Symmetric Hamming window of length n >= 0.",
                new(["n"], 1), "signal"),
            // P10: plotting
            ["plotXY"] = new("2", "Plots equal-length sampled vectors xs and ys (preserving axis units) as a terminal Braille / SVG plot.",
                new(["xs", "ys"], 2, "plot"), "plotting"),
            ["hist"] = new("2", "Builds a histogram of vector v into bins (1..200) buckets, preserving the unit of v.",
                new(["v", "bins"], 2, "plot"), "plotting"),
            ["plotMulti"] = new("2", "Overlays multiple Y series against shared X vector xs; accepts [y1, y2, ...] or { label: y, ... }.",
                new(["xs", "ys"], 2, "plot"), "plotting"),
            ["saveSvg"] = new("2", "Exports a plot value to a standalone SVG file at path and returns path.",
                new(["path", "plot"], 2, "path"), "plotting"),
            // P11-002: Gaussian uncertainty propagation
            ["pm"] = new("2", "Constructs a measurement value +- error with independent Gaussian uncertainty (equivalent to val +- err).",
                new(["val", "err"], 2), "uncertainty"),
            ["nominal"] = new("1", "Nominal (central) value of an uncertain quantity, or x itself for a plain scalar. Preserves unit.",
                new(["x"], 1), "uncertainty"),
            ["uncertainty"] = new("1", "Absolute uncertainty (standard error) of an uncertain quantity, or 0 for a plain scalar. Preserves unit.",
                new(["x"], 1), "uncertainty"),
            ["relErr"] = new("1", "Relative uncertainty |error / value| (dimensionless). Raises division-by-zero when nominal value is 0.",
                new(["x"], 1), "uncertainty"),
        };

    /// <summary>
    /// Looks up display metadata for a built-in. Returns <see langword="false"/>
    /// when <paramref name="name"/> is not a known built-in.
    /// </summary>
    /// <param name="name">The built-in name to look up.</param>
    /// <param name="info">The metadata on success, or <see langword="null"/> on failure.</param>
    /// <returns><see langword="true"/> when the name is a known built-in.</returns>
    public static bool TryGetInfo(string name, out BuiltinInfo info) =>
        Info.TryGetValue(name, out info!); // ! justified: TryGetValue contract guarantees non-null on true

    /// <summary>The names of all built-in functions (for did-you-mean and tests).</summary>
    public static IEnumerable<string> Names => Table.Keys;

    /// <summary>Whether <paramref name="name"/> is a known built-in function.</summary>
    public static bool IsBuiltin(string name) => Table.ContainsKey(name);

    /// <summary>
    /// Renders a built-in's call signature, e.g. <c>atan2(y, x)</c>, <c>round(x[, places])</c>,
    /// or (with <paramref name="includeReturnHint"/>) <c>clamp(x, lo, hi) -&gt; value</c>.
    /// </summary>
    /// <param name="name">The built-in name (must be a known built-in).</param>
    /// <param name="includeReturnHint">When <see langword="true"/>, appends <c> -&gt; hint</c> if
    /// a return hint is present. The <c>:info</c> command passes <see langword="false"/>.</param>
    public static string RenderSignature(string name, bool includeReturnHint = false)
    {
        if (!Info.TryGetValue(name, out var entry))
            throw new InvalidOperationException(
                $"'{name}' is not a built-in (caller must check IsBuiltin first)");
        var sig = entry.Signature;
        var required = string.Join(", ", sig.Parameters.Take(sig.RequiredCount));
        var optional = sig.Parameters.Skip(sig.RequiredCount).ToArray();
        var inner = optional.Length == 0
            ? required
            : $"{required}[, {string.Join(", ", optional)}]";
        var head = $"{name}({inner})";
        return includeReturnHint && sig.ReturnHint is { } hint ? $"{head} -> {hint}" : head;
    }

    /// <summary>
    /// Returns the nearest built-in name within Levenshtein distance 2, or
    /// <see langword="null"/> when no close match exists (did-you-mean helper).
    /// </summary>
    /// <param name="name">The name typed by the user.</param>
    public static string? ClosestBuiltin(string name) =>
        StringDistance.ClosestMatch(name, Table.Keys);

    // Fixed category order for --help Functions section (mirrors the :units rendering style).
    private static readonly string[] CategoryOrder =
    [
        "elementary", "trig", "hyperbolic", "exp/log", "rounding", "interpolation", "integer",
        "bitwise", "combinatorics", "complex", "special", "temperature", "linear algebra",
        "calculus", "polynomials", "signal", "plotting", "construction", "collections", "statistics", "probability", "uncertainty",
    ];

    /// <summary>
    /// Built-in signatures grouped by category for the <c>--help</c> Functions section.
    /// Categories appear in a fixed, deterministic order; presentation lives in <c>Calc.Cli</c>.
    /// Each element is a <c>(Category, Signatures)</c> pair where <c>Signatures</c> is the list
    /// of <see cref="RenderSignature"/> results (with return hint) for the category's entries.
    /// </summary>
    public static IReadOnlyList<(string Category, IReadOnlyList<string> Signatures)> Catalog { get; } =
        BuildCatalog();

    private static IReadOnlyList<(string Category, IReadOnlyList<string> Signatures)> BuildCatalog()
    {
        var result = new List<(string, IReadOnlyList<string>)>();
        foreach (var category in CategoryOrder)
        {
            var signatures = Info
                .Where(kv => kv.Value.Category == category)
                .Select(kv => RenderSignature(kv.Key, includeReturnHint: true))
                .ToList();
            if (signatures.Count > 0)
            {
                result.Add((category, signatures));
            }
        }
        return result;
    }

    private static CalcValue SaveSvgFallback(CalcValue pathArg, CalcValue plotArg, SourceSpan span)
    {
        if (pathArg is not StringValue pathVal)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"saveSvg path must be a string, got {NumericsHelpers.DescribeType(pathArg)}");
        }

        if (string.IsNullOrWhiteSpace(pathVal.Value))
        {
            throw new CalcError(ErrorKind.Domain, span, "saveSvg path cannot be empty");
        }

        if (plotArg is not PlotValue)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"saveSvg second argument must be a plot, got {NumericsHelpers.DescribeType(plotArg)}");
        }

        throw new CalcError(
            ErrorKind.Runtime, span,
            "saveSvg is not available in this environment (SVG file writer is not configured)");
    }

    /// <summary>
    /// Applies a built-in to its evaluated argument list using the specified angle mode.
    /// Trig functions convert their input (forward) or output (inverse) according to
    /// <paramref name="angle"/>. All other functions ignore the angle mode.
    /// The registry validates arity and raises <see cref="CalcError"/> with
    /// <see cref="ErrorKind.Arity"/> on a bad count.
    /// </summary>
    /// <param name="name">The built-in function name.</param>
    /// <param name="args">The evaluated argument list.</param>
    /// <param name="calleeSpan">Source span of the callee (for error anchoring).</param>
    /// <param name="angle">The angle mode for trig functions (default radians).</param>
    /// <param name="complex">
    /// Whether complex-number promotion is enabled (default <see langword="true"/>).
    /// When <see langword="false"/>, <c>sqrt(-1)</c> and similar domain promotions raise
    /// <see cref="ErrorKind.Domain"/> instead. See P5-007.
    /// </param>
    /// <param name="strict">
    /// Whether strict mode is enabled (default <see langword="false"/>). When
    /// <see langword="true"/>, exp/log/trig require dimensionless (trig also accepts
    /// angle units) input. See P5-007.
    /// </param>
    /// <param name="useFloat64">
    /// Whether real-number built-ins consume and produce authoritative IEEE-754 binary64
    /// values instead of decimal values. See P5-017.
    /// </param>
    /// <param name="cancellation">
    /// Optional cancellation token honored by <c>O(n^3)</c> and <c>O(n log n)</c> numerical routines.
    /// </param>
    /// <param name="registry">
    /// Optional unit registry used for derived-unit normalization (e.g. <c>1/s</c> → <c>Hz</c>).
    /// Defaults to the built-in unit registry when <see langword="null"/>.
    /// </param>
    /// <exception cref="InvalidOperationException">The name is not a builtin
    /// (callers must check <see cref="IsBuiltin"/> first).</exception>
    public static CalcValue Apply(string name, ImmutableArray<CalcValue> args,
        SourceSpan calleeSpan, AngleMode angle = AngleMode.Radians,
        bool complex = true, bool strict = false, bool useFloat64 = false,
        CancellationToken cancellation = default, UnitRegistry? registry = null)
    {
        var effectiveFloat64 = useFloat64 || HasBinary64Argument(args);
        var effectiveRegistry = registry ?? Registry;

        // P11-002: uncertainty construction & inspection built-ins (accept UncertainValue directly).
        switch (name)
        {
            case "pm":
                if (args.Length != 2)
                    throw ArityError("pm", expected: "2 arguments", got: args.Length, calleeSpan);
                return DualMath.MakeUncertain(args[0], args[1], calleeSpan, effectiveFloat64);
            case "nominal":
                return UnarySafe("nominal", args, calleeSpan,
                    (v, s) => NominalValue(v, s, effectiveFloat64));
            case "uncertainty":
                return UnarySafe("uncertainty", args, calleeSpan,
                    (v, s) => UncertaintyValue(v, s, effectiveFloat64));
            case "relErr":
                return UnarySafe("relErr", args, calleeSpan,
                    (v, s) => RelativeErrorValue(v, s, effectiveFloat64));
        }

        // P11-001 / P11-002: dual-number & uncertainty propagation through differentiable built-ins.
        if (DualMath.ContainsDualOrUncertain(args)
            && DualMath.TryApplyBuiltin(
                name, args, calleeSpan, angle, strict, effectiveFloat64, effectiveRegistry) is { } dualOrUncertainResult)
        {
            return dualOrUncertainResult;
        }

        // Phase 8 numerical built-ins & complex extensions: thread cancellation, registry,
        // and effectiveFloat64 uniformly across both decimal and --float64 modes.
        switch (name)
        {
            case "trace":
                return UnarySafe("trace", args, calleeSpan,
                    (v, s) => MatrixUtilities.Trace(v, s, effectiveFloat64));
            case "diag":
                return UnarySafe("diag", args, calleeSpan, MatrixUtilities.Diag);
            case "outer":
                if (args.Length != 2)
                    throw ArityError("outer", expected: "2 arguments", got: args.Length, calleeSpan);
                return MatrixUtilities.Outer(args[0], args[1], calleeSpan, effectiveFloat64, effectiveRegistry);
            case "hstack":
                if (args.Length != 2)
                    throw ArityError("hstack", expected: "2 arguments", got: args.Length, calleeSpan);
                return MatrixUtilities.Hstack(args[0], args[1], calleeSpan);
            case "vstack":
                if (args.Length != 2)
                    throw ArityError("vstack", expected: "2 arguments", got: args.Length, calleeSpan);
                return MatrixUtilities.Vstack(args[0], args[1], calleeSpan);
            case "submatrix":
                if (args.Length != 5)
                    throw ArityError("submatrix", expected: "5 arguments", got: args.Length, calleeSpan);
                return MatrixUtilities.Submatrix(args[0], args[1], args[2], args[3], args[4], calleeSpan);
            case "norm":
                return UnarySafe("norm", args, calleeSpan,
                    (v, s) => MatrixUtilities.Norm(v, s, effectiveFloat64));
            case "qr":
                return UnarySafe("qr", args, calleeSpan,
                    (v, s) => MatrixDecompositions.Qr(v, s, effectiveFloat64, cancellation));
            case "chol":
                return UnarySafe("chol", args, calleeSpan,
                    (v, s) => MatrixDecompositions.Chol(v, s, effectiveFloat64, cancellation, effectiveRegistry));
            case "lstsq":
                if (args.Length != 2)
                    throw ArityError("lstsq", expected: "2 arguments", got: args.Length, calleeSpan);
                return MatrixDecompositions.Lstsq(args[0], args[1], calleeSpan, effectiveFloat64, cancellation, effectiveRegistry);
            case "eigvals":
                return UnarySafe("eigvals", args, calleeSpan,
                    (v, s) => EigenAndSvd.Eigvals(v, s, effectiveFloat64, cancellation));
            case "eig":
                return UnarySafe("eig", args, calleeSpan,
                    (v, s) => EigenAndSvd.Eig(v, s, effectiveFloat64, cancellation));
            case "svd":
                return UnarySafe("svd", args, calleeSpan,
                    (v, s) => EigenAndSvd.Svd(v, s, effectiveFloat64, cancellation));
            case "pinv":
                return UnarySafe("pinv", args, calleeSpan,
                    (v, s) => EigenAndSvd.Pinv(v, s, effectiveFloat64, cancellation));
            case "rank":
                return UnarySafe("rank", args, calleeSpan,
                    (v, s) => EigenAndSvd.Rank(v, s, cancellation));
            case "cond":
                return UnarySafe("cond", args, calleeSpan,
                    (v, s) => EigenAndSvd.Cond(v, s, effectiveFloat64, cancellation));
            case "conjTranspose":
            case "ctranspose":
                return UnarySafe(name, args, calleeSpan,
                    (v, s) => ComplexLinearAlgebra.ConjTranspose(v, s, effectiveFloat64));
            case "det" when args.Length == 1 && args[0] is MatrixValue dm && NumericsHelpers.HasComplex(dm):
                return ComplexLinearAlgebra.Det(dm, calleeSpan, effectiveFloat64, cancellation);
            case "inv" when args.Length == 1 && args[0] is MatrixValue im && NumericsHelpers.HasComplex(im):
                return ComplexLinearAlgebra.Inv(im, calleeSpan, effectiveFloat64, cancellation);
            case "solve" when args.Length == 2
                && ((args[0] is MatrixValue sm && NumericsHelpers.HasComplex(sm))
                    || (args[1] is VectorValue sv && NumericsHelpers.HasComplex(sv))):
                return ComplexLinearAlgebra.Solve(args[0], args[1], calleeSpan, effectiveFloat64, cancellation, effectiveRegistry);
            case "polyval":
                if (args.Length != 2)
                    throw ArityError("polyval", expected: "2 arguments", got: args.Length, calleeSpan);
                return Polynomials.Polyval(args[0], args[1], calleeSpan, effectiveFloat64);
            case "polyder":
                return UnarySafe("polyder", args, calleeSpan,
                    (v, s) => Polynomials.Polyder(v, s, effectiveFloat64));
            case "polyint":
                return UnarySafe("polyint", args, calleeSpan,
                    (v, s) => Polynomials.Polyint(v, s, effectiveFloat64));
            case "polyroots":
                return UnarySafe("polyroots", args, calleeSpan,
                    (v, s) => Polynomials.Polyroots(v, s, effectiveFloat64, cancellation));
            case "polyfit":
                if (args.Length != 3)
                    throw ArityError("polyfit", expected: "3 arguments", got: args.Length, calleeSpan);
                return Polynomials.Polyfit(args[0], args[1], args[2], calleeSpan, effectiveFloat64, cancellation);
            case "fft":
                return UnarySafe("fft", args, calleeSpan,
                    (v, s) => SignalProcessing.Fft(v, s, effectiveFloat64, cancellation));
            case "ifft":
                return UnarySafe("ifft", args, calleeSpan,
                    (v, s) => SignalProcessing.Ifft(v, s, effectiveFloat64, cancellation));
            case "fftfreq":
                if (args.Length != 2)
                    throw ArityError("fftfreq", expected: "2 arguments", got: args.Length, calleeSpan);
                return SignalProcessing.Fftfreq(args[0], args[1], calleeSpan, effectiveFloat64, effectiveRegistry);
            case "convolve":
                if (args.Length != 2)
                    throw ArityError("convolve", expected: "2 arguments", got: args.Length, calleeSpan);
                return SignalProcessing.Convolve(args[0], args[1], calleeSpan, effectiveFloat64, cancellation, effectiveRegistry);
            case "hann":
                return UnarySafe("hann", args, calleeSpan,
                    (v, s) => SignalProcessing.Hann(v, s, effectiveFloat64));
            case "hamming":
                return UnarySafe("hamming", args, calleeSpan,
                    (v, s) => SignalProcessing.Hamming(v, s, effectiveFloat64));
        }

        // P5-017 / P9-005: route through the binary64 engine when --float64 is active OR
        // any argument carries a Binary64Value (e.g. sub-decimal CODATA constants like phys.h)
        // so ScalarValue.Value can never shadow or underflow Binary64Value.
        if (effectiveFloat64)
        {
            switch (name)
            {
                case "sqrt":
                    return UnarySafe("sqrt", args, calleeSpan,
                        (v, s) => Float64Sqrt(v, s, complex, strict));
                case "cbrt":
                    return UnarySafe("cbrt", args, calleeSpan, Float64Cbrt);
                case "abs":
                    return UnarySafe("abs", args, calleeSpan, Float64Abs);
                case "sign":
                    return UnarySafe("sign", args, calleeSpan, Float64Sign);
                case "floor":
                    return UnarySafe("floor", args, calleeSpan,
                        (v, s) => Float64IntegralRounding(v, s, isFloor: true));
                case "ceil":
                    return UnarySafe("ceil", args, calleeSpan,
                        (v, s) => Float64IntegralRounding(v, s, isFloor: false));
                case "sin":
                    return UnarySafe("sin", args, calleeSpan,
                        (v, s) => Float64ForwardTrig(v, s, angle, strict, "sin", Math.Sin));
                case "cos":
                    return UnarySafe("cos", args, calleeSpan,
                        (v, s) => Float64ForwardTrig(v, s, angle, strict, "cos", Math.Cos));
                case "tan":
                    return UnarySafe("tan", args, calleeSpan,
                        (v, s) => Float64ForwardTrig(v, s, angle, strict, "tan", Math.Tan));
                case "asin":
                    return UnarySafe("asin", args, calleeSpan,
                        (v, s) => Float64InverseTrig(v, s, angle, strict, "asin", Math.Asin));
                case "acos":
                    return UnarySafe("acos", args, calleeSpan,
                        (v, s) => Float64InverseTrig(v, s, angle, strict, "acos", Math.Acos));
                case "atan":
                    return UnarySafe("atan", args, calleeSpan,
                        (v, s) => Float64InverseTrig(v, s, angle, strict, "atan", Math.Atan));
                case "exp":
                    return UnarySafe("exp", args, calleeSpan,
                        (v, s) => Float64Exp(v, s, strict));
                case "ln":
                    return UnarySafe("ln", args, calleeSpan,
                        (v, s) => Float64Log(v, s, strict, "ln", Math.Log));
                case "log":
                    return UnarySafe("log", args, calleeSpan,
                        (v, s) => Float64Log(v, s, strict, "log", Math.Log10));
                case "log10":
                    return UnarySafe("log10", args, calleeSpan,
                        (v, s) => Float64Log(v, s, strict, "log10", Math.Log10));
                case "round":
                    return Float64Round(args, calleeSpan);
                case "atan2":
                    return Float64Atan2(args, calleeSpan, angle, strict);
                case "hypot":
                    return Float64Hypot(args, calleeSpan);
                case "clamp":
                    return Float64Clamp(args, calleeSpan);
                case "lerp":
                    return Float64Lerp(args, calleeSpan);
                case "rem":
                    return Float64Rem(args, calleeSpan);
                case "toK":
                    return UnarySafe("toK", args, calleeSpan,
                        (v, s) => Float64ConvertTemperature(v, "K", "toK", s));
                case "toCelsius":
                    return UnarySafe("toCelsius", args, calleeSpan,
                        (v, s) => Float64ConvertTemperature(v, "degC", "toCelsius", s));
                case "toFahrenheit":
                    return UnarySafe("toFahrenheit", args, calleeSpan,
                        (v, s) => Float64ConvertTemperature(v, "degF", "toFahrenheit", s));
                case "sum":
                    return UnarySafe("sum", args, calleeSpan, Float64Sum);
                case "mean":
                    return UnarySafe("mean", args, calleeSpan,
                        (v, s) => Float64Mean(v, s, "mean"));
                case "median":
                    return UnarySafe("median", args, calleeSpan,
                        (v, s) => Float64Median(v, s, "median"));
                case "variance":
                    return UnarySafe("variance", args, calleeSpan, Float64Variance);
                case "stdev":
                    return UnarySafe("stdev", args, calleeSpan,
                        (v, s) => Float64Stdev(v, s, "stdev"));
                case "min":
                    return Float64MinMax(args, calleeSpan, isMin: true);
                case "max":
                    return Float64MinMax(args, calleeSpan, isMin: false);
                case "nansum":
                    return UnarySafe("nansum", args, calleeSpan, Float64NanSum);
                case "nanmean":
                    return UnarySafe("nanmean", args, calleeSpan,
                        (v, s) => Float64Mean(
                            FilterNaN(RequireVector(v, "nanmean", s)), s, "nanmean"));
                case "nanmedian":
                    return UnarySafe("nanmedian", args, calleeSpan,
                        (v, s) => Float64Median(
                            FilterNaN(RequireVector(v, "nanmedian", s)), s, "nanmedian"));
                case "nanstdev":
                    return UnarySafe("nanstdev", args, calleeSpan,
                        (v, s) => Float64Stdev(
                            FilterNaN(RequireVector(v, "nanstdev", s)), s, "nanstdev"));
                case "norm":
                    return UnarySafe("norm", args, calleeSpan, Float64Norm);
                case "dot":
                    if (args.Length != 2)
                        throw ArityError("dot", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Float64Dot(args[0], args[1], calleeSpan);
                case "det":
                    return UnarySafe("det", args, calleeSpan, Float64Det);
                case "inv":
                    return UnarySafe("inv", args, calleeSpan, Float64Inv);
                case "cross":
                    return Float64Cross(args, calleeSpan);
                case "solve":
                    return Float64Solve(args, calleeSpan);
                case "linspace":
                    return Float64Linspace(args, calleeSpan);
                case "sort":
                    return UnarySafe("sort", args, calleeSpan, Float64Sort);
                // P6-001: complex dissection & polar forms
                case "re":
                    return UnarySafe("re", args, calleeSpan, (v, s) => Re(v, s, useFloat64: true));
                case "im":
                    return UnarySafe("im", args, calleeSpan, (v, s) => Im(v, s, useFloat64: true));
                case "conj":
                    return UnarySafe("conj", args, calleeSpan, (v, s) => Conj(v, s, useFloat64: true));
                case "arg":
                    return UnarySafe("arg", args, calleeSpan, (v, s) => Arg(v, s, angle, useFloat64: true));
                case "polar":
                    if (args.Length != 2)
                        throw ArityError("polar", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Polar(args[0], args[1], calleeSpan, angle, useFloat64: true);
                // P6-002: hyperbolic, log2/logb, trunc/fract/mod
                case "sinh":
                    return UnarySafe("sinh", args, calleeSpan, (v, s) => Sinh(v, s, useFloat64: true));
                case "cosh":
                    return UnarySafe("cosh", args, calleeSpan, (v, s) => Cosh(v, s, useFloat64: true));
                case "tanh":
                    return UnarySafe("tanh", args, calleeSpan, (v, s) => Tanh(v, s, useFloat64: true));
                case "asinh":
                    return UnarySafe("asinh", args, calleeSpan, (v, s) => Asinh(v, s, useFloat64: true));
                case "acosh":
                    return UnarySafe("acosh", args, calleeSpan, (v, s) => Acosh(v, s, complex, strict, useFloat64: true));
                case "atanh":
                    return UnarySafe("atanh", args, calleeSpan, (v, s) => Atanh(v, s, complex, strict, useFloat64: true));
                case "log2":
                    return UnarySafe("log2", args, calleeSpan, (v, s) => Log2(v, s, complex, strict, useFloat64: true));
                case "logb":
                    if (args.Length != 2)
                        throw ArityError("logb", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Logb(args[0], args[1], calleeSpan, complex, strict, useFloat64: true);
                case "trunc":
                    return UnarySafe("trunc", args, calleeSpan, (v, s) => Trunc(v, s, useFloat64: true));
                case "fract":
                    return UnarySafe("fract", args, calleeSpan, (v, s) => Fract(v, s, useFloat64: true));
                case "mod":
                    if (args.Length != 2)
                        throw ArityError("mod", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Mod(args[0], args[1], calleeSpan, useFloat64: true);
                // P6-003: special functions
                case "gamma":
                    return UnarySafe("gamma", args, calleeSpan, (v, s) => Gamma(v, s, useFloat64: true));
                case "lgamma":
                    return UnarySafe("lgamma", args, calleeSpan, (v, s) => Lgamma(v, s, useFloat64: true));
                case "erf":
                    return UnarySafe("erf", args, calleeSpan, (v, s) => Erf(v, s, useFloat64: true));
                case "erfc":
                    return UnarySafe("erfc", args, calleeSpan, (v, s) => Erfc(v, s, useFloat64: true));
                case "beta":
                    if (args.Length != 2)
                        throw ArityError("beta", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Beta(args[0], args[1], calleeSpan, useFloat64: true);
                // P6-005: extended descriptive & bivariate stats
                case "percentile":
                    if (args.Length != 2)
                        throw ArityError("percentile", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Percentile(args[0], args[1], calleeSpan, useFloat64: true);
                case "quantile":
                    if (args.Length != 2)
                        throw ArityError("quantile", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Quantile(args[0], args[1], calleeSpan, useFloat64: true);
                case "iqr":
                    return UnarySafe("iqr", args, calleeSpan, (v, s) => Iqr(v, s, useFloat64: true));
                case "cov":
                    if (args.Length != 2)
                        throw ArityError("cov", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Cov(args[0], args[1], calleeSpan, useFloat64: true);
                case "corr":
                    if (args.Length != 2)
                        throw ArityError("corr", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Corr(args[0], args[1], calleeSpan, useFloat64: true);
                case "cumsum":
                    return UnarySafe("cumsum", args, calleeSpan, (v, s) => Cumsum(v, s, useFloat64: true));
                case "diff":
                    return UnarySafe("diff", args, calleeSpan, (v, s) => Diff(v, s, useFloat64: true));
                case "weightedMean":
                    if (args.Length != 2)
                        throw ArityError("weightedMean", expected: "2 arguments", got: args.Length, calleeSpan);
                    return WeightedMean(args[0], args[1], calleeSpan, useFloat64: true);
                // P6-006: probability distributions
                case "normPdf":
                    if (args.Length != 3)
                        throw ArityError("normPdf", expected: "3 arguments", got: args.Length, calleeSpan);
                    return NormPdf(args[0], args[1], args[2], calleeSpan, useFloat64: true);
                case "normCdf":
                    if (args.Length != 3)
                        throw ArityError("normCdf", expected: "3 arguments", got: args.Length, calleeSpan);
                    return NormCdf(args[0], args[1], args[2], calleeSpan, useFloat64: true);
                case "normInv":
                    if (args.Length != 3)
                        throw ArityError("normInv", expected: "3 arguments", got: args.Length, calleeSpan);
                    return NormInv(args[0], args[1], args[2], calleeSpan, useFloat64: true);
                case "binomPmf":
                    if (args.Length != 3)
                        throw ArityError("binomPmf", expected: "3 arguments", got: args.Length, calleeSpan);
                    return BinomPmf(args[0], args[1], args[2], calleeSpan, useFloat64: true);
                case "poissonPmf":
                    if (args.Length != 2)
                        throw ArityError("poissonPmf", expected: "2 arguments", got: args.Length, calleeSpan);
                    return PoissonPmf(args[0], args[1], calleeSpan, useFloat64: true);
                case "tCdf":
                    if (args.Length != 2)
                        throw ArityError("tCdf", expected: "2 arguments", got: args.Length, calleeSpan);
                    return TCdf(args[0], args[1], calleeSpan, useFloat64: true);
                // P7-002: sampled trapezoidal quadrature
                case "trapz":
                    if (args.Length != 2)
                        throw ArityError("trapz", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Trapz(args[0], args[1], calleeSpan, useFloat64: true);
            }
        }

        // P5-007 / P6-002: complex-promoting functions are dispatched explicitly when
        // complex-off or strict so that the domain-error gate can be applied.
        if (!complex || strict)
        {
            switch (name)
            {
                case "sqrt":
                    return UnarySafe("sqrt", args, calleeSpan, (v, s) => Sqrt(v, s, complex, strict));
                case "acosh":
                    return UnarySafe("acosh", args, calleeSpan, (v, s) => Acosh(v, s, complex, strict));
                case "atanh":
                    return UnarySafe("atanh", args, calleeSpan, (v, s) => Atanh(v, s, complex, strict));
                case "log2":
                    return UnarySafe("log2", args, calleeSpan, (v, s) => Log2(v, s, complex, strict));
                case "logb":
                    if (args.Length != 2)
                        throw ArityError("logb", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Logb(args[0], args[1], calleeSpan, complex, strict);
            }
        }

        // P5-007 / P6-001: strict mode requires trig/exp/log unit validation. Run the extended
        // dispatch when strict is set (even in radians mode where angle == Radians).
        // For all other functions, only dispatch to the angle-aware path when non-Radians.
        if (angle != AngleMode.Radians || strict)
        {
            switch (name)
            {
                case "sin": return UnarySafe("sin", args, calleeSpan, (v, s) => Sin(v, s, angle, strict));
                case "cos": return UnarySafe("cos", args, calleeSpan, (v, s) => Cos(v, s, angle, strict));
                case "tan": return UnarySafe("tan", args, calleeSpan, (v, s) => Tan(v, s, angle, strict));
                case "asin": return UnarySafe("asin", args, calleeSpan, (v, s) => Asin(v, s, angle, strict));
                case "acos": return UnarySafe("acos", args, calleeSpan, (v, s) => Acos(v, s, angle, strict));
                case "atan": return UnarySafe("atan", args, calleeSpan, (v, s) => Atan(v, s, angle, strict));
                case "atan2":
                    if (args.Length != 2)
                        throw ArityError("atan2", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Atan2(args[0], args[1], calleeSpan, angle, strict);
                case "arg": return UnarySafe("arg", args, calleeSpan, (v, s) => Arg(v, s, angle));
                case "polar":
                    if (args.Length != 2)
                        throw ArityError("polar", expected: "2 arguments", got: args.Length, calleeSpan);
                    return Polar(args[0], args[1], calleeSpan, angle);
                // P5-007: strict exp/log unit validation
                case "exp": return UnarySafe("exp", args, calleeSpan, (v, s) => Exp(v, s, strict));
                case "ln": return UnarySafe("ln", args, calleeSpan, (v, s) => Ln(v, s, strict));
                case "log": return UnarySafe("log", args, calleeSpan, (v, s) => Log10(v, s, "log", strict));
                case "log10": return UnarySafe("log10", args, calleeSpan, (v, s) => Log10(v, s, "log10", strict));
            }
        }

        return Table.TryGetValue(name, out var fn)
            ? fn(args, calleeSpan)
            : throw new InvalidOperationException($"'{name}' is not a built-in function");
    }

    // -------------------------------------------------------------------------
    // P11-002: Uncertainty inspection built-ins (`nominal`, `uncertainty`, `relErr`)
    // -------------------------------------------------------------------------

    private static CalcValue NominalValue(CalcValue arg, SourceSpan span, bool useFloat64) => arg switch
    {
        NaNValue => arg,
        UncertainValue { Binary64Value: { } bv } u =>
            FromBinary64(bv, span, tightenIntegral: true) with { Unit = u.Unit },
        UncertainValue u when useFloat64 =>
            FromBinary64((double)u.Value, span, tightenIntegral: true) with { Unit = u.Unit },
        UncertainValue u => TightenReal(u.Value) with { Unit = u.Unit },
        IntegerValue or ScalarValue => arg,
        _ => throw new CalcError(
            ErrorKind.Type,
            span,
            $"'nominal' expects an uncertain or real scalar value, got a {TypeName.Of(arg)}",
            hint: "pass an uncertain value (e.g. 10 +- 0.1) or a real number"),
    };

    private static CalcValue UncertaintyValue(CalcValue arg, SourceSpan span, bool useFloat64) => arg switch
    {
        NaNValue => arg,
        UncertainValue { Binary64Error: { } be } u =>
            FromBinary64(be, span, tightenIntegral: true) with { Unit = u.Unit },
        UncertainValue u when useFloat64 =>
            FromBinary64((double)u.Error, span, tightenIntegral: true) with { Unit = u.Unit },
        UncertainValue u => TightenReal(u.Error) with { Unit = u.Unit },
        IntegerValue or ScalarValue => (useFloat64 || HasBinary64Value(arg)
            ? (CalcValue)FromBinary64(0d, span, tightenIntegral: true)
            : new IntegerValue(0)) with
        {
            Unit = arg.Unit,
        },
        _ => throw new CalcError(
            ErrorKind.Type,
            span,
            $"'uncertainty' expects an uncertain or real scalar value, got a {TypeName.Of(arg)}",
            hint: "pass an uncertain value (e.g. 10 +- 0.1) or a real number"),
    };

    private static CalcValue RelativeErrorValue(CalcValue arg, SourceSpan span, bool useFloat64)
    {
        switch (arg)
        {
            case NaNValue:
                return new NaNValue();

            case UncertainValue u:
                if (useFloat64 || u.Binary64Value is not null)
                {
                    var (v, e) = DualMath.AsFloat64Uncertain(u);
                    if (v == 0d)
                    {
                        throw new CalcError(
                            ErrorKind.DivisionByZero,
                            span,
                            "relative uncertainty is undefined when nominal value is zero",
                            hint: "relErr computes error / |value|, which requires a non-zero nominal value");
                    }

                    return FromBinary64(e / Math.Abs(v), span, tightenIntegral: true);
                }

                if (u.Value == 0m)
                {
                    throw new CalcError(
                        ErrorKind.DivisionByZero,
                        span,
                        "relative uncertainty is undefined when nominal value is zero",
                        hint: "relErr computes error / |value|, which requires a non-zero nominal value");
                }

                try
                {
                    return TightenReal(u.Error / Math.Abs(u.Value));
                }
                catch (OverflowException)
                {
                    throw new CalcError(ErrorKind.Overflow, span, "relative uncertainty exceeds representable range");
                }

            case IntegerValue i:
                if (i.Value == 0)
                {
                    throw new CalcError(
                        ErrorKind.DivisionByZero,
                        span,
                        "relative uncertainty is undefined when nominal value is zero");
                }

                return useFloat64
                    ? FromBinary64(0d, span, tightenIntegral: true)
                    : new IntegerValue(0);

            case ScalarValue s:
                var zero = s.Binary64Value is { } bv ? bv == 0d : s.Value == 0m;
                if (zero)
                {
                    throw new CalcError(
                        ErrorKind.DivisionByZero,
                        span,
                        "relative uncertainty is undefined when nominal value is zero");
                }

                return (useFloat64 || s.Binary64Value is not null)
                    ? FromBinary64(0d, span, tightenIntegral: true)
                    : new IntegerValue(0);

            default:
                throw new CalcError(
                    ErrorKind.Type,
                    span,
                    $"'relErr' expects an uncertain or real scalar value, got a {TypeName.Of(arg)}",
                    hint: "pass an uncertain value (e.g. 10 +- 0.1) or a real number");
        }
    }

    private static CalcValue TightenReal(decimal value) =>
        value == Math.Truncate(value) && value >= long.MinValue && value <= long.MaxValue
            ? new IntegerValue((long)value)
            : new ScalarValue(value, IsFloat: false);

    // -------------------------------------------------------------------------
    // P5-017: authoritative binary64 built-in kernels
    // -------------------------------------------------------------------------

    private static bool HasBinary64Argument(ImmutableArray<CalcValue> args)
    {
        foreach (var arg in args)
        {
            if (HasBinary64Value(arg))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasBinary64Value(CalcValue value) => value switch
    {
        ScalarValue { Binary64Value: not null } => true,
        DualValue { Binary64Value: not null } => true,
        UncertainValue { Binary64Value: not null } => true,
        ComplexValue { Binary64Real: not null } => true,
        VectorValue { IsPackedFloat64: true } => true,
        VectorValue v when !v.IsPackedNumeric => v.Elements.Any(HasBinary64Value),
        MatrixValue { IsPackedFloat64: true } => true,
        MatrixValue m when !m.IsPackedNumeric => m.Elements.Any(HasBinary64Value),
        _ => false,
    };

    private static CalcValue Float64Sqrt(
        CalcValue arg, SourceSpan span, bool complex, bool strict)
    {
        var (rootUnit, fixup) = UnitArithmetic.CombineRoot(arg.Unit, 2, span, Registry);

        // Explicit complex inputs retain the established complex kernel. The binary64
        // complex representation is audited in a later P5-017 RED/GREEN increment.
        if (arg is Types.ComplexValue complexValue)
        {
            return Float64ComplexSqrt(complexValue, span, rootUnit, fixup);
        }

        var x = ToBinary64(arg, span);
        if (x < 0d)
        {
            if (!complex || strict)
            {
                throw new CalcError(ErrorKind.Domain, span,
                    "sqrt of a negative number requires complex mode",
                    hint: "enable complex mode (--complex on) or omit --strict");
            }

            return Float64ComplexSqrt(
                FromBinary64Complex(x, 0d, span), span, rootUnit, fixup);
        }

        var magnitude = Math.Sqrt(x) * (double)fixup;
        var result = FromBinary64(magnitude, span, tightenIntegral: true);
        return rootUnit is { } u ? result with { Unit = u } : result;
    }

    private static CalcValue Float64Exp(CalcValue arg, SourceSpan span, bool strict)
    {
        if (strict)
        {
            RequireDimensionless(arg, "exp", span);
        }

        return FromBinary64(Math.Exp(ToBinary64(arg, span)), span, tightenIntegral: true);
    }

    private static CalcValue Float64Cbrt(CalcValue arg, SourceSpan span)
    {
        var (rootUnit, fixup) = UnitArithmetic.CombineRoot(arg.Unit, 3, span, Registry);
        var magnitude = Math.Cbrt(ToBinary64(arg, span)) * (double)fixup;
        var result = FromBinary64(magnitude, span, tightenIntegral: true);
        return rootUnit is { } u ? result with { Unit = u } : result;
    }

    private static CalcValue Float64Abs(CalcValue arg, SourceSpan span)
    {
        if (arg is IntegerValue integer)
        {
            var absInt = AbsInteger(integer, span);
            return arg.Unit is { } intUnit ? absInt with { Unit = intUnit } : absInt;
        }

        if (arg is Types.ComplexValue complex)
        {
            var (real, imaginary) = Float64ComplexComponents(complex);
            var magnitude = FromBinary64(
                double.Hypot(real, imaginary),
                span,
                tightenIntegral: true);
            return arg.Unit is { } complexUnit
                ? magnitude with { Unit = complexUnit }
                : magnitude;
        }

        var result = FromBinary64(
            Math.Abs(ToBinary64(arg, span)),
            span,
            isFloat: arg is ScalarValue { IsFloat: true });
        return arg.Unit is { } unit ? result with { Unit = unit } : result;
    }

    private static CalcValue Float64Sign(CalcValue arg, SourceSpan span) =>
        new IntegerValue(Math.Sign(ToBinary64(arg, span)));

    private static CalcValue Float64IntegralRounding(
        CalcValue arg, SourceSpan span, bool isFloor)
    {
        var rounded = isFloor
            ? Math.Floor(ToBinary64(arg, span))
            : Math.Ceiling(ToBinary64(arg, span));
        var result = FromBinary64(rounded, span, tightenIntegral: true);
        return arg.Unit is { } unit ? result with { Unit = unit } : result;
    }

    private static double Float64RadiansArg(CalcValue arg, AngleMode angle, SourceSpan span)
    {
        var magnitude = ToBinary64(arg, span);
        return arg.Unit is { } unit && IsPureAngle(unit)
            ? magnitude * (double)unit.Scale
            : ToRadians(magnitude, angle);
    }

    private static CalcValue Float64ForwardTrig(
        CalcValue arg,
        SourceSpan span,
        AngleMode angle,
        bool strict,
        string name,
        Func<double, double> operation)
    {
        if (strict)
        {
            RequireAngleOrDimensionless(arg, name, span);
        }

        return FromBinary64(
            operation(Float64RadiansArg(arg, angle, span)),
            span,
            tightenIntegral: true);
    }

    private static CalcValue Float64InverseTrig(
        CalcValue arg,
        SourceSpan span,
        AngleMode angle,
        bool strict,
        string name,
        Func<double, double> operation)
    {
        if (strict)
        {
            RequireDimensionless(arg, name, span);
        }

        var value = ToBinary64(arg, span);
        if (name is "asin" or "acos" && (value < -1d || value > 1d))
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"{name} is defined only for arguments in [-1, 1]");
        }

        return FromBinary64(
            FromRadians(operation(value), angle),
            span,
            tightenIntegral: true);
    }

    private static CalcValue Float64Log(
        CalcValue arg,
        SourceSpan span,
        bool strict,
        string name,
        Func<double, double> operation)
    {
        if (strict)
        {
            RequireDimensionless(arg, name, span);
        }

        var value = ToBinary64(arg, span);
        if (value <= 0d)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"{name} is defined only for positive arguments");
        }

        return FromBinary64(operation(value), span, tightenIntegral: true);
    }

    private static CalcValue Float64Round(
        ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length is < 1 or > 2)
        {
            throw ArityError("round", expected: "1 or 2 arguments", got: args.Length, span);
        }

        var places = 0;
        if (args.Length == 2)
        {
            RequireDimensionlessArgument(args[1], "round", "decimal places", span);
            var rawPlaces = ToBinary64(args[1], span);
            if (rawPlaces != Math.Truncate(rawPlaces) || rawPlaces < 0d || rawPlaces > 28d)
            {
                throw new CalcError(ErrorKind.Domain, span,
                    "round's second argument must be a whole number of decimal places in [0, 28]");
            }

            places = (int)rawPlaces;
        }

        var value = ToBinary64(args[0], span);
        var rounded = args.Length == 1
            ? Math.Round(value, MidpointRounding.ToEven)
            : places > 15
                ? value
                : Math.Round(value, places, MidpointRounding.ToEven);
        var result = FromBinary64(
            rounded,
            span,
            isFloat: args.Length == 2 && places != 0,
            tightenIntegral: args.Length == 1 || places == 0);
        return args[0].Unit is { } unit ? result with { Unit = unit } : result;
    }

    private static CalcValue Float64Atan2(
        ImmutableArray<CalcValue> args,
        SourceSpan span,
        AngleMode angle,
        bool strict)
    {
        if (args.Length != 2)
        {
            throw ArityError("atan2", expected: "2 arguments", got: args.Length, span);
        }

        if (strict)
        {
            RequireAngleOrDimensionless(args[0], "atan2", span);
            RequireAngleOrDimensionless(args[1], "atan2", span);
        }

        var (_, xFactor) = ReconcileCompatibleUnits(args[0], args[1], "atan2", span);
        var y = ToBinary64(args[0], span);
        var x = ToBinary64(args[1], span) * (double)xFactor;
        return FromBinary64(
            FromRadians(Math.Atan2(y, x), angle),
            span,
            tightenIntegral: true);
    }

    private static CalcValue Float64Hypot(
        ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length != 2)
        {
            throw ArityError("hypot", expected: "2 arguments", got: args.Length, span);
        }

        var (unit, yFactor) = ReconcileCompatibleUnits(args[0], args[1], "hypot", span);
        var x = ToBinary64(args[0], span);
        var y = ToBinary64(args[1], span) * (double)yFactor;
        var result = FromBinary64(double.Hypot(x, y), span, tightenIntegral: true);
        return unit is { } u ? result with { Unit = u } : result;
    }

    private static CalcValue Float64Clamp(
        ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length != 3)
        {
            throw ArityError("clamp", expected: "3 arguments", got: args.Length, span);
        }

        var (value, lower) = ReconcileFloat64Pair(args[0], args[1], "clamp", span);
        var (_, upper) = ReconcileFloat64Pair(args[0], args[2], "clamp", span);
        if (lower > upper)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "clamp requires lo <= hi",
                hint: "the lower bound must not exceed the upper bound");
        }

        return value < lower ? args[1] : value > upper ? args[2] : args[0];
    }

    private static CalcValue Float64Lerp(
        ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length != 3)
        {
            throw ArityError("lerp", expected: "3 arguments", got: args.Length, span);
        }

        RequireDimensionlessArgument(args[2], "lerp", "interpolation factor", span);
        var (unit, bFactor) = ReconcileCompatibleUnits(args[0], args[1], "lerp", span);
        var a = ToBinary64(args[0], span);
        var b = ToBinary64(args[1], span) * (double)bFactor;
        var t = ToBinary64(args[2], span);
        var result = FromBinary64(((1d - t) * a) + (t * b), span, tightenIntegral: true);
        return unit is { } u ? result with { Unit = u } : result;
    }

    private static CalcValue Float64Rem(
        ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length != 2)
        {
            throw ArityError("rem", expected: "2 arguments", got: args.Length, span);
        }

        var (unit, bFactor) = ReconcileCompatibleUnits(args[0], args[1], "rem", span);
        var av = ToBinary64(args[0], span);
        var bv = ToBinary64(args[1], span) * (double)bFactor;
        if (bv == 0d)
        {
            throw new CalcError(ErrorKind.DivisionByZero, span,
                "remainder by zero",
                hint: "check that the divisor is non-zero");
        }

        var m = av % bv;
        var r = m < 0d ? m + Math.Abs(bv) : m;
        var result = FromBinary64(r, span, tightenIntegral: true);
        return unit is { } u ? result with { Unit = u } : result;
    }

    private static CalcValue Float64ConvertTemperature(
        CalcValue arg,
        string targetName,
        string functionName,
        SourceSpan span)
    {
        if (arg.Unit is not { } source || !IsAbsoluteTemperature(source))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"'{functionName}' expects an absolute temperature (degC, degF, or K)",
                hint: "attach a temperature unit, e.g. toK(20 degC)");
        }

        var target = Registry.Resolve(targetName)!.Value;
        var kelvin = (ToBinary64(arg, span) * (double)source.Scale) + (double)source.Offset;
        var converted = (kelvin - (double)target.Offset) / (double)target.Scale;
        return FromBinary64(converted, span, tightenIntegral: true) with
        {
            Unit = target with { DisplayName = targetName },
        };
    }

    private static CalcValue Float64Sum(CalcValue arg, SourceSpan span)
    {
        var vector = RequireVector(arg, "sum", span);
        if (ContainsNaN(vector))
        {
            return new NaNValue { Unit = vector.Unit };
        }

        var total = 0d;
        var hasFloat = false;
        if (vector.IsPackedFloat64)
        {
            var data = vector.AsFloat64Span();
            for (var i = 0; i < data.Length; i++)
            {
                total += data[i];
            }

            hasFloat = vector.PackedIsFloat;
        }
        else if (vector.IsPackedInt64)
        {
            var data = vector.AsInt64Span();
            for (var i = 0; i < data.Length; i++)
            {
                total += data[i];
            }
        }
        else if (vector.IsPackedDecimal)
        {
            var data = vector.AsDecimalSpan();
            for (var i = 0; i < data.Length; i++)
            {
                total += (double)data[i];
            }

            hasFloat = vector.PackedIsFloat;
        }
        else
        {
            foreach (var element in vector.Elements)
            {
                total += ToBinary64(element, span);
                hasFloat |= element is ScalarValue { IsFloat: true };
            }
        }

        CalcValue result = !hasFloat && IsBinary64Long(total)
            ? new IntegerValue((long)total)
            : FromBinary64(total, span, isFloat: hasFloat);
        return ReattachAggregateUnit(vector, result, tightenIntegral: false);
    }

    private static CalcValue Float64NanSum(CalcValue arg, SourceSpan span)
    {
        var filtered = FilterNaN(RequireVector(arg, "nansum", span));
        if (!filtered.IsPackedNumeric)
        {
            foreach (var element in filtered.Elements)
            {
                if (element is not (IntegerValue or ScalarValue))
                {
                    throw new CalcError(ErrorKind.Type, span,
                        $"nansum expects numeric elements, not {TypeWithIndefiniteArticle(element)}");
                }
            }
        }

        return Float64Sum(filtered, span);
    }

    private static CalcValue Float64Mean(
        CalcValue arg, SourceSpan span, string name)
    {
        var vector = RequireVector(arg, name, span);
        ValidateFloat64StatisticInput(vector, name, span, minimumCount: 1);
        if (ContainsNaN(vector))
        {
            return new NaNValue { Unit = vector.Unit };
        }

        var mean = Float64ScaledMean(vector, span);
        var result = FromBinary64(mean, span, isFloat: true);
        return ReattachAggregateUnit(vector, result, tightenIntegral: true);
    }

    private static CalcValue Float64Median(
        CalcValue arg, SourceSpan span, string name)
    {
        var vector = RequireVector(arg, name, span);
        ValidateFloat64StatisticInput(vector, name, span, minimumCount: 1);
        if (ContainsNaN(vector))
        {
            return new NaNValue { Unit = vector.Unit };
        }

        double[] sorted;
        if (vector.IsPackedFloat64)
        {
            sorted = vector.AsFloat64Span().ToArray();
        }
        else if (vector.IsPackedInt64)
        {
            var src = vector.AsInt64Span();
            sorted = new double[src.Length];
            for (var i = 0; i < src.Length; i++)
            {
                sorted[i] = src[i];
            }
        }
        else if (vector.IsPackedDecimal)
        {
            var src = vector.AsDecimalSpan();
            sorted = new double[src.Length];
            for (var i = 0; i < src.Length; i++)
            {
                sorted[i] = (double)src[i];
            }
        }
        else
        {
            var elements = vector.Elements;
            sorted = new double[elements.Length];
            for (var i = 0; i < elements.Length; i++)
            {
                sorted[i] = ToBinary64(elements[i], span);
            }
        }

        Array.Sort(sorted);
        var middle = sorted.Length / 2;
        var resultValue = sorted.Length % 2 == 1
            ? sorted[middle]
            : (sorted[middle - 1] / 2d) + (sorted[middle] / 2d);
        var result = FromBinary64(
            resultValue,
            span,
            isFloat: sorted.Length % 2 == 0,
            tightenIntegral: true);
        return ReattachAggregateUnit(vector, result, tightenIntegral: true);
    }

    private static CalcValue Float64Variance(CalcValue arg, SourceSpan span)
    {
        var vector = RequireVector(arg, "variance", span);
        if (!TryFloat64SampleSpread(
                vector, "variance", span, out var scale, out var scaledSquares))
        {
            var propagatedSquaredUnit = UnitArithmetic.CombinePower(
                vector.Unit, exponentUnit: null, exponentValue: 2m, span);
            return new NaNValue { Unit = propagatedSquaredUnit };
        }

        var variance = (scale * scale) * (scaledSquares / (vector.Length - 1));
        var result = FromBinary64(variance, span, isFloat: true);
        var squaredUnit = UnitArithmetic.CombinePower(
            vector.Unit, exponentUnit: null, exponentValue: 2m, span);
        return ReattachAggregateUnit(squaredUnit, result, tightenIntegral: true);
    }

    private static CalcValue Float64Stdev(
        CalcValue arg, SourceSpan span, string name)
    {
        var vector = RequireVector(arg, name, span);
        if (!TryFloat64SampleSpread(
                vector, name, span, out var scale, out var scaledSquares))
        {
            return new NaNValue { Unit = vector.Unit };
        }

        var stdev = scale * Math.Sqrt(scaledSquares / (vector.Length - 1));
        var result = FromBinary64(stdev, span, isFloat: true);
        return ReattachAggregateUnit(vector, result, tightenIntegral: true);
    }

    private static void ValidateFloat64StatisticInput(
        VectorValue vector,
        string name,
        SourceSpan span,
        int minimumCount)
    {
        if (vector.Length == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                $"'{name}' requires a non-empty vector",
                hint: ErrorHints.EmptyCollection);
        }

        if (vector.Length < minimumCount)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' requires at least {minimumCount} elements for sample variance",
                hint: "sample variance divides by n-1, which is 0 for a single element");
        }
    }

    private static bool TryFloat64SampleSpread(
        VectorValue vector,
        string name,
        SourceSpan span,
        out double scale,
        out double scaledSquares)
    {
        scale = 0d;
        scaledSquares = 0d;
        ValidateFloat64StatisticInput(vector, name, span, minimumCount: 2);
        if (ContainsNaN(vector))
        {
            return false;
        }

        var mean = Float64ScaledMean(vector, span);
        var len = vector.Length;
        for (var i = 0; i < len; i++)
        {
            var value = vector.IsPackedFloat64
                ? vector.AsFloat64Span()[i]
                : vector.IsPackedInt64
                    ? vector.AsInt64Span()[i]
                    : vector.IsPackedDecimal
                        ? (double)vector.AsDecimalSpan()[i]
                        : ToBinary64(vector.Elements[i], span);
            var deviation = Math.Abs(value - mean);
            if (deviation == 0d)
            {
                continue;
            }

            if (scale < deviation)
            {
                var ratio = scale / deviation;
                scaledSquares = 1d + (scaledSquares * ratio * ratio);
                scale = deviation;
            }
            else
            {
                var ratio = deviation / scale;
                scaledSquares += ratio * ratio;
            }
        }

        return true;
    }

    private static double Float64ScaledMean(VectorValue vector, SourceSpan span)
    {
        var scale = 0d;
        var len = vector.Length;
        if (vector.IsPackedFloat64)
        {
            var data = vector.AsFloat64Span();
            for (var i = 0; i < len; i++) scale = Math.Max(scale, Math.Abs(data[i]));
            if (scale == 0d) return 0d;
            var total = 0d;
            for (var i = 0; i < len; i++) total += data[i] / scale;
            return scale * (total / len);
        }

        if (vector.IsPackedInt64)
        {
            var data = vector.AsInt64Span();
            for (var i = 0; i < len; i++) scale = Math.Max(scale, Math.Abs((double)data[i]));
            if (scale == 0d) return 0d;
            var total = 0d;
            for (var i = 0; i < len; i++) total += data[i] / scale;
            return scale * (total / len);
        }

        if (vector.IsPackedDecimal)
        {
            var data = vector.AsDecimalSpan();
            for (var i = 0; i < len; i++) scale = Math.Max(scale, Math.Abs((double)data[i]));
            if (scale == 0d) return 0d;
            var total = 0d;
            for (var i = 0; i < len; i++) total += (double)data[i] / scale;
            return scale * (total / len);
        }

        foreach (var element in vector.Elements)
        {
            scale = Math.Max(scale, Math.Abs(ToBinary64(element, span)));
        }

        if (scale == 0d)
        {
            return 0d;
        }

        var scaledTotal = 0d;
        foreach (var element in vector.Elements)
        {
            scaledTotal += ToBinary64(element, span) / scale;
        }

        return scale * (scaledTotal / len);
    }

    private static CalcValue Float64MinMax(
        ImmutableArray<CalcValue> args, SourceSpan span, bool isMin)
    {
        var name = isMin ? "min" : "max";
        if (args.Length == 1 && args[0] is VectorValue vector)
        {
            ValidateFloat64StatisticInput(vector, name, span, minimumCount: 1);
            if (ContainsNaN(vector))
            {
                return new NaNValue { Unit = vector.Unit };
            }

            if (vector.IsPackedFloat64)
            {
                var data = vector.AsFloat64Span();
                var bestIdx = 0;
                var bestKey = data[0];
                for (var i = 1; i < data.Length; i++)
                {
                    if (isMin ? data[i] < bestKey : data[i] > bestKey)
                    {
                        bestKey = data[i];
                        bestIdx = i;
                    }
                }

                return ReattachVectorUnit(vector, vector.ElementAt(bestIdx));
            }

            if (vector.IsPackedInt64)
            {
                var data = vector.AsInt64Span();
                var bestVal = data[0];
                for (var i = 1; i < data.Length; i++)
                {
                    if (isMin ? data[i] < bestVal : data[i] > bestVal)
                    {
                        bestVal = data[i];
                    }
                }

                return ReattachVectorUnit(vector, new IntegerValue(bestVal));
            }

            if (vector.IsPackedDecimal)
            {
                var data = vector.AsDecimalSpan();
                var bestVal = data[0];
                for (var i = 1; i < data.Length; i++)
                {
                    if (isMin ? data[i] < bestVal : data[i] > bestVal)
                    {
                        bestVal = data[i];
                    }
                }

                return ReattachVectorUnit(vector, new ScalarValue(bestVal, vector.PackedIsFloat));
            }

            var best = vector.Elements[0];
            var bestBoxedKey = ToBinary64(best, span);
            for (var i = 1; i < vector.Elements.Length; i++)
            {
                var key = ToBinary64(vector.Elements[i], span);
                if (isMin ? key < bestBoxedKey : key > bestBoxedKey)
                {
                    best = vector.Elements[i];
                    bestBoxedKey = key;
                }
            }

            return ReattachVectorUnit(vector, best);
        }

        if (args.Length == 2)
        {
            if (args[0] is NaNValue || args[1] is NaNValue)
            {
                return new NaNValue { Unit = args[0].Unit ?? args[1].Unit };
            }

            var (left, right) = ReconcileFloat64Pair(args[0], args[1], name, span);
            return (isMin ? left <= right : left >= right) ? args[0] : args[1];
        }

        throw ArityError(name, expected: "1 vector or 2 scalars", got: args.Length, span);
    }

    private static CalcValue Float64Norm(CalcValue arg, SourceSpan span)
    {
        var vector = RequireVector(arg, "norm", span);
        // Scaled sum-of-squares (LAPACK xLASSQ shape) avoids overflowing the
        // intermediate x*x for perfectly representable norms such as [1e200,1e200].
        var scale = 0d;
        var scaledSquares = 1d;
        foreach (var element in vector.Elements)
        {
            var magnitude = Math.Abs(ToBinary64(element, span));
            if (magnitude == 0d)
            {
                continue;
            }

            if (scale < magnitude)
            {
                var ratio = scale / magnitude;
                scaledSquares = 1d + (scaledSquares * ratio * ratio);
                scale = magnitude;
            }
            else
            {
                var ratio = magnitude / scale;
                scaledSquares += ratio * ratio;
            }
        }

        var magnitudeResult = scale == 0d ? 0d : scale * Math.Sqrt(scaledSquares);
        var result = FromBinary64(magnitudeResult, span, isFloat: true);
        return AttachLinearAlgebraUnit(result, vector.Unit, 1m, span);
    }

    private static CalcValue Float64Dot(CalcValue left, CalcValue right, SourceSpan span)
    {
        var a = RequireVector(left, "dot", span);
        var b = RequireVector(right, "dot", span);
        if (a.Elements.Length != b.Elements.Length)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                $"dot requires vectors of equal length, got {a.Elements.Length} and {b.Elements.Length}");
        }

        var total = 0d;
        for (var i = 0; i < a.Elements.Length; i++)
        {
            total += ToBinary64(a.Elements[i], span) * ToBinary64(b.Elements[i], span);
        }

        var result = IsBinary64Long(total)
            ? new IntegerValue((long)total)
            : FromBinary64(total, span, isFloat: true);
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            a.Unit, b.Unit, sign: +1, span, Registry);
        return AttachLinearAlgebraUnit(result, unit, fixup, span);
    }

    private static CalcValue Float64Linspace(
        ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length != 3)
        {
            throw ArityError("linspace", expected: "3 arguments", got: args.Length, span);
        }

        var (unit, endFactor) = ReconcileCompatibleUnits(args[0], args[1], "linspace", span);
        var start = ToBinary64(args[0], span);
        var end = ToBinary64(args[1], span) * (double)endFactor;
        var count = ToVectorCount(args[2], "linspace", span);
        if (count == 0)
        {
            return new VectorValue([]) { Unit = unit };
        }

        if (count == 1)
        {
            return new VectorValue([FromBinary64(start, span, tightenIntegral: true)]) { Unit = unit };
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>((int)count);
        for (var i = 0L; i < count; i++)
        {
            var fraction = (double)i / (count - 1);
            var value = ((1d - fraction) * start) + (fraction * end);
            builder.Add(FromBinary64(value, span, tightenIntegral: true));
        }

        return new VectorValue(builder.MoveToImmutable()) { Unit = unit };
    }

    private static CalcValue Float64Sort(CalcValue arg, SourceSpan span)
    {
        var vector = RequireVector(arg, "sort", span);
        if (ContainsNaN(vector))
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "'sort' cannot order a vector containing NaN",
                hint: "filter NaNs out before sorting");
        }

        return vector.Elements.Length <= 1
            ? vector
            : vector with
            {
                Elements = vector.Elements
                    .OrderBy(element => ToBinary64(element, span))
                    .ToImmutableArray(),
            };
    }

    private static CalcValue Float64Det(CalcValue arg, SourceSpan span)
    {
        var matrix = ToSquareBinary64Matrix(arg, "det", span, out var size);
        var determinant = DeterminantByElimination(matrix, size);
        var result = FromBinary64(determinant, span, isFloat: true);
        var unit = UnitArithmetic.CombinePower(
            arg.Unit, exponentUnit: null, exponentValue: size, span);
        return AttachLinearAlgebraUnit(result, unit, 1m, span);
    }

    private static CalcValue Float64Inv(CalcValue arg, SourceSpan span)
    {
        var matrix = ToSquareBinary64Matrix(arg, "inv", span, out var size);
        var result = MatrixFromBinary64(
            InvertByGaussJordan(matrix, size, span), size, size, span);
        var unit = UnitArithmetic.CombinePower(
            arg.Unit, exponentUnit: null, exponentValue: -1m, span);
        return AttachLinearAlgebraUnit(result, unit, 1m, span);
    }

    private static CalcValue Float64Cross(
        ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length != 2)
        {
            throw ArityError("cross", expected: "2 arguments", got: args.Length, span);
        }

        var left = ToBinary64Vector(args[0], "cross", span);
        var right = ToBinary64Vector(args[1], "cross", span);
        if (left.Length != 3 || right.Length != 3)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                "cross requires two 3-vectors",
                hint: "cross is defined only for length-3 vectors, e.g. cross [1,2,3] [4,5,6]");
        }

        var result = new[]
        {
            (left[1] * right[2]) - (left[2] * right[1]),
            (left[2] * right[0]) - (left[0] * right[2]),
            (left[0] * right[1]) - (left[1] * right[0]),
        };
        var vectorResult = VectorFromBinary64(result, span);
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            args[0].Unit, args[1].Unit, sign: +1, span, Registry);
        return AttachLinearAlgebraUnit(vectorResult, unit, fixup, span);
    }

    private static CalcValue Float64Solve(
        ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length != 2)
        {
            throw ArityError("solve", expected: "2 arguments", got: args.Length, span);
        }

        var matrix = ToSquareBinary64Matrix(args[0], "solve", span, out var size);
        var right = ToBinary64Vector(args[1], "solve", span);
        if (right.Length != size)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                $"solve requires b length {size} to match A's {size} rows, got {right.Length}");
        }

        var result = VectorFromBinary64(
            SolveByElimination(matrix, right, size, span), span);
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            args[1].Unit, args[0].Unit, sign: -1, span, Registry);
        return AttachLinearAlgebraUnit(result, unit, fixup, span);
    }

    private static double[,] ToSquareBinary64Matrix(
        CalcValue arg, string name, SourceSpan span, out int size)
    {
        if (arg is not MatrixValue matrix)
        {
            throw new CalcError(ErrorKind.Type, span,
                $"{name} requires a matrix, not {TypeWithIndefiniteArticle(arg)}",
                hint: $"{name} is defined for square matrices, e.g. {name} [1, 2; 3, 4]");
        }

        if (matrix.Rows != matrix.Cols || matrix.Rows == 0)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                $"{name} requires a square matrix, got {matrix.Rows}×{matrix.Cols}");
        }

        size = matrix.Rows;
        var result = new double[size, size];
        if (matrix.TryGetPackedFloat64Span(out var f64))
        {
            var idx = 0;
            for (var row = 0; row < size; row++)
            {
                for (var column = 0; column < size; column++, idx++)
                {
                    var v = f64[idx];
                    if (double.IsNaN(v))
                    {
                        throw new CalcError(ErrorKind.Domain, span, "matrix contains NaN");
                    }

                    result[row, column] = v;
                }
            }

            return result;
        }

        if (matrix.TryGetPackedDecimalSpan(out var dec))
        {
            var hasNaN = matrix.HasNaN;
            var idx = 0;
            for (var row = 0; row < size; row++)
            {
                for (var column = 0; column < size; column++, idx++)
                {
                    if (hasNaN && matrix.IsNaNAt(idx))
                    {
                        throw new CalcError(ErrorKind.Domain, span, "matrix contains NaN");
                    }

                    result[row, column] = (double)dec[idx];
                }
            }

            return result;
        }

        if (matrix.TryGetPackedInt64Span(out var i64))
        {
            var hasNaN = matrix.HasNaN;
            var idx = 0;
            for (var row = 0; row < size; row++)
            {
                for (var column = 0; column < size; column++, idx++)
                {
                    if (hasNaN && matrix.IsNaNAt(idx))
                    {
                        throw new CalcError(ErrorKind.Domain, span, "matrix contains NaN");
                    }

                    result[row, column] = i64[idx];
                }
            }

            return result;
        }

        for (var row = 0; row < size; row++)
        {
            for (var column = 0; column < size; column++)
            {
                result[row, column] = ToBinary64(matrix.At(row, column), span);
            }
        }

        return result;
    }

    private static double[] ToBinary64Vector(
        CalcValue arg, string name, SourceSpan span)
    {
        var vector = RequireVector(arg, name, span);
        var result = new double[vector.Length];
        if (vector.IsPackedFloat64)
        {
            var f64 = vector.AsFloat64Span();
            for (var i = 0; i < f64.Length; i++)
            {
                if (double.IsNaN(f64[i]))
                {
                    throw new CalcError(ErrorKind.Domain, span, "vector contains NaN");
                }

                result[i] = f64[i];
            }

            return result;
        }

        if (vector.IsPackedDecimal)
        {
            var dec = vector.AsDecimalSpan();
            var hasNaN = vector.HasNaN;
            for (var i = 0; i < dec.Length; i++)
            {
                if (hasNaN && vector.IsNaNAt(i))
                {
                    throw new CalcError(ErrorKind.Domain, span, "vector contains NaN");
                }

                result[i] = (double)dec[i];
            }

            return result;
        }

        if (vector.IsPackedInt64)
        {
            var i64 = vector.AsInt64Span();
            var hasNaN = vector.HasNaN;
            for (var i = 0; i < i64.Length; i++)
            {
                if (hasNaN && vector.IsNaNAt(i))
                {
                    throw new CalcError(ErrorKind.Domain, span, "vector contains NaN");
                }

                result[i] = i64[i];
            }

            return result;
        }

        for (var i = 0; i < vector.Length; i++)
        {
            result[i] = ToBinary64(vector.ElementAt(i), span);
        }

        return result;
    }

    private static double DeterminantByElimination(double[,] source, int size)
    {
        var matrix = (double[,])source.Clone();
        var determinant = 1d;
        for (var column = 0; column < size; column++)
        {
            var pivotRow = FindPivot(matrix, size, column);
            if (matrix[pivotRow, column] == 0d)
            {
                return 0d;
            }

            if (pivotRow != column)
            {
                SwapRows(matrix, size, pivotRow, column);
                determinant = -determinant;
            }

            var pivot = matrix[column, column];
            determinant *= pivot;
            for (var row = column + 1; row < size; row++)
            {
                var factor = matrix[row, column] / pivot;
                for (var innerColumn = column; innerColumn < size; innerColumn++)
                {
                    matrix[row, innerColumn] -= factor * matrix[column, innerColumn];
                }
            }
        }

        return determinant;
    }

    private static double[,] InvertByGaussJordan(
        double[,] source, int size, SourceSpan span)
    {
        var augmented = new double[size, 2 * size];
        for (var row = 0; row < size; row++)
        {
            for (var column = 0; column < size; column++)
            {
                augmented[row, column] = source[row, column];
            }

            augmented[row, size + row] = 1d;
        }

        for (var column = 0; column < size; column++)
        {
            var pivotRow = FindPivot(augmented, size, column);
            if (augmented[pivotRow, column] == 0d)
            {
                throw SingularError("inv", span);
            }

            if (pivotRow != column)
            {
                SwapRows(augmented, 2 * size, pivotRow, column);
            }

            var pivot = augmented[column, column];
            for (var innerColumn = 0; innerColumn < 2 * size; innerColumn++)
            {
                augmented[column, innerColumn] /= pivot;
            }

            for (var row = 0; row < size; row++)
            {
                if (row == column)
                {
                    continue;
                }

                var factor = augmented[row, column];
                for (var innerColumn = 0; innerColumn < 2 * size; innerColumn++)
                {
                    augmented[row, innerColumn] -= factor * augmented[column, innerColumn];
                }
            }
        }

        var inverse = new double[size, size];
        for (var row = 0; row < size; row++)
        {
            for (var column = 0; column < size; column++)
            {
                inverse[row, column] = augmented[row, size + column];
            }
        }

        return inverse;
    }

    private static double[] SolveByElimination(
        double[,] source, double[] right, int size, SourceSpan span)
    {
        // Flat row-major [A | b] buffer with SIMD-accelerated elimination for fast O(n^3) solves.
        var stride = size + 1;
        var augmented = new double[size * stride];
        for (var row = 0; row < size; row++)
        {
            var rowOff = row * stride;
            for (var column = 0; column < size; column++)
            {
                augmented[rowOff + column] = source[row, column];
            }

            augmented[rowOff + size] = right[row];
        }

        var vecWidth = System.Numerics.Vector<double>.Count;
        var augSpan = augmented.AsSpan();

        for (var column = 0; column < size; column++)
        {
            var pivotRow = column;
            var bestMag = Math.Abs(augSpan[(column * stride) + column]);
            for (var r = column + 1; r < size; r++)
            {
                var mag = Math.Abs(augSpan[(r * stride) + column]);
                if (mag > bestMag)
                {
                    bestMag = mag;
                    pivotRow = r;
                }
            }

            if (bestMag == 0d)
            {
                throw SingularError("solve", span);
            }

            var colOff = column * stride;
            if (pivotRow != column)
            {
                var pivOff = pivotRow * stride;
                for (var c = column; c <= size; c++)
                {
                    (augSpan[colOff + c], augSpan[pivOff + c]) = (augSpan[pivOff + c], augSpan[colOff + c]);
                }
            }

            var invPivot = 1d / augSpan[colOff + column];
            var pivotSlice = augSpan.Slice(colOff, stride);

            for (var row = column + 1; row < size; row++)
            {
                var rowOff = row * stride;
                var factor = augSpan[rowOff + column] * invPivot;
                if (factor == 0d)
                {
                    continue;
                }

                augSpan[rowOff + column] = 0d;
                var rowSlice = augSpan.Slice(rowOff, stride);
                var c = column + 1;
                if (System.Numerics.Vector.IsHardwareAccelerated && (stride - c) >= vecWidth)
                {
                    var vFactor = new System.Numerics.Vector<double>(factor);
                    var limit = stride - vecWidth;
                    for (; c <= limit; c += vecWidth)
                    {
                        var vRow = new System.Numerics.Vector<double>(rowSlice.Slice(c, vecWidth));
                        var vPiv = new System.Numerics.Vector<double>(pivotSlice.Slice(c, vecWidth));
                        (vRow - (vFactor * vPiv)).CopyTo(rowSlice.Slice(c, vecWidth));
                    }
                }

                for (; c <= size; c++)
                {
                    rowSlice[c] -= factor * pivotSlice[c];
                }
            }
        }

        var result = new double[size];
        for (var row = size - 1; row >= 0; row--)
        {
            var rowOff = row * stride;
            var value = augSpan[rowOff + size];
            for (var column = row + 1; column < size; column++)
            {
                value -= augSpan[rowOff + column] * result[column];
            }

            result[row] = value / augSpan[rowOff + row];
        }

        return result;
    }

    private static MatrixValue MatrixFromBinary64(
        double[,] data, int rows, int columns, SourceSpan span)
    {
        var flat = new double[rows * columns];
        var idx = 0;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++, idx++)
            {
                var v = data[row, column];
                if (!double.IsFinite(v))
                {
                    throw new CalcError(
                        ErrorKind.Overflow, span,
                        "result exceeds representable range");
                }

                flat[idx] = v == 0d ? 0d : v;
            }
        }

        return MatrixValue.WrapFloat64s(rows, columns, flat, isFloat: false);
    }

    private static VectorValue VectorFromBinary64(double[] data, SourceSpan span)
    {
        var flat = new double[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            var v = data[i];
            if (!double.IsFinite(v))
            {
                throw new CalcError(
                    ErrorKind.Overflow, span,
                    "result exceeds representable range");
            }

            flat[i] = v == 0d ? 0d : v;
        }

        return VectorValue.WrapFloat64s(flat, isFloat: false);
    }

    private static CalcValue AttachLinearAlgebraUnit(
        CalcValue result,
        UnitDimension? unit,
        decimal magnitudeFixup,
        SourceSpan span)
    {
        var scaled = magnitudeFixup == 1m
            ? result
            : ScaleLinearAlgebraResult(result, magnitudeFixup, span);
        return scaled with { Unit = unit };
    }

    private static CalcValue ScaleLinearAlgebraResult(
        CalcValue value, decimal factor, SourceSpan span) => value switch
        {
            IntegerValue integer => FromDecimal(integer.Value * factor),
            ScalarValue { Binary64Value: { } binary } scalar => FromBinary64(
                binary * (double)factor,
                span,
                isFloat: scalar.IsFloat),
            ScalarValue scalar => new ScalarValue(
                scalar.Value * factor,
                scalar.IsFloat),
            Types.ComplexValue { Binary64Real: { } re, Binary64Imaginary: { } im } =>
                FromBinary64Complex(re * (double)factor, im * (double)factor, span),
            Types.ComplexValue complex => new Types.ComplexValue(
                complex.Real * factor,
                complex.Imaginary * factor),
            VectorValue vector => ScalePackedOrGeneralVector(vector, factor, span),
            MatrixValue matrix => ScalePackedOrGeneralMatrix(matrix, factor, span),
            NaNValue => value,
            _ => throw DomainOrType(value, span),
        };

    private static VectorValue ScalePackedOrGeneralVector(
        VectorValue vector, decimal factor, SourceSpan span)
    {
        if (vector.IsPackedFloat64)
        {
            var src = vector.AsFloat64Span();
            var dst = new double[src.Length];
            var dFactor = (double)factor;
            for (var i = 0; i < src.Length; i++)
            {
                var v = src[i];
                if (double.IsNaN(v))
                {
                    dst[i] = double.NaN;
                }
                else
                {
                    var scaled = v * dFactor;
                    if (!double.IsFinite(scaled))
                    {
                        throw new CalcError(ErrorKind.Overflow, span, "result exceeds representable range");
                    }

                    dst[i] = scaled;
                }
            }

            return VectorValue.WrapFloat64s(dst, vector.PackedIsFloat) with { Unit = vector.Unit };
        }

        if (vector.IsPackedDecimal)
        {
            var src = vector.AsDecimalSpan();
            var dst = new decimal[src.Length];
            var hasNaN = vector.HasNaN;
            for (var i = 0; i < src.Length; i++)
            {
                if (!hasNaN || !vector.IsNaNAt(i))
                {
                    dst[i] = src[i] * factor;
                }
            }

            return VectorValue.FromDecimals(
                System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                vector.PackedIsFloat,
                vector.NaNBits,
                vector.NaNCount) with
            {
                Unit = vector.Unit,
            };
        }

        return vector with
        {
            Elements = vector.Elements
                .Select(element => element is NaNValue
                    ? element
                    : ScaleLinearAlgebraResult(element, factor, span))
                .ToImmutableArray(),
        };
    }

    private static MatrixValue ScalePackedOrGeneralMatrix(
        MatrixValue matrix, decimal factor, SourceSpan span)
    {
        if (matrix.TryGetPackedFloat64Span(out var f64))
        {
            var dst = new double[f64.Length];
            var dFactor = (double)factor;
            for (var i = 0; i < f64.Length; i++)
            {
                var v = f64[i];
                if (double.IsNaN(v))
                {
                    dst[i] = double.NaN;
                }
                else
                {
                    var scaled = v * dFactor;
                    if (!double.IsFinite(scaled))
                    {
                        throw new CalcError(ErrorKind.Overflow, span, "result exceeds representable range");
                    }

                    dst[i] = scaled;
                }
            }

            return MatrixValue.WrapFloat64s(matrix.Rows, matrix.Cols, dst, matrix.PackedIsFloat) with { Unit = matrix.Unit };
        }

        if (matrix.TryGetPackedDecimalSpan(out var dec))
        {
            var dst = new decimal[dec.Length];
            var hasNaN = matrix.HasNaN;
            for (var i = 0; i < dec.Length; i++)
            {
                if (!hasNaN || !matrix.IsNaNAt(i))
                {
                    dst[i] = dec[i] * factor;
                }
            }

            return MatrixValue.FromDecimals(
                matrix.Rows,
                matrix.Cols,
                System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                matrix.PackedIsFloat,
                matrix.NaNBits,
                matrix.NaNCount) with
            {
                Unit = matrix.Unit,
            };
        }

        return matrix with
        {
            Elements = matrix.Elements
                .Select(element => element is NaNValue
                    ? element
                    : ScaleLinearAlgebraResult(element, factor, span))
                .ToImmutableArray(),
        };
    }

    private static int FindPivot(double[,] matrix, int rows, int column)
    {
        var best = column;
        var bestMagnitude = Math.Abs(matrix[column, column]);
        for (var row = column + 1; row < rows; row++)
        {
            var magnitude = Math.Abs(matrix[row, column]);
            if (magnitude > bestMagnitude)
            {
                best = row;
                bestMagnitude = magnitude;
            }
        }

        return best;
    }

    private static void SwapRows(
        double[,] matrix, int width, int firstRow, int secondRow)
    {
        for (var column = 0; column < width; column++)
        {
            (matrix[firstRow, column], matrix[secondRow, column]) =
                (matrix[secondRow, column], matrix[firstRow, column]);
        }
    }

    private static double ToBinary64(CalcValue value, SourceSpan span) => value switch
    {
        IntegerValue integer => integer.Value,
        ScalarValue { Binary64Value: { } binary } => binary,
        ScalarValue scalar => (double)scalar.Value,
        _ => throw DomainOrType(value, span),
    };

    private static CalcValue Float64ComplexSqrt(
        Types.ComplexValue value,
        SourceSpan span,
        UnitDimension? rootUnit,
        decimal fixup)
    {
        var (real, imaginary) = Float64ComplexComponents(value);
        var result = System.Numerics.Complex.Sqrt(
            new System.Numerics.Complex(real, imaginary));
        var scale = (double)fixup;
        var complex = FromBinary64Complex(
            SnapBinary64Component(result.Real * scale),
            SnapBinary64Component(result.Imaginary * scale),
            span);
        return rootUnit is { } unit ? complex with { Unit = unit } : complex;
    }

    private static (double Real, double Imaginary) Float64ComplexComponents(
        Types.ComplexValue value) =>
        value is { Binary64Real: { } real, Binary64Imaginary: { } imaginary }
            ? (real, imaginary)
            : ((double)value.Real, (double)value.Imaginary);

    private static Types.ComplexValue FromBinary64Complex(
        double real, double imaginary, SourceSpan span)
    {
        if (!double.IsFinite(real) || !double.IsFinite(imaginary))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "complex result exceeds representable range",
                hint: "the float64 engine rejects infinite complex components");
        }

        return new Types.ComplexValue(
            Binary64DecimalShadow(real),
            Binary64DecimalShadow(imaginary),
            real,
            imaginary);
    }

    private static decimal Binary64DecimalShadow(double value)
    {
        try
        {
            return (decimal)value;
        }
        catch (OverflowException)
        {
            return decimal.Zero;
        }
    }

    private static double SnapBinary64Component(double value)
    {
        var nearest = Math.Round(value);
        var tolerance = Math.Max(1d, Math.Abs(value)) * 1e-15;
        return Math.Abs(value - nearest) <= tolerance ? nearest : value;
    }

    private static CalcValue FromBinary64(
        double value,
        SourceSpan span,
        bool isFloat = true,
        bool tightenIntegral = false)
    {
        if (!double.IsFinite(value))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "result exceeds representable range",
                hint: "the float64 engine rejects Infinity; reduce the input magnitude");
        }

        if (tightenIntegral && IsBinary64Long(value))
        {
            return new IntegerValue((long)value);
        }

        decimal shadow;
        try
        {
            shadow = (decimal)value;
        }
        catch (OverflowException)
        {
            // Compatibility only. All float64-aware code must consume Binary64Value.
            shadow = decimal.Zero;
        }

        return new ScalarValue(shadow, isFloat, value);
    }

    private static bool IsBinary64Long(double value) =>
        value >= long.MinValue && value <= long.MaxValue && value == Math.Truncate(value);

    // Helper: enforce arity 1 and dispatch to the angle-aware function.
    private static CalcValue UnarySafe(string name, ImmutableArray<CalcValue> args,
        SourceSpan span, Func<CalcValue, SourceSpan, CalcValue> fn)
    {
        if (args.Length != 1)
            throw ArityError(name, expected: "1 argument", got: args.Length, span);
        return fn(args[0], span);
    }

    // Adapt a 1-arg implementation into the variadic table shape, enforcing arity 1.
    private static Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue> Unary(
        string name, Func<CalcValue, SourceSpan, CalcValue> fn) =>
        (args, span) =>
        {
            if (args.Length != 1)
            {
                throw ArityError(name, expected: "1 argument", got: args.Length, span);
            }

            return fn(args[0], span);
        };

    // Adapt a 2-arg implementation into the variadic table shape, enforcing arity 2.
    private static Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue> Binary(
        string name, Func<CalcValue, CalcValue, SourceSpan, CalcValue> fn) =>
        (args, span) =>
        {
            if (args.Length != 2)
            {
                throw ArityError(name, expected: "2 arguments", got: args.Length, span);
            }

            return fn(args[0], args[1], span);
        };

    // Adapt a 3-arg implementation into the variadic table shape, enforcing arity 3.
    private static Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue> Ternary(
        string name, Func<CalcValue, CalcValue, CalcValue, SourceSpan, CalcValue> fn) =>
        (args, span) =>
        {
            if (args.Length != 3)
            {
                throw ArityError(name, expected: "3 arguments", got: args.Length, span);
            }

            return fn(args[0], args[1], args[2], span);
        };

    private static CalcError ArityError(string name, string expected, int got, SourceSpan span) =>
        new(ErrorKind.Arity, span, $"'{name}' requires {expected}, got {got}",
            hint: ErrorHints.Arity);

    // -------------------------------------------------------------------------
    // P1-009: sqrt/cbrt/abs/sign/floor/ceil
    // -------------------------------------------------------------------------

    // sqrt/cbrt: double-backed root; re-tighten to an exact integer when integral.
    //
    // P5-007: complex promotion is gated by the 'complex' and 'strict' flags.
    // The two-parameter overload is the full version used by the Apply dispatch;
    // the parameterless version (used by the table entry) always promotes (default behavior).
    private static CalcValue Sqrt(CalcValue arg, SourceSpan span) => Sqrt(arg, span, complex: true, strict: false);

    private static CalcValue Sqrt(CalcValue arg, SourceSpan span, bool complex, bool strict)
    {
        var (rootUnit, fixup) = UnitArithmetic.CombineRoot(arg.Unit, 2, span, Registry);

        // A complex argument: take the principal complex square root.
        // An explicit complex input is not an implicit promotion, so the gate does NOT apply.
        if (arg is Types.ComplexValue cx)
        {
            var complexResult = ComplexSqrt(cx, fixup);
            return rootUnit is { } cu ? complexResult with { Unit = cu } : complexResult;
        }

        var x = ToDecimal(arg, span);
        if (x < 0m)
        {
            // P5-007: complex promotion is gated. Promote iff complex-on AND not strict
            // (spec §12 §1559: strict implies no implicit complex promotion; --complex off
            // disables it outright). Predicate: promote iff complex == true && !strict.
            if (!complex || strict)
            {
                throw new CalcError(ErrorKind.Domain, span,
                    "sqrt of a negative number requires complex mode",
                    hint: "enable complex mode (--complex on) or omit --strict");
            }

            var promoted = ComplexSqrt(new Types.ComplexValue(x, 0m), fixup);
            return rootUnit is { } pu ? promoted with { Unit = pu } : promoted;
        }

        var rootValue = FromRoot(Math.Sqrt((double)x) * (double)fixup);
        return rootUnit is { } u ? rootValue with { Unit = u } : rootValue;
    }

    // Principal complex square root via polar form, with integer re-tightening of
    // each component so floating-point noise (e.g. 6.1e-17) rounds to 0.
    // For z = r·e^(iθ): sqrt(z) = sqrt(r) · e^(iθ/2)
    //   re' = sqrt(r) · cos(θ/2)
    //   im' = sqrt(r) · sin(θ/2)
    // A component within SnapEpsilon of an integer is snapped to that integer so
    // sqrt(-1) renders as exactly 0+1i rather than 6e-17+1i.
    private static CalcValue ComplexSqrt(Types.ComplexValue z, decimal fixup = 1m)
    {
        var r = double.Hypot((double)z.Real, (double)z.Imaginary);
        var theta = Math.Atan2((double)z.Imaginary, (double)z.Real);
        var sqrtR = Math.Sqrt(r) * (double)fixup;
        var re = sqrtR * Math.Cos(theta / 2.0);
        var im = sqrtR * Math.Sin(theta / 2.0);
        return new Types.ComplexValue(SnapToInteger(re), SnapToInteger(im));
    }

    private static CalcValue Cbrt(CalcValue arg, SourceSpan span)
    {
        var (rootUnit, fixup) = UnitArithmetic.CombineRoot(arg.Unit, 3, span, Registry);
        var rootValue = FromRoot(Math.Cbrt((double)ToDecimal(arg, span)) * (double)fixup);
        return rootUnit is { } u ? rootValue with { Unit = u } : rootValue;
    }

    private static CalcValue Abs(CalcValue arg, SourceSpan span)
    {
        var magnitude = arg switch
        {
            IntegerValue i => AbsInteger(i, span),
            ScalarValue s => new ScalarValue(Math.Abs(s.Value), s.IsFloat),
            // Complex magnitude: sqrt(re² + im²), computed via double.Hypot for overflow
            // safety, then integer-retightened so abs(3+4i) prints 5, not 5.0.
            Types.ComplexValue c => FromRoot(double.Hypot((double)c.Real, (double)c.Imaginary)),
            _ => throw DomainOrType(arg, span),
        };

        // abs preserves the unit: |−5 m| = 5 m, |(3+4i) Ohm| = 5 Ohm (spec §6, §8).
        return arg.Unit is { } unit ? magnitude with { Unit = unit } : magnitude;
    }

    private static IntegerValue AbsInteger(IntegerValue i, SourceSpan span)
    {
        try
        {
            return new IntegerValue(checked(Math.Abs(i.Value)));
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                "abs of the minimum integer has no representable result",
                hint: "long.MinValue has no positive two's-complement counterpart");
        }
    }

    private static CalcValue Sign(CalcValue arg, SourceSpan span) =>
        new IntegerValue(Math.Sign(ToDecimal(arg, span)));

    private static CalcValue Floor(CalcValue arg, SourceSpan span)
    {
        var floored = Math.Floor(ToDecimal(arg, span));
        try
        {
            var result = new IntegerValue(checked((long)floored));
            return arg.Unit is { } unit ? result with { Unit = unit } : result;
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                "result of floor() is too large to represent as an integer",
                hint: "the value exceeds the 64-bit integer range");
        }
    }

    private static CalcValue Ceil(CalcValue arg, SourceSpan span)
    {
        var ceiled = Math.Ceiling(ToDecimal(arg, span));
        try
        {
            var result = new IntegerValue(checked((long)ceiled));
            return arg.Unit is { } unit ? result with { Unit = unit } : result;
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                "result of ceil() is too large to represent as an integer",
                hint: "the value exceeds the 64-bit integer range");
        }
    }

    // -------------------------------------------------------------------------
    // P1-010 / P5-005: trig family — angle-aware.
    // Forward trig converts INPUT from the session angle mode to radians.
    // Inverse trig converts the radian OUTPUT back to the session angle mode.
    // In Radians mode (the default) both conversions are identity, keeping the
    // path byte-identical to the pre-P5 behaviour.
    //
    // P5-007: when strict == true, each trig function first calls
    // RequireAngleOrDimensionless to reject unit-bearing non-angle arguments
    // (e.g. sin(5 m) → UnitMismatch). Dimensionless and pure-angle (rad/deg/grad)
    // arguments are always allowed.
    // -------------------------------------------------------------------------

    // P5-007: Pure-angle predicate: Angle exponent 1, every other dimension exponent 0.
    // Matches rad, deg, grad from units.tsv (column A = 1, all others 0).
    private static bool IsPureAngle(UnitDimension d) =>
        d.Angle == 1 && d.Length == 0 && d.Mass == 0 && d.Time == 0 && d.Current == 0 &&
        d.Temperature == 0 && d.Amount == 0 && d.Luminosity == 0 && d.Data == 0;

    // P5-007 strict trig guard: argument must be dimensionless or a pure angle unit (rad/deg/grad).
    // Only called when strict == true; non-strict callers bypass this check entirely.
    private static void RequireAngleOrDimensionless(CalcValue arg, string name, SourceSpan span)
    {
        var u = arg.Unit;
        if (u is null) return;                      // dimensionless: OK
        if (IsPureAngle(u.Value)) return;           // rad/deg/grad: OK
        throw new CalcError(ErrorKind.UnitMismatch, span,
            $"strict mode requires a dimensionless or angle argument to {name}",
            hint: "pass a plain number or an angle (rad/deg/grad)");
    }

    // P5-007 strict exp/log guard: argument must be dimensionless (no angle exception for exp/log).
    // Only called when strict == true.
    private static void RequireDimensionless(CalcValue arg, string name, SourceSpan span)
    {
        if (arg.Unit is not null)
            throw new CalcError(ErrorKind.UnitMismatch, span,
                $"strict mode requires a dimensionless argument to {name}",
                hint: "pass a plain number");
    }

    // Convert an angle in the session mode to radians.
    private static double ToRadians(double v, AngleMode m) => m switch
    {
        AngleMode.Degrees => v * Math.PI / 180.0,
        AngleMode.Gradians => v * Math.PI / 200.0,
        _ => v,
    };

    // Convert a forward-trig argument to radians. An argument carrying an explicit
    // pure-angle unit (rad/deg/grad) is converted from THAT unit via its Scale —
    // the unit's factor to the SI base radian (rad=1, deg=π/180, grad=π/200) — which
    // overrides the session angle mode (spec §12: "Explicit units override: sin(1 rad)
    // works regardless of angle mode"). A dimensionless argument (or any non-angle
    // unit, which is unit-stripped as before) uses the session mode.
    private static double ToRadiansArg(CalcValue arg, AngleMode m, SourceSpan span)
    {
        var magnitude = (double)ToDecimal(arg, span);
        return arg.Unit is { } unit && IsPureAngle(unit)
            ? magnitude * (double)unit.Scale
            : ToRadians(magnitude, m);
    }

    // Convert a radian result back to the session mode.
    private static double FromRadians(double r, AngleMode m) => m switch
    {
        AngleMode.Degrees => r * 180.0 / Math.PI,
        AngleMode.Gradians => r * 200.0 / Math.PI,
        _ => r,
    };

    /// <summary>Returns sin(x), converting x from the session angle mode.</summary>
    private static CalcValue Sin(CalcValue arg, SourceSpan span, AngleMode m = AngleMode.Radians, bool strict = false)
    {
        if (strict) RequireAngleOrDimensionless(arg, "sin", span);
        return FromDouble(Math.Sin(ToRadiansArg(arg, m, span)));
    }

    /// <summary>Returns cos(x), converting x from the session angle mode.</summary>
    private static CalcValue Cos(CalcValue arg, SourceSpan span, AngleMode m = AngleMode.Radians, bool strict = false)
    {
        if (strict) RequireAngleOrDimensionless(arg, "cos", span);
        return FromDouble(Math.Cos(ToRadiansArg(arg, m, span)));
    }

    /// <summary>Returns tan(x), converting x from the session angle mode.</summary>
    private static CalcValue Tan(CalcValue arg, SourceSpan span, AngleMode m = AngleMode.Radians, bool strict = false)
    {
        if (strict) RequireAngleOrDimensionless(arg, "tan", span);
        return FromDouble(Math.Tan(ToRadiansArg(arg, m, span)));
    }

    /// <summary>Returns asin(x); result converted back to the session angle mode. Domain [-1, 1].</summary>
    private static CalcValue Asin(CalcValue arg, SourceSpan span, AngleMode m = AngleMode.Radians, bool strict = false)
    {
        if (strict) RequireDimensionless(arg, "asin", span);
        var x = ToDecimal(arg, span);
        if (x < -1m || x > 1m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "asin is defined only for arguments in [-1, 1]");
        }

        return FromDouble(FromRadians(Math.Asin((double)x), m));
    }

    /// <summary>Returns acos(x); result converted back to the session angle mode. Domain [-1, 1].</summary>
    private static CalcValue Acos(CalcValue arg, SourceSpan span, AngleMode m = AngleMode.Radians, bool strict = false)
    {
        if (strict) RequireDimensionless(arg, "acos", span);
        var x = ToDecimal(arg, span);
        if (x < -1m || x > 1m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "acos is defined only for arguments in [-1, 1]");
        }

        return FromDouble(FromRadians(Math.Acos((double)x), m));
    }

    /// <summary>Returns atan(x); result converted back to the session angle mode.</summary>
    private static CalcValue Atan(CalcValue arg, SourceSpan span, AngleMode m = AngleMode.Radians, bool strict = false)
    {
        if (strict) RequireDimensionless(arg, "atan", span);
        return FromDouble(FromRadians(Math.Atan((double)ToDecimal(arg, span)), m));
    }

    // -------------------------------------------------------------------------
    // P1-010: exp/ln/log family
    // P5-007: strict mode requires dimensionless arguments (no angle exception — spec §1560).
    // -------------------------------------------------------------------------

    /// <summary>Returns e raised to the power x.</summary>
    private static CalcValue Exp(CalcValue arg, SourceSpan span, bool strict = false)
    {
        if (strict) RequireDimensionless(arg, "exp", span);
        return FromDouble(Math.Exp((double)ToDecimal(arg, span)));
    }

    /// <summary>Returns the natural logarithm of x; domain is x &gt; 0.</summary>
    private static CalcValue Ln(CalcValue arg, SourceSpan span, bool strict = false)
    {
        if (strict) RequireDimensionless(arg, "ln", span);
        var x = ToDecimal(arg, span);
        if (x <= 0m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "ln is defined only for positive arguments");
        }

        return FromDouble(Math.Log((double)x));
    }

    /// <summary>Returns log base-10 of x; domain is x &gt; 0.
    /// Used for both <c>log</c> and <c>log10</c> (spec §8: log == base-10).
    /// The <paramref name="name"/> parameter is included in the domain-error message
    /// so that <c>log10 -1</c> names "log10", not "log".</summary>
    private static CalcValue Log10(CalcValue arg, SourceSpan span, string name, bool strict = false)
    {
        if (strict) RequireDimensionless(arg, name, span);
        var x = ToDecimal(arg, span);
        if (x <= 0m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"{name} is defined only for positive arguments");
        }

        return FromDouble(Math.Log10((double)x));
    }

    // -------------------------------------------------------------------------
    // P1-010: round — variadic (1 or 2 args), round-half-even (banker's rounding)
    // -------------------------------------------------------------------------

    /// <summary>
    /// <c>round x</c> — nearest integer, round-half-even ("banker's rounding").<br/>
    /// <c>round x n</c> — to n decimal places, round-half-even. n must be a whole
    /// number in [0, 28] (the range supported by <see cref="decimal"/>).
    /// </summary>
    private static CalcValue Round(ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length is < 1 or > 2)
        {
            throw ArityError("round", expected: "1 or 2 arguments", got: args.Length, span);
        }

        // Preserve any unit carried on the first argument (unit-flow integration fix,
        // P4-006). The unit is re-attached to the result after rounding the magnitude.
        var unit = args[0].Unit;
        var x = ToDecimal(args[0], span);

        if (args.Length == 1)
        {
            // Nearest integer; result is an exact IntegerValue when it fits long.
            var rounded = Math.Round(x, MidpointRounding.ToEven);
            CalcValue result = rounded >= long.MinValue && rounded <= long.MaxValue
                ? new IntegerValue((long)rounded)
                : new ScalarValue(rounded, IsFloat: true);
            return unit is { } u ? result with { Unit = u } : result;
        }

        // 2-arg: round to n decimal places. n must be a dimensionless non-negative integer in
        // decimal's supported range (0..28).
        RequireDimensionlessArgument(args[1], "round", "decimal places", span);
        var places = ToDecimal(args[1], span);
        if (places != Math.Truncate(places) || places < 0m || places > 28m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "round's second argument must be a whole number of decimal places in [0, 28]");
        }

        var rounded2 = Math.Round(x, (int)places, MidpointRounding.ToEven);

        // When places == 0 the result is a whole number — return IntegerValue so
        // it formats identically to the 1-arg form (e.g. "4", not "4.0").
        CalcValue result2;
        if (places == 0m && rounded2 >= long.MinValue && rounded2 <= long.MaxValue)
        {
            result2 = new IntegerValue((long)rounded2);
        }
        else
        {
            result2 = new ScalarValue(rounded2, IsFloat: true);
        }

        return unit is { } u2 ? result2 with { Unit = u2 } : result2;
    }

    // -------------------------------------------------------------------------
    // P1-011: multi-argument math builtins
    // -------------------------------------------------------------------------

    /// <summary>Quadrant-correct arctangent of y/x; result converted back to the session angle mode (spec §8).</summary>
    private static CalcValue Atan2(CalcValue y, CalcValue x, SourceSpan span, AngleMode m = AngleMode.Radians, bool strict = false)
    {
        // P5-007: strict mode requires both arguments to be dimensionless or a pure angle unit.
        if (strict)
        {
            RequireAngleOrDimensionless(y, "atan2", span);
            RequireAngleOrDimensionless(x, "atan2", span);
        }

        var (_, xFactor) = ReconcileCompatibleUnits(y, x, "atan2", span);
        var dy = (double)ToDecimal(y, span);
        var dx = (double)(ToDecimal(x, span) * xFactor);
        return FromDouble(FromRadians(Math.Atan2(dy, dx), m));
    }

    /// <summary>sqrt(x² + y²) computed without intermediate overflow (spec §8).</summary>
    private static CalcValue Hypot(CalcValue x, CalcValue y, SourceSpan span)
    {
        var (unit, yFactor) = ReconcileCompatibleUnits(x, y, "hypot", span);
        var dx = (double)ToDecimal(x, span);
        var dy = (double)(ToDecimal(y, span) * yFactor);
        var result = FromDouble(double.Hypot(dx, dy)); // overflow-safe implementation
        return unit is { } u ? result with { Unit = u } : result;
    }

    /// <summary>Linear interpolation a + t*(b - a) (spec §8). Computed on decimal
    /// for exactness, then integer-retightened so <c>lerp 0 100 0.25</c> prints <c>25</c>.</summary>
    private static CalcValue Lerp(CalcValue a, CalcValue b, CalcValue t, SourceSpan span)
    {
        RequireDimensionlessArgument(t, "lerp", "interpolation factor", span);
        var (unit, bFactor) = ReconcileCompatibleUnits(a, b, "lerp", span);
        var da = ToDecimal(a, span);
        var db = ToDecimal(b, span) * bFactor;
        var dt = ToDecimal(t, span);
        var result = FromDecimal(da + dt * (db - da));
        return unit is { } u ? result with { Unit = u } : result;
    }

    /// <summary>Bounds x to [lo, hi], returning the surviving operand unchanged.
    /// Invalid bounds (lo &gt; hi) raise <see cref="ErrorKind.Domain"/>.</summary>
    private static CalcValue Clamp(CalcValue x, CalcValue lo, CalcValue hi, SourceSpan span)
    {
        var (xv, lov) = ReconcileDecimalPair(x, lo, "clamp", span);
        var (_, hiv) = ReconcileDecimalPair(x, hi, "clamp", span);
        if (lov > hiv)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "clamp requires lo <= hi",
                hint: "the lower bound must not exceed the upper bound");
        }

        if (xv < lov) return lo;   // return the ORIGINAL operand value, preserving its type and unit
        if (xv > hiv) return hi;
        return x;
    }

    /// <summary>Greatest common divisor of two integer-valued inputs (spec §8).</summary>
    private static CalcValue Gcd(CalcValue a, CalcValue b, SourceSpan span)
    {
        var ai = ToInteger(a, span, "gcd");
        var bi = ToInteger(b, span, "gcd");
        if (ai == long.MinValue || bi == long.MinValue)
        {
            // abs(long.MinValue) = 2^63 is not representable as a long (max is 2^63-1).
            throw new CalcError(ErrorKind.Overflow, span,
                "gcd operand is out of range: abs(long.MinValue) is not representable as a 64-bit integer",
                hint: "the value -9223372036854775808 cannot be represented positively in 64 bits");
        }

        return new IntegerValue(GcdLong(ai, bi));
    }

    /// <summary>Least common multiple of two integer-valued inputs (spec §8).</summary>
    private static CalcValue Lcm(CalcValue a, CalcValue b, SourceSpan span)
    {
        var ai = ToInteger(a, span, "lcm");
        var bi = ToInteger(b, span, "lcm");
        if (ai == long.MinValue || bi == long.MinValue)
        {
            // abs(long.MinValue) = 2^63 is not representable as a long (max is 2^63-1).
            throw new CalcError(ErrorKind.Overflow, span,
                "lcm operand is out of range: abs(long.MinValue) is not representable as a 64-bit integer",
                hint: "the value -9223372036854775808 cannot be represented positively in 64 bits");
        }

        if (ai == 0 || bi == 0)
        {
            return new IntegerValue(0);
        }

        var g = GcdLong(ai, bi);
        try
        {
            // Divide before multiply to limit overflow; abs for the non-negative convention.
            return new IntegerValue(checked(Math.Abs(ai / g * bi)));
        }
        catch (OverflowException)
        {
            throw new CalcError(ErrorKind.Overflow, span,
                "lcm result is too large to represent as a 64-bit integer");
        }
    }

    /// <summary>Euclidean remainder — always non-negative (spec §5, §8). Distinct
    /// from the floored-modulo <c>%</c> operator. <c>rem _ 0</c> is division-by-zero.</summary>
    private static CalcValue Rem(CalcValue a, CalcValue b, SourceSpan span)
    {
        var (unit, bFactor) = ReconcileCompatibleUnits(a, b, "rem", span);
        var av = ToDecimal(a, span);
        var bv = ToDecimal(b, span) * bFactor;
        if (bv == 0m)
        {
            throw new CalcError(ErrorKind.DivisionByZero, span,
                "remainder by zero",
                hint: "check that the divisor is non-zero");
        }

        var m = av % bv;                          // C# decimal % is truncated (sign of dividend)
        var r = m < 0m ? m + Math.Abs(bv) : m;   // shift into [0, |b|)
        CalcValue result = bFactor == 1m && a is IntegerValue && b is IntegerValue
            ? new IntegerValue((long)r)
            : bFactor != 1m
                ? FromDecimal(r)
                : new ScalarValue(r, IsFloat: false);
        return unit is { } u ? result with { Unit = u } : result;
    }

    // -------------------------------------------------------------------------
    // P1-012: combinatorics — factorial / nCr / nPr
    // Inputs are non-negative integers (Domain otherwise). Results are computed
    // exactly on decimal; a value exceeding decimal range raises Overflow. A
    // result exceeding long but within decimal promotes to an integer-origin
    // ScalarValue (the P1-016 promotion path), printed bare / scientific.
    // -------------------------------------------------------------------------

    /// <summary>n! — the product 1·2·…·n. Domain: non-negative integers
    /// (spec §8). <c>factorial 0</c> = 1. Overflows decimal at 28! → Overflow.</summary>
    private static CalcValue Factorial(CalcValue arg, SourceSpan span)
    {
        var n = ToNonNegativeInteger(arg, span, "factorial");
        try
        {
            decimal result = 1m;
            for (long k = 2; k <= n; k++)
            {
                result = checked(result * k);
            }

            return FromCountingResult(result);
        }
        catch (OverflowException)
        {
            throw new CalcError(ErrorKind.Overflow, span,
                "factorial result is too large to represent",
                hint: "the largest representable factorial is 27!");
        }
    }

    /// <summary>nPr — permutations: n·(n-1)·…·(n-r+1). Domain: non-negative
    /// integers; r &gt; n yields 0 (no permutations) per spec convention.</summary>
    private static CalcValue Npr(CalcValue nArg, CalcValue rArg, SourceSpan span)
    {
        var n = ToNonNegativeInteger(nArg, span, "nPr");
        var r = ToNonNegativeInteger(rArg, span, "nPr");
        if (r > n)
        {
            return new IntegerValue(0);
        }

        try
        {
            decimal result = 1m;
            for (long i = 0; i < r; i++)
            {
                result = checked(result * (n - i));
            }

            return FromCountingResult(result);
        }
        catch (OverflowException)
        {
            throw OverflowFor("nPr", span);
        }
    }

    /// <summary>nCr — combinations (n choose r). Domain: non-negative integers;
    /// r &gt; n yields 0. Computed by the incremental binomial identity so the
    /// running value is integral at every step and overflow is deferred.</summary>
    private static CalcValue Ncr(CalcValue nArg, CalcValue rArg, SourceSpan span)
    {
        var n = ToNonNegativeInteger(nArg, span, "nCr");
        var r = ToNonNegativeInteger(rArg, span, "nCr");
        if (r > n)
        {
            return new IntegerValue(0);
        }

        // Symmetry: C(n, r) == C(n, n-r); pick the smaller r to shrink the loop.
        var k = Math.Min(r, n - r);
        try
        {
            decimal result = 1m;
            for (long i = 1; i <= k; i++)
            {
                // result *= (n - k + i); result /= i  — exact at each step.
                result = checked(result * (n - k + i)) / i;
            }

            return FromCountingResult(result);
        }
        catch (OverflowException)
        {
            throw OverflowFor("nCr", span);
        }
    }

    // Coerce an argument to a non-negative long for combinatorics functions.
    // Accepts an IntegerValue or an exactly-integral ScalarValue. A fractional
    // value, a negative value, or a value outside long range raises Domain, with
    // the spec's wording ('<name>' requires a non-negative integer, got <v>).
    private static long ToNonNegativeInteger(CalcValue value, SourceSpan span, string name)
    {
        RequireDimensionlessArgument(value, name, "integer argument", span);
        var d = ToDecimal(value, span);   // raises Type for non-numeric (e.g. boolean)
        if (d != Math.Truncate(d))
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' requires an integer, got {Render(d)}");
        }

        if (d < 0m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' requires a non-negative integer, got {Render(d)}",
                hint: ErrorHints.NonNegativeInteger);
        }

        if (d > long.MaxValue)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' argument is too large",
                hint: "the argument exceeds the 64-bit integer range");
        }

        return (long)d;
    }

    // A non-negative counting result: fits long → exact IntegerValue; otherwise
    // (within decimal range but over long) → integer-origin ScalarValue, which the
    // formatter prints bare / in scientific notation (P1-016 promotion path).
    private static CalcValue FromCountingResult(decimal result) =>
        result <= long.MaxValue
            ? new IntegerValue((long)result)
            : new ScalarValue(result, IsFloat: false);

    // Render a decimal argument for an error message, invariantly and without a
    // spurious ".0" for whole numbers (so factorial -1 reports "-1", not "-1.0").
    private static string Render(decimal d) =>
        d == Math.Truncate(d) && d >= long.MinValue && d <= long.MaxValue
            ? ((long)d).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : d.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static CalcError OverflowFor(string name, SourceSpan span) =>
        new(ErrorKind.Overflow, span, $"{name} result is too large to represent");

    // -------------------------------------------------------------------------
    // P2-008: temperature conversions — offset-aware (spec §6, engineering §5.6).
    // Each absolute scale u satisfies  T_K = magnitude*u.Scale + u.Offset.
    // We convert the source magnitude to kelvin via its own scale+offset, then to
    // the requested target scale+offset. The required offsets live in the unit
    // catalog (units.tsv); this type owns a private registry to read them, so the
    // constants are defined in exactly one place. Calc.Core stays I/O-free.
    // -------------------------------------------------------------------------

    /// <summary>Private registry for resolving temperature unit metadata (offsets + scales).
    /// Same pattern as <see cref="Evaluation.Evaluator"/> — embedded resource, no I/O.</summary>
    private static readonly UnitRegistry Registry = new();

    private static CalcValue Trapz(CalcValue xs, CalcValue ys, SourceSpan span, bool useFloat64 = false) =>
        Numerics.NumericalCalculus.Trapz(xs, ys, Registry, useFloat64, span);

    private static CalcValue ToKelvin(CalcValue arg, SourceSpan span) =>
        ConvertTemperature(arg, "K", "toK", span);

    private static CalcValue ToCelsius(CalcValue arg, SourceSpan span) =>
        ConvertTemperature(arg, "degC", "toCelsius", span);

    private static CalcValue ToFahrenheit(CalcValue arg, SourceSpan span) =>
        ConvertTemperature(arg, "degF", "toFahrenheit", span);

    /// <summary>
    /// Convert a temperature-bearing argument to <paramref name="targetName"/>.
    /// The argument must carry a temperature dimension whose unit is one of the
    /// absolute scales (K, degC, degF); anything else (no unit, a non-temperature
    /// unit, an offset-free delta unit) raises <see cref="ErrorKind.UnitMismatch"/>.
    /// </summary>
    private static CalcValue ConvertTemperature(
        CalcValue arg, string targetName, string fnName, SourceSpan span)
    {
        var magnitude = ToTemperatureMagnitude(arg, fnName, span);
        var source = arg.Unit!.Value;   // non-null: ToTemperatureMagnitude guaranteed it
        var target = Registry.Resolve(targetName)!.Value;

        // Source magnitude → kelvin → target magnitude (engineering §5.6 formula).
        var kelvin = magnitude * source.Scale + source.Offset;
        var result = (kelvin - target.Offset) / target.Scale;

        return FromTemperatureResult(result) with { Unit = target with { DisplayName = targetName } };
    }

    /// <summary>
    /// Validates that <paramref name="arg"/> is an absolute temperature value and returns
    /// its magnitude. A dimensionless value, a non-temperature unit, or an offset-free
    /// temperature unit (deltaC/deltaF) raises <see cref="ErrorKind.UnitMismatch"/>.
    /// A non-number magnitude (boolean/string/complex/NaN) raises
    /// <see cref="ErrorKind.Type"/> via <c>ToDecimal</c>.
    /// </summary>
    private static decimal ToTemperatureMagnitude(CalcValue arg, string fnName, SourceSpan span)
    {
        if (arg.Unit is not { } unit || !IsAbsoluteTemperature(unit))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"'{fnName}' expects an absolute temperature (degC, degF, or K)",
                hint: "attach a temperature unit, e.g. toK(20 degC)");
        }

        return ToDecimal(arg, span);   // raises Type for a non-number magnitude
    }

    /// <summary>
    /// Returns <see langword="true"/> when the unit is a pure temperature dimension
    /// with a non-zero offset or is kelvin itself (absolute scale). Excludes
    /// deltaC/deltaF (Offset 0, non-kelvin) which are difference units, not absolute
    /// scales — converting a difference to an absolute temperature is meaningless.
    /// <para>
    /// K and deltaC have identical <see cref="UnitDimension"/> structs (Temperature=1,
    /// Scale=1, Offset=0), so we distinguish them by <see cref="UnitDimension.DisplayName"/>.
    /// </para>
    /// </summary>
    private static bool IsAbsoluteTemperature(in UnitDimension unit) =>
        IsPureTemperatureDimension(unit) &&
        (unit.Offset != 0m || IsKelvinByName(unit));

    /// <summary>K is the only offset-free absolute temperature — identified by name,
    /// since K and deltaC share the same Scale/Offset/dimension vector.</summary>
    private static bool IsKelvinByName(in UnitDimension unit) =>
        unit.DisplayName is "K";

    /// <summary>True when all dimension exponents except Temperature are zero and Temperature == 1.</summary>
    private static bool IsPureTemperatureDimension(in UnitDimension d) =>
        d.Temperature == 1 && d.Length == 0 && d.Mass == 0 && d.Time == 0 &&
        d.Current == 0 && d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    /// <summary>
    /// A temperature result re-tightens to an exact <see cref="IntegerValue"/> when
    /// whole (so <c>toFahrenheit(20 degC)</c> prints '68 degF', not '68.0 degF').
    /// Non-whole results keep their decimal digits via <see cref="ScalarValue"/> with
    /// <c>IsFloat: true</c>. Mirrors the <c>FromDecimal</c> / <c>lerp</c> pattern.
    /// <para>
    /// Results are rounded to <see cref="ValueFormatter.DefaultPrecision"/> significant
    /// digits before the integer-tightening check. The offset computation involving the
    /// 28-digit literal for degF's offset can produce residuals like 67.9999...9 rather
    /// than exactly 68; rounding to 12 significant digits snaps these to the intended value
    /// and matches what the formatter would display.
    /// </para>
    /// </summary>
    private static CalcValue FromTemperatureResult(decimal result)
    {
        // Round to formatter precision (12 sig digits) to snap near-integer residuals
        // that arise from limited decimal precision in the offset computation.
        // 12 significant digits: matches ValueFormatter.DefaultPrecision (spec §10).
        var rounded = RoundToSignificantDigits(result, 12);
        return rounded == Math.Truncate(rounded) && rounded >= long.MinValue && rounded <= long.MaxValue
            ? new IntegerValue((long)rounded)
            : new ScalarValue(rounded, IsFloat: true);
    }

    /// <summary>
    /// Rounds <paramref name="value"/> to <paramref name="digits"/> significant
    /// figures. A zero value is returned unchanged.
    /// </summary>
    private static decimal RoundToSignificantDigits(decimal value, int digits)
    {
        if (value == 0m) return 0m;
        var magnitude = (int)Math.Floor(Math.Log10((double)Math.Abs(value)));
        var decimalPlaces = Math.Max(0, digits - magnitude - 1);
        return Math.Round(value, decimalPlaces, MidpointRounding.AwayFromZero);
    }

    // -------------------------------------------------------------------------
    // Shared helpers
    // -------------------------------------------------------------------------

    // A double-backed transcendental result. An integral result in long range
    // becomes an exact IntegerValue (log 1000 → 3); otherwise a float scalar
    // that renders with a decimal point (exp 1 → 2.71828182846). Same semantics
    // as FromRoot; named separately so trig/log call sites read clearly.
    private static CalcValue FromDouble(double result) => FromRoot(result);

    // A root/transcendental result that is *exactly* integer-valued in double
    // stays an IntegerValue (sqrt 49 → 7, log 1000 → 3). Otherwise float scalar.
    //
    // Two-stage check:
    //  1. The double must be an exact integer (d == Math.Truncate(d)). This
    //     guards against doubles that are very close to but not equal to an
    //     integer (e.g. 3.0000000000000018 from ln(exp(3)) via decimal round-trip
    //     — the decimal cast happens to be 3m, but the double is not exact).
    //     NOTE: this alone would reject ln(exp 3) since its double is NOT exact.
    //  2. Additionally, if the double is not exactly integer but the decimal cast
    //     has scale 0 (no fractional digits stored), it is treated as an integer.
    //     This handles results like ln(exp 3) where double ≈ 3.0000000000000018
    //     but (decimal)≈3m (scale 0). See the scale via Decimal.GetBits()[3]>>16.
    //
    // Cases that must NOT re-tighten:
    //  - tan(pi/4): double = 0.9999999999999999, (decimal) = 1.0 with scale 1
    //    → scale > 0 means the decimal knows it has fractional storage → float.
    //  - sin(pi/6): double ≈ 0.49999…, decimal ≈ 0.5 with scale 1 → float.
    //
    // Cases that MUST re-tighten:
    //  - log(1000): double = 3.0 exactly → double check passes → integer.
    //  - ln(exp 3): double = 3.000...018 (not exact), but decimal = 3m scale 0
    //    → scale check passes → integer.
    //  - sqrt(49): double = 7.0 exactly → double check passes → integer.
    private static CalcValue FromRoot(double result)
    {
        var asDecimal = (decimal)result;

        // Check 1: double is exactly integer.
        bool doubleIsInteger = result == Math.Truncate(result);

        // Check 2: decimal has scale 0 (no fractional digits) and is numerically
        // a whole number — i.e. the decimal representation is a bare integer.
        int scale = (Decimal.GetBits(asDecimal)[3] >> 16) & 0xFF;
        bool decimalIsWholeNumberWithScaleZero = scale == 0 && asDecimal == Math.Truncate(asDecimal);

        if ((doubleIsInteger || decimalIsWholeNumberWithScaleZero)
            && asDecimal >= long.MinValue && asDecimal <= long.MaxValue)
        {
            return new IntegerValue((long)asDecimal);
        }

        return new ScalarValue(asDecimal, IsFloat: true);
    }

    // Delegate to the shared MathHelpers.SnapToInteger so SnapToInteger is
    // defined in exactly one place (Calc.Core.Evaluation.MathHelpers).
    private static decimal SnapToInteger(double value) => Evaluation.MathHelpers.SnapToInteger(value);

    private static decimal ToDecimal(CalcValue value, SourceSpan span)
    {
        try
        {
            return value switch
            {
                IntegerValue integer => integer.Value,
                ScalarValue { Binary64Value: { } binary } => (decimal)binary,
                ScalarValue scalar => scalar.Value,
                _ => throw DomainOrType(value, span),
            };
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "value exceeds the decimal range required by this operation",
                hint: "use a float64-aware operation or reduce the input magnitude");
        }
    }

    // A non-numeric argument (e.g. a boolean) is a type error anchored at the callee.
    private static CalcError DomainOrType(CalcValue value, SourceSpan span) => new(
        ErrorKind.Type, span,
        $"this function expects a number, not a {value.GetType().Name}");

    // A decimal result that is exactly integer-valued in long range becomes an
    // IntegerValue (lerp 0 100 0.25 → 25); otherwise a float ScalarValue so that
    // fractional decimal results print with a decimal point.
    private static CalcValue FromDecimal(decimal result) =>
        result == Math.Truncate(result) && result >= long.MinValue && result <= long.MaxValue
            ? new IntegerValue((long)result)
            : new ScalarValue(result, IsFloat: true);

    // Coerce an argument to a long for integer-only functions (gcd/lcm). Accepts an
    // IntegerValue or an exactly-integral ScalarValue; a fractional scalar or a value
    // outside long range raises ErrorKind.Domain naming the function.
    private static long ToInteger(CalcValue value, SourceSpan span, string name)
    {
        RequireDimensionlessArgument(value, name, "integer argument", span);
        var d = ToDecimal(value, span);
        if (d != Math.Truncate(d) || d < long.MinValue || d > long.MaxValue)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"{name} requires integer arguments");
        }

        return (long)d;
    }

    // Euclid's algorithm on the absolute values; gcd(0, 0) = 0.
    // Precondition: neither a nor b is long.MinValue (callers Gcd/Lcm guard this).
    private static long GcdLong(long a, long b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a;
    }

    // -------------------------------------------------------------------------
    // P3-004: construction functions — zeros, ones, identity, linspace (spec §7).
    // Counts are non-negative integers (Domain otherwise). Sizes are bounded by
    // spec §17: vectors ≤ 1,000,000 elements, matrices ≤ 1000×1000 (Overflow).
    // -------------------------------------------------------------------------

    // Spec §17 size limits. Duplicated from Evaluator.MaxCollectionElements (which is
    // private); consolidating into a shared Limits class is a future cleanup.
    private const long MaxVectorElements = 1_000_000;
    private const long MaxMatrixDimension = 1_000;

    /// <summary>zeros n — a length-n vector of integer 0 (spec §7). zeros 0 → [].</summary>
    private static CalcValue Zeros(CalcValue arg, SourceSpan span) =>
        FilledVector(arg, "zeros", span, new IntegerValue(0));

    /// <summary>ones n — a length-n vector of integer 1 (spec §7). ones 0 → [].</summary>
    private static CalcValue Ones(CalcValue arg, SourceSpan span) =>
        FilledVector(arg, "ones", span, new IntegerValue(1));

    /// <summary>Builds a length-n vector whose every element is <paramref name="fill"/>.</summary>
    private static CalcValue FilledVector(CalcValue arg, string name, SourceSpan span, CalcValue fill)
    {
        var n = ToVectorCount(arg, name, span);
        if (fill is IntegerValue iv)
        {
            var values = new long[(int)n];
            if (iv.Value != 0L)
            {
                Array.Fill(values, iv.Value);
            }

            return VectorValue.WrapInt64s(values);
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>((int)n);
        for (var i = 0L; i < n; i++)
        {
            builder.Add(fill);
        }

        return new VectorValue(builder.MoveToImmutable());
    }

    /// <summary>identity n — the n×n identity matrix (spec §7). identity 0 → an empty
    /// 0×0 matrix; identity n with n &gt; 1000 → Overflow (spec §17 1000×1000 limit).</summary>
    private static CalcValue Identity(CalcValue arg, SourceSpan span)
    {
        var n = ToNonNegativeInteger(arg, span, "identity");
        if (n > MaxMatrixDimension)
        {
            throw new CalcError(ErrorKind.Overflow, span,
                $"identity {n} exceeds the maximum matrix dimension of {MaxMatrixDimension}×{MaxMatrixDimension}",
                hint: "the largest constructible identity matrix is 1000×1000");
        }

        var dim = (int)n;
        var values = new long[dim * dim];
        for (var i = 0; i < dim; i++)
        {
            values[(i * dim) + i] = 1L;
        }

        return MatrixValue.WrapInt64s(dim, dim, values);
    }

    /// <summary>linspace a b n — n evenly-spaced points from a to b inclusive (spec §7).
    /// n == 1 → [a]; n == 0 → []. Element i = a + (b - a)*i/(n - 1); each element
    /// re-tightens via <see cref="FromDecimal"/> so whole endpoints print bare
    /// (linspace 0 1 5 → [0, 0.25, 0.5, 0.75, 1]).</summary>
    private static CalcValue Linspace(CalcValue aArg, CalcValue bArg, CalcValue nArg, SourceSpan span)
    {
        var (unit, bFactor) = ReconcileCompatibleUnits(aArg, bArg, "linspace", span);
        var a = ToDecimal(aArg, span);
        var b = ToDecimal(bArg, span) * bFactor;
        var n = ToVectorCount(nArg, "linspace", span);

        if (n == 0)
        {
            return new VectorValue([]) { Unit = unit };
        }

        if (n == 1)
        {
            return new VectorValue([FromDecimal(a)]) { Unit = unit };
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>((int)n);
        var stepDenominator = n - 1;
        for (var i = 0L; i < n; i++)
        {
            var value = a + (b - a) * i / stepDenominator;
            builder.Add(FromDecimal(value));
        }

        return new VectorValue(builder.MoveToImmutable()) { Unit = unit };
    }

    /// <summary>Coerces a construction count to a non-negative long bounded by the spec §17
    /// vector size limit. Raises <see cref="ErrorKind.Domain"/> for negative/fractional values
    /// and <see cref="ErrorKind.Overflow"/> when the count exceeds 1,000,000.</summary>
    private static long ToVectorCount(CalcValue arg, string name, SourceSpan span)
    {
        var n = ToNonNegativeInteger(arg, span, name);
        if (n > MaxVectorElements)
        {
            throw new CalcError(ErrorKind.Overflow, span,
                $"{name} {n} exceeds the maximum vector length of {MaxVectorElements}",
                hint: "the largest constructible vector has 1,000,000 elements");
        }

        return n;
    }

    // -------------------------------------------------------------------------
    // P3-005: matrix / collection functions
    // -------------------------------------------------------------------------

    /// <summary>Transpose a matrix: result[j, i] = source[i, j] (spec §7).</summary>
    private static CalcValue Transpose(CalcValue arg, SourceSpan span)
    {
        if (arg is not MatrixValue m)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"transpose requires a matrix, not {TypeWithIndefiniteArticle(arg)}",
                hint: "transpose is defined for matrices, e.g. transpose [1, 2; 3, 4]");
        }

        var rows = m.Rows;
        var cols = m.Cols;
        var count = rows * cols;

        if (m.TryGetPackedInt64Span(out var i64))
        {
            var dst = new long[count];
            var hasNaN = m.HasNaN;
            var nanBits = hasNaN ? new ulong[(count + 63) >> 6] : null;
            var dstIdx = 0;
            for (var c = 0; c < cols; c++)
            {
                for (var r = 0; r < rows; r++, dstIdx++)
                {
                    var srcIdx = (r * cols) + c;
                    dst[dstIdx] = i64[srcIdx];
                    if (hasNaN && m.IsNaNAt(srcIdx))
                    {
                        nanBits![dstIdx >> 6] |= 1UL << (dstIdx & 63);
                    }
                }
            }

            return MatrixValue.WrapInt64s(cols, rows, dst, nanBits, m.NaNCount) with { Unit = m.Unit };
        }

        if (m.TryGetPackedDecimalSpan(out var dec))
        {
            var dst = new decimal[count];
            var hasNaN = m.HasNaN;
            var nanBits = hasNaN ? new ulong[(count + 63) >> 6] : null;
            var dstIdx = 0;
            for (var c = 0; c < cols; c++)
            {
                for (var r = 0; r < rows; r++, dstIdx++)
                {
                    var srcIdx = (r * cols) + c;
                    dst[dstIdx] = dec[srcIdx];
                    if (hasNaN && m.IsNaNAt(srcIdx))
                    {
                        nanBits![dstIdx >> 6] |= 1UL << (dstIdx & 63);
                    }
                }
            }

            return MatrixValue.WrapDecimals(cols, rows, dst, m.PackedIsFloat, nanBits, m.NaNCount) with { Unit = m.Unit };
        }

        if (m.TryGetPackedFloat64Span(out var f64))
        {
            var dst = new double[count];
            var dstIdx = 0;
            for (var c = 0; c < cols; c++)
            {
                for (var r = 0; r < rows; r++, dstIdx++)
                {
                    dst[dstIdx] = f64[(r * cols) + c];
                }
            }

            return MatrixValue.WrapFloat64s(cols, rows, dst, m.PackedIsFloat) with { Unit = m.Unit };
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(count);
        for (var c = 0; c < cols; c++)
        {
            for (var r = 0; r < rows; r++)
            {
                builder.Add(m.At(r, c));
            }
        }

        return new MatrixValue(cols, rows, builder.MoveToImmutable())
        {
            Unit = m.Unit,
        };
    }

    /// <summary>shape: [n] for a vector, [rows, cols] for a matrix (spec §7).</summary>
    private static CalcValue Shape(CalcValue arg, SourceSpan span) => arg switch
    {
        VectorValue v => new VectorValue([new IntegerValue(v.Length)]),
        MatrixValue mat => new VectorValue([new IntegerValue(mat.Rows), new IntegerValue(mat.Cols)]),
        _ => throw new CalcError(
            ErrorKind.Type, span,
            $"shape requires a vector or matrix, not {TypeWithIndefiniteArticle(arg)}",
            hint: "shape is defined for collections, e.g. shape [1, 2; 3, 4]"),
    };

    /// <summary>length: element count (vector length, or rows×cols for a matrix; spec §7).</summary>
    private static CalcValue Length(CalcValue arg, SourceSpan span) => arg switch
    {
        VectorValue v => new IntegerValue(v.Length),
        MatrixValue mat => new IntegerValue(mat.Rows * mat.Cols),
        _ => throw new CalcError(
            ErrorKind.Type, span,
            $"length requires a vector or matrix, not {TypeWithIndefiniteArticle(arg)}",
            hint: "length is defined for collections, e.g. length [1, 2, 3]"),
    };

    /// <summary>keys r: returns a vector of string field names in insertion order.</summary>
    private static CalcValue Keys(CalcValue arg, SourceSpan span)
    {
        if (arg is not RecordValue record)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"keys requires a record, not {TypeWithIndefiniteArticle(arg)}",
                hint: "pass a record value, e.g. keys { a: 1, b: 2 }");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(record.Fields.Length);
        foreach (var (key, _) in record.Fields)
        {
            builder.Add(new StringValue(key));
        }

        return new VectorValue(builder.MoveToImmutable());
    }

    // -------------------------------------------------------------------------
    // P3-012: collection ops — first, last, reverse, take, drop (spec §7)
    // -------------------------------------------------------------------------

    /// <summary>first v — the first element of a non-empty vector (spec §7).
    /// An empty vector raises <see cref="ErrorKind.EmptyCollection"/>.</summary>
    private static CalcValue First(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "first", span);
        if (v.Length == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                "'first' requires a non-empty vector",
                hint: ErrorHints.EmptyCollection);
        }

        // Re-attach the shared unit when the vector uses the normalised representation
        // (P3-017: a homogeneous-unit vector stores dimensionless elements + shared unit
        // on the VectorValue itself). For per-element-unit or dimensionless vectors the
        // element already carries any unit or none, so the `with` expression is a no-op.
        return ReattachVectorUnit(v, v.ElementAt(0));
    }

    /// <summary>last v — the last element of a non-empty vector (spec §7).
    /// An empty vector raises <see cref="ErrorKind.EmptyCollection"/>.</summary>
    private static CalcValue Last(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "last", span);
        if (v.Length == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                "'last' requires a non-empty vector",
                hint: ErrorHints.EmptyCollection);
        }

        return ReattachVectorUnit(v, v.ElementAt(v.Length - 1));
    }

    // Re-attach the shared unit from a normalised homogeneous-unit vector to a single
    // extracted element. After P3-017 construction-time normalisation, elements of a
    // unit-bearing vector are stored dimensionless; callers that extract one element
    // (first, last, indexing, min, max …) must re-attach the shared unit so the result
    // is unit-bearing. For dimensionless vectors (Unit is null) the element is returned
    // unchanged.
    private static CalcValue ReattachVectorUnit(VectorValue vector, CalcValue element) =>
        vector.Unit is { } shared ? element with { Unit = shared } : element;

    // Re-attach a vector's shared unit to a scalar aggregate (sum/mean/median/stdev).
    // Delegates to the unit-taking overload below using the vector's own unit — the common
    // case where the aggregate's result is dimensionally equal to the input (spec §7).
    //
    // Dimensionless vectors (Unit null) return the result unchanged.
    // NaN carries no unit and is returned as-is.
    private static CalcValue ReattachAggregateUnit(VectorValue v, CalcValue result, bool tightenIntegral) =>
        ReattachAggregateUnit(v.Unit, result, tightenIntegral);

    // Re-attach an explicit unit to a scalar aggregate. Used directly when the result's unit
    // differs from the input vector's unit — e.g. variance (P3-023), whose result is
    // dimensionally the SQUARED input unit (cm -> cm^2 via UnitArithmetic.CombinePower), not
    // the input unit itself.
    //
    // <paramref name="tightenIntegral"/> controls the "179 cm" rule (spec §7):
    //   true  — mean/median/stdev/variance path: if the float-promoted result is an exact
    //           integer, re-tighten to IntegerValue+unit so "179.0 cm" formats as "179 cm".
    //   false — sum path: float-ness from a genuinely-float element is intentional; preserve
    //           it. Unit-vector elements are normalised to non-float at construction, so
    //           sum [1.5 m, 2.5 m] → "4 m" (not "4.0 m"); the float path applies only to
    //           dimensionless float vectors (e.g. sum [1.5, 2.5] → "4.0").
    //
    // A null unit (dimensionless) returns the result unchanged. NaN carries no unit and is
    // returned as-is.
    private static CalcValue ReattachAggregateUnit(UnitDimension? unit, CalcValue result, bool tightenIntegral) =>
        unit is not { } u
            ? result
            : result switch
            {
                IntegerValue i => i with { Unit = u },
                ScalarValue { Binary64Value: { } binary } when tightenIntegral
                    && IsBinary64Long(binary)
                    => new IntegerValue((long)binary) { Unit = u },
                ScalarValue { Value: var d } when tightenIntegral
                    && d == Math.Truncate(d) && d >= long.MinValue && d <= long.MaxValue
                    => new IntegerValue((long)d) { Unit = u },
                ScalarValue s => s with { Unit = u },
                NaNValue => result,
                _ => result with { Unit = u },
            };

    /// <summary>reverse v — the vector with its elements reversed (spec §7).
    /// <c>reverse []</c> returns <c>[]</c>.</summary>
    private static CalcValue Reverse(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "reverse", span);
        return v with { Elements = ImmutableArray.CreateRange(v.Elements.Reverse()) };
    }

    /// <summary>take n v — the first n elements of v, clamped to [0, length] (spec §7).
    /// <c>take 10 [1,2,3]</c> returns <c>[1,2,3]</c> (never over-reads); <c>take 0 v</c>
    /// returns <c>[]</c>. n must be a non-negative integer
    /// (<see cref="ErrorKind.Domain"/> otherwise).</summary>
    private static CalcValue Take(CalcValue countArg, CalcValue vecArg, SourceSpan span)
    {
        var n = ToCount(countArg, "take", span);
        var v = RequireVector(vecArg, "take", span,
            hint: "take is defined for vectors with a count, e.g. take 3 [1, 2, 3]");
        var k = (int)Math.Min(n, v.Elements.Length);
        return v with { Elements = VectorSlice(v.Elements, 0, k) };
    }

    /// <summary>drop n v — v without its first n elements, clamped (spec §7).
    /// <c>drop 10 [1,2,3]</c> returns <c>[]</c>. n must be a non-negative integer.</summary>
    private static CalcValue Drop(CalcValue countArg, CalcValue vecArg, SourceSpan span)
    {
        var n = ToCount(countArg, "drop", span);
        var v = RequireVector(vecArg, "drop", span,
            hint: "drop is defined for vectors with a count, e.g. drop 3 [1, 2, 3]");
        var k = (int)Math.Min(n, v.Elements.Length);
        return v with { Elements = VectorSlice(v.Elements, k, v.Elements.Length - k) };
    }

    /// <summary>Returns an <see cref="ImmutableArray{CalcValue}"/> slice [start, start+length).</summary>
    private static ImmutableArray<CalcValue> VectorSlice(ImmutableArray<CalcValue> elements, int start, int length)
    {
        if (length == 0)
        {
            return ImmutableArray<CalcValue>.Empty;
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(length);
        for (var i = start; i < start + length; i++)
        {
            builder.Add(elements[i]);
        }

        return builder.MoveToImmutable();
    }

    /// <summary>Coerce a take/drop count to a non-negative long. Accepts an integer or an
    /// exactly-integral scalar; a fractional or negative value raises
    /// <see cref="ErrorKind.Domain"/>. No upper clamp (the count is bounded by the operand
    /// length).</summary>
    private static long ToCount(CalcValue value, string name, SourceSpan span)
    {
        RequireDimensionlessArgument(value, name, "count", span);
        var d = ToDecimal(value, span);   // raises Type for a non-number
        if (d != Math.Truncate(d))
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' requires an integer count, got {Render(d)}");
        }

        if (d < 0m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' requires a non-negative count, got {Render(d)}");
        }

        return d > long.MaxValue ? long.MaxValue : (long)d;   // clamped by length anyway
    }

    // -------------------------------------------------------------------------
    // P3-013: collection ops — sort, unique, zip, flatten, contains (spec §7)
    // -------------------------------------------------------------------------

    /// <summary>sort v — a vector sorted ascending by numeric value (spec §7, engineering §14.1).
    /// Unit-bearing vectors are normalised to the first element's unit at construction
    /// (P3-017 NormalizeVectorUnits), so the elements reaching sort are bare magnitudes and
    /// the shared unit rides on the VectorValue; incompatible dimensions are rejected as
    /// <see cref="ErrorKind.UnitMismatch"/> before sort ever runs. sort [] → []. A NaN element
    /// raises <see cref="ErrorKind.Domain"/> (no defined order), matching sortBy.</summary>
    private static CalcValue Sort(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "sort", span);

        // NaN has no defined order, so reject it before any early-return —
        // including the single-element case sort [NaN] (matches sortBy).
        if (ContainsNaN(v))
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "'sort' cannot order a vector containing NaN",
                hint: "filter NaNs out before sorting");
        }

        if (v.Elements.Length <= 1)
        {
            return v;   // empty / single — already sorted; unit preserved
        }

        // Elements are already dimensionless after construction-time unit normalisation
        // (engineering §14.1/§16.4); we order the bare magnitudes and v with { Elements }
        // preserves the shared unit. OrderBy is a stable sort.
        var sorted = v.Elements
            .OrderBy(e => ToDecimal(e, span))
            .ToImmutableArray();
        return v with { Elements = sorted };
    }

    /// <summary>unique v — v with duplicates removed, first-occurrence order
    /// preserved (spec §7). unique [] → []. Element equality reuses
    /// <see cref="ElementsEqual"/>.</summary>
    private static CalcValue Unique(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "unique", span);
        var result = ImmutableArray.CreateBuilder<CalcValue>();
        foreach (var e in v.Elements)
        {
            if (!result.Any(kept => ElementsEqual(kept, e, span)))
            {
                result.Add(e);
            }
        }

        return v with { Elements = result.ToImmutable() };
    }

    /// <summary>zip a b — pair two equal-length vectors into an N×2 matrix where
    /// row i is [a[i], b[i]] (spec §7; calc has no tuple type). Unequal lengths
    /// raise <see cref="ErrorKind.DimensionMismatch"/>.</summary>
    private static CalcValue Zip(CalcValue aArg, CalcValue bArg, SourceSpan span)
    {
        var a = RequireVector(aArg, "zip", span);
        var b = RequireVector(bArg, "zip", span);
        if (a.Elements.Length != b.Elements.Length)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"zip requires vectors of equal length, got {a.Elements.Length} and {b.Elements.Length}");
        }

        var n = a.Elements.Length;
        var builder = ImmutableArray.CreateBuilder<CalcValue>(n * 2);
        UnitDimension? sharedUnit = null;
        var rightFactor = 1m;
        var useSharedUnit = a.Unit is { } leftUnit
            && b.Unit is { } rightUnit
            && leftUnit.Offset == 0m
            && rightUnit.Offset == 0m
            && Registry.AreDimensionsCompatible(leftUnit, rightUnit);
        if (useSharedUnit)
        {
            sharedUnit = a.Unit;
            rightFactor = b.Unit.GetValueOrDefault().Scale
                / a.Unit.GetValueOrDefault().Scale;
        }

        for (var i = 0; i < n; i++)
        {
            if (useSharedUnit)
            {
                builder.Add(a.Elements[i]);
                builder.Add(rightFactor == 1m || b.Elements[i] is NaNValue
                    ? b.Elements[i]
                    : ScaleLinearAlgebraResult(b.Elements[i], rightFactor, span));
            }
            else
            {
                builder.Add(ReattachVectorUnit(a, a.Elements[i]));
                builder.Add(ReattachVectorUnit(b, b.Elements[i]));
            }
        }

        return new MatrixValue(n, 2, builder.MoveToImmutable())
        {
            Unit = sharedUnit,
        };
    }

    /// <summary>flatten c — a row-major flat vector from a vector-of-vectors or a
    /// matrix (spec §7). A matrix's elements are already row-major; an already-flat
    /// vector passes through unchanged. flatten [] → [].</summary>
    private static CalcValue Flatten(CalcValue arg, SourceSpan span)
    {
        switch (arg)
        {
            case MatrixValue m:
                return m.ToFlatVector(); // row-major, packed storage & shared unit preserved
            case VectorValue v:
                if (v.Elements.All(element => element is not VectorValue))
                {
                    return v;
                }

                var builder = ImmutableArray.CreateBuilder<CalcValue>();
                foreach (var e in v.Elements)
                {
                    if (e is VectorValue inner)
                    {
                        builder.AddRange(inner.Elements.Select(
                            element => ReattachVectorUnit(inner, element)));
                    }
                    else
                    {
                        builder.Add(e);   // flat / mixed: pass the element through
                    }
                }

                return NormalizeFlattenedVector(builder.ToImmutable(), span);
            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"flatten requires a vector or matrix, not {TypeWithIndefiniteArticle(arg)}",
                    hint: "flatten is defined for a vector-of-vectors or a matrix, e.g. flatten [[1, 2], [3, 4]]");
        }
    }

    private static VectorValue NormalizeFlattenedVector(
        ImmutableArray<CalcValue> elements, SourceSpan span)
    {
        if (elements.IsEmpty || elements.Any(e => e is VectorValue or MatrixValue))
        {
            return new VectorValue(elements);
        }

        if (elements[0].Unit is not { } shared)
        {
            if (elements.Any(e => e.Unit is not null))
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    "cannot flatten mixed dimensionless and unit-bearing elements",
                    hint: "give every element a compatible unit, or none");
            }

            return new VectorValue(elements);
        }

        if (shared.Offset != 0m)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"cannot flatten absolute temperatures ({shared.DisplayName})",
                hint: "use toK, toCelsius, or toFahrenheit before flattening");
        }

        var normalized = ImmutableArray.CreateBuilder<CalcValue>(elements.Length);
        foreach (var element in elements)
        {
            if (element.Unit is not { } eu)
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    "cannot flatten mixed dimensionless and unit-bearing elements",
                    hint: "give every element a compatible unit, or none");
            }

            if (eu.Offset != 0m)
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    $"cannot flatten absolute temperatures ({eu.DisplayName})",
                    hint: "use toK, toCelsius, or toFahrenheit before flattening");
            }

            if (!Registry.AreDimensionsCompatible(shared, eu))
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    $"cannot flatten {UnitNaming.CategoryName(shared)} and {UnitNaming.CategoryName(eu)} into one vector",
                    hint: "all flattened elements must share a compatible unit");
            }

            if (element is NaNValue)
            {
                normalized.Add(new NaNValue());
                continue;
            }

            var factor = eu.Scale / shared.Scale;
            if (element is ScalarValue { Binary64Value: { } binary } scalar)
            {
                normalized.Add(FromBinary64(binary * (double)factor, span, tightenIntegral: !scalar.IsFloat));
            }
            else if (factor == 1m)
            {
                normalized.Add(element with { Unit = null });
            }
            else
            {
                var scaled = ToDecimal(element, span) * factor;
                normalized.Add(
                    scaled == Math.Truncate(scaled) && scaled >= long.MinValue && scaled <= long.MaxValue
                        ? new IntegerValue((long)scaled)
                        : new ScalarValue(scaled, IsFloat: true));
            }
        }

        return new VectorValue(normalized.MoveToImmutable()) { Unit = shared };
    }

    /// <summary>contains v x — whether vector v contains element x (spec §7), via
    /// unit-aware numeric value equality (so 1 m contains 100 cm, and 2 contains 2.0).
    /// Incompatible dimensions raise <see cref="ErrorKind.UnitMismatch"/>.
    /// contains [] x → false.</summary>
    private static CalcValue Contains(CalcValue vecArg, CalcValue elem, SourceSpan span)
    {
        var v = RequireVector(vecArg, "contains", span);
        return new BooleanValue(v.Elements.Any(
            e => ElementsEqual(ReattachVectorUnit(v, e), elem, span)));
    }

    /// <summary>Element equality for unique/contains: numeric values compare by
    /// unit-aware magnitude (so 2 equals 2.0 and 1 m equals 100 cm; incompatible
    /// dimensions raise <see cref="ErrorKind.UnitMismatch"/>). Non-numeric elements
    /// fall back to structural record equality.</summary>
    private static bool ElementsEqual(CalcValue a, CalcValue b, SourceSpan span)
    {
        if (a is NaNValue || b is NaNValue)
        {
            return false;
        }

        if (a is (IntegerValue or ScalarValue) && b is (IntegerValue or ScalarValue))
        {
            if (a is ScalarValue { Binary64Value: not null }
                || b is ScalarValue { Binary64Value: not null })
            {
                var (fa, fb) = ReconcileFloat64Pair(a, b, "contains", span);
                return fa == fb;
            }

            var (da, db) = ReconcileDecimalPair(a, b, "contains", span);
            return da == db;
        }

        return a.Equals(b);   // VectorValue/BooleanValue/etc. structural record equality
    }

    // -------------------------------------------------------------------------
    // P3-006: linear algebra (spec §7, engineering §12 — naive O(n³))
    // -------------------------------------------------------------------------

    private const decimal SingularPivotTolerance = 1e-12m;

    // Decimal arithmetic accumulates O(n) tiny rounding errors over divisions.
    // Round results to this many decimal places to snap near-integers (e.g.
    // -1.9999999999999999999999999998) to exact values (-2) while preserving
    // meaningful fractions (1.5, -0.5, 0.3333...).
    private const int EliminationResultDecimalPlaces = 14;

    /// <summary>Determinant of a square matrix via Gaussian elimination with partial
    /// pivoting (spec §7). Always float-promoted for display (det [1,2;3,4] → -2.0).</summary>
    private static CalcValue Det(CalcValue arg, SourceSpan span)
    {
        var a = ToSquareDecimalMatrix(arg, "det", span, out var n);
        var det = DeterminantByElimination(a, n);           // 0 for singular — allowed for det
        var result = new ScalarValue(det, IsFloat: true);   // always print with a decimal point
        var unit = UnitArithmetic.CombinePower(
            arg.Unit, exponentUnit: null, exponentValue: n, span);
        return AttachLinearAlgebraUnit(result, unit, 1m, span);
    }

    /// <summary>Inverse of a non-singular square matrix via Gauss-Jordan on [A | I].
    /// A singular matrix raises <see cref="ErrorKind.SingularMatrix"/>.</summary>
    private static CalcValue Inv(CalcValue arg, SourceSpan span)
    {
        var a = ToSquareDecimalMatrix(arg, "inv", span, out var n);
        var inv = InvertByGaussJordan(a, n, span);          // throws SingularMatrix
        var result = MatrixFromDecimals(inv, n, n);         // per-element re-tighten
        var unit = UnitArithmetic.CombinePower(
            arg.Unit, exponentUnit: null, exponentValue: -1m, span);
        return AttachLinearAlgebraUnit(result, unit, 1m, span);
    }

    /// <summary>Euclidean (L2) norm of a vector. Float-promoted (norm [3,4] → 5.0).</summary>
    private static CalcValue Norm(CalcValue arg, SourceSpan span)
    {
        var vector = RequireVector(arg, "norm", span);
        var v = ToDecimalVector(arg, "norm", span);
        decimal sumSq = 0m;
        foreach (var x in v)
        {
            sumSq += x * x;
        }

        var value = (decimal)Math.Sqrt((double)sumSq);
        var result = new ScalarValue(value, IsFloat: true); // always print with a decimal point
        return AttachLinearAlgebraUnit(result, vector.Unit, 1m, span);
    }

    /// <summary>Dot product of two equal-length vectors (dot [1,2,3] [4,5,6] → 32).</summary>
    private static CalcValue Dot(CalcValue aArg, CalcValue bArg, SourceSpan span)
    {
        var left = RequireVector(aArg, "dot", span);
        var right = RequireVector(bArg, "dot", span);
        var a = ToDecimalVector(aArg, "dot", span);
        var b = ToDecimalVector(bArg, "dot", span);
        if (a.Length != b.Length)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                $"dot requires vectors of equal length, got {a.Length} and {b.Length}");
        }

        decimal sum = 0m;
        for (var i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        var result = FromDecimal(sum);                      // exact integers print bare (32)
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            left.Unit, right.Unit, sign: +1, span, Registry);
        return AttachLinearAlgebraUnit(result, unit, fixup, span);
    }

    /// <summary>Cross product of two 3-vectors (cross [1,2,3] [4,5,6] → [-3, 6, -3]).</summary>
    private static CalcValue Cross(CalcValue aArg, CalcValue bArg, SourceSpan span)
    {
        var left = RequireVector(aArg, "cross", span);
        var right = RequireVector(bArg, "cross", span);
        var a = ToDecimalVector(aArg, "cross", span);
        var b = ToDecimalVector(bArg, "cross", span);
        if (a.Length != 3 || b.Length != 3)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                "cross requires two 3-vectors",
                hint: "cross is defined only for length-3 vectors, e.g. cross [1,2,3] [4,5,6]");
        }

        var r = new[]
        {
            (a[1] * b[2]) - (a[2] * b[1]),
            (a[2] * b[0]) - (a[0] * b[2]),
            (a[0] * b[1]) - (a[1] * b[0]),
        };
        var result = VectorFromDecimals(r);                 // exact integers print bare
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            left.Unit, right.Unit, sign: +1, span, Registry);
        return AttachLinearAlgebraUnit(result, unit, fixup, span);
    }

    /// <summary>Solve A x = b by Gaussian elimination with partial pivoting (spec §7).
    /// Preferred over inv(A)*b. Singular A raises <see cref="ErrorKind.SingularMatrix"/>.</summary>
    private static CalcValue Solve(CalcValue aArg, CalcValue bArg, SourceSpan span)
    {
        var vectorValue = RequireVector(bArg, "solve", span);
        var a = ToSquareDecimalMatrix(aArg, "solve", span, out var n);
        var matrixValue = (MatrixValue)aArg;
        var b = ToDecimalVector(bArg, "solve", span);
        if (b.Length != n)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                $"solve requires b length {n} to match A's {n} rows, got {b.Length}");
        }

        var x = SolveByElimination(a, b, n, span);         // throws SingularMatrix
        var result = VectorFromDecimals(x);                 // whole solutions print bare ([5, -6])
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            vectorValue.Unit, matrixValue.Unit, sign: -1, span, Registry);
        return AttachLinearAlgebraUnit(result, unit, fixup, span);
    }

    // ── shape coercion helpers ──────────────────────────────────────────────

    /// <summary>Coerce a <see cref="MatrixValue"/> to a square <c>decimal[,]</c>.
    /// Non-matrix → <see cref="ErrorKind.Type"/>; non-square → <see cref="ErrorKind.DimensionMismatch"/>.</summary>
    private static decimal[,] ToSquareDecimalMatrix(CalcValue arg, string fn, SourceSpan span, out int n)
    {
        if (arg is not MatrixValue m)
        {
            throw new CalcError(ErrorKind.Type, span,
                $"{fn} requires a matrix, not {TypeWithIndefiniteArticle(arg)}",
                hint: $"{fn} is defined for square matrices, e.g. {fn} [1, 2; 3, 4]");
        }

        if (m.Rows != m.Cols || m.Rows == 0)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                $"{fn} requires a square matrix, got {m.Rows}×{m.Cols}");
        }

        n = m.Rows;
        var a = new decimal[n, n];
        if (m.TryGetPackedDecimalSpan(out var dec))
        {
            var hasNaN = m.HasNaN;
            var idx = 0;
            for (var r = 0; r < n; r++)
            {
                for (var c = 0; c < n; c++, idx++)
                {
                    if (hasNaN && m.IsNaNAt(idx))
                    {
                        throw new CalcError(ErrorKind.Domain, span, "matrix contains NaN");
                    }

                    a[r, c] = dec[idx];
                }
            }

            return a;
        }

        if (m.TryGetPackedInt64Span(out var i64))
        {
            var hasNaN = m.HasNaN;
            var idx = 0;
            for (var r = 0; r < n; r++)
            {
                for (var c = 0; c < n; c++, idx++)
                {
                    if (hasNaN && m.IsNaNAt(idx))
                    {
                        throw new CalcError(ErrorKind.Domain, span, "matrix contains NaN");
                    }

                    a[r, c] = i64[idx];
                }
            }

            return a;
        }

        if (m.TryGetPackedFloat64Span(out var f64))
        {
            var idx = 0;
            for (var r = 0; r < n; r++)
            {
                for (var c = 0; c < n; c++, idx++)
                {
                    var v = f64[idx];
                    if (double.IsNaN(v))
                    {
                        throw new CalcError(ErrorKind.Domain, span, "matrix contains NaN");
                    }

                    a[r, c] = (decimal)v;
                }
            }

            return a;
        }

        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                a[r, c] = ToDecimal(m.At(r, c), span);
            }
        }

        return a;
    }

    /// <summary>Coerce a <see cref="VectorValue"/> to <c>decimal[]</c>.
    /// Non-vector → <see cref="ErrorKind.Type"/>.</summary>
    private static decimal[] ToDecimalVector(CalcValue arg, string fn, SourceSpan span)
    {
        if (arg is not VectorValue v)
        {
            throw new CalcError(ErrorKind.Type, span,
                $"{fn} requires a vector, not {TypeWithIndefiniteArticle(arg)}",
                hint: $"{fn} is defined for vectors, e.g. {fn} [1, 2, 3]");
        }

        var result = new decimal[v.Length];
        if (v.IsPackedDecimal)
        {
            var dec = v.AsDecimalSpan();
            var hasNaN = v.HasNaN;
            for (var i = 0; i < dec.Length; i++)
            {
                if (hasNaN && v.IsNaNAt(i))
                {
                    throw new CalcError(ErrorKind.Domain, span, "vector contains NaN");
                }

                result[i] = dec[i];
            }

            return result;
        }

        if (v.IsPackedInt64)
        {
            var i64 = v.AsInt64Span();
            var hasNaN = v.HasNaN;
            for (var i = 0; i < i64.Length; i++)
            {
                if (hasNaN && v.IsNaNAt(i))
                {
                    throw new CalcError(ErrorKind.Domain, span, "vector contains NaN");
                }

                result[i] = i64[i];
            }

            return result;
        }

        for (var i = 0; i < v.Length; i++)
        {
            result[i] = ToDecimal(v.ElementAt(i), span);
        }

        return result;
    }

    private static MatrixValue MatrixFromDecimals(decimal[,] data, int rows, int cols)
    {
        var flat = new decimal[rows * cols];
        var idx = 0;
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++, idx++)
            {
                var v = RoundEliminationResult(data[r, c]);
                flat[idx] = v == 0m ? 0m : v;
            }
        }

        return MatrixValue.WrapDecimals(rows, cols, flat, isFloat: false);
    }

    private static VectorValue VectorFromDecimals(decimal[] data)
    {
        var flat = new decimal[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            var v = RoundEliminationResult(data[i]);
            flat[i] = v == 0m ? 0m : v;
        }

        return VectorValue.WrapDecimals(flat, isFloat: false);
    }

    // Round a decimal result from Gaussian elimination to remove numerical noise.
    // Decimal arithmetic accumulates tiny rounding errors over O(n) divisions, leaving
    // values like -1.9999999999999999999999999998 instead of -2. Rounding to
    // EliminationResultDecimalPlaces preserves meaningful fractions (1.5, -0.5) while
    // eliminating trailing noise.
    private static decimal RoundEliminationResult(decimal value) =>
        Math.Round(value, EliminationResultDecimalPlaces, MidpointRounding.AwayFromZero);

    // ── elimination kernels (decimal, partial pivoting, O(n³)) ───────────────

    /// <summary>Determinant via forward elimination; returns 0 for a singular matrix.</summary>
    private static decimal DeterminantByElimination(decimal[,] source, int n)
    {
        var a = (decimal[,])source.Clone();
        decimal det = 1m;
        for (var col = 0; col < n; col++)
        {
            var pivotRow = FindPivot(a, n, col);
            if (Math.Abs(a[pivotRow, col]) < SingularPivotTolerance)
            {
                return 0m;
            }

            if (pivotRow != col)
            {
                SwapRows(a, n, pivotRow, col);
                det = -det;
            }

            det *= a[col, col];
            for (var r = col + 1; r < n; r++)
            {
                var factor = a[r, col] / a[col, col];
                for (var c = col; c < n; c++)
                {
                    a[r, c] -= factor * a[col, c];
                }
            }
        }

        return det;
    }

    private static decimal[,] InvertByGaussJordan(decimal[,] source, int n, SourceSpan span)
    {
        // Augmented [A | I].
        var aug = new decimal[n, 2 * n];
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                aug[r, c] = source[r, c];
            }

            aug[r, n + r] = 1m;
        }

        for (var col = 0; col < n; col++)
        {
            var pivotRow = FindPivot(aug, n, col);
            if (Math.Abs(aug[pivotRow, col]) < SingularPivotTolerance)
            {
                throw SingularError("inv", span);
            }

            if (pivotRow != col)
            {
                SwapRows(aug, 2 * n, pivotRow, col);
            }

            var pivot = aug[col, col];
            for (var c = 0; c < 2 * n; c++)
            {
                aug[col, c] /= pivot;
            }

            for (var r = 0; r < n; r++)
            {
                if (r == col)
                {
                    continue;
                }

                var factor = aug[r, col];
                for (var c = 0; c < 2 * n; c++)
                {
                    aug[r, c] -= factor * aug[col, c];
                }
            }
        }

        var inv = new decimal[n, n];
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                inv[r, c] = aug[r, n + c];
            }
        }

        return inv;
    }

    private static decimal[] SolveByElimination(decimal[,] source, decimal[] b, int n, SourceSpan span)
    {
        // Augmented [A | b].
        var a = new decimal[n, n + 1];
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                a[r, c] = source[r, c];
            }

            a[r, n] = b[r];
        }

        for (var col = 0; col < n; col++)
        {
            var pivotRow = FindPivot(a, n, col);
            if (Math.Abs(a[pivotRow, col]) < SingularPivotTolerance)
            {
                throw SingularError("solve", span);
            }

            if (pivotRow != col)
            {
                SwapRows(a, n + 1, pivotRow, col);
            }

            for (var r = col + 1; r < n; r++)
            {
                var factor = a[r, col] / a[col, col];
                for (var c = col; c <= n; c++)
                {
                    a[r, c] -= factor * a[col, c];
                }
            }
        }

        // Back-substitution.
        var x = new decimal[n];
        for (var r = n - 1; r >= 0; r--)
        {
            var sum = a[r, n];
            for (var c = r + 1; c < n; c++)
            {
                sum -= a[r, c] * x[c];
            }

            x[r] = sum / a[r, r];
        }

        return x;
    }

    /// <summary>Partial-pivot row selection: row (≥ col) with the largest absolute entry in <paramref name="col"/>.</summary>
    private static int FindPivot(decimal[,] a, int rows, int col)
    {
        var best = col;
        var bestMag = Math.Abs(a[col, col]);
        for (var r = col + 1; r < rows; r++)
        {
            var mag = Math.Abs(a[r, col]);
            if (mag > bestMag)
            {
                bestMag = mag;
                best = r;
            }
        }

        return best;
    }

    private static void SwapRows(decimal[,] a, int width, int r1, int r2)
    {
        for (var c = 0; c < width; c++)
        {
            (a[r1, c], a[r2, c]) = (a[r2, c], a[r1, c]);
        }
    }

    private static CalcError SingularError(string fn, SourceSpan span) => new(
        ErrorKind.SingularMatrix, span,
        $"matrix is singular (determinant is 0); cannot {(fn == "inv" ? "invert" : "solve")}",
        hint: "a singular matrix has no inverse / unique solution");

    // -------------------------------------------------------------------------
    // P3-014: statistics — sum, mean, count, min, max (spec §7)
    // -------------------------------------------------------------------------

    /// <summary>Sum of a vector's elements; <c>sum []</c> = 0; propagates NaN (spec §7).
    /// Natural type: an all-integer vector sums to an integer; any float element makes
    /// the sum a float (so <c>sum [1.5, 2.5]</c> → <c>4.0</c>).</summary>
    private static CalcValue Sum(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "sum", span);
        if (ContainsNaN(v))
        {
            return new NaNValue { Unit = v.Unit };
        }

        decimal total = 0m;
        var hasFloat = false;
        if (v.IsPackedInt64)
        {
            var data = v.AsInt64Span();
            for (var i = 0; i < data.Length; i++)
            {
                total += data[i];
            }
        }
        else if (v.IsPackedDecimal)
        {
            var data = v.AsDecimalSpan();
            for (var i = 0; i < data.Length; i++)
            {
                total += data[i];
            }

            hasFloat = v.PackedIsFloat;
        }
        else if (v.IsPackedFloat64)
        {
            var data = v.AsFloat64Span();
            for (var i = 0; i < data.Length; i++)
            {
                total += (decimal)data[i];
            }

            hasFloat = v.PackedIsFloat;
        }
        else
        {
            foreach (var e in v.Elements)
            {
                total += ToDecimal(e, span);
                if (e is ScalarValue s && s.IsFloat)
                {
                    hasFloat = true;
                }
            }
        }

        // Preserve float nature: if any element was a float, result is a float scalar.
        // tightenIntegral: false — float-ness is preserved when an element is genuinely a
        // float. Unit-vector elements are normalised to non-float (spec §"Vector Display"),
        // so sum [1.5 m, 2.5 m] → "4 m"; the float path applies to dimensionless vectors
        // only (sum [1.5, 2.5] → "4.0").
        CalcValue raw = hasFloat ? new ScalarValue(total, IsFloat: true) : FromDecimal(total);
        return ReattachAggregateUnit(v, raw, tightenIntegral: false);
    }

    /// <summary>Arithmetic mean; always float-promoted (mean [1,2,3] → 3.0). Empty →
    /// <see cref="ErrorKind.EmptyCollection"/>; propagates NaN (spec §7).</summary>
    private static CalcValue Mean(CalcValue arg, SourceSpan span, string fn = "mean")
    {
        var v = RequireVector(arg, fn, span);
        if (v.Length == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                $"'{fn}' requires a non-empty vector",
                hint: ErrorHints.EmptyCollection);
        }

        if (ContainsNaN(v))
        {
            return new NaNValue { Unit = v.Unit };
        }

        decimal total = 0m;
        if (v.IsPackedInt64)
        {
            var data = v.AsInt64Span();
            for (var i = 0; i < data.Length; i++)
            {
                total += data[i];
            }
        }
        else if (v.IsPackedDecimal)
        {
            var data = v.AsDecimalSpan();
            for (var i = 0; i < data.Length; i++)
            {
                total += data[i];
            }
        }
        else if (v.IsPackedFloat64)
        {
            var data = v.AsFloat64Span();
            for (var i = 0; i < data.Length; i++)
            {
                total += (decimal)data[i];
            }
        }
        else
        {
            foreach (var e in v.Elements)
            {
                total += ToDecimal(e, span);
            }
        }

        // tightenIntegral: true — mean [180 cm, …] = 179.0 → "179 cm" (spec §7).
        var raw = new ScalarValue(total / v.Length, IsFloat: true);
        return ReattachAggregateUnit(v, raw, tightenIntegral: true);
    }

    /// <summary>Count of non-NaN elements; contrast <c>length</c>, which counts all (spec §7).</summary>
    private static CalcValue Count(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "count", span);
        return new IntegerValue(v.NonNaNCount);
    }

    /// <summary>
    /// <c>median v</c> — middle of a sorted copy of a non-empty vector (odd count),
    /// or the mean of the two middle elements (even count, float-promoted). Empty →
    /// <see cref="ErrorKind.EmptyCollection"/>; propagates NaN (spec §7). Unit-aware
    /// (P3-023): a unit-bearing vector carries its shared unit onto the result
    /// (<c>median [180 cm, 175 cm, 183 cm] -&gt; 180 cm</c>), matching <see cref="Mean"/>.
    /// </summary>
    private static CalcValue Median(CalcValue arg, SourceSpan span, string fn = "median")
    {
        var v = RequireVector(arg, fn, span);
        if (v.Length == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                $"'{fn}' requires a non-empty vector",
                hint: ErrorHints.EmptyCollection);
        }

        if (ContainsNaN(v))
        {
            return new NaNValue { Unit = v.Unit };
        }

        if (v.IsPackedInt64)
        {
            var sortedLongs = v.AsInt64Span().ToArray();
            Array.Sort(sortedLongs);
            var nLong = sortedLongs.Length;
            CalcValue rawLong = nLong % 2 == 1
                ? new IntegerValue(sortedLongs[nLong / 2])
                : new ScalarValue(((decimal)sortedLongs[nLong / 2 - 1] + sortedLongs[nLong / 2]) / 2m, IsFloat: true);
            return ReattachAggregateUnit(v, rawLong, tightenIntegral: true);
        }

        decimal[] sorted;
        if (v.IsPackedDecimal)
        {
            sorted = v.AsDecimalSpan().ToArray();
        }
        else if (v.IsPackedFloat64)
        {
            var src = v.AsFloat64Span();
            sorted = new decimal[src.Length];
            for (var i = 0; i < src.Length; i++)
            {
                sorted[i] = (decimal)src[i];
            }
        }
        else
        {
            var elems = v.Elements;
            sorted = new decimal[elems.Length];
            for (var i = 0; i < elems.Length; i++)
            {
                sorted[i] = ToDecimal(elems[i], span);
            }
        }

        Array.Sort(sorted);
        var n = sorted.Length;
        CalcValue raw = n % 2 == 1
            ? FromDecimal(sorted[n / 2])   // integer middle prints bare
            : new ScalarValue((sorted[n / 2 - 1] + sorted[n / 2]) / 2m, IsFloat: true);
        return ReattachAggregateUnit(v, raw, tightenIntegral: true);
    }

    /// <summary>
    /// <c>variance v</c> — sample variance (divisor n-1) of a vector with &gt;= 2 elements
    /// (spec §7: <c>variance [1,2,3,4,5] = 2.5</c>, float-promoted). Empty →
    /// <see cref="ErrorKind.EmptyCollection"/>; single element → <see cref="ErrorKind.Domain"/>
    /// (n-1 = 0); propagates NaN. Unit-aware (P3-023): the result carries the SQUARED input
    /// unit — variance of length-valued data is dimensionally length² — computed via
    /// <see cref="UnitArithmetic.CombinePower"/> (e.g.
    /// <c>variance [180 cm, 175 cm, 183 cm] -&gt; 16.3333333333 cm^2</c>). Dimensionless input
    /// is unaffected.
    /// </summary>
    private static CalcValue Variance(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "variance", span);
        if (TrySampleVariance(v, "variance", span, out var variance))
        {
            var raw = new ScalarValue(variance, IsFloat: true);
            // cm -> cm^2 (null when v is dimensionless, leaving raw untouched).
            var squaredUnit = UnitArithmetic.CombinePower(v.Unit, exponentUnit: null, exponentValue: 2m, span);
            return ReattachAggregateUnit(squaredUnit, raw, tightenIntegral: true);
        }

        var propagatedUnit = UnitArithmetic.CombinePower(
            v.Unit, exponentUnit: null, exponentValue: 2m, span);
        return new NaNValue { Unit = propagatedUnit };   // NaN element propagated
    }

    /// <summary>
    /// <c>stdev v</c> — sample standard deviation: sqrt of the sample variance (spec §7).
    /// Same domain rules as <see cref="Variance"/>; sqrt computed in double then re-decimal,
    /// mirroring <see cref="Norm"/>. The spec's "1.58" is a rounded note; actual output is
    /// 12 significant digits. Propagates NaN. Unit-aware (P3-023): the result carries the
    /// SAME unit as the input (dimensionally, stdev has the same units as the data), e.g.
    /// <c>stdev [180 cm, 175 cm, 183 cm] -&gt; 4.04145188433 cm</c> — unlike <see cref="Variance"/>,
    /// which carries the squared unit.
    /// </summary>
    private static CalcValue Stdev(CalcValue arg, SourceSpan span, string fn = "stdev")
    {
        var v = RequireVector(arg, fn, span);
        if (TrySampleVariance(v, fn, span, out var variance))
        {
            var raw = new ScalarValue((decimal)Math.Sqrt((double)variance), IsFloat: true);
            return ReattachAggregateUnit(v, raw, tightenIntegral: true);
        }

        return new NaNValue { Unit = v.Unit };
    }

    /// <summary>
    /// Sample variance (divisor n-1) shared by <see cref="Variance"/> and <see cref="Stdev"/>,
    /// so <c>stdev == sqrt(variance)</c> is structurally guaranteed. Ordering: empty →
    /// <see cref="ErrorKind.EmptyCollection"/>; any NaN → returns <see langword="false"/>
    /// (caller yields NaN); single element → <see cref="ErrorKind.Domain"/>. Otherwise sets
    /// <paramref name="result"/> and returns <see langword="true"/>.
    /// </summary>
    private static bool TrySampleVariance(VectorValue v, string fn, SourceSpan span, out decimal result)
    {
        result = 0m;
        var len = v.Length;
        if (len == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                $"'{fn}' requires a non-empty vector",
                hint: ErrorHints.EmptyCollection);
        }

        if (ContainsNaN(v))
        {
            return false;   // caller returns NaNValue
        }

        if (len < 2)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{fn}' requires at least 2 elements for sample variance",
                hint: "sample variance divides by n-1, which is 0 for a single element");
        }

        decimal mean = 0m;
        decimal sumSq = 0m;
        if (v.IsPackedInt64)
        {
            var data = v.AsInt64Span();
            for (var i = 0; i < data.Length; i++) mean += data[i];
            mean /= len;
            for (var i = 0; i < data.Length; i++)
            {
                var d = data[i] - mean;
                sumSq += d * d;
            }
        }
        else if (v.IsPackedDecimal)
        {
            var data = v.AsDecimalSpan();
            for (var i = 0; i < data.Length; i++) mean += data[i];
            mean /= len;
            for (var i = 0; i < data.Length; i++)
            {
                var d = data[i] - mean;
                sumSq += d * d;
            }
        }
        else if (v.IsPackedFloat64)
        {
            var data = v.AsFloat64Span();
            for (var i = 0; i < data.Length; i++) mean += (decimal)data[i];
            mean /= len;
            for (var i = 0; i < data.Length; i++)
            {
                var d = (decimal)data[i] - mean;
                sumSq += d * d;
            }
        }
        else
        {
            foreach (var e in v.Elements) mean += ToDecimal(e, span);
            mean /= len;
            foreach (var e in v.Elements)
            {
                var d = ToDecimal(e, span) - mean;
                sumSq += d * d;
            }
        }

        result = sumSq / (len - 1);
        return true;
    }

    /// <summary>
    /// <c>min v</c> / <c>max v</c> — fold over a non-empty vector, returning the selected
    /// element unchanged (type preserved). <c>min a b</c> / <c>max a b</c> — compare two
    /// scalars (spec §7). NaN propagates: any NaN operand yields NaN. An empty vector →
    /// <see cref="ErrorKind.EmptyCollection"/>; any other arity → <see cref="ErrorKind.Arity"/>.
    /// </summary>
    private static CalcValue MinMax(ImmutableArray<CalcValue> args, SourceSpan span, bool isMin)
    {
        var name = isMin ? "min" : "max";

        if (args.Length == 1 && args[0] is VectorValue v)
        {
            if (v.Length == 0)
            {
                throw new CalcError(ErrorKind.EmptyCollection, span,
                    $"'{name}' requires a non-empty vector",
                    hint: ErrorHints.EmptyCollection);
            }

            if (ContainsNaN(v))
            {
                return new NaNValue { Unit = v.Unit };
            }

            if (v.IsPackedInt64)
            {
                var data = v.AsInt64Span();
                var bestVal = data[0];
                for (var i = 1; i < data.Length; i++)
                {
                    if (isMin ? data[i] < bestVal : data[i] > bestVal)
                    {
                        bestVal = data[i];
                    }
                }

                return ReattachVectorUnit(v, new IntegerValue(bestVal));
            }

            if (v.IsPackedDecimal)
            {
                var data = v.AsDecimalSpan();
                var bestVal = data[0];
                for (var i = 1; i < data.Length; i++)
                {
                    if (isMin ? data[i] < bestVal : data[i] > bestVal)
                    {
                        bestVal = data[i];
                    }
                }

                return ReattachVectorUnit(v, new ScalarValue(bestVal, v.PackedIsFloat));
            }

            if (v.IsPackedFloat64)
            {
                var data = v.AsFloat64Span();
                var bestIdx = 0;
                var bestVal = data[0];
                for (var i = 1; i < data.Length; i++)
                {
                    if (isMin ? data[i] < bestVal : data[i] > bestVal)
                    {
                        bestVal = data[i];
                        bestIdx = i;
                    }
                }

                return ReattachVectorUnit(v, v.ElementAt(bestIdx));
            }

            var best = v.Elements[0];
            var bestKey = ToDecimal(best, span);
            for (var i = 1; i < v.Elements.Length; i++)
            {
                var key = ToDecimal(v.Elements[i], span);
                if (isMin ? key < bestKey : key > bestKey)
                {
                    best = v.Elements[i];
                    bestKey = key;
                }
            }

            // Re-attach the shared unit when the vector uses the normalised representation
            // (P3-017: a homogeneous-unit vector stores dimensionless elements + shared unit).
            return ReattachVectorUnit(v, best);
        }

        if (args.Length == 2)
        {
            if (args[0] is NaNValue || args[1] is NaNValue)
            {
                return new NaNValue { Unit = args[0].Unit ?? args[1].Unit };
            }

            var (a, b) = ReconcileDecimalPair(args[0], args[1], name, span);
            return (isMin ? a <= b : a >= b) ? args[0] : args[1];
        }

        throw ArityError(name, expected: "1 vector or 2 scalars", got: args.Length, span);
    }

    /// <summary>Returns <see langword="true"/> when any element of <paramref name="v"/>
    /// is a <see cref="NaNValue"/>.</summary>
    private static bool ContainsNaN(VectorValue v) => v.HasNaN;

    // -------------------------------------------------------------------------
    // P3-016: NaN-skipping statistics + boolean aggregation (spec §7)
    // -------------------------------------------------------------------------

    /// <summary>A copy of <paramref name="v"/> with every <see cref="NaNValue"/>
    /// element removed; surviving elements are preserved unchanged (so the delegate's
    /// integer/float nature is unaffected) and the shared unit is carried through so
    /// nan-* aggregates stay unit-aware (e.g. <c>nansum [10 m, NaN m, 20 m] → 30 m</c>).
    /// Shared by the nan-* variants.</summary>
    private static VectorValue FilterNaN(VectorValue v) => v.FilterNaN();

    /// <summary><c>nansum v</c> — <see cref="Sum"/> over the non-NaN elements (NaN skipped).
    /// An all-NaN (or empty) vector filters to <c>[]</c>, so nansum → 0, matching
    /// <c>sum []</c> (0 is the additive identity). Non-numeric survivors (e.g. booleans)
    /// raise <see cref="ErrorKind.Type"/> naming <c>nansum</c>. Spec §7.</summary>
    private static CalcValue NanSum(CalcValue arg, SourceSpan span)
    {
        var filtered = FilterNaN(RequireVector(arg, "nansum", span));
        if (!filtered.IsPackedNumeric)
        {
            foreach (var e in filtered.Elements)
            {
                if (e is not (IntegerValue or ScalarValue))
                {
                    throw new CalcError(ErrorKind.Type, span,
                        $"nansum expects numeric elements, not {TypeWithIndefiniteArticle(e)}");
                }
            }
        }

        return Sum(filtered, span);
    }

    /// <summary><c>nanmean v</c> — <see cref="Mean"/> over the non-NaN elements (float-promoted).
    /// An all-NaN vector filters to <c>[]</c>, so nanmean raises
    /// <see cref="ErrorKind.EmptyCollection"/> (no non-NaN elements remain). Spec §7.</summary>
    private static CalcValue NanMean(CalcValue arg, SourceSpan span) =>
        Mean(FilterNaN(RequireVector(arg, "nanmean", span)), span, "nanmean");

    /// <summary><c>nanmedian v</c> — <see cref="Median"/> over the non-NaN elements. All-NaN →
    /// <see cref="ErrorKind.EmptyCollection"/>. Spec §7.</summary>
    private static CalcValue NanMedian(CalcValue arg, SourceSpan span) =>
        Median(FilterNaN(RequireVector(arg, "nanmedian", span)), span, "nanmedian");

    /// <summary><c>nanstdev v</c> — <see cref="Stdev"/> over the non-NaN elements. Needs &gt;= 2
    /// non-NaN elements (else <see cref="ErrorKind.Domain"/>); all-NaN →
    /// <see cref="ErrorKind.EmptyCollection"/>. Spec §7.</summary>
    private static CalcValue NanStdev(CalcValue arg, SourceSpan span) =>
        Stdev(FilterNaN(RequireVector(arg, "nanstdev", span)), span, "nanstdev");

    /// <summary><c>any v</c> — true when any element of a boolean vector is true (logical OR).
    /// <c>any []</c> → false (the OR identity). Spec §7.</summary>
    private static CalcValue Any(CalcValue arg, SourceSpan span) =>
        BoolAggregate(arg, "any", isAny: true, span);

    /// <summary><c>all v</c> — true when every element of a boolean vector is true (logical AND).
    /// <c>all []</c> → true (the AND identity, vacuously). Spec §7.</summary>
    private static CalcValue All(CalcValue arg, SourceSpan span) =>
        BoolAggregate(arg, "all", isAny: false, span);

    /// <summary>
    /// Boolean fold shared by <see cref="Any"/> and <see cref="All"/>. Every element
    /// must be a <see cref="BooleanValue"/>; a non-boolean element raises
    /// <see cref="ErrorKind.Type"/> regardless of position or value (so <c>any [true, 1]</c>
    /// is a type error, not <c>true</c> — the fold validates all elements, never
    /// short-circuits). Empty → the fold's identity (false for any, true for all).
    /// </summary>
    private static CalcValue BoolAggregate(CalcValue arg, string name, bool isAny, SourceSpan span)
    {
        var v = RequireVector(arg, name, span,
            hint: $"{name} is defined for boolean vectors, e.g. {name} [true, false]");

        var result = !isAny;   // any starts false (OR identity); all starts true (AND identity)
        foreach (var e in v.Elements)
        {
            if (e is not BooleanValue b)
            {
                throw new CalcError(ErrorKind.Type, span,
                    $"{name} requires a boolean vector, but found {TypeWithIndefiniteArticle(e)}",
                    hint: $"every element must be true or false, e.g. {name} [true, false]");
            }

            result = isAny ? result || b.Value : result && b.Value;
        }

        return new BooleanValue(result);
    }

    /// <summary>Coerces <paramref name="arg"/> to a <see cref="VectorValue"/>; raises
    /// <see cref="ErrorKind.Type"/> with a helpful hint when it is not a vector.</summary>
    private static VectorValue RequireVector(
        CalcValue arg, string fn, SourceSpan span, string? hint = null) =>
        arg as VectorValue ?? throw new CalcError(
            ErrorKind.Type, span,
            $"{fn} requires a vector, not {TypeWithIndefiniteArticle(arg)}",
            hint: hint ?? $"{fn} is defined for vectors, e.g. {fn} [1, 2, 3]");

    // Runtime type names are a small, fixed vocabulary. Choose the indefinite article
    // once so every user-facing type error says "an integer" while retaining "a vector",
    // "a string", etc. The helper owns the grammar instead of duplicating it at call sites.
    private static void RequireDimensionlessArgument(
        CalcValue value, string fnName, string role, SourceSpan span)
    {
        if (value.Unit is { } unit)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{fnName}' requires a dimensionless {role}, got {UnitNaming.CategoryName(unit)}",
                hint: $"pass a plain dimensionless number for the {role}");
        }
    }

    private static (UnitDimension? Unit, decimal SecondFactor) ReconcileCompatibleUnits(
        CalcValue first, CalcValue second, string fnName, SourceSpan span)
    {
        var lu = first.Unit;
        var ru = second.Unit;
        if (lu is null && ru is null)
        {
            return (null, 1m);
        }

        if (lu is null || ru is null)
        {
            var present = lu ?? ru!.Value;
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{fnName}' cannot combine {UnitNaming.CategoryName(present)} and dimensionless [1]",
                hint: "all arguments must share compatible units, or all be dimensionless");
        }

        var l = lu.Value;
        var r = ru.Value;
        if (l.Offset != 0m || r.Offset != 0m)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{fnName}' does not support offset temperature units ({l.DisplayName}, {r.DisplayName})",
                hint: "convert absolute temperatures with toK before combining");
        }

        if (!Registry.AreDimensionsCompatible(l, r))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{fnName}' cannot combine {UnitNaming.CategoryName(l)} and {UnitNaming.CategoryName(r)}",
                hint: "convert arguments to compatible units of the same dimension");
        }

        var factor = l.Scale == r.Scale ? 1m : r.Scale / l.Scale;
        return (l, factor);
    }

    private static (decimal Left, decimal Right) ReconcileDecimalPair(
        CalcValue first, CalcValue second, string fnName, SourceSpan span)
    {
        var a = ToDecimal(first, span);
        var b = ToDecimal(second, span);
        var lu = first.Unit;
        var ru = second.Unit;
        if (lu is null && ru is null)
        {
            return (a, b);
        }

        if (lu is null || ru is null)
        {
            var present = lu ?? ru!.Value;
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{fnName}' cannot compare {UnitNaming.CategoryName(present)} and dimensionless [1]",
                hint: "compare values of the same dimension");
        }

        var l = lu.Value;
        var r = ru.Value;
        if (!Registry.AreDimensionsCompatible(l, r))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{fnName}' cannot compare {UnitNaming.CategoryName(l)} and {UnitNaming.CategoryName(r)}",
                hint: "compare values of the same dimension");
        }

        if (l.Scale == r.Scale && l.Offset == r.Offset)
        {
            return (a, b);
        }

        if (l.Offset != 0m || r.Offset != 0m)
        {
            return (a * l.Scale + l.Offset, b * r.Scale + r.Offset);
        }

        return (a, b * (r.Scale / l.Scale));
    }

    private static (double Left, double Right) ReconcileFloat64Pair(
        CalcValue first, CalcValue second, string fnName, SourceSpan span)
    {
        var a = ToBinary64(first, span);
        var b = ToBinary64(second, span);
        var lu = first.Unit;
        var ru = second.Unit;
        if (lu is null && ru is null)
        {
            return (a, b);
        }

        if (lu is null || ru is null)
        {
            var present = lu ?? ru!.Value;
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{fnName}' cannot compare {UnitNaming.CategoryName(present)} and dimensionless [1]",
                hint: "compare values of the same dimension");
        }

        var l = lu.Value;
        var r = ru.Value;
        if (!Registry.AreDimensionsCompatible(l, r))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{fnName}' cannot compare {UnitNaming.CategoryName(l)} and {UnitNaming.CategoryName(r)}",
                hint: "compare values of the same dimension");
        }

        if (l.Scale == r.Scale && l.Offset == r.Offset)
        {
            return (a, b);
        }

        if (l.Offset != 0m || r.Offset != 0m)
        {
            return (a * (double)l.Scale + (double)l.Offset, b * (double)r.Scale + (double)r.Offset);
        }

        return (a, b * (double)(r.Scale / l.Scale));
    }

    private static string TypeWithIndefiniteArticle(CalcValue value)
    {
        var typeName = TypeName.Of(value);
        var article = typeName.Length > 0
            && "aeiou".Contains(char.ToLowerInvariant(typeName[0]))
            ? "an"
            : "a";
        return $"{article} {typeName}";
    }
}
