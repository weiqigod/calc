# Implementation Plan: P4-008

## Overview
Complete `Calc.Core`'s JSON output for full spec §10 type coverage: add regression guards locking the already-working unit-bearing matrix/complex/NaN serialisation, and implement the genuinely-missing high-precision dual emission — when a decimal loses precision round-tripping through IEEE-754 double (~15 significant digits), emit a lossless `"repr"` string alongside the machine `"value"` number.

## Task Details
- **ID:** P4-008
- **Title:** JSON output completeness: unit-bearing matrices/complex and high-precision repr
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-020 | JSON output: vectors, matrices, samples | done |

## Key Architectural Decisions

1. **Repr is derived at format time, not stored on `JsonResultItem`.** The high-precision predicate is a pure function of `item.Value`. Computing it in `JsonValueFormatter` (which already owns value→JSON mapping) keeps `JsonResultItem`/`JsonRunResult` unchanged and avoids pushing precision logic into the interpreter. The envelope formatter (`JsonOutputFormatter.Format`) calls the new helpers — the single call site for JSON value emission.

2. **Repr applies to top-level scalars only.** The spec §10 repr example is a bare scalar. The JSON schema has no slot for per-element repr inside vectors/matrices, nor for complex `re`/`im` components. So `ReprOf` matches only a top-level `ScalarValue { IsFloat: true }`; collection/complex components keep precision-bounded formatting. This is a deliberate, documented limitation consistent with the schema.

3. **The machine `value` on the lossy branch is the double round-trip string, not the precision-truncated string.** Spec §10's machine value (`1.234...567`, ~16-17 sig digits) carries more digits than `--precision` (default 12). So when emitting `repr` + `value`, `value` is `((double)d).ToString("R")` — the lossless pair is precision-independent by design, matching spec intent. The normal (non-lossy) path is unchanged: it stays `FormatValue` at `precision`, so every existing golden/test byte stays identical.

4. **The lossy predicate is a decimal→double→decimal round-trip equality check.** `bool lossy = (decimal)double.Parse(((double)d).ToString("R")) != d`. Verified empirically (see Risks table): `1.234567890123456789` and `1.234567890123456` are lossy; `1.23456789012345` (15 sig), `0.1`, `1.5`, `2.5` are not.

5. **Spec example last-digit discrepancy — the binary is the oracle.** Spec §10 prints `"value": 1.2345678901234568` (ends `...568`), but actual .NET output for `(double)1.234567890123456789m).ToString("R")` is `1.2345678901234567` (ends `...567`, verified via `dotnet fsi`). Golden/integration tests lock the **real binary output** (`...567`). The execute agent must run the golden RED first and confirm the exact machine string the binary emits before locking. A follow-up doc fix for the spec example is noted in the PR but is out of scope here (spec is read-only for this task).

## Implementation Steps

### Step 1: Regression-guard tests for already-working behaviors (test-only, expected GREEN)
**Rationale:** Smallest blast radius (test files only). Behaviors 1, 2, 5, 6 already work because `Unit` lives on the `CalcValue` base record (so `UnitOf` covers matrices/complex) and the envelope calls `UnitOf` on every item regardless of type. The task explicitly says "write the failing test first to determine whether a code change is even needed" — these characterization tests confirm no code change is needed for them and lock them as regression guards. They are expected to pass on first run; that is the correct outcome.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | modify | Add unit-complex value + UnitOf InlineData; add NaN-in-vector fact |
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | modify | Add full-envelope InlineData for `(3+4i) Ohm` |

#### Current Code
`JsonValueFormatterTests.cs` (lines 17-40) — the two theories:
```csharp
[Theory]
[InlineData("[1, 2, 3]", "[1,2,3]")]
// ...
[InlineData("[1,2; 3,4] m", "[[1,2],[3,4]]")]
public void FormatValue_MatchesSpec(string expr, string expectedJson)
    => Assert.Equal(expectedJson, JsonValueFormatter.FormatValue(EvaluateLast(expr)));

[Theory]
[InlineData("[60, 85, 120] km/h", "km/h")]
[InlineData("[1,2; 3,4] m", "m")]
[InlineData("[1, 2, 3]", null)]
[InlineData("42", null)]
[InlineData("5 m", "m")]
public void UnitOf_ReturnsSharedUnitOrNull(string expr, string? expected)
    => Assert.Equal(expected, JsonValueFormatter.UnitOf(EvaluateLast(expr)));
```

