# Implementation Plan: P4-002

## Overview
Harden the CSV/TSV import pipeline (`Calc.IO`): sanitize headers into valid identifiers, skip
non-numeric columns with a warning, disambiguate duplicate names with `_2`/`_3` suffixes, raise a
`csv-parse` error on ragged rows, and handle real-world CSV edge cases (quoted fields, escaped
delimiters, BOM, mixed line endings) — surfacing all advisories through the existing `:load` summary.

## Task Details
- **ID:** P4-002
- **Title:** CSV robustness: header sanitization, skipped columns, duplicates, csv-parse errors
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P4-001 | CSV import / `:load` | done |

## Key Architectural Decisions

1. **Hand-rolled parser, NOT CsvHelper.** P4-001 shipped a hand-rolled `string.Split` parser; the task
   asks for "the approach most consistent with what P4-001 chose." CLAUDE.md's sanctioned-dependency
   list omits CsvHelper (engineering §12 only says "*consider*" it; §15 lists it advisorily). calc is
   "self-contained and offline by design" and ships as a single static binary. The required edge cases
   (quoted fields, escaped `""`, embedded delimiters/newlines, BOM, mixed CRLF/LF) are a small,
   well-bounded RFC-4180 state machine. **Decision: add an internal `DelimitedTextReader`** rather than
   a NuGet dependency. (If a reviewer overrides: swap `DelimitedTextReader.ReadRows` for a CsvHelper
   adapter; the rest of the plan is parser-agnostic.)

2. **SanitizeHeader lowercases** (spec wins over engineering §9.1). The spec §11 golden shows
   `"Sensor ID" -> sensor_id` and `"Temp (°C)" -> temp_c` — both lowercased. Engineering §9.1
   pseudocode does not lowercase; CLAUDE.md says "If the two disagree on behaviour, the product spec
   wins." So `Sanitize` lowercases as its final step.

3. **Data-load warnings are plain `string`s carried on `LoadResult`, not `CalcWarning`.** Spec §11
   renders them as bare lines appended to the `:load` stdout summary (`skipped ...`,
   `warning: renamed columns: ...`), not the `Warning[kind]` stderr format that `CalcWarning` forces.
   `LoadResult` lives in `Calc.IO`; a `ImmutableArray<string>` is the minimal carrier. The existing
   `SessionResult.SafeWarnings`/`CalcWarning` channel (evaluation-time shadow warnings) is unrelated
   and stays as-is.

4. **`csv-parse` error is thrown, not returned.** `CsvPipeline.Process` throws
   `CalcError(ErrorKind.CsvParse, …)` on a ragged row; it propagates through
   `DataImporter.ProcessData` → `ScriptLoader.ExecuteData` → `ScriptCommands.Load`'s existing
   `catch (CalcError)` (line 92), which already formats it via `ErrorFormatter.Format`. No new
   error-routing code is needed.

5. **Row numbering: 1-based, header is row 1.** Spec example `at row 15: expected 4 columns, found 3`
   for a 4-column file implies the header is row 1 and data rows are 2..N. A data row at 0-based list
   index `r` reports as `r + 1`. The full `at row N: expected X columns, found Y` text is baked into
   the `CalcError` message (with `SourceSpan.None`, so `ErrorFormatter` adds no `at line/col` suffix),
   reproducing the spec exactly.

## Implementation Steps

### Step 1: Add `ErrorKind.CsvParse`
**Rationale:** Leaf change in `Calc.Core` with zero dependencies; unblocks the throw site. `ErrorFormatter` auto-kebabs PascalCase, so `CsvParse` renders as `csv-parse` with no formatter change.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `CsvParse` enum member after `EmptyCollection` |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Assert `CsvParse` renders as `csv-parse` |

#### Current Code
```csharp
    /// <summary>An aggregate (mean/median/…) that requires a non-empty collection was
    /// given an empty one. Renders as <c>empty-collection</c> (spec §7).</summary>
    EmptyCollection,
}
```

