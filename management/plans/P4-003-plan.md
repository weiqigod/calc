# Implementation Plan: P4-003

## Overview
Add JSON import to `Calc.IO` for three of the four §11 shapes — plain object (Shape 2), tabular array of uniform objects (Shape 3), and array of bare numbers (Shape 4) — with the spec §11 type-mapping rules (number→scalar/integer, array-of-numbers→vector, equal-length array-of-arrays→matrix, `{re,im}`→complex, boolean→boolean; everything else skipped with a warning), wired into the existing `:load` / in-script `load` dispatch and surfaced through an extended load summary. (Shape 1 vars-seed, unit attachment, and JSON-parse errors are explicitly OUT — owned by P4-004.)

## Task Details
- **ID:** P4-003
- **Title:** JSON import: plain object, tabular, and number-array shapes with type mapping
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P4-001 | CSV import via load — extension dispatch + named column vectors | done |

(P4-002 — CSV robustness — is also done; it established the warning channel and `HeaderSanitizer` this slice reuses. P4-004 owns the vars-seed shape, unit attachment, and JSON-parse errors and will extend the seams left here.)

## Key Architectural Decisions

1. **Return type: `JsonParseResult`, not `Dictionary<string,CalcValue>`.** The task scope literally names `JsonPipeline.Process(path) -> Dictionary<string,CalcValue>`, but a bare dictionary cannot carry warnings (behaviors 2 and 7 require them) and loses document order (the §11 summary lists bindings in source order). We resolve the scope wording to a warning-aware, order-preserving record `JsonParseResult(ImmutableArray<ImportedBinding> Bindings, ImmutableArray<string> Warnings)`, exactly paralleling the existing `CsvParseResult`. This honours the intent (a name→value mapping) while matching the established pattern.
2. **`JsonPipeline.Process` is a pure function over text + file stem** (no file I/O), mirroring `CsvPipeline.Process`. `ScriptLoader` keeps sole ownership of `IFileSystem` reads. This preserves the module boundary — `Calc.IO` gains `System.Text.Json` usage (already in the net10 shared framework, no package reference, a sanctioned dependency), and `Calc.Core` stays I/O-free.
3. **New `ImportedBinding` record carries any `CalcValue` plus a display `Descriptor`.** `ImportedColumn` is vector-only and cannot represent scalar/complex/matrix bindings; JSON needs all of them. `Descriptor` renders `scalar` / `vector, N values` / `matrix, R×C` / `complex` / `boolean`.
4. **`LoadResult` gains a parallel `Bindings` channel** (`IsBindingLoad`, `SafeBindings`) so JSON loads flow through the same `ScriptLoader`→`Session.MergeImport`→`FormatLoadResult` path. CSV keeps setting `Columns` and leaves `Bindings` default, so every existing CSV test stays green.
5. **Integer-vs-float detection mirrors CSV exactly:** inspect `JsonElement.GetRawText()` — if it contains `.`, `e`, or `E` → `ScalarValue(d, IsFloat:true)`; else `TryGetInt64` → `IntegerValue`; on Int64 overflow → `ScalarValue(d, IsFloat:false)` (prints bare). Never `double` — only `GetRawText` + `decimal.Parse(NumberStyles.Float, InvariantCulture)` and `TryGetInt64`.
6. **`(scalar)` for every number in the summary.** §11's summary maps "Number → scalar" uniformly (`gravity (scalar)`). An `IntegerValue` still renders `(scalar)` in the summary while its stored value remains a true `IntegerValue` (behavior 6). Descriptor is display-only.
7. **Complex requires exactly `{re, im}`, both numbers.** Any extra key, missing key, or non-numeric `re`/`im` → treated as a nested object → skipped with a warning (never silently drops data).
8. **JSON-parse errors stay OUT.** Do NOT add `ErrorKind.JsonParse`; do NOT catch `JsonException`. P4-003 ships only well-formed fixtures and tests; the `JsonException` seam is documented in `JsonPipeline`'s XML doc for P4-004 to wrap.
9. **Single `testdata/config.json` fixture = the §11 verbatim example** (4-value `readings`, `impedance {re:3.0,im:4.0}`). The task observable only asserts "the 4-binding summary" and `3+4i`, both satisfied by §11's config, so one fixture covers golden + integration + observable.

## Implementation Steps

Ordered smallest blast radius first.

