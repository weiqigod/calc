// P3-009: Golden tests for comprehension spec examples (spec §7, §11).
// The #=> golden mechanism handles single-output examples (in the .tsv corpus).
// This file covers the scoping example, which produces two output lines and so
// cannot be expressed as a single-token #=> assertion.

using Calc.Core;
using Xunit;

namespace Calc.Golden.Tests;

public class ComprehensionGoldenTests
{
    /// <summary>
    /// Spec §11 scoping: the loop variable is local and must not overwrite the outer
    /// binding. The comprehension result is printed first, then the outer <c>x</c>.
    /// </summary>
    [Fact]
    public void Comprehension_Scoping_LoopVarDoesNotLeak()
    {
        var output = Interpreter.Run("let x = 10; [x^2 for x in 1..3]; x");
        Assert.Equal("[1, 4, 9]\n10", output.Replace("\r\n", "\n"));
    }

    /// <summary>
    /// P1-029: spec §16 Pythagorean-triples example has a trailing comma before the
    /// 'if' filter clause (a distinct, pre-existing parser gap, not a newline issue —
    /// it fails even on a single line prior to this fix).
    /// </summary>
    [Fact]
    public void Golden_PythagoreanTriples_CommaBeforeFilter_MatchesSpecOutput()
    {
        var output = Interpreter.Run(
            "[[a,b,c] for a in 1..20, for b in a..20, for c in b..20, if a^2+b^2==c^2]");
        Assert.Equal(
            "[[3, 4, 5], [5, 12, 13], [6, 8, 10], [8, 15, 17], [9, 12, 15], [12, 16, 20]]",
            output.Replace("\r\n", "\n"));
    }
}