#### New Code
```csharp
    /// <summary>An aggregate (mean/median/…) that requires a non-empty collection was
    /// given an empty one. Renders as <c>empty-collection</c> (spec §7).</summary>
    EmptyCollection,

    /// <summary>A CSV/TSV data file whose data rows do not all match the header's column
    /// count (or is otherwise malformed) during <c>load</c>. Renders as <c>csv-parse</c>
    /// (spec §11). Carries the offending 1-based row number in its message.</summary>
    CsvParse,
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void KindToken_CsvParse_RendersKebab() =>
    Assert.Equal("csv-parse", ErrorFormatter.KindToken(ErrorKind.CsvParse));
```
(If `KindToken` is not public, assert via a formatted `CalcError` instead: `Assert.Contains("Error[csv-parse]", ErrorFormatter.Format(new CalcError(ErrorKind.CsvParse, SourceSpan.None, "x")))`.)

#### Impact on Existing Tests
- No existing tests affected (additive enum member).

---

### Step 2: Add `HeaderSanitizer` (pure function)
**Rationale:** Pure, independently testable, nothing depends on it yet; the riskiest correctness surface (Unicode, leading digit, empty result) is isolated and table-tested first.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/HeaderSanitizer.cs` | create | Internal static `Sanitize(string raw)` |
| `tests/Calc.IO.Tests/HeaderSanitizerTests.cs` | create | Table-driven `[Theory]` |

#### New Code
```csharp
namespace Calc.IO;

/// <summary>Converts raw CSV/TSV header text into a valid calc identifier
/// (engineering §9.1, refined by spec §11): trim, spaces and hyphens become
/// underscores, non-ASCII characters are stripped, the result is lowercased, and a
/// leading digit gets an underscore prefix.</summary>
internal static class HeaderSanitizer
{
    /// <summary>Sanitizes one header. Returns the empty string when nothing survives
    /// (the caller substitutes a positional fallback name such as <c>column_3</c>).</summary>
    public static string Sanitize(string raw)
    {
        var trimmed = raw.Trim();
        var sb = new System.Text.StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            if (ch is ' ' or '-') sb.Append('_');
            else if (char.IsAsciiLetterOrDigit(ch) || ch == '_') sb.Append(ch);
            // else: drop (non-ASCII, punctuation)
        }

        var result = sb.ToString().ToLowerInvariant();
        if (result.Length > 0 && char.IsAsciiDigit(result[0])) result = "_" + result;
        return result;
    }
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("Sensor ID", "sensor_id")]        // space->_, lowercased (spec golden)
[InlineData("Temp (°C)", "temp_c")]           // strip '°','(',')'; "Temp _C" -> temp_c
[InlineData("Rel. Humidity", "rel_humidity")] // '.' stripped, space->_, lowercase
[InlineData("3d_pos", "_3d_pos")]             // leading-digit underscore (behavior 2)
[InlineData("location", "location")]          // unchanged
[InlineData("temp_c", "temp_c")]              // already clean (no rename)
[InlineData("a-b", "a_b")]                    // hyphen->_
[InlineData("  x  ", "x")]                    // trim
[InlineData("°°°", "")]                       // all non-ASCII -> empty (edge case)
[InlineData("café", "caf")]                   // 'é' stripped
[InlineData("naïve", "nave")]                 // 'ï' stripped
public void Sanitize_VariousHeaders_ProducesValidIdentifier(string raw, string expected) =>
    Assert.Equal(expected, HeaderSanitizer.Sanitize(raw));
```

#### Impact on Existing Tests
- No existing tests affected (new file).

---

### Step 3: Add `DelimitedTextReader` (RFC-4180 + BOM + mixed line endings)
**Rationale:** Replaces naive `Split` with quoted-field/escaped-delimiter/BOM handling, but is a pure text→rows function testable in isolation before wiring into `Process`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/DelimitedTextReader.cs` | create | Internal static `ReadRows(string text, char delimiter)` |
| `tests/Calc.IO.Tests/DelimitedTextReaderTests.cs` | create | `[Fact]` cases for quoting/BOM/CRLF |