### Step 1: Add `ImportedBinding` and `JsonParseResult` leaf records
**Rationale:** Leaf types with no existing dependents — zero blast radius; they give the rest of the slice the non-vector binding container it needs.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/ImportedBinding.cs` | create | Name + `CalcValue` + display `Descriptor`. |
| `src/Calc.IO/JsonParseResult.cs` | create | Ordered bindings + warnings (mirrors `CsvParseResult`). |
| `tests/Calc.IO.Tests/ImportedBindingTests.cs` | create | Descriptor rendering per value type. |

#### New Code
```csharp
// src/Calc.IO/ImportedBinding.cs
using Calc.Core.Types;

namespace Calc.IO;

/// <summary>
/// One binding imported from a JSON file: its (sanitized) name and any
/// <see cref="CalcValue"/> (scalar, integer, boolean, complex, vector, or matrix).
/// Unlike <see cref="ImportedColumn"/> (vector-only), this carries the full value DU.
/// </summary>
/// <param name="Name">The (sanitized) binding name.</param>
/// <param name="Value">The mapped runtime value.</param>
public sealed record ImportedBinding(string Name, CalcValue Value)
{
    /// <summary>
    /// Human-readable type descriptor for the "loaded N bindings: ..." summary
    /// (e.g. "scalar", "vector, 4 values", "matrix, 2×2", "complex").
    /// Numbers render as "scalar" per spec §11 regardless of integer/float storage.
    /// </summary>
    public string Descriptor => Value switch
    {
        VectorValue v => $"vector, {v.Elements.Length} values",
        MatrixValue m => $"matrix, {m.Rows}×{m.Cols}",
        ComplexValue => "complex",
        BooleanValue => "boolean",
        ScalarValue => "scalar",
        IntegerValue => "scalar",
        _ => "value",
    };
}
```
```csharp
// src/Calc.IO/JsonParseResult.cs
using System.Collections.Immutable;

namespace Calc.IO;

/// <summary>
/// The outcome of parsing a JSON data file: the bindings to merge into the session
/// (in document order) and any non-fatal advisory warnings (skipped keys/shapes).
/// Parallels <see cref="CsvParseResult"/>.
/// </summary>
/// <param name="Bindings">Bindings in document order.</param>
/// <param name="Warnings">Advisory lines for skipped keys or whole-file skips.</param>
public sealed record JsonParseResult(
    ImmutableArray<ImportedBinding> Bindings,
    ImmutableArray<string> Warnings);
```

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.IO.Tests/ImportedBindingTests.cs
public class ImportedBindingTests
{
    public static IEnumerable<object[]> Cases() => new[]
    {
        new object[] { new ScalarValue(9.81m, IsFloat: true), "scalar" },
        new object[] { new IntegerValue(3), "scalar" },                       // §11: number → scalar
        new object[] { new BooleanValue(true), "boolean" },
        new object[] { new ComplexValue(3, 4), "complex" },
        new object[] { new VectorValue(ImmutableArray.Create<CalcValue>(
            new IntegerValue(1), new IntegerValue(2), new IntegerValue(3), new IntegerValue(4))),
            "vector, 4 values" },
        new object[] { new MatrixValue(2, 2, ImmutableArray.Create<CalcValue>(
            new IntegerValue(1), new IntegerValue(0), new IntegerValue(0), new IntegerValue(1))),
            "matrix, 2×2" },                                             // assert U+00D7, not 'x'
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Descriptor_ForValue_Renders(CalcValue value, string expected) =>
        Assert.Equal(expected, new ImportedBinding("b", value).Descriptor);
}
```

#### Impact on Existing Tests
- None — new files only.

---

### Step 2: Implement `JsonPipeline.Process` (pure, no I/O)
**Rationale:** The core logic; fully unit-testable in isolation against text, touches nothing existing.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/JsonPipeline.cs` | create | Shape dispatch + §11 type mapping. |
| `tests/Calc.IO.Tests/JsonPipelineTests.cs` | create | The RED bulk — type mapping, skips, shapes, ordering. |

#### Shape-dispatch decision tree (final)
`JsonPipeline.Process(text, fileStem)` parses once inside `using var doc = JsonDocument.Parse(text)`, materialises all values into immutable arrays **before** the document is disposed, then:

```
root.ValueKind:
  Object:
    has property "vars" → whole-file skip, warning "skipped vars-seed JSON (not yet supported)"  [P4-004 seam]
    otherwise           → ProcessPlainObject(root)                                                [Shape 2]
  Array:
    [] (empty)          → whole-file skip, warning "empty array — nothing to import"
    IsTabularArray      → ProcessTabularArray(root)                                               [Shape 3]
    IsNumberArray       → ProcessNumberArray(root, fileStem)                                       [Shape 4]
    otherwise           → whole-file skip, warning "skipped array: not a uniform-object table or number array"
  Number|String|True|False|Null → whole-file skip, warning "skipped JSON: top-level value is not an object or array"
