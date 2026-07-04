# Implementation Plan: P3-022

## Overview
Fix `EvaluateElementwise` (the dotted `.+ .- .* ./` dispatch path in `Evaluator.cs`) so that
vector⊕vector and vector⊕scalar elementwise arithmetic compute and attach a container-level
result unit via `UnitArithmetic.CombineAdditive`/`CombineMultiplicative`, mirroring what the
non-dotted `EvaluateVectorBinary` path already does. Today `[1 m, 2 m] .+ [3 m, 4 m]` silently
drops the unit and returns `[4, 6]`; after this fix it returns `[4, 6] m`.

## Task Details
- **ID:** P3-022
- **Title:** Preserve container unit through elementwise `.+ .- .* ./` operators
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-007 | Matrix multiply and elementwise operators (`.* ./ .^ .+ .-`) | done |
| P3-018 | Unit-aware statistics and elementwise vector ops (non-dotted `+ - * /`) | done |

`P2-015` ("Preserve unit and unit-mismatch checking when a NaN operand appears in binary
arithmetic") is a *sibling* bug referenced in the task's scope text, not a dependency. It is
still `status: backlog` with no plan/implementation yet. P3-022 does not depend on it: because
units live at the *container* level on `VectorValue`, computing the result unit once (in the
new helper below) makes behavior 5 (`[NaN m, 5 m] .+ [1 m, 2 m]` → `[NaN, 7] m`) pass without
touching `ApplyElementBinary`'s per-element `NaNValue` short-circuit at all — exactly how
`EvaluateVectorBinary` already masks the analogous issue for non-dotted `+`. This plan
deliberately leaves `ApplyElementBinary`'s NaN short-circuit (`Evaluator.cs:2250-2253`)
untouched; that remains P2-015's job.

## Codebase Findings (verified directly against source, not just the Plan agent's report)

- Units attach to the **container** (`VectorValue.Unit`), never to individual elements.
  `NormalizeVectorUnits` (`Evaluator.cs:2804-2880`) strips every element to a dimensionless
  magnitude at construction time and stores the shared unit once on the `VectorValue`
  (confirmed: `Assert.All(v.Elements, e => Assert.Null(e.Unit));` in
  `EvaluatorTests.cs:2442`). This is why the fix belongs at the container-combination level,
  not inside `ApplyElementBinary`.
- `MatrixValue.Unit` is **never set anywhere** in `src/` — matrices have no container-unit
  model at all. `EvaluateElementwise`'s matrix arm (`Evaluator.cs:2167-2182`) and
  `BroadcastMatrixScalar` are therefore **out of scope** for this task; no behavior/observable
  requires unit-bearing matrices, and inventing per-element matrix units is a separate,
  larger design question.
- The working template, `EvaluateVectorBinary` (`Evaluator.cs:1969-2055`), computes the
  container unit **once** via `Units.UnitArithmetic.CombineAdditive` for the vector⊕vector arm
  (lines 1995-1999) and again, anchored on the vector's unit, for the broadcast arm (lines
  2024-2041), then attaches it with `{ Unit = u }` on the returned `VectorValue`.
- The broken path, `EvaluateElementwise` (`Evaluator.cs:2161-2220`), routes dotted ops for
  `VectorValue`/`MatrixValue` operands. Its vector⊕vector arm (lines 2184-2199) and
  `BroadcastVectorScalar` (lines 2224-2240) build a `new VectorValue(...)` with **no unit
  logic at all** — confirmed by direct read, matching the Plan agent's report exactly.
- `ApplyElementBinary` (`Evaluator.cs:2246-2267`) is intentionally unit-*ignorant* — it
  operates on already-dimensionless magnitudes. It must **not** gain unit logic; the fix
  belongs one level up, in the container-combination code that wraps it.
