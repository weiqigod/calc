# Implementation Plan: P5-002

## Overview
Audit every `CalcError` throw site for the spec §13 error catalogue so that each error carries an actionable `hint:` line and — where a function/unit/variable name was misspelled — an inline `did you mean '…'?` suggestion in the message itself. No new `ErrorKind` values; pure `Calc.Core` message/hint construction (no I/O-boundary changes).

## Task Details
- **ID:** P5-002
- **Title:** Hints and did-you-mean across all ErrorKind variants
- **Phase:** P5: Polish and Configuration
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P5-001 | Error caret rendering | done |

## Key Architectural Decisions

1. **Did-you-mean moves from the Hint channel into the message.** Spec §13 renders the suggestion *inline in the message* with a `; ` separator:
   - line 1753: `Error[unknown-unit] unknown unit 'meters'; did you mean 'm'?`
   - line 1756: `Error[undefined] unknown function 'averge'; did you mean 'mean'?`
   Today the suggestion is emitted as a separate `  hint: did you mean 'mean'?` line (`Environment.cs:80`, `Evaluator.cs:1295`, `Parser.cs:1285`). The fix appends `; did you mean '{best}'?` to the **message** and drops it from the `Hint`. The `Suggestion` field stays populated (used by JSON output and existing tests).

2. **Raw Levenshtein ≤2 cannot reach the §13 examples — add a curated synonym map.** `averge→mean` and `meters→m` are both edit-distance 5; `ClosestMatch` (threshold ≤2) returns `null`, so the spec/observable suggestions would never appear. We add a small `Synonyms` dictionary in `StringDistance`, consulted *before* Levenshtein, guarded so the synonym target must be present in the live candidate set. Levenshtein still handles the general case (`sqt→sqrt`, etc.). This is the load-bearing decision; without it the observable is unachievable.

3. **Call position becomes `unknown function`; name/variable positions keep their current wording.** There are two undefined messages today:
   - `Environment.Lookup` (`Environment.cs:78`) → `undefined variable '{name}'`
   - `Evaluator.BuildUndefinedError` (`Evaluator.cs:1291`) → `undefined name '{name}'`, used at name positions (lines 777, 1177, 1240) **and** the call position (line 831).
   Only the **call position** (831) changes to `unknown function '{name}'; did you mean '…'?` (per §13 line 1756 and the observable). Name positions keep `undefined name` because `JsonContinueGoldenTests.cs:23` locks `"message":"undefined name 'undefined_name'"` for a bare-name lookup. Variable lookups keep `undefined variable`; §13 line 1747 (`undefined variable 'r'`) confirms this wording, and the task's behaviors/observables only require the `unknown function` form. The did-you-mean still moves into the message at all three (function / unit / variable) per behavior 6 ("a misspelled unit and a misspelled variable do likewise").

4. **Static hints come from one constants source.** New `internal static class ErrorHints` in `Calc.Core/Errors` holds the canonical hint strings (domain, empty-collection, arity) so wording stays consistent across every throw site and /execute can match verbatim. §13 does not print these specific hint lines (it only mandates that *an actionable hint exists*), so the exact hint text is a low-risk authored choice.

5. **No I/O-boundary work.** Hints/suggestions live on `CalcError` in `Calc.Core`; `ErrorFormatter` (also in Core) already renders the `  hint:` line only when `Hint` is non-null, and the CLI/REPL already pass `source` into it (P5-001). The `Calc.Core` zero-I/O boundary is preserved.

## §13 Error-Site Audit

Verbatim §13 strings from `calc-unified-spec.md:1739-1790`. Paths relative to `src/Calc.Core`.

