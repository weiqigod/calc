# Implementation Plan: P3-002

## Overview
Teach the evaluator to apply `+ - * /` to `VectorValue` operands: vector⊕vector is
elementwise (length-checked → `ErrorKind.DimensionMismatch`), and scalar⊕vector /
vector⊕scalar broadcast the scalar across every element — reusing the existing scalar
arithmetic helpers so float promotion, the `.0` display contract, division-by-zero,
NaN propagation, and the non-numeric `Type` error all behave identically to scalar math.

## Task Details
- **ID:** P3-002
- **Title:** Vector elementwise arithmetic and scalar broadcasting
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-001 | Vector literals and indexing | done |

## Key Architectural Decisions

1. **`ErrorKind.DimensionMismatch` already exists** (`src/Calc.Core/Errors/ErrorKind.cs:80`,
   introduced by P3-001 for ragged matrix rows; its doc comment already anticipates
   "(later) mismatched operand dimensions"). It renders as `dimension-mismatch` via
   `ErrorFormatter.KindToken` automatically, and any non-`Parse` `CalcError` maps to CLI
   exit code 3 (`src/Calc.Cli/Program.cs:77`). **No enum edit and no CLI edit are needed** —
   the task YAML's "Add `ErrorKind.DimensionMismatch`" is already satisfied; reuse it.

2. **Dispatch via a dedicated private helper `EvaluateVectorBinary`**, intercepted in
   `EvaluateBinary` immediately after the relational dispatch and before the string guard.
   This mirrors the existing split-out pattern (`EvaluateLogical`, `EvaluateRelational`),
   keeps the already-long `EvaluateBinary` readable, and stops vectors before they reach the
   numeric branches that currently crash with `InvalidOperationException` on a `VectorValue`.

3. **Per-element op funnels through the canonical scalar helpers** via a new
   `ApplyScalarBinary`: `+ - *` → `IntegerOrDecimalArithmetic`, `/` → a new dimensionless
   `DivideScalars` helper. This guarantees per-element typing, `.0`, division-by-zero, NaN,
   and the `Type` error for non-numeric elements are identical to scalar arithmetic — no
   special-casing for `[1,2,3] + true` (it surfaces `Type` naturally through `ToDecimalOperand`).

4. **Scope resolution for `*` / `/` between two vectors (open question — resolved here).**
   The task behaviors use `* /` only in broadcast form (V⊕S, S⊕V); engineering §5.3 lists
   vector⊕vector elementwise only for `+ - .* ./ .^`, and the dotted operators (`.*`, `./`)
   plus `dot`/matmul are explicitly deferred. **Decision: V⊕V is supported only for `+ -`.
   V⊕V with `* /` raises `ErrorKind.Type`** with a hint pointing to the deferred `.*` / `dot`.
   This keeps the slice honest about what is deferred rather than silently shipping an
   undocumented elementwise multiply/divide. S⊕V and V⊕S support all four of `+ - * /`.

5. **Out-of-scope arithmetic operators on vectors (`^`, `%`) get a clean `Type` error.**
   Today `[1,2,3] ^ 2` would fall through to the `Pow` branch → `ToDecimalOperand(VectorValue)`
   → `InvalidOperationException` (a stack-trace-class crash that violates the always-runnable
   contract). The vector guard intercepts **any** binary arithmetic/relational operator on a
   vector operand: `+ - * /` route to `EvaluateVectorBinary`; every other operator raises a
   modelled `ErrorKind.Type` ("operator '^' is not defined on vectors"). Near-zero cost, and
   it satisfies the completeness contract (sad path ships with the happy path).

6. **`DivideScalars` is added as a new helper used only by the vector path; the existing
   inline `Div` branch in `EvaluateBinary` is left untouched.** Vectors are dimensionless
   this slice, so the existing branch's `divFixup` (unit-cancellation) logic is irrelevant —
   refactoring it in carries needless risk. Smallest possible blast radius.

7. **Module boundary preserved.** All source changes live in `Calc.Core/Evaluation/Evaluator.cs`
   (private helpers only — no public signature changes, no I/O dependency). The formatter,
   Interpreter, and CLI need no changes.

## Implementation Steps

### Step 1: Add the `DivideScalars` helper (pure addition)
**Rationale:** It is called by nothing yet, so blast radius is zero; it encapsulates
float-promoting division with the zero-guard so the vector `/` path shares one source of
truth with the documented scalar division contract.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `private static CalcValue DivideScalars(...)` near `IntegerOrDecimalArithmetic` |