- `UnitArithmetic.CombineAdditive` (`UnitArithmetic.cs:27-68`) — signature
  `(UnitDimension? Unit, decimal RightScaleFactor) CombineAdditive(UnitDimension? left, UnitDimension? right, bool isAdd, SourceSpan operatorSpan)`.
  Requires equal dimension vectors (raises `ErrorKind.UnitMismatch` otherwise, or on a
  unit/dimensionless mix); returns the **left** operand's unit and the factor to pre-scale the
  right magnitude into the left's scale.
- `UnitArithmetic.CombineMultiplicative` (`UnitArithmetic.cs:91-163`) — signature
  `(UnitDimension? Unit, decimal MagnitudeScaleFixup) CombineMultiplicative(UnitDimension? left, UnitDimension? right, int sign, SourceSpan operatorSpan, UnitRegistry? registry = null)`.
  `sign: +1` for multiply, `-1` for divide (there is no separate `CombineDivision` — this
  matches the scalar `/` path at `Evaluator.cs:1733-1734`, verified). When one side is `null`
  it returns the other's dimension unchanged (fixup `1m`); a magnitude fixup only appears on
  full dimension cancellation. Needs the `UnitRegistry` (`_units`, an instance field,
  `Evaluator.cs:60`) for derived-unit display-name normalization — this is why the vector⊕vector
  helper must become an **instance** method (or take `_units` as a parameter).
- `ScaleValue(CalcValue value, decimal factor)` (`Evaluator.cs:1526-1537`, `static`) applies a
  scale factor to a magnitude, guarding `NaNValue` is the caller's responsibility (its own body
  calls `ToDecimal`, which throws on `NaNValue` — confirmed by the existing guards at
  `Evaluator.cs:2005-2007` and `2036-2039` in `EvaluateVectorBinary`, which this plan mirrors).
- Both call sites of `EvaluateElementwise` (`Evaluator.cs:1640` inside `EvaluateBinary`, and
  `Evaluator.cs:2067` inside `EvaluateMatrixBinary`) are themselves instance methods, and
  `EvaluateElementwise` is only ever invoked with a **dotted** operator (`DotMul`, `DotDiv`,
  `DotPow`, `DotAdd`, `DotSub` — confirmed by the guard at `Evaluator.cs:1637-1638`), so
  dropping `static` from `EvaluateElementwise` requires zero call-site changes, and the new
  helper never needs to handle plain `Add`/`Sub`/`Mul`/`Div`.
- `BroadcastVectorScalar` (`Evaluator.cs:2224-2240`) is only called from
  `EvaluateElementwise`'s two broadcast arms (`Evaluator.cs:2207-2211`) — no other call sites.
- Existing test/placement conventions confirmed by direct read:
  - `tests/Calc.Core.Tests/EvaluatorTests.cs:2229-2303` — P3-007 dotted-elementwise tests
    (dimensionless only).
  - `tests/Calc.Core.Tests/EvaluatorTests.cs:2473-2524` — P3-018 tests for the exact same
    scenarios this task fixes, but for the **non-dotted** operators (`Evaluate_UnitElementwise_CarriesUnit`,
    `Evaluate_UnitElementwiseMismatch_RaisesUnitMismatch`, `Evaluate_UnitBroadcast_PreservesUnit`,
    `Evaluate_UnitBroadcast_CrossScale_PreScalesScalar`). This is the direct template for the
    new P3-022 tests, substituting dotted operators.
  - `tests/Calc.Integration.Tests/CliTests.cs:2495-2526` — P3-018's integration-test block,
    ending right before the P3-019 block at line 2528. New P3-022 integration tests are
    inserted here, in the same slot, for the same reason (same feature family: unit +
    elementwise vector arithmetic).
  - `docs/golden/examples.md:664-672` — the P3-018 golden block, confirming the `#=>` format
    and the convention that error/mismatch cases are never added to golden (they produce no
    stdout) — those stay in unit/integration tests only.
  - `docs/golden/examples.md:276` (`10 m / 5 s #=> 2.0 m/s`) and `:422` (`6 m^2 / 2 m #=> 3.0 m`)
    confirm the `X.0` decimal-display convention for exact-division results — used to derive
    the `./` golden/test expectation `[3.0, 4.0] m/s`.