#### New Code
```csharp
namespace Calc.IO;

/// <summary>Splits delimited text (CSV/TSV) into rows of fields, honoring RFC-4180
/// quoting: double-quoted fields may contain the delimiter, line breaks, and escaped
/// quotes (<c>""</c>). Strips a leading UTF-8/UTF-16 BOM. Handles LF, CRLF, and mixed
/// line endings. Pure text -> rows; no type inference, no header logic.</summary>
internal static class DelimitedTextReader
{
    /// <summary>Parses the full text into rows. Each row is the list of unescaped field
    /// strings (surrounding quotes removed, <c>""</c> collapsed to <c>"</c>). Returns an
    /// empty list for empty input; drops a single trailing empty record from a final
    /// line break.</summary>
    public static List<string[]> ReadRows(string text, char delimiter);
    // State machine: StartOfField / InUnquoted / InQuoted / AfterClosingQuote.
    // Strip a leading '﻿' before parsing. A record ends only on an UNQUOTED
    // line break (\n or \r\n); a quoted line break stays inside the field.
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] public void ReadRows_QuotedFieldWithDelimiter_KeepsAsOneField()   // "a,b",c -> ["a,b","c"]
[Fact] public void ReadRows_EscapedQuoteInsideQuotes_Unescaped()         // "she said ""hi""" -> she said "hi"
[Fact] public void ReadRows_LeadingBom_Stripped()                        // "﻿a\n1\n" first header == "a"
[Fact] public void ReadRows_MixedCrlfAndLf_BothSplit()                   // "a\r\n1\n2\r\n"
[Fact] public void ReadRows_QuotedNewline_StaysInField()                 // "a\nb" one field across a break
[Fact] public void ReadRows_TabDelimiter_Splits()                        // delimiter '\t'
[Fact] public void ReadRows_EmptyText_ReturnsEmpty()
[Fact] public void ReadRows_TrailingNewline_NoEmptyTrailingRow()
```

#### Impact on Existing Tests
- No existing tests affected (new file).

---

### Step 4: Add `CsvParseResult` and rewrite `CsvPipeline.Process`
**Rationale:** The structural change — return a richer result carrying columns + warnings, skip non-numeric columns, disambiguate duplicates, throw `CsvParse` on ragged rows — lands once Steps 1-3 exist. This is the largest blast-radius change in `Calc.IO`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/CsvParseResult.cs` | create | Public record `(Columns, Warnings)` |
| `src/Calc.IO/CsvPipeline.cs` | modify | Rewrite `Process` to return `CsvParseResult`; use the new helpers; skip/duplicate/throw logic |
| `tests/Calc.IO.Tests/CsvPipelineTests.cs` | modify | New behavior tests + migrate ~16 call sites to `.Columns` |

#### New Code (CsvParseResult)
```csharp
using System.Collections.Immutable;

namespace Calc.IO;

/// <summary>The outcome of parsing a CSV/TSV document: the numeric columns that became
/// bindings, plus non-fatal advisories (renamed headers, skipped non-numeric columns,
/// duplicate-name disambiguation) to surface to the user.</summary>
/// <param name="Columns">Numeric columns, in header order, with sanitized/disambiguated names.</param>
/// <param name="Warnings">Human-readable advisory lines, already formatted
/// (e.g. <c>skipped 1 non-numeric column: location</c>).</param>
public sealed record CsvParseResult(
    ImmutableArray<ImportedColumn> Columns,
    ImmutableArray<string> Warnings);
