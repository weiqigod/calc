using System.Collections.Immutable;
using System.Globalization;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Functions;
using Calc.Core.Types;
using Calc.Core.Units;
using FsCheck.Xunit;

namespace Calc.Core.Tests;

public class BuiltinFunctionsTests
{
    [Theory]
    [InlineData("transpose 5", "not an integer")]
    [InlineData("shape 5", "not an integer")]
    [InlineData("length 5", "not an integer")]
    [InlineData("flatten 5", "not an integer")]
    [InlineData("det 5", "not an integer")]
    [InlineData("norm 5", "not an integer")]
    [InlineData("nansum [\"x\"]", "not a string")]
    [InlineData("any [1, 2, 3]", "found an integer")]
    [InlineData("first 5", "not an integer")]
    public void TypeErrors_UseCorrectIndefiniteArticleAtEveryAffectedSite(
        string source, string expectedFragment)
    {
        var result = Interpreter.TryRun(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Type, result.Error.Kind);
        Assert.Contains(expectedFragment, result.Error.Message);
        Assert.DoesNotContain("a integer", result.Error.Message);
    }

    // Helper: wrap a single value into the new list-based Apply signature.
    private static CalcValue Apply1(string name, CalcValue arg) =>
        BuiltinFunctions.Apply(name, ImmutableArray.Create(arg), Span());

    [Theory]
    [InlineData("sqrt", 49L, "7")]
    [InlineData("cbrt", 27L, "3")]
    [InlineData("abs", -42L, "42")]
    [InlineData("sign", -5L, "-1")]
    [InlineData("sign", 0L, "0")]
    [InlineData("floor", 3L, "3")]
    [InlineData("ceil", 4L, "4")]
    public void Apply_UnaryBuiltin_OnInteger_ReturnsExpected(string name, long input, string expected)
    {
        var result = Apply1(name, new IntegerValue(input));
        Assert.Equal(expected, ValueFormatter.Format(result));
    }

