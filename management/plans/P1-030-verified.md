# Verification Report: P1-030

**Task:** Support parenthesized multi-argument function calls f(a, b, c)
**Verified by:** AI
**Date:** 2026-07-05
**Branch:** feature/P1-030-parenthesized-multi-arg-calls
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3829 tests, 0 failed (453 Golden, 176 Repl, 2383 Core, 187 IO, 630 Integration) |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 21/21 smoke checks clean |
| Coverage | 94.6% | Meets >= 80% threshold |
| `dotnet build` | PASS | 0 warnings, 0 errors (Debug and Release) |

Full authoritative gate run: `./scripts/ci-local.sh` — exit 0, all stages green.

## Observable Output

```
$ dotnet run -c Release --project src/Calc.Cli -- -e "let f x y = x + y; f(2, 3)"
5
```

Expected: `5`. Result: MATCH.

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | `let f x y = x + y; f(2, 3)` evaluates to `5` | `Parse_ParenCallWithMultipleArgs_*`, golden `f(2, 3) #=> 5`, `Cli_ParenMultiArgCall_*` | PASS (manually re-verified: `5`) |
| 2 | `let g x = x^2; g(4)` (existing single-arg call) unchanged, `16` | Existing `ParserTests`/`EvaluatorTests` regression cases | PASS (manually re-verified: `16`) |
| 3 | `sqrt(49)` (existing builtin single-arg call) unchanged, `7` | Existing builtin call tests | PASS (manually re-verified: `7`) |
| 4 | `(2 + 3)` (grouped expression, no callee) still means arithmetic grouping | `Parse_GroupedExpression_*` regression test | PASS (manually re-verified: `5`) |
| 5 | `nCr(10, 3)` (existing multi-arg builtin) dispatches identically to `nCr 10 3` | golden `nCr(10, 3) #=> 120` | PASS (manually re-verified: both return `120`) |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test` — 3829/3829 passed | PASS |
| 2 | Observable output works as specified | `f(2, 3)` → `5` | PASS |
| 3 | Test coverage >= 80% | 94.6% project-wide | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` (Debug + Release) — 0 Warning(s), 0 Error(s) | PASS |
| 5 | `calc-engineering-design.md` §4/§20 grammar sketch updated | Commit `7e22031` — new "Problem 6" + `CallArgs` PEG production | PASS |
| 6 | Golden test added for `f(2, 3)` style calls | Commit `f14ec48` — `docs/golden/examples.md`, regenerated `golden-examples.tsv` | PASS |
| 7 | Integration test exercises the real binary | Commit `8973d9b` — `tests/Calc.Integration.Tests/CliTests.cs` | PASS |

## Code Review

Branch A: `management/reviews/P1-030-review.md` verdict is **PASS**, including a focused disambiguation audit (nested parens/brackets, both lambda forms, zero-arg calls, grouping parens, `withUnit`, postfix unit attachment — no collisions found). Spot-checked independently:

1. **Error handling** — `ParseCallArguments`'s `Expect(TokenKind.RParen, "expected ')' to close the argument list")` traced to `Parser.Expect` (`Parser.cs:1538-1546`): throws `CalcError(ErrorKind.Parse, Current.Span, message)` on mismatch — correct error model, not a bare exception.
2. **Disambiguation logic** — `ParenHasTopLevelComma()` hand-traced: bracket-depth tracking correctly skips nested `(`/`[` before matching the top-level comma; a comma-free `(...)` (grouping, either lambda form) falls through unchanged to the pre-existing single-argument path. Confirmed via manual CLI runs (`(2 + 3)` → `5`, `g(4)` → `16`, `sqrt(49)` → `7`) that none of the pre-existing forms regressed.
3. **Test fidelity** — spot-checked `nCr(10, 3)` and `nCr 10 3` both independently return `120` against the real binary, confirming the golden example isn't a rubber-stamp assertion.

Spot-check clean; review trusted.

## Commits

| Hash | Message |
|------|---------|
| `09e79af` | docs(plan): add implementation plan for P1-030 |
| `409f282` | chore(task): mark P1-030 as planned |
| `d986d97` | chore(task): mark P1-030 as in_progress |
| `bb47cbf` | test(parser): add failing tests for parenthesized multi-arg calls |
| `5028c2b` | feat(parser): support parenthesized multi-arg calls f(a, b, c) |
| `f14ec48` | test(golden): add f(2, 3) and nCr(10, 3) golden examples |
| `8973d9b` | test(cli): add integration tests for parenthesized multi-arg calls |
| `7e22031` | docs(design): document parenthesized multi-arg call grammar (P1-030) |
| `82c6304` | docs(changelog): document parenthesized multi-arg calls (P1-030) |
| `299d0cd` | chore(task): mark P1-030 as review |
| `b28d32a` | docs(review): add passing review for P1-030 |

All commits reference `Refs: P1-030`; conventional commit format throughout; clear RED→GREEN TDD pattern (`test(parser)` precedes `feat(parser)`).

## Files Changed

| File | Action | Notes |
|------|--------|-------|
| `src/Calc.Core/Parsing/Parser.cs` | modified | `ParenHasTopLevelComma()`, `ParseCallArguments()`, wired into `ParseApplication`'s juxtaposition loop |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified | AST-shape tests for all 5 behaviors + disambiguation edge cases |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | End-to-end value tests |
| `docs/golden/examples.md` | modified | `f(2, 3)` and `nCr(10, 3)` golden rows |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated | Corresponding golden rows via `gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | Real-binary integration tests |
| `calc-engineering-design.md` | modified | §4/§20 grammar sketch, new `CallArgs` PEG production |
| `CHANGELOG.md` | modified | `### Added` entry for P1-030 |
| `management/tasks/P1-030.yaml`, `management/backlog.yaml` | modified | Status transitions (planned → in_progress → review) |
| `management/plans/P1-030-plan.md` | added | Implementation plan |
| `management/reviews/P1-030-review.md` | added | Code review (PASS) |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