```

Array sub-classification, in order: empty → tabular (`all Object AND identical key sets`) → number-array (`all Number`) → otherwise whole-file skip.

`ProcessPlainObject` per key (document order):
```
Number  → scalar (integer/float per §1.4)                                            bind
True/False → BooleanValue                                                             bind
Array:
  all Number                                                                  → VectorValue   bind
  all Array, every inner all-Number, all inner arrays SAME length             → MatrixValue   bind
  otherwise (mixed/ragged/array-of-objects/empty/contains string)            → skip key + warning
Object:
  exactly keys {re,im}, both Number                                          → ComplexValue   bind
  otherwise (nested / {re,im,extra} / missing / non-number re|im)            → skip key + warning
String | Null                                                               → skip key + warning
```

Number mapping: raw text contains `.`/`e`/`E` → `ScalarValue(decimal.Parse(raw, NumberStyles.Float, Invariant), IsFloat:true)`; else `TryGetInt64` → `IntegerValue`; else (overflow) → `ScalarValue(decimal.Parse(raw,…), IsFloat:false)`.

Tabular: first object defines key set + column order; every other object must have the identical key set (order-insensitive) else whole-file skip. Per column, map values to a vector; a non-number value → skip that column with a warning (mirror CSV); a `null` → `NaNValue` (mirror CSV empty cell). Shape 4 stem name is `HeaderSanitizer`-sanitized.

#### New Code (skeleton)
```csharp
// src/Calc.IO/JsonPipeline.cs
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Calc.Core.Types;

namespace Calc.IO;

/// <summary>
/// Parses a JSON data file into named <see cref="CalcValue"/> bindings (spec §11).
/// Handles plain object (Shape 2), tabular array of uniform objects (Shape 3), and
/// array of bare numbers (Shape 4). The vars-seed shape, unit attachment, and
/// JSON-parse error modelling are owned by P4-004.
/// </summary>
/// <remarks>
/// Pure over its inputs — no file I/O. Malformed input throws <see cref="JsonException"/>;
/// modelling that as a json-parse <see cref="Calc.Core.Errors.CalcError"/> is P4-004.
/// </remarks>
public static class JsonPipeline
{
    /// <summary>Parses <paramref name="text"/> into ordered bindings + warnings.</summary>
    /// <param name="text">The full JSON file text.</param>
    /// <param name="fileStem">The file name without extension, for Shape 4 naming.</param>
    public static JsonParseResult Process(string text, string fileStem)
    {
        using var doc = JsonDocument.Parse(text);
        // dispatch tree above; build ImmutableArray<ImportedBinding> + warnings inside `using`.
    }

