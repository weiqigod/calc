namespace Calc.Core.Evaluation;

/// <summary>Number-formatting notation mode (spec §10). Default is <see cref="Auto"/>.</summary>
public enum NotationMode
{
    /// <summary>Fixed for readable values; scientific when magnitude &gt; precision (spec §10 auto).</summary>
    Auto,

    /// <summary>Always one digit before the decimal point (e.g. <c>1.23456e4</c>).</summary>
    Scientific,

    /// <summary>Exponents in multiples of 3, matching SI prefixes (e.g. <c>12.3456e3</c>).</summary>
    Engineering,
}
