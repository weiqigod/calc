namespace Calc.Core.Evaluation;

/// <summary>The angle interpretation mode for trigonometric functions.</summary>
public enum AngleMode
{
    /// <summary>Angles are in radians (the default).</summary>
    Radians,

    /// <summary>Angles are in degrees (360° = full circle).</summary>
    Degrees,

    /// <summary>Angles are in gradians (400 grad = full circle).</summary>
    Gradians,
}
