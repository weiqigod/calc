using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Core.Tests;

public class CalcErrorTests
{
    [Fact]
    public void WithCallSite_OnFrameless_AttachesFrame()
    {
        var e = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(2, 17, 1), "division by zero");
        var wrapped = e.WithCallSite(new CallFrame("f", 4));
        Assert.Equal(new CallFrame("f", 4), wrapped.CallSite);
        Assert.Equal(ErrorKind.DivisionByZero, wrapped.Kind);   // preserved
        Assert.Equal(2, wrapped.Span.Line);                      // preserved
    }

    [Fact]
    public void WithCallSite_WhenAlreadyFramed_KeepsInnermost()
    {
        var inner = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(2, 17, 1), "division by zero")
            .WithCallSite(new CallFrame("g", 3));
        var outer = inner.WithCallSite(new CallFrame("f", 9));
        Assert.Equal(new CallFrame("g", 3), outer.CallSite);     // innermost wins
    }
}

public class ErrorFormatterTests
{
    [Theory]
    [InlineData(ErrorKind.Parse, "parse")]
    [InlineData(ErrorKind.DivisionByZero, "division-by-zero")]
    [InlineData(ErrorKind.UnitMismatch, "unit-mismatch")]
    [InlineData(ErrorKind.Undefined, "undefined")]
    [InlineData(ErrorKind.ReservedWord, "reserved-word")]
    [InlineData(ErrorKind.Type, "type")]
    [InlineData(ErrorKind.Domain, "domain")]
    [InlineData(ErrorKind.Overflow, "overflow")]
    [InlineData(ErrorKind.Arity, "arity")]
    public void KindToken_MapsToKebab(ErrorKind kind, string token)
    {
        Assert.Equal(token, ErrorFormatter.KindToken(kind));
    }

    // P1-026: new error kinds for script loading
    [Theory]
    [InlineData(ErrorKind.FileNotFound, "file-not-found")]
    [InlineData(ErrorKind.UnsupportedFormat, "unsupported-format")]
    [InlineData(ErrorKind.CircularLoad, "circular-load")]
    public void KindToken_NewLoadKinds_RenderKebabCase(ErrorKind kind, string expected) =>
        Assert.Equal(expected, ErrorFormatter.KindToken(kind));

    // P2-010: new error kinds for custom unit definitions
    [Theory]
    [InlineData(ErrorKind.UnitRedefinition, "unit-redefinition")]
    [InlineData(ErrorKind.UnitInFunctionBody, "unit-in-function-body")]
    public void Format_NewUnitKinds_RenderKebabCase(ErrorKind kind, string expectedTag)
    {
        var error = new CalcError(kind, default, "msg");
        Assert.Contains($"Error[{expectedTag}]", ErrorFormatter.Format(error));
    }

    // P2-011: new error kind for withUnit applied to a value that already has a unit
    [Theory]
    [InlineData(ErrorKind.AlreadyHasUnit, "already-has-unit")]
    public void KindToken_AlreadyHasUnit_RendersKebabCase(ErrorKind kind, string expected) =>
        Assert.Equal(expected, ErrorFormatter.KindToken(kind));

    // P3-001: index-out-of-bounds error kind
    [Fact]
    public void KindToken_IndexOutOfBounds_IsKebabCase() =>
        Assert.Equal("index-out-of-bounds", ErrorFormatter.KindToken(ErrorKind.IndexOutOfBounds));

    // P3-005: dimension-mismatch error kind
    [Fact]
    public void KindToken_DimensionMismatch_RendersKebab() =>
        Assert.Equal("dimension-mismatch", ErrorFormatter.KindToken(ErrorKind.DimensionMismatch));

    // P3-006: singular-matrix error kind
    [Fact]
    public void KindToken_SingularMatrix_RendersKebab() =>
        Assert.Equal("singular-matrix", ErrorFormatter.KindToken(ErrorKind.SingularMatrix));

    // P3-008: lambda-not-value error kind
    [Fact]
    public void KindToken_LambdaNotValue_RendersKebabCase() =>
        Assert.Equal("lambda-not-value", ErrorFormatter.KindToken(ErrorKind.LambdaNotValue));

    // P3-014: empty-collection error kind
    [Fact]
    public void KindToken_EmptyCollection_IsKebabCased() =>
        Assert.Equal("empty-collection", ErrorFormatter.KindToken(ErrorKind.EmptyCollection));

    // P4-002: csv-parse error kind
    [Fact]
    public void KindToken_CsvParse_RendersKebab() =>
        Assert.Equal("csv-parse", ErrorFormatter.KindToken(ErrorKind.CsvParse));

    // P4-004: json-parse error kind
    [Fact]
    public void KindToken_JsonParse_RendersKebab() =>
        Assert.Equal("json-parse", ErrorFormatter.KindToken(ErrorKind.JsonParse));

    // P4-011: timeout error kind
    [Fact]
    public void KindToken_Timeout_RendersKebab() =>
        Assert.Equal("timeout", ErrorFormatter.KindToken(ErrorKind.Timeout));