## Implementation Steps

### Step 1: RED — pin all 5 behaviors as failing tests first
**Rationale:** TDD is mandatory (`docs/DEVELOPMENT_PHILOSOPHY.md`); this is the smallest
possible first move (test-only, zero source risk) and pins every acceptance behavior before
any implementation exists.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add `[Theory]` tests for unit-bearing dotted elementwise vector⊕vector, mismatch, and dimensionless-regression cases, inserted after the P3-018 block (after line 2524, before the `--- P4-001 ---` comment at line 2526). |

#### Tests to Write FIRST (RED phase)

```csharp
// P3-022: unit-aware dotted elementwise vector⊕vector (mirrors P3-018's non-dotted tests)

[Theory]
[InlineData("[1 m, 2 m] .+ [3 m, 4 m]", "[4, 6] m")]            // behavior 1 (observable)
[InlineData("[1 m, 2 m] .- [3 m, 4 m]", "[-2, -2] m")]          // behavior 2
[InlineData("[1 kg, 2 kg] .* [3, 4]", "[3, 8] kg")]             // behavior 3 (unit x dimensionless)
[InlineData("[6 m, 8 m] ./ [2 s, 2 s]", "[3.0, 4.0] m/s")]      // ./ combines units (m/s)
[InlineData("[1 km, 2 km] .+ [500 m, 500 m]", "[1.5, 2.5] km")] // right pre-scaled to left
[InlineData("[NaN m, 5 m] .+ [1 m, 2 m]", "[NaN, 7] m")]        // behavior 5 (NaN + unit)
public void Evaluate_UnitDottedElementwise_CarriesUnit(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Theory]
[InlineData("[1 m, 2 m] .+ [3 s, 4 s]")]   // behavior 4: dimension mismatch (m vs s)
[InlineData("[1 m, 2 m] .- [3, 4]")]        // unit vs dimensionless
public void Evaluate_UnitDottedElementwiseMismatch_RaisesUnitMismatch(string input)
{
    var error = Interpreter.TryRun(input).Error;
    Assert.NotNull(error);
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
}

// Regression guard: dimensionless dotted elementwise must be byte-identical to today
// (CombineAdditive/CombineMultiplicative(null, null) => (null, 1m), no unit attached).
[Theory]
[InlineData("[1,2,3] .+ [10,20,30]", "[11, 22, 33]")]
[InlineData("[1,2,3] .* [4,5,6]", "[4, 10, 18]")]
[InlineData("[1, NaN, 3] .* [1,1,1]", "[1, NaN, 3]")]
public void Evaluate_DimensionlessDottedElementwise_Unchanged(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

// P3-022 Step 3: unit-preserving/-checking scalar broadcast for dotted operators
// (consistency completion -- closes the analogous gap in BroadcastVectorScalar so the
// dotted broadcast path matches EvaluateVectorBinary's non-dotted broadcast exactly).
[Theory]
[InlineData("[1 kg, 2 kg] .* 3", "[3, 6] kg")]
[InlineData("[10 m, 20 m] .+ 5 m", "[15, 25] m")]
public void Evaluate_UnitDottedBroadcast_PreservesUnit(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Fact]
public void Evaluate_UnitDottedBroadcastBareScalar_RaisesUnitMismatch()
{
    var error = Interpreter.TryRun("[10 m, 20 m] .+ 5").Error;
    Assert.NotNull(error);
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
}
```

#### Impact on Existing Tests
- No existing test affected yet (this step only adds new, currently-failing tests).

---

