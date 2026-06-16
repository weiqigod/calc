# Implementation Plan: P2-002

## Overview
Thread the unit (dimension) channel through the evaluator's binary (`+ - * / ^`) and
unary arithmetic paths so unit-bearing values combine per dimensional algebra: `+`/`-`
require equal dimensions (else `unit-mismatch`), `*`/`/` add/subtract dimension vectors,
`^` raises by an integer exponent, and fully-cancelled dimensions collapse to the
dimensionless result. Display names are reconstructed for compound results (`m*s`, `m/s`,
`m^2`) from the operands' own spellings (no named-derived-unit recognition yet — that is
P2-006).

## Task Details
- **ID:** P2-002
- **Title:** Unit arithmetic: dimensional checking for + - * / ^
- **Phase:** P2: Units and Conversion
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-001 | Unit foundation: dimension model, registry, and unit attachment parsing | done |

## Key Findings From Exploration

1. **Units are silently dropped today.** `10 m + 5 m` → `15`, `(5 m)^2` → `25`,
   `5 m * 3` → `15`, `3 m + 2 s` → `5`. The numeric magnitudes are already correct;
   only the `Unit` channel is lost. This slice is therefore **purely additive** to the
   evaluator — no existing numeric path changes, no golden/parse regressions.
2. **Parser already produces the exact AST shapes** this slice needs
   (`ParserTests.cs:912/957/968`): `(5 m)^2` → `BinaryOp(Pow, UnitAttachment(5,m), 2)`,
   `5 m * 3` → `BinaryOp(Mul, UnitAttachment(5,m), 3)`. No parser work.
3. **`UnitDimension` already has `Combine(other, sign)` and `Pow(int)`** (used by
   `BuildUnitDimension`), and `UnitRegistry.AreDimensionsCompatible(a,b)` /
   `ConversionFactor(from,to)`. The arithmetic helpers exist; only the *operator-level
   orchestration + display naming* is missing.
4. **`ValueFormatter.Format` already appends `value.Unit.DisplayName`** as a trailing
   suffix. So a compound result renders correctly the moment its `Unit.DisplayName` is set
   to e.g. `"m*s"`. The missing piece is producing that compound `DisplayName`.
5. **CLI already maps `UnitMismatch` (any non-`Parse` kind) → exit 3** (`Program.cs:77`).
   No CLI exit-code work; help text already documents units (a one-line mention of unit
   *arithmetic* will be added for the completeness contract).
6. **`CalcError` + `ErrorFormatter`** render a single message line plus an optional
   indented `hint:` line. The spec §6 multi-line `left:/right:` block is not modelled by
   the formatter; the behavior ("reporting left `[L]` and right `[T]` with the
   convert-first hint") is satisfied by folding the `[L]`/`[T]` dimension summaries into
   the **message** and the convert-first guidance into the **hint** (decision D2 below).
7. **No `Calc.Core` boundary risk** — all new code lives in `Calc.Core/Units` and
   `Calc.Core/Evaluation`, both already pure.

## Resolved Design Decisions (pipeline judgment — no user prompt)

- **D1 — Where unit logic lives.** New `static` helpers in `Calc.Core/Units`:
  `UnitArithmetic` (dimension combination + mismatch detection) and `UnitNaming`
  (compound `DisplayName` reconstruction). The `Evaluator` computes the numeric magnitude
  through its **existing** path, then asks `UnitArithmetic` for the result dimension and
  attaches it via `result with { Unit = … }`. Smallest blast radius; keeps the unit
  channel orthogonal to numeric dispatch and unit-testable in isolation.
- **D2 — Mismatch error shape.** `ErrorKind.UnitMismatch`, anchored at the operator span
  (col 5 for `3 m + 2 s`). Message: `cannot add length [L] and time [T]`
  (verb is "add" for `+`, "subtract" for `-`); hint: `convert compatible units before
  adding` / `… before subtracting`. The `[L]`/`[T]` bracket summaries come from a
  `UnitNaming.DimensionSummary` helper (engineering §6.2 base-symbol convention). This
  keeps the single-line+hint formatter unchanged while satisfying the behavior verbatim.
- **D3 — Display-name source.** Compound names are built from the **operands' own
  `DisplayName`s**, not canonical SI base names, so `10 km * 5 h` → `50 km*h` (spec §6.2:
  "the display name tracks the user's original unit choices"). For `+`/`-` the result
  adopts the **left** operand's unit verbatim (spec §6 "Mixed Unit Arithmetic": result
  adopts the left-hand unit).