#### New Code
```csharp
// Division of two numeric values: always a float ScalarValue (spec "Numeric Type
// Promotion"), with a zero divisor raised as DivisionByZero at the operator span.
// Dimensionless — vectors carry no unit this slice (unit-bearing vectors are P3-019),
// so the unit channel handled by the scalar Div branch is intentionally absent here.
private static CalcValue DivideScalars(CalcValue left, CalcValue right, SourceSpan operatorSpan)
{
    var divisor = ToDecimalOperand(right, operatorSpan);
    if (divisor == 0m)
    {
        throw new CalcError(
            ErrorKind.DivisionByZero,
            operatorSpan,
            "division by zero",
            hint: "check that the divisor is non-zero");
    }

    return new ScalarValue(ToDecimalOperand(left, operatorSpan) / divisor, IsFloat: true);
}
```

#### Tests to Write FIRST (RED phase)
Exercised indirectly through the vector `/` cases in Step 3 (the helper is private). The
existing scalar/unit division tests (`5 / 2 #=> 2.5`, `10 m / 5 s`) remain green and prove the
scalar `Div` branch is untouched.

#### Impact on Existing Tests
- None. New helper, no call sites changed.

---

### Step 2: Add the per-element dispatch helper `ApplyScalarBinary` (pure addition)
**Rationale:** Pure addition called by nothing yet (zero blast radius); it is the single
point that maps an in-scope vector operator to the canonical scalar helper, so element-level
behaviour cannot drift from scalar behaviour.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `private static CalcValue ApplyScalarBinary(...)` |

#### New Code
```csharp
// Apply one of the four vector-supported operators (+ - * /) to a pair of scalar-ish
// element values, reusing the canonical scalar arithmetic so integer-vs-float typing, the
// .0 display contract, division-by-zero, NaN propagation, and the non-numeric Type error
// are identical to scalar arithmetic. Caller guarantees op is one of + - * /.
private static CalcValue ApplyScalarBinary(
    CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
{
    // NaN dominance, mirroring EvaluateBinary so a NaN element propagates per element.
    if (left is NaNValue || right is NaNValue)
    {
        return new NaNValue();
    }

    return op switch
    {
        BinaryOperator.Add or BinaryOperator.Sub or BinaryOperator.Mul
            => IntegerOrDecimalArithmetic(left, right, op, operatorSpan),
        BinaryOperator.Div => DivideScalars(left, right, operatorSpan),
        _ => throw new InvalidOperationException(
            $"operator {op} is not a vector elementwise operator"),
    };
}
```

#### Tests to Write FIRST (RED phase)
Exercised through Step 3's vector expressions (private helper).

#### Impact on Existing Tests
- None.

---

### Step 3: Add `EvaluateVectorBinary` and wire the guard into `EvaluateBinary`
**Rationale:** This is the only change to the hot dispatch method. Placed right after the
relational dispatch and before the string/boolean/NaN/complex/numeric cascade, it intercepts
all vector-operand operations before they crash, routing `+ - * /` to the elementwise/broadcast
helper and every other operator to a clean `Type` error.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Insert the vector guard after line 782; add `EvaluateVectorBinary` |

#### Current Code (insertion point, after the relational dispatch at line 777-782)
```csharp
        if (node.Op is BinaryOperator.Eq or BinaryOperator.Ne
            or BinaryOperator.Lt or BinaryOperator.Le
            or BinaryOperator.Gt or BinaryOperator.Ge)
        {
            return EvaluateRelational(node.Op, left, right, node.OperatorSpan);
        }

        // String type guard: ...
        if (left is StringValue)
```