```

#### New Code (Process — flow, not verbatim)
```csharp
public static CsvParseResult Process(string text, char delimiter)
{
    var rows = DelimitedTextReader.ReadRows(text, delimiter);
    if (rows.Count == 0)
        return new CsvParseResult(ImmutableArray<ImportedColumn>.Empty, ImmutableArray<string>.Empty);

    var header = rows[0];
    var colCount = header.Length;

    // 1. Ragged-row check (1-based, header is row 1) -> throw CsvParse on first mismatch.
    for (var r = 1; r < rows.Count; r++)
        if (rows[r].Length != colCount)
            throw new Calc.Core.Errors.CalcError(
                Calc.Core.Errors.ErrorKind.CsvParse,
                Calc.Core.Ast.SourceSpan.None,
                $"at row {r + 1}: expected {colCount} columns, found {rows[r].Length}",
                hint: "check for missing or extra delimiters on this row");

    // 2. Sanitize headers; collect rename pairs (rawTrimmed != sanitized);
    //    substitute fallback "column_{i+1}" for empty results.
    // 3. Build column-major cells (trimmed).
    // 4. Classify each column numeric (every non-empty cell parses as decimal) vs non-numeric.
    // 5. Skip non-numeric columns -> record "skipped" warning (sanitized names).
    // 6. Disambiguate duplicate names among KEPT columns via a HashSet probe (_2,_3,...)
    //    -> record "renamed duplicate columns" warning.
    // 7. Emit warnings in order: skipped, duplicates, renamed (see §Warning ordering).
    // Decimal typing preserved exactly: IntegerValue((long)parsed) vs ScalarValue(parsed, IsFloat:true).
}
```

**Numeric classification rule:** a column is numeric iff *every non-empty cell* parses as
`decimal` (`NumberStyles.Float`, `InvariantCulture`). Empty cells are allowed and become `NaNValue`.
A fully-empty column (header-only file) is numeric (preserves `Process_HeaderOnly_*`). One
non-numeric cell makes the whole column non-numeric → skipped.

**Duplicate probe (collision-safe):** maintain a `HashSet<string>` of assigned names; for each kept
sanitized name, if already taken, append `_2`, `_3`, … until free. Handles
`value, value, value_2` → `value, value_2, value_3`.

#### Warning string formats (emitted by `Process`, rendered verbatim by REPL)
- **Skipped:** `skipped {k} non-numeric column[s]: name1, name2` (singular/plural).
- **Duplicate:** `renamed duplicate columns: value -> value_2` (one entry per disambiguated name; includes the `_2` name so `Assert.Contains("value_2")` passes).
- **Renamed:** `warning: renamed columns: "Sensor ID" -> sensor_id, "Temp (°C)" -> temp_c` (one entry per header where `rawTrimmed != sanitized`; spec §11 line 1452).

**Warning ordering:** `loaded ...` line first (REPL), then `skipped ...`, then `renamed duplicate columns: ...`, then `warning: renamed columns: ...`. Skipped-before-renamed matches BOTH the spec §11 example (lines 1238-1239) and the task observable wording. Pin the order in tests.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] public void Process_NonNumericColumn_SkippedAndWarned()
    // "a,location\n1,lab-a\n2,lab-b\n" -> Columns=[a]; warning "skipped 1 non-numeric column: location"
[Fact] public void Process_NonAsciiHeader_RenamedAndWarned()
    // "Temp (°C)\n20.1\n" -> col "temp_c"; warning contains "renamed columns:" and "temp_c"
[Fact] public void Process_LeadingDigitHeader_GetsUnderscore()
    // "3d_pos\n1\n" -> col "_3d_pos"
[Fact] public void Process_DuplicateHeaders_SuffixedAndWarned()
    // "value,value\n1,2\n" -> names ["value","value_2"]; warning contains "value_2"
[Fact] public void Process_DuplicateCollidesWithExistingSuffix_BumpsFurther()
    // "value,value,value_2\n1,2,3\n" -> ["value","value_2","value_3"]
[Fact] public void Process_AllColumnsNonNumeric_NoColumnsAllSkipped()
    // "name,city\nbob,nyc\n" -> Columns empty; two skipped names in warning
[Fact] public void Process_HeaderOnly_StillNumericEmptyColumns()         // regression
[Fact] public void Process_EmptyHeaderSanitizesToEmpty_FallbackName()
    // "°°°\n1\n" -> col "column_1"; rename warning present
[Fact] public void Process_MixedNumericAndNonNumericCells_ColumnIsNonNumeric_Skipped()
    // "x\n1\nabc\n" -> x skipped
[Fact] public void Process_RaggedRow_ThrowsCsvParseWithRowNumber()
    // header 4 cols + 13 good data rows + 1 short row -> "at row 15: expected 4 columns, found 3"
[Fact] public void Process_NonNumericDuplicate_SkippedThenNoSuffixNeeded()
    // numeric "value" + non-numeric "value" -> skip non-numeric first, surviving "value" needs no suffix
[Fact] public void Process_LeadingBomViaProcess_HeaderClean()            // "﻿a\n1\n" -> col "a"
```