`JsonOutputFormatterTests.cs` (lines 14-26) — `Format_EnvelopeMatchesSpec` theory.

#### New Code
Add to `FormatValue_MatchesSpec` `[InlineData]` set (behavior 2 — value shape unaffected by unit):
```csharp
[InlineData("(3+4i) Ohm", "{\"re\":3,\"im\":4}")]
```
Add to `UnitOf_ReturnsSharedUnitOrNull` `[InlineData]` set (behavior 2 — sibling unit):
```csharp
[InlineData("(3+4i) Ohm", "Ohm")]
```
Add a new fact (behavior 6 — NaN inside a vector still serialises as quoted `"NaN"`):
```csharp
[Fact]
public void FormatValue_NaNInVector_SerialisesQuotedNaN()
    => Assert.Equal("[\"NaN\",5]", JsonValueFormatter.FormatValue(
        new VectorValue([new NaNValue(), new IntegerValue(5)])));
```
Add to `JsonOutputFormatterTests.Format_EnvelopeMatchesSpec` `[InlineData]` set (behavior 2 — full envelope with sibling unit):
```csharp
[InlineData("(3+4i) Ohm",
    "{\"results\":[{\"expr\":\"(3+4i) Ohm\",\"value\":{\"re\":3,\"im\":4},\"unit\":\"Ohm\"}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
```

#### Tests to Write FIRST (RED phase)
The four additions above. Expected: all GREEN immediately (characterization guards, not red→green). If `(3+4i) Ohm` does not round-trip its `expr` exactly, fall back to a value-level assertion (the existing `Format_ParenthesizedExpr_RoundTripsCorrectly` test at line 60-70 already proves `(3+4i) Ohm` recovers its expr text, so the full-envelope form should hold).

#### Impact on Existing Tests
- No existing tests affected — these are purely additive InlineData rows and one new fact.

### Step 2: Unit tests for the high-precision predicate (RED)
**Rationale:** Pin the lossy/not-lossy boundary and the machine-value string at the unit level before wiring the envelope — narrowest seam, one test file.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | modify | Add `ReprOf` + `MachineValue` theories/facts |

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("1.234567890123456789")]   // 19 sig digits -> lossy
[InlineData("1.234567890123456")]       // 16 sig digits -> lossy
public void ReprOf_HighPrecisionFloat_ReturnsExactDecimalString(string literal)
    => Assert.Equal(literal, JsonValueFormatter.ReprOf(EvaluateLast(literal)));

[Theory]
[InlineData("1.5")]                      // exact
[InlineData("0.1")]                      // round-trips through double
[InlineData("1.23456789012345")]         // 15 sig digits -> not lossy
[InlineData("42")]                        // integer (IsFloat false)
[InlineData("5 / 2")]                     // 2.5 exact
public void ReprOf_RepresentableValue_ReturnsNull(string expr)
    => Assert.Null(JsonValueFormatter.ReprOf(EvaluateLast(expr)));

[Fact]
public void ReprOf_VectorElement_DoesNotReprTopLevel()
    => Assert.Null(JsonValueFormatter.ReprOf(EvaluateLast("[1.234567890123456789]")));

[Fact]
public void MachineValue_HighPrecisionFloat_EmitsDoubleRoundtrip()
    => Assert.Equal("1.2345678901234567",
        JsonValueFormatter.MachineValue(EvaluateLast("1.234567890123456789"), 12));

[Fact]
public void MachineValue_RepresentableValue_FallsBackToFormatValue()
    => Assert.Equal("2.5", JsonValueFormatter.MachineValue(EvaluateLast("5 / 2"), 12));
```
Note for the execute agent: the `MachineValue_HighPrecisionFloat` expected string `1.2345678901234567` was verified via `dotnet fsi`. If the runtime emits a different trailing digit, correct the assertion to the real output — the binary is the oracle.

#### Impact on Existing Tests
- None — `ReprOf` and `MachineValue` are new methods; these are new tests. They will not compile until Step 3 adds the methods (expected RED = compile failure, then GREEN).

### Step 3: Implement `ReprOf` + `MachineValue` in `JsonValueFormatter` (GREEN)
**Rationale:** Make Step 2 green. One production file, additive only — the existing `FormatValue` switch is untouched, so all current output is byte-identical.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/JsonValueFormatter.cs` | modify | Add `ReprOf`, `MachineValue`, and two private helpers |