- **D4 — Dimensionless collapse.** When `*`/`/` drives every base exponent to zero, the
  result `Unit` is set to `null` (the value prints bare, e.g. `10 m / 2 m` → `5`). The
  scale ratio is folded into the magnitude (see D6) so the number stays correct.
- **D5 — `^` requires a dimensionless integer exponent on a unit-bearing base.** A
  non-integer exponent on a unit base (`10 m ^ 2.5`) raises `ErrorKind.UnitMismatch`
  (a non-integer unit power is unrepresentable in the integer exponent vector). A
  unit-bearing exponent (`2 ^ (3 m)`) also raises `UnitMismatch` (exponent must be
  dimensionless). A dimensionless base with any exponent is unchanged (existing path).
- **D6 — Scale conversion for `+`/`-` and cancellation.** For `+`/`-`, after the
  compatibility check, if the operands' scales differ the **right** magnitude is converted
  to the left's scale before the existing numeric add/sub (so `1 km + 500 m` → `1.5 km`).
  For `*`/`/`, `Combine` already folds the scale ratio into the result `UnitDimension`'s
  `Scale`; on a full cancellation (D4) that residual scale ratio is multiplied into the
  magnitude so the bare number is exact. With the seeded `m/km/s/h` set this is reachable
  and tested; the broader catalog of compatible units lands in P2-006 (`ft`, `mph`, …) and
  conversion display in P2-005, but the *mechanism* ships here so those slices are
  formatting-only.
- **D7 — Unary negation preserves the unit.** `-(5 m)` → `-5 m`. The unary path attaches
  the operand's `Unit` to the negated value.
- **D8 — Integer vs scalar typing is preserved.** Attaching a unit never changes the
  numeric variant: `10 m + 5 m` stays `IntegerValue` carrying a `Unit`; `10 m / 5 s`
  is the usual division `ScalarValue` carrying a `Unit`. Only `with { Unit = … }` is
  applied to whatever variant the existing path returns.

## Implementation Steps

### Step 1: `UnitNaming` — compound display-name + dimension-summary helper
**Rationale:** Pure, leaf-level, zero dependencies on the evaluator. Building it first
gives Step 3 a ready naming/summary surface and is independently unit-testable (smallest
blast radius).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitNaming.cs` | create | Compound `DisplayName` reconstruction (`Multiply`/`Divide`/`Power`) and `[L]`-style `DimensionSummary`. |
| `tests/Calc.Core.Tests/Units/UnitNamingTests.cs` | create | Table-driven naming + summary tests (RED first). |

#### New Code (sketch)
```csharp
namespace Calc.Core.Units;

/// <summary>
/// Reconstructs compound unit display names from operand spellings (e.g. m*s, m/s,
/// m^2) and renders a bracketed base-dimension summary (e.g. [L], [T], [L/T^2]) for
/// mismatch diagnostics. Plain compound formatting only — named-derived-unit
/// recognition (N, J, …) lands with the catalog in P2-006.
/// </summary>
public static class UnitNaming
{
    /// <summary>Display name for a product: "<left>*<right>".</summary>
    public static string Multiply(string left, string right) => $"{left}*{right}";

    /// <summary>Display name for a quotient: "<left>/<right>".</summary>
    public static string Divide(string left, string right) => $"{left}/{right}";