#### Impact on Existing Tests
- `tests/Calc.IO.Tests/CsvPipelineTests.cs` (~16 existing call sites): `Process` now returns
  `CsvParseResult`, not `ImmutableArray<ImportedColumn>`. `result[0]`, `result.Length`,
  `Assert.Single(result)`, `Assert.Empty(result)`, `Assert.All(result, …)` no longer compile.
  **Fix: mechanical `result` → `result.Columns`; all other assertions unchanged.**

---

### Step 5: Thread `CsvParseResult` through `DataImporter`, `LoadResult`, and `ScriptLoader`
**Rationale:** Propagate the new return type and warnings up to the REPL boundary; smallest set of wiring changes once `Process` is in place.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/DataImporter.cs` | modify | `ProcessData` return type → `CsvParseResult` |
| `src/Calc.IO/LoadResult.cs` | modify | Add `Warnings` param + `SafeWarnings` accessor |
| `src/Calc.IO/ScriptLoader.cs` | modify | `ExecuteData` + in-script resolver use `.Columns`; thread `.Warnings` |

#### New Code (DataImporter.ProcessData)
```csharp
public static CsvParseResult ProcessData(string text, ImportKind kind)
{
    var delimiter = kind switch
    {
        ImportKind.Csv => ',',
        ImportKind.Tsv => '\t',
        _ => throw new InvalidOperationException($"ProcessData only handles CSV/TSV; got {kind}"),
    };
    return CsvPipeline.Process(text, delimiter);
}
```

#### New Code (LoadResult)
```csharp
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error,
    ImmutableArray<ImportedColumn> Columns = default,
    ImmutableArray<string> Warnings = default)
{
    /// <summary>Whether the load completed without any script error.</summary>
    public bool Succeeded => Error is null;

    /// <summary>Whether this is a data-file load (CSV/TSV) as opposed to a .calc script load.</summary>
    public bool IsDataLoad => !Columns.IsDefault;

    /// <summary>Non-fatal advisories from a data load (renamed/skipped/duplicate columns),
    /// or an empty array. Never the default (uninitialized) array.</summary>
    public ImmutableArray<string> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<string>.Empty : Warnings;
}
```
(Adding a defaulted positional param keeps `new LoadResult(loadedNames, error)` and
`new LoadResult(empty, null, columns)` compiling.)

#### New Code (ScriptLoader.ExecuteData)
```csharp
private static LoadResult ExecuteData(
    string text, DataImporter.ImportKind kind, string canonicalPath, Session session)
{
    var result = DataImporter.ProcessData(text, kind);
    var bindings = result.Columns
        .Select(col => (col.Name, (Calc.Core.Types.CalcValue)col.Values))
        .ToImmutableArray();
    session.MergeImport(canonicalPath, bindings);
    return new LoadResult(ImmutableArray<string>.Empty, null, result.Columns, result.Warnings);
}
```
Also update the in-script resolver (lines 144-147): `DataImporter.ProcessData(...)` → use `.Columns`
in the `.Select`. (In-script `load` has no warning carrier via `ImportResult`; advisory text is
dropped there — documented limitation; the task observable is `:load`. Skip/duplicate STILL apply on
that path because they live in `Process`, so no incorrect bindings.)

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.IO.Tests/ScriptLoaderTests.cs
[Fact] public void Load_RaggedCsv_ReturnsCsvParseError_OrThrows()
    // load a 3-col header + a 2-col row via InMemoryFiles -> CalcError(CsvParse) surfaces
[Fact] public void Load_MessyCsv_LoadResultCarriesWarnings()
    // sensor-style messy csv -> result.SafeWarnings contains skipped + renamed entries
```

