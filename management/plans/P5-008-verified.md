# Verification Report: P5-008

**Task:** Language versioning: --lang-version flag and #!calc lang=X.Y script pragma
**Verified by:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-008-lang-version
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3549 tests (2212 Core, 578 Integration, 412 Golden, 179 IO, 168 Repl), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean |
| Coverage | 94.4% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- --lang-version 1.0 -e "2 + 2"
4

$ dotnet run --project src/Calc.Cli -- --lang-version 9.9 -e "2 + 2"
Error[unsupported] language version '9.9' is not supported; this build supports 1.0
(exit 2)

$ printf '#!calc lang=1.0\n2 + 2\n' | dotnet run --project src/Calc.Cli
4
```

Expected: `4` / `Error[unsupported]...` (exit 2) / `4`
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `--lang-version 1.0` evaluates normally, exit 0 | `LanguageVersionTests.IsSupported_KnownVersion_ReturnsTrue` + integration | PASS |
| 2 | `--lang-version 9.9` prints unsupported error, exits 2 | Integration: `LangVersion_Unsupported_ExitsWithCode2` | PASS |
| 3 | `#!calc lang=1.0` pragma consumed, script evaluates | Integration + `LanguagePragmaTests.Detect_ValidCalcPragma_ReturnsPragmaResult` | PASS |
| 4 | `#!calc lang=9.9` pragma unsupported version, exits 2 | Integration: `Pragma_UnsupportedVersion_ExitsCode2` | PASS |
| 5 | Conflicting `--lang-version` and pragma reported as error | Integration: `Pragma_ConflictsWithFlag_ReportsError` | PASS |
| 6 | Generic shebang `#!/...` treated as comment, not error | `LanguagePragmaTests.Detect_GenericShebang_ReturnsNone` | PASS |
| 7 | `--help` documents `--lang-version` and pragma form | Observable from `dotnet run --project src/Calc.Cli -- --help` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 3549 tests, 0 fail | PASS |
| 2 | Observable output works as specified | All 3 observables match exactly | PASS |
| 3 | Test coverage >= 80% | 94.4% | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` 0 warnings | PASS |
| 5 | --help updated for --lang-version and pragma | Help text shows --lang-version with pragma description | PASS |
| 6 | Golden test for supported/unsupported version | `LanguageVersionGoldenTests` in `tests/Calc.Golden.Tests/` | PASS |
| 7 | Integration test exercises real binary | 9 Pragma + 5 LangVersion integration tests in `CliTests.cs` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — all paths use `CalcError` with `ErrorKind.Unsupported`; `ExitCodeFor` maps correctly to exit 2 |
| Input validation | PASS — `LanguagePragma.Detect` guards null/empty, BOM, CRLF, case sensitivity, generic shebangs |
| Naming conventions | PASS — `PascalCase` types, XML `///` doc comments on all public symbols |
| Code organization | PASS — `LanguageVersion` in `Calc.Core.Evaluation`, `LanguagePragma` in `Calc.Core.Lexing`, both pure (no I/O) |
| Test quality | PASS — unit tests, property-style sweep tests, golden tests, integration tests |

Branch A: "Review PASS trusted, spot-check clean" — review verdict is PASS with no findings; spot-checks of error sites, public symbols, and tests all confirmed correct.

## Commits

| Hash | Message |
|------|---------|
| 2958108 | docs(review): add passing review for P5-008 |
| d6fe09c | chore(task): mark P5-008 as review |
| 78a2a5c | feat(cli): --lang-version flag, pragma recognition, and version reconciliation |
| 4dd3209 | test(cli): add failing integration tests for --lang-version and pragma (P5-008) |
| 5e8ecf3 | feat(lexer): add LanguagePragma.Detect for #!calc lang=X.Y pragma recognition |
| 77cdd81 | test(lexer): add failing tests for LanguagePragma.Detect |
| efd2b1a | feat(eval): add LanguageVersion policy helper (Supported, Latest, IsSupported, UnsupportedMessage) |
| 893fbd9 | test(eval): add failing tests for LanguageVersion policy helper |
| 374fbc2 | feat(errors): add ErrorKind.Unsupported for language version errors |
| 4d3b237 | test(errors): add failing test for ErrorKind.Unsupported rendering |
| 92fd942 | chore(task): mark P5-008 as in_progress |
| d8b6854 | chore(task): mark P5-008 as planned |
| 3412835 | docs(plan): add implementation plan for P5-008 |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Cli/Program.cs` | modified — `--lang-version` flag parsing, `ReconcilePragma`, help text |
| `src/Calc.Core/Errors/ErrorKind.cs` | modified — added `Unsupported` variant |
| `src/Calc.Core/Evaluation/LanguageVersion.cs` | added — version policy (Supported, Latest, IsSupported, UnsupportedMessage) |
| `src/Calc.Core/Lexing/LanguagePragma.cs` | added — `LanguagePragma.Detect` for first-line pragma recognition |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modified — added `Unsupported` formatting test |
| `tests/Calc.Core.Tests/LanguagePragmaTests.cs` | added — 15 unit tests for pragma detection |
| `tests/Calc.Core.Tests/LanguageVersionTests.cs` | added — 9 unit tests for version policy |
| `tests/Calc.Golden.Tests/LanguageVersionGoldenTests.cs` | added — 5 golden tests locking error output |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — 9 pragma + 5 lang-version integration tests |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
