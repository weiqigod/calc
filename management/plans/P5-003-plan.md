# Implementation Plan: P5-003

## Overview
Add structured function signatures to the built-in registry and surface them in three places: the REPL `:info NAME` line (with a did-you-mean for unknown names), a category-grouped Functions section in `--help`, and a `:help` mention. The registry (`BuiltinFunctions.Info`) becomes the single source of truth so the help surfaces never drift.

## Task Details
- **ID:** P5-003
- **Title:** Help system: function signatures in --help, :help, and :info
- **Phase:** P5: Polish and Configuration
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| — | (none) | — |

`dependencies: []` — nothing to gate on.

## Key Design Decisions (resolved)

These were open questions surfaced during planning; resolved here so `/execute` has no ambiguity.

1. **Task line vs. spec §9 line.** The task observable requires
   `  atan2 : built-in function, signature: atan2(y, x), arity: 2`, but the spec §9 example
   (`calc-unified-spec.md:988`) currently reads `  atan2 : built-in function, arity: 2`
   (no `signature:` segment). The task is the explicit work order to add signatures, so we
   implement the **task line** and update the spec §9 example (lines 987–990) to match, so the
   doc and the locked test agree. Decision: **implement the task line; update spec §9 example.**

2. **Description text for `atan2`.** The spec §9 example shows a two-line description that
   differs in wording from the current registry entry
   (`"Quadrant-correct arctangent of y/x. Respects the --angle mode."`). To minimise churn and
   keep one source of truth, we **keep the current single-line registry description** and update
   the spec §9 example's description lines to match the registry. The behaviour tests only require
   "its description" + the angle-mode note, both satisfied by the current text.

3. **Signature representation.** Structured `Signature(Parameters, RequiredCount, ReturnHint)`
   record (not a preformatted string), so one renderer produces `atan2(y, x)`,
   `round(x[, places])`, and `clamp(x, lo, hi) -> value`, and both `:info` and `--help` render
   from the same data. Chosen over a flat string so the renderer is unit-testable and optional
   args / return hints are first-class.

4. **`:info` shows no return hint; `--help` may.** The observable requires `:info atan2` to render
   exactly `atan2(y, x)` (no `-> angle`). `RenderSignature` takes an `includeReturnHint` flag:
   `:info` passes `false`, `--help` passes `true`. `atan2` keeps `ReturnHint = "angle"` in the
   registry but `:info` omits it.

5. **Did-you-mean crosses no module boundary.** `StringDistance` is `internal` to `Calc.Core`
   and visible only to `Calc.Core.Tests` (`Calc.Core.csproj:8-12`), **not** to `Calc.Repl`. So we
   expose a **public** `BuiltinFunctions.ClosestBuiltin(name)` in `Calc.Core` that wraps
   `StringDistance.ClosestMatch(name, Table.Keys)`; `ReplCommands` calls that. No
   `InternalsVisibleTo` grant to `Calc.Repl`; `Calc.Core` stays I/O-free (pure data added only).

6. **`min`/`max` dual arity.** A single `Signature` cannot express both `min(v)` and `min(a, b)`.
   We render the representative form `min(v)` / `max(v)` and rely on the existing
   `arity: "1 vector or 2 scalars"` segment (unchanged) to convey the dual form. No special-case
   literal field is added — keeps the record simple.

7. **Constants out of scope.** `pi`, `tau`, `e`, `phi` live in `Constants`, not `Table`, so
   `:info pi` already reports "not a built-in" (and `ClosestBuiltin` searches only function names,
   so it will not suggest a unit/constant). Unchanged; not added to the Functions section.

8. **`--help` grouping.** No category field exists today. Add a `Category` string to `BuiltinInfo`
   (mirrors the proven `UnitCatalog`/`:units` "category: members" pattern). `--help` iterates a new
   `BuiltinFunctions.Catalog` accessor that groups by category in a fixed, deterministic order.

## Implementation Steps

Ordered smallest-blast-radius first: registry data model (Step 1) → REPL `:info` (Step 2) →
REPL `:help` (Step 3) → CLI `--help` (Step 4) → spec example sync (Step 5).

---