#### New Code (guard inserted between the two)
```csharp
        if (node.Op is BinaryOperator.Eq or BinaryOperator.Ne
            or BinaryOperator.Lt or BinaryOperator.Le
            or BinaryOperator.Gt or BinaryOperator.Ge)
        {
            return EvaluateRelational(node.Op, left, right, node.OperatorSpan);
        }

        // Vector arithmetic: + - * / are elementwise (vector⊕vector, length-checked) or
        // scalar-broadcast (scalar⊕vector, vector⊕scalar). Any other binary operator on a
        // vector operand is a type error (^ % and friends are undefined on vectors here, and
        // raising a modelled error keeps the always-runnable contract instead of crashing in
        // ToDecimalOperand). Dotted operators (.* ./ .^), matrix matmul, the dot product, and
        // unit-bearing vectors are deferred (P3-002 scope / P3-019).
        if (left is VectorValue || right is VectorValue)
        {
            if (node.Op is BinaryOperator.Add or BinaryOperator.Sub
                or BinaryOperator.Mul or BinaryOperator.Div)
            {
                return EvaluateVectorBinary(left, right, node.Op, node.OperatorSpan);
            }

            throw new CalcError(
                ErrorKind.Type,
                node.OperatorSpan,
                $"operator '{OperatorText(node.Op)}' is not defined on vectors",
                hint: "vectors support elementwise + - * / and scalar broadcasting");
        }

        // String type guard: ...
        if (left is StringValue)
```

And the new helper (placed near the other binary helpers, e.g. after `IntegerOrDecimalArithmetic`):
```csharp
// Elementwise vector arithmetic with scalar broadcasting (spec §7, engineering §5.3).
//   V ⊕ V  → elementwise for + and -; unequal lengths raise DimensionMismatch.
//            V ⊕ V for * and / is a type error this slice (use '.*' / 'dot', deferred).
//   S ⊕ V  → broadcast the scalar over every element.
//   V ⊕ S  → broadcast the scalar over every element.
// Each element pair is combined by ApplyScalarBinary, so per-element typing and errors
// match scalar arithmetic exactly. Per-element units (none arise yet) flow through
// ApplyScalarBinary; a unit on the vector itself is never produced by the parser (P3-019).
private CalcValue EvaluateVectorBinary(
    CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
{
    if (left is VectorValue lv && right is VectorValue rv)
    {
        // Vector⊕vector is elementwise only for + and -. * and / between two vectors are
        // ambiguous (dot vs matmul vs elementwise .*) and deferred — raise a clear type error.
        if (op is not (BinaryOperator.Add or BinaryOperator.Sub))
        {
            throw new CalcError(
                ErrorKind.Type,
                operatorSpan,
                $"operator '{OperatorText(op)}' between two vectors is not defined",
                hint: "use '.*' for elementwise multiply or 'dot' for the dot product (coming soon)");
        }

        if (lv.Elements.Length != rv.Elements.Length)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch,
                operatorSpan,
                $"cannot apply '{OperatorText(op)}' to vectors of length "
                + $"{lv.Elements.Length} and {rv.Elements.Length}",
                hint: "elementwise operations require vectors of the same length");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(lv.Elements.Length);
        for (var i = 0; i < lv.Elements.Length; i++)
        {
            builder.Add(ApplyScalarBinary(lv.Elements[i], rv.Elements[i], op, operatorSpan));
        }

        return new VectorValue(builder.MoveToImmutable());
    }

    // Exactly one operand is a vector → broadcast the scalar across every element. The cast
    // is provably safe: the surrounding `||` guarantees the non-vector branch is the scalar.
    var (vector, scalar, vectorOnLeft) = left is VectorValue v
        ? (v, right, true)
        : ((VectorValue)right, left, false);

    var outBuilder = ImmutableArray.CreateBuilder<CalcValue>(vector.Elements.Length);
    foreach (var element in vector.Elements)
    {
        // Preserve operand order so non-commutative ops (-, /) broadcast correctly:
        //   [a] - s → a - s ;  s - [a] → s - a.
        var (l, r) = vectorOnLeft ? (element, scalar) : (scalar, element);
        outBuilder.Add(ApplyScalarBinary(l, r, op, operatorSpan));
    }

    return new VectorValue(outBuilder.MoveToImmutable());
}
```

#### Tests to Write FIRST (RED phase) — `tests/Calc.Core.Tests/EvaluatorTests.cs`
New `// P3-002` section using the existing `Evaluate(string)` / `Interpreter.Run(string)`
seams and `Assert.Throws<CalcError>(...).Kind`:

```csharp
[Theory]
[InlineData("[1,2,3] + [4,5,6]", "[5, 7, 9]")]      // elementwise add
[InlineData("[1,2,3] - [1,1,1]", "[0, 1, 2]")]      // elementwise sub
[InlineData("[1,2,3] * 2", "[2, 4, 6]")]            // V * S broadcast
[InlineData("2 * [1,2,3]", "[2, 4, 6]")]            // S * V broadcast
[InlineData("[1,2,3] + 5", "[6, 7, 8]")]            // V + bare scalar broadcast
[InlineData("[1,2,3] / 2", "[0.5, 1.0, 1.5]")]      // V / S float promotion + .0
[InlineData("10 - [1,2,3]", "[9, 8, 7]")]           // S - V order
[InlineData("12 / [2,3,4]", "[6.0, 4.0, 3.0]")]     // S / V order + .0
[InlineData("[] + []", "[]")]                        // empty vectors
[InlineData("[] * 2", "[]")]                          // broadcast over empty
[InlineData("[1, NaN, 3] + [1,1,1]", "[2, NaN, 4]")] // NaN element propagates
public void Evaluate_VectorArithmetic_ReturnsExpected(string input, string expected) { /* Interpreter.Run */ }

[Theory]
[InlineData("[1,2] + [1,2,3]")]   // longer right
[InlineData("[] + [1]")]          // empty vs non-empty
public void Evaluate_VectorLengthMismatch_RaisesDimensionMismatch(string input)
    => Assert.Equal(ErrorKind.DimensionMismatch, Assert.Throws<CalcError>(() => Evaluate(input)).Kind);

[Theory]
[InlineData("[1,2,3] + true")]    // non-numeric element (boolean)
[InlineData("[1,2,3] + \"x\"")]   // non-numeric element (string)
[InlineData("[1,2] * [1,2]")]     // V*V deferred → type error
[InlineData("[1,2] / [1,2]")]     // V/V deferred → type error
[InlineData("[1,2,3] ^ 2")]       // operator undefined on vectors
[InlineData("[1,2,3] % 2")]       // operator undefined on vectors
public void Evaluate_VectorUnsupported_RaisesType(string input)
    => Assert.Equal(ErrorKind.Type, Assert.Throws<CalcError>(() => Evaluate(input)).Kind);

[Theory]
[InlineData("[1,2] / [1,0]")]     // zero divisor inside vector (V/V is type error first, so use S/V)
[InlineData("2 / [1,0]")]         // broadcast division by a zero element
public void Evaluate_VectorDivByZero_RaisesDivisionByZero(string input)
    => Assert.Equal(ErrorKind.DivisionByZero, Assert.Throws<CalcError>(() => Evaluate(input)).Kind);
```
(Note: the `[1,2] / [1,0]` case actually raises `Type` first because V/V is deferred; drop it
and keep `2 / [1,0]` for the division-by-zero assertion.)

#### Impact on Existing Tests
- None break. A repo-wide search found no existing tests asserting vector *arithmetic*
  (only P3-001 literal/indexing tests and `VectorValue` equality tests). The intercepted path
  previously threw `InvalidOperationException`, so nothing depended on it.

---

### Step 4: Golden examples, integration tests, help text
**Rationale:** DoD requires golden + integration coverage and the completeness contract
requires help text to reflect shipped capability.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `## Vector arithmetic … — P3-002` `calc` fence before "Not yet evaluable" |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add `// P3-002` cases |
| `src/Calc.Cli/Program.cs` | modify | Extend the "Vectors:" help paragraph |

#### Golden examples (insert at `docs/golden/examples.md` after the P3-005 Matrices fence, before line 421)
```markdown
## Vector arithmetic: elementwise + broadcast (spec §7) — P3-002

Elementwise + and -, scalar broadcasting for + - * /, float-promoting division.

```calc
[1, 2, 3] + [4, 5, 6]   #=> [5, 7, 9]
[1, 2, 3] - [1, 1, 1]   #=> [0, 1, 2]
[1, 2, 3] * 2           #=> [2, 4, 6]
2 * [1, 2, 3]           #=> [2, 4, 6]
[1, 2, 3] + 5           #=> [6, 7, 8]
[1, 2, 3] / 2           #=> [0.5, 1.0, 1.5]
```
```
Then regenerate the TSV with `python3 scripts/gen-golden.py` (CI runs `--check`). The
`SpecGoldenTests` `[MemberData]` picks up the new rows automatically.

