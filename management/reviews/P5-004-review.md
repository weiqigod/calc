# Code Review: P5-004

**Task:** Tab completion for functions, variables, units, REPL commands, and file paths
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-004-tab-completion

## Verdict: PASS

## Findings

_No findings._

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No expected failures left as bare exceptions. `Completer.Complete` is purely functional — it cannot fail. `FileSystem.EnumerateEntries` wraps I/O in a typed catch that returns empty on failure. `InteractiveLineReader` degrades gracefully on `InvalidOperationException`. No swallowed exceptions. |
| Input Validation | PASS | `caret` clamped to `[0, text.Length]` at entry. Empty prefix guarded (returns `CompletionResult.None`). `null` excluded by enabled nullable reference types with no `!` suppressions. `InMemoryFiles.ReadAllText` throws `FileNotFoundException` on missing files (appropriate for test infrastructure). |
| Naming | PASS | All public symbols follow .NET conventions (`PascalCase` types/members, `camelCase` locals/parameters, `_camelCase` private fields). XML doc comments present on all public types and members. `ILineReader` correctly prefixed. No stuttering or redundant qualifiers. |
| Code Organization | PASS | `Calc.Core` has zero I/O: `Completer` lives in `Calc.Repl`, `IFileSystem` in `Calc.IO`. Dependency flow one-way: `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core`. `LineBuffer` is pure and fully testable; `InteractiveLineReader` wraps the `ReadKey` loop with `LineBuffer` doing the heavy lifting. No unused usings, fields, or members. `InMemoryFiles`/`FakeFileWatcher` consolidated into `Calc.TestSupport`; duplication eliminated. |
| Correctness | PASS | Context-detection logic correct: command position (Context 1) fires only when the active token is the first token with no preceding space; path position (Context 2) gates strictly to `:load`/`:watch`; unit position (Context 3) handles integer/decimal literals, `=>`, and `withUnit`; identifier position (Context 4) merges functions, constants, and live bindings de-duplicated. `LongestCommonPrefix` is correct (pairwise reduction over all candidates). `FilterPrefix` deduplicates before returning. `LineBuffer.ApplyCompletion` removes and re-inserts the correct span. |
| Test Quality | PASS | All four prior findings resolved: (1) genuine FsCheck `[Property]` test `Complete_AllCandidatesStartWithPrefix` added using `FsCheck.Xunit 2.16.6`; (2) `withUnit` branch of `IsUnitPosition` covered by `Complete_Units_AfterWithUnit_OffersK`; (3) `InMemoryFiles`/`FakeFileWatcher` deduplicated into shared `Calc.TestSupport` assembly; (4) path-completion test uses exact `Assert.Contains("./README.calc", c)` / `Assert.Contains("./REPORT.csv", c)` assertions. All seven YAML behaviors have test coverage. Integration tests confirm piped non-TTY path and `:help` Tab mention. |

## Test Coverage

- Overall CI coverage: **94.3%** (min 80%) — passes the gate.
- `InteractiveLineReader.cs`: **0%** (intentional — requires `Console.ReadKey`; plan designates this the "thin untestable shell"; `LineBuffer` and `ReadLineReader` cover the testable logic).
- `Completer.cs`: high coverage per Repl.Tests report; `withUnit` branch now covered.
- `LineBuffer.cs`: **100%**.
- `ReadLineReader.cs`: **100%**.
- Total tests: 3448 across all test projects; 160 in `Calc.Repl.Tests` (up from 158 before improvements).

## Summary

All four findings from the prior review have been resolved cleanly: the FsCheck property test is a genuine parameterised property, the `withUnit` branch is covered, the `InMemoryFiles`/`FakeFileWatcher` duplication is eliminated via a shared `Calc.TestSupport` assembly, and path-completion assertions are exact. The implementation is architecturally sound, all DoD items are met, and the CI gate passes with 94.3% line coverage.