    /// <summary>Display name for a power: "<base>^<n>" (n == 1 → "<base>").</summary>
    public static string Power(string baseName, int exponent) =>
        exponent == 1 ? baseName : $"{baseName}^{exponent}";

    /// <summary>
    /// A bracketed base-dimension summary like [L], [T], [L*T] or [L/T^2] for use in
    /// unit-mismatch messages. Uses the SI base symbols L M T I Θ N J A D (engineering
    /// §6.2). A fully-cancelled dimension renders as [1] (dimensionless).
    /// </summary>
    public static string DimensionSummary(in UnitDimension dim) { /* build from exponents */ }
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("m", "s", "m*s")]
[InlineData("km", "h", "km*h")]
public void Multiply_JoinsWithStar(string l, string r, string expected) =>
    Assert.Equal(expected, UnitNaming.Multiply(l, r));

[Theory]
[InlineData("m", "s", "m/s")]
public void Divide_JoinsWithSlash(string l, string r, string expected) =>
    Assert.Equal(expected, UnitNaming.Divide(l, r));

[Theory]
[InlineData("m", 2, "m^2")]
[InlineData("m", 1, "m")]            // ^1 collapses to the bare name
public void Power_AppendsExponentUnlessOne(string b, int n, string expected) =>
    Assert.Equal(expected, UnitNaming.Power(b, n));

// DimensionSummary: [L] for length, [T] for time, [L/T^2] for acceleration, [1] for none.
[Fact] public void DimensionSummary_Length_IsBracketL() => /* [L] */ ;
[Fact] public void DimensionSummary_Time_IsBracketT() => /* [T] */ ;
[Fact] public void DimensionSummary_Acceleration_IsBracketLOverT2() => /* [L/T^2] */ ;
[Fact] public void DimensionSummary_Dimensionless_IsBracketOne() => /* [1] */ ;
```

#### Impact on Existing Tests
- None — new file, new namespace member.

---

### Step 2: `UnitArithmetic` — operator-level dimension combination + mismatch detection
**Rationale:** Depends only on `UnitDimension`, `UnitRegistry`, `UnitNaming` (Step 1) and
`CalcError`. Encapsulates the whole §5.3 unit-checking contract behind one tested surface
*before* the evaluator wires it in (still no evaluator changes, so blast radius stays
tiny).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitArithmetic.cs` | create | `CombineAdditive`, `CombineMultiplicative`, `CombinePower` + a `UnitMismatch` factory. Returns `UnitDimension?` (null ⇒ dimensionless) or a `decimal` scale fix-up for the magnitude. |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | create | Table-driven dimension-algebra + mismatch tests (RED first). |

#### New Code (signatures)
```csharp
namespace Calc.Core.Units;

/// <summary>
/// Combines unit dimensions for the arithmetic operators (engineering §5.3). Pure —
/// no I/O. Returns the result dimension (null ⇒ dimensionless) and any scale fix-up
/// that the caller must fold into the numeric magnitude. Raises
/// <see cref="CalcError"/> with <see cref="ErrorKind.UnitMismatch"/> for incompatible
/// operands, anchored at the operator span supplied by the caller.
/// </summary>
public static class UnitArithmetic
{
    /// <summary>
    /// + / - : requires equal dimension vectors. Returns the LEFT unit (result adopts
    /// the left-hand unit, spec §6) plus the factor that converts the RIGHT magnitude
    /// to the left's scale (1 when scales already match). <paramref name="isAdd"/>
    /// only flavours the mismatch message/hint.
    /// </summary>
    public static (UnitDimension? Unit, decimal RightScaleFactor) CombineAdditive(
        UnitDimension? left, UnitDimension? right, bool isAdd, SourceSpan operatorSpan);

    /// <summary>
    /// * (sign +1) / / (sign -1): add/subtract exponent vectors. Returns the combined
    /// dimension with a reconstructed compound DisplayName, OR (null unit, scaleFixup)
    /// when every exponent cancels to zero — in which case the residual scale ratio is
    /// returned so the caller folds it into the magnitude.
    /// </summary>
    public static (UnitDimension? Unit, decimal MagnitudeScaleFixup) CombineMultiplicative(
        UnitDimension? left, UnitDimension? right, int sign, SourceSpan operatorSpan);

    /// <summary>
    /// ^ : a unit-bearing base requires a dimensionless INTEGER exponent. Returns the
    /// base dimension raised to <paramref name="exponent"/> with a reconstructed
    /// DisplayName, or null when the base is dimensionless. Raises UnitMismatch when
    /// the base carries a unit and the exponent is non-integer, or when the exponent
    /// itself carries a unit.
    /// </summary>
    public static UnitDimension? CombinePower(
        UnitDimension? baseUnit, UnitDimension? exponentUnit, decimal exponentValue,
        SourceSpan operatorSpan);
}
```