### Step 1: Extend `BuiltinInfo` with `Signature` + `Category`; add `RenderSignature`, `ClosestBuiltin`, `Catalog`
**Rationale:** This is the data-model change every renderer reads from; doing it first makes the registry the single source of truth before any surface touches it. It is contained entirely within `Calc.Core` and is forced-correct by the existing `EveryBuiltin_HasInfoMetadata` invariant (all 49 entries must compile with the new fields).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add `Signature` record; extend `BuiltinInfo`; populate all 49 `Info` entries with signature + category; add `RenderSignature`, `ClosestBuiltin`, `Catalog`. |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add render/catalog/did-you-mean unit tests + extend the metadata invariant. |

#### Current Code
`src/Calc.Core/Functions/BuiltinFunctions.cs:117`
```csharp
public sealed record BuiltinInfo(string Arity, string Description);
```
`Info` table entries (current shape, lines 122–196), e.g.:
```csharp
["atan2"] = new("2", "Quadrant-correct arctangent of y/x. Respects the --angle mode."),
["round"] = new("1 or 2", "Round to the nearest integer, or to n decimal places (round-half-even)."),
["clamp"] = new("3", "Bound x to the range [lo, hi]."),
["min"] = new("1 vector or 2 scalars", "Minimum: smallest element of a vector, or the smaller of two scalars."),
```
`TryGetInfo` / `Names` (lines 206–213):
```csharp
public static bool TryGetInfo(string name, out BuiltinInfo info) =>
    Info.TryGetValue(name, out info!);

public static IEnumerable<string> Names => Table.Keys;

public static bool IsBuiltin(string name) => Table.ContainsKey(name);
```

#### New Code
Add the `Signature` record and extend `BuiltinInfo` (keep the XML docs, add params):
```csharp
/// <summary>
/// A structured function signature: ordered parameter names, how many are required
/// (any beyond that render as optional, e.g. <c>round(x[, places])</c>), and an
/// optional return-value hint (e.g. <c>"angle"</c>, <c>"value"</c>).
/// </summary>
/// <param name="Parameters">Ordered parameter names, e.g. <c>["y", "x"]</c>.</param>
/// <param name="RequiredCount">How many leading parameters are required.</param>
/// <param name="ReturnHint">Optional return-value hint, or <see langword="null"/>.</param>
public sealed record Signature(
    ImmutableArray<string> Parameters,
    int RequiredCount,
    string? ReturnHint = null);

/// <summary>... (existing summary) ...</summary>
/// <param name="Arity">Human-facing arity, e.g. <c>"2"</c> or <c>"1 or 2"</c>.</param>
/// <param name="Description">A short description of the function.</param>
/// <param name="Signature">The structured call signature (parameter names + return hint).</param>
/// <param name="Category">The help category, e.g. <c>"trig"</c>, <c>"statistics"</c>.</param>
public sealed record BuiltinInfo(
    string Arity, string Description, Signature Signature, string Category);
```
Populate every `Info` entry (illustrative subset; all 49 get a signature + category):
```csharp
["atan2"] = new("2", "Quadrant-correct arctangent of y/x. Respects the --angle mode.",
    new(["y", "x"], 2, "angle"), "trig"),
["round"] = new("1 or 2", "Round to the nearest integer, or to n decimal places (round-half-even).",
    new(["x", "places"], 1), "rounding"),
["clamp"] = new("3", "Bound x to the range [lo, hi].",
    new(["x", "lo", "hi"], 3, "value"), "interpolation"),
["min"] = new("1 vector or 2 scalars", "Minimum: smallest element of a vector, or the smaller of two scalars.",
    new(["v"], 1), "statistics"),
```
Add accessors near `TryGetInfo`:
```csharp
/// <summary>
/// Renders a built-in's call signature, e.g. <c>atan2(y, x)</c>, <c>round(x[, places])</c>,
/// or (with <paramref name="includeReturnHint"/>) <c>clamp(x, lo, hi) -> value</c>.
/// </summary>
public static string RenderSignature(string name, bool includeReturnHint = false)
{
    var sig = Info[name].Signature;
    var required = string.Join(", ", sig.Parameters.Take(sig.RequiredCount));
    var optional = sig.Parameters.Skip(sig.RequiredCount).ToArray();
    var inner = optional.Length == 0
        ? required
        : $"{required}[, {string.Join(", ", optional)}]";
    var head = $"{name}({inner})";
    return includeReturnHint && sig.ReturnHint is { } hint ? $"{head} -> {hint}" : head;
}

/// <summary>The nearest built-in name within Levenshtein distance 2, or null (did-you-mean).</summary>
public static string? ClosestBuiltin(string name) =>
    StringDistance.ClosestMatch(name, Table.Keys);

/// <summary>
/// Built-in signatures grouped by category for the <c>--help</c> Functions section.
/// Categories appear in a fixed, deterministic order; presentation lives in Calc.Cli.
/// </summary>
public static IReadOnlyList<(string Category, IReadOnlyList<string> Signatures)> Catalog { get; } =
    BuildCatalog();
```
`BuildCatalog()` (private static): iterate a fixed category-order array, and for each category
collect `RenderSignature(name, includeReturnHint: true)` for every `Info` entry whose `Category`
matches, preserving `Info` insertion order within a category. Fixed order:
`elementary, trig, exp/log, rounding, interpolation, integer, combinatorics, temperature,
linear algebra, statistics, construction, collections`.
Requires `using System.Collections.Immutable;` and `using Calc.Core.Errors;` (for `StringDistance`)
at the top of the file (verify and add if absent).

