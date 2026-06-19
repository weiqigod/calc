namespace Calc.IO;

using Calc.Core.Errors;
using Calc.Core.Evaluation;

/// <summary>The outcome of loading config.toml: an overlay of config-supplied values
/// (null = key absent or rejected → caller keeps its flag value or built-in default)
/// plus best-effort <c>Warning[config]</c> messages. Never carries a fatal error.</summary>
public sealed record ConfigResult(
    int? Precision,
    NotationMode? Notation,
    AngleMode? AngleMode,
    int? HistorySize,
    IReadOnlyList<CalcWarning> Warnings)
{
    /// <summary>No config present / nothing to overlay, no warnings.</summary>
    public static ConfigResult Empty { get; } =
        new(null, null, null, null, Array.Empty<CalcWarning>());
}