    private static CalcValue MapNumber(JsonElement number) { /* §1.4 raw-text rule */ }
    private static bool TryMapValue(JsonElement value, out CalcValue mapped, out string? skipReason) { /* per-key */ }
    private static bool IsNumberArray(JsonElement array) { /* all Number */ }
    private static bool IsTabularArray(JsonElement array) { /* all Object, identical key set */ }
    // TryMapVector / TryMapMatrix / TryMapComplex helpers
}
```

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.IO.Tests/JsonPipelineTests.cs

// --- Type mapping (behaviors 1, 6) ---
[Fact] Process_PlainObject_NumberInteger_MapsToIntegerValue()           // {"n":3}      → IntegerValue(3)
[Fact] Process_PlainObject_NumberDecimalPoint_MapsToFloatScalar()       // {"x":1.0}    → ScalarValue(1, true)
[Theory]
[InlineData("1", false)]   // integer
[InlineData("1.0", true)]  // decimal point → float
[InlineData("1e3", true)]  // exponent → float
[InlineData("-0", false)]  // integer 0
[InlineData("9.81", true)]
public void Process_Number_IntegerVsFloat(string literal, bool isFloat);
[Fact] Process_HugeInteger_OverflowsToDecimalScalar()                   // > Int64.Max → ScalarValue(IsFloat:false)
[Fact] Process_ArrayOfNumbers_MapsToVector()                            // {"r":[20.1,20.5,21.0]} → VectorValue len 3
[Fact] Process_EqualLengthArrays_MapsToMatrix()                         // {"t":[[1,0],[0,1]]}    → MatrixValue(2,2)
[Fact] Process_ReImObject_MapsToComplex()                              // {"z":{"re":3,"im":4}}  → ComplexValue(3,4)
[Fact] Process_Boolean_MapsToBoolean()                                  // {"b":true} → BooleanValue(true)
[Fact] Process_Decimal_PreservesExactValue()                           // {"x":0.1} stored == 0.1m exactly (no double)

// --- Skip-with-warning (behaviors 2, 7) ---
[Fact] Process_StringValue_SkippedWithWarning()                         // {"name":"lab"}
[Fact] Process_NestedObject_SkippedWithWarning()                       // {"meta":{"a":1}}
[Fact] Process_MixedArray_SkippedWithWarning()                         // {"m":[1,2,"x"]}
[Fact] Process_RaggedArrayOfArrays_NotMatrix_SkippedWithWarning()     // {"r":[[1,2],[3]]}  (eng §12 note 2)
[Fact] Process_ComplexWithExtraKey_SkippedAsNestedObject()            // {"z":{"re":3,"im":4,"extra":5}}
[Fact] Process_ComplexMissingIm_Skipped()                             // {"z":{"re":3}}
[Fact] Process_ComplexReNotNumber_Skipped()                           // {"z":{"re":"x","im":4}}
[Fact] Process_NullValue_Skipped()                                    // {"x":null}
[Fact] Process_EmptyArrayValue_Skipped()                              // {"e":[]}
[Fact] Process_InnerArrayNonNumber_NotMatrix_Skipped()               // {"m":[[1,2],[3,"x"]]}

// --- Shape 3 tabular (behavior 3) ---
[Fact] Process_UniformObjectArray_EachKeyBecomesColumnVector()
[Fact] Process_TabularMatchesCsv()                                    // == CsvPipeline.Process(equivalent CSV)
[Fact] Process_NonUniformObjectArray_WholeFileSkipped()              // [{"a":1},{"a":2,"b":3}]
[Fact] Process_TabularNonNumberColumn_SkippedColumnWithWarning()     // keep numeric col, skip string col
[Fact] Process_TabularNullCell_MapsToNaN()                           // null cell → NaNValue (== CSV)

// --- Shape 4 number array (behavior 4) ---
[Fact] Process_NumberArray_SingleVectorNamedAfterStem()              // Process("[1.5,2.3,4.1]","samples") → "samples"
[Fact] Process_NumberArrayStem_Sanitized()                          // stem "my data" → "my_data"

// --- Edge shapes ---
[Fact] Process_EmptyArray_WholeFileSkipped()                        // "[]"
[Fact] Process_TopLevelMatrix_WholeFileSkipped()                    // "[[1,2],[3,4]]"
[Fact] Process_TopLevelScalar_WholeFileSkipped()                    // "42"
[Fact] Process_EmptyObject_ZeroBindingsNoWarning()                  // "{}" → 0 bindings, 0 warnings
[Fact] Process_VarsKey_SkippedDeferred()                            // {"vars":{...}} → 0 bindings + "not yet supported"
[Fact] Process_BindingsPreserveDocumentOrder()                      // {"b":1,"a":2} → order b, a
```

#### Impact on Existing Tests
- None — new files only.

---

### Step 3: Wire `.json` into `DataImporter`
**Rationale:** Extends the dispatcher with one enum member + one entry point; isolated, depends only on Step 2.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/DataImporter.cs` | modify | Add `Json` to `ImportKind`, `.json` to `Classify`, new `ProcessJson`. |
| `tests/Calc.IO.Tests/DataImporterTests.cs` | create | Classify + delegation tests (if no such file exists today). |

#### Current Code
```csharp
public enum ImportKind { Calc, Csv, Tsv, Unsupported }
// ...
".calc" => ImportKind.Calc,
".csv" => ImportKind.Csv,
".tsv" => ImportKind.Tsv,
_ => ImportKind.Unsupported,
```

#### New Code
```csharp
public enum ImportKind { Calc, Csv, Tsv, Json, Unsupported }
// ...
".calc" => ImportKind.Calc,
".csv" => ImportKind.Csv,
".tsv" => ImportKind.Tsv,
".json" => ImportKind.Json,
_ => ImportKind.Unsupported,

