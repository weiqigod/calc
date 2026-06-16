# Verification Report: P1-020

**Task:** Multi-line function bodies with local bindings and conditionals
**Verified by:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-020-multiline-function-bodies
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 535 tests (356 core, 98 integration, 69 golden, 12 repl), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean — all 8 checks pass |
| Coverage | 95.4% | Exceeds >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e $'let classify x =\n    let t = x * 2\n    if t > 10 then 1 else 0\nclassify 6'
1

$ dotnet run --project src/Calc.Cli -- -e $'let f x =\n    let y = x + 1\n    y * 2\nf 4'
10
```

Expected: `1` and `10` respectively
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | Contiguous deeper-indented lines form body; last expr is return | `EvaluateProgram_MultiLineBody_ReturnsExpected` | PASS |
| 2 | Body-local `let t` scoped to body; referencing outside raises `Error[undefined]` | `EvaluateProgram_NestedFunctionDoesNotLeak`, `Cli_LocalLetInMultiLineBodyDoesNotLeak_WritesUndefinedExit3` | PASS |
| 3 | Local bindings + if/else chain returns correct branch value | `EvaluateProgram_MultiLineBody_ReturnsExpected` (classify 6 → 1) | PASS |
| 4 | Blank line at outer indentation level ends body | `ParseStatement_IndentedBody*` parser tests | PASS |
| 5 | Nested local function callable in body, not outside it | `EvaluateProgram_NestedFunctionDoesNotLeak`, `Cli_NestedFunctionDoesNotLeak_WritesUndefinedExit3` | PASS |
| 6 | Error in body reports in-function line + call site (spec §13) | `EvaluateProgram_ErrorInBody_CarriesCallFrame`, `Cli_DivisionByZeroInBody_ReportsInFunctionAndCallSiteExit3` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 535 tests pass, 0 fail | PASS |
| 2 | Observable output works as specified | Both commands print expected output | PASS |
| 3 | Test coverage >= 80% | 95.4% line coverage | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build`: 0 Warnings, 0 Errors | PASS |
| 5 | Golden test added for any new spec example | 2 golden rows added in `docs/golden/examples.md`, TSV regenerated | PASS |
| 6 | Integration test exercises real binary (multi-line body + scope isolation) | 5 integration tests: `Cli_MultiLineBody_*`, `Cli_NestedFunctionDoesNotLeak_*`, `Cli_LocalLetInMultiLineBodyDoesNotLeak_*`, `Cli_DivisionByZeroInBody_*` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |

Branch A: Review PASS trusted (iteration 2, all iteration-1 findings resolved), spot-check clean:
- Error site: `ApplyUserFunction` catch block uses `CalcError.WithCallSite` with correct `CallFrame` — no bare exceptions
- Public symbol `CallFrame`: XML doc comment present at line 3 of `CallFrame.cs`
- Test `WithCallSite_OnFrameless_AttachesFrame` in `ErrorFormatterTests.cs`: verifies both frame attachment and property preservation (Kind, Span)

## Commits

| Hash | Message |
|------|---------|
| 795298c | docs(review): add passing review for P1-020 |
| 345da06 | docs(review): add improvement report for P1-020 |
| 5ec2e51 | fix(core): resolve P1-020 review findings |
| ab192d9 | docs(review): add review with findings for P1-020 |
| b9a10ae | chore(task): mark P1-020 as review |
| c47591a | refactor(errors): fix whitespace formatting in ErrorFormatterTests |
| 5f8024d | docs: add P1-020 golden examples, CHANGELOG entry, and help text |
| 0feb293 | test(cli): add P1-020 integration tests for nested defs and call-frame |
| e1ef19f | test(eval): add P1-020 evaluator tests for nested defs and call-frame |
| 6297e46 | test(parser): add nested-def body statement tests for P1-020 |
| d588166 | feat(errors): render call frame in ErrorFormatter (spec §13) |
| 26c785e | test(errors): add RED tests for CallFrame/WithCallSite and call-frame rendering |
| e33880f | feat(eval): nested function defs in bodies + call-frame on errors (P1-020 Steps 1,2,4,5) |
| 0369a4d | test(parser): update FunctionBody.Locals refs to .Statements (RED) |
| 32c81c7 | chore(task): mark P1-020 as in_progress |
| ccb1fe1 | chore(task): mark P1-020 as planned |
| 2e59f21 | docs(plan): add implementation plan for P1-020 |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Ast/FunctionBody.cs` | modified — Locals→Statements rename, element type LetBinding→Expr |
| `src/Calc.Core/Errors/CallFrame.cs` | created — CallFrame readonly record struct |
| `src/Calc.Core/Errors/CalcError.cs` | modified — CallSite property + WithCallSite helper |
| `src/Calc.Core/Errors/ErrorFormatter.cs` | modified — call frame rendering between message and hint |
| `src/Calc.Core/Parsing/Parser.cs` | modified — nested def support in both body parsers |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — EvaluateBodyStatement dispatch + call-frame try/catch + GuardName |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified — 3 new nested-def tests + updated Statements refs |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified — 6 new evaluator tests |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modified — 4 new call-frame formatter tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — 5 new integration tests |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified — 2 new golden rows |
| `docs/golden/examples.md` | modified — 2 new golden examples |
| `src/Calc.Cli/Program.cs` | modified — help text updated for nested defs |
| `CHANGELOG.md` | modified — P1-020 unreleased entry |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
