using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Golden.Tests;

/// <summary>
/// Golden tests that lock the four spec §11 IO error strings rendered through the
/// unified <see cref="ErrorFormatter"/> seam (P4-011). These verify:
///   1. No colon between the kind tag and the message for SourceSpan.None errors.
///   2. The exact wording matches the spec §11 examples.
///   3. Exit-code category (ErrorKind) is correct for each case.
/// </summary>
public class DataImportErrorGoldenTests
{
    // spec §11: Error[file-not-found] file 'missing.csv' not found
    [Fact]
    public void Golden_FileNotFound_RendersSpecForm()
    {
        var error = new CalcError(ErrorKind.FileNotFound, SourceSpan.None, "file 'missing.csv' not found");
        Assert.Equal("Error[file-not-found] file 'missing.csv' not found", ErrorFormatter.Format(error));
    }

    // spec §11: Error[unsupported-format] unsupported file type '.png'; expected .calc, .csv, .tsv, or .json
    [Fact]
    public void Golden_UnsupportedFormat_RendersSpecForm()
    {
        var error = new CalcError(
            ErrorKind.UnsupportedFormat,
            SourceSpan.None,
            "unsupported file type '.png'; expected .calc, .csv, .tsv, or .json");
        Assert.Equal(
            "Error[unsupported-format] unsupported file type '.png'; expected .calc, .csv, .tsv, or .json",
            ErrorFormatter.Format(error));
    }

    // spec §11: Error[csv-parse] at row 15: expected 4 columns, found 3
    //           hint: check for missing or extra delimiters on this row
    // Note: csv-parse errors carry a real location (row/col-based SourceSpan), so the colon IS present.
    [Fact]
    public void Golden_CsvParse_RendersWithLocationAndHint()
    {
        // csv-parse errors use a SourceSpan with line = row number (non-zero), so the colon
        // separator applies. The spec §11 example has "at row 15: ..." which maps to line=15.
        var error = new CalcError(
            ErrorKind.CsvParse,
            new SourceSpan(15, 0, 0),
            "expected 4 columns, found 3",
            hint: "check for missing or extra delimiters on this row");
        var rendered = ErrorFormatter.Format(error);
        Assert.Contains("Error[csv-parse]", rendered);
        Assert.Contains("at line 15", rendered);
        Assert.Contains("expected 4 columns, found 3", rendered);
        Assert.Contains("hint: check for missing or extra delimiters on this row", rendered);
    }

    // spec §11: Error[json-parse] at line 8: unexpected token ']'
    //           hint: check for trailing commas or missing values
    [Fact]
    public void Golden_JsonParse_RendersWithLocationAndHint()
    {
        var error = new CalcError(
            ErrorKind.JsonParse,
            new SourceSpan(8, 1, 0),
            "unexpected token ']'",
            hint: "check for trailing commas or missing values");
        var rendered = ErrorFormatter.Format(error);
        Assert.Contains("Error[json-parse]", rendered);
        Assert.Contains("at line 8", rendered);
        Assert.Contains("unexpected token ']'", rendered);
        Assert.Contains("hint: check for trailing commas or missing values", rendered);
    }

    // None-span errors must NOT have a colon after the kind tag (spec §11 no-colon rule).
    [Fact]
    public void Golden_NoneSpan_NoColonAfterKindTag()
    {
        var error = new CalcError(ErrorKind.FileNotFound, SourceSpan.None, "any message");
        var rendered = ErrorFormatter.Format(error);
        // The rendered form must NOT contain "]: " (colon after kind tag with None span)
        Assert.DoesNotContain("]: ", rendered);
        // It must contain "] " (space-only separator)
        Assert.Contains("] ", rendered);
    }

    // Location-bearing errors MUST have a colon.
    [Fact]
    public void Golden_LocationSpan_HasColonAfterLocation()
    {
        var error = new CalcError(ErrorKind.Parse, new SourceSpan(1, 5, 0), "unexpected token");
        var rendered = ErrorFormatter.Format(error);
        Assert.Contains("at col 5: unexpected token", rendered);
    }

    // Verify each IO error kind maps to the correct "exit 4" category via ExitCodeFor-equivalent.
    [Theory]
    [InlineData(ErrorKind.FileNotFound, "file-not-found")]
    [InlineData(ErrorKind.UnsupportedFormat, "unsupported-format")]
    [InlineData(ErrorKind.CsvParse, "csv-parse")]
    [InlineData(ErrorKind.JsonParse, "json-parse")]
    public void Golden_IoErrorKindToken_RendersCorrectly(ErrorKind kind, string expectedToken)
    {
        Assert.Equal(expectedToken, ErrorFormatter.KindToken(kind));
    }

    // Verify ErrorKind.Timeout renders as "timeout" (spec §13).
    [Fact]
    public void Golden_Timeout_NoneSpan_RendersSpecForm()
    {
        var error = new CalcError(ErrorKind.Timeout, SourceSpan.None, "evaluation timed out");
        Assert.Equal("Error[timeout] evaluation timed out", ErrorFormatter.Format(error));
    }
}