### Step 2: Compute the container unit in the vector⊕vector dotted arm
**Rationale:** Smallest change that turns behaviors 1, 2, 3, 5 green. Confined to one method
arm plus one new private helper; both existing callers of `EvaluateElementwise` are already
instance methods, so removing `static` needs zero call-site edits.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Drop `static` from `EvaluateElementwise`; replace its vector⊕vector arm's inline loop with a call to a new `CombineVectorElementwise` instance helper that computes the container unit via `CombineAdditive`/`CombineMultiplicative` before delegating per-element work to `ApplyElementBinary`. |

#### Current Code

`Evaluator.cs:2161-2163` (signature):
```csharp
private static CalcValue EvaluateElementwise(
    CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan,
    bool complex = true, bool strict = false)
```

`Evaluator.cs:2184-2199` (vector⊕vector arm):
```csharp
            case (VectorValue lv, VectorValue rv):
                if (lv.Elements.Length != rv.Elements.Length)
                {
                    throw new CalcError(
                        ErrorKind.DimensionMismatch, operatorSpan,
                        $"cannot apply '{OperatorText(op)}' to vectors of length {lv.Elements.Length} and {rv.Elements.Length}",
                        hint: "elementwise operations require vectors of the same length");
                }

                var vBuilder = ImmutableArray.CreateBuilder<CalcValue>(lv.Elements.Length);
                for (var idx = 0; idx < lv.Elements.Length; idx++)
                {
                    vBuilder.Add(ApplyElementBinary(lv.Elements[idx], rv.Elements[idx], op, operatorSpan, complex, strict));
                }

                return new VectorValue(vBuilder.MoveToImmutable());
```

#### New Code

Signature, `static` dropped:
```csharp
private CalcValue EvaluateElementwise(
    CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan,
    bool complex = true, bool strict = false)
```

Vector⊕vector arm, delegating to the new helper:
```csharp
            case (VectorValue lv, VectorValue rv):
                if (lv.Elements.Length != rv.Elements.Length)
                {
                    throw new CalcError(
                        ErrorKind.DimensionMismatch, operatorSpan,
                        $"cannot apply '{OperatorText(op)}' to vectors of length {lv.Elements.Length} and {rv.Elements.Length}",
                        hint: "elementwise operations require vectors of the same length");
                }

                return CombineVectorElementwise(lv, rv, op, operatorSpan, complex, strict);
```

New private instance helper (placed directly after `EvaluateElementwise`, before
`BroadcastMatrixScalar`):
```csharp
    // P3-022: elementwise vector⊕vector for a DOTTED operator, computing the CONTAINER-level
    // result unit, mirroring EvaluateVectorBinary's non-dotted vv path (Evaluator.cs:1969-2014)
    // so dotted and non-dotted arithmetic share ONE unit-combination rule.
    //   .+ .-  -> CombineAdditive: equal dimensions required (UnitMismatch otherwise); result
    //             adopts the LEFT unit; right elements are pre-scaled to the left's scale.
    //   .* ./  -> CombineMultiplicative: exponent vectors add/subtract; derived-unit display
    //             normalization via the registry; a magnitude fix-up is folded in on full
    //             dimension cancellation (mirrors the scalar '*' path, Evaluator.cs:1824-1831).
    //   .^     -> unchanged, unit-less (unit-bearing base under .^ is out of scope here).
    private CalcValue CombineVectorElementwise(
        VectorValue lv, VectorValue rv, BinaryOperator op, SourceSpan operatorSpan,
        bool complex, bool strict)
    {
        UnitDimension? resultUnit = null;
        var rightFactor = 1m;      // additive: pre-scale right elements into the left's scale
        var magnitudeFixup = 1m;   // multiplicative: fold residual scale on full cancellation

        if (op is BinaryOperator.DotAdd or BinaryOperator.DotSub)
        {
            (resultUnit, rightFactor) = Units.UnitArithmetic.CombineAdditive(
                lv.Unit, rv.Unit, isAdd: op == BinaryOperator.DotAdd, operatorSpan);
        }
        else if (op is BinaryOperator.DotMul or BinaryOperator.DotDiv)
        {
            (resultUnit, magnitudeFixup) = Units.UnitArithmetic.CombineMultiplicative(
                lv.Unit, rv.Unit, sign: op == BinaryOperator.DotMul ? +1 : -1, operatorSpan, _units);
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(lv.Elements.Length);
        for (var i = 0; i < lv.Elements.Length; i++)
        {
            // NaN dominates regardless; skip scaling it (ToDecimal(NaN) would throw).
            var rightElem = rightFactor == 1m || rv.Elements[i] is NaNValue
                ? rv.Elements[i]
                : ScaleValue(rv.Elements[i], rightFactor);

            var elem = ApplyElementBinary(lv.Elements[i], rightElem, op, operatorSpan, complex, strict);

            if (magnitudeFixup != 1m && elem is not NaNValue)
            {
                elem = ScaleValue(elem, magnitudeFixup);
            }

            builder.Add(elem);
        }

        return resultUnit is { } u
            ? new VectorValue(builder.MoveToImmutable()) { Unit = u }
            : new VectorValue(builder.MoveToImmutable());
    }
```
`UnitDimension` is already imported (`using Calc.Core.Units;`, `Evaluator.cs:10`); no new
`using` needed.