#### Integration tests (`tests/Calc.Integration.Tests/CliTests.cs`, new `// P3-002` section)
```csharp
[Theory]
[InlineData("[1,2,3] + [4,5,6]", "[5, 7, 9]")]
[InlineData("[1,2,3] * 2", "[2, 4, 6]")]
[InlineData("2 * [1,2,3]", "[2, 4, 6]")]
[InlineData("[1,2,3] - [1,1,1]", "[0, 1, 2]")]
[InlineData("[1,2,3] / 2", "[0.5, 1.0, 1.5]")]
public void Cli_VectorArithmetic_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
}

[Fact]
public void Cli_VectorDimensionMismatch_Exit3()
{
    var result = RunCli("-e", "[1,2] + [1,2,3]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[dimension-mismatch]", result.Stderr);
    Assert.Empty(result.Stdout.Trim());
}

[Fact]
public void Cli_VectorPlusBoolean_TypeError_Exit3()
{
    var result = RunCli("-e", "[1,2,3] + true");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[type]", result.Stderr);
}
```

#### Help text (`src/Calc.Cli/Program.cs`, `HelpText()` "Vectors:" paragraph)
Add one sentence: vectors support elementwise `+ -` (same length) and scalar broadcasting
for `+ - * /` (`[1,2,3] * 2`).

#### Impact on Existing Tests
- Golden corpus gains 6 rows; consumed automatically via `[MemberData]`.
- No integration tests break.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new `Evaluate_Vector*` | new | add (RED first) |
| `tests/Calc.Integration.Tests/CliTests.cs` | new `Cli_Vector*` | new | add (RED first) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | `SpecGoldenTests` `[MemberData]` | +6 rows | regenerate via gen-golden.py |
| (any existing scalar/unit division test) | — | none | unchanged (Div branch untouched) |
| (any existing P3-001 vector literal/indexing test) | — | none | unchanged |

## Risks and Edge Cases
- **Non-numeric element → `ErrorKind.Type`** → surfaces naturally via `ApplyScalarBinary` →
  `IntegerOrDecimalArithmetic`/`DivideScalars` → `ToDecimalOperand(BooleanValue/StringValue)`,
  anchored at the operator span. No special-casing.
- **Empty vectors** → `[] + []` → 0-length loop → `[]`; `[] + [1]` → `DimensionMismatch`;
  `[] * 2` → broadcast over zero elements → `[]`. All covered by tests.
- **Division-by-zero / NaN inside vectors** → `ApplyScalarBinary` mirrors `EvaluateBinary`'s
  NaN dominance per element; `/` routes through `DivideScalars` whose zero-guard raises
  `DivisionByZero` at the operator span (whole expression fails — no partial vector, matching
  scalar semantics).
- **Float promotion for `/`** → every `/` element becomes `ScalarValue(IsFloat:true)`, so
  `[1,2,3] / 2` → `[0.5, 1.0, 1.5]` with `.0` preserved by `FormatFloat`.
- **V⊕V `*` / `/` ambiguity (resolved)** → raise `ErrorKind.Type` directing to deferred
  `.*` / `dot`, rather than silently shipping an undocumented elementwise multiply/divide.
- **Out-of-scope operators on vectors (`^`, `%`, comparisons)** → the guard raises a modelled
  `ErrorKind.Type` instead of crashing in `ToDecimalOperand`, honoring the always-runnable
  contract. (Relational `==`/`!=`/ordering on vectors is handled by the earlier
  `EvaluateRelational` dispatch and is out of this slice's scope; the guard runs after it,
  so this slice does not change comparison behaviour.)
- **SourceSpan** → all vector errors anchor at `node.OperatorSpan`, consistent with other
  binary-op errors.
- **Unit-bearing vectors (P3-019, deferred)** → `EvaluateVectorBinary` reads no `.Unit`; the
  parser never stamps a unit on a vector literal, so vector units cannot accidentally appear.
  Documented in the helper comment for the future P3-019 implementer.
- **`TreatWarningsAsErrors` + `EnforceCodeStyleInBuild`** → new members are all `private`
  (no `///` required), the `(VectorValue)right` cast carries a one-line safety justification,
  and switch arms cover every in-scope operator.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "[1,2,3] + [4,5,6]"   # [5, 7, 9]
dotnet run --project src/Calc.Cli -- -e "[1,2,3] * 2"          # [2, 4, 6]
dotnet run --project src/Calc.Cli -- -e "2 * [1,2,3]"          # [2, 4, 6]
dotnet run --project src/Calc.Cli -- -e "[1,2,3] - [1,1,1]"    # [0, 1, 2]
dotnet run --project src/Calc.Cli -- -e "[1,2] + [1,2,3]"; echo "exit=$?"   # Error[dimension-mismatch], exit 3
```