Category assignment for all 49 entries:
- **elementary:** sqrt, cbrt, abs, sign, floor, ceil
- **trig:** sin, cos, tan, asin, acos, atan, atan2, hypot
- **exp/log:** exp, ln, log, log10
- **rounding:** round
- **interpolation:** clamp, lerp
- **integer:** gcd, lcm, rem
- **combinatorics:** factorial, nCr, nPr
- **temperature:** toK, toCelsius, toFahrenheit
- **linear algebra:** det, inv, norm, dot, cross, solve, transpose
- **construction:** zeros, ones, identity, linspace
- **collections:** shape, length, first, last, reverse, take, drop, sort, unique, zip, flatten, contains
- **statistics:** sum, mean, count, min, max, median, variance, stdev, nansum, nanmean, nanmedian, nanstdev, any, all

Suggested parameter names per entry (for `Signature`): single-arg numeric → `(x)`; matrix ops →
`(M)`; vector ops → `(v)`; `atan2 (y, x)`; `hypot (x, y)`; `round (x[, places])`; `clamp (x, lo, hi)`;
`lerp (a, b, t)`; `gcd/lcm/rem (a, b)`; `nCr/nPr (n, r)`; `take/drop (n, v)`; `zip (a, b)`;
`contains (v, x)`; `dot/cross (v, w)`; `solve (A, b)`; `zeros/ones/identity (n)`;
`linspace (a, b, n)`; `min/max (v)`. `/execute` finalises names; render output is what tests lock.

#### Tests to Write FIRST (RED phase)
`tests/Calc.Core.Tests/BuiltinFunctionsTests.cs`:
```csharp
[Theory]
[InlineData("atan2", false, "atan2(y, x)")]
[InlineData("round", false, "round(x[, places])")]
[InlineData("clamp", true, "clamp(x, lo, hi) -> value")]
[InlineData("clamp", false, "clamp(x, lo, hi)")]
[InlineData("sqrt", false, "sqrt(x)")]
public void RenderSignature_Builtin_ProducesExpected(string name, bool hint, string expected) =>
    Assert.Equal(expected, BuiltinFunctions.RenderSignature(name, hint));

[Theory]
[InlineData("sqr", "sqrt")]
[InlineData("sqt", "sqrt")]
[InlineData("sine", "sin")]
public void ClosestBuiltin_NearMiss_ReturnsSuggestion(string typo, string expected) =>
    Assert.Equal(expected, BuiltinFunctions.ClosestBuiltin(typo));

[Theory]
[InlineData("notafunction")]
[InlineData("zzzzzzz")]
public void ClosestBuiltin_FarMiss_ReturnsNull(string typo) =>
    Assert.Null(BuiltinFunctions.ClosestBuiltin(typo));

[Fact]
public void EveryBuiltin_HasSignatureAndCategory()
{
    foreach (var name in BuiltinFunctions.Names)
    {
        Assert.True(BuiltinFunctions.TryGetInfo(name, out var info));
        Assert.False(string.IsNullOrWhiteSpace(info.Category));
        var sig = BuiltinFunctions.RenderSignature(name);
        Assert.StartsWith(name + "(", sig);
        Assert.EndsWith(")", sig);   // balanced parens, no return hint in :info form
    }
}

[Fact]
public void Catalog_GroupsByCategory_IncludesTrigAndStatistics()
{
    var cats = BuiltinFunctions.Catalog.Select(c => c.Category).ToList();
    Assert.Contains("trig", cats);
    Assert.Contains("statistics", cats);
    var trig = BuiltinFunctions.Catalog.First(c => c.Category == "trig").Signatures;
    Assert.Contains("atan2(y, x) -> angle", trig);
}
```