Mismatch factory (mirrors existing `CalcError` style, message+hint per D2):
```csharp
throw new CalcError(
    ErrorKind.UnitMismatch, operatorSpan,
    $"cannot {(isAdd ? "add" : "subtract")} {LeftCat} {LeftSummary} and {RightCat} {RightSummary}",
    hint: $"convert compatible units before {(isAdd ? "adding" : "subtracting")}");
```
(`LeftCat`/`RightCat` use a small dimension→category map — `length`, `time`, … — falling
back to the bracket summary alone for compound/uncategorised dimensions; `[L]`/`[T]` are
always present so the behavior's "reporting left [L] and right [T]" holds.)

#### Tests to Write FIRST (RED phase)
```csharp
// --- multiplicative: exponent vectors add/subtract ---
[Fact] public void Multiplicative_MetreTimesSecond_IsLengthTime()  // {L:1,T:1}, name "m*s"
[Fact] public void Multiplicative_MetreOverSecond_IsLengthPerTime() // {L:1,T:-1}, name "m/s"
[Fact] public void Multiplicative_MetreOverMetre_CancelsToDimensionless() // null unit, fixup 1
[Fact] public void Multiplicative_ScalarTimesUnit_KeepsUnit()       // null × m → m (D... handled in evaluator wrap)

// --- additive: equal dims required ---
[Fact] public void Additive_SameUnit_AdoptsLeft_FactorOne()         // m + m → (m, 1)
[Fact] public void Additive_KmPlusM_AdoptsLeftConvertsRight()       // km + m → (km, 1/1000)
[Fact] public void Additive_Incompatible_RaisesUnitMismatch()       // m + s → throws
[Fact] public void Additive_Mismatch_MessageNamesBracketLAndT()     // "[L]" and "[T]" present
[Fact] public void Additive_Mismatch_HintIsConvertFirst()           // hint contains "convert"
[Fact] public void Additive_Mismatch_AnchoredAtOperatorSpan()       // span == supplied

// --- power ---
[Fact] public void Power_UnitBaseIntegerExponent_MultipliesExponents() // (m)^2 → {L:2}, "m^2"
[Fact] public void Power_UnitBaseFractionalExponent_RaisesUnitMismatch() // (m)^2.5 throws
[Fact] public void Power_UnitExponent_RaisesUnitMismatch()             // 2 ^ (3 m) throws
[Fact] public void Power_DimensionlessBase_ReturnsNull()              // 2 ^ 3 → null
```

#### Impact on Existing Tests
- None — new file, new namespace member.

---

### Step 3: Wire the unit channel into `Evaluator` arithmetic
**Rationale:** The integration point. It depends on Steps 1–2 and is where existing
behaviour could regress, so it goes last. The change is additive: each operator path
returns its numeric value as today, then attaches the combined unit.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | After computing the magnitude in `EvaluateBinary`, combine units via `UnitArithmetic`; fold scale fix-ups into the magnitude; attach `Unit`. Preserve the unit in `EvaluateUnary` negation. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add unit-arithmetic evaluator tests (RED first). |

#### Current Code (the additive/mul/div/pow tail of `EvaluateBinary`, lines ~576–633)
```csharp
        // Division is never integer division: it always yields a decimal scalar.
        if (node.Op == BinaryOperator.Div)
        {
            var divisor = ToDecimalOperand(right, node.OperatorSpan);
            if (divisor == 0m) { /* throw division_by_zero */ }
            return new ScalarValue(ToDecimalOperand(left, node.OperatorSpan) / divisor, IsFloat: true);
        }
        // … Mod / Pow / Add-Sub-Mul integer & decimal paths …
        return new ScalarValue(DecimalArithmeticChecked(
            ToDecimalOperand(left, node.OperatorSpan),
            ToDecimalOperand(right, node.OperatorSpan),
            node.Op, node.OperatorSpan));
```

#### New Code (approach)
Wrap the existing arithmetic result with the unit channel. Concretely, introduce a small
private seam so each numeric path stays intact and the unit attaches once at the end:

```csharp
// Compute the unitless numeric result through the existing path, then attach the
// combined unit. Only +, -, *, /, ^ carry units; %, relational, logical do not
// (a unit operand to % is left dimensionless this slice — matches "only the unit
// channel is new", and % on units is out of P2-002 scope).
private CalcValue AttachUnit(CalcValue numeric, BinaryOp node, CalcValue left, CalcValue right)
{
    var lu = left.Unit;
    var ru = right.Unit;
    if (lu is null && ru is null) return numeric;            // fast path: dimensionless

    switch (node.Op)
    {
        case BinaryOperator.Add or BinaryOperator.Sub:
        {
            var (unit, rightFactor) = UnitArithmetic.CombineAdditive(
                lu, ru, isAdd: node.Op == BinaryOperator.Add, node.OperatorSpan);
            // rightFactor folds a scale difference into the magnitude BEFORE the add;
            // handled by re-deriving the magnitude in the additive helper path (below).
            return numeric with { Unit = unit };
        }
        case BinaryOperator.Mul or BinaryOperator.Div:
        {
            var sign = node.Op == BinaryOperator.Mul ? 1 : -1;
            var (unit, fixup) = UnitArithmetic.CombineMultiplicative(lu, ru, sign, node.OperatorSpan);
            return ApplyScale(numeric, fixup) with { Unit = unit };
        }
        case BinaryOperator.Pow:
        {
            var unit = UnitArithmetic.CombinePower(lu, ru, ToDecimal(right), node.OperatorSpan);
            return numeric with { Unit = unit };
        }
        default:
            return numeric;   // %, etc. — no unit channel this slice
    }
}
```

Refinement for the additive scale-difference case (D6): because the existing numeric
path adds *raw* magnitudes, the `+`/`-` branch must pre-scale the right magnitude when the
units share a dimension but differ in scale. The plan implements this by computing the
additive unit + right-scale-factor **before** the numeric op and, when the factor ≠ 1,
substituting a scaled right operand into the existing decimal add/sub. For the slice's
seeded units the only differing-scale compatible pairs are `m/km` and `s/h`; same-unit
addition (all task observables) keeps `rightFactor == 1` and reuses the integer path
untouched, so `10 m + 5 m` stays an `IntegerValue` with `Unit = m`.

`ApplyScale(numeric, fixup)` multiplies the magnitude by `fixup` (used only on full `*`/`/`
cancellation, where `fixup` carries the residual scale ratio, e.g. `10 km / 2 km` →
magnitude × 1, result `5`); when `fixup == 1` it returns `numeric` unchanged so integer
typing is preserved.

The wiring inserts a single call: each of the Div / Pow / Mod-free Mul / Add-Sub-Mul
return sites is routed through `AttachUnit(result, node, left, right)` (or, for the
additive scale case, the magnitude is computed from the pre-scaled operands first).
Unary negation gains: `return (negated) with { Unit = operand.Unit };`.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("10 m + 5 m", "15 m")]
[InlineData("10 m * 5 s", "50 m*s")]
[InlineData("10 m / 5 s", "2 m/s")]
[InlineData("(5 m)^2",    "25 m^2")]
[InlineData("10 m / 2 m", "5")]          // dimensionless collapse
[InlineData("5 m * 3",    "15 m")]       // scalar scales magnitude, unit unchanged
[InlineData("3 * 5 m",    "15 m")]       // scalar on the left
[InlineData("-(5 m)",     "-5 m")]       // unary negation preserves unit
public void Eval_UnitArithmetic_FormatsWithUnit(string src, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(src)));