#### Impact on Existing Tests
- `tests/Calc.IO.Tests/ScriptLoaderTests.cs` clean-CSV cases: none break — `ExecuteData` still
  returns a `LoadResult` with the same `Columns` shape; `Warnings` defaults to empty for clean input.

---

### Step 6: Render warnings in the REPL `:load` summary
**Rationale:** Pure formatting; depends on warnings being present on `LoadResult`. Keeps clean-CSV output byte-identical (warning loop is empty), so existing REPL tests stay green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ScriptCommands.cs` | modify | `FormatLoadResult` appends each warning line under the summary |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` | modify | Messy/duplicate/ragged `:load` cases |

#### Current Code (FormatLoadResult data branch)
```csharp
        if (result.IsDataLoad)
        {
            var n = result.Columns.Length;
            var noun = n == 1 ? "column" : "columns";
            var list = string.Join(", ", result.Columns.Select(c => $"{c.Name} ({c.Count} values)"));
            var suffix = n > 0 ? $": {list}" : string.Empty;
            // Data loads always succeed in the clean CSV path (errors are P4-002 territory).
            return CommandOutcome.Ok($"loaded {n} {noun}{suffix}");
        }
```

#### New Code
```csharp
        if (result.IsDataLoad)
        {
            var n = result.Columns.Length;
            var noun = n == 1 ? "column" : "columns";
            var list = string.Join(", ", result.Columns.Select(c => $"{c.Name} ({c.Count} values)"));
            var suffix = n > 0 ? $": {list}" : string.Empty;
            var sb = new System.Text.StringBuilder($"loaded {n} {noun}{suffix}");
            foreach (var warning in result.SafeWarnings)
            {
                sb.Append('\n');
                sb.Append(warning);
            }
            return CommandOutcome.Ok(sb.ToString());
        }
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Load_MessyCsv_AppendsSkippedAndRenamedWarnings()
{
    const string csv = "Sensor ID,Temp (°C),location\n1,20.1,lab-a\n2,20.5,lab-b\n";
    var (cmds, session) = Over("messy.csv", csv);
    var outcome = cmds.Load("messy.csv", session);
    Assert.Contains("loaded 2 columns: sensor_id (2 values), temp_c (2 values)", outcome.Output);
    Assert.Contains("skipped 1 non-numeric column: location", outcome.Output);
    Assert.Contains("renamed columns:", outcome.Output);
}

[Fact]
public void Load_DuplicateHeaders_WarnsAndBindsValue2()
{
    var (cmds, session) = Over("dup.csv", "value,value\n1,2\n3,4\n");
    var outcome = cmds.Load("dup.csv", session);
    Assert.Contains("value_2", outcome.Output);
}

[Fact]
public void Load_RaggedCsv_PrintsCsvParseError()
{
    var (cmds, session) = Over("bad.csv", "a,b,c\n1,2,3\n4,5\n");
    var outcome = cmds.Load("bad.csv", session);
    Assert.Contains("Error[csv-parse]", outcome.Error);
    Assert.Contains("at row 3: expected 3 columns, found 2", outcome.Error);
    Assert.Contains("hint:", outcome.Error);
}
```
(`Over` is the existing helper in `ScriptCommandsTests.cs`; verify it tolerates non-`.calc`/`.csv` names — it uses `InMemoryFiles` + `Classify`, which keys on extension, so `.csv` routes correctly.)