#### Impact on Existing Tests
- `EveryBuiltin_HasInfoMetadata` (`BuiltinFunctionsTests.cs:805`) — still passes; only requires all
  49 entries compile and `TryGetInfo` succeeds. Forces every `new(...)` to gain the two new fields.
- `TryGetInfo_*`, `TryGetInfo_Statistics_*`, `TemperatureFunction_HasInfoMetadata`
  (lines ~511, 778–812, 1082) — pass unchanged (positional `Arity`/`Description` order preserved).

---

### Step 2: Render the signature line + did-you-mean in `ReplCommands.Info()`
**Rationale:** Depends only on Step 1's public accessors; isolated to `Calc.Repl`. Delivers behaviors #1, #2, #3, #6.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | modify | Render `signature:` segment; append a did-you-mean for unknown names. |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | Update the §9 golden assertion; add round/sin/did-you-mean cases. |

#### Current Code
`src/Calc.Repl/ReplCommands.cs:119-125`
```csharp
        if (!BuiltinFunctions.TryGetInfo(arg, out var info))
        {
            return CommandOutcome.Ok($"  '{arg}' is not a built-in");
        }

        return CommandOutcome.Ok(
            $"  {arg} : built-in function, arity: {info.Arity}\n  {info.Description}");
```

#### New Code
```csharp
        if (!BuiltinFunctions.TryGetInfo(arg, out var info))
        {
            var suggestion = BuiltinFunctions.ClosestBuiltin(arg);
            return CommandOutcome.Ok(suggestion is null
                ? $"  '{arg}' is not a built-in"
                : $"  '{arg}' is not a built-in\n  did you mean '{suggestion}'?");
        }

        var signature = BuiltinFunctions.RenderSignature(arg);
        return CommandOutcome.Ok(
            $"  {arg} : built-in function, signature: {signature}, arity: {info.Arity}\n  {info.Description}");
```
Notes: the unknown-name branch stays `CommandOutcome.Ok` (stdout) — the existing integration test
asserts the text on `Stdout`. The did-you-mean phrasing `did you mean '<x>'?` matches the existing
suggestion phrasing in `Environment.cs`/`Parser.cs`/`Evaluator.cs`. `:info` renders **without** the
return hint (default `includeReturnHint: false`), so `atan2` → `atan2(y, x)`.

#### Tests to Write FIRST (RED phase)
`tests/Calc.Repl.Tests/ReplCommandsTests.cs` — update one, add four:
```csharp
// UPDATE: this becomes the hand-written spec §9 golden (behavior #1)
[Fact]
public void Dispatch_Info_KnownBuiltin_PrintsSignatureArityAndDescription()
{
    var outcome = ReplCommands.Dispatch(":info atan2", new Session());
    Assert.False(outcome.Exit);
    Assert.Contains("atan2 : built-in function, signature: atan2(y, x), arity: 2", outcome.Output);
    Assert.Contains("arctangent", outcome.Output);     // description
}

[Fact]   // behavior #2
public void Dispatch_Info_Round_ShowsOptionalArgSignature()
{
    var outcome = ReplCommands.Dispatch(":info round", new Session());
    Assert.Contains("signature: round(x[, places])", outcome.Output);
}

[Fact]   // behavior #6
public void Dispatch_Info_Sin_NotesAngleMode()
{
    var outcome = ReplCommands.Dispatch(":info sin", new Session());
    Assert.Contains("--angle", outcome.Output);
}

[Fact]   // behavior #3 (close match)
public void Dispatch_Info_UnknownName_WithCloseMatch_PrintsDidYouMean()
{
    var outcome = ReplCommands.Dispatch(":info sqt", new Session());
    Assert.False(outcome.Exit);
    Assert.Contains("not a built-in", outcome.Output);
    Assert.Contains("did you mean 'sqrt'?", outcome.Output);
}

[Fact]   // behavior #3 (no close match)
public void Dispatch_Info_UnknownName_NoCloseMatch_NoSuggestion()
{
    var outcome = ReplCommands.Dispatch(":info zzzzzzz", new Session());
    Assert.Contains("not a built-in", outcome.Output);
    Assert.DoesNotContain("did you mean", outcome.Output);
}
```