    // P5-008: unsupported language version error kind
    [Fact]
    public void KindToken_Unsupported_RendersUnsupported() =>
        Assert.Equal("unsupported", ErrorFormatter.KindToken(ErrorKind.Unsupported));

    [Fact]
    public void KindToken_Undefined_RendersAsSingleWord()
    {
        Assert.Equal("undefined", ErrorFormatter.KindToken(ErrorKind.Undefined));
    }

    [Fact]
    public void Format_SingleLine_RendersErrorBracketKindAtCol()
    {
        var error = new CalcError(ErrorKind.Parse, new SourceSpan(1, 4, 0), "unexpected end of input");

        Assert.Equal("Error[parse] at col 4: unexpected end of input", ErrorFormatter.Format(error));
    }

    [Fact]
    public void Format_FileLine_IncludesLineNumber()
    {
        var error = new CalcError(ErrorKind.Parse, new SourceSpan(12, 8, 1), "unexpected token '+'");

        Assert.Equal("Error[parse] at line 12, col 8: unexpected token '+'", ErrorFormatter.Format(error));
    }

    [Fact]
    public void Format_NestedFileSpan_IncludesFileLineAndColumnWithoutOuterCaret()
    {
        var error = new CalcError(
            ErrorKind.Parse,
            new SourceSpan(2, 15, 1, "/scripts/constants.calc"),
            "unexpected end of input");

        Assert.Equal(
            "Error[parse] at /scripts/constants.calc:2:15: unexpected end of input",
            ErrorFormatter.Format(error, "load \"constants.calc\""));
    }

    [Fact]
    public void Format_WithHint_RendersHintOnSecondLine()
    {
        var error = new CalcError(
            ErrorKind.DivisionByZero,
            new SourceSpan(1, 3, 1),
            "division by zero",
            hint: "check that the divisor is non-zero");

        Assert.Equal(
            "Error[division-by-zero] at col 3: division by zero"
                + Environment.NewLine
                + "  hint: check that the divisor is non-zero",
            ErrorFormatter.Format(error));
    }

    [Fact]
    public void Format_NoLocation_OmitsColon()
    {
        // SourceSpan.None (Line == 0) is the "no specific location" sentinel;
        // file-level errors such as file-not-found use it.
        // Spec §11: no colon without a location — "Error[file-not-found] file 'x.calc' not found"
        var error = new CalcError(ErrorKind.FileNotFound, SourceSpan.None, "file 'x.calc' not found");
        Assert.Equal("Error[file-not-found] file 'x.calc' not found", ErrorFormatter.Format(error));
    }

    [Fact]
    public void Format_WithLocation_KeepsColon()
    {
        // Location present: keep the colon separator (spec §11)
        var error = new CalcError(ErrorKind.Parse, new SourceSpan(1, 4, 0), "unexpected token");
        Assert.Equal("Error[parse] at col 4: unexpected token", ErrorFormatter.Format(error));
    }

    // P1-020: call-frame rendering (spec §13)

    [Fact]
    public void Format_WithCallSite_RendersFrameBetweenMessageAndHint()
    {
        var error = new CalcError(
            ErrorKind.DivisionByZero, new SourceSpan(2, 17, 1), "division by zero",
            hint: "check that the divisor is non-zero")
        { CallSite = new CallFrame("f", 4) };

        Assert.Equal(
            "Error[division-by-zero] at line 2, col 17: division by zero"
                + Environment.NewLine + "  in function 'f', called at line 4"
                + Environment.NewLine + "  hint: check that the divisor is non-zero",
            ErrorFormatter.Format(error));
    }

    [Fact]
    public void Format_WithCallSiteNoHint_RendersFrameOnly()
    {
        var error = new CalcError(ErrorKind.Undefined, new SourceSpan(2, 9, 1), "undefined name 'z'")
        { CallSite = new CallFrame("f", 4) };
        Assert.Equal(
            "Error[undefined] at line 2, col 9: undefined name 'z'"
                + Environment.NewLine + "  in function 'f', called at line 4",
            ErrorFormatter.Format(error));
    }

    // ── P5-001: source-aware Format overload (caret block rendering) ───────────

    // Behavior 1 — single-line caret under the operator column
    [Fact]
    public void Format_WithSource_SingleLine_RendersEchoAndCaret()
    {
        var error = new CalcError(ErrorKind.UnitMismatch, new SourceSpan(1, 5, 1),
            "cannot add length [L] and time [T]",
            hint: "convert compatible units before adding");
        Assert.Equal(
            "Error[unit-mismatch] at col 5: cannot add length [L] and time [T]"
                + Environment.NewLine + "  5 m + 3 s"
                + Environment.NewLine + "      ^"               // 2 prefix + 4 indent (col 5 - 1 = 4 spaces)
                + Environment.NewLine + "  hint: convert compatible units before adding",
            ErrorFormatter.Format(error, "5 m + 3 s"));
    }

