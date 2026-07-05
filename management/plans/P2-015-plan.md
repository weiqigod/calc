# Implementation Plan: P2-015

## Overview

Stop the NaN-dominance short-circuits in binary arithmetic (`Evaluator.cs`, three sites) from
constructing a bare `new NaNValue()` that silently drops the operand's unit and skips the
unit-compatibility check. Route the NaN result's unit through the same `UnitArithmetic`/
`TemperatureRules` helpers the non-NaN path already uses, so `NaN m + 5 m` → `NaN m`,
`NaN m + 5 s` raises `ErrorKind.UnitMismatch`, and `NaN * 5 m` → `NaN m`.

## Task Details
- **ID:** P2-015
- **Title:** Preserve unit and unit-mismatch checking when a NaN operand appears in binary arithmetic
- **Phase:** P2: Units and Conversion
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-015 | NaN literal + propagation | done |
| P2-002 | Unit arithmetic (`UnitArithmetic.CombineAdditive`/`CombineMultiplicative`/`CombinePower`) | done |

## Code Exploration Findings (confirmed by reading the code directly, not from the stale task description)

- **`NaNValue` already carries a `Unit` slot — no DU change needed.** `CalcValue`
  (`src/Calc.Core/Types/CalcValue.cs:15-19`) declares `public UnitDimension? Unit { get; init; }`
  on the abstract base record; `NaNValue` (`src/Calc.Core/Types/NaNValue.cs:11`) is
  `public sealed record NaNValue : CalcValue;` with no override. `new NaNValue { Unit = dim }`
  already compiles today. The task YAML's framing ("constructs a bare `NaNValue` with no `Unit`
  set") describes the *call site*, not a missing property — confirmed by reading the type.
- **Four occurrences of `left is NaNValue || right is NaNValue`** in `Evaluator.cs`, verified by
  `grep -n`:
  - **Line 1733** — scalar `EvaluateBinary` (arithmetic). **The only site with a live, observable
    bug.** Sits after the string/boolean type guards (1698-1719) and before the complex branch
    (1738-1750), the Div/Mod zero-guards (1752-1778), and the Add/Mul/Pow unit-combination
    branches (1821-1875). A NaN operand currently skips ALL unit logic and returns
    `new NaNValue()` — bare, no unit, no mismatch check.
  - **Line 1973** — `ApplyScalarBinary` (static; scalar-ish vector elements). Structurally
    identical `return new NaNValue();`.
  - **Line 2339** — `ApplyElementBinary` (static; dotted elementwise operators). Structurally
    identical `return new NaNValue();`.
  - **Line 2717** — `EvaluateRelational` (comparisons: `<`, `>`, `==`, etc.). Out of scope — the
    task's behaviors only cover arithmetic (`+`, `-`, `*`); relational NaN handling is already
    correct and covered by `EvaluatorTests.cs:1352` (`Eval_NaNVsUnit_StaysFalse`, `NaN < 5 m` →
    `false`), which must **not** regress.
- **Why sites 2 and 3 have no live bug (verified, not assumed).** Vector/matrix elements are
  stored dimensionless; the shared unit lives on the container (`VectorValue.Unit` /
  `MatrixValue.Unit`). `EvaluateVectorBinary`, `CombineVectorElementwise`, and
  `BroadcastVectorScalar` each call `UnitArithmetic.CombineAdditive`/`CombineMultiplicative`
  **once at the container level** and stamp the result unit on the container **before**
  delegating per-element arithmetic — confirmed by the existing golden example
  `docs/golden/examples.md:698`: `[NaN m, 5 m] .+ [1 m, 2 m] #=> [NaN, 7] m` (the NaN element
  correctly inherits the container's `m` unit today, because the container computed it, not the
  per-element short-circuit). So `left.Unit`/`right.Unit` are always `null` at sites 2 and 3
  today, making their fix a **consistency/future-proofing** change (structural parity across all
  three sites, and forward compatibility with per-element units, tracked separately as P3-019),
  not a behavior fix.
