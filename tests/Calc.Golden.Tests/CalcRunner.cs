using Calc.Core;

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
}
