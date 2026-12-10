using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Functions;

/// <summary>
/// Deterministic PRNG and Monte Carlo sampling built-ins (<c>randSeed</c>, <c>rand</c>,
/// <c>randUniform</c>, <c>randNorm</c>), backed by <see cref="PrngState"/> (Xoshiro256**).
/// Pure in <c>Calc.Core</c>: state flows explicitly via <c>ref PrngState</c>.
/// </summary>
internal static class RandomFunctions
{
    private const int MaxSamples = 1_000_000;

    /// <summary>Returns <see langword="true"/> when <paramref name="name"/> is a PRNG built-in.</summary>
    public static bool IsRandomBuiltin(string name) =>
        name is "randSeed" or "rand" or "randUniform" or "randNorm";

    /// <summary>Dispatches a PRNG built-in, advancing <paramref name="rng"/> in place.</summary>
    public static CalcValue Apply(
        string name,
        ImmutableArray<CalcValue> args,
        SourceSpan span,
        ref PrngState rng,
        bool useFloat64) => name switch
        {
            "randSeed" => RandSeed(args, span, ref rng),
            "rand" => Rand(args, span, ref rng, useFloat64),
            "randUniform" => RandUniform(args, span, ref rng, useFloat64),
            "randNorm" => RandNorm(args, span, ref rng, useFloat64),
            _ => throw new InvalidOperationException($"'{name}' is not a PRNG built-in"),
        };