#### Impact on Existing Tests
- `Dispatch_Info_KnownBuiltin_PrintsArityAndDescription` (`ReplCommandsTests.cs:152`) — **breaks**;
  the substring `atan2 : built-in function, arity: 2` is no longer contiguous (now split by
  `signature: atan2(y, x), `). Replaced by `Dispatch_Info_KnownBuiltin_PrintsSignatureArityAndDescription` above.
- `Dispatch_Info_Sqrt_PrintsArityOne` (line 160, asserts `arity: 1`) — passes (`arity: 1` segment
  preserved at line end).
- `Dispatch_Info_UnknownName_PrintsNotBuiltinAndContinues` (line 168, `notafunction`) — passes
  (`notafunction` has no ≤2 match → no `did you mean`; `not a built-in` still present).
- `Dispatch_Info_NoArg_ReturnsUsageError` (line 184) — unchanged path, passes.

---

### Step 3: Mention signatures in the REPL `:help` text
**Rationale:** One-line text change in `Calc.Repl`; delivers behavior #5. Tiny blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | modify | Update the `:info NAME` row in `HelpText()` to advertise signatures. |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | Extend the `:help` test to assert "signature". |

#### Current Code
`src/Calc.Repl/ReplCommands.cs:190`
```
  :info NAME       show a built-in's arity and description
```

#### New Code
```
  :info NAME       show a built-in's signature, arity, and description
```

#### Tests to Write FIRST (RED phase)
Extend `Dispatch_Help_ListsTypeAndInfo` (`ReplCommandsTests.cs:194`):
```csharp
[Fact]
public void Dispatch_Help_ListsTypeAndInfo()
{
    var outcome = ReplCommands.Dispatch(":help", new Session());
    Assert.Contains(":type", outcome.Output);
    Assert.Contains(":info", outcome.Output);
    Assert.Contains("signature", outcome.Output);   // behavior #5
}
```

#### Impact on Existing Tests
- `Dispatch_Help_ListsTypeAndInfo` — extended (still asserts `:type`/`:info`, both present).
- No other test asserts the exact `:info NAME` help row text.

---

### Step 4: Add a category-grouped Functions section to CLI `--help`
**Rationale:** Largest text surface and broadest snapshot risk, so it goes last. Depends on Step 1's
`Catalog`. Delivers behavior #4 and the `--help` half of the observable.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Generate a Functions section from `BuiltinFunctions.Catalog`; update the `:info` mention. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a Functions-section integration test; update the `:info atan2` integration golden. |

#### Current Code
`src/Calc.Cli/Program.cs:546` — `HelpText()` is an expression-bodied method returning one raw
string literal (lines 547–713). The only function mention is the static line at 607:
```csharp
    Functions:  sqrt  cbrt  abs  sign  floor  ceil
```
and the `:info` mention at 650:
```csharp
    :type EXPR (show an expression's type), :info NAME (show a built-in's arity/description),
```

#### New Code
Convert `HelpText()` from an expression body to a block body that composes the static prose with a
generated Functions block. Keep the existing raw-string literal as a local (e.g. `body`), build the
Functions section from `BuiltinFunctions.Catalog`, and insert it. Cleanest approach: split the
literal so the Functions block is interpolated where the static `Functions:` line is today.