/// <summary>Processes a JSON data file's text into named bindings (spec §11).</summary>
/// <param name="text">The full JSON file text.</param>
/// <param name="fileStem">The file name without extension (Shape 4 naming).</param>
public static JsonParseResult ProcessJson(string text, string fileStem) =>
    JsonPipeline.Process(text, fileStem);
```
(`ProcessData` for CSV/TSV is left unchanged so CSV callers do not churn.)

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("a.json", DataImporter.ImportKind.Json)]
[InlineData("A.JSON", DataImporter.ImportKind.Json)]   // case-insensitive
[InlineData("a.csv", DataImporter.ImportKind.Csv)]     // regression
public void Classify_Extension_ReturnsKind(string path, DataImporter.ImportKind expected);

[Fact] ProcessJson_DelegatesToPipeline()               // {"x":1} → 1 binding "x"
```

#### Impact on Existing Tests
- None. (If an existing `Classify` test enumerated kinds exhaustively it would need the new member, but none does.)

---

### Step 4: Extend `LoadResult` + route JSON through `ScriptLoader`
**Rationale:** Connects the pipeline to the session/merge; reuses `Session.MergeImport` which already accepts any `CalcValue`. Adds an additive binding channel that leaves CSV untouched.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/LoadResult.cs` | modify | Add `Bindings`, `IsBindingLoad`, `SafeBindings`; extend `IsDataLoad`. |
| `src/Calc.IO/ScriptLoader.cs` | modify | Add `ExecuteJson` arm in `Load`; add `Json` to in-script resolver; update unsupported hints (Step 5). |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | modify | Delete obsolete `Load_JsonExtension_ThrowsUnsupportedFormat`; add JSON load tests. |

#### Current Code (`LoadResult`)
```csharp
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error,
    ImmutableArray<ImportedColumn> Columns = default,
    ImmutableArray<string> Warnings = default)
{
    public bool Succeeded => Error is null;
    public bool IsDataLoad => !Columns.IsDefault;
    public ImmutableArray<string> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<string>.Empty : Warnings;
}
```

#### New Code (`LoadResult`)
```csharp
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error,
    ImmutableArray<ImportedColumn> Columns = default,
    ImmutableArray<string> Warnings = default,
    ImmutableArray<ImportedBinding> Bindings = default)   // NEW: JSON (non-column) data load
{
    public bool Succeeded => Error is null;

    /// <summary>True for any data-file load (CSV columns OR JSON bindings).</summary>
    public bool IsDataLoad => !Columns.IsDefault || !Bindings.IsDefault;

    /// <summary>True specifically for a binding-shaped data load (JSON).</summary>
    public bool IsBindingLoad => !Bindings.IsDefault;

    public ImmutableArray<string> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<string>.Empty : Warnings;

    /// <summary>Bindings from a JSON load, or an empty array otherwise.</summary>
    public ImmutableArray<ImportedBinding> SafeBindings =>
        Bindings.IsDefault ? ImmutableArray<ImportedBinding>.Empty : Bindings;
}
```

#### New Code (`ScriptLoader` — `ExecuteJson`, called from the `Load` dispatch)
```csharp
private static LoadResult ExecuteJson(string text, string canonicalPath, Session session)
{
    var stem = Path.GetFileNameWithoutExtension(canonicalPath);
    var parsed = DataImporter.ProcessJson(text, stem);
    var bindings = parsed.Bindings.Select(b => (b.Name, b.Value)).ToImmutableArray();
    session.MergeImport(canonicalPath, bindings);
    return new LoadResult(
        ImmutableArray<string>.Empty, null,
        Warnings: parsed.Warnings,
        Bindings: parsed.Bindings);
}
```
In `Load`, add `ImportKind.Json => ExecuteJson(text, canonicalPath, session)` alongside the existing CSV/TSV `ExecuteData` arm. In the in-script `load "..."` resolver, add a `Json` branch mirroring the CSV branch (build the `ImportResult` from `parsed.Bindings`; warnings are dropped on the in-script path, consistent with CSV's documented behaviour).

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.IO.Tests/ScriptLoaderTests.cs  (uses InMemoryFiles fake)
[Fact] Load_JsonPlainObject_MergesBindings()            // config.json → Evaluate("impedance").Output == "3+4i"; gravity, transform, readings present
[Fact] Load_JsonPlainObject_ResultCarriesBindings()     // IsDataLoad && IsBindingLoad; Bindings.Length==4; descriptors scalar/vector/matrix/complex in order
[Fact] Load_JsonNumberArray_NamedAfterStem()            // samples.json [1.5,2.3] → "samples" vector
[Fact] Load_JsonTabular_MergesColumnVectors()           // uniform-object array → time/temp vectors
[Fact] Load_JsonSkippedKey_CarriesWarning()             // {"name":"x","g":9.81} → 1 binding g, warning mentions name
[Fact] Load_CalcScriptWithEmbeddedJsonLoad_BindsBindings() // .calc with load "config.json" → impedance == 3+4i
[Fact] Load_JsonReload_ReplacesBindings()               // reload with fewer keys drops removed bindings
```