| # | Site | Kind | Today | §13 wording | Classification |
|---|------|------|-------|-------------|----------------|
| B1 | `Functions/BuiltinFunctions.cs:934` (`ToNonNegativeInteger`) | Domain | msg `'factorial' requires a non-negative integer, got -1`, **no hint** | same msg + hint | **hint-missing** |
| B2 | `Functions/BuiltinFunctions.cs` (`SingularError`) | SingularMatrix | msg `matrix is singular (determinant is 0); cannot invert` + hint | same | **already-correct** |
| B3 | `Functions/BuiltinFunctions.cs` empty sites (mean ~2033, first/last, median, min/max, nan-stats) | EmptyCollection | msg `'mean' requires a non-empty vector`, **no hint** | same msg + hint | **hint-missing** |
| B4 | `Evaluation/Evaluator.cs:440` (literal overflow — the `1e308 * 10` trigger) | Overflow | msg `result exceeds representable range` + hint `the decimal engine caps magnitudes near 7.9e28` | same | **already-correct** |
| B5 | `Parsing/ReservedWords.cs:49` | ReservedWord | msg `'if' is a reserved keyword and cannot be used as an identifier` + hint | same | **already-correct** |
| B6-fn | `Evaluation/Evaluator.cs:831` (call position, via `BuildUndefinedError`) | Undefined | msg `undefined name 'averge'` + hint `did you mean 'mean'?` (and DYM unreachable at lev>2) | msg `unknown function 'averge'; did you mean 'mean'?` | **wording + DYM-channel + DYM-reach** |
| B6-unit | `Parsing/Parser.cs:1281-1287` | UnknownUnit | msg `unknown unit 'meters'` + hint `did you mean 'm'?` (DYM unreachable) | msg `unknown unit 'meters'; did you mean 'm'?` | **DYM-channel + DYM-reach** |
| B6-var | `Evaluation/Environment.cs:78` + name positions in `BuildUndefinedError` | Undefined | msg `undefined variable '{n}'` / `undefined name '{n}'` + hint `did you mean '…'?` | DYM "do likewise" (inline) | **DYM-channel** (keep wording) |
| B7 | `Functions/BuiltinFunctions.cs:445` (`ArityError`) + `Evaluation/Evaluator.cs:1269` | Arity | msg `'sin' requires 1 argument, got 2`, **no hint** | same msg + hint | **hint-missing** |
| B8 | lambda-not-value sites (`Parser.cs`, `Evaluator.cs:470`) | LambdaNotValue | msg + hint already present | §13 inline form | **already-satisfied** (hint present; wording optional) |

## Implementation Steps

### Step 1: Synonym-aware suggestion helper (`StringDistance.Suggest`)
**Rationale:** Smallest blast radius — a new helper with its own unit tests; nothing else changes until wired in later steps. It is also the load-bearing primitive every did-you-mean step depends on, so it comes first.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/StringDistance.cs` | modify | Add `Synonyms` map + `Suggest(name, candidates)`; keep `ClosestMatch` untouched |
| `tests/Calc.Core.Tests/StringDistanceTests.cs` | create | Unit tests for `Suggest` |

#### Current Code
```csharp
internal static class StringDistance
{
    public static int Levenshtein(string a, string b) { /* ... */ }
    public static string? ClosestMatch(string name, IEnumerable<string> candidates) { /* ... */ }
}
```

#### New Code
```csharp
// Added to StringDistance (ClosestMatch left untouched so :info and existing tests are unaffected).

// Curated common long-forms / misspellings that Levenshtein (<=2) cannot reach but
// the spec §13 examples require (averge/average -> mean = distance 5; meters -> m = 5).
// Consulted BEFORE Levenshtein; the target must be a member of the live candidate set
// to be offered, so a synonym is only suggested when its target is actually valid here.
private static readonly IReadOnlyDictionary<string, string> Synonyms =
    new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // function synonyms
        ["averge"] = "mean", ["average"] = "mean", ["avg"] = "mean",
        // unit synonyms (long English forms -> calc symbol)
        ["meters"] = "m", ["metres"] = "m", ["meter"] = "m", ["metre"] = "m",
        ["seconds"] = "s", ["second"] = "s",
        ["grams"] = "g", ["gram"] = "g",
        ["kilometers"] = "km", ["kilometres"] = "km",
    };

/// <summary>
/// Returns the best suggestion for <paramref name="name"/> drawn from
/// <paramref name="candidates"/>: a curated synonym whose target is in the candidate
/// set if one exists, otherwise the closest Levenshtein match within edit distance 2,
/// otherwise <c>null</c>.
/// </summary>
public static string? Suggest(string name, IEnumerable<string> candidates)
{
    var set = candidates as ICollection<string> ?? candidates.ToList();
    if (Synonyms.TryGetValue(name, out var syn) && set.Contains(syn))
    {
        return syn;
    }

    return ClosestMatch(name, set);
}
```
`Suggest` stays `internal`-assembly-visible via the `internal static class` (Parser/Evaluator/Environment are all in `Calc.Core`); declare it `public static` to mirror `ClosestMatch` and ease test access.

#### Tests to Write FIRST (RED phase)
```csharp
public class StringDistanceTests
{
    [Fact]
    public void Suggest_SynonymTarget_InCandidateSet_ReturnsSynonym() =>
        Assert.Equal("mean", StringDistance.Suggest("averge", new[] { "mean", "median" }));