- **How `UnitMismatch` is raised for the additive path today (the pattern to reuse, not
  duplicate)** — `UnitArithmetic.CombineAdditive` (`src/Calc.Core/Units/UnitArithmetic.cs:27-68`)
  is the single source of truth:
  - Both `null` → `(null, 1m)` (dimensionless, fast path).
  - **Exactly one `null`** → throws `CalcError(ErrorKind.UnitMismatch, ...)` immediately
    ("cannot add/subtract `<dim>` and dimensionless [1]"). This is important: it means the
    generic `CombineAdditive` helper **cannot** be called when only one side of a NaN
    expression carries a unit (e.g. `NaN + 5 m`), or it would incorrectly raise a mismatch for a
    case the spec requires to succeed (see Design Decision below).
  - Both non-null, incompatible dimension vectors → throws `CalcError(ErrorKind.UnitMismatch, ...)`
    ("cannot add/subtract `<left dim>` and `<right dim>`").
  - Both non-null, compatible → returns `(left, scaleFactor)` (result adopts the **left**
    unit).
  - The live (non-NaN) call site, `Evaluator.cs:1821-1841`, first tries
    `TemperatureRules.ApplyAdditive(left.Unit, right.Unit, isAdd, span, _units)` (returns
    `UnitResolution?`; handles absolute-temperature rules), falling back to
    `UnitArithmetic.CombineAdditive` when it returns `null`.
  - The non-NaN Mul path (`1844-1863`) calls `TemperatureRules.RejectIfScalingAbsolute(...)`
    (throws or returns `false`; return value already discarded as a statement at line 1849 —
    confirmed, so mirroring this pattern raises no analyzer warning) then
    `UnitArithmetic.CombineMultiplicative(..., sign: +1, ..., _units)`.
  - Div (`1752-1767`) calls `CombineMultiplicative(..., sign: -1, ..., _units)` **before**
    inspecting the divisor.
  - Pow (`1793-1808`) calls `UnitArithmetic.CombinePower(left.Unit, right.Unit, expValue, span)`.
  - Mod (`1810-1817`) applies **no** unit logic at all (`Modulo` returns a bare/dimensionless
    value) — a separate, pre-existing, out-of-scope quirk (`5 m % 3 m` also drops the unit
    today).
- **`TemperatureRules.ApplyAdditive` signature** (`src/Calc.Core/Units/TemperatureRules.cs:56-61`):
  `public static UnitResolution? ApplyAdditive(UnitDimension? left, UnitDimension? right, bool isAdd, SourceSpan operatorSpan, UnitRegistry registry)`
  where `UnitResolution` is `public readonly record struct UnitResolution(UnitDimension? Unit, decimal RightScaleFactor)`
  (`TemperatureRules.cs:13`). `registry` is non-nullable; `Evaluator` already holds
  `private readonly UnitRegistry _units;` (`Evaluator.cs:60`), the same field the non-NaN path
  passes.
- **`TemperatureRules.RejectIfScalingAbsolute` signature** (`TemperatureRules.cs:138-142`):
  `public static bool RejectIfScalingAbsolute(UnitDimension? left, UnitDimension? right, SourceSpan operatorSpan)`.
- **`UnitArithmetic.CombineMultiplicative` / `CombinePower` signatures** (verified in
  `src/Calc.Core/Units/UnitArithmetic.cs:91-95` and `178-182`):
  `public static (UnitDimension? Unit, decimal MagnitudeScaleFixup) CombineMultiplicative(UnitDimension? left, UnitDimension? right, int sign, SourceSpan operatorSpan, UnitRegistry? registry = null)`
  `public static UnitDimension? CombinePower(UnitDimension? baseUnit, UnitDimension? exponentUnit, decimal exponentValue, SourceSpan operatorSpan)` —
  throws `UnitMismatch` for a unit-bearing exponent or a non-integer exponent on a unit-bearing
  base; returns `null` unchanged when the base is dimensionless.
- **`ToDecimal`/`ToDecimalOperand`/`ToComplex` all throw `InvalidOperationException`
  (programmer-bug) on `NaNValue`** — confirmed by reading those methods. **Consequence:** the
  NaN short-circuit at site 1 cannot be removed or reordered below the operator-dispatch
  branches; it must stay exactly where it is and simply compute the unit inline before
  returning.
- **Formatters need NO changes** — both are already fully generic over `value.Unit`:
  - Text: `ValueFormatter.Format` renders `"NaN"` for the magnitude, then appends
    `" " + Unit.DisplayName` whenever `value.Unit is { DisplayName: ... }`. A
    `NaNValue { Unit = m }` prints `NaN m` automatically.
  - JSON: `JsonOutputFormatter`/`JsonValueFormatter` emit `"unit":"m"` whenever
    `JsonValueFormatter.UnitOf(value)` (= `value.Unit?.DisplayName`) is non-null;
    `FormatValue(NaNValue)` already returns `"NaN"`. Behaviors #1 and #4 fall out of the
    evaluator fix alone — no formatter work in scope.