    // division-by-zero observable (golden anchor): caret under col 3
    [Fact]
    public void Format_WithSource_DivByZero_CaretUnderCol3()
    {
        var error = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(1, 3, 1),
            "division by zero", hint: "check that the divisor is non-zero");
        Assert.Equal(
            "Error[division-by-zero] at col 3: division by zero"
                + Environment.NewLine + "  1 / 0"
                + Environment.NewLine + "    ^"                  // 2 prefix + 2 indent (col 3 - 1 = 2 spaces)
                + Environment.NewLine + "  hint: check that the divisor is non-zero",
            ErrorFormatter.Format(error, "1 / 0"));
    }

    // Behavior 2 — span Length > 1 → repeated carets
    [Fact]
    public void Format_WithSource_SpanLengthGreaterThanOne_RepeatsCaret()
    {
        var error = new CalcError(ErrorKind.UnknownUnit, new SourceSpan(1, 4, 6),
            "unknown unit 'meters'");
        Assert.Equal(
            "Error[unknown-unit] at col 4: unknown unit 'meters'"
                + Environment.NewLine + "  10 meters"
                + Environment.NewLine + "     ^^^^^^",           // 2 prefix + 3 indent (col 4 - 1), 6 carets
            ErrorFormatter.Format(error, "10 meters"));
    }

    // Behavior 3 — None span → identical to source-less form, no caret
    [Fact]
    public void Format_WithSource_NoneSpan_OmitsCaretBlock()
    {
        var error = new CalcError(ErrorKind.FileNotFound, SourceSpan.None, "file 'x.calc' not found");
        Assert.Equal(ErrorFormatter.Format(error), ErrorFormatter.Format(error, "anything"));
        Assert.Equal("Error[file-not-found] file 'x.calc' not found",
            ErrorFormatter.Format(error, "anything"));
    }

    // Behavior 4 — multi-line: echo the OFFENDING line (line 3), not line 1
    [Fact]
    public void Format_WithSource_MultiLine_EchoesOffendingLine()
    {
        var source = "let a = 1\nlet b = 2\nif a then b else 0";
        var error = new CalcError(ErrorKind.Type, new SourceSpan(3, 5, 1), "expected boolean");
        Assert.Equal(
            "Error[type] at line 3, col 5: expected boolean"
                + Environment.NewLine + "  if a then b else 0"
                + Environment.NewLine + "      ^",               // 2 prefix + 4 indent (col 5 - 1)
            ErrorFormatter.Format(error, source));
    }

    // Behavior 5 — explicit ordering: message, source, caret, hint
    [Fact]
    public void Format_WithSource_Ordering_MessageSourceCaretHint()
    {
        var error = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(1, 3, 1),
            "division by zero", hint: "check that the divisor is non-zero");
        var lines = ErrorFormatter.Format(error, "1 / 0").Split(Environment.NewLine);
        Assert.Equal(4, lines.Length);
        Assert.StartsWith("Error[division-by-zero]", lines[0]);
        Assert.Equal("  1 / 0", lines[1]);
        Assert.Equal("    ^", lines[2]);
        Assert.StartsWith("  hint:", lines[3]);
    }

    // Behavior 6 — CallSite frame sits BETWEEN caret and hint
    [Fact]
    public void Format_WithSource_WithCallSite_FrameBetweenCaretAndHint()
    {
        var source = "let f x =\n    let y = x / 0\n    y + 1\nf 5";
        var error = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(2, 15, 1),
            "division by zero", hint: "check that the divisor is non-zero")
        { CallSite = new CallFrame("f", 4) };
        Assert.Equal(
            "Error[division-by-zero] at line 2, col 15: division by zero"
                + Environment.NewLine + "      let y = x / 0"   // 2 prefix + verbatim line
                + Environment.NewLine + "                ^"      // 2 prefix + 14 indent (col 15 - 1)
                + Environment.NewLine + "  in function 'f', called at line 4"
                + Environment.NewLine + "  hint: check that the divisor is non-zero",
            ErrorFormatter.Format(error, source));
    }

    // Edge — span Length 0 (end-of-input parse) → single caret, not zero-width
    [Fact]
    public void Format_WithSource_ZeroLengthSpan_RendersSingleCaret()
    {
        var error = new CalcError(ErrorKind.Parse, new SourceSpan(1, 4, 0), "unexpected end of input");
        Assert.Equal(
            "Error[parse] at col 4: unexpected end of input"
                + Environment.NewLine + "  2 +"
                + Environment.NewLine + "     ^",               // 2 prefix + 3 indent (col 4 - 1), one ^
            ErrorFormatter.Format(error, "2 +"));
    }

    // Edge — line out of range → graceful fallback to source-less form (no caret block)
    [Fact]
    public void Format_WithSource_LineOutOfRange_FallsBackToSourceLess()
    {
        var error = new CalcError(ErrorKind.Runtime, new SourceSpan(5, 1, 1), "x");
        Assert.Equal(ErrorFormatter.Format(error), ErrorFormatter.Format(error, "a\nb"));
    }
}