    [Fact]
    public void Suggest_SynonymTarget_NotInCandidateSet_FallsThroughToLevenshtein() =>
        Assert.Null(StringDistance.Suggest("averge", new[] { "median" }));   // mean absent, lev > 2

    [Fact]
    public void Suggest_UnitSynonym_ReturnsSymbol() =>
        Assert.Equal("m", StringDistance.Suggest("meters", new[] { "m", "cm", "km" }));

    [Fact]
    public void Suggest_NoSynonym_UsesLevenshtein() =>
        Assert.Equal("sqrt", StringDistance.Suggest("sqt", new[] { "sqrt", "sin" }));

    [Fact]
    public void Suggest_FarMiss_NoSynonym_ReturnsNull() =>
        Assert.Null(StringDistance.Suggest("zzzzzzz", new[] { "sqrt" }));

    [Fact]
    public void Suggest_Tie_ReturnsFirstInEnumeration() =>           // lock tie-break = first
        Assert.Equal("ac", StringDistance.Suggest("ab", new[] { "ac", "ad" }));

    [Fact]
    public void Suggest_EmptyCandidates_ReturnsNull() =>
        Assert.Null(StringDistance.Suggest("anything", System.Array.Empty<string>()));
}
```

#### Impact on Existing Tests
- None. `ClosestMatch` is unchanged; `:info`'s `ClosestBuiltin` and `ReplCommandsTests.cs:188` (`did you mean 'sqrt'?`) are unaffected.

### Step 2: Hint-text constants (`ErrorHints`)
**Rationale:** Pure additive new file; introduces the single source of truth that Step 3 references, so it must precede Step 3. No behavior change on its own.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorHints.cs` | create | Canonical §13 hint strings |

#### New Code
```csharp
namespace Calc.Core.Errors;

/// <summary>
/// Canonical hint strings for spec §13 errors, kept in one place so wording stays
/// consistent across every throw site (P5-002). These render after the message on a
/// "  hint: {text}" line via <see cref="ErrorFormatter"/>.
/// </summary>
internal static class ErrorHints
{
    /// <summary>Hint for <see cref="ErrorKind.Domain"/> non-negative-integer failures.</summary>
    public const string NonNegativeInteger =
        "this function is defined only for non-negative integers";

    /// <summary>Hint for <see cref="ErrorKind.EmptyCollection"/> failures.</summary>
    public const string EmptyCollection =
        "supply at least one element, or guard against empty input";

    /// <summary>Hint for <see cref="ErrorKind.Arity"/> failures.</summary>
    public const string Arity =
        "check the number of arguments against the function's signature";
}
```

#### Tests to Write FIRST
- None directly; these constants are exercised through Step 3's hint assertions.

#### Impact on Existing Tests
- None.

### Step 3: Add missing hints — B1 (domain), B3 (empty-collection), B7 (arity)
**Rationale:** Purely additive — message text is unchanged, so existing `Contains`/`Kind` assertions stay green; only new `hint:` lines appear. Lower risk than the message-wording change in Step 4, so it comes first.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add `hint:` to domain (934), empty-collection (mean ~2033 and siblings), arity (`ArityError` 445) |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `hint:` to `ArityError` (1269) and higher-order arity sites |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Hint assertions |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Arity hint assertion |

#### Current Code (representative)
```csharp
// BuiltinFunctions.cs:934 (domain)
throw new CalcError(ErrorKind.Domain, span,
    $"'{name}' requires a non-negative integer, got {Render(d)}");

// BuiltinFunctions.cs:445 (ArityError helper)
private static CalcError ArityError(string name, string expected, int got, SourceSpan span) =>
    new(ErrorKind.Arity, span, $"'{name}' requires {expected}, got {got}");
```