```csharp
static string HelpText()
{
    var functions = RenderFunctionsSection();
    return $$"""
    calc - a command-line calculator
    ... (unchanged prose up to the constants/special-values block) ...
    Functions:  pi  tau  e  phi are constants; built-in functions (run :info NAME in the
    REPL for full signatures + descriptions):
    {{functions}}
    (Function application: f x  or  f(x) — binds tighter than operators)
    ... (rest of the prose unchanged) ...
    """;
}

// One line per category: "  <category>: sig1, sig2, ..." (mirrors the :units rendering style).
static string RenderFunctionsSection()
{
    var sb = new System.Text.StringBuilder();
    var first = true;
    foreach (var (category, signatures) in BuiltinFunctions.Catalog)
    {
        if (!first) sb.Append('\n');
        first = false;
        sb.Append("      ").Append(category).Append(": ").Append(string.Join(", ", signatures));
    }
    return sb.ToString();
}
```
Notes:
- Use a `$$"""..."""` raw interpolated literal so `{{functions}}` is substituted while the many
  literal `{`/`}` in the prose (e.g. `[i, j]`, `{}`) are unaffected — but **verify**: a `$$` literal
  only treats `{{ }}` as interpolation, single braces are literal, which is what we want. The body
  contains no `{{`/`}}` sequences today (confirm during execute).
- The indent (`"      "` = 6 spaces) keeps the generated lines visually nested under the heading,
  matching the indentation of surrounding help prose.
- Replace the static `Functions:  sqrt  cbrt  abs  sign  floor  ceil` line (607) entirely.
- Update the `:info` mention at line 650 to
  `:info NAME (show a built-in's signature/arity/description)`.
- `Program.cs` already references `Calc.Core` directly (its `using Calc.Core...`), so reading
  `BuiltinFunctions.Catalog` from the CLI is in-bounds (`Calc.Cli → Calc.Core` is allowed).

#### Tests to Write FIRST (RED phase)
`tests/Calc.Integration.Tests/CliTests.cs`:
```csharp
[Fact]   // behavior #4 — real binary
public void Cli_Help_ShowsFunctionsSectionWithSignatures()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("trig:", result.Stdout);
    Assert.Contains("atan2(y, x) -> angle", result.Stdout);
    Assert.Contains("clamp(x, lo, hi) -> value", result.Stdout);
    Assert.Contains("statistics:", result.Stdout);
}

// UPDATE: integration twin of the §9 golden (piped :info session, real binary)
[Fact]
public void Cli_Repl_InfoCommand_ReportsSignatureArityAndDescription_Exit0()
{
    var result = RunCliWithStdin(":info atan2\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("atan2 : built-in function, signature: atan2(y, x), arity: 2", result.Stdout);
}
```

#### Impact on Existing Tests
- `Cli_Repl_InfoCommand_ReportsArityAndDescription_Exit0` (`CliTests.cs:1169`, asserts
  `atan2 : built-in function, arity: 2`) — **breaks**; replaced by the updated test above.
- `Cli_Repl_InfoCommand_Sqrt_ReportsArityOne_Exit0` (line 1177, asserts `arity: 1`) — passes.
- `Cli_Repl_InfoCommand_UnknownName_ContinuesSession_Exit0` (line 1185, `notafunction`) — passes
  (no close match → no `did you mean`; `not a built-in` and the continued `4` both present).
- `Cli_Help_DocumentsTypeAndInfo` (line 1203, asserts `Contains(":type")`, `Contains(":info")`) —
  passes (both substrings remain after the mention rewrite).
- All other `Cli_Help_*` tests assert on specific prose phrases that are **not** removed (verified:
  none assert on the `Functions:  sqrt cbrt …` line being replaced). They pass.

---