- **CLI exit code**: `src/Calc.Cli/Program.cs:369` maps `ErrorKind.UnitMismatch` to exit code
  `3` via `ExitCodeFor`. `NaN m + 5 s` → exit 3, stderr containing `unit-mismatch`.
- **Test infrastructure confirmed present**: `tests/Calc.Golden.Tests/CalcRunner.cs` exposes
  `Evaluate(string)` and `EvaluateJson(string)`; `tests/Calc.Integration.Tests/CliTests.cs` uses
  a `RunCli(...)` helper (first use at line 24); `docs/golden/examples.md` has a `## NaN
  semantics ... — P1-015` fenced block at lines 240-251, and an existing unit+NaN vector
  example at line 698; `scripts/gen-golden.py` regenerates
  `tests/Calc.Golden.Tests/golden-examples.tsv` from the `#=>` fences (value-only; cannot
  capture thrown errors, so the mismatch case needs a hand-written test).

## Spec Confirmation and Design Decision (flagged, resolved)

Spec (`calc-unified-spec.md:1507-1510`, §"Special Values"):
```
- Arithmetic: `NaN + x` → `NaN`, `NaN * 0` → `NaN`
- Comparisons: `NaN == NaN` → `false`, `NaN != NaN` → `true`, `NaN < 5` → `false`
- Statistics: `mean [1, NaN, 3]` → `NaN` (use `nanmean` to skip NaN values)
- Units: NaN preserves its unit — `NaN m + 5 m` → `NaN m`
```
Engineering design (`calc-engineering-design.md:~810-828`, operator-dispatch pseudocode) lists
"if either is NaN: propagate NaN (with unit from non-NaN side)" as step 2, **before** step 4's
unit-dimension check. Read literally that ordering would suppress a unit mismatch for a NaN
operand — i.e., today's (buggy) behavior — which is why behavior #2 in the task
(`NaN m + 5 s` → `UnitMismatch`) is not, strictly, spelled out by either document for the
incompatible-unit case.