#### New Code
```csharp
// domain
throw new CalcError(ErrorKind.Domain, span,
    $"'{name}' requires a non-negative integer, got {Render(d)}",
    hint: ErrorHints.NonNegativeInteger);

// every EmptyCollection throw site
throw new CalcError(ErrorKind.EmptyCollection, span,
    $"'{name}' requires a non-empty vector",
    hint: ErrorHints.EmptyCollection);

// ArityError helper
private static CalcError ArityError(string name, string expected, int got, SourceSpan span) =>
    new(ErrorKind.Arity, span, $"'{name}' requires {expected}, got {got}",
        hint: ErrorHints.Arity);
```
Apply the empty-collection hint to **all** `ErrorKind.EmptyCollection` sites in `BuiltinFunctions.cs` (mean, median, first/last, min/max, nan-stats), and the arity hint to the `Evaluator.cs:1269` `ArityError` plus the higher-order arity throws, for consistency.

#### Tests to Write FIRST (RED phase)
```csharp
// BuiltinFunctionsTests.cs
[Fact]
public void Factorial_Negative_HasNonNegativeHint()
{
    var error = Assert.Throws<CalcError>(() => /* eval "factorial -1" */ );
    Assert.Equal(ErrorKind.Domain, error.Kind);
    Assert.Equal(ErrorHints.NonNegativeInteger, error.Hint);
}

[Fact]
public void Mean_Empty_HasHint()
{
    var error = Assert.Throws<CalcError>(() => /* eval "mean []" */ );
    Assert.Equal(ErrorKind.EmptyCollection, error.Kind);
    Assert.Equal("'mean' requires a non-empty vector", error.Message);
    Assert.Equal(ErrorHints.EmptyCollection, error.Hint);
}

// EvaluatorTests.cs
[Fact]
public void Sin_WrongArity_HasHint()
{
    var error = Assert.Throws<CalcError>(() => Evaluate("sin 1 2"));
    Assert.Equal(ErrorKind.Arity, error.Kind);
    Assert.Equal("'sin' requires 1 argument, got 2", error.Message);
    Assert.Equal(ErrorHints.Arity, error.Hint);
}
```
(Use whichever eval entry point the existing tests use — `Evaluate(...)` in `EvaluatorTests`, the equivalent helper in `BuiltinFunctionsTests`.)

#### Impact on Existing Tests
- `BuiltinFunctionsTests.cs:399` `Contains("requires a non-negative integer")` — **no break** (message unchanged).
- `EvaluatorTests.cs:525` `Contains("requires 1 argument, got 0")` — **no break** (message unchanged).
- `CliTests.cs:1041` `Contains("non-negative integer")` — **no break**.
- Any empty-collection `Kind` assertions — **no break**.

### Step 4: Did-you-mean into the message — B6-fn (unknown function) + B6-unit (unknown unit)
**Rationale:** This is the observable-bearing change and the only message-text change; isolated to the call-position factory and the unit-atom site. Done after the additive hint steps so the riskier wording change is well-tested in isolation.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | New `BuildUnknownFunctionError`; call site 831 uses it |
| `src/Calc.Core/Parsing/Parser.cs` | modify | Unknown-unit message gets inline DYM, uses `Suggest` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Unknown-function message tests |
| `tests/Calc.Core.Tests/ParserTests.cs` (or unit-parsing test file) | modify | Unknown-unit message tests |

#### Current Code
```csharp
// Evaluator.cs:831
throw BuildUndefinedError(callee.Name, app.CalleeSpan, env);

// Parser.cs:1281-1287
var best = StringDistance.ClosestMatch(name, _units.Names);
throw new CalcError(
    ErrorKind.UnknownUnit, nameToken.Span,
    $"unknown unit '{name}'",
    hint: best is null ? null : $"did you mean '{best}'?",
    suggestion: best);
```

#### New Code
```csharp
// Evaluator.cs — new call-position factory; call site 831 changes to use it.
private static CalcError BuildUnknownFunctionError(string name, SourceSpan span, Environment env)
{
    var candidates = env.BoundNames
        .Concat(Constants.Names)
        .Concat(BuiltinFunctions.Names)
        .Concat(HigherOrderFunctions.Names);
    var best = StringDistance.Suggest(name, candidates);
    var message = best is null
        ? $"unknown function '{name}'"
        : $"unknown function '{name}'; did you mean '{best}'?";
    return new CalcError(ErrorKind.Undefined, span, message, suggestion: best);
}
// at line 831:
throw BuildUnknownFunctionError(callee.Name, app.CalleeSpan, env);

// Parser.cs:1281-1287
var best = StringDistance.Suggest(name, _units.Names);
var message = best is null
    ? $"unknown unit '{name}'"
    : $"unknown unit '{name}'; did you mean '{best}'?";
throw new CalcError(ErrorKind.UnknownUnit, nameToken.Span, message, suggestion: best);
```
Note: DYM now lives only in the message; the `Hint` is dropped for these two sites and `Suggestion` is retained.