### Step 5: Sync the spec §9 example to the shipped `:info` line
**Rationale:** Documentation truth-up; no code. Keeps the spec example consistent with the locked
behaviour (Decision 1 & 2). No golden corpus regeneration is needed because the spec's `:info` fence
is **untagged** (not ```calc), so `gen-golden.py` does not scan it and `--check` stays green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `calc-unified-spec.md` | modify | Update the §9 `:info atan2` example (lines 987–990) to the shipped line + registry description. |

#### Current Code
`calc-unified-spec.md:987-990`
```
calc> :info atan2
  atan2 : built-in function, arity: 2
  Quadrant-correct arctangent. Returns angle from positive x-axis to point (x, y).
  Respects --angle mode.
```

#### New Code
```
calc> :info atan2
  atan2 : built-in function, signature: atan2(y, x), arity: 2
  Quadrant-correct arctangent of y/x. Respects the --angle mode.
```

#### Tests to Write FIRST (RED phase)
None (documentation). The behaviour is locked by the Step 2 hand-written golden
(`Dispatch_Info_KnownBuiltin_PrintsSignatureArityAndDescription`) and the Step 4 integration twin.

#### Impact on Existing Tests
- `scripts/gen-golden.py --check` — passes (untagged fence not scanned). Confirm in `ci-local.sh`.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `Dispatch_Info_KnownBuiltin_PrintsArityAndDescription` | breaks | rewrite as `…PrintsSignatureArityAndDescription` (§9 golden) |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `Dispatch_Info_Sqrt_PrintsArityOne` | none | — |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `Dispatch_Info_UnknownName_PrintsNotBuiltinAndContinues` | none | verify `notafunction` → no suggestion |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `Dispatch_Help_ListsTypeAndInfo` | extend | add `Contains("signature")` |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_InfoCommand_ReportsArityAndDescription_Exit0` | breaks | rewrite to new full line |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_InfoCommand_Sqrt_ReportsArityOne_Exit0` | none | — |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_InfoCommand_UnknownName_ContinuesSession_Exit0` | none | — |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Help_DocumentsTypeAndInfo` | none | — |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `EveryBuiltin_HasInfoMetadata` + all `TryGetInfo_*` | none (recompile) | entries gain 2 fields; positional order preserved |
| NEW `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | render/catalog/closest + `EveryBuiltin_HasSignatureAndCategory` | add | Step 1 |
| NEW `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | round/sin/did-you-mean (2) | add | Step 2 |
| NEW `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Help_ShowsFunctionsSectionWithSignatures` | add | Step 4 |

## Risks and Edge Cases
- **Risk: spec/task line conflict.** → **Mitigation:** Decision 1 — implement the task line, update
  the spec §9 example (Step 5) so doc and locked test agree.
- **Risk: module-boundary breach (calling `internal StringDistance` from `Calc.Repl`).** →
  **Mitigation:** Decision 5 — expose public `BuiltinFunctions.ClosestBuiltin`; no `InternalsVisibleTo`
  grant; `Calc.Core` stays I/O-free.
- **Risk: `$$"""` interpolation collides with literal braces in the help prose.** →
  **Mitigation:** `$$` treats only `{{ }}` as interpolation; single braces (e.g. `[i, j]`, `{}`) are
  literal. Confirm no `{{`/`}}` sequence exists in the prose during execute; if one appears, escape it.
- **Risk: `Catalog` ordering non-deterministic** (`Dictionary` insertion order is not contractual). →
  **Mitigation:** `BuildCatalog` imposes a fixed category-order array and preserves `Info` insertion
  order within a category, so `--help` output is stable.
- **Edge case: `min`/`max` dual arity.** → **Handling:** render `min(v)`/`max(v)`; the unchanged
  `arity: "1 vector or 2 scalars"` segment conveys the scalar form (Decision 6).
- **Edge case: constants (`pi`, `e`, …).** → **Handling:** not in `Table`; `:info pi` reports "not a
  built-in"; `ClosestBuiltin` searches only function names, so no unit/constant is suggested
  (Decision 7).
- **Edge case: user-defined function.** → **Handling:** `:info f` for a `let`-bound `f` reports
  "not a built-in" (unchanged); `:info` is built-in-only by design.
- **Edge case: did-you-mean false positive on a real near-name.** → **Handling:** distance ≤ 2 per
  CLAUDE.md; verified `sqt`→`sqrt` (1), `notafunction`/`zzzzzzz`→none. Acceptable.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
./scripts/ci-local.sh   # authoritative gate (includes gen-golden.py --check)
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- --help                       # Functions section, grouped by category
printf ':info atan2\n' | dotnet run --project src/Calc.Cli -- --repl
# expect: "  atan2 : built-in function, signature: atan2(y, x), arity: 2" + description lines
```