#### Current Code
`UnitOf` (lines 51-56) is the last public member before the private helpers:
```csharp
public static string? UnitOf(CalcValue value) => value.Unit?.DisplayName;

private static string FormatMatrix(MatrixValue m, int precision)
```

#### New Code
Insert after `UnitOf` (before `FormatMatrix`). `using System.Globalization;` is already imported (line 1):
```csharp
/// <summary>
/// Returns the lossless decimal string for a top-level float-origin scalar whose
/// exact value is lost when round-tripped through an IEEE-754 double (~15 significant
/// digits), or <see langword="null"/> when the value round-trips exactly or is not an
/// eligible scalar. Only a top-level <see cref="ScalarValue"/> with <c>IsFloat = true</c>
/// is eligible; vector/matrix elements and complex components have no per-element repr
/// in the schema (spec §10 high-precision repr).
/// </summary>
/// <param name="value">The value to inspect.</param>
public static string? ReprOf(CalcValue value)
{
    if (value is not ScalarValue { IsFloat: true } s)
    {
        return null;
    }

    return IsLossyThroughDouble(s.Value)
        ? s.Value.ToString(CultureInfo.InvariantCulture)
        : null;
}

/// <summary>
/// Returns the machine (double round-trippable) JSON number string for a high-precision
/// scalar — the decimal cast to <see cref="double"/> and formatted round-trippably.
/// On the lossy branch (where <see cref="ReprOf"/> is non-null) this carries more digits
/// than <paramref name="precision"/>; otherwise it falls back to the precision-bounded
/// <see cref="FormatValue"/> number, leaving every non-high-precision case unchanged.
/// </summary>
/// <param name="value">The value to serialise.</param>
/// <param name="precision">Significant digits for the non-lossy fallback path.</param>
public static string MachineValue(CalcValue value, int precision) =>
    value is ScalarValue { IsFloat: true } s && IsLossyThroughDouble(s.Value)
        ? DoubleRoundtrip(s.Value)
        : FormatValue(value, precision);

private static bool IsLossyThroughDouble(decimal d)
{
    var roundtrip = DoubleRoundtrip(d);
    var back = (decimal)double.Parse(roundtrip, NumberStyles.Float, CultureInfo.InvariantCulture);
    return back != d;
}

private static string DoubleRoundtrip(decimal d) =>
    ((double)d).ToString("R", CultureInfo.InvariantCulture);
```

#### Impact on Existing Tests
- None — additive members only. `FormatValue`, `UnitOf`, and all private helpers are unchanged.

### Step 4: Envelope dual-emission tests (RED)
**Rationale:** Lock the `repr`-then-`value` key ordering and the negative case at the envelope level before wiring it — one test file.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | modify | Add two facts for dual emission |

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Format_HighPrecisionScalar_EmitsReprBeforeValue()
{
    var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("1.234567890123456789"));
    // spec §10: lossless "repr" precedes the machine "value"
    Assert.Contains("\"repr\":\"1.234567890123456789\",\"value\":1.2345678901234567", json);
}

[Fact]
public void Format_RepresentableScalar_EmitsNoRepr()
{
    var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("5 / 2"));
    Assert.DoesNotContain("\"repr\"", json);
    Assert.Contains("\"value\":2.5", json);
}
```

#### Impact on Existing Tests
- None — new facts. They fail (no `repr` emitted) until Step 5.

### Step 5: Wire repr into the envelope (GREEN)
**Rationale:** Make Step 4 green. One production file, one block changed. The non-high-precision branch is the unchanged existing line, so all existing envelope goldens stay byte-identical.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/JsonOutputFormatter.cs` | modify | Branch value emission on `ReprOf` |

#### Current Code
`JsonOutputFormatter.Format` (lines 52-57):
```csharp
sb.Append(",\"value\":").Append(JsonValueFormatter.FormatValue(item.Value, result.Precision));

if (JsonValueFormatter.UnitOf(item.Value) is { } unit)
{
    sb.Append(",\"unit\":").Append(JsonValueFormatter.FormatValue(new StringValue(unit)));
}
```

