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
}
