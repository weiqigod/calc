using System.Collections.Immutable;
using System.Globalization;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Functions;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Evaluation;

/// <summary>
/// Pure, zero-I/O forward-mode automatic differentiation (<see cref="DualValue"/>) and
/// first-order Gaussian uncertainty propagation (<see cref="UncertainValue"/>) substrate.
/// Both features share the exact same analytic derivatives and exact 28-digit
/// <see langword="decimal"/> algebraic kernels (plus full <c>--float64</c> parity).
/// </summary>
internal static class DualMath
{
    private const double DegToRad = Math.PI / 180d;
    private const double GradToRad = Math.PI / 200d;
    private static readonly double TwoOverSqrtPi = 2d / Math.Sqrt(Math.PI);
    private static readonly double Ln10 = Math.Log(10d);
    private static readonly double Ln2 = Math.Log(2d);

    // -------------------------------------------------------------------------
    // Core decimal numeric helpers (exact 28-digit sqrt, hypot, integer pow)
    // -------------------------------------------------------------------------

    /// <summary>
    /// Full 28-digit decimal square root via Newton–Raphson seeded from
    /// <see cref="Math.Sqrt"/> (converges in 2–3 iterations).
    /// </summary>
    internal static decimal DecimalSqrt(decimal x, SourceSpan span)
    {
        if (x < 0m)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "sqrt of a negative number is not differentiable in real mode",
                hint: "ensure the argument to sqrt is non-negative");
        }

        if (x == 0m)
        {
            return 0m;
        }

        var guess = (decimal)Math.Sqrt((double)x);
        if (guess == 0m)
        {
            guess = 1e-14m;
        }

        decimal prev = -1m;
        for (var i = 0; i < 12; i++)
        {
            var next = (guess + x / guess) / 2m;
            if (next == guess || next == prev)
            {
                return next;
            }

            prev = guess;
            guess = next;
        }

        return guess;
    }

    /// <summary>
    /// Overflow-safe 28-digit decimal Euclidean norm <c>sqrt(a^2 + b^2)</c>.
    /// </summary>
    internal static decimal DecimalHypot(decimal a, decimal b, SourceSpan span)
    {
        var aa = Math.Abs(a);
        var bb = Math.Abs(b);
        if (aa < bb)
        {
            (aa, bb) = (bb, aa);
        }

        if (aa == 0m)
        {
            return 0m;
        }

        try
        {
            var r = bb / aa;
            return aa * DecimalSqrt(1m + r * r, span);
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    /// <summary>
    /// Exact 28-digit decimal integer exponentiation by squaring.
    /// </summary>
    internal static decimal DecimalIntPow(decimal b, long exp, SourceSpan span)
    {
        if (exp == 0)
        {
            return 1m;
        }

        if (exp < 0)
        {
            if (b == 0m)
            {
                throw new CalcError(
                    ErrorKind.DivisionByZero,
                    span,
                    "division by zero (0 raised to a negative power)",
                    hint: "use a non-zero base when raising to a negative exponent");
            }

            try
            {
                var pos = DecimalIntPow(b, checked(-exp), span);
                return 1m / pos;
            }
            catch (OverflowException)
            {
                throw OverflowError(span);
            }
        }

        try
        {
            decimal result = 1m;
            decimal factor = b;
            long n = exp;
            while (n > 0)
            {
                if ((n & 1) == 1)
                {
                    result *= factor;
                }

                n >>= 1;
                if (n > 0)
                {
                    factor *= factor;
                }
            }

            return result;
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    // -------------------------------------------------------------------------
    // Uncertainty construction (`+-`, `±`, `pm`)
    // -------------------------------------------------------------------------

    /// <summary>
    /// Constructs an <see cref="UncertainValue"/> from <paramref name="valArg"/> and
    /// <paramref name="errArg"/>, enforcing non-negative uncertainty, real-only operands,
    /// and physical unit reconciliation (including the <c>10 +- 0.1 m</c> shorthand).
    /// </summary>
    internal static CalcValue MakeUncertain(
        CalcValue valArg,
        CalcValue errArg,
        SourceSpan span,
        bool useFloat64)
    {
        ValidateUncertaintyConstructorOperand(valArg, "nominal value", span);
        ValidateUncertaintyConstructorOperand(errArg, "uncertainty", span);

        if (valArg is NaNValue || errArg is NaNValue)
        {
            var nanUnit = ResolvePlusMinusUnit(valArg.Unit, errArg.Unit, span).Unit;
            return new NaNValue { Unit = nanUnit };
        }

        var (unit, errScale) = ResolvePlusMinusUnit(valArg.Unit, errArg.Unit, span);

        var effectiveFloat64 = useFloat64 || HasBinary64(valArg) || HasBinary64(errArg);
        if (effectiveFloat64)
        {
            var v = ToDouble(valArg);
            var e = ToDouble(errArg) * (double)errScale;
            if (e < 0d)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "uncertainty must be non-negative",
                    hint: "use a value >= 0 after '+-' or in pm(value, error)");
            }

            return CreateFloat64Uncertain(v, e, span) with { Unit = unit };
        }

        decimal valDec;
        decimal errDec;
        try
        {
            valDec = ToDecimal(valArg);
            errDec = ToDecimal(errArg) * errScale;
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }

        if (errDec < 0m)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "uncertainty must be non-negative",
                hint: "use a value >= 0 after '+-' or in pm(value, error)");
        }

        return new UncertainValue(valDec, errDec, IsFloat: true) { Unit = unit };
    }

    private static void ValidateUncertaintyConstructorOperand(
        CalcValue value, string role, SourceSpan span)
    {
        switch (value)
        {
            case IntegerValue or ScalarValue or NaNValue:
                return;
            case UncertainValue:
                throw new CalcError(
                    ErrorKind.Type,
                    span,
                    "cannot apply '+-' to an already uncertain value",
                    hint: "combine uncertain quantities with arithmetic operators (+, -, *, /, ^)");
            case DualValue:
                throw new CalcError(
                    ErrorKind.Type,
                    span,
                    "cannot mix autodiff dual values and uncertain values",
                    hint: "evaluate autodiff and uncertainty propagation separately");
            default:
                throw new CalcError(
                    ErrorKind.Type,
                    span,
                    $"uncertainty {role} must be a real number, not a {TypeName.Of(value)}",
                    hint: "pass plain real numbers to '+-' or pm");
        }
    }

    private static (UnitDimension? Unit, decimal ErrScale) ResolvePlusMinusUnit(
        UnitDimension? valUnit, UnitDimension? errUnit, SourceSpan span)
    {
        if (valUnit is null && errUnit is null)
        {
            return (null, 1m);
        }

        // Shorthand `10 +- 0.1 m`: LHS dimensionless, RHS carries the shared unit.
        if (valUnit is null && errUnit is { } rhsUnit)
        {
            return (rhsUnit, 1m);
        }

        // LHS carries a unit while RHS is bare (`10 m +- 0.1`): ambiguous / mismatch.
        if (valUnit is { } lhsUnit && errUnit is null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"cannot combine {UnitNaming.CategoryName(lhsUnit)} and dimensionless [1] with '+-'",
                hint: "attach a compatible unit to the uncertainty or write (10 +- 0.1) m");
        }

        // Both carry units (e.g. `10 m +- 5 cm` or `20 degC +- 0.9 deltaF`):
        // reconcile via CombineAdditive; error scales linearly without offset.
        var (combinedUnit, rightScale) = UnitArithmetic.CombineAdditive(
            valUnit, errUnit, isAdd: true, span);
        return (combinedUnit, Math.Abs(rightScale));
    }

    // -------------------------------------------------------------------------
    // Dual binary arithmetic (with units)
    // -------------------------------------------------------------------------

    internal static CalcValue ApplyDualBinary(
        CalcValue left,
        CalcValue right,
        BinaryOperator op,
        SourceSpan span,
        bool useFloat64,
        UnitRegistry units)
    {
        if (left is UncertainValue || right is UncertainValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "cannot mix autodiff dual values and uncertain values",
                hint: "evaluate autodiff and uncertainty propagation separately");
        }

        if (left is ComplexValue || right is ComplexValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "autodiff dual numbers are real-valued and do not support complex arithmetic",
                hint: "differentiate real-valued expressions only");
        }

        var effectiveFloat64 = useFloat64 || HasBinary64(left) || HasBinary64(right);

        if (op is BinaryOperator.Add or BinaryOperator.Sub)
        {
            var isAdd = op == BinaryOperator.Add;
            var tempAdd = TemperatureRules.ApplyAdditive(left.Unit, right.Unit, isAdd, span, units);
            var (addUnit, rightFactor, rightOffset) = tempAdd is { } t
                ? (t.Unit, t.RightScaleFactor, t.RightOffset)
                : UnitArithmetic.CombineAdditive(left.Unit, right.Unit, isAdd, span) switch
                {
                    var (u, f) => (u, f, 0m),
                };

            if (effectiveFloat64)
            {
                var (av, ad) = AsFloat64Dual(left);
                var (bv, bd) = AsFloat64Dual(right);
                var rf = (double)rightFactor;
                var ro = (double)rightOffset;
                var adjBv = bv * rf + ro;
                var adjBd = bd * rf; // NEVER add offset to derivative!
                var rv = isAdd ? av + adjBv : av - adjBv;
                var rd = isAdd ? ad + adjBd : ad - adjBd;
                return CreateFloat64Dual(rv, rd, span) with { Unit = addUnit };
            }

            try
            {
                var (av, ad) = AsDecimalDual(left);
                var (bv, bd) = AsDecimalDual(right);
                var adjBv = bv * rightFactor + rightOffset;
                var adjBd = bd * rightFactor; // NEVER add offset to derivative!
                var rv = isAdd ? av + adjBv : av - adjBv;
                var rd = isAdd ? ad + adjBd : ad - adjBd;
                if (rightOffset != 0m)
                {
                    rv = SnapTempResidual(rv, Math.Abs(av) + Math.Abs(adjBv));
                }

                return new DualValue(rv, rd) { Unit = addUnit };
            }
            catch (OverflowException)
            {
                throw OverflowError(span);
            }
        }

        if (op == BinaryOperator.Mul)
        {
            TemperatureRules.RejectIfScalingAbsolute(left.Unit, right.Unit, span);
            var (mulUnit, mulFixup) = UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: +1, span, units);

            if (effectiveFloat64)
            {
                var (av, ad) = AsFloat64Dual(left);
                var (bv, bd) = AsFloat64Dual(right);
                var fix = (double)mulFixup;
                return CreateFloat64Dual(
                    av * bv * fix,
                    (ad * bv + av * bd) * fix,
                    span) with
                {
                    Unit = mulUnit,
                };
            }

            try
            {
                var (av, ad) = AsDecimalDual(left);
                var (bv, bd) = AsDecimalDual(right);
                return new DualValue(
                    av * bv * mulFixup,
                    (ad * bv + av * bd) * mulFixup)
                {
                    Unit = mulUnit,
                };
            }
            catch (OverflowException)
            {
                throw OverflowError(span);
            }
        }

        if (op == BinaryOperator.Div)
        {
            var (divUnit, divFixup) = UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: -1, span, units);

            if (effectiveFloat64)
            {
                var (av, ad) = AsFloat64Dual(left);
                var (bv, bd) = AsFloat64Dual(right);
                if (bv == 0d)
                {
                    throw DivisionByZeroError(span);
                }

                var fix = (double)divFixup;
                var q = av / bv;
                var dq = (ad - q * bd) / bv;
                return CreateFloat64Dual(q * fix, dq * fix, span) with { Unit = divUnit };
            }

            try
            {
                var (av, ad) = AsDecimalDual(left);
                var (bv, bd) = AsDecimalDual(right);
                if (bv == 0m)
                {
                    throw DivisionByZeroError(span);
                }

                var q = av / bv;
                var dq = (ad - q * bd) / bv;
                return new DualValue(q * divFixup, dq * divFixup) { Unit = divUnit };
            }
            catch (OverflowException)
            {
                throw OverflowError(span);
            }
        }

        if (op == BinaryOperator.Pow)
        {
            var expScalar = effectiveFloat64
                ? SafeDoubleToDecimal(AsFloat64Dual(right).V, span)
                : AsDecimalDual(right).V;
            if (left.Unit is not null && !IsZeroDeriv(right, effectiveFloat64))
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    "a unit-bearing base requires a constant integer exponent during autodiff",
                    hint: "strip the unit before differentiating with respect to the exponent");
            }

            var powUnit = UnitArithmetic.CombinePower(left.Unit, right.Unit, expScalar, span);
            return ApplyDualPow(left, right, effectiveFloat64, span) with { Unit = powUnit };
        }

        if (op == BinaryOperator.Mod)
        {
            if (left.Unit is { Offset: not 0m } || right.Unit is { Offset: not 0m })
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    "modulo is not defined on offset temperature scales",
                    hint: "use a temperature difference (deltaC, deltaF) or convert to kelvin first");
            }

            var (modUnit, rightFactor) = UnitArithmetic.CombineAdditive(
                left.Unit, right.Unit, isAdd: false, span);

            if (effectiveFloat64)
            {
                var (av, ad) = AsFloat64Dual(left);
                var (bv, bd) = AsFloat64Dual(right);
                bv *= (double)rightFactor;
                bd *= (double)rightFactor;
                if (bv == 0d)
                {
                    throw new CalcError(ErrorKind.DivisionByZero, span, "modulo by zero");
                }

                var q = Math.Floor(av / bv);
                return CreateFloat64Dual(av - q * bv, ad - q * bd, span) with { Unit = modUnit };
            }

            try
            {
                var (av, ad) = AsDecimalDual(left);
                var (bv, bd) = AsDecimalDual(right);
                bv *= rightFactor;
                bd *= rightFactor;
                if (bv == 0m)
                {
                    throw new CalcError(ErrorKind.DivisionByZero, span, "modulo by zero");
                }

                var q = Math.Floor(av / bv);
                return new DualValue(av - q * bv, ad - q * bd) { Unit = modUnit };
            }
            catch (OverflowException)
            {
                throw OverflowError(span);
            }
        }

        throw new CalcError(
            ErrorKind.Type,
            span,
            $"operator '{op}' is not supported on dual numbers");
    }

    internal static CalcValue ApplyDualElementBinary(
        CalcValue left,
        CalcValue right,
        BinaryOperator op,
        SourceSpan span,
        bool useFloat64)
    {
        if (left is UncertainValue || right is UncertainValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "cannot mix autodiff dual values and uncertain values");
        }

        var effectiveFloat64 = useFloat64 || HasBinary64(left) || HasBinary64(right);
        return op switch
        {
            BinaryOperator.Add or BinaryOperator.DotAdd => effectiveFloat64
                ? CreateFloat64Dual(
                    AsFloat64Dual(left).V + AsFloat64Dual(right).V,
                    AsFloat64Dual(left).D + AsFloat64Dual(right).D,
                    span)
                : CheckedDecimalDualAddSub(left, right, isAdd: true, span),
            BinaryOperator.Sub or BinaryOperator.DotSub => effectiveFloat64
                ? CreateFloat64Dual(
                    AsFloat64Dual(left).V - AsFloat64Dual(right).V,
                    AsFloat64Dual(left).D - AsFloat64Dual(right).D,
                    span)
                : CheckedDecimalDualAddSub(left, right, isAdd: false, span),
            BinaryOperator.Mul or BinaryOperator.DotMul => CheckedDualMul(left, right, effectiveFloat64, span),
            BinaryOperator.Div or BinaryOperator.DotDiv => CheckedDualDiv(left, right, effectiveFloat64, span),
            BinaryOperator.Pow or BinaryOperator.DotPow => ApplyDualPow(left, right, effectiveFloat64, span),
            _ => throw new CalcError(ErrorKind.Type, span, $"operator '{op}' is not supported on dual numbers"),
        };
    }

    private static DualValue CheckedDecimalDualAddSub(
        CalcValue left, CalcValue right, bool isAdd, SourceSpan span)
    {
        try
        {
            var (av, ad) = AsDecimalDual(left);
            var (bv, bd) = AsDecimalDual(right);
            return isAdd
                ? new DualValue(av + bv, ad + bd)
                : new DualValue(av - bv, ad - bd);
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    private static DualValue CheckedDualMul(
        CalcValue left, CalcValue right, bool effectiveFloat64, SourceSpan span)
    {
        if (effectiveFloat64)
        {
            var (av, ad) = AsFloat64Dual(left);
            var (bv, bd) = AsFloat64Dual(right);
            return CreateFloat64Dual(av * bv, ad * bv + av * bd, span);
        }

        try
        {
            var (av, ad) = AsDecimalDual(left);
            var (bv, bd) = AsDecimalDual(right);
            return new DualValue(av * bv, ad * bv + av * bd);
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    private static DualValue CheckedDualDiv(
        CalcValue left, CalcValue right, bool effectiveFloat64, SourceSpan span)
    {
        if (effectiveFloat64)
        {
            var (av, ad) = AsFloat64Dual(left);
            var (bv, bd) = AsFloat64Dual(right);
            if (bv == 0d)
            {
                throw DivisionByZeroError(span);
            }

            var q = av / bv;
            return CreateFloat64Dual(q, (ad - q * bd) / bv, span);
        }

        try
        {
            var (av, ad) = AsDecimalDual(left);
            var (bv, bd) = AsDecimalDual(right);
            if (bv == 0m)
            {
                throw DivisionByZeroError(span);
            }

            var q = av / bv;
            return new DualValue(q, (ad - q * bd) / bv);
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    private static DualValue ApplyDualPow(
        CalcValue left, CalcValue right, bool effectiveFloat64, SourceSpan span)
    {
        if (effectiveFloat64)
        {
            var (u, du) = AsFloat64Dual(left);
            var (v, dv) = AsFloat64Dual(right);

            if (dv == 0d)
            {
                if (v == 0d)
                {
                    return CreateFloat64Dual(1d, 0d, span);
                }

                if (v == 1d)
                {
                    return CreateFloat64Dual(u, du, span);
                }

                var isInt = v == Math.Truncate(v);
                if (u < 0d && !isInt)
                {
                    throw new CalcError(
                        ErrorKind.Domain,
                        span,
                        "negative base with fractional exponent is not differentiable in real mode");
                }

                if (u == 0d)
                {
                    if (v < 0d)
                    {
                        throw DivisionByZeroError(span);
                    }

                    if (v < 1d && du != 0d)
                    {
                        throw new CalcError(
                            ErrorKind.Domain,
                            span,
                            "derivative of x^p with p < 1 is undefined at x = 0");
                    }

                    return CreateFloat64Dual(0d, 0d, span);
                }

                var val = Math.Pow(u, v);
                var deriv = v * Math.Pow(u, v - 1d) * du;
                return CreateFloat64Dual(val, deriv, span);
            }

            if (u <= 0d)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "variable exponent requires a strictly positive base in real autodiff",
                    hint: "d/dx (u^v) involves ln(u), which requires u > 0");
            }

            var pv = Math.Pow(u, v);
            var pd = pv * (dv * Math.Log(u) + v * du / u);
            return CreateFloat64Dual(pv, pd, span);
        }

        try
        {
            var (u, du) = AsDecimalDual(left);
            var (v, dv) = AsDecimalDual(right);

            if (dv == 0m)
            {
                if (v == 0m)
                {
                    return new DualValue(1m, 0m);
                }

                if (v == 1m)
                {
                    return new DualValue(u, du);
                }

                if (v == Math.Truncate(v) && v >= long.MinValue + 1 && v <= long.MaxValue - 1)
                {
                    var n = (long)v;
                    if (u == 0m && n < 0)
                    {
                        throw DivisionByZeroError(span);
                    }

                    var val = DecimalIntPow(u, n, span);
                    var deriv = (u == 0m && n >= 2)
                        ? 0m
                        : n * DecimalIntPow(u, n - 1, span) * du;
                    return new DualValue(val, deriv);
                }

                if (u < 0m)
                {
                    throw new CalcError(
                        ErrorKind.Domain,
                        span,
                        "negative base with fractional exponent is not differentiable in real mode");
                }

                if (u == 0m)
                {
                    if (v < 0m)
                    {
                        throw DivisionByZeroError(span);
                    }

                    if (v < 1m && du != 0m)
                    {
                        throw new CalcError(
                            ErrorKind.Domain,
                            span,
                            "derivative of x^p with p < 1 is undefined at x = 0");
                    }

                    return new DualValue(0m, 0m);
                }

                if (v == 0.5m)
                {
                    var root = DecimalSqrt(u, span);
                    return new DualValue(root, du / (2m * root));
                }

                var dVal = SafeDoubleToDecimal(Math.Pow((double)u, (double)v), span);
                var dDeriv = SafeDoubleToDecimal(
                    (double)v * Math.Pow((double)u, (double)(v - 1m)) * (double)du, span);
                return new DualValue(dVal, dDeriv);
            }

            if (u <= 0m)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "variable exponent requires a strictly positive base in real autodiff",
                    hint: "d/dx (u^v) involves ln(u), which requires u > 0");
            }

            var duVal = (double)u;
            var dvVal = (double)v;
            var powDouble = Math.Pow(duVal, dvVal);
            var powDec = v == Math.Truncate(v) && v >= long.MinValue + 1 && v <= long.MaxValue - 1
                ? DecimalIntPow(u, (long)v, span)
                : SafeDoubleToDecimal(powDouble, span);
            var derivDouble = powDouble * ((double)dv * Math.Log(duVal) + dvVal * (double)du / duVal);
            return new DualValue(powDec, SafeDoubleToDecimal(derivDouble, span));
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    // -------------------------------------------------------------------------
    // Uncertain binary arithmetic (independent Gaussian quadrature + units)
    // -------------------------------------------------------------------------

    internal static CalcValue ApplyUncertainBinary(
        CalcValue left,
        CalcValue right,
        BinaryOperator op,
        SourceSpan span,
        bool useFloat64,
        UnitRegistry units)
    {
        if (left is DualValue || right is DualValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "cannot mix autodiff dual values and uncertain values",
                hint: "evaluate autodiff and uncertainty propagation separately");
        }

        if (left is ComplexValue || right is ComplexValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "uncertain values are real-valued and do not support complex arithmetic");
        }

        var effectiveFloat64 = useFloat64 || HasBinary64(left) || HasBinary64(right);

        if (op is BinaryOperator.Add or BinaryOperator.Sub)
        {
            var isAdd = op == BinaryOperator.Add;
            var tempAdd = TemperatureRules.ApplyAdditive(left.Unit, right.Unit, isAdd, span, units);
            var (addUnit, rightFactor, rightOffset) = tempAdd is { } t
                ? (t.Unit, t.RightScaleFactor, t.RightOffset)
                : UnitArithmetic.CombineAdditive(left.Unit, right.Unit, isAdd, span) switch
                {
                    var (u, f) => (u, f, 0m),
                };

            if (effectiveFloat64)
            {
                var (av, ae) = AsFloat64Uncertain(left);
                var (bv, be) = AsFloat64Uncertain(right);
                var rf = (double)rightFactor;
                var ro = (double)rightOffset;
                var adjBv = bv * rf + ro;
                var adjBe = be * Math.Abs(rf); // NEVER add offset to error!
                var rv = isAdd ? av + adjBv : av - adjBv;
                if (rightOffset != 0m && Math.Abs(rv) < 1e-12 * Math.Max(1d, Math.Abs(av) + Math.Abs(adjBv)))
                {
                    rv = 0d;
                }

                var re = double.Hypot(ae, adjBe);
                return CreateFloat64Uncertain(rv, re, span) with { Unit = addUnit };
            }

            try
            {
                var (av, ae) = AsDecimalUncertain(left);
                var (bv, be) = AsDecimalUncertain(right);
                var adjBv = bv * rightFactor + rightOffset;
                var adjBe = be * Math.Abs(rightFactor); // NEVER add offset to error!
                var rv = isAdd ? av + adjBv : av - adjBv;
                if (rightOffset != 0m)
                {
                    rv = SnapTempResidual(rv, Math.Abs(av) + Math.Abs(adjBv));
                    adjBe = SnapTempResidual(adjBe, Math.Max(1m, adjBe));
                }

                var re = DecimalHypot(ae, adjBe, span);
                return new UncertainValue(rv, re, IsFloat: true) { Unit = addUnit };
            }
            catch (OverflowException)
            {
                throw OverflowError(span);
            }
        }

        if (op == BinaryOperator.Mul)
        {
            TemperatureRules.RejectIfScalingAbsolute(left.Unit, right.Unit, span);
            var (mulUnit, mulFixup) = UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: +1, span, units);

            if (effectiveFloat64)
            {
                var (av, ae) = AsFloat64Uncertain(left);
                var (bv, be) = AsFloat64Uncertain(right);
                var fix = (double)mulFixup;
                var rv = av * bv * fix;
                var re = double.Hypot(bv * ae, av * be) * Math.Abs(fix);
                return CreateFloat64Uncertain(rv, re, span) with { Unit = mulUnit };
            }

            try
            {
                var (av, ae) = AsDecimalUncertain(left);
                var (bv, be) = AsDecimalUncertain(right);
                var rv = av * bv * mulFixup;
                var re = DecimalHypot(bv * ae, av * be, span) * Math.Abs(mulFixup);
                return new UncertainValue(rv, re, IsFloat: true) { Unit = mulUnit };
            }
            catch (OverflowException)
            {
                throw OverflowError(span);
            }
        }

        if (op == BinaryOperator.Div)
        {
            var (divUnit, divFixup) = UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: -1, span, units);

            if (effectiveFloat64)
            {
                var (av, ae) = AsFloat64Uncertain(left);
                var (bv, be) = AsFloat64Uncertain(right);
                if (bv == 0d)
                {
                    throw DivisionByZeroError(span);
                }

                var fix = (double)divFixup;
                var q = av / bv;
                var re = double.Hypot(ae / bv, q * be / bv) * Math.Abs(fix);
                return CreateFloat64Uncertain(q * fix, re, span) with { Unit = divUnit };
            }

            try
            {
                var (av, ae) = AsDecimalUncertain(left);
                var (bv, be) = AsDecimalUncertain(right);
                if (bv == 0m)
                {
                    throw DivisionByZeroError(span);
                }

                var q = av / bv;
                var re = DecimalHypot(ae / bv, q * be / bv, span) * Math.Abs(divFixup);
                return new UncertainValue(q * divFixup, re, IsFloat: true) { Unit = divUnit };
            }
            catch (OverflowException)
            {
                throw OverflowError(span);
            }
        }

        if (op == BinaryOperator.Pow)
        {
            var expScalar = effectiveFloat64
                ? SafeDoubleToDecimal(AsFloat64Uncertain(right).V, span)
                : AsDecimalUncertain(right).V;
            if (left.Unit is not null && !IsZeroError(right, effectiveFloat64))
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    "a unit-bearing base requires an exact integer exponent",
                    hint: "use a plain integer exponent when raising a unit-bearing measurement to a power");
            }

            var powUnit = UnitArithmetic.CombinePower(left.Unit, right.Unit, expScalar, span);
            return ApplyUncertainPow(left, right, effectiveFloat64, span) with { Unit = powUnit };
        }

        if (op == BinaryOperator.Mod)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "modulo is not defined on uncertain values",
                hint: "extract the nominal value with nominal(x) before taking modulo");
        }

        throw new CalcError(
            ErrorKind.Type,
            span,
            $"operator '{op}' is not supported on uncertain values");
    }

    internal static CalcValue ApplyUncertainElementBinary(
        CalcValue left,
        CalcValue right,
        BinaryOperator op,
        SourceSpan span,
        bool useFloat64)
    {
        if (left is DualValue || right is DualValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "cannot mix autodiff dual values and uncertain values");
        }

        var effectiveFloat64 = useFloat64 || HasBinary64(left) || HasBinary64(right);
        return op switch
        {
            BinaryOperator.Add or BinaryOperator.DotAdd => CheckedUncertainAddSub(left, right, isAdd: true, effectiveFloat64, span),
            BinaryOperator.Sub or BinaryOperator.DotSub => CheckedUncertainAddSub(left, right, isAdd: false, effectiveFloat64, span),
            BinaryOperator.Mul or BinaryOperator.DotMul => CheckedUncertainMul(left, right, effectiveFloat64, span),
            BinaryOperator.Div or BinaryOperator.DotDiv => CheckedUncertainDiv(left, right, effectiveFloat64, span),
            BinaryOperator.Pow or BinaryOperator.DotPow => ApplyUncertainPow(left, right, effectiveFloat64, span),
            _ => throw new CalcError(ErrorKind.Type, span, $"operator '{op}' is not supported on uncertain values"),
        };
    }

    private static UncertainValue CheckedUncertainAddSub(
        CalcValue left, CalcValue right, bool isAdd, bool effectiveFloat64, SourceSpan span)
    {
        if (effectiveFloat64)
        {
            var (av, ae) = AsFloat64Uncertain(left);
            var (bv, be) = AsFloat64Uncertain(right);
            return CreateFloat64Uncertain(isAdd ? av + bv : av - bv, double.Hypot(ae, be), span);
        }

        try
        {
            var (av, ae) = AsDecimalUncertain(left);
            var (bv, be) = AsDecimalUncertain(right);
            return new UncertainValue(isAdd ? av + bv : av - bv, DecimalHypot(ae, be, span), IsFloat: true);
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    private static UncertainValue CheckedUncertainMul(
        CalcValue left, CalcValue right, bool effectiveFloat64, SourceSpan span)
    {
        if (effectiveFloat64)
        {
            var (av, ae) = AsFloat64Uncertain(left);
            var (bv, be) = AsFloat64Uncertain(right);
            return CreateFloat64Uncertain(av * bv, double.Hypot(bv * ae, av * be), span);
        }

        try
        {
            var (av, ae) = AsDecimalUncertain(left);
            var (bv, be) = AsDecimalUncertain(right);
            return new UncertainValue(av * bv, DecimalHypot(bv * ae, av * be, span), IsFloat: true);
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    private static UncertainValue CheckedUncertainDiv(
        CalcValue left, CalcValue right, bool effectiveFloat64, SourceSpan span)
    {
        if (effectiveFloat64)
        {
            var (av, ae) = AsFloat64Uncertain(left);
            var (bv, be) = AsFloat64Uncertain(right);
            if (bv == 0d)
            {
                throw DivisionByZeroError(span);
            }

            var q = av / bv;
            return CreateFloat64Uncertain(q, double.Hypot(ae / bv, q * be / bv), span);
        }

        try
        {
            var (av, ae) = AsDecimalUncertain(left);
            var (bv, be) = AsDecimalUncertain(right);
            if (bv == 0m)
            {
                throw DivisionByZeroError(span);
            }

            var q = av / bv;
            return new UncertainValue(q, DecimalHypot(ae / bv, q * be / bv, span), IsFloat: true);
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    private static UncertainValue ApplyUncertainPow(
        CalcValue left, CalcValue right, bool effectiveFloat64, SourceSpan span)
    {
        if (effectiveFloat64)
        {
            var (a, sa) = AsFloat64Uncertain(left);
            var (b, sb) = AsFloat64Uncertain(right);

            if (sb == 0d)
            {
                if (b == 0d)
                {
                    return CreateFloat64Uncertain(1d, 0d, span);
                }

                if (b == 1d)
                {
                    return CreateFloat64Uncertain(a, sa, span);
                }

                var isInt = b == Math.Truncate(b);
                if (a < 0d && !isInt)
                {
                    throw new CalcError(
                        ErrorKind.Domain,
                        span,
                        "negative base with fractional exponent is undefined for uncertain values");
                }

                if (a == 0d)
                {
                    if (b < 0d)
                    {
                        throw DivisionByZeroError(span);
                    }

                    if (b < 1d && sa != 0d)
                    {
                        throw new CalcError(
                            ErrorKind.Domain,
                            span,
                            "uncertainty propagation for x^p with p < 1 is undefined at x = 0");
                    }

                    return CreateFloat64Uncertain(0d, 0d, span);
                }

                var val = Math.Pow(a, b);
                var err = Math.Abs(b * Math.Pow(a, b - 1d)) * sa;
                return CreateFloat64Uncertain(val, err, span);
            }

            if (a <= 0d)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "uncertain exponent requires a strictly positive base");
            }

            var pv = Math.Pow(a, b);
            var da = b * Math.Pow(a, b - 1d) * sa;
            var db = pv * Math.Log(a) * sb;
            return CreateFloat64Uncertain(pv, double.Hypot(da, db), span);
        }

        try
        {
            var (a, sa) = AsDecimalUncertain(left);
            var (b, sb) = AsDecimalUncertain(right);

            if (sb == 0m)
            {
                if (b == 0m)
                {
                    return new UncertainValue(1m, 0m, IsFloat: true);
                }

                if (b == 1m)
                {
                    return new UncertainValue(a, sa, IsFloat: true);
                }

                if (b == Math.Truncate(b) && b >= long.MinValue + 1 && b <= long.MaxValue - 1)
                {
                    var n = (long)b;
                    if (a == 0m && n < 0)
                    {
                        throw DivisionByZeroError(span);
                    }

                    var val = DecimalIntPow(a, n, span);
                    var err = (a == 0m && n >= 2)
                        ? 0m
                        : Math.Abs(n * DecimalIntPow(a, n - 1, span)) * sa;
                    return new UncertainValue(val, err, IsFloat: true);
                }

                if (a < 0m)
                {
                    throw new CalcError(
                        ErrorKind.Domain,
                        span,
                        "negative base with fractional exponent is undefined for uncertain values");
                }

                if (a == 0m)
                {
                    if (b < 0m)
                    {
                        throw DivisionByZeroError(span);
                    }

                    if (b < 1m && sa != 0m)
                    {
                        throw new CalcError(
                            ErrorKind.Domain,
                            span,
                            "uncertainty propagation for x^p with p < 1 is undefined at x = 0");
                    }

                    return new UncertainValue(0m, 0m, IsFloat: true);
                }

                if (b == 0.5m)
                {
                    var root = DecimalSqrt(a, span);
                    return new UncertainValue(root, sa / (2m * root), IsFloat: true);
                }

                var dVal = SafeDoubleToDecimal(Math.Pow((double)a, (double)b), span);
                var dErr = SafeDoubleToDecimal(
                    Math.Abs((double)b * Math.Pow((double)a, (double)(b - 1m))) * (double)sa, span);
                return new UncertainValue(dVal, dErr, IsFloat: true);
            }

            if (a <= 0m)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "uncertain exponent requires a strictly positive base");
            }

            var ad = (double)a;
            var bd = (double)b;
            var pv = Math.Pow(ad, bd);
            var valDec = b == Math.Truncate(b) && b >= long.MinValue + 1 && b <= long.MaxValue - 1
                ? DecimalIntPow(a, (long)b, span)
                : SafeDoubleToDecimal(pv, span);
            var da = bd * Math.Pow(ad, bd - 1d) * (double)sa;
            var db = pv * Math.Log(ad) * (double)sb;
            return new UncertainValue(valDec, SafeDoubleToDecimal(double.Hypot(da, db), span), IsFloat: true);
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    // -------------------------------------------------------------------------
    // Built-in dispatch for DualValue & UncertainValue (shared analytic kernels)
    // -------------------------------------------------------------------------

    internal static bool ContainsDualOrUncertain(ImmutableArray<CalcValue> args)
    {
        foreach (var arg in args)
        {
            if (ContainsDualOrUncertain(arg))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool ContainsDualOrUncertain(CalcValue value) => value switch
    {
        DualValue or UncertainValue => true,
        VectorValue v when !v.IsPackedNumeric => v.Elements.Any(ContainsDualOrUncertain),
        MatrixValue m when !m.IsPackedNumeric => m.Elements.Any(ContainsDualOrUncertain),
        _ => false,
    };

    private static bool ContainsDual(ImmutableArray<CalcValue> args) =>
        args.Any(ContainsDual);

    private static bool ContainsDual(CalcValue value) => value switch
    {
        DualValue => true,
        VectorValue v when !v.IsPackedNumeric => v.Elements.Any(ContainsDual),
        MatrixValue m when !m.IsPackedNumeric => m.Elements.Any(ContainsDual),
        _ => false,
    };

    private static bool ContainsUncertain(ImmutableArray<CalcValue> args) =>
        args.Any(ContainsUncertain);

    private static bool ContainsUncertain(CalcValue value) => value switch
    {
        UncertainValue => true,
        VectorValue v when !v.IsPackedNumeric => v.Elements.Any(ContainsUncertain),
        MatrixValue m when !m.IsPackedNumeric => m.Elements.Any(ContainsUncertain),
        _ => false,
    };

    /// <summary>
    /// Evaluates a built-in function when at least one argument (or vector element) is a
    /// <see cref="DualValue"/> or <see cref="UncertainValue"/>. Returns
    /// <see langword="null"/> only for structural collection operations that can fall through
    /// to standard handling (such as <c>length</c>, <c>first</c>, <c>reverse</c>).
    /// </summary>
    internal static CalcValue? TryApplyBuiltin(
        string name,
        ImmutableArray<CalcValue> args,
        SourceSpan span,
        AngleMode angle,
        bool strict,
        bool useFloat64,
        UnitRegistry registry)
    {
        // Let uncertainty inspection & construction built-ins handle UncertainValue directly.
        if (name is "pm" or "nominal" or "uncertainty" or "relErr")
        {
            return null;
        }

        // Structural collection builtins work identically regardless of element type.
        if (name is "length" or "shape" or "first" or "last" or "reverse" or "take" or "drop"
            or "transpose" or "flatten" or "zip" or "count")
        {
            return null;
        }

        var hasDual = ContainsDual(args);
        var hasUncertain = ContainsUncertain(args);
        if (hasDual && hasUncertain)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "cannot mix autodiff dual values and uncertain values",
                hint: "evaluate autodiff and uncertainty propagation separately");
        }

        var isDual = hasDual;
        var effectiveFloat64 = useFloat64 || args.Any(HasBinary64);

        return name switch
        {
            // Unary differentiable functions (shared dual-derivative core)
            "sqrt" => ApplyUnary(args, name, span, a => EvalSqrt(a, isDual, effectiveFloat64, span, registry)),
            "cbrt" => ApplyUnary(args, name, span, a => EvalCbrt(a, isDual, effectiveFloat64, span, registry)),
            "abs" => ApplyUnary(args, name, span, a => EvalAbs(a, isDual, effectiveFloat64, span)),
            "sin" => ApplyUnary(args, name, span, a => EvalForwardTrig(a, "sin", angle, strict, isDual, effectiveFloat64, span)),
            "cos" => ApplyUnary(args, name, span, a => EvalForwardTrig(a, "cos", angle, strict, isDual, effectiveFloat64, span)),
            "tan" => ApplyUnary(args, name, span, a => EvalForwardTrig(a, "tan", angle, strict, isDual, effectiveFloat64, span)),
            "asin" => ApplyUnary(args, name, span, a => EvalInverseTrig(a, "asin", angle, strict, isDual, effectiveFloat64, span)),
            "acos" => ApplyUnary(args, name, span, a => EvalInverseTrig(a, "acos", angle, strict, isDual, effectiveFloat64, span)),
            "atan" => ApplyUnary(args, name, span, a => EvalInverseTrig(a, "atan", angle, strict, isDual, effectiveFloat64, span)),
            "sinh" => ApplyUnary(args, name, span, a => EvalHyperbolic(a, "sinh", isDual, effectiveFloat64, span)),
            "cosh" => ApplyUnary(args, name, span, a => EvalHyperbolic(a, "cosh", isDual, effectiveFloat64, span)),
            "tanh" => ApplyUnary(args, name, span, a => EvalHyperbolic(a, "tanh", isDual, effectiveFloat64, span)),
            "asinh" => ApplyUnary(args, name, span, a => EvalHyperbolic(a, "asinh", isDual, effectiveFloat64, span)),
            "acosh" => ApplyUnary(args, name, span, a => EvalHyperbolic(a, "acosh", isDual, effectiveFloat64, span)),
            "atanh" => ApplyUnary(args, name, span, a => EvalHyperbolic(a, "atanh", isDual, effectiveFloat64, span)),
            "exp" => ApplyUnary(args, name, span, a => EvalExp(a, strict, isDual, effectiveFloat64, span)),
            "ln" => ApplyUnary(args, name, span, a => EvalLog(a, "ln", 1d, strict, requireDimensionless: false, isDual, effectiveFloat64, span)),
            "log" => ApplyUnary(args, name, span, a => EvalLog(a, "log", Ln10, strict, requireDimensionless: false, isDual, effectiveFloat64, span)),
            "log10" => ApplyUnary(args, name, span, a => EvalLog(a, "log10", Ln10, strict, requireDimensionless: false, isDual, effectiveFloat64, span)),
            "log2" => ApplyUnary(args, name, span, a => EvalLog(a, "log2", Ln2, strict, requireDimensionless: true, isDual, effectiveFloat64, span)),
            "erf" => ApplyUnary(args, name, span, a => EvalErf(a, isComplementary: false, isDual, effectiveFloat64, span)),
            "erfc" => ApplyUnary(args, name, span, a => EvalErf(a, isComplementary: true, isDual, effectiveFloat64, span)),
            "toK" => ApplyUnary(args, name, span, a => EvalTemperature(a, "K", "toK", isDual, effectiveFloat64, span, registry)),
            "toCelsius" => ApplyUnary(args, name, span, a => EvalTemperature(a, "degC", "toCelsius", isDual, effectiveFloat64, span, registry)),
            "toFahrenheit" => ApplyUnary(args, name, span, a => EvalTemperature(a, "degF", "toFahrenheit", isDual, effectiveFloat64, span, registry)),
            "sign" => ApplyUnary(args, name, span, a => EvalSign(a, effectiveFloat64, span)),
            "floor" when isDual => ApplyUnary(args, name, span, a => EvalPiecewiseConst(a, Math.Floor, Math.Floor, effectiveFloat64, span)),
            "ceil" when isDual => ApplyUnary(args, name, span, a => EvalPiecewiseConst(a, Math.Ceiling, Math.Ceiling, effectiveFloat64, span)),
            "trunc" when isDual => ApplyUnary(args, name, span, a => EvalPiecewiseConst(a, Math.Truncate, Math.Truncate, effectiveFloat64, span)),
            "fract" when isDual => ApplyUnary(args, name, span, a => EvalFractDual(a, effectiveFloat64, span)),

            // Multi-argument differentiable functions
            "atan2" => EvalAtan2(args, angle, strict, isDual, effectiveFloat64, span),
            "hypot" => EvalHypot(args, isDual, effectiveFloat64, span),
            "logb" => EvalLogb(args, isDual, effectiveFloat64, span),
            "lerp" => EvalLerp(args, isDual, effectiveFloat64, span),
            "clamp" => EvalClamp(args, isDual, effectiveFloat64, span),

            // Vector aggregations (for adGrad / adJacobian & uncertain collections)
            "sum" => ApplyUnary(args, name, span, a => EvalVectorSum(a, isDual, effectiveFloat64, span)),
            "mean" => ApplyUnary(args, name, span, a => EvalVectorMean(a, isDual, effectiveFloat64, span)),
            "dot" => EvalVectorDot(args, isDual, effectiveFloat64, span, registry),
            "norm" => ApplyUnary(args, name, span, a => EvalVectorNorm(a, isDual, effectiveFloat64, span)),

            _ => throw new CalcError(
                ErrorKind.Type,
                span,
                $"'{name}' does not support {(isDual ? "autodiff dual" : "uncertain")} values",
                hint: isDual
                    ? "use elementary arithmetic and differentiable math functions inside autodiff"
                    : "use nominal(x) to extract a plain scalar before calling non-differentiable functions"),
        };
    }

    private static CalcValue ApplyUnary(
        ImmutableArray<CalcValue> args, string name, SourceSpan span, Func<CalcValue, CalcValue> fn)
    {
        if (args.Length != 1)
        {
            throw new CalcError(
                ErrorKind.Arity,
                span,
                $"'{name}' requires 1 argument, got {args.Length}",
                hint: ErrorHints.Arity);
        }

        return fn(args[0]);
    }

    private static CalcValue WrapUnaryResult(
        double val,
        double dfdx,
        CalcValue arg,
        bool isDual,
        bool effectiveFloat64,
        SourceSpan span,
        UnitDimension? unit = null)
    {
        if (effectiveFloat64)
        {
            if (isDual)
            {
                var (_, d) = AsFloat64Dual(arg);
                return CreateFloat64Dual(val, dfdx * d, span) with { Unit = unit };
            }

            var (_, e) = AsFloat64Uncertain(arg);
            return CreateFloat64Uncertain(val, Math.Abs(dfdx) * e, span) with { Unit = unit };
        }

        var valDec = SafeDoubleToDecimal(val, span);
        if (isDual)
        {
            var (_, d) = AsDecimalDual(arg);
            var derivDec = SafeDoubleToDecimal(dfdx * (double)d, span);
            return new DualValue(valDec, derivDec) { Unit = unit };
        }

        var (_, err) = AsDecimalUncertain(arg);
        var errDec = SafeDoubleToDecimal(Math.Abs(dfdx) * (double)err, span);
        return new UncertainValue(valDec, errDec, IsFloat: true) { Unit = unit };
    }

    private static CalcValue EvalSqrt(
        CalcValue arg, bool isDual, bool effectiveFloat64, SourceSpan span, UnitRegistry registry)
    {
        var (rootUnit, fixup) = UnitArithmetic.CombineRoot(arg.Unit, 2, span, registry);

        if (effectiveFloat64)
        {
            var x = isDual ? AsFloat64Dual(arg).V : AsFloat64Uncertain(arg).V;
            var dx = isDual ? AsFloat64Dual(arg).D : AsFloat64Uncertain(arg).E;
            if (x < 0d)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "sqrt of a negative number is not defined for real dual/uncertain values");
            }

            if (x == 0d)
            {
                if (dx != 0d)
                {
                    throw new CalcError(
                        ErrorKind.Domain,
                        span,
                        "derivative of sqrt is undefined at 0");
                }

                return (isDual
                    ? (CalcValue)CreateFloat64Dual(0d, 0d, span)
                    : CreateFloat64Uncertain(0d, 0d, span)) with
                {
                    Unit = rootUnit,
                };
            }

            var r = Math.Sqrt(x);
            var fix = (double)fixup;
            var dfdx = 0.5 / r * fix;
            return (isDual
                ? (CalcValue)CreateFloat64Dual(r * fix, dfdx * dx, span)
                : CreateFloat64Uncertain(r * fix, Math.Abs(dfdx) * dx, span)) with
            {
                Unit = rootUnit,
            };
        }

        var xm = isDual ? AsDecimalDual(arg).V : AsDecimalUncertain(arg).V;
        var dxm = isDual ? AsDecimalDual(arg).D : AsDecimalUncertain(arg).E;
        if (xm < 0m)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "sqrt of a negative number is not defined for real dual/uncertain values");
        }

        if (xm == 0m)
        {
            if (dxm != 0m)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "derivative of sqrt is undefined at 0");
            }

            return (isDual
                ? (CalcValue)new DualValue(0m, 0m)
                : new UncertainValue(0m, 0m, IsFloat: true)) with
            {
                Unit = rootUnit,
            };
        }

        var rm = DecimalSqrt(xm, span);
        var derivM = dxm / (2m * rm) * fixup;
        return (isDual
            ? (CalcValue)new DualValue(rm * fixup, derivM)
            : new UncertainValue(rm * fixup, Math.Abs(derivM), IsFloat: true)) with
        {
            Unit = rootUnit,
        };
    }

    private static CalcValue EvalCbrt(
        CalcValue arg, bool isDual, bool effectiveFloat64, SourceSpan span, UnitRegistry registry)
    {
        var (rootUnit, fixup) = UnitArithmetic.CombineRoot(arg.Unit, 3, span, registry);
        var x = PrimalAsDouble(arg, effectiveFloat64);
        var dx = TangentAsDouble(arg, isDual, effectiveFloat64);
        if (x == 0d)
        {
            if (dx != 0d)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "derivative of cbrt is undefined at 0");
            }

            return (isDual
                ? (CalcValue)(effectiveFloat64 ? CreateFloat64Dual(0d, 0d, span) : new DualValue(0m, 0m))
                : (effectiveFloat64 ? CreateFloat64Uncertain(0d, 0d, span) : new UncertainValue(0m, 0m, IsFloat: true))) with
            {
                Unit = rootUnit,
            };
        }

        var r = Math.Cbrt(x);
        var fix = (double)fixup;
        return WrapUnaryResult(r * fix, fix / (3d * r * r), arg, isDual, effectiveFloat64, span, rootUnit);
    }

    private static CalcValue EvalAbs(CalcValue arg, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (effectiveFloat64)
        {
            if (isDual)
            {
                var (v, d) = AsFloat64Dual(arg);
                var rd = v > 0d ? d : v < 0d ? -d : 0d;
                return CreateFloat64Dual(Math.Abs(v), rd, span) with { Unit = arg.Unit };
            }

            var (uv, ue) = AsFloat64Uncertain(arg);
            return CreateFloat64Uncertain(Math.Abs(uv), ue, span) with { Unit = arg.Unit };
        }

        if (isDual)
        {
            var (v, d) = AsDecimalDual(arg);
            var rd = v > 0m ? d : v < 0m ? -d : 0m;
            return new DualValue(Math.Abs(v), rd) { Unit = arg.Unit };
        }

        var (uvm, uem) = AsDecimalUncertain(arg);
        return new UncertainValue(Math.Abs(uvm), uem, IsFloat: true) { Unit = arg.Unit };
    }

    private static CalcValue EvalForwardTrig(
        CalcValue arg, string name, AngleMode angle, bool strict, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (strict && arg.Unit is { } u && !IsPureAngle(u))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{name}' requires a dimensionless or angle argument in strict mode");
        }

        var k = arg.Unit is { } angleUnit && IsPureAngle(angleUnit)
            ? (double)angleUnit.Scale
            : AngleToRadScale(angle);
        var x = PrimalAsDouble(arg, effectiveFloat64);
        var theta = x * k;

        double val;
        double dtheta;
        switch (name)
        {
            case "sin":
                val = Math.Sin(theta);
                dtheta = Math.Cos(theta);
                break;
            case "cos":
                val = Math.Cos(theta);
                dtheta = -Math.Sin(theta);
                break;
            case "tan":
                var c = Math.Cos(theta);
                if (c == 0d)
                {
                    throw new CalcError(ErrorKind.Domain, span, "tan is undefined at odd multiples of pi/2");
                }

                val = Math.Tan(theta);
                dtheta = 1d / (c * c);
                break;
            default:
                throw new InvalidOperationException($"unexpected trig function '{name}'");
        }

        return WrapUnaryResult(val, dtheta * k, arg, isDual, effectiveFloat64, span);
    }

    private static CalcValue EvalInverseTrig(
        CalcValue arg, string name, AngleMode angle, bool strict, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (strict && arg.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{name}' requires a dimensionless argument in strict mode");
        }

        var k = AngleToRadScale(angle);
        var x = PrimalAsDouble(arg, effectiveFloat64);
        var dx = TangentAsDouble(arg, isDual, effectiveFloat64);

        double valRad;
        double dradDx;
        switch (name)
        {
            case "asin":
                if (x < -1d || x > 1d)
                {
                    throw new CalcError(ErrorKind.Domain, span, "asin is defined only for arguments in [-1, 1]");
                }

                if (Math.Abs(x) == 1d && dx != 0d)
                {
                    throw new CalcError(ErrorKind.Domain, span, "derivative of asin is undefined at ±1");
                }

                valRad = Math.Asin(x);
                dradDx = Math.Abs(x) == 1d ? 0d : 1d / Math.Sqrt(1d - x * x);
                break;

            case "acos":
                if (x < -1d || x > 1d)
                {
                    throw new CalcError(ErrorKind.Domain, span, "acos is defined only for arguments in [-1, 1]");
                }

                if (Math.Abs(x) == 1d && dx != 0d)
                {
                    throw new CalcError(ErrorKind.Domain, span, "derivative of acos is undefined at ±1");
                }

                valRad = Math.Acos(x);
                dradDx = Math.Abs(x) == 1d ? 0d : -1d / Math.Sqrt(1d - x * x);
                break;

            case "atan":
                valRad = Math.Atan(x);
                dradDx = 1d / (1d + x * x);
                break;

            default:
                throw new InvalidOperationException($"unexpected inverse trig function '{name}'");
        }

        return WrapUnaryResult(valRad / k, dradDx / k, arg, isDual, effectiveFloat64, span);
    }

    private static CalcValue EvalHyperbolic(
        CalcValue arg, string name, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        RequireDimensionless(arg, name, span);
        var x = PrimalAsDouble(arg, effectiveFloat64);
        var dx = TangentAsDouble(arg, isDual, effectiveFloat64);

        double val;
        double dfdx;
        switch (name)
        {
            case "sinh":
                val = Math.Sinh(x);
                dfdx = Math.Cosh(x);
                break;
            case "cosh":
                val = Math.Cosh(x);
                dfdx = Math.Sinh(x);
                break;
            case "tanh":
                val = Math.Tanh(x);
                dfdx = 1d - val * val;
                break;
            case "asinh":
                val = Math.Asinh(x);
                dfdx = 1d / double.Hypot(x, 1d);
                break;
            case "acosh":
                if (x < 1d)
                {
                    throw new CalcError(ErrorKind.Domain, span, "acosh requires an argument >= 1 in real mode");
                }

                if (x == 1d && dx != 0d)
                {
                    throw new CalcError(ErrorKind.Domain, span, "derivative of acosh is undefined at 1");
                }

                val = Math.Acosh(x);
                dfdx = x == 1d ? 0d : 1d / Math.Sqrt(x * x - 1d);
                break;
            case "atanh":
                if (Math.Abs(x) >= 1d)
                {
                    throw new CalcError(ErrorKind.Domain, span, "atanh requires an argument in (-1, 1) in real mode");
                }

                val = Math.Atanh(x);
                dfdx = 1d / (1d - x * x);
                break;
            default:
                throw new InvalidOperationException($"unexpected hyperbolic function '{name}'");
        }

        return WrapUnaryResult(val, dfdx, arg, isDual, effectiveFloat64, span);
    }

    private static CalcValue EvalExp(
        CalcValue arg, bool strict, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (strict)
        {
            RequireDimensionless(arg, "exp", span);
        }

        var x = PrimalAsDouble(arg, effectiveFloat64);
        var e = Math.Exp(x);
        return WrapUnaryResult(e, e, arg, isDual, effectiveFloat64, span);
    }

    private static CalcValue EvalLog(
        CalcValue arg,
        string name,
        double lnBase,
        bool strict,
        bool requireDimensionless,
        bool isDual,
        bool effectiveFloat64,
        SourceSpan span)
    {
        if (strict || requireDimensionless)
        {
            RequireDimensionless(arg, name, span);
        }

        var x = PrimalAsDouble(arg, effectiveFloat64);
        if (x <= 0d)
        {
            throw new CalcError(ErrorKind.Domain, span, $"{name} is defined only for positive arguments");
        }

        var val = lnBase == 1d ? Math.Log(x) : Math.Log(x) / lnBase;
        var dfdx = 1d / (x * lnBase);
        return WrapUnaryResult(val, dfdx, arg, isDual, effectiveFloat64, span);
    }

    private static CalcValue EvalErf(
        CalcValue arg, bool isComplementary, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        RequireDimensionless(arg, isComplementary ? "erfc" : "erf", span);
        var x = PrimalAsDouble(arg, effectiveFloat64);
        var val = isComplementary ? BuiltinFunctions.ErfcCore(x) : BuiltinFunctions.ErfCore(x);
        var deriv = TwoOverSqrtPi * Math.Exp(-x * x);
        if (isComplementary)
        {
            deriv = -deriv;
        }

        return WrapUnaryResult(val, deriv, arg, isDual, effectiveFloat64, span);
    }

    private static CalcValue EvalTemperature(
        CalcValue arg,
        string targetName,
        string fnName,
        bool isDual,
        bool effectiveFloat64,
        SourceSpan span,
        UnitRegistry registry)
    {
        if (arg.Unit is not { } source || !IsAbsoluteTemperature(source))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{fnName}' expects an absolute temperature (degC, degF, or K)",
                hint: "attach a temperature unit, e.g. toK(20 degC)");
        }

        var target = registry.Resolve(targetName)!.Value;
        var targetUnit = target with { DisplayName = targetName };

        if (effectiveFloat64)
        {
            var scale = (double)source.Scale / (double)target.Scale;
            if (isDual)
            {
                var (v, d) = AsFloat64Dual(arg);
                var kelvin = v * (double)source.Scale + (double)source.Offset;
                var converted = (kelvin - (double)target.Offset) / (double)target.Scale;
                return CreateFloat64Dual(converted, d * scale, span) with { Unit = targetUnit };
            }

            var (uv, ue) = AsFloat64Uncertain(arg);
            var uKelvin = uv * (double)source.Scale + (double)source.Offset;
            var uConverted = (uKelvin - (double)target.Offset) / (double)target.Scale;
            return CreateFloat64Uncertain(uConverted, ue * Math.Abs(scale), span) with { Unit = targetUnit };
        }

        try
        {
            var scale = source.Scale / target.Scale;
            if (isDual)
            {
                var (v, d) = AsDecimalDual(arg);
                var kelvin = v * source.Scale + source.Offset;
                var converted = (kelvin - target.Offset) / target.Scale;
                var deriv = d * scale;
                converted = RoundToSigDigits(converted, 24);
                deriv = RoundToSigDigits(deriv, 24);
                return new DualValue(converted, deriv) { Unit = targetUnit };
            }

            var (uv, ue) = AsDecimalUncertain(arg);
            var uKelvin = uv * source.Scale + source.Offset;
            var uConverted = (uKelvin - target.Offset) / target.Scale;
            var uErr = ue * Math.Abs(scale);
            uConverted = RoundToSigDigits(uConverted, 24);
            uErr = RoundToSigDigits(uErr, 24);
            return new UncertainValue(uConverted, uErr, IsFloat: true) { Unit = targetUnit };
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    private static CalcValue EvalSign(CalcValue arg, bool effectiveFloat64, SourceSpan span)
    {
        var v = PrimalAsDouble(arg, effectiveFloat64);
        return new IntegerValue(Math.Sign(v));
    }

    private static CalcValue EvalPiecewiseConst(
        CalcValue arg,
        Func<decimal, decimal> decOp,
        Func<double, double> dblOp,
        bool effectiveFloat64,
        SourceSpan span)
    {
        if (effectiveFloat64)
        {
            var (v, _) = AsFloat64Dual(arg);
            return CreateFloat64Dual(dblOp(v), 0d, span) with { Unit = arg.Unit };
        }

        var (vm, _) = AsDecimalDual(arg);
        return new DualValue(decOp(vm), 0m) { Unit = arg.Unit };
    }

    private static CalcValue EvalFractDual(CalcValue arg, bool effectiveFloat64, SourceSpan span)
    {
        if (effectiveFloat64)
        {
            var (v, d) = AsFloat64Dual(arg);
            return CreateFloat64Dual(v - Math.Truncate(v), d, span) with { Unit = arg.Unit };
        }

        var (vm, dm) = AsDecimalDual(arg);
        return new DualValue(vm - Math.Truncate(vm), dm) { Unit = arg.Unit };
    }

    private static CalcValue EvalAtan2(
        ImmutableArray<CalcValue> args, AngleMode angle, bool strict, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (args.Length != 2)
        {
            throw new CalcError(ErrorKind.Arity, span, $"'atan2' requires 2 arguments, got {args.Length}", hint: ErrorHints.Arity);
        }

        var (_, xFactor) = UnitArithmetic.CombineAdditive(args[0].Unit, args[1].Unit, isAdd: true, span);
        if (strict && args[0].Unit is { } u && !IsPureAngle(u))
        {
            throw new CalcError(ErrorKind.UnitMismatch, span, "'atan2' requires dimensionless or angle arguments in strict mode");
        }

        var k = AngleToRadScale(angle);
        var y = PrimalAsDouble(args[0], effectiveFloat64);
        var x = PrimalAsDouble(args[1], effectiveFloat64) * (double)xFactor;
        var dy = TangentAsDouble(args[0], isDual, effectiveFloat64);
        var dx = TangentAsDouble(args[1], isDual, effectiveFloat64) * (double)xFactor;

        var r2 = x * x + y * y;
        if (r2 == 0d && (dx != 0d || dy != 0d))
        {
            throw new CalcError(ErrorKind.Domain, span, "derivative of atan2 is undefined at (0, 0)");
        }

        var val = Math.Atan2(y, x) / k;
        if (isDual)
        {
            var deriv = r2 == 0d ? 0d : (x * dy - y * dx) / (k * r2);
            return effectiveFloat64
                ? CreateFloat64Dual(val, deriv, span)
                : new DualValue(SafeDoubleToDecimal(val, span), SafeDoubleToDecimal(deriv, span));
        }

        var err = r2 == 0d ? 0d : double.Hypot(x * dy, y * dx) / (k * r2);
        return effectiveFloat64
            ? CreateFloat64Uncertain(val, err, span)
            : new UncertainValue(SafeDoubleToDecimal(val, span), SafeDoubleToDecimal(err, span), IsFloat: true);
    }

    private static CalcValue EvalHypot(
        ImmutableArray<CalcValue> args, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (args.Length != 2)
        {
            throw new CalcError(ErrorKind.Arity, span, $"'hypot' requires 2 arguments, got {args.Length}", hint: ErrorHints.Arity);
        }

        var (unit, yFactor) = UnitArithmetic.CombineAdditive(args[0].Unit, args[1].Unit, isAdd: true, span);
        if (effectiveFloat64)
        {
            var x = PrimalAsDouble(args[0], true);
            var y = PrimalAsDouble(args[1], true) * (double)yFactor;
            var dx = TangentAsDouble(args[0], isDual, true);
            var dy = TangentAsDouble(args[1], isDual, true) * (double)yFactor;
            var h = double.Hypot(x, y);
            if (h == 0d)
            {
                if (dx != 0d || dy != 0d)
                {
                    throw new CalcError(ErrorKind.Domain, span, "derivative of hypot is undefined at (0, 0)");
                }

                return (isDual ? (CalcValue)CreateFloat64Dual(0d, 0d, span) : CreateFloat64Uncertain(0d, 0d, span)) with { Unit = unit };
            }

            if (isDual)
            {
                return CreateFloat64Dual(h, (x * dx + y * dy) / h, span) with { Unit = unit };
            }

            return CreateFloat64Uncertain(h, double.Hypot(x / h * dx, y / h * dy), span) with { Unit = unit };
        }

        try
        {
            var x = isDual ? AsDecimalDual(args[0]).V : AsDecimalUncertain(args[0]).V;
            var y = (isDual ? AsDecimalDual(args[1]).V : AsDecimalUncertain(args[1]).V) * yFactor;
            var dx = isDual ? AsDecimalDual(args[0]).D : AsDecimalUncertain(args[0]).E;
            var dy = (isDual ? AsDecimalDual(args[1]).D : AsDecimalUncertain(args[1]).E) * Math.Abs(yFactor);
            if (isDual)
            {
                dy = AsDecimalDual(args[1]).D * yFactor;
            }

            var h = DecimalHypot(x, y, span);
            if (h == 0m)
            {
                if (dx != 0m || dy != 0m)
                {
                    throw new CalcError(ErrorKind.Domain, span, "derivative of hypot is undefined at (0, 0)");
                }

                return (isDual ? (CalcValue)new DualValue(0m, 0m) : new UncertainValue(0m, 0m, IsFloat: true)) with { Unit = unit };
            }

            if (isDual)
            {
                return new DualValue(h, (x * dx + y * dy) / h) { Unit = unit };
            }

            return new UncertainValue(h, DecimalHypot(x / h * dx, y / h * dy, span), IsFloat: true) { Unit = unit };
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    private static CalcValue EvalLogb(
        ImmutableArray<CalcValue> args, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (args.Length != 2)
        {
            throw new CalcError(ErrorKind.Arity, span, $"'logb' requires 2 arguments, got {args.Length}", hint: ErrorHints.Arity);
        }

        RequireDimensionless(args[0], "logb", span);
        RequireDimensionless(args[1], "logb", span);
        var b = PrimalAsDouble(args[0], effectiveFloat64);
        var x = PrimalAsDouble(args[1], effectiveFloat64);
        var db = TangentAsDouble(args[0], isDual, effectiveFloat64);
        var dx = TangentAsDouble(args[1], isDual, effectiveFloat64);

        if (b <= 0d || b == 1d)
        {
            throw new CalcError(ErrorKind.Domain, span, "logb requires a positive base other than 1");
        }

        if (x <= 0d)
        {
            throw new CalcError(ErrorKind.Domain, span, "logb requires a positive argument in real mode");
        }

        var lnb = Math.Log(b);
        var val = Math.Log(x) / lnb;
        var dfdx = 1d / (x * lnb);
        var dfdb = -val / (b * lnb);

        if (isDual)
        {
            var deriv = dfdx * dx + dfdb * db;
            return effectiveFloat64
                ? CreateFloat64Dual(val, deriv, span)
                : new DualValue(SafeDoubleToDecimal(val, span), SafeDoubleToDecimal(deriv, span));
        }

        var err = double.Hypot(dfdx * dx, dfdb * db);
        return effectiveFloat64
            ? CreateFloat64Uncertain(val, err, span)
            : new UncertainValue(SafeDoubleToDecimal(val, span), SafeDoubleToDecimal(err, span), IsFloat: true);
    }

    private static CalcValue EvalLerp(
        ImmutableArray<CalcValue> args, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (args.Length != 3)
        {
            throw new CalcError(ErrorKind.Arity, span, $"'lerp' requires 3 arguments, got {args.Length}", hint: ErrorHints.Arity);
        }

        RequireDimensionless(args[2], "lerp", span);
        var (unit, bFactor) = UnitArithmetic.CombineAdditive(args[0].Unit, args[1].Unit, isAdd: true, span);

        if (effectiveFloat64)
        {
            var a = PrimalAsDouble(args[0], true);
            var b = PrimalAsDouble(args[1], true) * (double)bFactor;
            var t = PrimalAsDouble(args[2], true);
            var da = TangentAsDouble(args[0], isDual, true);
            var db = TangentAsDouble(args[1], isDual, true) * (double)bFactor;
            var dt = TangentAsDouble(args[2], isDual, true);
            var val = (1d - t) * a + t * b;
            if (isDual)
            {
                return CreateFloat64Dual(val, (1d - t) * da + t * db + (b - a) * dt, span) with { Unit = unit };
            }

            var err = double.Hypot(double.Hypot((1d - t) * da, t * db), (b - a) * dt);
            return CreateFloat64Uncertain(val, err, span) with { Unit = unit };
        }

        try
        {
            var a = isDual ? AsDecimalDual(args[0]).V : AsDecimalUncertain(args[0]).V;
            var b = (isDual ? AsDecimalDual(args[1]).V : AsDecimalUncertain(args[1]).V) * bFactor;
            var t = isDual ? AsDecimalDual(args[2]).V : AsDecimalUncertain(args[2]).V;
            var da = isDual ? AsDecimalDual(args[0]).D : AsDecimalUncertain(args[0]).E;
            var db = isDual ? AsDecimalDual(args[1]).D * bFactor : AsDecimalUncertain(args[1]).E * Math.Abs(bFactor);
            var dt = isDual ? AsDecimalDual(args[2]).D : AsDecimalUncertain(args[2]).E;
            var val = (1m - t) * a + t * b;
            if (isDual)
            {
                return new DualValue(val, (1m - t) * da + t * db + (b - a) * dt) { Unit = unit };
            }

            var err = DecimalHypot(DecimalHypot((1m - t) * da, t * db, span), (b - a) * dt, span);
            return new UncertainValue(val, err, IsFloat: true) { Unit = unit };
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    private static CalcValue EvalClamp(
        ImmutableArray<CalcValue> args, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (args.Length != 3)
        {
            throw new CalcError(ErrorKind.Arity, span, $"'clamp' requires 3 arguments, got {args.Length}", hint: ErrorHints.Arity);
        }

        var (unit, loFactor) = UnitArithmetic.CombineAdditive(args[0].Unit, args[1].Unit, isAdd: true, span);
        var (_, hiFactor) = UnitArithmetic.CombineAdditive(args[0].Unit, args[2].Unit, isAdd: true, span);

        var x = PrimalAsDouble(args[0], effectiveFloat64);
        var lo = PrimalAsDouble(args[1], effectiveFloat64) * (double)loFactor;
        var hi = PrimalAsDouble(args[2], effectiveFloat64) * (double)hiFactor;
        if (lo > hi)
        {
            throw new CalcError(ErrorKind.Domain, span, "clamp requires lo <= hi");
        }

        if (x < lo)
        {
            return ScalePreservingKind(args[1], loFactor, effectiveFloat64, span) with { Unit = unit };
        }

        if (x > hi)
        {
            return ScalePreservingKind(args[2], hiFactor, effectiveFloat64, span) with { Unit = unit };
        }

        return args[0] with { Unit = unit };
    }

    private static CalcValue EvalVectorSum(
        CalcValue arg, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (arg is not VectorValue vec)
        {
            throw new CalcError(ErrorKind.Type, span, $"'sum' expects a vector, got a {TypeName.Of(arg)}");
        }

        if (vec.Length == 0)
        {
            return new IntegerValue(0) { Unit = vec.Unit };
        }

        CalcValue acc = isDual
            ? (effectiveFloat64 ? CreateFloat64Dual(0d, 0d, span) : new DualValue(0m, 0m))
            : (effectiveFloat64 ? CreateFloat64Uncertain(0d, 0d, span) : new UncertainValue(0m, 0m, IsFloat: true));

        for (var i = 0; i < vec.Length; i++)
        {
            var elem = vec.ElementAt(i);
            acc = isDual
                ? ApplyDualElementBinary(acc, elem, BinaryOperator.Add, span, effectiveFloat64)
                : ApplyUncertainElementBinary(acc, elem, BinaryOperator.Add, span, effectiveFloat64);
        }

        return acc with { Unit = vec.Unit };
    }

    private static CalcValue EvalVectorMean(
        CalcValue arg, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (arg is not VectorValue vec)
        {
            throw new CalcError(ErrorKind.Type, span, $"'mean' expects a vector, got a {TypeName.Of(arg)}");
        }

        if (vec.Length == 0)
        {
            throw new CalcError(ErrorKind.Domain, span, "mean of an empty vector is undefined");
        }

        var sum = EvalVectorSum(vec, isDual, effectiveFloat64, span);
        var count = new IntegerValue(vec.Length);
        return (isDual
            ? ApplyDualElementBinary(sum, count, BinaryOperator.Div, span, effectiveFloat64)
            : ApplyUncertainElementBinary(sum, count, BinaryOperator.Div, span, effectiveFloat64)) with
        {
            Unit = vec.Unit,
        };
    }

    private static CalcValue EvalVectorDot(
        ImmutableArray<CalcValue> args, bool isDual, bool effectiveFloat64, SourceSpan span, UnitRegistry registry)
    {
        if (args.Length != 2)
        {
            throw new CalcError(ErrorKind.Arity, span, $"'dot' requires 2 arguments, got {args.Length}", hint: ErrorHints.Arity);
        }

        if (args[0] is not VectorValue a || args[1] is not VectorValue b)
        {
            throw new CalcError(ErrorKind.Type, span, "'dot' expects two vectors");
        }

        if (a.Length != b.Length)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span, $"dot requires equal-length vectors, got {a.Length} and {b.Length}");
        }

        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(a.Unit, b.Unit, sign: +1, span, registry);
        CalcValue acc = isDual
            ? (effectiveFloat64 ? CreateFloat64Dual(0d, 0d, span) : new DualValue(0m, 0m))
            : (effectiveFloat64 ? CreateFloat64Uncertain(0d, 0d, span) : new UncertainValue(0m, 0m, IsFloat: true));

        for (var i = 0; i < a.Length; i++)
        {
            var prod = isDual
                ? ApplyDualElementBinary(a.ElementAt(i), b.ElementAt(i), BinaryOperator.Mul, span, effectiveFloat64)
                : ApplyUncertainElementBinary(a.ElementAt(i), b.ElementAt(i), BinaryOperator.Mul, span, effectiveFloat64);
            acc = isDual
                ? ApplyDualElementBinary(acc, prod, BinaryOperator.Add, span, effectiveFloat64)
                : ApplyUncertainElementBinary(acc, prod, BinaryOperator.Add, span, effectiveFloat64);
        }

        if (fixup != 1m)
        {
            acc = ScalePreservingKind(acc, fixup, effectiveFloat64, span);
        }

        return acc with { Unit = unit };
    }

    private static CalcValue EvalVectorNorm(
        CalcValue arg, bool isDual, bool effectiveFloat64, SourceSpan span)
    {
        if (arg is not VectorValue vec)
        {
            throw new CalcError(ErrorKind.Type, span, $"'norm' expects a vector, got a {TypeName.Of(arg)}");
        }

        CalcValue sumSq = isDual
            ? (effectiveFloat64 ? CreateFloat64Dual(0d, 0d, span) : new DualValue(0m, 0m))
            : (effectiveFloat64 ? CreateFloat64Uncertain(0d, 0d, span) : new UncertainValue(0m, 0m, IsFloat: true));

        for (var i = 0; i < vec.Length; i++)
        {
            var elem = vec.ElementAt(i);
            var sq = isDual
                ? ApplyDualElementBinary(elem, new IntegerValue(2), BinaryOperator.Pow, span, effectiveFloat64)
                : ApplyUncertainElementBinary(elem, new IntegerValue(2), BinaryOperator.Pow, span, effectiveFloat64);
            sumSq = isDual
                ? ApplyDualElementBinary(sumSq, sq, BinaryOperator.Add, span, effectiveFloat64)
                : ApplyUncertainElementBinary(sumSq, sq, BinaryOperator.Add, span, effectiveFloat64);
        }

        return EvalSqrt(sumSq, isDual, effectiveFloat64, span, new UnitRegistry()) with { Unit = vec.Unit };
    }

    // -------------------------------------------------------------------------
    // Conversion & formatting helpers
    // -------------------------------------------------------------------------

    internal static bool HasBinary64(CalcValue value) => value switch
    {
        ScalarValue { Binary64Value: not null } => true,
        DualValue { Binary64Value: not null } => true,
        UncertainValue { Binary64Value: not null } => true,
        VectorValue { IsPackedFloat64: true } => true,
        VectorValue v when !v.IsPackedNumeric => v.Elements.Any(HasBinary64),
        MatrixValue { IsPackedFloat64: true } => true,
        MatrixValue m when !m.IsPackedNumeric => m.Elements.Any(HasBinary64),
        _ => false,
    };

    internal static (decimal V, decimal D) AsDecimalDual(CalcValue value) => value switch
    {
        DualValue d => (d.Value, d.Deriv),
        IntegerValue i => (i.Value, 0m),
        ScalarValue s => (s.Value, 0m),
        _ => throw new InvalidOperationException($"unexpected dual operand {value.GetType().Name}"),
    };

    internal static (double V, double D) AsFloat64Dual(CalcValue value) => value switch
    {
        DualValue { Binary64Value: { } bv, Binary64Deriv: { } bd } => (bv, bd),
        DualValue d => ((double)d.Value, (double)d.Deriv),
        IntegerValue i => (i.Value, 0d),
        ScalarValue { Binary64Value: { } b } => (b, 0d),
        ScalarValue s => ((double)s.Value, 0d),
        _ => throw new InvalidOperationException($"unexpected dual operand {value.GetType().Name}"),
    };

    internal static (decimal V, decimal E) AsDecimalUncertain(CalcValue value) => value switch
    {
        UncertainValue u => (u.Value, u.Error),
        IntegerValue i => (i.Value, 0m),
        ScalarValue s => (s.Value, 0m),
        _ => throw new InvalidOperationException($"unexpected uncertain operand {value.GetType().Name}"),
    };

    internal static (double V, double E) AsFloat64Uncertain(CalcValue value) => value switch
    {
        UncertainValue { Binary64Value: { } bv, Binary64Error: { } be } => (bv, be),
        UncertainValue u => ((double)u.Value, (double)u.Error),
        IntegerValue i => (i.Value, 0d),
        ScalarValue { Binary64Value: { } b } => (b, 0d),
        ScalarValue s => ((double)s.Value, 0d),
        _ => throw new InvalidOperationException($"unexpected uncertain operand {value.GetType().Name}"),
    };

    internal static DualValue CreateFloat64Dual(double v, double d, SourceSpan span)
    {
        if (!double.IsFinite(v) || !double.IsFinite(d))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "result exceeds representable range",
                hint: "the float64 engine rejects Infinity/NaN; reduce the input magnitude");
        }

        return new DualValue(TryShadowDecimal(v), TryShadowDecimal(d), v, d);
    }

    internal static UncertainValue CreateFloat64Uncertain(double v, double e, SourceSpan span)
    {
        if (!double.IsFinite(v) || !double.IsFinite(e))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "result exceeds representable range",
                hint: "the float64 engine rejects Infinity/NaN; reduce the input magnitude");
        }

        return new UncertainValue(TryShadowDecimal(v), TryShadowDecimal(e), IsFloat: true, v, e);
    }

    private static CalcValue ScalePreservingKind(
        CalcValue value, decimal factor, bool effectiveFloat64, SourceSpan span)
    {
        if (factor == 1m)
        {
            return value;
        }

        return value switch
        {
            DualValue d when effectiveFloat64 || d.Binary64Value is not null =>
                CreateFloat64Dual(
                    AsFloat64Dual(d).V * (double)factor,
                    AsFloat64Dual(d).D * (double)factor,
                    span),
            DualValue d => new DualValue(d.Value * factor, d.Deriv * factor),
            UncertainValue u when effectiveFloat64 || u.Binary64Value is not null =>
                CreateFloat64Uncertain(
                    AsFloat64Uncertain(u).V * (double)factor,
                    AsFloat64Uncertain(u).E * Math.Abs((double)factor),
                    span),
            UncertainValue u => new UncertainValue(u.Value * factor, u.Error * Math.Abs(factor), u.IsFloat),
            ScalarValue { Binary64Value: { } b } s => new ScalarValue(TryShadowDecimal(b * (double)factor), s.IsFloat, b * (double)factor),
            _ => new ScalarValue(ToDecimal(value) * factor, IsFloat: value is ScalarValue { IsFloat: true }),
        };
    }

    private static bool IsZeroDeriv(CalcValue value, bool effectiveFloat64) => value switch
    {
        DualValue { Binary64Deriv: { } bd } when effectiveFloat64 => bd == 0d,
        DualValue d => d.Deriv == 0m,
        _ => true,
    };

    private static bool IsZeroError(CalcValue value, bool effectiveFloat64) => value switch
    {
        UncertainValue { Binary64Error: { } be } when effectiveFloat64 => be == 0d,
        UncertainValue u => u.Error == 0m,
        _ => true,
    };

    private static double PrimalAsDouble(CalcValue value, bool effectiveFloat64) => value switch
    {
        DualValue { Binary64Value: { } bv } when effectiveFloat64 => bv,
        DualValue d => (double)d.Value,
        UncertainValue { Binary64Value: { } bv } when effectiveFloat64 => bv,
        UncertainValue u => (double)u.Value,
        ScalarValue { Binary64Value: { } b } => b,
        ScalarValue s => (double)s.Value,
        IntegerValue i => i.Value,
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };

    private static double TangentAsDouble(CalcValue value, bool isDual, bool effectiveFloat64) =>
        isDual ? AsFloat64Dual(value).D : AsFloat64Uncertain(value).E;

    private static decimal ToDecimal(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };

    private static double ToDouble(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue { Binary64Value: { } b } => b,
        ScalarValue s => (double)s.Value,
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };

    private static decimal TryShadowDecimal(double value)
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

    internal static decimal SafeDoubleToDecimal(double value, SourceSpan span)
    {
        if (!double.IsFinite(value))
        {
            throw OverflowError(span);
        }

        try
        {
            return (decimal)value;
        }
        catch (OverflowException)
        {
            throw OverflowError(span);
        }
    }

    private static double AngleToRadScale(AngleMode mode) => mode switch
    {
        AngleMode.Degrees => DegToRad,
        AngleMode.Gradians => GradToRad,
        _ => 1d,
    };

    private static bool IsPureAngle(in UnitDimension d) =>
        d.Angle == 1 && d.Length == 0 && d.Mass == 0 && d.Time == 0 &&
        d.Current == 0 && d.Temperature == 0 && d.Amount == 0 && d.Luminosity == 0 && d.Data == 0;

    private static bool IsAbsoluteTemperature(in UnitDimension d) =>
        d.Temperature == 1 && d.Length == 0 && d.Mass == 0 && d.Time == 0 &&
        d.Current == 0 && d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0 &&
        (d.Offset != 0m || d.DisplayName is "K");

    private static void RequireDimensionless(CalcValue arg, string fnName, SourceSpan span)
    {
        if (arg.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{fnName}' requires a dimensionless argument, got {UnitNaming.CategoryName(arg.Unit.Value)}");
        }
    }

    private static decimal SnapTempResidual(decimal value, decimal referenceScale)
    {
        var tolerance = 1e-24m * Math.Max(1m, referenceScale);
        if (Math.Abs(value) <= tolerance)
        {
            return 0m;
        }

        if (value >= decimal.MinValue / 2m && value <= decimal.MaxValue / 2m)
        {
            var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
            if (Math.Abs(value - rounded) <= tolerance)
            {
                return rounded;
            }
        }

        return value;
    }

    private static decimal RoundToSigDigits(decimal value, int sigDigits)
    {
        if (value == 0m)
        {
            return 0m;
        }

        var magnitude = (int)Math.Floor(Math.Log10((double)Math.Abs(value)));
        var decimalPlaces = Math.Clamp(sigDigits - 1 - magnitude, 0, 28);
        return Math.Round(value, decimalPlaces, MidpointRounding.ToEven);
    }

    private static CalcError OverflowError(SourceSpan span) =>
        new(ErrorKind.Overflow, span, "result exceeds representable range");

    private static CalcError DivisionByZeroError(SourceSpan span) =>
        new(ErrorKind.DivisionByZero, span, "division by zero", hint: "check that the divisor is non-zero");
}