#### New Code
```csharp
// Spec §10: a decimal that loses precision when round-tripped through double emits a
// lossless "repr" string BEFORE the machine "value" number. The normal path is unchanged.
if (JsonValueFormatter.ReprOf(item.Value) is { } repr)
{
    sb.Append(",\"repr\":").Append(JsonValueFormatter.FormatValue(new StringValue(repr)));
    sb.Append(",\"value\":").Append(JsonValueFormatter.MachineValue(item.Value, result.Precision));
}
else
{
    sb.Append(",\"value\":").Append(JsonValueFormatter.FormatValue(item.Value, result.Precision));
}

if (JsonValueFormatter.UnitOf(item.Value) is { } unit)
{
    sb.Append(",\"unit\":").Append(JsonValueFormatter.FormatValue(new StringValue(unit)));
}
```
Key order matches spec §10: `expr`/`name`, then `repr`, then `value`, then `unit`. `JsonResultItem`/`JsonRunResult` need no field changes.

#### Impact on Existing Tests
- `Format_NoErrors_StaysByteIdentical`, `Format_EnvelopeMatchesSpec`, and all envelope goldens stay green — none of their values are high-precision, so they take the unchanged `else` branch.

### Step 6: Golden test for the spec §10 high-precision example
**Rationale:** DoD requires "Golden test added for the spec §10 high-precision repr example." The example lives in a ```` ```json ```` fence, which `gen-golden.py` ignores (it only scans ```` ```calc ```` fences), so it is hand-written — mirroring `JsonOutputGoldenTests`. New file, lowest coupling.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/JsonHighPrecisionGoldenTests.cs` | create | Lock the spec §10 repr/value example via `CalcRunner.EvaluateJson` |

#### New Code
```csharp
namespace Calc.Golden.Tests;

/// <summary>
/// Locks the spec §10 high-precision dual-emission example: a decimal exceeding ~15
/// significant digits emits a lossless "repr" string alongside the machine "value".
/// Hand-written (the spec example is in a ```json fence, which gen-golden.py ignores),
/// mirroring <see cref="JsonOutputGoldenTests"/>. The machine value is the real .NET
/// double round-trip (1.2345678901234567); the spec's printed last digit (…568) differs
/// from .NET output — the binary is the golden oracle, so the real output is locked.
/// </summary>
public class JsonHighPrecisionGoldenTests
{
    [Fact]
    public void SpecHighPrecisionExample_EmitsReprAndMachineValue()
        => Assert.Contains(
            "\"repr\":\"1.234567890123456789\",\"value\":1.2345678901234567",
            CalcRunner.EvaluateJson("1.234567890123456789"));
}
```
The execute agent should run this RED first and confirm the exact machine string the binary emits before locking.

#### Impact on Existing Tests
- None — new file. `gen-golden.py --check` stays green (no `.tsv` change; the example is in a ```` ```json ```` fence).

### Step 7: Integration tests exercising the real binary
**Rationale:** DoD requires "Integration test exercises the real binary (--format json for a unit-bearing matrix and a high-precision number)." Add to the existing JSON section of `CliTests.cs`, reusing the `RunCli(...)` launcher.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add unit-matrix JSON + high-precision JSON facts |

#### New Code
Insert near the existing JSON tests (after `Cli_JsonFormat_UnitVector_EmitsSingleUnitKey`, line ~2461):
```csharp
[Fact]
public void Cli_JsonFormat_UnitMatrix_EmitsValueAndUnit()
{
    var r = RunCli("-e", "[1,2; 3,4] m", "--format", "json");
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("\"value\":[[1,2],[3,4]]", r.Stdout);
    Assert.Contains("\"unit\":\"m\"", r.Stdout);
    Assert.Single(System.Text.RegularExpressions.Regex.Matches(r.Stdout, "\"unit\""));
}

[Fact]
public void Cli_JsonFormat_HighPrecisionNumber_EmitsReprAndValue()
{
    var r = RunCli("-e", "1.234567890123456789", "--format", "json");
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("\"repr\":\"1.234567890123456789\"", r.Stdout);
    Assert.Contains("\"value\":1.2345678901234567", r.Stdout);
}
```