#### Impact on Existing Tests
- `tests/Calc.IO.Tests/ScriptLoaderTests.cs:66 Load_JsonExtension_ThrowsUnsupportedFormat` — **breaks** (`.json` now loads). **Delete** it (replaced by the new JSON load tests). Its "deferred (P4-003/004)" comment is now obsolete.
- `tests/Calc.IO.Tests/ScriptLoaderTests.cs:77 Load_UnknownExtension_ThrowsUnsupportedFormat` (uses `.xyz`) — **no change**; still a valid regression guard.

---

### Step 5: Update unsupported-format hint strings
**Rationale:** Pure string change keeping help/error text accurate (completeness contract); folded into the same `ScriptLoader` edit but listed separately for tracking.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/ScriptLoader.cs` | modify | `"supported: .calc, .csv, .tsv"` → `"... , .json"` (both occurrences: the `Load` path and the in-script resolver); update the class XML doc bullet list. |

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] Load_UnknownExtension_HintListsJson()   // load "data.xyz" → ex.Hint contains ".json"
```

#### Impact on Existing Tests
- None assert the exact `"supported: .calc, .csv, .tsv"` string (grep found none), so widening it is safe.

---

### Step 6: Extend `FormatLoadResult` to render typed binding descriptors
**Rationale:** The user-visible summary (behavior 5); isolated to one private method.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ScriptCommands.cs` | modify | Add a binding-load branch before the column branch. |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` | modify | Change `data.json` fixture in the unsupported test to `data.xyz`; add JSON summary tests. |

#### New Code (insert before the `if (result.IsDataLoad)` column branch)
```csharp
// JSON binding load: "loaded N binding[s]: name (descriptor), ..."
if (result.IsBindingLoad)
{
    var n = result.SafeBindings.Length;
    var noun = n == 1 ? "binding" : "bindings";
    var list = string.Join(", ", result.SafeBindings.Select(b => $"{b.Name} ({b.Descriptor})"));
    var suffix = n > 0 ? $": {list}" : string.Empty;
    var sb = new StringBuilder($"loaded {n} {noun}{suffix}");
    foreach (var warning in result.SafeWarnings)
    {
        sb.Append('\n');
        sb.Append(warning);
    }

    return CommandOutcome.Ok(sb.ToString());
}
```
This yields exactly: `loaded 4 bindings: gravity (scalar), readings (vector, 4 values), transform (matrix, 2×2), impedance (complex)`. The CSV `IsDataLoad` column branch is untouched (note: `IsBindingLoad` is checked first, and CSV never sets `Bindings`, so CSV still falls through to the column branch).

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] Load_JsonPlainObject_SummaryListsTypedBindings()
    // exact: "loaded 4 bindings: gravity (scalar), readings (vector, 4 values), transform (matrix, 2×2), impedance (complex)"