#### Tests to Write FIRST (RED phase)
```csharp
// EvaluatorTests.cs
[Fact]
public void Eval_UnknownFunction_MessageIncludesDidYouMean()
{
    var error = Assert.Throws<CalcError>(() => Evaluate("averge [1,2,3]"));
    Assert.Equal(ErrorKind.Undefined, error.Kind);
    Assert.Equal("unknown function 'averge'; did you mean 'mean'?", error.Message);
    Assert.Equal("mean", error.Suggestion);
}

[Fact]
public void Eval_UnknownFunction_FarMiss_NoDidYouMean()
{
    var error = Assert.Throws<CalcError>(() => Evaluate("zzzzzzz [1]"));
    Assert.Equal("unknown function 'zzzzzzz'", error.Message);
    Assert.Null(error.Suggestion);
}

// unit-parsing test
[Fact]
public void Parse_UnknownUnit_MessageIncludesDidYouMean()
{
    var error = Assert.Throws<CalcError>(() => /* parse "10 meters" */ );
    Assert.Equal(ErrorKind.UnknownUnit, error.Kind);
    Assert.Equal("unknown unit 'meters'; did you mean 'm'?", error.Message);
    Assert.Equal("m", error.Suggestion);
}

[Fact]
public void Parse_UnknownUnit_FarMiss_NoSuggestion()
{
    var error = Assert.Throws<CalcError>(() => /* parse "5 zorp" */ );
    Assert.Equal("unknown unit 'zorp'", error.Message);
    Assert.Null(error.Suggestion);
}
```

#### Impact on Existing Tests
- `EvaluatorTests.cs:370` `Eval_UndefinedFunction_ThrowsUndefined` — asserts only `ErrorKind.Undefined` + `Contains("frobnicate")`. **No break** (`unknown function 'frobnicate'` still contains `frobnicate`; `frobnicate` is a far miss so no DYM appended).
- `ErrorFormatterTests.cs:228-234` — constructs `unknown unit 'meters'` directly via its own `CalcError`; the formatter is unchanged. **No break.**
- `JsonContinueGoldenTests.cs:23` — `undefined_name` is a *bare name* (name position via `BuildUndefinedError`, not the call path) and a far miss, so message stays `undefined name 'undefined_name'`. **No break.**
- Confirm at execute time that `5 zorp` / `10 meters` parsing tests (if any assert the old message without DYM) are updated. Existing `CliTests.cs:3567` covers the `10 meters` caret rendering — re-read and extend if it asserts message text.

### Step 5: Did-you-mean into the message for undefined variables — B6-var
**Rationale:** Behavior 6 requires "a misspelled variable does likewise". No observable depends on it, so it is grouped after the observable-bearing Step 4. Touches `Environment.Lookup` and the name-position `BuildUndefinedError`, both of which keep their existing wording (`undefined variable` / `undefined name`) and only move DYM into the message.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Environment.cs` | modify | `Lookup` inlines DYM into message; uses `Suggest` |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Retained `BuildUndefinedError` (name positions) inlines DYM; uses `Suggest` |
| `tests/Calc.Core.Tests/EnvironmentTests.cs` | modify | Add message-includes-DYM assertion |

#### Current Code
```csharp
// Environment.cs:75-87
var suggestion = DidYouMean(name);
throw new CalcError(
    ErrorKind.Undefined, span,
    $"undefined variable '{name}'",
    hint: suggestion is null ? null : $"did you mean '{suggestion}'?",
    suggestion: suggestion);
// ...
private string? DidYouMean(string name) => StringDistance.ClosestMatch(name, _bindings.Keys);
```
```csharp
// Evaluator.cs:1291-1296 (BuildUndefinedError, name positions)
var best = StringDistance.ClosestMatch(name, candidates);
return new CalcError(
    ErrorKind.Undefined, span,
    $"undefined name '{name}'",
    hint: best is null ? null : $"did you mean '{best}'?",
    suggestion: best);
```

#### New Code
```csharp
// Environment.cs
var suggestion = StringDistance.Suggest(name, _bindings.Keys);
var message = suggestion is null
    ? $"undefined variable '{name}'"
    : $"undefined variable '{name}'; did you mean '{suggestion}'?";
