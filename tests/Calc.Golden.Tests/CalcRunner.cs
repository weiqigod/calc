using Calc.Core;
using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

/// <summary>
/// The seam <see cref="SpecGoldenTests"/> calls: evaluates a golden example
/// through the same pipeline the CLI uses, so the corpus locks real output.
/// </summary>
public static class CalcRunner
{
    /// <summary>Evaluates an expression and returns its formatted result.</summary>
    /// <param name="input">The expression source.</param>
    /// <returns>The formatted result, exactly as the CLI prints it.</returns>
    public static string Evaluate(string input) => Interpreter.Run(input);

    /// <summary>
    /// Evaluates an expression and returns its JSON envelope (the CLI's <c>--format json</c> path).
    /// Used by <see cref="JsonOutputGoldenTests"/> to lock the spec §10 JSON vector/matrix shapes.
    /// </summary>
    /// <param name="input">The expression source.</param>
    /// <returns>The spec §10 JSON envelope string.</returns>
    public static string EvaluateJson(string input) =>
        JsonOutputFormatter.Format(Interpreter.TryRunJson(input));

    /// <summary>
    /// Evaluates a multi-statement program in <c>--continue</c> JSON mode and returns the
    /// spec §10 envelope with the multi-error <c>errors</c> array. Locks the batch
    /// error-handling example (spec §10).
    /// </summary>
    /// <param name="input">The multi-statement source.</param>
    /// <returns>The spec §10 JSON envelope string with all results and all errors.</returns>
    public static string EvaluateJsonContinue(string input) =>
        JsonOutputFormatter.Format(new Session().EvaluateJsonContinue(input));

    /// <summary>
    /// Evaluates an expression in text mode with the specified precision and notation mode.
    /// Used by <see cref="NotationGoldenTests"/> to lock the spec §10 notation-mode table values.
    /// </summary>
    /// <param name="input">The expression source.</param>
    /// <param name="precision">Number of significant digits.</param>
    /// <param name="mode">The notation mode to apply.</param>
    /// <returns>The formatted result string.</returns>
    public static string EvaluateText(string input, int precision, NotationMode mode) =>
        new Session().Evaluate(input, precision, mode).Output;

    /// <summary>
    /// Evaluates an expression with a custom <see cref="CalcSettings"/> snapshot applied to
    /// a fresh session. Used by <see cref="AngleBaseGoldenTests"/> to lock angle-mode trig
    /// and integer-base display output.
    /// </summary>
    /// <param name="input">The expression source.</param>
    /// <param name="settings">The session settings to apply before evaluation.</param>
    /// <returns>The formatted result string.</returns>
    public static string EvaluateWithSettings(string input, CalcSettings settings)
    {
        var s = new Session();
        s.ApplySettings(settings);   // seeds all settings including Notation (P5-009)
        return s.Evaluate(input).Output;
    }

    /// <summary>
    /// Evaluates an expression with a custom <see cref="CalcSettings"/> snapshot and returns
    /// the full <see cref="SessionResult"/> (including <see cref="SessionResult.Error"/> and
    /// <see cref="SessionResult.SafeWarnings"/>). Used by <see cref="StrictComplexGoldenTests"/>
    /// to assert domain errors and warnings for <c>--complex off</c>/<c>--strict</c>.
    /// </summary>
    /// <param name="input">The expression source.</param>
    /// <param name="settings">The session settings to apply before evaluation.</param>
    /// <returns>The <see cref="SessionResult"/> from the evaluation.</returns>
    public static SessionResult EvaluateResultWithSettings(string input, CalcSettings settings)
    {
        var s = new Session();
        s.ApplySettings(settings);
        return s.Evaluate(input);
    }
}
