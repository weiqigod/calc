# Verification Report: P5-007

**Task:** --complex on|off and --strict mode: domain errors, dimensionless trig, comparison strictness, underflow warning
**Verified by:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-007-complex-strict-modes
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` (Calc.Core.Tests) | PASS | 2187 tests, 287 ms |
| `dotnet test` (Calc.Golden.Tests) | PASS | 407 tests, 88 ms |
| `dotnet test` (Calc.Repl.Tests) | PASS | 168 tests, 132 ms |
| `dotnet test` (Calc.IO.Tests) | PASS | 179 tests, 72 ms |
| `dotnet test` (Calc.Integration.Tests) | PASS | 564 tests, 32 s |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (21 checks) |
| Coverage | 94.4% | Meets >= 80% threshold |

## Observable Output

### Observable 1: `--complex off -e "sqrt(-1)"` exits 3 with domain error
```
Error[domain] at col 1: sqrt of a negative number requires complex mode
  sqrt(-1)
  ^^^^
  hint: enable complex mode (--complex on) or omit --strict
Exit: 3
```
Expected: `Error[domain] sqrt of a negative number requires complex mode` to stderr and exits 3.
Result: MATCH

### Observable 2: `--strict -e "sqrt(-1)"` exits 3 with domain error
```
Error[domain] at col 1: sqrt of a negative number requires complex mode
  sqrt(-1)
  ^^^^
  hint: enable complex mode (--complex on) or omit --strict
Exit: 3
```
Expected: `Error[domain]` likewise errors (no implicit complex promotion). Exits 3.
Result: MATCH

### Observable 3: Default `-e "sqrt(-1)"` prints `0+1i`
```
0+1i
Exit: 0
```
Expected: `0+1i`.
Result: MATCH

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | Default `sqrt(-1)` → `0+1i` | `Sqrt_DefaultMode_PromotesToComplex` (golden), `Apply_SqrtNegative_DefaultParams_UnchangedPromotion` (unit), `Cli_Default_SqrtNegative_PromotesExit0` (integration) | PASS |
| 2 | `--complex off` + `sqrt(-1)` → `Error[domain]` | `Sqrt_ComplexOff_RaisesDomain` (golden), `Apply_SqrtNegative_ComplexOffOrStrict_RaisesDomain` (unit), `Cli_ComplexOff_SqrtNegative_DomainErrorExit3` (integration) | PASS |
| 3 | `--strict` + `sqrt(-1)` → `Error[domain]` | `Sqrt_StrictMode_RaisesDomain` (golden), `Cli_Strict_SqrtNegative_DomainErrorExit3` (integration) | PASS |
| 4 | `--strict` + `sin(5 m)` → unit error | `Apply_StrictSin_UnitBearingNonAngle_RaisesUnitMismatch` (unit) | PASS |
| 5 | `--strict` + `5 m < 3 s` → error | `Compare_IncompatibleUnits_RaisesUnitMismatch_DefaultAndStrict` (unit), `Cli_Strict_IncompatibleUnitComparison_Exit3` (integration) | PASS |
| 6 | `--strict` underflow → `Warning[underflow]`, exit 0 | `Multiply_StrictUnderflowToZero_EmitsWarning_AndReturnsZero` (unit), `Cli_Strict_Underflow_WarnsToStderr_Exit0` (integration) | PASS |
| 7 | REPL `:strict`/`:complex` share one code path | `Dispatch_StrictThenSqrtNegative_RaisesDomain`, `Dispatch_ComplexOffThenSqrtNegative_RaisesDomain` (REPL tests) | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 3505 total tests, 0 failures | PASS |
| 2 | Observable output works as specified | All 3 CLI observables verified above | PASS |
| 3 | Test coverage >= 80% | 94.4% | PASS |
| 4 | No build warnings or analyzer errors | Clean `dotnet build` — 0 Warning(s), 0 Error(s) | PASS |
| 5 | `--help` text clarifies `--strict` and `--complex` behavioural effects | Program.cs help text updated | PASS |
| 6 | Golden test added for `--complex off`/`--strict` `sqrt(-1)` domain errors and default promotion | `StrictComplexGoldenTests.cs` covers all 3 cases | PASS |
| 7 | Integration test exercises the real binary (strict comparison error and underflow warning to stderr) | `CliTests.cs` has `Cli_Strict_IncompatibleUnitComparison_Exit3` and `Cli_Strict_Underflow_WarnsToStderr_Exit0` | PASS |

## Code Review

Branch A applies: review file `management/reviews/P5-007-review.md` has verdict **PASS**.

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Input validation | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |
| Coverage | PASS (94.4%) |

Review trusted, spot-check clean: PASS on all three verification cycles including High finding fix for Power operator gate.

## Commits

| Hash | Message |
|------|---------|
| e39425c | docs(review): add passing review for P5-007 |
| 5bd7de4 | docs(review): add improvement report for P5-007 (iteration 2) |
| bc48536 | fix(evaluator): gate Power negative-base complex promotion on --complex/--strict |
| 43be376 | docs(review): add review with findings for P5-007 (iteration 2) |
| e67101e | docs(review): add improvement report for P5-007 |
| 97b66cf | test(repl): add :complex and :strict to CommandNames exhaustive list test |
| b8e95f5 | test(evaluator): add underflow warning tests for Div and Pow operators |
| c5c228f | docs(functions): update sqrt :info description to reflect strict/complex-off behavior |
| 66897e1 | fix(functions): forward strict flag to Atan2 for unit validation |
| a6c87c0 | chore(task): mark P5-007 as review |
| 63f28dd | test(golden): StrictComplexGoldenTests and integration tests for P5-007 |
| 5c222d3 | feat(cli): --strict flag, :complex/:strict REPL cmds, and --help text |
| 8f2f076 | test(repl): add failing tests for :complex/:strict REPL commands |
| 70b2ba6 | feat(eval): underflow warning in strict mode; Session.SetStrict; evaluator chain |
| 2d489d0 | test(eval): add failing tests for comparison+underflow; fix P5-006 placeholder |
| 67ee158 | feat(funcs): complex/strict gate on sqrt; strict trig/exp/log unit check |
| 3b2bb4f | test(funcs): add failing tests for sqrt complex-gate and strict trig/log |
| e556f3c | feat(eval): add _complex/_strict fields and WithComplexStrict to Evaluator |
| 49ce10a | test(eval): add failing tests for WithComplexStrict threading |

## Files Changed

Key files modified (per review):
- `src/Calc.Core/Functions/BuiltinFunctions.cs` — sqrt/trig/exp/log/atan2 gates, `IsPureAngle`, `RequireAngleOrDimensionless`, `RequireDimensionless`
- `src/Calc.Core/Evaluation/Evaluator.cs` — `WithComplexStrict`, `WarnIfUnderflow`, Power gate, comparison gate, `_complex`/`_strict` fields
- `src/Calc.Repl/Session.cs` — `SetStrict`, `SetComplex`, `:strict`/`:complex` dispatch
- `src/Calc.Cli/Program.cs` — `--strict` CLI flag, `--help` text, warning/error output
- `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` — sqrt/trig unit tests
- `tests/Calc.Core.Tests/EvaluatorTests.cs` — comparison/underflow/Power tests
- `tests/Calc.Golden.Tests/StrictComplexGoldenTests.cs` — golden tests (new file)
- `tests/Calc.Repl.Tests/ReplCommandsTests.cs` — REPL `:strict`/`:complex` tests
- `tests/Calc.Integration.Tests/CliTests.cs` — integration tests

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