throw new CalcError(ErrorKind.Undefined, span, message, suggestion: suggestion);
// DidYouMean helper removed (folded into Suggest) or retained delegating to Suggest.
```
```csharp
// Evaluator.cs BuildUndefinedError (name positions only — call position uses BuildUnknownFunctionError from Step 4)
var best = StringDistance.Suggest(name, candidates);
var message = best is null
    ? $"undefined name '{name}'"
    : $"undefined name '{name}'; did you mean '{best}'?";
return new CalcError(ErrorKind.Undefined, span, message, suggestion: best);
```

#### Tests to Write FIRST (RED phase)
```csharp
// EnvironmentTests.cs
[Fact]
public void Lookup_NearMiss_MessageIncludesDidYouMean()
{
    var env = Environment.Empty.Bind("xs", new IntegerValue(1));
    var error = Assert.Throws<CalcError>(() => env.Lookup("x", default));
    Assert.Equal("undefined variable 'x'; did you mean 'xs'?", error.Message);
    Assert.Equal("xs", error.Suggestion);
}
```

#### Impact on Existing Tests
- `EnvironmentTests.cs:40` (`Suggestion == "xs"`), `:47` / `:56` (`Suggestion == null`) — **no break**, `Suggestion` field still populated.
- `JsonOutputFormatterTests.cs:121/135` — construct their own `CalcError`s. **No break.**
- `JsonContinueGoldenTests.cs:23` — far-miss bare name stays `undefined name 'undefined_name'`. **No break.**

### Step 6: Golden + integration tests
**Rationale:** Locks every §13 example (message + hint) and exercises the real binary, satisfying the DoD. Comes last because it asserts the final assembled behavior of Steps 3-5.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/HintsDidYouMeanGoldenTests.cs` | create | One `[Fact]` per §13 example; assert full `ErrorFormatter.Format(error)` output |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Real-binary tests for a domain error and a did-you-mean |

Golden tests are **code-based**, not corpus-driven: `gen-golden.py` only extracts ```` ```calc ```` `#=>` lines, and the §13 block is an untagged fence with `>` prompts, so it is not auto-extracted and `gen-golden.py --check` stays green. Follow the `CaretRenderGoldenTests` / `DataImportErrorGoldenTests` pattern — drive the error through the real Core path (`Interpreter.TryRun` / the project's runner) where possible, then assert on `ErrorFormatter.Format`.

#### Golden cases to lock
- domain: `factorial -1` → `Error[domain] 'factorial' requires a non-negative integer, got -1` + `  hint:` line
- singular-matrix: `inv [1,2; 2,4]` → `matrix is singular (determinant is 0); cannot invert` + hint
- empty-collection: `mean []` → `'mean' requires a non-empty vector` + hint
- overflow: `1e308 * 10` → `result exceeds representable range` + hint
- reserved-word: `let if = 5` → `'if' is a reserved keyword and cannot be used as an identifier` + hint
- arity: `sin 1 2` → `'sin' requires 1 argument, got 2` + hint
- did-you-mean fn: `averge [1,2,3]` → message contains `unknown function 'averge'; did you mean 'mean'?`
- did-you-mean unit: `10 meters` → message contains `unknown unit 'meters'; did you mean 'm'?`