[Fact] Load_JsonNumberArray_SummarySingleBinding()    // "loaded 1 binding: samples (vector, 5 values)"
[Fact] Load_JsonWithSkippedKey_SummaryShowsWarning()  // output contains the skip-warning line
[Fact] Load_JsonEmptyObject_SummaryZeroBindings()     // "loaded 0 bindings" (no trailing ": ")
```

#### Impact on Existing Tests
- `tests/Calc.Repl.Tests/ScriptCommandsTests.cs:71 Load_NonCalcExtension_PrintsUnsupportedFormatAndContinues` — **breaks** (uses `data.json`, now loads). **Fix:** change the fixture extension to a genuinely unsupported one (`data.xyz`) and update the comment; keep asserting `unsupported-format`.

---

### Step 7: Update help / `:load` enumerations if present
**Rationale:** Self-description stays accurate (philosophy: help/REPL text updated with the slice).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` / `src/Calc.Cli/Program.cs` | inspect, modify if needed | If `:help` / help text enumerates loadable formats (`.csv/.tsv`), add `.json`. Grep found no such enumeration in REPL `:help`; the `-f` "only .calc" message governs script execution (a separate path, out of this slice's scope) and is left as-is. Update only if an enumeration is found. |

#### Tests to Write FIRST (RED phase)
- Only if a help enumeration exists and is changed; otherwise no test (no behavior change).

#### Impact on Existing Tests
- None expected.

---

### Step 8: Fixtures, golden test, integration test
**Rationale:** Locks the observable and DoD; additive only.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `testdata/config.json` | create | The §11 example verbatim. |
| `testdata/samples.json` | create | Shape 4 number array. |
| `testdata/measurements.json` | create | Shape 3 uniform-object array. |
| `tests/Calc.Golden.Tests/JsonLoadGoldenTests.cs` | create | Hand-written §11 golden (mirrors `CsvLoadGoldenTests`). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add JSON `:load` integration tests. |

#### Fixture content
- `testdata/config.json`: `{"gravity":9.81,"readings":[20.1,20.5,21.0,21.3],"transform":[[1,0],[0,1]],"impedance":{"re":3.0,"im":4.0}}`
- `testdata/samples.json`: `[1.5,2.3,4.1,3.8,2.9]`
- `testdata/measurements.json`: a uniform-object array (e.g. `[{"time":0,"temp":20.1},{"time":1,"temp":20.5}]`).

#### Golden test (hand-written; `gen-golden.py` cannot handle multi-line `:load`, per the `CsvLoadGoldenTests` precedent — do NOT add a `#=>` line to the spec)
```csharp
// tests/Calc.Golden.Tests/JsonLoadGoldenTests.cs
public class JsonLoadGoldenTests
{
    private static string ConfigJsonPath()  // walk up to Calc.sln, then testdata/config.json (same helper as CsvLoadGoldenTests)
    private static (ScriptLoader Loader, Session Session) BuildSession() => (new ScriptLoader(), new Session());

    [Fact] public void Golden_ConfigJson_FourBindings()
    {
        var (loader, session) = BuildSession();
        var result = loader.Load(ConfigJsonPath(), session);
        Assert.True(result.Succeeded);
        Assert.True(result.IsBindingLoad);
        Assert.Equal(4, result.Bindings.Length);
        Assert.Equal("gravity",   result.Bindings[0].Name); Assert.Equal("scalar",           result.Bindings[0].Descriptor);
        Assert.Equal("readings",  result.Bindings[1].Name); Assert.Equal("vector, 4 values", result.Bindings[1].Descriptor);
        Assert.Equal("transform", result.Bindings[2].Name); Assert.Equal("matrix, 2×2", result.Bindings[2].Descriptor);
        Assert.Equal("impedance", result.Bindings[3].Name); Assert.Equal("complex",          result.Bindings[3].Descriptor);
    }

    [Fact] public void Golden_ConfigJson_Impedance_Is_3plus4i()
    {
        var (loader, session) = BuildSession();
        loader.Load(ConfigJsonPath(), session);
        Assert.Equal("3+4i", session.Evaluate("impedance").Output);   // the observable
    }

    [Fact] public void Golden_ConfigJson_Gravity_And_Transform()
    {
        var (loader, session) = BuildSession();
        loader.Load(ConfigJsonPath(), session);
        Assert.Equal("9.81", session.Evaluate("gravity").Output);
        Assert.Equal("1", session.Evaluate("det transform").Output);  // 2×2 identity → det 1
    }
}
```
(`Session.Evaluate` is the API `CsvLoadGoldenTests` uses; confirm the exact method name during execution and align.)

#### Integration test (real binary; satisfies the task observable + DoD)
```csharp
// tests/Calc.Integration.Tests/CliTests.cs  — after the P4-001 CSV :load tests
[Fact]
public void Cli_Repl_LoadJson_PlainObject_Summary_And_Impedance_Exit0()
{
    var fixture = FixturePath("config.json");
    var result = RunCliWithStdin($":load {fixture}\nimpedance\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains(
        "loaded 4 bindings: gravity (scalar), readings (vector, 4 values), transform (matrix, 2×2), impedance (complex)",
        result.Stdout);
    Assert.Contains("3+4i", result.Stdout);
}

[Fact]
public void Cli_Repl_LoadJson_NumberArray_NamedAfterStem_Exit0()
{
    var fixture = FixturePath("samples.json");   // [1.5, 2.3, 4.1, 3.8, 2.9]
    var result = RunCliWithStdin($":load {fixture}\nlength samples\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("loaded 1 binding: samples (vector, 5 values)", result.Stdout);
    Assert.Contains("5", result.Stdout);
}
```
(Confirm `length`/`:quit` are the right verb/command during execution; the CSV integration tests use `mean temp_celsius` and `:quit`, so both are available.)

#### Impact on Existing Tests
- None — additive.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | `Load_JsonExtension_ThrowsUnsupportedFormat` (line 66) | breaks | delete (replaced by new JSON load tests) |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | `Load_UnknownExtension_ThrowsUnsupportedFormat` (line 77) | none | keep — `.xyz` still unsupported |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` | `Load_NonCalcExtension_PrintsUnsupportedFormatAndContinues` (line 71) | breaks | change fixture to `data.xyz`; keep `unsupported-format` assertion |
| CSV pipeline / golden / integration tests | all | none | untouched (column path unchanged; `IsBindingLoad` is JSON-only) |
| `gen-golden.py` corpus (`spec-corpus.tsv`) | n/a | none | unchanged (JSON golden is hand-written) |

## Risks and Edge Cases
- **Risk: `×` (U+00D7) drift** → **Mitigation:** `Descriptor` hardcodes `"×"`; a dedicated test asserts the exact code point.
- **Risk: `TreatWarningsAsErrors=true` build failure** (unused locals, non-exhaustive switch, nullable, `JsonDocument` not disposed/CA2000) → **Mitigation:** exhaustive `switch` with `_ =>` defaults; no unused locals; `using var doc = JsonDocument.Parse(...)`.
- **Risk: `JsonElement` used after `JsonDocument` disposed** → **Mitigation:** materialise all `CalcValue`s into immutable arrays inside the `using` block; never return a `JsonElement`.
- **Risk: malformed JSON throws `JsonException` (not a `CalcError`)** → **Mitigation:** out of scope (P4-004); ship only well-formed fixtures, no test feeds malformed JSON, document the seam in the XML doc.
- **Risk: `double` precision creep** → **Mitigation:** only `GetRawText` + `decimal.Parse(NumberStyles.Float, Invariant)` and `TryGetInt64`; a test asserts `0.1` stores as `0.1m` exactly.
- **Edge case: `{}` vs `[]`** → `{}` = "loaded 0 bindings", no warning; `[]` = whole-file skip + warning. Both tested.
- **Edge case: top-level array-of-arrays (matrix shape)** → whole-file skip + warning (none of the four §11 shapes; no binding name; stem-naming would invent unspecified behaviour). Tested.
- **Edge case: `{re,im,extra}` / missing / non-number re|im** → nested object → skip key + warning (never silently drops). Tested.
- **Edge case: `null` in a tabular column** → `NaNValue` (== CSV empty cell); `null` in a Shape-2 array makes it non-uniform → skip the key. Tested.
- **Edge case: Shape-4 stem sanitization** → `HeaderSanitizer.Sanitize` applied (`123.json` → `_123`, `my data.json` → `my_data`). Tested.
- **Edge case: huge integer > Int64** → `ScalarValue(decimal, IsFloat:false)` (prints bare). Tested.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (exact command from the task YAML):
```bash
printf '{"gravity":9.81,"readings":[20.1,20.5,21.0],"transform":[[1,0],[0,1]],"impedance":{"re":3,"im":4}}' > /tmp/config.json
printf ':load /tmp/config.json\nimpedance\n' | dotnet run --project src/Calc.Cli -- --repl
# expect: the 4-binding summary line, then 3+4i
```