#### Tests to Write FIRST (RED phase)
Covered by Step 1 (`Evaluate_UnitDottedElementwise_CarriesUnit`,
`Evaluate_UnitDottedElementwiseMismatch_RaisesUnitMismatch`,
`Evaluate_DimensionlessDottedElementwise_Unchanged`).

#### Impact on Existing Tests
- None break: dimensionless inputs route through `CombineAdditive(null, null)` /
  `CombineMultiplicative(null, null, ...)` → `(null, 1m)` → no unit attached, identical output
  to today. Verified against `EvaluatorTests.cs:2247-2258` (`Evaluate_Elementwise_ReturnsExpected`)
  and the FsCheck commutativity property at `EvaluatorTests.cs:2290-2303` — both dimensionless,
  unaffected.

---

### Step 3: Unit-preserving/-checking scalar broadcast for dotted operators
**Rationale:** `BroadcastVectorScalar` has the exact same gap as the vector⊕vector arm did
(confirmed by direct read: `Evaluator.cs:2224-2240` builds `new VectorValue(...)` with no unit
logic). None of the 5 required behaviors exercise this path directly, but behavior 4's framing
("no new gap is introduced") and the task's own scope note ("unlike the non-dotted vector `+`/`-`
path... which does call `CombineAdditive`") describe `EvaluateVectorBinary` as the reference
implementation for *all* of its arms, including broadcast. Leaving the dotted broadcast arm
fixed for vector⊕vector but still unit-dropping for vector⊕scalar would be an inconsistent,
partial fix and would leave exactly the kind of asymmetry the task was filed to close. This step
is ordered after Step 2 (larger, code-adjacent, still small blast radius) and before Step 4
(docs/golden, no source changes).

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `BroadcastVectorScalar`: for `.+`/`.-`, unit-check the scalar against the vector via `CombineAdditive` and pre-scale it; for `.*`/`./`, and for the additive result, carry the vector's unit onto the returned `VectorValue`. |

#### Current Code

`Evaluator.cs:2224-2240`:
```csharp
    private static CalcValue BroadcastVectorScalar(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan,
        bool complex = true, bool strict = false)
    {
        var (vector, scalar, vectorOnLeft) = left is VectorValue v
            ? (v, right, true)
            : ((VectorValue)right, left, false);

        var builder = ImmutableArray.CreateBuilder<CalcValue>(vector.Elements.Length);
        foreach (var element in vector.Elements)
        {
            var (l, r) = vectorOnLeft ? (element, scalar) : (scalar, element);
            builder.Add(ApplyElementBinary(l, r, op, operatorSpan, complex, strict));
        }

        return new VectorValue(builder.MoveToImmutable());
    }
```

#### New Code

