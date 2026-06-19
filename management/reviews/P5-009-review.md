# Code Review: P5-009

**Task:** Configuration file: load config.toml defaults for precision, notation, angle, history_size
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-009-config-toml

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness | `src/Calc.Cli/Program.cs` | 62 | Double config load when no `-e`/`-f` falls through to `RunRepl()`. `ParseArgs` loads config at line 316; if there are no files/expressions, execution falls to line 62 → `RunRepl()` which loads config a second time (line 629). Config warnings print twice. Example: `calc --angle deg` with no `-e`/`-f` triggers both loads. | In the fallback at line 62, call a `RunReplWithSettings(CalcSettings settings, IReadOnlyList<string> warnings)` overload, passing the already-computed `request.Settings` and `configWarnings` rather than re-loading config inside `RunRepl()`. Alternatively, refactor `RunRepl()` to accept an optional pre-built config overlay so the load is always done once. |
| 2 | Medium | Code Organization | `src/Calc.IO/ConfigResult.cs`, `src/Calc.IO/ConfigLoader.cs` | 13, 54–208 | `ConfigResult.Warnings` is `IReadOnlyList<string>` carrying pre-formatted `"Warning[config] ..."` strings. Every other warning surface in the project uses `ImmutableArray<CalcWarning>` (a structured `record CalcWarning(string Kind, string Message)`) and calls `.ToString()` at print time. Storing the pre-formatted string breaks the project's uniform warning type convention, prevents callers from filtering/re-routing by `Kind`, and diverges from what the plan specified (`new CalcWarning("config", w)`). | Change `ConfigResult.Warnings` to `IReadOnlyList<string>` carrying only the plain message (drop the `"Warning[config] "` prefix from every `warnings.Add(…)` call in `ConfigLoader`), and change the type to `IReadOnlyList<CalcWarning>` using `new CalcWarning("config", message)` at each call site. Update `Program.cs` emit loops to `Console.Error.WriteLine(w)` (where `w.ToString()` yields `"Warning[config] {Message}"`). Update test assertions that `Assert.Contains("Warning[config]", result.Warnings[0])` to still pass (they will, via `ToString()` or by asserting the `Kind` property). |
| 3 | Low | Code Organization | `testdata/config-fixture/calc/config.toml` | — | The fixture file created by the plan (`testdata/config-fixture/calc/config.toml`) exists but is not referenced by any test. The integration tests (correctly) use ad-hoc temp directories with `Guid.NewGuid()` paths, which is the right approach. The fixture sits in the tree unused, implying the DoD item "Golden/fixture test added for a sample config.toml affecting precision and angle defaults" was satisfied via `ConfigGoldenTests` (in-memory settings) and integration tests (temp dirs), not via the `testdata` fixture. The fixture is dead weight. | Either delete `testdata/config-fixture/calc/config.toml` (the approach the tests actually use is the temp-dir pattern) or add a `Load_FixtureFile_MapsValues` test that explicitly points `ConfigLoader.Load(path)` at the checked-in fixture. The current unused file could confuse future contributors. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `ConfigLoader` never throws; all parse/IO exceptions are caught and converted to warnings or `ConfigResult.Empty`. No user-facing bare exceptions. |
| Input Validation | PASS | Precision validated `>= 1`; notation case-sensitive enum; angle case-sensitive; history_size in `[1, 1_000_000]`; wrong TOML type produces per-key warning. Empty string and missing file handled correctly. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals; XML doc comments on all public types and members. No stuttering or redundant qualifiers. |
| Code Organization | FAIL | `ConfigResult.Warnings` type deviates from project-standard `CalcWarning`; double config load through the `ParseArgs → RunRepl()` fallback path (finding #1, #2). |
| Correctness | FAIL | Double-load when args include flags but no `-e`/`-f`, causing duplicate warning output on stderr (finding #1). |
| Test Quality | PASS | Happy-path and all rejection cases covered in `ConfigLoaderTests`. Session notation test added. Golden tests added. Integration tests cover all 7 behaviors (plus help DoD). Specs examples for each behavior verified with specific assertions. |

## Test Coverage
- Coverage: 94.3% (CI gate confirms; exceeds the 80% threshold)
- Missing coverage: The double-load path at `Program.cs` line 62 is not exercised by any integration test (no test passes flags but omits `-e`/`-f` with a config that produces warnings, so the duplication is undetected by the test suite).

## Summary

The implementation is functionally correct for the primary observable behaviors: config is loaded, values overlay onto defaults, flags win over config, malformed/unknown keys produce `Warning[config]` on stderr, and the REPL prompt reflects seeded settings. All seven task behaviors are covered by passing tests. Two structural issues were found: (1) a double-load code path that causes config warnings to be emitted twice when the user passes CLI flags but no `-e`/`-f` and ends up in the REPL, and (2) `ConfigResult.Warnings` carries pre-formatted strings rather than the project-standard `CalcWarning` records, which diverges from every other warning surface in the codebase. The unused `testdata/config-fixture` file is minor dead weight.