[Theory]
[InlineData("3 m + 2 s")]
[InlineData("3 m - 2 s")]
public void Eval_IncompatibleAddition_RaisesUnitMismatch(string src)
{
    var err = Assert.Throws<CalcError>(() => Evaluate(src));
    Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
    Assert.Equal(5, err.Span.Column);            // operator column
    Assert.Contains("[L]", err.Message);
    Assert.Contains("[T]", err.Message);
}

[Fact]
public void Eval_UnitBaseFractionalExponent_RaisesUnitMismatch()
{
    var err = Assert.Throws<CalcError>(() => Evaluate("10 m ^ 2.5"));
    Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
}

[Fact]
public void Eval_SameDimensionDifferentScale_ConvertsToLeft()  // 1 km + 500 m → "1.5 km"
{
    Assert.Equal("1.5 km", ValueFormatter.Format(Evaluate("1 km + 500 m")));
}

[Fact]
public void Eval_AdditionPreservesIntegerTyping()
{
    var v = Evaluate("10 m + 5 m");
    Assert.IsType<IntegerValue>(v);
    Assert.Equal("m", v.Unit!.Value.DisplayName);
}
```

#### Impact on Existing Tests
- `Eval_FiveMeters_PreservesValue` / `Evaluate_BareNumber_IsDimensionless` — unaffected
  (no arithmetic).
- All existing dimensionless arithmetic tests — unaffected: when both operands have
  `Unit == null` the fast path returns the numeric value verbatim (byte-for-byte the
  current behaviour).
- No existing test asserts a unit-stripping arithmetic result (verified by grep), so no
  assertions need updating.

---

### Step 4: Golden + integration coverage and help text (completeness contract)
**Rationale:** The observable, end-to-end proof. Goes after the core works so the golden
corpus and the real binary lock the behaviour. Touches docs/tests only.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a "Unit arithmetic (spec §6) — P2-002" `​```calc` fence with the five spec §6 examples + the scalar-scaling example, each `#=>` annotated. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` (CI runs `--check`; never hand-edited). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a P2-002 theory (arithmetic → stdout, exit 0) and a unit-mismatch fact (stderr `Error[unit-mismatch]`, exit 3, empty stdout). |
| `src/Calc.Cli/Program.cs` | modify | One-line help addition: arithmetic combines units (`10 m * 5 s → 50 m*s`; mismatched dimensions error). |

#### Golden cases to add (`docs/golden/examples.md`)
```calc
10 m + 5 m     #=> 15 m
10 m * 5 s     #=> 50 m*s
10 m / 5 s     #=> 2 m/s
(5 m)^2        #=> 25 m^2
10 m / 2 m     #=> 5
5 m * 3        #=> 15 m
```

#### Integration tests to add (`CliTests.cs`)
```csharp
[Theory]
[InlineData("10 m + 5 m", "15 m")]
[InlineData("10 m * 5 s", "50 m*s")]
[InlineData("10 m / 5 s", "2 m/s")]
[InlineData("(5 m)^2",    "25 m^2")]
[InlineData("10 m / 2 m", "5")]
public void Cli_UnitArithmetic_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_IncompatibleUnits_WritesStderrExit3()
{
    var result = RunCli("-e", "3 m + 2 s");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- `gen-golden.py --check` would FAIL until the TSV is regenerated → regenerate in this
  step (the pre-push/CI guard then passes).
- Help-text assertions (`Cli_Help_DocumentsUnitAttachment`) stay green — the added line is
  additive.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/Units/UnitNamingTests.cs` | (new) | new | write FIRST (Step 1) |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | (new) | new | write FIRST (Step 2) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_UnitArithmetic_*`, `Eval_IncompatibleAddition_*`, scale/typing | new | write FIRST (Step 3) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | `SpecExample_*` (data) | grows | regenerate via gen-golden.py (Step 4) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_UnitArithmetic_*`, `Cli_IncompatibleUnits_*` | new | write FIRST (Step 4) |
| all existing dimensionless arithmetic tests | — | none | none (fast path is byte-identical) |
| existing parser/unit-attachment tests | — | none | none (no parser/AST change) |

## Risks and Edge Cases
- **Risk: regressing dimensionless arithmetic.** → **Mitigation:** the `AttachUnit` fast
  path returns the numeric value unchanged when both operands are dimensionless; existing
  golden + evaluator tests guard byte-for-byte equality.
- **Risk: integer typing lost when a unit is attached.** → **Mitigation:** `with { Unit }`
  on the existing variant preserves `IntegerValue`/`ScalarValue`; explicit
  `Eval_AdditionPreservesIntegerTyping` test asserts `10 m + 5 m` stays `IntegerValue`.
- **Edge case: full dimension cancellation (`10 m / 2 m`).** → **Handling:** D4 sets
  `Unit = null` and folds the residual scale ratio into the magnitude; `ValueFormatter`
  then prints the bare number. Same-scale cancellation leaves the magnitude exact.
- **Edge case: same dimension, different scale (`1 km + 500 m`).** → **Handling:** D6
  converts the right magnitude to the left's scale before the add; result adopts the left
  unit (`1.5 km`). Same-unit addition keeps factor 1 and the integer path.
- **Edge case: `(5 m)^2` vs `5 m^2`.** → **Handling:** the parser already distinguishes
  them (ParserTests). `(5 m)^2` is `Pow(UnitAttachment, 2)` → `CombinePower` → `m^2`;
  `5 m^2` attaches the unit `m^2` directly (P2-001 path) — both render `25 m^2` /
  `5 m^2` respectively, which is correct.
- **Edge case: non-integer / unit-bearing exponent (`10 m ^ 2.5`, `2 ^ (3 m)`).** →
  **Handling:** D5 raises `UnitMismatch`.
- **Edge case: NaN/string/boolean/complex operands with units.** → **Handling:** those
  paths short-circuit *before* the arithmetic tail (NaN dominance, string/boolean type
  guards, complex promotion all run earlier in `EvaluateBinary`); `AttachUnit` is only
  reached on the numeric tail. Unit-bearing complex values are out of scope (spec §6
  "Complex Numbers with Units" is a later slice); a unit attached through complex
  arithmetic is not produced by this slice's paths.
- **Edge case: `%` (modulo) on unit operands.** → **Handling:** out of P2-002 scope; the
  `%` path is not routed through `AttachUnit`, so the result is dimensionless this slice
  (documented; revisited if a later slice specs unit modulo).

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
dotnet run --project src/Calc.Cli -- -e "10 m + 5 m"   # 15 m
dotnet run --project src/Calc.Cli -- -e "10 m * 5 s"   # 50 m*s
dotnet run --project src/Calc.Cli -- -e "10 m / 5 s"   # 2 m/s
dotnet run --project src/Calc.Cli -- -e "(5 m)^2"      # 25 m^2
dotnet run --project src/Calc.Cli -- -e "10 m / 2 m"   # 5
dotnet run --project src/Calc.Cli -- -e "3 m + 2 s"    # Error[unit-mismatch] ... ; exit 3
echo "exit: $?"
```
