namespace Calc.Core.Evaluation;

/// <summary>
/// Immutable snapshot of session-level evaluation settings. Records are <c>init</c>-only;
/// use <c>with</c> expressions to create modified copies.
/// </summary>
public sealed record CalcSettings
{
    /// <summary>Significant digits for decimal display (default 12).</summary>
    public int Precision { get; init; } = ValueFormatter.DefaultPrecision;

    /// <summary>Angle interpretation for trig functions (default radians).</summary>
    public AngleMode AngleMode { get; init; } = AngleMode.Radians;

    /// <summary>Display radix for integer scalars (2, 8, 10, or 16; default 10).</summary>
    public int IntegerBase { get; init; } = 10;

    /// <summary>Placeholder for complex-mode toggle (P5-007). Default <see langword="true"/>.</summary>
    public bool Complex { get; init; } = true;

    /// <summary>Placeholder for strict-mode toggle (P5-007). Default <see langword="false"/>.</summary>
    public bool Strict { get; init; }

    /// <summary>The default settings: radians, precision 12, base 10.</summary>
    public static CalcSettings Default { get; } = new();

    /// <summary>
    /// The short angle-mode label used in the REPL prompt and acknowledgement messages.
    /// </summary>
    public string AngleLabel => AngleMode switch
    {
        AngleMode.Radians  => "rad",
        AngleMode.Degrees  => "deg",
        AngleMode.Gradians => "grad",
        // Defensive: the switch is exhaustive for the defined enum values.
        _ => "rad",
    };
}
