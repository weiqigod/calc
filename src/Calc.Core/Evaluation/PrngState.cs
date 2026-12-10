using System.Numerics;

namespace Calc.Core.Evaluation;

/// <summary>
/// Immutable 256-bit state for the deterministic <b>Xoshiro256**</b> PRNG, seeded via
/// SplitMix64. Stored on <see cref="Environment"/> so every session evaluation,
/// <c>:undo</c> snapshot, and atomic error rollback automatically preserves or reverts
/// PRNG state with zero shared mutable globals.
/// </summary>
/// <param name="S0">State word 0.</param>
/// <param name="S1">State word 1.</param>
/// <param name="S2">State word 2.</param>
/// <param name="S3">State word 3.</param>
public readonly record struct PrngState(ulong S0, ulong S1, ulong S2, ulong S3)
{
    /// <summary>
    /// Documented deterministic default seed (<c>0x43414C435F524E47</c>, ASCII <c>"CALC_RNG"</c>)
    /// so scripts without an explicit <c>randSeed</c> remain 100% reproducible.
    /// </summary>
    public static readonly PrngState Default = FromSeed(0x43414C435F524E47UL);

    /// <summary>
    /// Initializes a 256-bit Xoshiro256** state from a 64-bit integer seed using SplitMix64.
    /// </summary>
    /// <param name="seed">The 64-bit seed value.</param>
    /// <returns>The initialized PRNG state.</returns>
    public static PrngState FromSeed(long seed) => FromSeed(unchecked((ulong)seed));

    /// <summary>
    /// Initializes a 256-bit Xoshiro256** state from an unsigned 64-bit seed using SplitMix64.
    /// </summary>
    /// <param name="seed">The 64-bit unsigned seed value.</param>
    /// <returns>The initialized PRNG state.</returns>
    public static PrngState FromSeed(ulong seed)
    {
        var state = seed;
        var s0 = SplitMix64(ref state);
        var s1 = SplitMix64(ref state);
        var s2 = SplitMix64(ref state);
        var s3 = SplitMix64(ref state);
        return new PrngState(s0, s1, s2, s3);
    }

    /// <summary>
    /// Advances the Xoshiro256** generator by one step, returning a uniform 64-bit
    /// unsigned integer and outputting the next immutable state.
    /// </summary>
    /// <param name="next">The successor PRNG state.</param>
    /// <returns>A pseudorandom 64-bit unsigned integer.</returns>
    public ulong NextUInt64(out PrngState next)
    {
        var result = BitOperations.RotateLeft(S1 * 5UL, 7) * 9UL;
        var t = S1 << 17;

        var s0 = S0;
        var s1 = S1;
        var s2 = S2 ^ s0;
        var s3 = S3 ^ s1;
        s1 ^= s2;
        s0 ^= s3;
        s2 ^= t;
        s3 = BitOperations.RotateLeft(s3, 45);

        next = new PrngState(s0, s1, s2, s3);
        return result;
    }

    /// <summary>
    /// Returns a uniform IEEE-754 binary64 value in the half-open interval <c>[0, 1)</c>
    /// using the top 53 bits of <see cref="NextUInt64"/>.
    /// </summary>
    /// <param name="next">The successor PRNG state.</param>
    /// <returns>A uniform double in <c>[0, 1)</c>.</returns>
    public double NextUnitDouble(out PrngState next) =>
        (NextUInt64(out next) >> 11) * (1.0 / (1UL << 53));

    private static ulong SplitMix64(ref ulong x)
    {
        var z = x += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