#### Impact on Existing Tests
- `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` clean-CSV cases (e.g. `loaded 0 columns`,
  `loaded 1 column:`, `loaded 3 columns: …`): none break — `SafeWarnings` is empty for clean input,
  so the appended-warning loop produces no extra lines.

---

### Step 7: Fixtures, golden test, integration tests
**Rationale:** End-to-end proof against the real binary; depends on all behavior being in place. Satisfies the DoD golden + integration requirements.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `testdata/messy_data.csv` | create | Spec §11-style sanitization + skip fixture |
| `testdata/ragged.csv` | create | Header 3 cols + a 2-col row (csv-parse) |
| `testdata/data.tsv` | create | Tab-delimited numeric fixture (.tsv path) |
| `tests/Calc.Golden.Tests/CsvLoadGoldenTests.cs` | modify | Golden for spec §11 sanitization/skip warning |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Real-binary messy/ragged/tsv `:load` cases |

**Do NOT modify `testdata/sensor_data.csv`** — it stays 3 numeric columns. Mutating it (e.g. adding
`location`) would break `Golden_SensorCsv_Summary` and `Cli_Repl_LoadCsv_*` (which assert
`loaded 3 columns`). Use the NEW `messy_data.csv` fixture for the messy case.

#### New fixture `testdata/messy_data.csv` (UTF-8, `°` as UTF-8 bytes)
```
Sensor ID,Temp (°C),location
1,20.1,lab-a
2,20.5,lab-b
```

#### Golden test (CsvLoadGoldenTests.cs — hand-written; gen-golden.py cannot do CSV)
```csharp
private static string MessyCsvPath() => /* like SensorCsvPath(), but messy_data.csv */;

[Fact]
public void Golden_MessyHeaders_RenameAndSkipWarnings()
{
    var (loader, session) = BuildSession();
    var result = loader.Load(MessyCsvPath(), session);
    Assert.True(result.IsDataLoad);
    Assert.Equal(2, result.Columns.Length);
    Assert.Equal("sensor_id", result.Columns[0].Name);
    Assert.Equal("temp_c", result.Columns[1].Name);
    Assert.Contains(result.SafeWarnings, w => w.Contains("skipped 1 non-numeric column: location"));
    Assert.Contains(result.SafeWarnings, w => w.Contains("renamed columns:"));
}
```