    [Theory]
    [InlineData("floor", "3.7", "3")]
    [InlineData("floor", "-2.3", "-3")]
    [InlineData("ceil", "3.2", "4")]
    [InlineData("ceil", "-2.7", "-2")]
    [InlineData("abs", "-2.5", "2.5")]
    public void Apply_RoundingBuiltin_OnScalar_ReturnsExpected(string name, string input, string expected)
    {
        var arg = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);
        var result = Apply1(name, arg);
        Assert.Equal(expected, ValueFormatter.Format(result));
    }

    [Fact]
    public void Apply_SqrtNegative_ReturnsImaginaryUnit()
    {
        // P1-014: sqrt of a negative value promotes to complex (spec §12: sqrt -1 → 0+1i).
        var result = Apply1("sqrt", new IntegerValue(-1));
        var c = Assert.IsType<ComplexValue>(result);
        Assert.Equal(0m, c.Real);
        Assert.Equal(1m, c.Imaginary);
    }

    [Fact]
    public void Apply_Abs_Complex_ReturnsMagnitude()
    {
        // abs (3+4i) → 5 (magnitude sqrt(9+16) = 5)
        var result = Apply1("abs", new ComplexValue(3m, 4m));
        var v = Assert.IsType<IntegerValue>(result);
        Assert.Equal(5L, v.Value);
    }

    [Fact]
    public void Apply_SqrtNonPerfectSquare_ReturnsFloatScalar()
    {
        var result = Apply1("sqrt", new IntegerValue(2));
        var scalar = Assert.IsType<ScalarValue>(result);
        Assert.True(scalar.IsFloat);
        Assert.Equal("1.41421356237", ValueFormatter.Format(scalar));
    }

    [Fact]
    public void Apply_CbrtNonPerfectCube_ReturnsFloatScalar()
    {
        // cbrt(2) ≈ 1.25992104989 — not an integer, so FromRoot must return
        // a float ScalarValue, not an IntegerValue.
        var result = Apply1("cbrt", new IntegerValue(2));
        var scalar = Assert.IsType<ScalarValue>(result);
        Assert.True(scalar.IsFloat);
        Assert.Equal("1.25992104989", ValueFormatter.Format(scalar));
    }

    [Fact]
    public void Apply_UnknownFunction_ThrowsInvalidOperation()
    {
        Assert.Throws<InvalidOperationException>(
            () => BuiltinFunctions.Apply("frobnicate", ImmutableArray.Create<CalcValue>(new IntegerValue(1)), Span()));
    }

    [Fact]
    public void IsBuiltin_KnownNames_ReturnsTrue()
    {
        foreach (var name in new[] { "sqrt", "cbrt", "abs", "sign", "floor", "ceil",
                                      "sin", "cos", "tan", "asin", "acos", "atan",
                                      "exp", "ln", "log", "log10", "round" })
        {
            Assert.True(BuiltinFunctions.IsBuiltin(name), $"Expected '{name}' to be a builtin");
        }
    }

    [Fact]
    public void IsBuiltin_UnknownName_ReturnsFalse()
    {
        Assert.False(BuiltinFunctions.IsBuiltin("frobnicate"));
    }

    [Theory]
    [InlineData("pi", "3.14159265359")]
    [InlineData("tau", "6.28318530718")]
    [InlineData("e", "2.71828182846")]
    [InlineData("phi", "1.61803398875")]
    public void Constants_Lookup_FormatsAtPrecision12(string name, string expected)
    {
        var value = Constants.Lookup(name);
        Assert.NotNull(value);
        Assert.Equal(expected, ValueFormatter.Format(value!));
    }

    [Fact]
    public void Constants_Lookup_UnknownName_ReturnsNull()
    {
        Assert.Null(Constants.Lookup("unknown"));
    }

    [Fact]
    public void Apply_Abs_OnLongMinValue_ThrowsOverflow()
    {
        // Math.Abs(long.MinValue) throws OverflowException because there is no
        // positive two's-complement counterpart. Must be a CalcError(Overflow),
        // not an unhandled OverflowException.
        var error = Assert.Throws<CalcError>(
            () => Apply1("abs", new IntegerValue(long.MinValue)));
        Assert.Equal(ErrorKind.Overflow, error.Kind);
    }

    [Theory]
    [InlineData("floor")]
    [InlineData("ceil")]
    public void Apply_FloorCeil_OnOutOfRangeScalar_ThrowsOverflow(string name)
    {
        // A scalar value larger than long.MaxValue must throw CalcError(Overflow),
        // not an unhandled OverflowException. This ensures the sad path ships a
        // proper CalcError rather than a bare runtime crash.
        var hugeValue = new ScalarValue(decimal.MaxValue, IsFloat: true);
        var error = Assert.Throws<CalcError>(
            () => Apply1(name, hugeValue));
        Assert.Equal(ErrorKind.Overflow, error.Kind);
    }

    // Step 1: arity-error tests for the new variadic dispatch.

    [Fact]
    public void Apply_UnaryBuiltin_WithTwoArgs_ThrowsArity()
    {
        var error = Assert.Throws<CalcError>(() =>
            BuiltinFunctions.Apply("sqrt",
                ImmutableArray.Create<CalcValue>(new IntegerValue(1), new IntegerValue(2)), Span()));
        Assert.Equal(ErrorKind.Arity, error.Kind);
    }

    [Fact]
    public void Apply_UnaryBuiltin_WithZeroArgs_ThrowsArity()
    {
        var error = Assert.Throws<CalcError>(() =>
            BuiltinFunctions.Apply("abs", ImmutableArray<CalcValue>.Empty, Span()));
        Assert.Equal(ErrorKind.Arity, error.Kind);
    }

    // Step 3: trig, log, exp, round tests via Interpreter.Run.

    [Theory]
    [InlineData("sin (pi / 6)", "0.5")]
    [InlineData("cos (pi / 3)", "0.5")]
    // tan(pi/4): double is 0.9999999999999999 (NOT exactly integer) → must be float "1.0" (spec §8)
    [InlineData("tan (pi / 4)", "1.0")]
    [InlineData("asin 0.5", "0.523598775598")]
    [InlineData("acos 0.5", "1.0471975512")]
    [InlineData("atan 1", "0.785398163397")]
    [InlineData("exp 1", "2.71828182846")]
    // ln(exp(3)): double is exactly 3.0 → integer re-tighten is correct
    [InlineData("ln (exp 3)", "3")]
    // log 1000: double is exactly 3.0 → integer re-tighten (task observable)
    [InlineData("log 1000", "3")]
    [InlineData("log10 100", "2")]
    [InlineData("round 3.14159", "3")]
    [InlineData("round 3.14159 2", "3.14")]
    [InlineData("round 2.5", "2")]        // round-half-even
    [InlineData("round 3.5", "4")]        // round-half-even
    public void Run_TrigLogRound_ProducesExpected(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    [Theory]
    [InlineData("log -1")]
    [InlineData("log 0")]
    [InlineData("ln 0")]
    [InlineData("ln -2")]
    [InlineData("asin 2")]
    [InlineData("acos -3")]
    // log10 domain violations — must raise Domain (and message must say "log10", not "log")
    [InlineData("log10 -1")]
    [InlineData("log10 0")]
    public void Run_DomainViolation_RaisesDomain(string src)
    {
        var result = Interpreter.TryRun(src);
        Assert.Equal(ErrorKind.Domain, result.Error!.Kind);
    }

    [Fact]
    public void Run_Log10OfNegative_ErrorMessageContainsLog10()
    {
        // Finding #2: the error message must name "log10", not "log".
        var result = Interpreter.TryRun("log10 -1");
        Assert.Equal(ErrorKind.Domain, result.Error!.Kind);
        Assert.Contains("log10", result.Error.Message);
    }

    [Theory]
    [InlineData("round 3.14 -1")]    // negative places
    [InlineData("round 3.14 1.5")]   // non-integer places
    [InlineData("round 3.14 29")]    // places > 28
    public void Run_RoundInvalidPlaces_RaisesDomain(string src)
    {
        var result = Interpreter.TryRun(src);
        Assert.Equal(ErrorKind.Domain, result.Error!.Kind);
    }

    // P1-011: multi-argument math builtins

    [Theory]
    [InlineData("hypot 3 4", "5")]
    [InlineData("hypot 5 12", "13")]
    [InlineData("atan2 1 1", "0.785398163397")]
    [InlineData("atan2 0 1", "0")]
    [InlineData("clamp 15 0 10", "10")]
    [InlineData("clamp -3 0 10", "0")]
    [InlineData("clamp 5 0 10", "5")]
    [InlineData("lerp 0 100 0.25", "25")]
    [InlineData("lerp 0 10 0.5", "5")]
    [InlineData("lerp 0 1 0.3", "0.3")]        // Finding #2: non-integer result exercises FromDecimal ScalarValue arm
    [InlineData("lerp 0 10 0.3", "3")]          // Finding #2: integer result via FromDecimal IntegerValue arm
    [InlineData("gcd 12 8", "4")]
    [InlineData("gcd 0 0", "0")]
    [InlineData("lcm 4 6", "12")]
    [InlineData("lcm 4 0", "0")]
    [InlineData("lcm 0 6", "0")]
    [InlineData("lcm -4 6", "12")]              // Finding #3: negative operand exercises Math.Abs sign-correction path
    [InlineData("lcm -4 -6", "12")]             // Finding #3: both-negative operands
    [InlineData("rem 7 3", "1")]
    [InlineData("rem -7 3", "2")]
    [InlineData("rem 7 -3", "1")]
    [InlineData("rem -7 -3", "2")]
    [InlineData("rem 7.0 3", "1")]              // Finding #1: non-integer operand exercises Rem ScalarValue return arm
    [InlineData("rem -7.0 3", "2")]             // Finding #1: Euclidean shift on scalar operand
    public void Run_MultiArgBuiltins_ProducesExpected(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    // Euclidean rem stays distinct from floored % (spec §5).
    [Theory]
    [InlineData("rem -7 3", "2")]   // % gives 2 here too, but…
    [InlineData("rem 7 -3", "1")]   // …% gives -2; rem must be 1 (non-negative)
    public void Run_Rem_IsEuclidean_NotFlooredModulo(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    [Fact]
    public void Run_RemByZero_RaisesDivisionByZero()
    {
        var result = Interpreter.TryRun("rem 5 0");
        Assert.Equal(ErrorKind.DivisionByZero, result.Error!.Kind);
    }

    [Fact]
    public void Run_ClampInvalidBounds_RaisesDomain()
    {
        var result = Interpreter.TryRun("clamp 5 10 0");   // lo > hi
        Assert.Equal(ErrorKind.Domain, result.Error!.Kind);
    }

    [Fact]
    public void Run_Lcm_Overflow_RaisesOverflow()
    {
        // 4611686018427387904 (= 2^62) and 3 are coprime (gcd = 1),
        // so lcm = 2^62 * 3 = 13835058055282163712 which exceeds long.MaxValue.
        var result = Interpreter.TryRun("lcm 4611686018427387904 3");
        Assert.Equal(ErrorKind.Overflow, result.Error!.Kind);
    }

    [Theory]
    [InlineData("gcd 4.5 6")]   // non-integer arg
    [InlineData("lcm 4 6.5")]
    public void Run_GcdLcm_NonInteger_RaisesDomain(string src)
    {
        var result = Interpreter.TryRun(src);
        Assert.Equal(ErrorKind.Domain, result.Error!.Kind);
    }

    [Theory]
    [InlineData("gcd -9223372036854775808 2")]   // long.MinValue as first operand
    [InlineData("gcd 2 -9223372036854775808")]   // long.MinValue as second operand
    [InlineData("lcm -9223372036854775808 2")]   // long.MinValue in lcm
    public void Run_GcdLcm_LongMinValue_RaisesOverflow(string src)
    {
        // abs(long.MinValue) = 2^63 is not representable as a long (max is 2^63-1).
        // The previous GcdLong implementation silently substituted long.MaxValue (2^63-1),
        // which is mathematically wrong (odd, not even), producing incorrect GCD results.
        // Correct behaviour: raise ErrorKind.Overflow.
        var result = Interpreter.TryRun(src);
        Assert.Equal(ErrorKind.Overflow, result.Error!.Kind);
    }

    // Arity: each fixed-arity builtin rejects the wrong count.
    [Theory]
    [InlineData("hypot 3")]        // binary, 1 arg
    [InlineData("hypot 3 4 5")]    // binary, 3 args
    [InlineData("clamp 1 2")]      // ternary, 2 args
    [InlineData("clamp 1 2 3 4")]  // ternary, 4 args
    [InlineData("rem 7")]          // binary, 1 arg
    public void Run_WrongArity_RaisesArity(string src)
    {
        var result = Interpreter.TryRun(src);
        Assert.Equal(ErrorKind.Arity, result.Error!.Kind);
    }

    // IsBuiltin recognises the new names.
    [Fact]
    public void IsBuiltin_NewMultiArgNames_ReturnsTrue()
    {
        foreach (var name in new[] { "atan2", "hypot", "clamp", "lerp", "gcd", "lcm", "rem" })
        {
            Assert.True(BuiltinFunctions.IsBuiltin(name), $"Expected '{name}' to be a builtin");
        }
    }

    [Fact]
    public void Run_Round_ZeroPlaces_SameOutputAsOneArg()
    {
        // Finding #5: round(x, 0) must produce the same formatted output as round(x).
        // Both must print integer output (e.g. "3", not "3.0").
        var oneArg = Interpreter.Run("round 3.7");
        var twoArg = Interpreter.Run("round 3.7 0");
        Assert.Equal(oneArg, twoArg);
        Assert.Equal("4", oneArg);  // round-half-even: 3.7 rounds to 4
    }

    [Fact]
    public void Run_RoundWithThreeArgs_ThrowsArity()
    {
        var result = Interpreter.TryRun("round 1 2 3");
        Assert.Equal(ErrorKind.Arity, result.Error!.Kind);
    }

    [Theory]
    [InlineData("round 3.14159 2", "3.14")]   // 2-arg form reaches the registry
    [InlineData("round 3.14159", "3")]         // 1-arg form still works
    [InlineData("log 1000", "3")]
    public void Evaluate_VariadicAndNewBuiltins_ReturnExpected(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    // P4-006: round preserves the unit channel
    [Theory]
    [InlineData("round (0.49970053903 Ohm) 4", "0.4997 Ohm")]
    [InlineData("round (5.006 mV) 2", "5.01 mV")]
    [InlineData("round (3.7 m)", "4 m")]
    [InlineData("round (1.5 kg) 0", "2 kg")]
    public void Round_WithUnitValue_PreservesUnit(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    // P1-012: factorial / nCr / nPr

    [Theory]
    [InlineData("factorial 5", "120")]
    [InlineData("factorial 0", "1")]
    [InlineData("factorial 1", "1")]
    [InlineData("factorial 10", "3628800")]
    [InlineData("factorial 20", "2.4329e18")] // largest fitting long; auto notation applies (P4-013)
    public void Run_Factorial_ProducesExpected(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    [Fact]
    public void Run_Factorial_OverLongFitsDecimal_PromotesToScientific()
    {
        // 21! = 51090942171709440000 (magnitude 19) > long, fits decimal →
        // integer-origin ScalarValue → scientific per spec §10 auto.
        Assert.Equal("5.10909e19", Interpreter.Run("factorial 21"));
    }

    [Theory]
    [InlineData("factorial -1")]   // negative
    [InlineData("factorial 3.5")]  // non-integer
    public void Run_Factorial_BadDomain_RaisesDomain(string src) =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(src).Error!.Kind);

    [Fact]
    public void Run_Factorial_NegativeOne_MessageMatchesSpec()
    {
        var error = Interpreter.TryRun("factorial -1").Error!;
        Assert.Equal(ErrorKind.Domain, error.Kind);
        Assert.Contains("requires a non-negative integer", error.Message);
        Assert.Contains("-1", error.Message);
    }

    [Fact]
    public void Run_Factorial_Negative_HasNonNegativeHint()
    {
        var error = Interpreter.TryRun("factorial -1").Error!;
        Assert.Equal(ErrorKind.Domain, error.Kind);
        Assert.Equal(ErrorHints.NonNegativeInteger, error.Hint);
    }

    [Fact]
    public void Run_Mean_Empty_HasHint()
    {
        var error = Interpreter.TryRun("mean []").Error!;
        Assert.Equal(ErrorKind.EmptyCollection, error.Kind);
        Assert.Equal("'mean' requires a non-empty vector", error.Message);
        Assert.Equal(ErrorHints.EmptyCollection, error.Hint);
    }

    [Theory]
    [InlineData("factorial 28")]    // first decimal overflow
    [InlineData("factorial 1000")]  // task observable (far overflow)
    public void Run_Factorial_TooLarge_RaisesOverflow(string src) =>
        Assert.Equal(ErrorKind.Overflow, Interpreter.TryRun(src).Error!.Kind);

    // P1-012: nCr / nPr

    [Theory]
    [InlineData("nCr 10 3", "120")]
    [InlineData("nPr 10 3", "720")]
    [InlineData("nCr 5 0", "1")]        // choose nothing
    [InlineData("nCr 5 5", "1")]        // choose all
    [InlineData("nCr 52 5", "2598960")] // poker hands — exercises symmetry path
    [InlineData("nPr 5 5", "120")]      // = 5!
    [InlineData("nCr 3 5", "0")]        // r > n convention
    [InlineData("nPr 3 5", "0")]        // r > n convention
    public void Run_Combinatorics_ProducesExpected(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    [Theory]
    [InlineData("nCr -1 2")]
    [InlineData("nPr 5 -1")]
    [InlineData("nCr 5 2.5")]
    public void Run_Combinatorics_BadDomain_RaisesDomain(string src) =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(src).Error!.Kind);

    [Fact]
    public void Run_Npr_Overflow_RaisesOverflow()
    {
        // nPr 30 30 = 30! ≈ 2.65e32 > decimal max → Overflow.
        Assert.Equal(ErrorKind.Overflow, Interpreter.TryRun("nPr 30 30").Error!.Kind);
    }

    [Fact]
    public void Run_Ncr_Overflow_RaisesOverflow()
    {
        // nCr 10000 5000 — the incremental product overflows decimal → Overflow.
        Assert.Equal(ErrorKind.Overflow, Interpreter.TryRun("nCr 10000 5000").Error!.Kind);
    }

    [Fact]
    public void Run_Factorial_ArgumentTooLarge_RaisesDomain()
    {
        // 99999999999999999999 > long.MaxValue → ToNonNegativeInteger "argument is too large" → Domain.
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun("factorial 99999999999999999999").Error!.Kind);
    }

    [Theory]
    [InlineData("nCr 10")]       // binary, 1 arg
    [InlineData("nPr 10 3 1")]   // binary, 3 args
    [InlineData("factorial 5 6")] // unary, 2 args
    public void Run_Combinatorics_WrongArity_RaisesArity(string src) =>
        Assert.Equal(ErrorKind.Arity, Interpreter.TryRun(src).Error!.Kind);

    [Fact]
    public void IsBuiltin_CombinatoricsNames_ReturnsTrue()
    {
        foreach (var name in new[] { "factorial", "nCr", "nPr" })
        {
            Assert.True(BuiltinFunctions.IsBuiltin(name), $"Expected '{name}' to be a builtin");
        }
    }

    // P2-008: temperature conversion functions.

    // The six spec §6 conversions (engineering §5.6), asserted on formatted output.
    [Theory]
    [InlineData("toK", "20 degC", "293.15 K")]
    [InlineData("toK", "68 degF", "293.15 K")]
    [InlineData("toCelsius", "300 K", "26.85 degC")]
    [InlineData("toCelsius", "68 degF", "20 degC")]
    [InlineData("toFahrenheit", "300 K", "80.33 degF")]
    [InlineData("toFahrenheit", "20 degC", "68 degF")]
    public void TemperatureFunction_Converts_ProducesSpecOutput(string fn, string arg, string expected)
    {
        // Evaluate the full source so unit attachment runs (offset must be present).
        Assert.Equal(expected, Interpreter.Run($"{fn}({arg})"));
    }

    [Fact]
    public void TemperatureFunction_OnNonTemperatureUnit_RaisesUnitMismatch()
    {
        var error = Interpreter.TryRun("toK(5 m)").Error;
        Assert.NotNull(error);
        Assert.Equal(ErrorKind.UnitMismatch, error!.Kind);
    }

    [Fact]
    public void TemperatureFunction_OnDimensionless_RaisesUnitMismatch()
    {
        var error = Interpreter.TryRun("toK(5)").Error;
        Assert.NotNull(error);
        Assert.Equal(ErrorKind.UnitMismatch, error!.Kind);
    }

    [Fact]
    public void TemperatureFunction_OnDeltaUnit_RaisesUnitMismatch()
    {
        var error = Interpreter.TryRun("toK(5 deltaC)").Error;
        Assert.NotNull(error);
        Assert.Equal(ErrorKind.UnitMismatch, error!.Kind);
    }

    [Theory]
    [InlineData("toK")]
    [InlineData("toCelsius")]
    [InlineData("toFahrenheit")]
    public void TemperatureFunction_HasInfoMetadata(string name)
    {
        Assert.True(BuiltinFunctions.TryGetInfo(name, out var info));
        Assert.Equal("1", info.Arity);
    }

    [Theory]
    [InlineData("toK")]
    [InlineData("toCelsius")]
    [InlineData("toFahrenheit")]
    public void TemperatureFunction_IsBuiltin(string name) =>
        Assert.True(BuiltinFunctions.IsBuiltin(name));

    // P2-012: abs preserves the operand's unit (magnitude only changes the number).
    [Fact]
    public void Apply_Abs_ComplexWithUnit_PreservesUnit()
    {
        var ohm = new UnitDimension(2, 1, -3, -2, 0, 0, 0, 0, 0, 1m, 0m, "Ohm");
        var result = Apply1("abs", new ComplexValue(3m, 4m) { Unit = ohm });
        var integer = Assert.IsType<IntegerValue>(result);
        Assert.Equal(5L, integer.Value);
        Assert.NotNull(result.Unit);
        Assert.Equal("Ohm", result.Unit!.Value.DisplayName);
    }

    [Fact]
    public void Apply_Abs_ScalarWithUnit_PreservesUnit()
    {
        var m = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "m");
        var result = Apply1("abs", new ScalarValue(-5m, IsFloat: true) { Unit = m });
        var scalar = Assert.IsType<ScalarValue>(result);
        Assert.Equal(5m, scalar.Value);
        Assert.NotNull(result.Unit);
        Assert.Equal("m", result.Unit!.Value.DisplayName);
    }

    // --- P5-007: complex-mode and strict-mode gates on sqrt ---

    [Fact]
    public void Apply_SqrtNegative_DefaultParams_UnchangedPromotion()
    {
        // Default: complex on, strict off → promotes to complex.
        var result = BuiltinFunctions.Apply("sqrt", ImmutableArray.Create<CalcValue>(new IntegerValue(-1)), Span());
        var c = Assert.IsType<ComplexValue>(result);
        Assert.Equal(0m, c.Real);
        Assert.Equal(1m, c.Imaginary);
    }

    [Theory]
    [InlineData(false, false)]  // --complex off
    [InlineData(true, true)]   // --strict
    [InlineData(false, true)]   // both
    public void Apply_SqrtNegative_ComplexOffOrStrict_RaisesDomain(bool complex, bool strict)
    {
        var ex = Assert.Throws<CalcError>(() => BuiltinFunctions.Apply(
            "sqrt", ImmutableArray.Create<CalcValue>(new IntegerValue(-1)), Span(),
            AngleMode.Radians, complex, strict));
        Assert.Equal(ErrorKind.Domain, ex.Kind);
        Assert.Contains("requires complex mode", ex.Message);
    }

    // --- P5-007: strict dimensionless/angle check for trig and exp/log ---

    [Fact]
    public void Apply_StrictSin_UnitBearingNonAngle_RaisesUnitMismatch()
    {
        // sin(5 m) in strict mode → unit mismatch (requires dimensionless or angle unit).
        var units = new UnitRegistry();
        var mUnit = units.Resolve("m") ?? throw new InvalidOperationException("m unit not found");
        var arg = new ScalarValue(5m, IsFloat: false) with { Unit = mUnit };
        var ex = Assert.Throws<CalcError>(() => BuiltinFunctions.Apply(
            "sin", ImmutableArray.Create<CalcValue>(arg), Span(),
            AngleMode.Radians, complex: true, strict: true));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("strict mode", ex.Message);
    }

    [Fact]
    public void Apply_StrictSin_Dimensionless_Allowed()
    {
        // sin(5) in strict mode → no error.
        var result = BuiltinFunctions.Apply("sin", ImmutableArray.Create<CalcValue>(new IntegerValue(0)), Span(),
            AngleMode.Radians, complex: true, strict: true);
        Assert.NotNull(result);
    }

    [Fact]
    public void Apply_StrictSin_AngleUnit_Allowed()
    {
        // sin(5 rad) in strict mode → no error (rad is a pure angle unit).
        var units = new UnitRegistry();
        var radUnit = units.Resolve("rad") ?? throw new InvalidOperationException("rad unit not found");
        var arg = new ScalarValue(0m, IsFloat: false) with { Unit = radUnit };
        var result = BuiltinFunctions.Apply("sin", ImmutableArray.Create<CalcValue>(arg), Span(),
            AngleMode.Radians, complex: true, strict: true);
        Assert.NotNull(result);
    }

    [Fact]
    public void Apply_StrictLn_UnitBearing_RaisesUnitMismatch()
    {
        // ln(5 m) in strict mode → unit mismatch (requires dimensionless only).
        var units = new UnitRegistry();
        var mUnit = units.Resolve("m") ?? throw new InvalidOperationException("m unit not found");
        var arg = new ScalarValue(5m, IsFloat: false) with { Unit = mUnit };
        var ex = Assert.Throws<CalcError>(() => BuiltinFunctions.Apply(
            "ln", ImmutableArray.Create<CalcValue>(arg), Span(),
            AngleMode.Radians, complex: true, strict: true));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    }

    [Fact]
    public void Apply_NonStrictSin_UnitBearing_Unchanged()
    {
        // sin(5 m) in non-strict mode → silently strips unit, no error.
        var units = new UnitRegistry();
        var mUnit = units.Resolve("m") ?? throw new InvalidOperationException("m unit not found");
        var arg = new ScalarValue(0m, IsFloat: false) with { Unit = mUnit };
        var result = BuiltinFunctions.Apply("sin", ImmutableArray.Create<CalcValue>(arg), Span(),
            AngleMode.Radians, complex: true, strict: false);
        Assert.NotNull(result); // no exception
    }

    // --- Explicit angle units override the session angle mode (spec §12) ---
    // "Explicit units override: sin(1 rad) works regardless of angle mode."
    // An argument carrying a pure-angle unit (rad/deg/grad) is converted from
    // THAT unit to radians, bypassing the session AngleMode.

    // Helper: build a scalar magnitude carrying the named unit (rad/deg/grad/m/…).
    private static CalcValue WithUnit(decimal magnitude, string unit)
    {
        var units = new UnitRegistry();
        var resolved = units.Resolve(unit)
            ?? throw new InvalidOperationException($"{unit} unit not found");
        return new ScalarValue(magnitude, IsFloat: false) with { Unit = resolved };
    }

    [Theory]
    // deg/grad override a radians session mode …
    [InlineData("sin", 90, "deg", AngleMode.Radians, "1")]
    [InlineData("cos", 180, "deg", AngleMode.Radians, "-1")]
    [InlineData("sin", 100, "grad", AngleMode.Radians, "1")]
    // … and rad overrides a non-radians session mode (the spec's example).
    [InlineData("sin", 1, "rad", AngleMode.Degrees, "0.841470984808")]
    [InlineData("cos", 0, "rad", AngleMode.Gradians, "1")]
    [InlineData("sin", 90, "deg", AngleMode.Gradians, "1")]
    public void Apply_Trig_ExplicitAngleUnit_OverridesSessionMode(
        string name, int magnitude, string unit, AngleMode mode, string expected)
    {
        var arg = WithUnit(magnitude, unit);
        var result = BuiltinFunctions.Apply(name, ImmutableArray.Create(arg), Span(), mode);
        Assert.Equal(expected, ValueFormatter.Format(result));
    }

    [Fact]
    public void Apply_Sin_NonAngleUnit_UsesSessionMode_NotOverride()
    {
        // A non-angle unit (metre) is NOT an angle, so the override does not apply:
        // 90 is interpreted via the session mode (degrees) → sin(90 deg) = 1,
        // matching the pre-existing unit-stripping behaviour.
        var arg = WithUnit(90m, "m");
        var result = BuiltinFunctions.Apply("sin", ImmutableArray.Create(arg), Span(), AngleMode.Degrees);
        Assert.Equal("1", ValueFormatter.Format(result));
    }

    [Fact]
    public void Apply_Sin_Dimensionless_SessionMode_Unchanged()
    {
        // Regression: a dimensionless argument keeps the session-angle-mode behaviour.
        var result = BuiltinFunctions.Apply(
            "sin", ImmutableArray.Create<CalcValue>(new IntegerValue(90)), Span(), AngleMode.Degrees);
        Assert.Equal("1", ValueFormatter.Format(result));
    }

    // --- P5-007: strict unit check for atan2 (both arguments must be angle or dimensionless) ---

    [Fact]
    public void Apply_StrictAtan2_UnitBearingNonAngle_YArg_RaisesUnitMismatch()
    {
        // atan2(5 m, 3) in strict mode → y-arg bears a non-angle unit, must raise UnitMismatch.
        var units = new UnitRegistry();
        var mUnit = units.Resolve("m") ?? throw new InvalidOperationException("m unit not found");
        var yArg = new ScalarValue(5m, IsFloat: false) with { Unit = mUnit };
        var xArg = new IntegerValue(3);
        var ex = Assert.Throws<CalcError>(() => BuiltinFunctions.Apply(
            "atan2", ImmutableArray.Create<CalcValue>(yArg, xArg), Span(),
            AngleMode.Radians, complex: true, strict: true));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("strict mode", ex.Message);
    }

    [Fact]
    public void Apply_StrictAtan2_UnitBearingNonAngle_XArg_RaisesUnitMismatch()
    {
        // atan2(1, 3 s) in strict mode → x-arg bears a non-angle unit, must raise UnitMismatch.
        var units = new UnitRegistry();
        var sUnit = units.Resolve("s") ?? throw new InvalidOperationException("s unit not found");
        var yArg = new IntegerValue(1);
        var xArg = new ScalarValue(3m, IsFloat: false) with { Unit = sUnit };
        var ex = Assert.Throws<CalcError>(() => BuiltinFunctions.Apply(
            "atan2", ImmutableArray.Create<CalcValue>(yArg, xArg), Span(),
            AngleMode.Radians, complex: true, strict: true));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("strict mode", ex.Message);
    }

    [Fact]
    public void Apply_StrictAtan2_Dimensionless_Allowed()
    {
        // atan2(1, 1) in strict mode with dimensionless args → no error.
        var result = BuiltinFunctions.Apply(
            "atan2", ImmutableArray.Create<CalcValue>(new IntegerValue(1), new IntegerValue(1)), Span(),
            AngleMode.Radians, complex: true, strict: true);
        Assert.NotNull(result);
    }

    [Fact]
    public void Apply_StrictAtan2_AngleUnits_Allowed()
    {
        // atan2(5 rad, 3 rad) in strict mode → both are pure angle units, no error.
        var units = new UnitRegistry();
        var radUnit = units.Resolve("rad") ?? throw new InvalidOperationException("rad unit not found");
        var yArg = new ScalarValue(0m, IsFloat: false) with { Unit = radUnit };
        var xArg = new ScalarValue(1m, IsFloat: false) with { Unit = radUnit };
        var result = BuiltinFunctions.Apply(
            "atan2", ImmutableArray.Create<CalcValue>(yArg, xArg), Span(),
            AngleMode.Radians, complex: true, strict: true);
        Assert.NotNull(result);
    }

    [Fact]
    public void Apply_NonStrictAtan2_CompatibleUnits_Allowed_IncompatibleUnits_Rejected()
    {
        // Non-strict atan2 allows compatible units (dimensionless ratio y/x) and rejects
        // incompatible dimensions with UnitMismatch (see BuiltinUnitPolicyTests).
        var units = new UnitRegistry();
        var mUnit = units.Resolve("m") ?? throw new InvalidOperationException("m unit not found");
        var cmUnit = units.Resolve("cm") ?? throw new InvalidOperationException("cm unit not found");
        var sUnit = units.Resolve("s") ?? throw new InvalidOperationException("s unit not found");
        var yArg = new ScalarValue(5m, IsFloat: false) with { Unit = mUnit };
        var xCompat = new ScalarValue(300m, IsFloat: false) with { Unit = cmUnit };
        var xIncompat = new ScalarValue(3m, IsFloat: false) with { Unit = sUnit };

        var result = BuiltinFunctions.Apply(
            "atan2", ImmutableArray.Create<CalcValue>(yArg, xCompat), Span(),
            AngleMode.Radians, complex: true, strict: false);
        Assert.NotNull(result);

        var ex = Assert.Throws<CalcError>(() => BuiltinFunctions.Apply(
            "atan2", ImmutableArray.Create<CalcValue>(yArg, xIncompat), Span(),
            AngleMode.Radians, complex: true, strict: false));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    }

    private static SourceSpan Span() => new(1, 1, 1);
}

/// <summary>
/// Property-based checks for the mathematical identities that must hold for the
/// built-in unary functions (CLAUDE.md §Testing, "arithmetic identities").
/// </summary>
public class BuiltinFunctionPropertyTests
{
    // Helper: wrap a single value into the new list-based Apply signature.
    private static CalcValue Apply1(string name, CalcValue arg) =>
        BuiltinFunctions.Apply(name, ImmutableArray.Create(arg), default);

    // abs(abs(x)) = abs(x)  — idempotent
    [Property]
    public bool Abs_IsIdempotent(int x)
    {
        var input = new IntegerValue(x);
        var once = Apply1("abs", input);
        var twice = Apply1("abs", once);
        return once == twice;
    }

    // abs(-x) = abs(x)  for integers (avoiding long.MinValue, which has no positive counterpart)
    [Property]
    public bool Abs_NegationEqualsAbs(int x)
    {
        // Skip long.MinValue: -long.MinValue overflows.
        if (x == int.MinValue) return true;

        var positive = Apply1("abs", new IntegerValue(x));
        var negated = Apply1("abs", new IntegerValue(-x));
        return positive == negated;
    }

    // sign(x) * abs(x) = x  for x ≠ 0  (absolute value reconstructs the original)
    [Property]
    public bool Sign_Times_Abs_Equals_X_ForNonZero(int x)
    {
        if (x == 0) return true; // 0 is a separate identity: sign(0)=0, abs(0)=0

        var input = new IntegerValue(x);
        var sign = (IntegerValue)Apply1("sign", input);
        var abs = (IntegerValue)Apply1("abs", input);
        return sign.Value * abs.Value == (long)x;
    }

    // floor(x) ≤ x < floor(x)+1  for a representative decimal range
    [Property]
    public bool Floor_IsBetween_X_And_XPlus1(int whole, byte frac)
    {
        // Build a decimal with a fractional part (e.g. whole=3, frac=70 → 3.70).
        var fracPart = frac / 100m;
        var x = whole + fracPart;
        var arg = new ScalarValue(x, IsFloat: true);
        var f = (IntegerValue)Apply1("floor", arg);
        return f.Value <= x && x < f.Value + 1;
    }

    // sin(x)^2 + cos(x)^2 ≈ 1  (Pythagorean identity, within precision 12 tolerance)
    [Property]
    public bool Sin_Cos_PythagoreanIdentity(int xSmall)
    {
        // Bound x to a safe radian range to avoid catastrophic cancellation.
        var x = (xSmall % 1000) / 100m; // range roughly -9.99 to 9.99
        var sinResult = Interpreter.Run($"sin {x.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        var cosResult = Interpreter.Run($"cos {x.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        var sinVal = decimal.Parse(sinResult, System.Globalization.CultureInfo.InvariantCulture);
        var cosVal = decimal.Parse(cosResult, System.Globalization.CultureInfo.InvariantCulture);
        // Allow a tolerance of 1e-10 for double round-trip noise.
        var sum = sinVal * sinVal + cosVal * cosVal;
        return Math.Abs(sum - 1m) < 0.0000000001m;
    }

    // ln(exp(x)) ≈ x for x in a safe range
    [Property]
    public bool Ln_Exp_RoundTrip(int xSmall)
    {
        var x = (xSmall % 20) / 10m; // range -1.9 to 1.9
        var result = Interpreter.Run($"ln (exp {x.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
        var resultVal = decimal.Parse(result, System.Globalization.CultureInfo.InvariantCulture);
        return Math.Abs(resultVal - x) < 0.000001m;
    }

    // log10(10^n) == n for small non-negative integer n
    [Property]
    public bool Log10_IntegerPower_RoundTrip(byte n)
    {
        if (n > 12) return true; // avoid very large values
        var power = (long)Math.Pow(10, n);
        var result = Interpreter.Run($"log {power}");
        // For integer results, the formatter produces a bare integer string.
        return result == n.ToString();
    }

    // round(x, 0) equals round(x) (1-arg ≡ 2-arg with n=0) up to value
    [Property]
    public bool Round_ZeroPlaces_EqualsSingleArg(int x, byte frac)
    {
        var fracPart = frac / 100m;
        var val = x + fracPart;
        var s = val.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var oneArg = Interpreter.Run($"round {s}");
        var twoArg = Interpreter.Run($"round {s} 0");
        // Both should be integers; compare numerically.
        return decimal.Parse(oneArg, System.Globalization.CultureInfo.InvariantCulture)
            == decimal.Parse(twoArg, System.Globalization.CultureInfo.InvariantCulture);
    }

    // P1-011: property tests for mathematical invariants

    // rem result is always in [0, |b|) — the Euclidean contract.
    [Property]
    public bool Rem_ResultIsNonNegativeAndBelowAbsDivisor(int aSmall, int bSmall)
    {
        if (bSmall == 0) return true;                     // divisor 0 is a separate error path
        var a = aSmall % 1000;                            // keep magnitudes modest
        var b = bSmall % 1000;
        if (b == 0) return true;
        // Use InvariantCulture to format: sv-SE (and similar locales) use Unicode minus (U+2212)
        // in string interpolation, which the calc lexer rejects as an unexpected character.
        var src = string.Format(System.Globalization.CultureInfo.InvariantCulture, "rem {0} {1}", a, b);
        var r = Interpreter.Run(src);
        var rv = decimal.Parse(r, System.Globalization.CultureInfo.InvariantCulture);
        return rv >= 0m && rv < Math.Abs((decimal)b);
    }

    // gcd divides both operands exactly (for non-both-zero inputs).
    [Property]
    public bool Gcd_DividesBothOperands(int a, int b)
    {
        if (a == 0 && b == 0) return true;                // gcd(0,0)=0, division undefined
        if (a == int.MinValue || b == int.MinValue) return true; // abs overflow guard
        var src = string.Format(System.Globalization.CultureInfo.InvariantCulture, "gcd {0} {1}", a, b);
        var g = long.Parse(Interpreter.Run(src));
        return g > 0 && a % g == 0 && b % g == 0;
    }

    // hypot is symmetric: hypot a b == hypot b a.
    [Property]
    public bool Hypot_IsSymmetric(byte a, byte b)
    {
        // byte values are always non-negative; no locale issue but explicit for consistency.
        return Interpreter.Run($"hypot {a} {b}") == Interpreter.Run($"hypot {b} {a}");
    }

    // clamp is idempotent: clamp (clamp x lo hi) lo hi == clamp x lo hi.
    [Property]
    public bool Clamp_IsIdempotent(int x, byte loB, byte hiSpan)
    {
        var lo = (int)loB;
        var hi = lo + (int)hiSpan;                        // guarantee lo <= hi
        // Use InvariantCulture to format: sv-SE and similar locales use Unicode minus (U+2212)
        // in string interpolation which the calc lexer rejects as an unexpected character.
        var src = string.Format(System.Globalization.CultureInfo.InvariantCulture, "clamp {0} {1} {2}", x, lo, hi);
        var once = Interpreter.Run(src);
        var src2 = string.Format(System.Globalization.CultureInfo.InvariantCulture, "clamp {0} {1} {2}", once, lo, hi);
        var twice = Interpreter.Run(src2);
        return once == twice;
    }

    // P1-012: property tests for combinatorics invariants

    // nCr n r == nCr n (n-r) — Pascal symmetry — for small non-negative n, r ≤ n.
    [Property]
    public bool Ncr_IsSymmetric(byte nB, byte rB)
    {
        var n = nB % 25;                 // keep within exact decimal range
        var r = rB % (n + 1);            // 0 ≤ r ≤ n
        var a = Interpreter.Run($"nCr {n} {r}");
        var b = Interpreter.Run($"nCr {n} {n - r}");
        return a == b;
    }

    // nPr n r == nCr n r * factorial r — for small n, r ≤ n (all exact).
    [Property]
    public bool Npr_Equals_Ncr_Times_RFactorial(byte nB, byte rB)
    {
        var n = nB % 12;                 // keep r! and nPr within long
        var r = rB % (n + 1);
        var npr = long.Parse(Interpreter.Run($"nPr {n} {r}"));
        var ncr = long.Parse(Interpreter.Run($"nCr {n} {r}"));
        var rfac = long.Parse(Interpreter.Run($"factorial {r}"));
        return npr == ncr * rfac;
    }

    // --- P3-014: statistics identities ---

    // sum [x] == x — a one-element sum is the element itself, type-preserved.
    [Property]
    public bool Sum_SingleElement_EqualsElement(int x)
    {
        var src = string.Format(System.Globalization.CultureInfo.InvariantCulture, "sum [{0}]", x);
        // sum preserves type: for integer x the result is the bare integer string.
        return Interpreter.Run(src) == x.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    // mean [x] == x — a one-element mean equals the element (float-promoted, compared numerically).
    [Property]
    public bool Mean_SingleElement_EqualsElement(int x)
    {
        var src = string.Format(System.Globalization.CultureInfo.InvariantCulture, "mean [{0}]", x);
        // mean is always float-promoted (mean [5] -> "5.0"); compare numerically so the
        // integer/float formatting difference does not cause a spurious failure.
        var result = decimal.Parse(Interpreter.Run(src), System.Globalization.CultureInfo.InvariantCulture);
        return result == x;
    }

    // min a b == min b a — commutativity of the two-scalar form.
    [Property]
    public bool ScalarMin_IsCommutative(int a, int b)
    {
        var ab = string.Format(System.Globalization.CultureInfo.InvariantCulture, "min {0} {1}", a, b);
        var ba = string.Format(System.Globalization.CultureInfo.InvariantCulture, "min {0} {1}", b, a);
        return Interpreter.Run(ab) == Interpreter.Run(ba);
    }

    // count v == length v when v has no NaN — count only diverges from length on NaN elements.
    [Property]
    public bool Count_EqualsLength_WhenNoNaN(byte[] elems)
    {
        // byte[] produces NaN-free small non-negative integers; empty array covers count [] == length [].
        var items = string.Join(", ", elems.Select(e =>
            ((int)e).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var vec = "[" + items + "]";
        return Interpreter.Run($"count {vec}") == Interpreter.Run($"length {vec}");
    }

    // --- P1-025: :info metadata ---

    [Fact]
    public void TryGetInfo_KnownBuiltin_ReturnsArityAndDescription()
    {
        Assert.True(BuiltinFunctions.TryGetInfo("atan2", out var info));
        Assert.Equal("2", info.Arity);
        Assert.False(string.IsNullOrWhiteSpace(info.Description));
    }

    [Fact]
    public void TryGetInfo_Sqrt_ReportsArityOne()
    {
        Assert.True(BuiltinFunctions.TryGetInfo("sqrt", out var info));
        Assert.Equal("1", info.Arity);
    }

    [Fact]
    public void TryGetInfo_Round_ReportsVariadicArity()
    {
        Assert.True(BuiltinFunctions.TryGetInfo("round", out var info));
        Assert.Equal("1 or 2", info.Arity);
    }

    [Fact]
    public void TryGetInfo_UnknownName_ReturnsFalse() =>
        Assert.False(BuiltinFunctions.TryGetInfo("notafunction", out _));

    // Invariant: every dispatchable built-in must carry :info metadata, so a future
    // built-in added to Table without an Info entry fails the suite.
    [Fact]
    public void EveryBuiltin_HasInfoMetadata()
    {
        foreach (var name in BuiltinFunctions.Names)
        {
            Assert.True(BuiltinFunctions.TryGetInfo(name, out _), $"missing :info for '{name}'");
        }
    }

    // P3-005: transpose, shape, length

    [Theory]
    [InlineData("transpose [1, 2; 3, 4]", "[1, 3; 2, 4]")]
    [InlineData("transpose [1, 2, 3; 4, 5, 6]", "[1, 4; 2, 5; 3, 6]")]  // 2×3 → 3×2
    public void Transpose_Matrix_SwapsRowsAndCols(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("shape [1, 2; 3, 4]", "[2, 2]")]
    [InlineData("shape [1, 2, 3]", "[3]")]
    public void Shape_Collection_ReturnsDimensionVector(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("length [1, 2; 3, 4]", "4")]
    [InlineData("length [1, 2, 3]", "3")]
    [InlineData("length []", "0")]
    public void Length_Collection_ReturnsElementCount(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("transpose [1, 2, 3]")]      // vector → Type
    [InlineData("transpose 5")]              // scalar → Type
    public void Transpose_NonMatrix_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("shape 5")]                  // scalar → Type
    [InlineData("shape true")]               // bool → Type
    public void Shape_NonCollection_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("length 5")]                 // scalar → Type
    [InlineData("length true")]              // bool → Type
    public void Length_NonCollection_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    [Property]
    public bool Transpose_Twice_IsIdentity(FsCheck.PositiveInt rows, FsCheck.PositiveInt cols)
    {
        var r = (rows.Get % 3) + 2;  // 2..4 rows → always a matrix
        var c = (cols.Get % 3) + 1;  // 1..3 cols
        var rowsTxt = Enumerable.Range(0, r).Select(i =>
            string.Join(", ", Enumerable.Range(0, c)
                .Select(j => (i * c + j).ToString(CultureInfo.InvariantCulture))));
        var literal = "[" + string.Join("; ", rowsTxt) + "]";
        // P1-028: unparenthesized `f g x` is now flat 2-arg application (f(g, x)),
        // not nested composition (f(g(x))) — nesting requires explicit parens.
        return Interpreter.Run($"transpose (transpose {literal})")
            == Interpreter.Run(literal);
    }

    // --- P3-004: construction-function invariants ---

    // length(zeros n) == n — for small non-negative n (bounded to avoid large allocations / §17 limit).
    [Property]
    public bool Zeros_Length_EqualsCount(FsCheck.NonNegativeInt n)
    {
        var count = n.Get % 100;          // 0..99 keeps allocation tiny and under the size limit
        var src = string.Format(CultureInfo.InvariantCulture, "length (zeros {0})", count);
        return Interpreter.Run(src) == count.ToString(CultureInfo.InvariantCulture);
    }

    // length(ones n) == n — same bound and contract as zeros.
    [Property]
    public bool Ones_Length_EqualsCount(FsCheck.NonNegativeInt n)
    {
        var count = n.Get % 100;
        var src = string.Format(CultureInfo.InvariantCulture, "length (ones {0})", count);
        return Interpreter.Run(src) == count.ToString(CultureInfo.InvariantCulture);
    }

    // length(linspace a b n) == n — the point count is exactly the third argument.
    [Property]
    public bool Linspace_Length_EqualsCount(int a, int b, FsCheck.NonNegativeInt n)
    {
        var count = n.Get % 100;
        var src = string.Format(CultureInfo.InvariantCulture, "length (linspace {0} {1} {2})", a, b, count);
        return Interpreter.Run(src) == count.ToString(CultureInfo.InvariantCulture);
    }

    // linspace a b 2 == [a, b] — a two-point linspace is exactly the two endpoints.
    [Property]
    public bool Linspace_TwoPoints_AreEndpoints(int a, int b)
    {
        var src = string.Format(CultureInfo.InvariantCulture, "linspace {0} {1} 2", a, b);
        var expected = string.Format(CultureInfo.InvariantCulture, "[{0}, {1}]", a, b);
        return Interpreter.Run(src) == expected;
    }

    // ─── P3-006: linear algebra (spec §7, engineering §12) ─────────────────────

    [Theory]
    [InlineData("det [1, 2; 3, 4]", "-2.0")]
    [InlineData("det [2, 0; 0, 3]", "6.0")]
    [InlineData("det [1, 2; 2, 4]", "0")]          // singular det is allowed → 0 (FormatFloat(0) = "0")
    public void Det_Square_ReturnsFloatPromoted(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("inv [1, 2; 3, 4]", "[-2, 1; 1.5, -0.5]")]
    [InlineData("inv [2, 0; 0, 4]", "[0.5, 0; 0, 0.25]")]
    public void Inv_Square_ReturnsInverse(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("dot [1, 2, 3] [4, 5, 6]", "32")]
    [InlineData("dot [1, 0] [0, 1]", "0")]
    [InlineData("dot [] []", "0")]
    public void Dot_EqualLength_ReturnsScalar(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("norm [3, 4]", "5.0")]
    [InlineData("norm [0, 0]", "0")]               // FormatFloat(0) = "0", not "0.0"
    public void Norm_Vector_ReturnsFloatPromoted(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("cross [1, 2, 3] [4, 5, 6]", "[-3, 6, -3]")]
    [InlineData("cross [1, 0, 0] [0, 1, 0]", "[0, 0, 1]")]
    public void Cross_ThreeVectors_ReturnsVector(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("solve [2, 1; 5, 3] [4, 7]", "[5, -6]")]
    [InlineData("solve [1, 0; 0, 1] [3, 4]", "[3, 4]")]
    public void Solve_System_ReturnsSolution(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("inv [1, 2; 2, 4]")]
    [InlineData("solve [1, 2; 2, 4] [1, 2]")]
    public void Inv_Solve_Singular_RaisesSingularMatrix(string input) =>
        Assert.Equal(ErrorKind.SingularMatrix, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("det [1, 2, 3; 4, 5, 6]")]            // non-square
    [InlineData("inv [1, 2, 3; 4, 5, 6]")]            // non-square
    [InlineData("cross [1, 2] [3, 4]")]               // not length-3
    [InlineData("cross [1, 2, 3] [4, 5]")]            // not length-3
    [InlineData("dot [1, 2] [1, 2, 3]")]              // unequal length
    [InlineData("solve [1, 2; 3, 4] [1, 2, 3]")]      // b length ≠ rows
    [InlineData("solve [1, 2, 3; 4, 5, 6] [1, 2]")]   // non-square A
    public void LinearAlgebra_BadShape_RaisesDimensionMismatch(string input) =>
        Assert.Equal(ErrorKind.DimensionMismatch, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("det [1, 2, 3]")]                     // vector, not matrix
    [InlineData("det 5")]
    [InlineData("norm 5")]                             // scalar, not vector/matrix
    [InlineData("norm true")]                         // boolean, not vector/matrix
    [InlineData("dot 5 [1, 2]")]
    public void LinearAlgebra_WrongType_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    // ─── P3-014: statistics — sum, mean, count, min, max ──────────────────────

    [Theory]
    [InlineData("sum [1, 2, 3, 4, 5]", "15")]
    [InlineData("sum []", "0")]
    [InlineData("sum [10, 20, 30]", "60")]
    [InlineData("sum [1.5, 2.5]", "4.0")]      // float element → float sum
    public void Sum_Vector_ReturnsNaturalType(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("mean [1, 2, 3, 4, 5]", "3.0")]
    [InlineData("mean [2, 4]", "3.0")]
    [InlineData("mean [1, 2]", "1.5")]
    public void Mean_Vector_FloatPromoted(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("count [1, 2, 3, 4, 5]", "5")]
    [InlineData("count [1, NaN, 3]", "2")]
    [InlineData("count []", "0")]
    [InlineData("count [NaN, NaN]", "0")]
    [InlineData("count [true, false]", "2")]   // count inspects NaN-ness only
    public void Count_Vector_CountsNonNaN(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("sum [1, NaN, 3]", "NaN")]
    [InlineData("mean [1, NaN, 3]", "NaN")]
    public void Stats_WithNaN_PropagatesNaN(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Fact]
    public void Mean_Empty_RaisesEmptyCollection() =>
        Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun("mean []").Error!.Kind);

    [Theory]
    [InlineData("sum 5")]
    [InlineData("mean 5")]
    [InlineData("count 5")]
    [InlineData("sum [1, 2; 3, 4]")]           // matrix rejected
    public void Stats_NonVector_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("sum [true, false]")]
    [InlineData("mean [true]")]
    public void Stats_NonNumericElement_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    // ─── P3-014: min / max (dual-arity) ───────────────────────────────────────

    [Theory]
    [InlineData("min [3, 1, 4, 1, 5]", "1")]
    [InlineData("max [3, 1, 4, 1, 5]", "5")]
    [InlineData("min [42]", "42")]
    [InlineData("max [-2, -5, -1]", "-1")]
    public void MinMax_VectorForm(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("min 3 7", "3")]
    [InlineData("max 3 7", "7")]
    [InlineData("min 7 3", "3")]
    [InlineData("max -1 -2", "-1")]
    public void MinMax_ScalarForm(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("min [1, 2.5]", "1")]          // integer winner stays integer
    [InlineData("min [1.5, 2]", "1.5")]        // float winner stays float
    [InlineData("min [3, 1, 4]", "1")]
    public void MinMax_PreservesElementType(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("min [1, NaN, 3]", "NaN")]
    [InlineData("max [1, NaN, 3]", "NaN")]
    [InlineData("min 3 NaN", "NaN")]
    [InlineData("min NaN 3", "NaN")]   // NaN in first position, two-scalar form
    [InlineData("max NaN 3", "NaN")]   // NaN in first position, two-scalar form
    [InlineData("max 3 NaN", "NaN")]   // max scalar form, NaN in second position
    public void MinMax_WithNaN_PropagatesNaN(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("min []")]
    [InlineData("max []")]
    public void MinMax_Empty_RaisesEmptyCollection(string input) =>
        Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("min 1 2 3")]
    [InlineData("max 1 2 3")]
    [InlineData("min 5")]
    public void MinMax_BadArity_RaisesArity(string input) =>
        Assert.Equal(ErrorKind.Arity, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("min [true, false]")]
    [InlineData("min 3 true")]
    public void MinMax_NonNumericElement_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    // ─── P3-014: :info metadata for statistics ─────────────────────────────────

    [Theory]
    [InlineData("sum", "1")]
    [InlineData("mean", "1")]
    [InlineData("count", "1")]
    [InlineData("min", "1 vector or 2 scalars")]
    [InlineData("max", "1 vector or 2 scalars")]
    public void TryGetInfo_Statistics_ReturnsArity(string name, string arity)
    {
        Assert.True(BuiltinFunctions.TryGetInfo(name, out var info));
        Assert.Equal(arity, info.Arity);
    }

    // ─── P3-004: construction functions (zeros, ones, identity, linspace) ───────

    [Theory]
    [InlineData("zeros 5", "[0, 0, 0, 0, 0]")]
    [InlineData("zeros 1", "[0]")]
    [InlineData("zeros 0", "[]")]
    [InlineData("ones 3", "[1, 1, 1]")]
    [InlineData("ones 0", "[]")]
    [InlineData("linspace 0 1 5", "[0, 0.25, 0.5, 0.75, 1]")]
    [InlineData("linspace 0 1 1", "[0]")]
    [InlineData("linspace 0 1 0", "[]")]
    [InlineData("linspace 0 10 3", "[0, 5, 10]")]
    [InlineData("linspace 2 2 3", "[2, 2, 2]")]
    [InlineData("linspace 1 0 5", "[1, 0.75, 0.5, 0.25, 0]")]
    [InlineData("identity 3", "[1, 0, 0; 0, 1, 0; 0, 0, 1]")]
    [InlineData("identity 1", "[1]")]
    [InlineData("identity 0", "[]")]
    public void Run_Construction_ProducesExpected(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    [Theory]
    [InlineData("zeros -1")]
    [InlineData("zeros 2.5")]
    [InlineData("ones -3")]
    [InlineData("ones 2.5")]
    [InlineData("linspace 0 1 -2")]
    [InlineData("linspace 0 1 2.5")]
    [InlineData("identity -1")]
    [InlineData("identity 2.5")]
    public void Run_ConstructionBadCount_RaisesDomain(string src) =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(src).Error!.Kind);

    [Theory]
    [InlineData("identity 1001")]
    [InlineData("zeros 2000000")]
    [InlineData("linspace 0 1 2000000")]
    public void Run_ConstructionOverLimit_RaisesOverflow(string src) =>
        Assert.Equal(ErrorKind.Overflow, Interpreter.TryRun(src).Error!.Kind);

    [Theory]
    [InlineData("zeros")]
    [InlineData("ones")]
    [InlineData("identity")]
    [InlineData("linspace")]
    public void Construction_HasInfoMetadata(string name) =>
        Assert.True(BuiltinFunctions.TryGetInfo(name, out _));

    // ─── P3-012: collection ops — first, last, reverse, take, drop ─────────────

    [Theory]
    [InlineData("first [1, 2, 3]", "1")]
    [InlineData("last [1, 2, 3]", "3")]
    [InlineData("first [42]", "42")]
    [InlineData("last [42]", "42")]
    public void FirstLast_NonEmptyVector_ReturnsEndElement(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("first []")]
    [InlineData("last []")]
    public void FirstLast_Empty_RaisesEmptyCollection(string input) =>
        Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("reverse [1, 2, 3]", "[3, 2, 1]")]
    [InlineData("reverse []", "[]")]
    [InlineData("reverse [1]", "[1]")]
    public void Reverse_Vector_ReversesOrder(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("take 3 [1, 2, 3, 4, 5]", "[1, 2, 3]")]
    [InlineData("take 10 [1, 2, 3]", "[1, 2, 3]")]    // never over-reads
    [InlineData("take 0 [1, 2, 3]", "[]")]
    [InlineData("take 3 []", "[]")]
    public void Take_Vector_ClampsToBounds(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("drop 2 [1, 2, 3, 4, 5]", "[3, 4, 5]")]
    [InlineData("drop 10 [1, 2, 3]", "[]")]
    [InlineData("drop 0 [1, 2, 3]", "[1, 2, 3]")]
    [InlineData("drop 1 [1, 2, 3, 4]", "[2, 3, 4]")]   // tail idiom (spec §7)
    public void Drop_Vector_ClampsToBounds(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("take (-1) [1, 2, 3]")]   // negative count — parens needed because -n[...] would index
    [InlineData("drop (-1) [1, 2, 3]")]
    [InlineData("take 1.5 [1, 2, 3]")]    // non-integer count
    [InlineData("drop 2.5 [1, 2, 3]")]
    public void TakeDrop_BadCount_RaisesDomain(string input) =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("first 5")]               // scalar → Type
    [InlineData("last true")]             // bool → Type
    [InlineData("reverse 5")]             // scalar → Type
    [InlineData("take 1 5")]              // scalar collection → Type
    [InlineData("drop 1 true")]           // bool collection → Type
    [InlineData("first [1, 2; 3, 4]")]    // matrix → Type (vector-only scope)
    public void CollectionOps_NonVector_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    [Fact]
    public void Take_InitIdiom_ReturnsAllButLast()
    {
        // spec §7: take (length v - 1) v  →  all but the last element.
        // Parser note: `length v - 1` parses as length(v, -1) due to the application rule
        // that allows `-` as a second arg to a function application. The idiomatic form
        // uses a let binding for the computed count.
        const string src = "let v = [1, 2, 3]\nlet n = length v\ntake (n - 1) v";
        Assert.Equal("[1, 2]", Interpreter.Run(src));
    }

    [Fact]
    public void First_PreservesElementUnit() =>
        Assert.Equal("180 cm", Interpreter.Run("first [180 cm, 175 cm]"));

    [Fact]
    public void Last_PreservesElementUnit() =>
        Assert.Equal("175 cm", Interpreter.Run("last [180 cm, 175 cm]"));

    [Fact]
    public void Min_PreservesElementUnit() =>
        Assert.Equal("175 cm", Interpreter.Run("min [180 cm, 175 cm]"));

    [Fact]
    public void Max_PreservesElementUnit() =>
        Assert.Equal("180 cm", Interpreter.Run("max [180 cm, 175 cm]"));

    [Theory]
    [InlineData("take 2 [1, 2, 3] cm", "[1, 2] cm")]
    [InlineData("drop 1 [1, 2, 3] cm", "[2, 3] cm")]
    [InlineData("reverse [1, 2, 3] cm", "[3, 2, 1] cm")]
    public void TakeDropReverse_PreservesVectorUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("take [1]")]              // 1 arg → Arity
    [InlineData("drop [1]")]              // 1 arg → Arity
    [InlineData("first [1] [2]")]         // 2 args to a unary → Arity
    public void CollectionOps_WrongArity_RaisesArity(string input) =>
        Assert.Equal(ErrorKind.Arity, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("first")]
    [InlineData("last")]
    [InlineData("reverse")]
    [InlineData("take")]
    [InlineData("drop")]
    public void CollectionOps_HasInfoMetadata(string name) =>
        Assert.True(BuiltinFunctions.TryGetInfo(name, out _));

    // ─── P3-013: collection ops — sort, unique, zip, flatten, contains ──────────

    [Theory]
    [InlineData("sort [3, 1, 4, 1, 5]", "[1, 1, 3, 4, 5]")]
    [InlineData("sort [5, 4, 3, 2, 1]", "[1, 2, 3, 4, 5]")]
    [InlineData("sort []", "[]")]
    [InlineData("sort [42]", "[42]")]
    [InlineData("sort [2.5, 1.5, 3.0]", "[1.5, 2.5, 3]")]   // float ordering preserved
    public void Sort_DimensionlessVector_SortsAscending(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("unique [1, 2, 2, 3, 3, 3]", "[1, 2, 3]")]
    [InlineData("unique []", "[]")]
    [InlineData("unique [5, 5, 5]", "[5]")]
    [InlineData("unique [3, 1, 3, 2, 1]", "[3, 1, 2]")]       // first-occurrence order preserved
    public void Unique_Vector_KeepsFirstOccurrenceOrder(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("zip [1, 2, 3] [4, 5, 6]", "[1, 4; 2, 5; 3, 6]")]
    [InlineData("zip [1] [2]", "[1, 2]")]                      // 1×2 matrix
    public void Zip_EqualLengthVectors_ProducesNx2Matrix(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Fact]
    public void Zip_EmptyVectors_ProducesEmptyMatrix() =>
        Assert.Equal("[]", Interpreter.Run("zip [] []"));   // 0×2 matrix renders []

    [Theory]
    [InlineData("zip [1, 2] [4, 5, 6]")]
    [InlineData("zip [1, 2, 3] [4, 5]")]
    [InlineData("zip [] [1]")]
    public void Zip_UnequalLengths_RaisesDimensionMismatch(string input) =>
        Assert.Equal(ErrorKind.DimensionMismatch, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("flatten [[1, 4], [2, 5], [3, 6]]", "[1, 4, 2, 5, 3, 6]")]   // vector-of-vectors
    [InlineData("flatten [1, 4; 2, 5; 3, 6]", "[1, 4, 2, 5, 3, 6]")]         // matrix, row-major
    [InlineData("flatten []", "[]")]
    [InlineData("flatten [[1], [2], [3]]", "[1, 2, 3]")]
    public void Flatten_NestedOrMatrix_ProducesRowMajorFlatVector(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("contains [1, 2, 3] 2", "true")]
    [InlineData("contains [1, 2, 3] 9", "false")]
    [InlineData("contains [] 1", "false")]
    [InlineData("contains [1, 2, 3] 2.0", "true")]            // int/float value equality (2 == 2.0)
    public void Contains_Vector_ReturnsMembershipBoolean(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("sort [1, NaN, 2]")]   // multi-element with interior NaN
    [InlineData("sort [NaN]")]         // single-element NaN — must still raise Domain
    public void Sort_VectorWithNaN_RaisesDomain(string input) =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(input).Error!.Kind);

    // P3-019: unit-aware sort regression locks
    [Theory]
    [InlineData("sort [5 m, 300 cm, 1 km]", "[3, 5, 1000] m")]                                              // observable B1, engineering §14.1
    [InlineData("sort [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]", "[60, 85, 120, 150, 200] km/h")] // homogeneous
    [InlineData("sort [5 m]", "[5] m")]                                                                      // single unit element
    [InlineData("sort [2 m, 1 m]", "[1, 2] m")]                                                             // already homogeneous
    public void Sort_UnitVector_NormalisesAndSortsAscending(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Fact]
    public void Sort_IncompatibleUnits_RaisesUnitMismatch() =>
        Assert.Equal(ErrorKind.UnitMismatch, Interpreter.TryRun("sort [5 m, 3 kg]").Error!.Kind);

    [Theory]
    [InlineData("sort 5")]                 // scalar → Type
    [InlineData("unique true")]            // bool → Type
    [InlineData("contains 5 2")]           // non-vector collection → Type
    [InlineData("flatten 5")]              // scalar → Type
    public void CollectionOps2_NonVector_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("sort [1] [2]")]           // 2 args to a unary → Arity
    [InlineData("unique [1] [2]")]         // 2 args to a unary → Arity
    [InlineData("zip [1]")]                // 1 arg to a binary → Arity
    [InlineData("contains [1, 2, 3]")]     // 1 arg to a binary → Arity
    [InlineData("flatten [1] [2]")]        // 2 args to a unary → Arity
    public void CollectionOps2_WrongArity_RaisesArity(string input) =>
        Assert.Equal(ErrorKind.Arity, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("sort")]
    [InlineData("unique")]
    [InlineData("zip")]
    [InlineData("flatten")]
    [InlineData("contains")]
    public void CollectionOps2_HasInfoMetadata(string name) =>
        Assert.True(BuiltinFunctions.TryGetInfo(name, out _));

    // ─── P3-015: median / variance / stdev ────────────────────────────────────

    [Theory]
    [InlineData("median [1, 2, 3, 4, 5]", "3")]        // odd → middle element (bare int)
    [InlineData("median [1, 2, 3, 4]", "2.5")]         // even → mean of two middles
    [InlineData("median [3, 1, 2]", "2")]              // unsorted → sorted copy
    [InlineData("median [42]", "42")]                  // single element
    [InlineData("median [1, 2, 3, 4, 5, 6]", "3.5")]   // even, 6 elements
    [InlineData("median [2, 4, 6, 8]", "5.0")]         // even, integral mean → float
    [InlineData("median [-5, -1, -2]", "-2")]          // negatives, unsorted
    public void Median_Vector(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("variance [1, 2, 3, 4, 5]", "2.5")]    // sample variance (n-1)
    [InlineData("variance [2, 4]", "2.0")]             // ((2-3)^2+(4-3)^2)/(2-1)=2, float-promoted
    public void Variance_Sample(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Fact]
    public void Stdev_IsSqrtOfSampleVariance() =>
        Assert.Equal("1.58113883008", Interpreter.Run("stdev [1, 2, 3, 4, 5]"));

    [Theory]
    [InlineData("median []")]
    [InlineData("variance []")]
    [InlineData("stdev []")]
    public void Stats2_Empty_RaisesEmptyCollection(string input) =>
        Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("median [1, NaN, 3]")]
    [InlineData("variance [1, NaN, 3]")]
    [InlineData("stdev [1, NaN, 3]")]
    public void Stats2_WithNaN_PropagatesNaN(string input) =>
        Assert.Equal("NaN", Interpreter.Run(input));

    [Theory]
    [InlineData("variance [5]")]   // n-1 = 0 → Domain
    [InlineData("stdev [5]")]
    public void Stats2_SingleElement_RaisesDomain(string input) =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("median 5")]                // not a vector
    [InlineData("variance [1, 2; 3, 4]")]   // matrix rejected
    [InlineData("stdev [true, false]")]     // non-numeric element
    public void Stats2_NonVectorOrNonNumeric_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    // stdev v ≈ sqrt(variance v) — numeric identity.
    [Property]
    public bool Stdev_EqualsSqrtVariance(byte[] elems)
    {
        // Use ≥ 2 NaN-free elements; small byte values keep magnitudes exact on decimal.
        if (elems.Length < 2)
        {
            return true;   // vacuously true — skip degenerate case
        }

        var items = string.Join(", ", elems.Select(e =>
            ((int)e).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var vec = "[" + items + "]";
        var stdevStr = Interpreter.Run($"stdev {vec}");
        var varStr = Interpreter.Run($"variance {vec}");
        if (stdevStr == "NaN" || varStr == "NaN")
        {
            return true;   // NaN propagation path; not the identity we test here
        }

        var stdev = decimal.Parse(stdevStr, System.Globalization.CultureInfo.InvariantCulture);
        var variance = decimal.Parse(varStr, System.Globalization.CultureInfo.InvariantCulture);
        // Compare within a relative tolerance for double→decimal sqrt rounding; the spec
        // notes stdev is float-promoted so small rounding errors from Math.Sqrt are expected.
        var epsilon = Math.Max(1e-6m, variance * 1e-6m);
        return Math.Abs(stdev * stdev - variance) <= epsilon;
    }

    // variance v >= 0 — variance is never negative.
    [Property]
    public bool Variance_IsNonNegative(byte[] elems)
    {
        if (elems.Length < 2)
        {
            return true;   // vacuously true — skip degenerate case
        }

        var items = string.Join(", ", elems.Select(e =>
            ((int)e).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var vec = "[" + items + "]";
        var varStr = Interpreter.Run($"variance {vec}");
        if (varStr == "NaN")
        {
            return true;   // NaN propagation — not the property we test
        }

        return decimal.Parse(varStr, System.Globalization.CultureInfo.InvariantCulture) >= 0m;
    }

    // median is order-independent: median (shuffle v) == median v.
    [Property]
    public bool Median_OrderIndependent(byte[] elems)
    {
        if (elems.Length == 0)
        {
            return true;   // vacuously true — skip empty case
        }

        var items = string.Join(", ", elems.Select(e =>
            ((int)e).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var vec = "[" + items + "]";
        var reversed = "[" + string.Join(", ", elems.Reverse().Select(e =>
            ((int)e).ToString(System.Globalization.CultureInfo.InvariantCulture))) + "]";
        return Interpreter.Run($"median {vec}") == Interpreter.Run($"median {reversed}");
    }

    // ─── P3-016: NaN-skipping statistics ───────────────────────────────────────

    [Theory]
    [InlineData("nansum [1, NaN, 3]", "4")]       // NaN skipped, stays integer
    [InlineData("nansum [1.5, NaN, 2.5]", "4.0")] // float element → float sum
    [InlineData("nansum [NaN, NaN]", "0")]         // all-NaN filters to [] → 0
    [InlineData("nansum []", "0")]
    public void NanSum_SkipsNaN_ReturnsNaturalType(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("nanmean [1, NaN, 3]", "2.0")]            // mean of [1,3], float-promoted
    [InlineData("nanmedian [1, NaN, 3]", "2.0")]          // median of [1,3] (even) → float
    [InlineData("nanstdev [1, NaN, 3]", "1.41421356237")]
    public void NanStats_SkipsNaN_DelegatesToBase(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("nanmean [NaN, NaN]")]
    [InlineData("nanmedian [NaN, NaN]")]
    [InlineData("nanstdev [NaN, NaN]")]
    public void NanStats_AllNaN_RaisesEmptyCollection(string input) =>
        Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("nanmean [NaN, NaN]", "nanmean")]
    [InlineData("nanmedian [NaN, NaN]", "nanmedian")]
    [InlineData("nanstdev [NaN, NaN]", "nanstdev")]
    public void NanStats_AllNaN_ErrorNamesNanVariant(string input, string fn)
    {
        var error = Interpreter.TryRun(input).Error!;
        Assert.Equal(ErrorKind.EmptyCollection, error.Kind);
        Assert.Contains(fn, error.Message);
    }

    [Fact]
    public void NanStdev_OneRealElement_RaisesDomain() =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun("nanstdev [1, NaN]").Error!.Kind);

    [Fact]
    public void NanStdev_OneRealElement_ErrorNamesNanStdev()
    {
        var error = Interpreter.TryRun("nanstdev [1, NaN]").Error!;
        Assert.Equal(ErrorKind.Domain, error.Kind);
        Assert.Contains("nanstdev", error.Message);
    }

    [Theory]
    [InlineData("nansum 5")]                 // non-vector
    [InlineData("nanmean [1, 2; 3, 4]")]     // matrix rejected
    [InlineData("nansum [true, NaN]")]       // non-numeric survivor
    public void NanStats_NonVectorOrNonNumeric_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    [Fact]
    public void NanSum_NonNumericSurvivor_ErrorNamesNanSum()
    {
        var error = Interpreter.TryRun("nansum [true, NaN]").Error!;
        Assert.Equal(ErrorKind.Type, error.Kind);
        Assert.Contains("nansum", error.Message);
    }

    // ─── P3-018: nan-* stats on unit vectors ──────────────────────────────────

    [Theory]
    [InlineData("nansum [10 m/s, NaN m/s, 30 m/s]", "40 m/s")]
    [InlineData("nansum [1 km, NaN km, 2 km]", "3 km")]
    public void NanSum_UnitVector_CarriesUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("nanmean [180 cm, NaN cm, 183 cm]", "181.5 cm")]
    [InlineData("nanmean [10 m, NaN m, 20 m]", "15 m")]
    public void NanMean_UnitVector_CarriesUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    // ─── P3-016: boolean aggregation (any/all) ─────────────────────────────────

    [Theory]
    [InlineData("any [true, false, true]", "true")]
    [InlineData("any [false, false]", "false")]
    [InlineData("all [true, true, true]", "true")]
    [InlineData("all [true, false, true]", "false")]
    public void AnyAll_BooleanVector_Folds(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("any []", "false")]   // OR identity
    [InlineData("all []", "true")]    // AND identity (vacuous)
    public void AnyAll_Empty_ReturnsIdentity(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Fact]
    public void Any_OverMappedPredicate_AggregatesBooleans() =>
        Assert.Equal("true", Interpreter.Run("any (map (_ > 100) [50, 150, 20])"));

    [Theory]
    [InlineData("any [true, 1]")]     // non-boolean even though 'true' present
    [InlineData("all [1, 2]")]
    [InlineData("any 5")]             // non-vector
    [InlineData("all [1, 2; 3, 4]")]  // matrix
    public void AnyAll_NonBooleanOrNonVector_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("any true false")]    // arity 2 via Unary
    [InlineData("all true false")]    // arity 2 via Unary
    public void AnyAll_BadArity_RaisesArity(string input) =>
        Assert.Equal(ErrorKind.Arity, Interpreter.TryRun(input).Error!.Kind);

    // ─── P3-016: :info arity metadata ──────────────────────────────────────────

    [Theory]
    [InlineData("nansum", "1")]
    [InlineData("nanmean", "1")]
    [InlineData("nanmedian", "1")]
    [InlineData("nanstdev", "1")]
    [InlineData("any", "1")]
    [InlineData("all", "1")]
    public void TryGetInfo_NanAndBoolAggregators_ReturnsArity(string name, string arity)
    {
        Assert.True(BuiltinFunctions.TryGetInfo(name, out var info));
        Assert.Equal(arity, info.Arity);
    }

    // ─── P3-018: unit-aware sum/mean ─────────────────────────────────────────

    [Theory]
    [InlineData("sum [10 m/s, 20 m/s, 30 m/s]", "60 m/s")]
    [InlineData("sum [1 km, 2 km, 3 km]", "6 km")]
    [InlineData("sum [1.5 m, 2.5 m]", "4 m")]                             // elements normalised to non-float; integer sum
    [InlineData("mean [180 cm, 175 cm, 183 cm, 178 cm]", "179 cm")]       // integer mean → bare + unit
    [InlineData("mean [5 m, 300 cm]", "4 m")]                            // cm normalised to m at construction
    [InlineData("mean [180 cm, 175 cm]", "177.5 cm")]                    // non-integer → float + unit
    [InlineData("mean [180 cm]", "180 cm")]                              // single element
    public void Stats_UnitVector_CarriesUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("sum [1 m, NaN m, 3 m]", "NaN m")]
    [InlineData("mean [1 m, NaN m, 3 m]", "NaN m")]
    [InlineData("min [1 m, NaN m, 3 m]", "NaN m")]
    [InlineData("max [1 m, NaN m, 3 m]", "NaN m")]
    public void Stats_UnitVectorWithNaN_PreservesUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    // Regression guards: dimensionless vectors must remain unchanged
    [Theory]
    [InlineData("sum [1, 2, 3, 4, 5]", "15")]
    [InlineData("mean [1, 2, 3, 4, 5]", "3.0")]
    [InlineData("sum []", "0")]
    [InlineData("sum [1, NaN, 3]", "NaN")]
    [InlineData("mean [1, NaN, 3]", "NaN")]
    public void Stats_DimensionlessVector_Unchanged(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("sum [5 m, 3 kg]")]
    public void Stats_IncompatibleUnitVector_RaisesUnitMismatch(string input) =>
        Assert.Equal(ErrorKind.UnitMismatch, Interpreter.TryRun(input).Error!.Kind);

    // ─── P3-023: unit-aware median / variance / stdev ─────────────────────────

    [Theory]
    [InlineData("median [180 cm, 175 cm, 183 cm]", "180 cm")]      // odd -> element, unit carried (behavior 1)
    [InlineData("median [2 cm, 4 cm]", "3 cm")]                    // even, integral mean -> tightened
    [InlineData("median [180 cm, 183 cm]", "181.5 cm")]            // even, fractional mean -> float + unit
    [InlineData("median [5 m, 300 cm]", "4 m")]                    // 300cm normalises to 3m; sorted [3,5]; mean 4
    [InlineData("stdev [180 cm, 175 cm, 183 cm]", "4.04145188433 cm")]  // same unit (behavior 2)
    [InlineData("stdev [2 cm, 4 cm]", "1.41421356237 cm")]         // non-integral float + unit
    [InlineData("variance [180 cm, 175 cm, 183 cm]", "16.3333333333 cm^2")]  // SQUARED unit (behavior 3)
    [InlineData("variance [2 cm, 4 cm]", "2 cm^2")]                // integral variance -> tightened squared unit
    [InlineData("variance [1 km, 2 km, 3 km]", "1 km^2")]          // km^2 spelling preserved
    public void UnitStats2_CarriesUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    // nan-variants inherit unit-awareness via FilterNaN (bonus, free with Median/Stdev fix)
    [Theory]
    [InlineData("nanmedian [180 cm, NaN cm, 183 cm]", "181.5 cm")]
    [InlineData("nanstdev [180 cm, NaN cm, 183 cm]", "2.12132034356 cm")]
    public void NanStats2_UnitVector_CarriesUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    // Regression guards: dimensionless unchanged (behavior 5)
    [Theory]
    [InlineData("median [1, 2, 3, 4, 5]", "3")]
    [InlineData("median [1, 2, 3, 4]", "2.5")]
    [InlineData("variance [1, 2, 3, 4, 5]", "2.5")]
    [InlineData("stdev [1, 2, 3, 4, 5]", "1.58113883008")]
    [InlineData("variance [2, 4]", "2.0")]
    public void UnitStats2_Dimensionless_Unchanged(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    // Regression guards: empty-collection edge case unchanged (behavior 4)
    [Theory]
    [InlineData("median []")]
    [InlineData("variance []")]
    [InlineData("stdev []")]
    public void UnitStats2_Empty_StillRaisesEmptyCollection(string input) =>
        Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("variance [5 cm]")]   // n-1 = 0 -> Domain, even with a unit
    [InlineData("stdev [5 cm]")]
    public void UnitStats2_SingleElement_StillRaisesDomain(string input) =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("median [1 m, NaN m, 3 m]", "NaN m")]
    [InlineData("variance [1 m, NaN m, 3 m]", "NaN m^2")]
    [InlineData("stdev [1 m, NaN m, 3 m]", "NaN m")]
    public void UnitStats2_WithNaN_PropagatesNaNWithResultUnit(
        string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Theory]
    [InlineData("median [5 m, 3 kg]")]
    [InlineData("variance [5 m, 3 kg]")]
    [InlineData("stdev [5 m, 3 kg]")]
    public void UnitStats2_IncompatibleUnits_RaisesUnitMismatch(string input) =>
        Assert.Equal(ErrorKind.UnitMismatch, Interpreter.TryRun(input).Error!.Kind);

    // ─── P5-005: angle-aware trig ────────────────────────────────────────────

    [Theory]
    [InlineData("sin", 90.0, AngleMode.Degrees, "1")]
    [InlineData("sin", 100.0, AngleMode.Gradians, "1")]
    [InlineData("cos", 0.0, AngleMode.Degrees, "1")]
    // tan(45°) is extremely close to 1 but not exactly 1.0 in double arithmetic
    // (tan(π/4) = 0.9999999999999999), so it renders as "1.0" (a float scalar).
    [InlineData("tan", 45.0, AngleMode.Degrees, "1.0")]
    public void Apply_ForwardTrig_ConvertsInput(string fn, double argD, AngleMode mode, string expected)
    {
        var arg = argD == Math.Truncate(argD)
            ? (CalcValue)new IntegerValue((long)argD)
            : new ScalarValue((decimal)argD, IsFloat: true);
        var result = BuiltinFunctions.Apply(fn,
            ImmutableArray.Create(arg), new SourceSpan(1, 1, 1), mode);
        Assert.Equal(expected, ValueFormatter.Format(result));
    }

    [Fact]
    public void Apply_Asin_One_InDegrees_ReturnsNinety()
    {
        var result = BuiltinFunctions.Apply("asin",
            ImmutableArray.Create<CalcValue>(new IntegerValue(1)),
            new SourceSpan(1, 1, 1), AngleMode.Degrees);
        Assert.Equal("90", ValueFormatter.Format(result));
    }

    [Fact]
    public void Apply_Atan2_InDegrees_ReturnsFortyFive()
    {
        // atan2(1, 1) in radians = pi/4 ≈ 0.785; in degrees should be 45
        var result = BuiltinFunctions.Apply("atan2",
            ImmutableArray.Create<CalcValue>(new IntegerValue(1), new IntegerValue(1)),
            new SourceSpan(1, 1, 1), AngleMode.Degrees);
        Assert.Equal("45", ValueFormatter.Format(result));
    }

    [Fact]
    public void Apply_RadiansMode_BehaviorUnchanged()
    {
        // Default radians: sin(pi/6) ≈ 0.5 — must not regress
        var pi = 3.14159265358979323846m;
        var arg = new ScalarValue(pi / 6, IsFloat: true);
        var result = BuiltinFunctions.Apply("sin",
            ImmutableArray.Create<CalcValue>(arg),
            new SourceSpan(1, 1, 1), AngleMode.Radians);
        Assert.Equal("0.5", ValueFormatter.Format(result));
    }

    // ─── P5-003: signature metadata, RenderSignature, ClosestBuiltin, Catalog ───

    [Theory]
    [InlineData("atan2", false, "atan2(y, x)")]
    [InlineData("round", false, "round(x[, places])")]
    [InlineData("clamp", true, "clamp(x, lo, hi) -> value")]
    [InlineData("clamp", false, "clamp(x, lo, hi)")]
    [InlineData("sqrt", false, "sqrt(x)")]
    public void RenderSignature_Builtin_ProducesExpected(string name, bool hint, string expected) =>
        Assert.Equal(expected, BuiltinFunctions.RenderSignature(name, hint));

    [Theory]
    [InlineData("notafunction")]
    [InlineData("zzzzzzz")]
    public void RenderSignature_UnknownName_ThrowsInvalidOperation(string name)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => BuiltinFunctions.RenderSignature(name));
        Assert.Contains(name, ex.Message);
    }

    [Theory]
    [InlineData("sqr", "sqrt")]
    [InlineData("sqt", "sqrt")]
    [InlineData("sine", "sin")]
    public void ClosestBuiltin_NearMiss_ReturnsSuggestion(string typo, string expected) =>
        Assert.Equal(expected, BuiltinFunctions.ClosestBuiltin(typo));

    [Theory]
    [InlineData("notafunction")]
    [InlineData("zzzzzzz")]
    public void ClosestBuiltin_FarMiss_ReturnsNull(string typo) =>
        Assert.Null(BuiltinFunctions.ClosestBuiltin(typo));

    [Fact]
    public void EveryBuiltin_HasSignatureAndCategory()
    {
        foreach (var name in BuiltinFunctions.Names)
        {
            Assert.True(BuiltinFunctions.TryGetInfo(name, out var info));
            Assert.False(string.IsNullOrWhiteSpace(info.Category));
            var sig = BuiltinFunctions.RenderSignature(name);
            Assert.StartsWith(name + "(", sig);
            Assert.EndsWith(")", sig);   // balanced parens, no return hint in :info form
        }
    }

    [Fact]
    public void Catalog_GroupsByCategory_IncludesTrigAndStatistics()
    {
        var cats = BuiltinFunctions.Catalog.Select(c => c.Category).ToList();
        Assert.Contains("trig", cats);
        Assert.Contains("statistics", cats);
        var trig = BuiltinFunctions.Catalog.First(c => c.Category == "trig").Signatures;
        Assert.Contains("atan2(y, x) -> angle", trig);
    }
}
