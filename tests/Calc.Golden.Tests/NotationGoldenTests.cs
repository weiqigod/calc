using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

/// <summary>
/// Golden tests locking the spec §10 notation-mode table values.
/// The spec §10 table is a Markdown table (not a ```calc fence) so these values
/// cannot be auto-extracted by gen-golden.py — they are hand-written here and
/// verified against the spec table rendered at precision 6 (the config-file
/// example precision). See also the integration tests in
/// <c>Calc.Integration.Tests/CliTests.cs</c> (<c>Cli_Notation_*</c>).
/// </summary>
public class NotationGoldenTests
{
    [Theory] // spec §10, auto column, precision 6
    [InlineData("1234567890", "1.23457e9")]
    [InlineData("42", "42")]
    public void AutoInteger_MatchesSpecTable(string input, string expected)
        => Assert.Equal(expected, CalcRunner.EvaluateText(input, 6, NotationMode.Auto));

    [Theory] // spec §10, scientific column, precision 6
    [InlineData("0.00123", "1.23e-3")]
    [InlineData("12345.6", "1.23456e4")]
    [InlineData("1234567890", "1.23457e9")]
    public void Scientific_MatchesSpecTable(string input, string expected)
        => Assert.Equal(expected, CalcRunner.EvaluateText(input, 6, NotationMode.Scientific));

    [Theory] // spec §10, engineering column, precision 6
    [InlineData("0.00123", "1.23e-3")]
    [InlineData("12345.6", "12.3456e3")]
    [InlineData("1234567890", "1.23457e9")]
    public void Engineering_MatchesSpecTable(string input, string expected)
        => Assert.Equal(expected, CalcRunner.EvaluateText(input, 6, NotationMode.Engineering));
}