#### Integration tests (CliTests.cs — real binary via RunCliWithStdin / FixturePath)
```csharp
[Fact]
public void Cli_Repl_LoadMessyCsv_PrintsWarnings_Exit0()
{
    var fixture = FixturePath("messy_data.csv");
    var result = RunCliWithStdin($":load {fixture}\ntemp_c\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("loaded 2 columns: sensor_id (2 values), temp_c (2 values)", result.Stdout);
    Assert.Contains("skipped 1 non-numeric column: location", result.Stdout);
    Assert.Contains("renamed columns:", result.Stdout);
    Assert.Contains("[20.1, 20.5]", result.Stdout);
}

[Fact]
public void Cli_Repl_LoadRaggedCsv_PrintsCsvParseError_Exit0()
{
    var fixture = FixturePath("ragged.csv");
    var result = RunCliWithStdin($":load {fixture}\n2 + 2\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);                  // REPL continues after a load error
    Assert.Contains("Error[csv-parse]", result.Stderr);
    Assert.Contains("expected 3 columns, found 2", result.Stderr);
    Assert.Contains("4", result.Stdout);               // session survived
}

[Fact]
public void Cli_Repl_LoadTsv_TabDelimiter_Exit0()
{
    var fixture = FixturePath("data.tsv");
    var result = RunCliWithStdin($":load {fixture}\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("loaded", result.Stdout);
}
```
(Confirm whether REPL errors go to stdout or stderr by mirroring the existing `Cli_Repl_DivByZero`
test's assertions; adjust `Stderr`/`Stdout` accordingly during execution.)

#### Impact on Existing Tests
- None — all new fixtures and new test methods; `sensor_data.csv` untouched.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.IO.Tests/CsvPipelineTests.cs` | all ~16 existing | breaks (compile) | `result` → `result.Columns` |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | CSV cases | none | add ragged + warnings cases |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` | clean-CSV cases | none | add messy/dup/ragged cases |
| `tests/Calc.Golden.Tests/CsvLoadGoldenTests.cs` | `Golden_SensorCsv_*` | none | add `Golden_MessyHeaders_*` |
| `tests/Calc.Integration.Tests/CliTests.cs` | existing CSV cases | none | add messy/ragged/tsv cases |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | — | none | add `csv-parse` kebab test |
| gen-golden corpus (`scripts/gen-golden.py`) | — | none | CSV examples are not single-line `#=>` evaluable |

## Risks and Edge Cases
- **Risk:** Spec vs engineering lowercasing conflict. → **Mitigation:** spec wins; `Sanitize` lowercases; documented in XML doc.
- **Edge case:** Empty-string sanitization (`°°°`, all-non-ASCII). → **Handling:** positional fallback `column_{i+1}`; still emit a rename warning. Tested.
- **Edge case:** Sanitized name collides with a fallback or a later real header. → **Handling:** duplicate-disambiguation seen-set runs after sanitize+fallback over kept columns, so all collisions resolve via `_2`/`_3` probing.
- **Edge case:** BOM + quoted first field. → **Handling:** strip `﻿` as the very first step in `ReadRows`, before the state machine. Tested.
- **Risk:** Production double-BOM. `FileSystem.ReadAllText` already strips a UTF-8 BOM, but `InMemoryFiles`/direct `Process` callers may not. → **Mitigation:** stripping an absent BOM is a no-op; handle in `ReadRows` so `Process` is self-contained for unit tests.
- **Risk:** Row-number off-by-one. → **Mitigation:** 1-based, header is row 1; data row at 0-based index `r` reports `r + 1`; `Process_RaggedRow_*` constructs exactly 13 good data rows + header so the bad row is row 15, pinning the convention.
- **Risk:** `decimal` vs `double` drift. → **Mitigation:** preserve existing `decimal.TryParse` → `IntegerValue`/`ScalarValue(IsFloat:true)` typing exactly; guarded by existing `[20.1, 20.5, ...]` format tests.
- **Risk:** `TreatWarningsAsErrors=true` build (missing XML doc, unused var, nullable). → **Mitigation:** XML-doc all new public types (`CsvParseResult`, `LoadResult.Warnings`/`SafeWarnings`); keep `HeaderSanitizer`/`DelimitedTextReader` internal (covered by existing `InternalsVisibleTo("Calc.IO.Tests")`).
- **Edge case:** Quoted numeric `"1,000"`. → **Handling:** unescapes to `1,000`, which invariant float parse rejects → column treated as non-numeric and skipped. Acceptable (calc has no thousands-separator parsing); not in required behaviors.
- **Edge case:** Non-numeric column among duplicates. → **Handling:** skip-detection runs before duplicate-disambiguation, so a skipped duplicate frees its name. Tested.
- **Known limitation:** In-script `load "x.csv"` drops advisory text (no `ImportResult` warning carrier). Skip/duplicate still apply; only the warning lines are dropped. Out of scope for this task's `:load` observable.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (from task YAML):
```bash
printf 'Sensor ID,Temp (\xc2\xb0C),location\n1,20.1,lab-a\n2,20.5,lab-b\n' > /tmp/messy.csv
printf ':load /tmp/messy.csv\n' | dotnet run --project src/Calc.Cli -- --repl
# expect:
#   loaded 2 columns: sensor_id (2 values), temp_c (2 values)
#   skipped 1 non-numeric column: location
#   warning: renamed columns: "Sensor ID" -> sensor_id, "Temp (°C)" -> temp_c
```
