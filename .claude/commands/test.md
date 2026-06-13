Write tests for: $ARGUMENTS

---

## Step 1: Identify Target

Determine the test target from the argument:
- **Project**: `Calc.Core` → test the project's public surface
- **Namespace/area**: `Parser`, `Units` → test all types in that area
- **Type/method**: `PrattParser.ParseExpr` → test that specific member
- **Feature**: `unit conversion` → test all related paths
- **File**: `src/Calc.Core/Evaluation/Evaluator.cs` → test that source file

---

## Step 2: Review Standards

Read the "Testing" part of CLAUDE.md's standards section now. Do NOT work from memory.

Key conventions:
- Framework: **xUnit**; property tests via **FsCheck.Xunit**
- Table-driven: `[Theory]` with `[InlineData]` / `[MemberData]`
- Naming: `Method_Scenario_ExpectedResult`
- Golden tests: every spec example becomes a locked input→output case (`Calc.Golden.Tests`)
- Integration: launch the real `calc` binary and assert on stdout/stderr/exit code (`Calc.Integration.Tests`)
- Fixtures: place `.calc` / `.csv` / `.json` inputs under a `testdata/` directory

---

## Step 3: Read Source

Read the source file(s) being tested in full. For each, identify:
- All public types, methods, and properties
- Every path that throws `CalcError` (and which `ErrorKind`)
- Every edge case and boundary condition
- Every branch and every `CalcValue` variant handled
- Any precision / NaN / unit behaviour

---

## Step 4: Unit Test Pattern (Arrange-Act-Assert)

```csharp
public class EvaluatorTests
{
    [Theory]
    [InlineData("2 + 2", "4")]
    [InlineData("2 * 3 + 1", "7")]      // precedence
    [InlineData("2 ^ 10", "1024")]
    public void Evaluate_Arithmetic_ReturnsExpected(string input, string expected)
    {
        // Arrange
        var calc = new Interpreter();

        // Act
        var result = calc.Evaluate(input);

        // Assert
        Assert.Equal(expected, Format(result));
    }

    [Fact]
    public void Evaluate_DivisionByZero_ThrowsCalcError()
    {
        var calc = new Interpreter();

        var ex = Assert.Throws<CalcError>(() => calc.Evaluate("1 / 0"));

        Assert.Equal(ErrorKind.DivisionByZero, ex.Kind);   // assert the KIND, not just "threw"
    }
}
```

---

## Step 5: Error-Path Tests

For every `CalcError` path, write a test that asserts the specific `ErrorKind`:

```csharp
[Theory]
[InlineData("foo", ErrorKind.Undefined)]
[InlineData("5 m + 3 s", ErrorKind.UnitMismatch)]
[InlineData("sqrt(-1)", ErrorKind.Domain)]          // real mode
[InlineData("mean []", ErrorKind.EmptyCollection)]
public void Evaluate_BadInput_ThrowsExpectedKind(string input, ErrorKind kind)
{
    var ex = Assert.Throws<CalcError>(() => new Interpreter().Evaluate(input));
    Assert.Equal(kind, ex.Kind);
}
```

---

## Step 6: Property Tests (FsCheck)

Use where an algebraic identity holds:

```csharp
[Property]
public void Addition_IsCommutative(decimal a, decimal b)
{
    var l = Eval($"{a} + {b}");
    var r = Eval($"{b} + {a}");
    return l == r;   // or Assert.Equal inside a [Fact]-style property
}
```

Candidates (engineering §11.2): arithmetic identities, unit algebra, conversion round-trips (within precision), NaN propagation, empty-collection handling.

---

## Step 7: Golden Tests (spec examples)

If the target has examples in `calc-unified-spec.md`, add them to `Calc.Golden.Tests` so the implementation can never drift from the documented output:

```csharp
[Theory]
[MemberData(nameof(SpecExamples))]   // sourced from the spec's code blocks
public void SpecExample_ProducesDocumentedOutput(string input, string expectedOutput)
{
    Assert.Equal(expectedOutput, Format(Evaluate(input)));
}
```

---

## Step 8: Integration Test (real binary)

At least one test must exercise the shipped binary end to end:

```csharp
[Fact]
public void Cli_EvaluateFlag_PrintsResultAndExitsZero()
{
    var (stdout, stderr, exit) = RunCalc("-e", "2 + 2");
    Assert.Equal("4", stdout.Trim());
    Assert.Equal(0, exit);
}
```

Cover the exit-code taxonomy where relevant: 0 ok, 2 parse error, 3 runtime error, 4 IO error, 5 timeout, 130 SIGINT.

---

## Step 9: Coverage Check

```bash
dotnet test --collect:"XPlat Code Coverage"
```

Coverage must be >= 80% for the target. Identify any uncovered branch and add a case — especially error paths and `CalcValue` variants.

---

## Checklist

- [ ] Happy path AND error paths covered
- [ ] Edge cases: empty, null, zero, negative, max, NaN, unit mismatch
- [ ] Error tests assert the specific `ErrorKind`, not just "threw"
- [ ] `[Theory]` used for families of similar cases
- [ ] Property test added where an identity applies
- [ ] Golden test added for any spec example
- [ ] One integration test launches the real binary
- [ ] Coverage >= 80%