#### Impact on Existing Tests
- None — new facts using the existing `RunCli` helper and `r.ExitCode`/`r.Stdout` shape.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | `FormatValue_MatchesSpec` (+1 row) | additive | add InlineData `(3+4i) Ohm` |
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | `UnitOf_ReturnsSharedUnitOrNull` (+1 row) | additive | add InlineData `(3+4i) Ohm` → `Ohm` |
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | `FormatValue_NaNInVector_SerialisesQuotedNaN` | new | write |
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | `ReprOf_*`, `MachineValue_*` (4) | new | write (RED until Step 3) |
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | `Format_EnvelopeMatchesSpec` (+1 row) | additive | add InlineData `(3+4i) Ohm` |
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | `Format_HighPrecisionScalar_EmitsReprBeforeValue`, `Format_RepresentableScalar_EmitsNoRepr` | new | write (RED until Step 5) |
| `tests/Calc.Golden.Tests/JsonHighPrecisionGoldenTests.cs` | `SpecHighPrecisionExample_EmitsReprAndMachineValue` | new file | write |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_JsonFormat_UnitMatrix_EmitsValueAndUnit`, `Cli_JsonFormat_HighPrecisionNumber_EmitsReprAndValue` | new | write |
| existing JSON envelope/golden/integration tests | — | none | none break — non-high-precision values take the unchanged branch |

## Risks and Edge Cases

| Item | Behavior | Mitigation / Handling |
|------|----------|----------------------|
| **Risk: spec example last digit (`…568` vs real `…567`)** | .NET emits `…567` | Golden/integration assert the **real** binary output (verified via `dotnet fsi`); PR note flags the spec typo (spec is read-only this task). |
| **Edge: `0.1`** | Not lossy by predicate (decimal cast rounds back to `0.1`) → no repr | Predicate uses `(decimal)double.Parse` round-back; correctly recovers `0.1`. Covered by `ReprOf_RepresentableValue_ReturnsNull`. |
| **Edge: exactly 15 sig digits (`1.23456789012345`)** | Not lossy → no repr (behavior 4) | Explicit InlineData. |
| **Edge: 16-sig lossy value (`1.234567890123456`)** | Lossy; machine string == repr string textually | Harmless (valid JSON, repr+value both emitted). Primary tests use the clearly-distinct 19-sig case to avoid confusion; 16-sig is only in `ReprOf` (asserts repr non-null), not the envelope test. |
| **Edge: oversized integer scalar (`IsFloat:false`)** | Not eligible | `ReprOf` guard `is ScalarValue { IsFloat: true }` excludes it; existing scientific-notation output unchanged. |
| **Edge: high-precision element inside vector/matrix** | No per-element repr (schema has no slot) | `ReprOf` returns null for non-scalar top-level; element keeps `FormatMagnitude`. Locked by `ReprOf_VectorElement_DoesNotReprTopLevel`. Documented as intentional in XML doc. |
| **Edge: high-precision complex component** | `re`/`im` stay precision-bounded, no repr | `ReprOf` only matches top-level `ScalarValue`. Acceptable per schema. |
| **Edge: negative high-precision (`-1.234…789`)** | Lossy; repr `-1.234…789`, machine `-1.2345678901234567` | `"R"` handles sign (verified via fsi). |
| **Edge: `"R"` exponent notation for extreme magnitudes** | Valid JSON number grammar (`e`/`E`, optional `+`) | Acceptable; rare (needs >15 sig digits AND extreme magnitude). |
| **Edge: `--precision` other than 12** | Machine `value` on lossy branch is precision-independent (the double round-trip); repr is exact regardless | By design — the lossless pair is precision-independent, matching spec intent. The non-lossy path still honors precision. |
| **Risk: Calc.Core zero-I/O boundary** | `(double)`, `double.Parse`, `ToString("R")` are pure CPU | Boundary holds — no I/O, matches existing `(double)` casts in `ValueFormatter`. |
| **Risk: NaN scalar** | `ReprOf` returns null (not `ScalarValue`); `FormatValue` → `"NaN"` | Unchanged. |

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4] m" --format json
# expect a result item with "value":[[1,2],[3,4]] and a sibling "unit":"m"

dotnet run --project src/Calc.Cli -- -e "1.234567890123456789" --format json
# expect "repr":"1.234567890123456789" and "value":1.2345678901234567
```
