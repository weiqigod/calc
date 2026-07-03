# Verification Report: P1-028

**Task:** Bound arity: stop bare-identifier arguments from swallowing the outer call's remaining arguments
**Verified by:** AI
**Date:** 2026-07-03
**Branch:** feature/P1-028-bound-arity-argument-parsing
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet build` | PASS | 0 warnings, 0 errors |
| `dotnet test` | PASS | 3651 tests: 2253 Calc.Core.Tests, 605 Calc.Integration.Tests, 430 Calc.Golden.Tests, 187 Calc.IO.Tests, 176 Calc.Repl.Tests |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `python3 scripts/gen-golden.py --check` | PASS | 326 golden examples, fresh |
| `./smoke/run.sh` | PASS | All 21 smoke checks clean |
| Coverage | 94.4% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "let f x y = x + y; let a = 2; let b = 3; f a b"
5
```

Expected: `5` (previously `Error[arity] 'f' requires 2 arguments... got 1`)
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `let f x y = x + y; let a = 2; let b = 3; f a b` → `5`, not arity error | `Evaluate_MultiArgBareIdentifierArgs_ReturnsSum` | PASS |
| 2 | `map addTax prices` matches `map addTax [10,20,30]` → `[10.8, 21.6, 32.4]` | `Evaluate_MapNamedFunctionIdentifierCollection_MatchesLiteralForm` | PASS |
| 3 | `dot v1 v2` → `0`, not type error | `Evaluate_DotBareIdentifierArgs_ReturnsScalar` | PASS |
| 4 | `cross v1 v2` → `[0, 0, 1]` | `Evaluate_CrossBareIdentifierArgs_ReturnsVector` | PASS |
| 5 | `f 2 b` (mixed literal/variable), unchanged | `Evaluate_MixedLiteralIdentifierArg_Unchanged` | PASS |
| 6 | `reduce (...) (first payments) (drop 1 payments)` → `30` | `Evaluate_ReduceParenthesizedArgs_ReturnsMax` | PASS |

Also independently re-run against the real built binary for all 6 behaviors (see Observable Output above and manual CLI spot-checks); all matched expected output exactly.

Parser AST-shape and CLI-integration layers additionally verified directly:
`Parse_BareIdentifierArgs_NestLeftAssociative`, `Parse_TwoBareIdentifierArgs_ProducesTwoArgApplication`,
`Parse_NestedApplication_RequiresParens`, `Parse_MixedLiteralIdentifierArgs_NestLeftAssociative` (6 tests, Calc.Core.Tests) and
`Cli_BareIdentifierArgs_PrintsResultExit0` (4 theory cases, Calc.Integration.Tests) — all PASS.

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | filtered `dotnet test` runs, 6/6 evaluator + 10/10 parser/CLI tests green | PASS |
| 2 | Observable output works as specified | `dotnet run ... -e "..."` → `5` | PASS |
| 3 | Test coverage >= 80% | `ci-local.sh` coverage step: 94.4% | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` in `ci-local.sh`: 0 warnings, 0 errors | PASS |
| 5 | Golden test added locking `f a b`-shaped calls | `docs/golden/examples.md:130` (`f a b #=> 5`), plus `dot v1 v2`, `cross v1 v2`, `map addTax prices` rows; `golden-examples.tsv` regenerated and fresh | PASS |
| 6 | Integration test exercises the real binary for map/dot/cross regression cases | `CliTests.cs` `Cli_BareIdentifierArgs_PrintsResultExit0` theory (4 cases) | PASS |
| 7 | Full regression pass over parser/application test suites | `ci-local.sh`: 3651/3651 tests pass, 0 regressions | PASS |

## Code Review

Branch A: `management/reviews/P1-028-review.md` verdict is PASS. Spot-checked independently:

| Check | Status |
|-------|--------|
| Parser fix matches plan (`ParseArgument() => ParsePrefix()`, single call-site swap in `ParseApplication`) | PASS — read `src/Calc.Core/Parsing/Parser.cs:632-666` directly |
| Comments accurately describe new behavior and reference P1-028 | PASS |
| Random test (`Evaluate_ReduceParenthesizedArgs_ReturnsMax`) exercises what it claims (behavior 6, parenthesized-argument regression guard) | PASS |
| No new public API surface; `ParseArgument` is a private seam consistent with sibling `private Expr Parse*` methods (no XML doc needed, matches file convention) | PASS |
| `CanStartArgument` untouched (confirmed orthogonal to P1-032's separate bug) | PASS |

No new issues found. Review trusted.

## Commits

| Hash | Message |
|------|---------|
| `d75e48f` | docs(plan): add implementation plan for P1-028 |
| `5e00f61` | chore(task): mark P1-028 as planned |
| `9a260a1` | chore(task): mark P1-028 as in_progress |
| `5844d34` | test(parser): add failing tests for bare-identifier argument boundaries |
| `be5060a` | feat(parser): bound juxtaposition arguments to a single prefix atom |
| `6e065b3` | test(eval): parenthesize double-transpose composition for P1-028 |
| `9648677` | docs(plan): record test-impact-audit gap found during execute for P1-028 |
| `6090fc2` | test(eval): add end-to-end behavior tests for bound-arity argument fix |
| `1537ba7` | test(eval): lock bare-identifier-argument calls in the golden corpus |
| `1afac30` | test(cli): add integration tests for bound-arity bare-identifier args |
| `f3b3a5d` | chore(task): mark P1-028 as review |
| `f1b24d6` | docs(review): add review with findings for P1-028 |
| `ad3bdbf` | docs(changelog): add Unreleased entry for P1-028 bound-arity fix |
| `77168e7` | docs(review): add improvement report for P1-028 |
| `92ae02e` | docs(review): add passing review for P1-028 |

TDD pattern confirmed: `test(parser)` (RED) precedes `feat(parser)` (GREEN) at `5844d34` → `be5060a`. All commits reference P1-028 in scope/message; conventional commit format used throughout.

## Files Changed

| File | Action | Notes |
|------|--------|-------|
| `src/Calc.Core/Parsing/Parser.cs` | modified | Single call-site swap in `ParseApplication`; new private `ParseArgument()` seam |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified | AST-shape tests for bare-identifier argument boundaries |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | End-to-end behavior tests (6 behaviors + 2 edge cases) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modified | Fixed `Transpose_Twice_IsIdentity` to parenthesize nested call under new grammar |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | Real-binary integration tests for map/dot/cross/multi-arg regression |
| `docs/golden/examples.md` | modified | Added `#=>` rows for bare-identifier-argument calls |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated | Locked new golden rows |
| `CHANGELOG.md` | modified | `### Fixed` entry under `## [Unreleased]` |
| `management/tasks/P1-028.yaml`, `management/backlog.yaml` | modified | Status transitions (planned → in_progress → review) |
| `management/plans/P1-028-plan.md`, `-improved.md` | added | Plan and improvement report |
| `management/reviews/P1-028-review.md` | added | Code review (PASS) |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
