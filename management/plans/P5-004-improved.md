# Improvement Report: P5-004

**Task:** Tab completion for functions, variables, units, REPL commands, and file paths
**Date:** 2026-06-19
**Review:** management/reviews/P5-004-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | Missing FsCheck `[Property]` test for the invariant "every candidate starts with the queried prefix". The implementation delivered only a `[Theory][InlineData]` with 11 fixed prefixes, which is not a property test. | Added a genuine `[Property]` test `Complete_AllCandidatesStartWithPrefix` in `CompleterTests.cs` using `FsCheck.Xunit`. The generator produces arbitrary non-empty lower-case alphabetic prefixes and asserts `r.Candidates.All(c => c.StartsWith(prefix, StringComparison.Ordinal))`. Also added `FsCheck.Xunit 2.16.6` package reference to `Calc.Repl.Tests.csproj`. The existing `[Theory]` is kept as `Complete_AllCandidatesStartWithPrefix_SpotCheck`. | ✓ tests pass |
| 2 | Medium | The `withUnit` branch of `IsUnitPosition` (`Completer.cs:162`) was untested. No test exercised `before.EndsWith("withUnit", …)`. | Added `Complete_Units_AfterWithUnit_OffersK` fact in `CompleterTests.cs` testing `Complete("withUnit k", 10)`, asserting `kg` is in candidates and all candidates start with `k`. | ✓ tests pass |
| 3 | Medium | Two verbatim copies of `InMemoryFiles` (and `FakeFileWatcher`) maintained in lock-step across `Calc.IO.Tests` and `Calc.Repl.Tests`. | Created `tests/Calc.TestSupport/` project with shared `public` versions of `InMemoryFiles` and `FakeFileWatcher`. Both test projects now reference `Calc.TestSupport` via `ProjectReference`. Local copies replaced with `global using` aliases. Added project to `Calc.sln`. | ✓ tests pass |
| 4 | Low | Path-completion test `Complete_Load_OffersMatchingPaths` used loose assertions (`c.Any(x => x.Contains("RE"))`) instead of exact membership assertions. | Replaced with `Assert.Equal(2, c.Length)`, `Assert.Contains("./README.calc", c)`, and `Assert.Contains("./REPORT.csv", c)`. Traced `CompletePath` logic to confirm `"./README.calc"` is the exact candidate value (candidates are reconstructed from `dirPart + "/" + filename`, not from canonical/absolute paths). | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | ~94.3% overall (Calc.Core 94.6%; Calc.Repl 100% on testable paths; `InteractiveLineReader` 0% intentional — requires TTY) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| a46e82f | refactor(tests): extract InMemoryFiles/FakeFileWatcher to shared Calc.TestSupport assembly | #3 |
| 371c99d | test(completer): add FsCheck property, withUnit coverage, exact path assertions | #1, #2, #4 |

## Summary

4/4 findings resolved. 0 deferred.

- High: 1 fixed (FsCheck property test added)
- Medium: 2 fixed (withUnit branch covered; InMemoryFiles/FakeFileWatcher deduplicated into shared assembly)
- Low: 1 fixed (exact path assertions replacing loose Contains checks)

Test count increased from 158 to 160 in `Calc.Repl.Tests` (the `withUnit` fact and the `[Property]` test each count once; the FsCheck runner executes the property 100 times internally).