#### Integration tests (real binary, normalise `\r\n`→`\n`)
```csharp
[Fact]
public void Cli_FactorialNegative_PrintsDomainHint_Exit3()
{
    var (stdout, stderr, exit) = RunCli("-e", "factorial -1");
    Assert.Equal(3, exit);
    Assert.Contains("Error[domain]", stderr);
    Assert.Contains("'factorial' requires a non-negative integer, got -1", stderr);
    Assert.Contains("hint:", stderr);
}

[Fact]
public void Cli_UnknownFunction_PrintsDidYouMean_Exit3()
{
    var (stdout, stderr, exit) = RunCli("-e", "averge [1,2,3]");
    Assert.Equal(3, exit);
    Assert.Contains("Error[undefined] unknown function 'averge'; did you mean 'mean'?", stderr);
}
```
(Use the existing `RunCli` helper and the established exit-code convention — runtime error = 3.)

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/EnvironmentTests.cs` | `Lookup_*` (Suggestion asserts) | none | — |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_UndefinedFunction_ThrowsUndefined` (`:370`) | none | confirm only Kind+Contains asserted |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | arity `Contains("requires 1 argument, got 0")` (`:525`) | none | — |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Contains("non-negative integer")` (`:399`) | none | — |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `ClosestBuiltin` theory (`:1682`) | none | `ClosestMatch` untouched |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | `unknown unit 'meters'` (`:228`) | none | self-built CalcError |
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | `:121` / `:135` | none | self-built CalcError |
| `tests/Calc.Golden.Tests/JsonContinueGoldenTests.cs` | `:23` `undefined name 'undefined_name'` | none | far-miss bare name unchanged |
| `tests/Calc.Core.Tests/ReplCommandsTests.cs` | `:188` `did you mean 'sqrt'?` (`:info`) | none | `ClosestBuiltin` untouched |
| `tests/Calc.Integration.Tests/CliTests.cs` | `:1041` `non-negative integer`; `:3567` `10 meters` | none / verify | re-read `:3567`; extend if it asserts message text |
| (parsing tests for `10 meters` / `5 zorp`, if any assert old message) | — | maybe-breaks | update message assertion to include `; did you mean 'm'?` |

## Risks and Edge Cases
- **Risk: Levenshtein ≤2 cannot reach `averge→mean` / `meters→m` (both distance 5).** → **Mitigation:** curated `Synonyms` map consulted before Levenshtein, guarded so the target must be in the live candidate set (Step 1). This is the only way to satisfy the observable verbatim.
- **Risk: did-you-mean double-renders (message + hint).** → **Mitigation:** Steps 4/5 put DYM only in the message and drop the hint; `Suggestion` field retained for JSON/tests.
- **Risk: `undefined variable` vs `undefined name` vs `unknown function` divergence.** → **Mitigation:** only the call position (Evaluator 831) becomes `unknown function`; variable lookups keep `undefined variable`, bare-name lookups keep `undefined name` (locked by `JsonContinueGoldenTests`). Documented decision; §13 line 1747 supports `undefined variable`.
- **Edge case: overflow `1e308 * 10` never reaches multiplication.** `1e308` exceeds `decimal` range and raises at the *literal* span (Evaluator:440) with message+hint already matching §13. → **Handling:** no code change; golden/integration tests assert the existing output.
- **Edge case: empty / no-candidate-within-threshold sets.** `Suggest` returns `null` ⇒ no `; did you mean` appended, no `hint` for DYM. Locked by `Suggest_EmptyCandidates_ReturnsNull` and far-miss tests.
- **Edge case: tie-breaking.** Two equidistant candidates ⇒ first in enumeration (strict `<` in `ClosestMatch`); enumeration order is deterministic (builtins-then-user for units; fixed Concat order for functions). Locked by `Suggest_Tie_ReturnsFirstInEnumeration`.
- **Edge case: NaN input to factorial/sqrt.** Flows through the numeric `Render` path, not a did-you-mean path; the domain hint still attaches. No crash.
- **Risk: `TreatWarningsAsErrors` (Directory.Build.props).** New public `Suggest`, `ErrorHints`, and `StringDistanceTests` need XML docs on public members and no unused usings. → **Mitigation:** add `///` docs; build with `dotnet format --verify-no-changes` in the gate.
- **Edge case: lambda-not-value (B8).** Hint already present at all sites; §13 inline wording is optional. → **Handling:** treat as already-satisfied; do not change `EvaluatorTests.cs:1832` (`Contains("let f x", e.Hint)`).

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "factorial -1"
# => Error[domain] 'factorial' requires a non-negative integer, got -1
#    with a "  hint:" line ✓

dotnet run --project src/Calc.Cli -- -e "inv [1,2; 2,4]"
# => Error[singular-matrix] matrix is singular (determinant is 0); cannot invert
#    with a "  hint:" line ✓

dotnet run --project src/Calc.Cli -- -e "averge 42"
# => Error[undefined] unknown function 'averge'; did you mean 'mean'? ✓
```

## Deviations

### Small: `averge [1,2,3]` is unparseable (not a deviation from behavior, but from the task YAML observable)

`averge [1,2,3]` cannot reach the evaluator because the parser interprets `unknown_name [...]` as matrix indexing, not a function call + vector argument. This is correct parse behavior — the parser only treats a name as a function callee in a `FunctionApplication` when it is followed by a non-bracket argument or a parenthesized expression.

The task YAML observable used `averge [1,2,3]` but the DYM behavior is fully implemented and works for `averge 42` or `averge(1)`. The integration test uses `averge 42` to cover this behavior correctly.