**Resolution (adopted for this plan):** the task's own prescription — "propagate the operand
unit via `left.Unit ?? right.Unit`" AND "run the unit-compatibility check" — is only
simultaneously satisfiable by running the full compatibility check **when both operands carry a
unit**, and adopting whichever unit is present (no check) **when only one side does**. This
satisfies all four task behaviors and both spec lines without contradiction:
- `NaN m + 5 m` → both units, compatible → `NaN m` (spec §1510, behavior #1).
- `NaN m + 5 s` → both units, incompatible → `UnitMismatch` (behavior #2).
- `NaN * 5 m` → one side (`5 m`) has a unit → adopt it, no check → `NaN m` (behavior #3).
- `NaN + 5 m` / `5 m + NaN` → one side bare → adopt `m`, no check → `NaN m` (spec §1507's
  blanket `NaN + x → NaN` still holds, now unit-annotated).

This is a genuine design decision beyond the literal words of either document (the task author
evidently anticipated it, given the exact phrasing chosen) — it is called out here rather than
silently assumed, per the pipeline's instruction to resolve open questions and document the
reasoning. If a reviewer later disagrees, the single point of change is the `AdditiveNaNUnit`
helper below.

## Implementation Steps

Ordered smallest blast radius first: site 1 is the only site with observable behavior change;
sites 2/3 are structural parity with no behavior change (elements are always dimensionless
today); tests and golden corpus close out the slice.

### Step 1: Fix the scalar `EvaluateBinary` NaN short-circuit (the live bug)

**Rationale:** this is the only site whose fix changes observable output for behaviors #1-#4;
it is self-contained inside `Evaluator.cs` and reuses `UnitArithmetic`/`TemperatureRules`
unchanged, so it carries no risk to unrelated code paths.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Site 1 (~line 1733): compute and stamp the NaN result's unit via a new `CombineNaNUnit` helper (+ `AdditiveNaNUnit`/`MultiplicativeNaNUnit` sub-helpers) instead of returning a bare `NaNValue`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add `[Theory]` cases for NaN-with-unit value results and NaN-with-incompatible-unit errors. |

#### Current Code

`src/Calc.Core/Evaluation/Evaluator.cs:1724-1736`:
```csharp
        // NaN dominates arithmetic: any arithmetic operator with a NaN operand yields
        // NaN, regardless of the other operand. This runs BEFORE the division and modulo
        // zero-guards so `NaN / 0` → NaN (IEEE: an operand that is already not-a-number
        // has no division to reject). Relational operators are handled above with their
        // own IEEE rules, so they never reach here.
        if (left is NaNValue || right is NaNValue)
        {
            return new NaNValue();
        }
```

#### New Code

```csharp
        // NaN dominates arithmetic: any arithmetic operator with a NaN operand yields
        // NaN, regardless of the other operand. This runs BEFORE the division and modulo
        // zero-guards so `NaN / 0` → NaN (IEEE: an operand that is already not-a-number
        // has no division to reject). Relational operators are handled above with their
        // own IEEE rules, so they never reach here.
        //
        // P2-015: the result unit is no longer dropped. CombineNaNUnit mirrors the
        // per-operator unit combination the non-NaN branches below use, so a NaN operand
        // never silently drops a unit (spec §12/§"Special Values") and a genuine
        // incompatible-unit combination still raises UnitMismatch (e.g. `NaN m + 5 s`).
        if (left is NaNValue || right is NaNValue)
        {
            return new NaNValue { Unit = CombineNaNUnit(left, right, node.Op, node.OperatorSpan) };
        }
```

New private helpers, placed after `WarnIfUnderflow`/`IsZeroMagnitude` (existing private helper
cluster near line ~1900-1910):

```csharp
    // P2-015: the unit a NaN-dominated binary result carries. Mirrors the per-operator unit
    // combination of the non-NaN branches above so a NaN operand never silently drops a unit
    // nor suppresses a genuine UnitMismatch.
    //   - Additive (+/-): result adopts left.Unit ?? right.Unit. The full additive
    //     compatibility check (including the temperature rules) only runs when BOTH operands
    //     carry a unit — CombineAdditive itself treats "one side null" as an unconditional
    //     mismatch, which would wrongly reject `NaN + 5 m` (spec: NaN + x → NaN, §"Special
    //     Values"). See AdditiveNaNUnit.
    //   - Multiplicative (*): combine dimension vectors exactly like the non-NaN '*' path,
    //     including the absolute-temperature scaling rejection.
    //   - Div: same CombineMultiplicative call the non-NaN Div path uses (sign: -1); this
    //     runs before the divisor is inspected, so `NaN / 0` still short-circuits to NaN
    //     here rather than reaching the DivisionByZero guard.
    //   - Pow: mirrors the non-NaN unit check via CombinePower, unless the exponent itself is
    //     NaN (an exponent value cannot be extracted from a NaN operand).
    //   - Mod (and anything else): unit-dropping, matching the non-NaN Modulo path, which
    //     also keeps `NaN % 0 → NaN` rather than reaching the modulo-by-zero guard.
    private UnitDimension? CombineNaNUnit(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan) => op switch
    {
        BinaryOperator.Add or BinaryOperator.Sub =>
            AdditiveNaNUnit(left.Unit, right.Unit, op == BinaryOperator.Add, operatorSpan),
        BinaryOperator.Mul => MultiplicativeNaNUnit(left.Unit, right.Unit, operatorSpan),
        BinaryOperator.Div => Units.UnitArithmetic.CombineMultiplicative(
            left.Unit, right.Unit, sign: -1, operatorSpan, _units).Unit,
        BinaryOperator.Pow => right is NaNValue
            ? null
            : Units.UnitArithmetic.CombinePower(
                left.Unit, right.Unit, ToDecimalOperand(right, operatorSpan), operatorSpan),
        _ => null, // Mod (and any future arithmetic operator): unit-dropping.
    };

    // Additive result unit for a NaN operand (see CombineNaNUnit remarks). A mismatch is
    // only checked when BOTH sides carry a unit; a bare NaN adopts whichever unit the other
    // side has, so `NaN + 5 m` and `5 m + NaN` both succeed as `NaN m`.
    private UnitDimension? AdditiveNaNUnit(
        UnitDimension? left, UnitDimension? right, bool isAdd, SourceSpan operatorSpan)
    {
        if (left is null || right is null)
        {
            return left ?? right;
        }

        var tempAdd = Units.TemperatureRules.ApplyAdditive(left, right, isAdd, operatorSpan, _units);
        return tempAdd is { } t
            ? t.Unit
            : Units.UnitArithmetic.CombineAdditive(left, right, isAdd, operatorSpan).Unit;
    }

    // Multiplicative result unit for a NaN operand. Rejects scaling an absolute temperature,
    // matching the non-NaN '*' path (RejectIfScalingAbsolute throws or returns false; the
    // return value is discarded exactly as the non-NaN Mul branch above does).
    private UnitDimension? MultiplicativeNaNUnit(
        UnitDimension? left, UnitDimension? right, SourceSpan operatorSpan)
    {
        Units.TemperatureRules.RejectIfScalingAbsolute(left, right, operatorSpan);
        return Units.UnitArithmetic.CombineMultiplicative(
            left, right, sign: +1, operatorSpan, _units).Unit;
    }
```

#### Tests to Write FIRST (RED phase)

Add to `tests/Calc.Core.Tests/EvaluatorTests.cs`, near the existing P1-015 NaN block
(`Eval_ArithmeticWithNaN_PropagatesNaN`, line ~936):

```csharp
[Theory]
[InlineData("NaN m + 5 m", "NaN m")]
[InlineData("NaN m - 5 m", "NaN m")]
[InlineData("5 m + NaN", "NaN m")]     // bare NaN adopts the unit (spec §1507/§1510)
[InlineData("NaN + 5 m", "NaN m")]
[InlineData("NaN * 5 m", "NaN m")]     // behavior #3
[InlineData("5 m * NaN", "NaN m")]
[InlineData("NaN m * 3", "NaN m")]
[InlineData("1 km + NaN m", "NaN km")] // both units, compatible → adopts left (km)
public void Eval_NaNWithUnit_PreservesUnit(string src, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(src)));

[Theory]
[InlineData("NaN m + 5 s")]   // behavior #2
[InlineData("NaN m - 5 s")]
[InlineData("5 s + NaN m")]
public void Eval_NaNIncompatibleUnits_RaisesUnitMismatch(string src)
{
    var err = Assert.Throws<CalcError>(() => Evaluate(src));
    Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
    Assert.Contains("[L]", err.Message);
    Assert.Contains("[T]", err.Message);
}
```

(Exact assertion helper — `Evaluate(...)` / `ValueFormatter.Format(...)` — to match whichever
convention the surrounding `EvaluatorTests.cs` file already uses at that point; confirm during
RED by running the existing neighboring tests first.)

#### Impact on Existing Tests

- `EvaluatorTests.cs:936-947` (`Eval_ArithmeticWithNaN_PropagatesNaN`: `NaN + 5`, `NaN * 0`,
  `5 - NaN`, `NaN / 2`, `NaN / 0`, `NaN % 0`, `NaN ^ 2`, `2 ^ NaN`, `-NaN`) — all dimensionless
  operands, so `CombineNaNUnit` returns `null` in every arm and the result is still a bare
  `NaNValue`. No change required; must stay green.
- `EvaluatorTests.cs:1016-1023` (`Evaluate_StringWithNaNArithmetic_RaisesTypeError`) — the
  string type guard runs at lines 1698-1708, strictly before the NaN short-circuit at 1733;
  unaffected.
- `EvaluatorTests.cs:1352-1355` (`Eval_NaNVsUnit_StaysFalse`, `NaN < 5 m` → `false`) — routed
  through `EvaluateRelational` (line 2717), a different method entirely; unaffected.
- `EvaluatorTests.cs:1312-1315` (`Convert_VectorWithNaN_PropagatesNaNElementwise`) — unit
  conversion path, not binary arithmetic; unaffected.
- No existing test asserts `NaN <unit> + <value> <unit>` → bare `NaN` (confirmed by
  `grep -n "NaN" tests/Calc.Core.Tests/EvaluatorTests.cs` and `docs/golden/examples.md`) — this
  is purely additive behavior with nothing to rewrite.

### Step 2: Fix `ApplyScalarBinary` and `ApplyElementBinary` for structural parity

**Rationale:** these two static per-element helpers are called with already-dimensionless
elements today (the container computes and stamps the unit before delegating), so this step
changes no observable behavior — it exists purely so all three NaN short-circuits follow the
identical `Unit = left.Unit ?? right.Unit` shape, keeping the codebase consistent and ready for
per-element units (tracked separately as P3-019). Ordered after Step 1 because it has zero
observable effect and is trivial to verify once Step 1's pattern is settled.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Site 2 (`ApplyScalarBinary`, ~line 1973) and Site 3 (`ApplyElementBinary`, ~line 2339): propagate `left.Unit ?? right.Unit` instead of returning a bare `NaNValue`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add one regression test locking that a container unit survives a NaN element through the dotted/vector path. |

#### Current Code

`src/Calc.Core/Evaluation/Evaluator.cs:1972-1976` (`ApplyScalarBinary`):
```csharp
        // NaN dominance, mirroring EvaluateBinary so a NaN element propagates per element.
        if (left is NaNValue || right is NaNValue)
        {
            return new NaNValue();
        }
```

`src/Calc.Core/Evaluation/Evaluator.cs:2339-2342` (`ApplyElementBinary`):
```csharp
        if (left is NaNValue || right is NaNValue)
        {
            return new NaNValue();
        }
```

#### New Code

`ApplyScalarBinary`:
```csharp
        // NaN dominance, mirroring EvaluateBinary. Vector/matrix elements are dimensionless
        // (the shared unit lives on the container, which runs the unit-mismatch check before
        // delegating here), so left.Unit ?? right.Unit is null today; kept for structural
        // consistency with the scalar path and for future per-element units (P3-019).
        if (left is NaNValue || right is NaNValue)
        {
            return new NaNValue { Unit = left.Unit ?? right.Unit };
        }
```

`ApplyElementBinary`:
```csharp
        // NaN dominance, mirroring EvaluateBinary/ApplyScalarBinary — see the parity note
        // there. Elements reaching this method are dimensionless today.
        if (left is NaNValue || right is NaNValue)
        {
            return new NaNValue { Unit = left.Unit ?? right.Unit };
        }
```

#### Tests to Write FIRST (RED phase)

```csharp
[Fact]
public void Eval_VectorNaNElement_ContainerUnitSurvives()
{
    // Locks that the container-level unit (not the per-element short-circuit) governs
    // the result unit for a NaN element — Sites 2/3 stay a no-op parity change.
    Assert.Equal("[2, NaN, 4] m", ValueFormatter.Format(Evaluate("[1, NaN, 3] m + [1, 1, 1] m")));
}
```

(This is a regression lock, not a new behavior — it should already pass before Step 2's edit,
confirming Step 2 is a true no-op for today's inputs; it stays green after the edit too.)

#### Impact on Existing Tests

- `EvaluatorTests.cs` line ~1912 (`[1, NaN, 3] + [1,1,1] → [2, NaN, 4]`, dimensionless vector
  add) and line ~2329 (`[1, NaN, 3] .* [1,1,1] → [1, NaN, 3]`, dotted multiply) — both operate
  on dimensionless elements; `left.Unit ?? right.Unit` evaluates to `null`, identical to today's
  `new NaNValue()`. No change required.
- `docs/golden/examples.md:698` (`[NaN m, 5 m] .+ [1 m, 2 m] #=> [NaN, 7] m`) — the container
  (`EvaluateVectorBinary`/`CombineVectorElementwise`) already stamps `m` on the result before
  delegating to `ApplyElementBinary`, whose elements are dimensionless; unaffected.

### Step 3: Add golden corpus entries

**Rationale:** the task's definition of done explicitly requires a golden test for the
compatible-unit and incompatible-unit cases; ordered after Steps 1-2 so the values being locked
are already known-correct from the unit tests above.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add value-result rows to the existing `## NaN semantics` fenced block (line ~240-251). |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modify (generated) | Regenerate via `python3 scripts/gen-golden.py` — do not hand-edit. |
| `tests/Calc.Golden.Tests/NaNUnitGoldenTests.cs` | create | Hand-written golden tests for the error case and the `--format json` case, which the `#=>` generator cannot capture (errors throw rather than returning a value). |

#### Current Code

`docs/golden/examples.md:240-251`:
```
## NaN semantics (spec §"Special Values") — P1-015

```calc
NaN                              #=> NaN
NaN + 5                          #=> NaN
NaN * 0                          #=> NaN
5 - NaN                          #=> NaN
NaN == NaN                       #=> false
NaN != NaN                       #=> true
NaN < 5                          #=> false
NaN > 5                          #=> false
let missing = NaN; missing + 5   #=> NaN
```
```

#### New Code

Append inside the same fence (after `let missing = NaN; missing + 5   #=> NaN`):
```
NaN m + 5 m                      #=> NaN m
NaN * 5 m                        #=> NaN m
NaN + 5 m                        #=> NaN m
5 m + NaN                        #=> NaN m
```

New file `tests/Calc.Golden.Tests/NaNUnitGoldenTests.cs` (mirrors the shape of
`JsonOutputGoldenTests.cs`):
```csharp
using Calc.Core.Errors;
using Xunit;

namespace Calc.Golden.Tests;

/// <summary>
/// Locks the P2-015 NaN-with-unit behaviors that the `#=>` value-only golden generator
/// cannot capture: the incompatible-unit error, and the `--format json` unit key.
/// </summary>
public class NaNUnitGoldenTests
{
    [Fact]
    public void Golden_NaNIncompatibleUnits_RaisesUnitMismatch()
    {
        var err = Assert.Throws<CalcError>(() => CalcRunner.Evaluate("NaN m + 5 s"));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
    }

    [Fact]
    public void Golden_NaNUnit_JsonIncludesUnitKey()
    {
        var json = CalcRunner.EvaluateJson("NaN m + 5 m");
        Assert.Contains("\"unit\":\"m\"", json);
    }
}
```

#### Tests to Write FIRST (RED phase)

The two `[Fact]`s above ARE the RED-phase tests for this step (written before the golden
`#=>` rows are regenerated/verified).

#### Impact on Existing Tests

- `scripts/gen-golden.py --check` (pre-push/CI gate) will fail until
  `tests/Calc.Golden.Tests/golden-examples.tsv` is regenerated to match the new `#=>` rows —
  regenerate and commit both files together.
- No existing golden row changes value; this step is purely additive.

### Step 4: Add integration tests exercising the real binary

**Rationale:** the definition of done explicitly requires an integration test through the real
binary including `--format json`; ordered last since it is the highest-level (largest blast
radius in terms of what it exercises end-to-end) and depends on Steps 1-3 already being correct.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add three `[Fact]`s: text output, `--format json` output, and the incompatible-unit exit code. |

#### Current Code

Existing pattern (`CliTests.cs:24`):
```csharp
var result = RunCli("-e", expression);
```

#### New Code

```csharp
[Fact]
public void Cli_NaNUnit_TextFormat_PrintsUnit()
{
    var result = RunCli("-e", "NaN m + 5 m");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("NaN m", result.Stdout.Trim());
}

[Fact]
public void Cli_NaNUnit_JsonFormat_EmitsUnitKey()
{
    var result = RunCli("-e", "NaN m + 5 m", "--format", "json");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("\"value\":\"NaN\"", result.Stdout);
    Assert.Contains("\"unit\":\"m\"", result.Stdout);
}

[Fact]
public void Cli_NaNIncompatibleUnits_WritesStderrExit3()
{
    var result = RunCli("-e", "NaN m + 5 s");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("unit-mismatch", result.Stderr);
}
```

(Match `RunCli`'s exact signature/return shape as used elsewhere in `CliTests.cs` — confirm the
member names `ExitCode`/`Stdout`/`Stderr` against the surrounding tests before writing, since
this plan approximates them from the existing call-site convention.)

#### Impact on Existing Tests

None — purely additive `[Fact]`s.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_ArithmeticWithNaN_PropagatesNaN` | none | verify stays green (dimensionless operands) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_StringWithNaNArithmetic_RaisesTypeError` | none | verify stays green (guard precedes NaN check) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_NaNVsUnit_StaysFalse` | none | verify stays green (different code path) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Convert_VectorWithNaN_PropagatesNaNElementwise` | none | verify stays green (conversion path, not arithmetic) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | vector/dotted NaN tests (~1912, ~2329) | none | verify stays green (dimensionless elements) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_NaNWithUnit_PreservesUnit` (new) | new | add — behaviors #1, #3 |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_NaNIncompatibleUnits_RaisesUnitMismatch` (new) | new | add — behavior #2 |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_VectorNaNElement_ContainerUnitSurvives` (new) | new | add — Step 2 regression lock |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | additive | regenerate via `scripts/gen-golden.py` after editing `examples.md` |
| `tests/Calc.Golden.Tests/NaNUnitGoldenTests.cs` (new file) | `Golden_NaNIncompatibleUnits_RaisesUnitMismatch`, `Golden_NaNUnit_JsonIncludesUnitKey` | new | add — behaviors #2, #4 (error/JSON not capturable by `#=>` generator) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_NaNUnit_TextFormat_PrintsUnit`, `Cli_NaNUnit_JsonFormat_EmitsUnitKey`, `Cli_NaNIncompatibleUnits_WritesStderrExit3` | new | add — DoD "integration test exercises the real binary including `--format json`" |

## Risks and Edge Cases

- **Design decision: bare `NaN + 5 m` must NOT error.** Naively calling
  `UnitArithmetic.CombineAdditive(null, m, ...)` for a one-sided-unit NaN expression would throw
  `UnitMismatch` (it treats "exactly one side null" as an unconditional error), contradicting
  spec §1507's blanket `NaN + x → NaN`. **Mitigation:** `AdditiveNaNUnit` special-cases
  "either side null" to return `left ?? right` without calling `CombineAdditive`, only invoking
  the full check (and `TemperatureRules.ApplyAdditive`) when both sides carry a unit. Locked by
  the `5 m + NaN` / `NaN + 5 m` test rows.
- **`NaN degC + 5 degC` (both absolute temperatures).** Both units present →
  `TemperatureRules.ApplyAdditive` runs → throws `UnitMismatch("cannot add two absolute
  temperatures")`, consistent with `20 degC + 20 degC` today. This is new behavior (was
  previously a silently-succeeding bare NaN) but dimensionally correct and consistent with the
  non-NaN path. Documented here; not separately tested (covered implicitly by the "both units →
  full check" branch already tested via `NaN m + 5 s`).
- **`NaN degC * 5`.** `MultiplicativeNaNUnit` calls `RejectIfScalingAbsolute` → throws,
  consistent with `20 degC * 2` today. New but correct; not separately tested (same reasoning).
- **`NaN m / 5 s` → `NaN m/s`; `NaN / 5 m` → `NaN 1/m`; `NaN m * NaN s` → `NaN m*s`.**
  `CombineMultiplicative` combines dimension vectors regardless of which operand is NaN; display
  spelling comes from the existing `UnitNaming` compound-name logic. Dimensionally sound, new
  behavior, not required by any of the four task behaviors — left uncovered by a dedicated test
  but not expected to regress since it reuses the exact non-NaN helper.
- **`NaN m ^ 2` → `NaN m^2`; `NaN m ^ 2.5` → `UnitMismatch`.** `CombinePower` runs when the
  exponent is a concrete (non-NaN) value; a fractional exponent on a unit-bearing base throws,
  matching `(10 m) ^ 2.5` today (`EvaluatorTests.cs:1156-1163`). The `right is NaNValue → null`
  guard in `CombineNaNUnit` prevents `x ^ NaN` from calling `ToDecimalOperand(NaN)`, which would
  otherwise throw the programmer-bug `InvalidOperationException`.
- **`NaN m % 3 m` → bare `NaN` (unit dropped).** Matches the pre-existing (out-of-scope)
  unit-dropping behavior of non-NaN `Modulo` (`5 m % 3 m` also drops the unit today). Not
  introduced or worsened by this change; explicitly out of scope for P2-015.
- **`NaN + 3i` / `NaN m + 3i` (complex operand alongside NaN).** The NaN short-circuit at site 1
  still runs before the complex branch (line 1738), so `ToComplex(NaN)` is never reached.
  `AdditiveNaNUnit(m, null)` → adopts `m` → `NaN m`, since the complex literal `3i` is
  dimensionless. No regression to NaN-dominates-over-complex ordering.
- **Unary negation `-NaN m`.** Already correct today (`NegatePreservingUnit`,
  `Evaluator.cs:1525-1547`, does `negated with { Unit = operand.Unit }` for NaN) — out of scope,
  no change, verified unaffected.
- **Discarding `RejectIfScalingAbsolute`'s `bool` return.** Mirrors the existing non-NaN call at
  line 1849 exactly (statement-position call, return value discarded); produces no new analyzer
  warning, matching the "no build warnings" DoD item.
- **`Calc.Core` I/O boundary.** All new code lives inside `Evaluator.cs` and calls only existing
  `Calc.Core.Units` helpers; no new namespace, no I/O, no filesystem/console dependency
  introduced. Boundary is respected.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "NaN m + 5 m"
# expected: NaN m   (currently: NaN, unit silently dropped)
```

Additional behavior verification:
```bash
dotnet run --project src/Calc.Cli -- -e "NaN m + 5 s"          # exit 3, stderr: unit-mismatch
dotnet run --project src/Calc.Cli -- -e "NaN * 5 m"            # NaN m
dotnet run --project src/Calc.Cli -- -e "NaN m + 5 m" --format json   # ..."unit":"m"...
```