    private static CalcValue RandSeed(ImmutableArray<CalcValue> args, SourceSpan span, ref PrngState rng)
    {
        if (args.Length != 1)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'randSeed' requires 1 argument, got {args.Length}",
                hint: ErrorHints.Arity);
        }

        var seed = RequireExactInteger(args[0], "randSeed", "seed", span);
        rng = PrngState.FromSeed(seed);
        return new IntegerValue(seed);
    }

    private static CalcValue Rand(
        ImmutableArray<CalcValue> args, SourceSpan span, ref PrngState rng, bool useFloat64)
    {
        if (args.Length != 1)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'rand' requires 1 argument, got {args.Length}",
                hint: ErrorHints.Arity);
        }

        var n = RequireSampleCount(args[0], "rand", span);
        if (n == 0)
        {
            return new VectorValue(ImmutableArray<CalcValue>.Empty);
        }

        if (useFloat64)
        {
            var data = new double[n];
            for (var i = 0; i < n; i++)
            {
                data[i] = rng.NextUnitDouble(out rng);
            }

            return VectorValue.WrapFloat64s(data, isFloat: true);
        }

        var dec = new decimal[n];
        for (var i = 0; i < n; i++)
        {
            dec[i] = (decimal)rng.NextUnitDouble(out rng);
        }

        return VectorValue.FromDecimals(ImmutableCollectionsMarshal.AsImmutableArray(dec), isFloat: true);
    }

    private static CalcValue RandUniform(
        ImmutableArray<CalcValue> args, SourceSpan span, ref PrngState rng, bool useFloat64)
    {
        if (args.Length != 3)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'randUniform' requires 3 arguments, got {args.Length}",
                hint: ErrorHints.Arity);
        }

        var n = RequireSampleCount(args[0], "randUniform", span);
        var (a, b, unit, hasBinary64) = ReconcilePair("randUniform", args[1], args[2], span);
        if (a > b)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "randUniform requires lower bound a <= upper bound b",
                hint: "swap the bounds so a <= b");
        }

        if (n == 0)
        {
            return new VectorValue(ImmutableArray<CalcValue>.Empty) { Unit = unit };
        }

        var width = b - a;
        if (useFloat64 || hasBinary64)
        {
            var data = new double[n];
            for (var i = 0; i < n; i++)
            {
                var u = rng.NextUnitDouble(out rng);
                data[i] = a + u * width;
            }

            return VectorValue.WrapFloat64s(data, isFloat: true) with { Unit = unit };
        }

        var decA = ToDecimalNumeric(args[1], "randUniform", span);
        var rightScale = unit is not null && args[2].Unit is { } ru && unit.Value.Scale != ru.Scale
            ? ru.Scale / unit.Value.Scale
            : 1m;
        var decB = ToDecimalNumeric(args[2], "randUniform", span) * rightScale;
        var decWidth = decB - decA;

        var dec = new decimal[n];
        for (var i = 0; i < n; i++)
        {
            var u = (decimal)rng.NextUnitDouble(out rng);
            dec[i] = decA + u * decWidth;
        }

        return VectorValue.FromDecimals(ImmutableCollectionsMarshal.AsImmutableArray(dec), isFloat: true) with
        {
            Unit = unit,
        };
    }

    private static CalcValue RandNorm(
        ImmutableArray<CalcValue> args, SourceSpan span, ref PrngState rng, bool useFloat64)
    {
        if (args.Length != 3)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'randNorm' requires 3 arguments, got {args.Length}",
                hint: ErrorHints.Arity);
        }

        var n = RequireSampleCount(args[0], "randNorm", span);
        var (mu, sigma, unit, hasBinary64) = ReconcilePair("randNorm", args[1], args[2], span);
        if (sigma <= 0.0)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "randNorm requires sigma > 0",
                hint: "pass a strictly positive standard deviation");
        }

        if (n == 0)
        {
            return new VectorValue(ImmutableArray<CalcValue>.Empty) { Unit = unit };
        }

        var samples = new double[n];
        var i = 0;
        while (i < n)
        {
            // Box-Muller transform: u1 in (0, 1], u2 in [0, 1).
            double u1;
            do
            {
                u1 = rng.NextUnitDouble(out rng);
            }
            while (u1 == 0.0);

            var u2 = rng.NextUnitDouble(out rng);
            var r = Math.Sqrt(-2.0 * Math.Log(u1));
            var theta = 2.0 * Math.PI * u2;
            samples[i++] = mu + sigma * (r * Math.Cos(theta));
            if (i < n)
            {
                samples[i++] = mu + sigma * (r * Math.Sin(theta));
            }
        }

        if (useFloat64 || hasBinary64)
        {
            return VectorValue.WrapFloat64s(samples, isFloat: true) with { Unit = unit };
        }

        var dec = new decimal[n];
        for (var j = 0; j < n; j++)
        {
            try
            {
                dec[j] = (decimal)samples[j];
            }
            catch (OverflowException)
            {
                throw new CalcError(
                    ErrorKind.Overflow, span,
                    "result exceeds representable range",
                    hint: "use --float64 or reduce mu/sigma magnitude");
            }
        }

        return VectorValue.FromDecimals(ImmutableCollectionsMarshal.AsImmutableArray(dec), isFloat: true) with
        {
            Unit = unit,
        };
    }

    private static (double First, double Second, UnitDimension? Unit, bool HasBinary64) ReconcilePair(
        string fnName, CalcValue first, CalcValue second, SourceSpan span)
    {
        var a = ToDoubleNumeric(first, fnName, span);
        var b = ToDoubleNumeric(second, fnName, span);

        if (first.Unit is { Offset: not 0m } || second.Unit is { Offset: not 0m })
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"{fnName} is not defined on offset temperature scales",
                hint: "convert to kelvin (toK) or use a temperature difference (deltaC/deltaF)");
        }

        var (unit, rightScale) = UnitArithmetic.CombineAdditive(first.Unit, second.Unit, isAdd: true, span);
        var scaledB = b * (double)rightScale;
        var hasBinary64 = first is ScalarValue { Binary64Value: not null }
            || second is ScalarValue { Binary64Value: not null };
        return (a, scaledB, unit, hasBinary64);
    }

    private static long RequireExactInteger(CalcValue arg, string fnName, string paramName, SourceSpan span)
    {
        if (arg.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"{fnName} {paramName} must be dimensionless",
                hint: $"pass a dimensionless integer for {paramName}");
        }

        return arg switch
        {
            IntegerValue i => i.Value,
            ScalarValue { Binary64Value: { } d } when d == Math.Truncate(d) && d >= long.MinValue && d <= long.MaxValue =>
                (long)d,
            ScalarValue s when s.Binary64Value is null && s.Value == decimal.Truncate(s.Value)
                               && s.Value >= long.MinValue && s.Value <= long.MaxValue =>
                (long)s.Value,
            ScalarValue => throw new CalcError(
                ErrorKind.Domain, span,
                $"{fnName} {paramName} must be an integer",
                hint: $"pass a whole number for {paramName}"),
            _ => throw new CalcError(
                ErrorKind.Type, span,
                $"{fnName} {paramName} must be an integer, not a {TypeName.Of(arg)}",
                hint: $"pass an integer value for {paramName}"),
        };
    }

    private static int RequireSampleCount(CalcValue arg, string fnName, SourceSpan span)
    {
        var count = RequireExactInteger(arg, fnName, "count", span);
        if (count < 0)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                $"{fnName} count must be non-negative, got {count}",
                hint: "pass a count >= 0");
        }

        if (count > MaxSamples)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                $"{fnName} count {count} exceeds maximum collection size of {MaxSamples}",
                hint: $"request at most {MaxSamples} samples");
        }

        return (int)count;
    }

    private static double ToDoubleNumeric(CalcValue arg, string fnName, SourceSpan span) => arg switch
    {
        IntegerValue i => i.Value,
        ScalarValue { Binary64Value: { } d } => d,
        ScalarValue s => (double)s.Value,
        NaNValue => throw new CalcError(
            ErrorKind.Domain, span,
            $"{fnName} parameters cannot be NaN",
            hint: "pass finite real numbers"),
        _ => throw new CalcError(
            ErrorKind.Type, span,
            $"{fnName} expects numeric parameters, not a {TypeName.Of(arg)}",
            hint: "pass real numbers (with optional compatible units)"),
    };

    private static decimal ToDecimalNumeric(CalcValue arg, string fnName, SourceSpan span) => arg switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        _ => throw new CalcError(
            ErrorKind.Type, span,
            $"{fnName} expects numeric parameters, not a {TypeName.Of(arg)}",
            hint: "pass real numbers"),
    };
}
