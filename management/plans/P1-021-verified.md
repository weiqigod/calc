# Verification Report: P1-021

**Task:** Reserved-word enforcement for identifiers and bindings
**Verified by:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-021-reserved-word-enforcement
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 1168 tests (133 Golden + 9 IO + 60 Repl + 753 Core + 213 Integration), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (21 checks) |
| Coverage | 94.6% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "let if = 5"
Error[reserved-word] at col 5: 'if' is a reserved keyword and cannot be used as an identifier
  hint: 'if' is a keyword; choose a different name
Exit: 3

$ dotnet run --project src/Calc.Cli -- -e "let my_var = 5; my_var"
5
Exit: 0
```

Expected: `Error[reserved-word]` on stderr + exit 3 for `let if = 5`; `5` on stdout + exit 0 for `let my_var = 5; my_var`
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `let if = 5` raises `Error[reserved-word]`, exit 3 | `Parse_LetReservedWordName_ThrowsReservedWord`, `Cli_LetReservedWord_WritesStderrExit3` | PASS |
| 2 | Each reserved word (`let if then else for in true false ans unit load NaN`) as binding name raises `Error[reserved-word]` | `Parse_LetReservedWordName_ThrowsReservedWord` (13 InlineData) | PASS |
| 3 | `let my_var = 5; my_var` prints `5` (embedded underscores in identifiers are fine) | `Parse_LetNonReservedName_Succeeds`, `Cli_LetUnderscoreInName_PrintsValueExit0` | PASS |
| 4 | `let _ = 5` raises error (`_` is reserved as the lambda placeholder) | `Parse_LetReservedWordName_ThrowsReservedWord` with `_`, `Cli_LetReservedWord_WritesStderrExit3` | PASS |
| 5 | `let sin x = x + 1; sin 2` prints `3`, emits `Warning[shadow]` on stderr, exits 0 | `Cli_ShadowBuiltin_PrintsResultAndWarnsExit0`, `EvaluateProgram_ShadowBuiltinFunction_RecordsShadowWarning` | PASS |
| 6 | Reserved word as function parameter name raises `Error[reserved-word]` | `Parse_LetReservedWordParameter_ThrowsReservedWord`, `Cli_LetReservedWord_WritesStderrExit3` (parameter cases) | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 1168/1168 pass, 0 fail | PASS |
| 2 | Observable output works as specified | Both commands produce exact expected output/exit code | PASS |
| 3 | Test coverage >= 80% | 94.6% coverage | PASS |
| 4 | No build warnings or analyzer errors | 0 warnings, 0 errors in `dotnet build` | PASS |
| 5 | Golden test added for any new spec example | No new `#=>` examples in this slice; spec examples are in REPL transcript blocks, not golden corpus | PASS |
| 6 | Integration test exercises real binary (reserved-word rejection + builtin-shadow warning) | `Cli_LetReservedWord_WritesStderrExit3` (6 inputs), `Cli_ShadowBuiltin_PrintsResultAndWarnsExit0`, `Cli_LetUnderscoreInName_PrintsValueExit0` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Input validation | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |

Branch A: Review PASS trusted (iteration 3, 2026-06-16). Spot-check confirmed:
- `ReservedWords.Validate` raises `CalcError` with `ErrorKind.ReservedWord` + `SourceSpan` + `Hint` (confirmed in ReservedWords.cs)
- XML doc comments on all new public types and members (`ReservedWords`, `CalcWarning`, `RunResult`, `SessionResult`) (confirmed)
- `Calc.Core` has no I/O dependency — no `Console.` or `System.IO` in Evaluator.cs (confirmed)

## Commits

| Hash | Message |
|------|---------|
| 121ced6 | docs(review): add passing review for P1-021 |
| 78d9752 | docs(review): update improvement report for P1-021 iteration 2 |
| ad0cf2b | fix(parser): reject 'let' token in function parameter position as reserved-word |
| 093b36e | docs(review): add review with findings for P1-021 |
| 8b216a7 | docs(review): add improvement report for P1-021 |
| af2931d | fix(parser): enforce reserved-word error for 'let' in binding-name position |
| 9bad404 | docs(review): add review with findings for P1-021 |
| c161a23 | chore(task): mark P1-021 as review |
| 4d3929f | feat(cli): surface warnings to stderr in CLI and REPL |
| 380bcc8 | test(cli): add failing integration tests for reserved-word and shadow warning |
| cdc0adc | feat(eval): add CalcWarning + shadow detection + EvaluateProgramWithWarnings |
| 124bae7 | test(eval): add failing tests for warning channel (shadow builtin) |
| 1079bfd | feat(parser): enforce reserved words in ParseLet for names and params |
| 25fd22d | test(parser): add failing tests for ParseLet reserved-word enforcement |
| 7fdf721 | feat(parser): implement ReservedWords policy module — single source of truth |
| 5179266 | test(parser): add failing tests for ReservedWords policy module |
| 2645722 | chore(task): mark P1-021 as in_progress |
| dfdcb3f | chore(task): mark P1-021 as planned |
| 644bf53 | docs(plan): add implementation plan for P1-021 |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Parsing/ReservedWords.cs` | created — canonical reserved set + `Validate`/`IsReserved` |
| `src/Calc.Core/Errors/CalcWarning.cs` | created — immutable warning record |
| `src/Calc.Core/Parsing/Parser.cs` | modified — reserved-word enforcement in `ParseLet` |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — `EvaluateProgramWithWarnings`, shadow detection |
| `src/Calc.Core/Evaluation/Session.cs` | modified — `Warnings` field on `SessionResult` |
| `src/Calc.Core/Interpreter.cs` | modified — `Warnings` field on `RunResult` |
| `src/Calc.Repl/ReplEngine.cs` | modified — warnings printed to stderr |
| `src/Calc.Cli/Program.cs` | modified — warnings printed to stderr in `RunSource` |
| `tests/Calc.Core.Tests/ReservedWordsTests.cs` | created — unit tests for reserved-word policy |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified — reserved-word parser theories |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified — shadow warning tests |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | modified — `TryRun` warning tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — integration tests for reserved-word/shadow |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modified — REPL shadow warning tests |
| `management/backlog.yaml` | modified — task status/dates |
| `management/plans/P1-021-plan.md` | created |
| `management/plans/P1-021-improved.md` | created |
| `management/reviews/P1-021-review.md` | created |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
