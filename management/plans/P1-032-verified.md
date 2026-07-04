# Verification Report: P1-032

**Task:** Fix bound variables that share a name with a unit symbol breaking function-argument parsing
**Verified by:** AI
**Date:** 2026-07-04
**Branch:** feature/P1-032-unit-symbol-variable-shadowing
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3717 tests, 0 failed (438 Golden, 176 Repl, 2302 Core, 187 IO, 614 Integration) |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 21/21 smoke checks clean |
| Coverage | 94.6% | Meets >= 80% threshold |
| `dotnet build` | PASS | 0 warnings, 0 errors |
| `python3 scripts/gen-golden.py --check` | PASS | 328 golden examples, fresh |
| `validate-tasks` / `reconcile-backlog` | PASS | 105 task files valid and git-consistent |

Full authoritative gate run: `./scripts/ci-local.sh` — exit 0, all stages green.

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "let A = [1,2;3,4]; det A"
-2.0
```

Expected: task YAML states `-2`; the plan documented this as a formatting
imprecision reconciled against the existing golden corpus convention
(`det [1, 2; 3, 4] #=> -2.0`, `docs/golden/examples.md:455`) — all decimal
results in this codebase render with an explicit `.0`. The underlying bug
(the self-referential `Error[undefined] undefined name 'det'; did you mean
'det'?`) is fixed; the value is the correct determinant.
Result: MATCH (semantically identical value; float-format convention consistent with rest of corpus)

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | `let A = [1,2;3,4]; det A` returns determinant, not undefined-name error | `Parse_BoundUnitNamedVar_IsApplicationNotUnitAttachment`, `Evaluate_DetOfBoundUnitNamedMatrix_ReturnsDeterminant`, `Cli_UnitShadowingVar_PrintsResultExit0` | PASS |
| 2 | `let A = [1,2;3,4]; transpose A` returns transposed matrix | `Parse_BoundUnitNamedVar_Transpose_IsApplication`, `Evaluate_TransposeOfBoundUnitNamedMatrix_ReturnsTranspose`, `Cli_UnitShadowingVar_PrintsResultExit0` | PASS |
| 3 | `let Z = [1,2;3,4]; det Z` (non-colliding name) unchanged | `Parse_NonCollidingBoundVar_IsApplication`, `Evaluate_NonCollidingBoundVar_Unchanged` | PASS |
| 4 | `det (A)` parenthesized workaround unchanged | `Parse_ParenthesizedBoundVar_IsApplication`, `Evaluate_ParenthesizedBoundVar_Unchanged` | PASS |
| 5 | `5 A` with `A` unbound still attaches Ampere unit | `Parse_UnboundUnitSymbol_StillUnitAttachment`, `Evaluate_UnboundUnitAttachment_Unchanged`, `Cli_UnboundUnitSymbol_StillAttachesUnit` | PASS |

All ran directly via `dotnet test --filter` in this verification session; each
observed passing (5/5 parser-layer, 5/5 evaluator-layer, 6/6 CLI-layer).

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test` — 3717/3717 passed | PASS |
| 2 | Observable output works as specified | `-2.0` returned; bug (undefined-name error) eliminated | PASS |
| 3 | Test coverage >= 80% | 94.6% project-wide | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` — 0 Warning(s), 0 Error(s) | PASS |
| 5 | Golden test added for unit-symbol-shadowing var as function argument | `docs/golden/examples.md:463-464`, `tests/Calc.Golden.Tests/golden-examples.tsv:233-234` | PASS |
| 6 | Integration test exercises the real binary | `Cli_UnitShadowingVar_PrintsResultExit0`, `Cli_UnboundUnitSymbol_StillAttachesUnit` (`tests/Calc.Integration.Tests/CliTests.cs`) | PASS |

## Code Review

Branch A: `management/reviews/P1-032-review.md` verdict is **PASS**. Spot-checked:

1. **Error handling** — no new error paths introduced; `try/finally` in `PushScope`/`PopScope` usage is for scope restoration, not error suppression. Confirmed by reading `Parser.cs:420-429` and `1258-1266`.
2. **Public symbol XML docs** — the new 3-arg `Parser` constructor (`Parser.cs:47-63`) has full `<summary>`/`<param>` XML doc comments; verified directly.
3. **Test fidelity** — `Parse_BoundUnitNamedVar_IsApplicationNotUnitAttachment` asserts the actual AST shape (`FunctionApplication` with `Callee="det"`, `Argument=Identifier("A")`), not merely "no exception" — confirmed it exercises the real behavior, not a smoke check.

Spot-check clean; review trusted.

## Commits

| Hash | Message |
|------|---------|
| `cea7014` | docs(plan): add implementation plan for P1-032 |
| `c15f7e3` | chore(task): mark P1-032 as planned |
| `2bdfe54` | test(parser): add failing tests for unit-symbol-shadowing bound vars |
| `7262b66` | chore(task): mark P1-032 as in_progress |
| `813c5ad` | feat(parser): bound names shadow same-named unit symbols in argument position |
| `012e5c9` | test(parser): add failing tests for lambda/function param unit shadowing |
| `5cf8a34` | feat(parser): scope function/lambda params so they shadow unit symbols |
| `f49ff44` | test(eval): add failing test for cross-line unit-shadowing binding |
| `3337077` | feat(eval): seed per-line Parser with session's bound names |
| `34cb661` | test(eval): lock in end-to-end values for unit-shadowing bound vars |
| `009b75d` | docs(golden): add det/transpose rows for unit-shadowing bound vars |
| `950a39e` | test(cli): add integration tests for unit-shadowing bound variables |
| `e748c45` | docs(changelog): document P1-032 unit-symbol-shadowing fix |
| `3fcf592` | chore(task): mark P1-032 as review |
| `ccd8f2c` | docs(review): add passing review for P1-032 |

All commits reference `Refs: P1-032`; conventional commit format throughout; clear RED→GREEN TDD pattern (test commits precede their matching feat commits at each layer).

## Files Changed

| File | Action | Notes |
|------|--------|-------|
| `src/Calc.Core/Parsing/Parser.cs` | modified | `_boundNames` field, 3-arg constructor overload, `RecordBinding`/`PushScope`/`PopScope`, binding-aware `CanStartArgument` |
| `src/Calc.Core/Evaluation/Session.cs` | modified | Seed each per-line `Parser` with `_environment.BoundNames` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified | AST-shape tests for all 5 behaviors + param/lambda shadowing edge cases |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | End-to-end value tests for all 5 behaviors + edge cases |
| `tests/Calc.Core.Tests/SessionTests.cs` | modified | Cross-line REPL/session binding continuity test |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | Real-binary integration tests |
| `docs/golden/examples.md` | modified | Two new `#=>` rows (`det A`, `transpose A`) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated | Corresponding golden rows via `gen-golden.py` |
| `CHANGELOG.md` | modified | `### Fixed` entry for P1-032 |
| `management/tasks/P1-032.yaml`, `management/backlog.yaml` | modified | Status transitions (planned → in_progress → review) |
| `management/plans/P1-032-plan.md` | added | Implementation plan |
| `management/reviews/P1-032-review.md` | added | Code review (PASS) |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