```csharp
    // Broadcast a scalar across all elements of a vector for a dotted operator. P3-022:
    // .+ .- unit-check/pre-scale the scalar against the vector (mirrors
    // EvaluateVectorBinary's broadcast arm, Evaluator.cs:2024-2041); .* ./ carry the vector's
    // unit unchanged (a unit-bearing scalar under .* ./ is a known limitation deferred with
    // sort, matching the non-dotted '*' / '/' broadcast, P3-019).
    // complex/strict are threaded through to PowerElement for the P5-007 domain-error gate.
    private static CalcValue BroadcastVectorScalar(
        CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan,
        bool complex = true, bool strict = false)
    {
        var (vector, scalar, vectorOnLeft) = left is VectorValue v
            ? (v, right, true)
            : ((VectorValue)right, left, false);

        var effectiveScalar = scalar;
        if (op is BinaryOperator.DotAdd or BinaryOperator.DotSub)
        {
            var (_, scalarFactor) = Units.UnitArithmetic.CombineAdditive(
                vector.Unit, scalar.Unit, isAdd: op == BinaryOperator.DotAdd, operatorSpan);
            if (scalarFactor != 1m && scalar is not NaNValue)
            {
                effectiveScalar = ScaleValue(scalar, scalarFactor);
            }
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(vector.Elements.Length);
        foreach (var element in vector.Elements)
        {
            var (l, r) = vectorOnLeft ? (element, effectiveScalar) : (effectiveScalar, element);
            builder.Add(ApplyElementBinary(l, r, op, operatorSpan, complex, strict));
        }

        return vector.Unit is { } vu
            ? new VectorValue(builder.MoveToImmutable()) { Unit = vu }
            : new VectorValue(builder.MoveToImmutable());
    }
```
No signature change; stays `static` (no `_units` registry needed here — additive uses
`CombineAdditive`, multiplicative simply carries `vector.Unit` forward unchanged, exactly like
the non-dotted broadcast arm).

#### Tests to Write FIRST (RED phase)
Covered by Step 1 (`Evaluate_UnitDottedBroadcast_PreservesUnit`,
`Evaluate_UnitDottedBroadcastBareScalar_RaisesUnitMismatch`).

#### Impact on Existing Tests
- None: `BroadcastVectorScalar`'s only callers are `EvaluateElementwise`'s two broadcast arms
  (`Evaluator.cs:2207-2211`); all existing dotted-broadcast tests
  (`Evaluate_Elementwise_ReturnsExpected` includes `[1,2; 3,4] .^ 2` → matrix broadcast, a
  different method) use dimensionless vectors, which route through `CombineAdditive(null, null)`
  → `(null, 1m)` → `effectiveScalar == scalar`, byte-identical output.

---

### Step 4: Golden test, integration test, and verification
**Rationale:** Completeness contract (`docs/DEVELOPMENT_PHILOSOPHY.md`) — the golden corpus is
the spec's unfakeable oracle and the integration test exercises the real binary. Done last,
once the behavior is green, since it has no bearing on implementation correctness and touches
only docs/tests.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `docs/golden/examples.md` | modify | Add a new `## ... — P3-022` section with a ` ```calc ` fence of `#=>`-annotated examples, placed after the P3-019 section (end of file, before "Not yet evaluable"). |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` to resync from `examples.md` (never hand-edit). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a `// ─── P3-022 ───` block after the P3-018 block (after line 2526, before the P3-019 block at line 2528), exercising the real binary. |
| `CHANGELOG.md` | modify | Add an entry under Unreleased/next version noting the unit-drop fix (per Quality Gates: "CHANGELOG.md updated" before `/verify`). |

#### New Code

