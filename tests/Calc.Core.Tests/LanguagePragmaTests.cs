using Calc.Core.Lexing;
using Xunit;

namespace Calc.Core.Tests;

/// <summary>Unit tests for <see cref="LanguagePragma.Detect"/> (P5-008).</summary>
public class LanguagePragmaTests
{
    [Theory]
    [InlineData("#!calc lang=1.0\n2+2", "1.0")]
    [InlineData("#!calc lang=9.9\n", "9.9")]
    [InlineData("#!calc lang=1.0\r\n2+2", "1.0")]          // CRLF
    [InlineData("#!calc lang=1.0   \n", "1.0")]            // trailing whitespace
    [InlineData("﻿#!calc lang=1.0\n", "1.0")]         // BOM
    [InlineData("#!calc lang=1.0", "1.0")]                 // only pragma, no newline
    public void Detect_CalcPragma_ReturnsVersion(string source, string expected) =>
        Assert.Equal(expected, LanguagePragma.Detect(source).DeclaredVersion);

    [Theory]
    [InlineData("#!/usr/bin/env calc\n2+2")]               // generic shebang
    [InlineData("# just a comment\n2+2")]                  // plain comment
    [InlineData("2+2")]                                    // no pragma
    [InlineData("#!calc\n")]                               // no lang= key
    [InlineData("#!calc lang=\n")]                         // empty version
    [InlineData("#!calc LANG=1.0\n")]                      // wrong case
    [InlineData("2+2\n#!calc lang=9.9")]                   // pragma on line 2
    [InlineData("")]                                       // empty source
    public void Detect_NotACalcPragma_ReturnsNull(string source) =>
        Assert.Null(LanguagePragma.Detect(source).DeclaredVersion);

    [Fact]
    public void Detect_NeverThrows_OnArbitraryStrings()
    {
        // Paranoia check: Detect must be total over arbitrary inputs.
        var inputs = new[]
        {
            null!, "", " ", "\n", "\r\n", "﻿", "#", "#!", "#!calc",
            "#!calc lang=", "#!calc lang= ", "hello world", new string('x', 10000),
        };
        foreach (var input in inputs)
        {
            // Should not throw; result shape is irrelevant here.
            var _ = LanguagePragma.Detect(input ?? "");
        }
    }
}
