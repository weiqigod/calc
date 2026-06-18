# Implementation Plan: P4-001

## Overview
Add CSV (and TSV) data import to `calc`: a `:load data.csv` (REPL), in-script `load "data.csv"` statement, and a shared extension-dispatch pipeline (`DataImporter` → `CsvPipeline`) that turns each numeric column of a clean CSV into a named `VectorValue` binding in scope, with a `loaded N columns: ...` summary line. Robustness, sanitization, non-numeric columns, and JSON are explicitly deferred to later P4 tasks.

## Task Details
- **ID:** P4-001
- **Title:** CSV import via `load`: extension dispatch + named column vectors
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-026 | REPL `:load`/`:watch` | done |
| P3-019 | Unit-aware sort, filter, comprehensions | done |

## Key Architectural Decisions

These resolve the open design questions; decisions are made for the executing agent (no further approval needed).

1. **`load` AST node** — new `LoadStatement(string Path) : Expr`, handled in `Evaluator.EvaluateStatement` exactly like `LetBinding`: silent, advances the environment, returns `null`, does not set `ans`. Reaching the expression-level `Evaluate` switch is a programmer bug → `InvalidOperationException` guard (mirrors `LetBinding`).
2. **Crossing the Core I/O boundary** — `Calc.Core` must stay I/O-free (engineering §1). Inject an optional import-resolver delegate into the evaluator/session. `Calc.IO` wires it via `DataImporter`. When unset (bare `Interpreter.Run` used by `-e`/stdin), evaluating a `LoadStatement` raises a modelled `CalcError(ErrorKind.UnsupportedFormat, …, "load is not available in this context")` — feature stays invisible-not-broken outside the REPL/script path.
3. **Per-file binding provenance (behavior 7)** — `Session` gains a `Dictionary<string, ImmutableHashSet<string>>` (canonical-path → names introduced by that file's last load). On a load of path P: clear P's prior names, then merge fresh bindings, then record the new set. Spec §11 scopes the clear to "bindings from that file"; REPL `:reload`/`:reset` keep their existing whole-session `Clear()` (so this mechanism's primary job is in-script re-execution of `load`).
4. **Number type detection — PER-COLUMN by raw-text decimal point.** A column is integer-typed iff every non-empty cell has no `.`/`e`/`E`; if any non-empty cell has a decimal point or exponent, the whole column is float (`ScalarValue(value, IsFloat: true)` for every non-empty cell). Required because (a) behavior 2 says "a column containing a decimal point → those elements are ScalarValue", and (b) `ValueFormatter.FormatFloat` re-adds `.0` only when `IsFloat:true`, so cell `"21.0"` must become `ScalarValue(21m, IsFloat:true)` to render `21.0` (a per-cell or literal/lexer path would render `21`, breaking behavior 4's required `[20.1, 20.5, 21.0, 21.3]`). The `time` column (`0,1,2,3`) stays `IntegerValue`.
5. **Empty/whitespace cell → `NaNValue`, no float promotion.** A NaN in an otherwise-integer column does not promote the non-NaN cells to float — they stay `IntegerValue`. `count` skips NaN; `sum`/`mean` propagate NaN element-wise regardless of sibling typing (behavior 3). Empty cells are ignored when deciding int-vs-float.
6. **Pipeline takes already-read text, not a path.** The `IFileSystem` seam only exposes `ReadAllText`; `CsvPipeline.Process(string text, char delimiter)` is a pure function so it is testable via plain strings (the engineering §9.1 sketch's `File.ReadAllLines` and per-cell `ScalarValue` are both overridden — spec wins).
7. **InvariantCulture parsing** — `decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _)` everywhere (CSV uses `.` decimal separator).
8. **Spec vs engineering disagreements (spec wins):** engineering §9.1 emits `ScalarValue` for every numeric cell (no int/float distinction) and references a nonexistent `ErrorKind.CsvParse`; both are rejected. CSV parse errors are owned by P4-002.

## Implementation Steps

> Blast-radius order: pure CSV function (no dependents) → IO dispatch → structured result + REPL summary → Core AST/parser/evaluator/Session wiring → golden + integration. The one adjustment: `Session.MergeImport` (a Core primitive) is landed just before `ScriptLoader.ExecuteData` is wired, because the IO merge depends on it — see the Step 2 ordering note. Each commit stays green.

### Step 1: `CsvPipeline.Process` — pure text → columns (Calc.IO)
**Rationale:** A pure function with zero dependents and trivially unit-testable via plain strings — the lowest-risk foundation.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/CsvPipeline.cs` | create | Pure `Process(string text, char delimiter)` → `ImmutableArray<ImportedColumn>` |
| `src/Calc.IO/ImportedColumn.cs` | create | `sealed record ImportedColumn(string Name, VectorValue Values)` |
| `tests/Calc.IO.Tests/CsvPipelineTests.cs` | create | RED tests for parsing/typing/NaN/delimiter/edge cases |

#### Algorithm
1. Split `text` on `'\n'`; `TrimEnd('\r')` each line; drop a single trailing empty line.
2. No lines → empty result. First line = headers (split on delimiter, trim each).
3. Column-major collect raw cell strings from rows after the header. This slice assumes each row has `headers.Length` cells (ragged handling is P4-002).
4. Per column: `isFloat = any non-empty cell contains '.', 'e', or 'E'`. Build elements: empty/whitespace → `NaNValue`; else parse decimal invariant; if `isFloat` → `ScalarValue(d, IsFloat: true)` else → `IntegerValue((long)d)`.
5. Wrap as `VectorValue(elements)` (dimensionless; `Unit` null).

#### New Code (shape)
```csharp
public static class CsvPipeline
{
    public static ImmutableArray<ImportedColumn> Process(string text, char delimiter)
    {
        // split lines, TrimEnd('\r'), drop trailing blank
        // headers = first line split+trim
        // per column: detect isFloat from raw cells, build elements (NaN | Scalar(IsFloat) | Integer)
        // return ImmutableArray of ImportedColumn(name, new VectorValue(elements))
    }
}
```

#### Tests to Write FIRST (RED)
```csharp
[Fact] public void Process_IntegerColumn_ProducesIntegerValues()        // "n\n1\n2\n3\n" -> [Int 1,2,3]
[Fact] public void Process_DecimalColumn_ProducesFloatScalarValues()    // "t\n20.1\n21.0\n" -> ScalarValue IsFloat=true both
[Fact] public void Process_MixedWholeAndDecimalInColumn_WholeColumnIsFloat() // "t\n21\n20.5\n" -> elem0 ScalarValue(21m,true), NOT IntegerValue
[Fact] public void Process_EmptyCell_ProducesNaNValue()                 // "x\n1\n\n3\n" -> elem1 NaNValue
[Fact] public void Process_WhitespaceCell_ProducesNaNValue()            // "x\n1\n   \n3\n"
[Fact] public void Process_MultipleColumns_OnePerHeader()               // sensor body -> 3 cols time/temp_celsius/pressure_kpa, counts 4
[Theory][InlineData('\t')] public void Process_TsvDelimiter_SplitsOnTab(char d)
[Fact] public void Process_HeaderOnly_ProducesEmptyColumns()            // "a,b\n" -> 2 cols, 0 elements
[Fact] public void Process_CrlfLineEndings_Parsed()                     // "a\r\n1\r\n2\r\n"
[Fact] public void Process_TrailingNewline_NoPhantomRow()               // "a\n1\n2\n" -> 2 elements
[Fact] public void Process_ValuesWithSurroundingWhitespace_Trimmed()    // "a\n 1 \n 2 \n" -> [1,2]
[Fact] public void Process_SensorColumn_FormatsExactly()                // ValueFormatter.Format(temp col) == "[20.1, 20.5, 21.0, 21.3]"
```

#### Impact on Existing Tests
- None (new file).

### Step 2: `DataImporter` + `ScriptLoader` extension dispatch (Calc.IO)
**Rationale:** Depends only on Step 1 + the existing `ScriptLoader`; touches the IO project only. (Ordering note: `ExecuteData` merges into the session via `Session.MergeImport` from Step 5 — land that Core primitive first, see Step 5; then wire `ExecuteData` here.)

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/DataImporter.cs` | create | `Classify(path)` extension dispatch; `ProcessData(text, kind)` |
| `src/Calc.IO/ScriptLoader.cs` | modify | Replace the `.calc`-only check (line 63) with `DataImporter.Classify`; route `.csv`/`.tsv` through the data path |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | modify | Add CSV/TSV success tests; repoint the old non-`.calc` test to `.json`/`.xyz` |

#### Current Code (`ScriptLoader.cs:63-81`)
```csharp
if (!HasCalcExtension(path))
{
    throw new CalcError(
        ErrorKind.UnsupportedFormat,
        Calc.Core.Ast.SourceSpan.None,
        $"unsupported file type '{Path.GetExtension(path)}'; only .calc files are supported",
        hint: "CSV and JSON loading arrives in a later release");
}

if (!_files.Exists(full)) { throw FileNotFound... }

var source = _files.ReadAllText(full);
return Execute(source, path, session);
```

#### New Code (shape)
```csharp
var kind = DataImporter.Classify(path);   // Calc | Csv | Tsv | Unsupported
if (kind == DataImporter.ImportKind.Unsupported)
{
    throw new CalcError(ErrorKind.UnsupportedFormat, SourceSpan.None,
        $"unsupported file type '{Path.GetExtension(path)}'",
        hint: "supported: .calc, .csv, .tsv");
}
if (!_files.Exists(full)) { throw FileNotFound... }
var text = _files.ReadAllText(full);
return kind == DataImporter.ImportKind.Calc
    ? Execute(text, path, session)                 // existing script path (unchanged)
    : ExecuteData(text, kind, full, session);      // new: CsvPipeline.Process -> Session.MergeImport -> LoadResult with Columns
```
`ExecuteData`: pick delimiter (`,` / `\t`), `CsvPipeline.Process`, `session.MergeImport(full, bindings)`, build a data `LoadResult` carrying `Columns`.

#### Tests to Write FIRST (RED)
```csharp
[Fact] public void Load_CsvFile_MergesColumnsAsVectors()      // mean temp_celsius -> "20.725"; temp_celsius -> "[20.1, 20.5, 21.0, 21.3]"
[Fact] public void Load_CsvFile_ResultCarriesColumnCounts()   // result.Columns has 3 entries, counts 4
[Fact] public void Load_TsvFile_UsesTabDelimiter()
[Fact] public void Load_JsonExtension_ThrowsUnsupportedFormat()   // .json still unsupported (deferred)
[Fact] public void Load_UnknownExtension_ThrowsUnsupportedFormat() // .xyz
```

#### Impact on Existing Tests
- `Load_NonCalcExtension_ThrowsUnsupportedFormat` (`ScriptLoaderTests.cs:65`) — **breaks** (`.csv` now succeeds). Fix: repoint the case to `.json`/`.xyz`; the `.csv` success path is covered by the new tests above.

### Step 3: Structured `LoadResult` + REPL column summary (Calc.IO + Calc.Repl)
**Rationale:** REPL-only rendering; depends on the Step 2 `LoadResult` shape. Behavior 5 requires the exact summary string.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/LoadResult.cs` | modify | Add `ImmutableArray<ImportedColumn> Columns = default` + `IsDataLoad`/discriminator |
| `src/Calc.Repl/ScriptCommands.cs` | modify | `FormatLoadResult` branches: data load → `loaded N column[s]: name (k values), …`; script load → existing bindings text |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` | modify | Add column-summary tests; repoint old non-`.calc` test to `.json` |

#### Current Code (`ScriptCommands.cs:255-270`)
```csharp
private static CommandOutcome FormatLoadResult(LoadResult result)
{
    var count = result.Names.Length;
    var noun = count == 1 ? "binding" : "bindings";
    var nameList = count > 0 ? $": {string.Join(", ", result.Names)}" : string.Empty;
    if (result.Succeeded) return CommandOutcome.Ok($"loaded {count} {noun}{nameList}");
    ...
}
```

#### New Code (shape)
```csharp
private static CommandOutcome FormatLoadResult(LoadResult result)
{
    if (result.IsDataLoad)
    {
        var n = result.Columns.Length;
        var noun = n == 1 ? "column" : "columns";
        var list = string.Join(", ", result.Columns.Select(c => $"{c.Name} ({c.Count} values)"));
        return CommandOutcome.Ok($"loaded {n} {noun}: {list}");
        // (data-load partial-error handling deferred to P4-002; clean CSV always succeeds here)
    }
    // ...existing bindings rendering unchanged...
}
```

#### Tests to Write FIRST (RED)
```csharp
[Fact] public void Load_CsvFile_PrintsColumnSummary()    // == "loaded 3 columns: time (4 values), temp_celsius (4 values), pressure_kpa (4 values)"
[Fact] public void Load_SingleColumnCsv_SingularWord()   // "loaded 1 column: ..."
[Fact] public void Load_CsvThenMean_ComputesValue()      // session.Evaluate("mean temp_celsius").Output == "20.725"
```

#### Impact on Existing Tests
- `Load_NonCalcExtension_PrintsUnsupportedFormatAndContinues` (`ScriptCommandsTests.cs:71`) — **breaks** (`.csv` now loads). Fix: use `data.json` (still unsupported), keep `unsupported-format` assertion.

### Step 4: `load "PATH"` AST node + parser arm (Calc.Core)
**Rationale:** Core parsing, isolated from evaluation (parse-only tests). `load` is already in `ReservedWords.All`, so it lexes as `Identifier` and cannot be a user binding name.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/LoadStatement.cs` | create | `sealed record LoadStatement(string Path) : Expr` |
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add a `load` soft-keyword arm in `ParseStatement` (mirror the `unit` arm at line 94) + `ParseLoad()` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Parse-only RED tests |

#### Current Code (`Parser.cs:85-100`)
```csharp
private Expr ParseStatement()
{
    if (Current.Kind == TokenKind.Let) return ParseLet();
    if (Current.Kind == TokenKind.Identifier && Current.Lexeme == UnitKeyword) return ParseUnitDefinition();
    return ParseExpr(0);
}
```

#### New Code (shape)
```csharp
private const string LoadKeyword = "load";

private Expr ParseStatement()
{
    if (Current.Kind == TokenKind.Let) return ParseLet();
    if (Current.Kind == TokenKind.Identifier && Current.Lexeme == UnitKeyword) return ParseUnitDefinition();
    if (Current.Kind == TokenKind.Identifier && Current.Lexeme == LoadKeyword) return ParseLoad();
    return ParseExpr(0);
}

// loadstmt = 'load' STRING        (string-literal-only argument, spec §11)
private Expr ParseLoad()
{
    var loadToken = Advance(); // consume `load`
    if (Current.Kind != TokenKind.String)
        throw new CalcError(ErrorKind.Parse, Current.Span,
            "load requires a string-literal path", hint: "use load \"file.csv\"");
    var pathToken = Advance();
    return new LoadStatement(pathToken.Lexeme) { Span = /* span of loadToken..pathToken */ };
}
```

#### Tests to Write FIRST (RED)
```csharp
[Fact] public void ParseLoad_StringArgument_ProducesLoadStatement()  // load "x.csv" -> LoadStatement Path=="x.csv"
[Fact] public void ParseLoad_NonStringArgument_RaisesParse()         // load x ; load 5 -> ErrorKind.Parse
[Fact] public void ParseLoad_MissingArgument_RaisesParse()           // load alone
```

#### Impact on Existing Tests
- None expected. (Verify: nothing parses a bare `load` identifier successfully today — it currently produces `App(Identifier "load", …)` → eval-time undefined-name; no parser test asserts that.)

### Step 5: Evaluator dispatch + import-resolver + `Session.MergeImport` (Calc.Core)
**Rationale:** The boundary-crossing wiring; largest Core blast radius, so last among code changes. The `Session.MergeImport` primitive (5a) is landed before Step 2's `ExecuteData` is wired; the AST/parser/evaluator/resolver wiring (5b) follows Step 4.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | `MergeImport(canonicalPath, bindings)` + per-path provenance; `SetImportResolver`; `ImportResult` record |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `LoadStatement` handling in `EvaluateStatement` (silent, returns null); resolver field/ctor param; `InvalidOperationException` guard in the expression `Evaluate` switch |
| `src/Calc.Core/Interpreter.cs` | verify | `Run` stays resolver-less so `load` in `-e`/stdin raises the modelled "load not available" error |
| `tests/Calc.Core.Tests/SessionTests.cs` | modify | `MergeImport` + provenance RED tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | no-resolver + in-script-load RED tests |

#### Tests to Write FIRST (RED)
```csharp
[Fact] public void EvaluateLoad_NoResolver_RaisesUnsupportedFormat()              // CalcError(UnsupportedFormat)
[Fact] public void MergeImport_BindsColumnsIntoScope()                            // temp_celsius -> "[20.1, 20.5, 21.0, 21.3]"
[Fact] public void MergeImport_SameFileTwice_ClearsPriorFileBindings()           // re-merge {a} only -> b now Undefined, a rebound  (behavior 7)
[Fact] public void MergeImport_DifferentFile_DoesNotClearOtherFilesBindings()    // per-path provenance
[Fact] public void Session_InScriptLoad_BindsFromResolver()                      // fake resolver; Evaluate("load \"x.csv\"\ntemp_celsius") -> vector (behavior 6, no disk)
```

#### Impact on Existing Tests
- None expected — `Evaluator` ctor gains an optional defaulted parameter; `Interpreter.Run` stays resolver-less so no `-e`/stdin/golden test regresses.

### Step 6: Golden + integration (real binary)
**Rationale:** End-to-end lock; depends on everything.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `testdata/sensor_data.csv` | create | Spec §11 example body WITHOUT the `location` string column (clean-numeric slice) |
| `tests/Calc.Golden.Tests/CsvLoadGoldenTests.cs` | create | Hand-written golden via the IO path (`ScriptLoader` + `Session`) — summary + mean + vector |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Two real-binary REPL tests via `RunCliWithStdin` + `FixturePath` |

#### Fixture content (`testdata/sensor_data.csv`)
```
time,temp_celsius,pressure_kpa
0,20.1,101.3
1,20.5,101.2
2,21.0,101.1
3,21.3,101.0
```

#### Tests to Write FIRST (RED)
```csharp
// CsvLoadGoldenTests.cs (hand-written; gen-golden.py cannot load files)
[Fact] public void Golden_SensorCsv_Summary()        // "loaded 3 columns: time (4 values), temp_celsius (4 values), pressure_kpa (4 values)"
[Fact] public void Golden_SensorCsv_MeanTemp()       // mean temp_celsius -> "20.725"
[Fact] public void Golden_SensorCsv_VectorBinding()  // temp_celsius -> "[20.1, 20.5, 21.0, 21.3]"

// CliTests.cs (real binary)
[Fact] public void Cli_Repl_LoadCsv_ComputesMean_Exit0()      // RunCliWithStdin(":load <fixture>\nmean temp_celsius\n:quit\n","--repl") -> summary + 20.725, exit 0
[Fact] public void Cli_Repl_LoadCsv_VectorBinding_Exit0()      // evaluate temp_celsius -> contains [20.1, 20.5, 21.0, 21.3]
```

#### Impact on Existing Tests
- `Cli_RunFile_NonCalcExtension_Exit4` (`CliTests.cs:~2540`) — **stays green** (CLI `-f` keeps its own `.calc`-only inline check; re-plumb is P4-005). This confirms the deferral boundary.
- `gen-golden.py --check` — **stays green** (no `#=>` added to the spec; CSV needs a file fixture).

## Proposed C# Signatures

```csharp
// src/Calc.IO/ImportedColumn.cs  (namespace Calc.IO)
public sealed record ImportedColumn(string Name, VectorValue Values)
{
    public int Count => Values.Elements.Length;
}

// src/Calc.IO/CsvPipeline.cs  (namespace Calc.IO)
public static class CsvPipeline
{
    public static ImmutableArray<ImportedColumn> Process(string text, char delimiter);
}

// src/Calc.IO/DataImporter.cs  (namespace Calc.IO)
public static class DataImporter
{
    public enum ImportKind { Calc, Csv, Tsv, Unsupported }
    public static ImportKind Classify(string path);
    public static ImmutableArray<ImportedColumn> ProcessData(string text, ImportKind kind);
}

// src/Calc.IO/LoadResult.cs  (extended; namespace Calc.IO)
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error,
    ImmutableArray<ImportedColumn> Columns = default)
{
    public bool Succeeded => Error is null;
    public bool IsDataLoad => !Columns.IsDefaultOrEmpty;
}

// src/Calc.Core/Ast/LoadStatement.cs  (namespace Calc.Core.Ast)
public sealed record LoadStatement(string Path) : Expr;

// src/Calc.Core/Evaluation/Session.cs  (additions; namespace Calc.Core.Evaluation)
public sealed record ImportResult(
    string CanonicalPath,
    ImmutableArray<(string Name, CalcValue Value)> Bindings);

public void SetImportResolver(Func<string, ImportResult> resolver);
public void MergeImport(string canonicalPath, ImmutableArray<(string Name, CalcValue Value)> bindings);

// src/Calc.Core/Evaluation/Evaluator.cs  (ctor addition)
public Evaluator(UnitRegistry units, Func<string, ImportResult>? importResolver = null);
```

All new types are `sealed record` with `init`-only members; collections are `ImmutableArray<T>`; XML doc comments on every public member. User-facing failures use `CalcError`; in-scope `ErrorKind`s: `FileNotFound`, `UnsupportedFormat`, `Parse` (non-string `load` argument). CSV-content errors are P4-002.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | `Load_NonCalcExtension_ThrowsUnsupportedFormat` | breaks | Repoint to `.json`/`.xyz` |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` | `Load_NonCalcExtension_PrintsUnsupportedFormatAndContinues` | breaks | Use `data.json` |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_RunFile_NonCalcExtension_Exit4` | none (keep green) | Confirms `-f` deferral to P4-005 |
| `tests/Calc.IO.Tests/CsvPipelineTests.cs` | `Process_*` | new | Step 1 |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | `Load_CsvFile_*`, `Load_Tsv*`, `Load_Json/Unknown*` | new | Step 2 |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` | `Load_CsvFile_PrintsColumnSummary`, `Load_SingleColumnCsv_SingularWord`, `Load_CsvThenMean_*` | new | Step 3 (exact summary) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `ParseLoad_*` | new | Step 4 |
| `tests/Calc.Core.Tests/SessionTests.cs` / `EvaluatorTests.cs` | `MergeImport_*`, `EvaluateLoad_*`, `Session_InScriptLoad_*` | new | Step 5 |
| `tests/Calc.Golden.Tests/CsvLoadGoldenTests.cs` | `Golden_SensorCsv_*` | new | Step 6 |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_LoadCsv_*` | new | Step 6 |
| CI: `gen-golden.py --check` | — | none | No `#=>` added; golden hand-written |

## Risks and Edge Cases

- **Risk (highest): formatting regression** — if cells route through the literal/lexer path or omit `IsFloat:true`, `21.0` → `21` and behavior 4 fails. → **Mitigation:** per-column `ScalarValue(d, IsFloat:true)`; `Process_SensorColumn_FormatsExactly` catches it. (In scope.)
- **Risk: culture parse bug** — non-invariant parse misreads `.`/`,`. → **Mitigation:** `CultureInfo.InvariantCulture` everywhere. (In scope.)
- **Risk: Core boundary leak** — file reads in Core. → **Mitigation:** resolver delegate; `Interpreter.Run` resolver-less. (In scope.)
- **Risk: reload-clear semantics** — clearing whole session vs only the file's bindings. → **Mitigation:** per-path provenance in `Session.MergeImport`; REPL `:reload` keeps its `Clear()`. (In scope — behavior 7.)
- **Edge case: NaN in int column** — decided non-promoting (decision 5). (In scope.)
- **Edge cases IN scope:** header-only CSV (empty columns, `(0 values)`); single column; all-empty column (all-NaN vector); trailing newline; CRLF; surrounding whitespace; name collision (shadow via `Bind`).
- **Deferred to P4-002 (explicit):** header sanitization + warnings; non-numeric/string column skip + warning (fixture omits the `location` column for this reason); duplicate-name `_2` disambiguation; ragged rows / CSV parse errors (+ future `ErrorKind.CsvParse`); quoted fields / embedded delimiters (split on bare delimiter here).
- **Deferred to P4-003/004:** `.json` (`DataImporter` returns `Unsupported`).
- **Deferred to P4-005:** CLI `-f` re-plumb (CLI keeps its own `.calc`-only check).

## Golden / Property Test Plan
- **§11 golden is HAND-WRITTEN, not generated.** `gen-golden.py` only handles single-line `input #=> expected` evaluated in-process via `Interpreter.Run`; it cannot load a file or run a multi-statement REPL flow. Do not add a `#=>` line for this — `gen-golden.py --check` stays green.
- **Fixture:** `testdata/sensor_data.csv` (repo root, alongside `testdata/physics.calc`; resolved by `FixturePath` in integration tests and by the golden test walking to `Calc.sln`). Body excludes the `location` string column (P4-002 territory).
- **Golden test** (`CsvLoadGoldenTests.cs`) drives the IO path (`new ScriptLoader(FileSystem.Default)` + `Session`): summary line, `mean temp_celsius == "20.725"`, `temp_celsius == "[20.1, 20.5, 21.0, 21.3]"`.
- **Integration** (real binary): the two `Cli_Repl_LoadCsv_*` tests satisfy the DoD "integration test exercises the real binary".
- **Property test (optional, worth adding)** → `tests/Calc.IO.Tests/CsvPipelinePropertyTests.cs`: integer-only column text yields all `IntegerValue`; inserting one decimal-point cell flips the whole column to `ScalarValue(IsFloat:true)` — a round-trip lock on the per-column detection (decision 4). Follow the existing `UnitDimensionPropertyTests` style.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (from task YAML):
```bash
printf 'time,temp_celsius,pressure_kpa\n0,20.1,101.3\n1,20.5,101.2\n2,21.0,101.1\n3,21.3,101.0\n' > /tmp/sensor.csv
printf ':load /tmp/sensor.csv\nmean temp_celsius\n' | dotnet run --project src/Calc.Cli -- --repl
# expect: a "loaded 3 columns: ..." summary line and 20.725

# in a .calc script: load "sensor.csv" then temp_celsius prints [20.1, 20.5, 21.0, 21.3]
```