`docs/golden/examples.md`, new section appended after the existing P3-019 section (before
`## Not yet evaluable`):
```markdown
## Unit-bearing dotted elementwise operators (spec §6, §7) — P3-022

\`\`\`calc
[1 m, 2 m] .+ [3 m, 4 m]      #=> [4, 6] m
[5 m, 8 m] .- [3 m, 4 m]      #=> [2, 4] m
[1 kg, 2 kg] .* [3, 4]        #=> [3, 8] kg
[6 m, 8 m] ./ [2 s, 2 s]      #=> [3.0, 4.0] m/s
[NaN m, 5 m] .+ [1 m, 2 m]    #=> [NaN, 7] m
\`\`\`
```
(Real file uses plain triple-backtick fences, not escaped — shown escaped here only to nest
inside this plan's own fence.)

`tests/Calc.Integration.Tests/CliTests.cs`, new block inserted after line 2526:
```csharp
    // ─── P3-022: unit-bearing dotted elementwise operators ────────────────────

    [Theory]
    [InlineData("[1 m, 2 m] .+ [3 m, 4 m]", "[4, 6] m")]      // observable
    [InlineData("[1 kg, 2 kg] .* [3, 4]", "[3, 8] kg")]
    [InlineData("[6 m, 8 m] ./ [2 s, 2 s]", "[3.0, 4.0] m/s")]
    public void Cli_UnitDottedElementwise_Succeeds(string expr, string expected)
    {
        var result = RunCli("-e", expr);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, result.Stdout.Trim());
        Assert.Equal(string.Empty, result.Stderr.Trim());
    }

    [Fact]
    public void Cli_UnitDottedElementwiseMismatch_Exit3()
    {
        var result = RunCli("-e", "[1 m, 2 m] .+ [3 s, 4 s]");
        Assert.Equal(3, result.ExitCode);
        Assert.Contains("Error[unit-mismatch]", result.Stderr);
        Assert.Equal(string.Empty, result.Stdout.Trim());
    }
```

#### Tests to Write FIRST (RED phase)
The integration tests above (written before `docs/golden/examples.md` is updated); the golden
corpus check (`gen-golden.py --check`) will fail until `examples.md` is edited and the script
rerun — this is expected and self-resolving within this same step.

#### Impact on Existing Tests
- `scripts/gen-golden.py --check` (run in CI / pre-push) will fail until
  `golden-examples.tsv` is regenerated after editing `examples.md` — expected, fixed within
  this step by running `python3 scripts/gen-golden.py`.
- No other existing golden/integration test asserts the old (buggy) unit-dropping output, so
  nothing else needs updating.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|------------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_Elementwise_ReturnsExpected` (P3-007) | none | dimensionless only, unaffected |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `MatrixElementwiseMul_IsCommutative` (FsCheck) | none | dimensionless only, unaffected |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_ElementwiseShapeMismatch_RaisesDimensionMismatch` | none | length-check runs before unit combination |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_ElementwiseDivByZero_RaisesDivisionByZero` | none | dimensionless, unit combine happens before the per-element divide but doesn't change the div-by-zero path |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_ElementwiseOnScalars_RaisesType` | none | scalar-scalar never reaches `EvaluateElementwise`'s vector arm |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | *(new)* `Evaluate_UnitDottedElementwise_CarriesUnit` | new (RED→GREEN) | added in Step 1, satisfied by Step 2 |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | *(new)* `Evaluate_UnitDottedElementwiseMismatch_RaisesUnitMismatch` | new (RED→GREEN) | added in Step 1, satisfied by Step 2 |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | *(new)* `Evaluate_DimensionlessDottedElementwise_Unchanged` | new (regression guard) | added in Step 1, stays green throughout |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | *(new)* `Evaluate_UnitDottedBroadcast_PreservesUnit` | new (RED→GREEN) | added in Step 1, satisfied by Step 3 |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | *(new)* `Evaluate_UnitDottedBroadcastBareScalar_RaisesUnitMismatch` | new (RED→GREEN) | added in Step 1, satisfied by Step 3 |
| `tests/Calc.Integration.Tests/CliTests.cs` | P3-007 / P3-018 / P3-019 blocks | none | dimensionless or non-dotted, unaffected |
| `tests/Calc.Integration.Tests/CliTests.cs` | *(new)* `Cli_UnitDottedElementwise_Succeeds` / `Cli_UnitDottedElementwiseMismatch_Exit3` | new | added in Step 4 |
| `tests/Calc.Golden.Tests` (`golden-examples.tsv`) | generated from `examples.md` | new entries added | regenerate via `gen-golden.py` in Step 4 |

**Intentional behavior change (bug fix — no test currently pins the old, wrong output):**
`[1 m, 2 m] .+ [3 s, 4 s]` flips from a silent, wrong `[4, 6]` at exit 0 to
`Error[unit-mismatch]` at exit 3.

## Risks and Edge Cases

- **Risk:** `ScaleValue`/`ToDecimal` throws on `NaNValue` if a NaN element is scaled directly.
  → **Mitigation:** Guard `is NaNValue` before pre-scaling the right operand and before applying
  the multiplicative fixup, exactly mirroring the existing guards in `EvaluateVectorBinary`
  (`Evaluator.cs:2005-2007`, `2036-2039`).
- **Edge case:** `.^` (`DotPow`) must not gain unit logic — out of scope per the task title.
  → **Handling:** `CombineVectorElementwise` only branches on `DotAdd/DotSub/DotMul/DotDiv`;
  `DotPow` falls through with `resultUnit = null`, `rightFactor = 1m`, `magnitudeFixup = 1m` —
  current (unit-less) behavior for `.^` is preserved byte-for-byte.
- **Edge case:** Matrices flow through the same `EvaluateElementwise` dispatch but have no
  container-unit model (`MatrixValue.Unit` is never set anywhere in `src/`).
  → **Handling:** Leave `EvaluateElementwise`'s matrix arm and `BroadcastMatrixScalar`
  completely untouched. Unit-bearing matrices are a distinct, larger design question outside
  this task's scope/observable/behaviors.
- **Edge case:** Empty unit-bearing vectors, e.g. `[] .+ []`.
  → **Handling:** `NormalizeVectorUnits` returns an empty vector with `Unit = null`
  (`Evaluator.cs:2806-2821`), so `CombineAdditive(null, null)` → `(null, 1m)`; the length check
  (`0 == 0`) passes; result is `[]` with no unit. No special-case code needed.
- **Edge case:** Length mismatch must still be checked *before* unit combination (so a
  length-mismatched pair reports `DimensionMismatch`, not a confusing unit error even if units
  also happen to differ).
  → **Handling:** The existing length guard in `EvaluateElementwise`'s vector⊕vector arm stays
  first; `CombineVectorElementwise` is only called after it passes.
- **Edge case:** Multiplicative full-dimension-cancellation fix-up (e.g. inverse-unit vectors
  multiplying to dimensionless) must fold into each element's magnitude, not just the
  container.
  → **Handling:** `CombineVectorElementwise` applies `magnitudeFixup` per element via
  `ScaleValue` after `ApplyElementBinary`, mirroring the scalar `*` path
  (`Evaluator.cs:1824-1831`). All DoD/behavior cases in this task yield fixup `1m`, so the risk
  surface actually exercised by new tests is contained, but the code path is exercised
  correctly for future compound-unit cases too.
- **Risk:** Removing `static` from `EvaluateElementwise` breaks a call site.
  → **Mitigation:** Confirmed both call sites (`Evaluator.cs:1640`, `2067`) are already inside
  instance methods (`EvaluateBinary`, `EvaluateMatrixBinary`); no call-site edit needed. Calls
  from `EvaluateElementwise` to the still-`static` `ApplyElementBinary`/`BroadcastMatrixScalar`/
  `BroadcastVectorScalar` remain valid from an instance method.
- **Risk:** `Calc.Core` I/O boundary.
  → **Mitigation:** All edits are confined to `src/Calc.Core/Evaluation/Evaluator.cs`; no new
  dependency, no I/O introduced.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "[1 m, 2 m] .+ [3 m, 4 m]"
# expected: [4, 6] m
```
