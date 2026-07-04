# Code Review: P3-022

**Task:** Preserve container unit through elementwise `.+ .- .* ./` operators
**Reviewer:** AI
**Date:** 2026-07-04
**Branch:** feature/P3-022-elementwise-unit-preservation
**Iteration:** 2 (post-`/improve`)

## Verdict: PASS

## Findings

None.

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Iteration 1 Finding — Verified Resolved

| # | Severity | Finding | Resolution | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `CombineVectorElementwise`'s multiplicative full-dimension-cancellation fix-up (`Evaluator.cs:2254-2257`) had zero test coverage. | Commit `261ed8c` added two `[InlineData]` cases to `Evaluate_UnitDottedElementwise_CarriesUnit` in `tests/Calc.Core.Tests/EvaluatorTests.cs`: `[1000 m, 2000 m] ./ [1 km, 1 km]` → `[1, 2]` and `[NaN km, 2 km] ./ [1 m, 1 m]` → `[NaN, 2000]`. No production code changed — the underlying logic was already correct; only coverage was missing. | Re-ran `dotnet test --filter FullyQualifiedName~Evaluate_UnitDottedElementwise_CarriesUnit`: 8/8 pass. Cross-checked both new expected values directly against the built binary (`dotnet run --project src/Calc.Cli -- -e "..."`) — output matches exactly (`[1, 2]` and `[NaN, 2000]`). Full `./scripts/ci-local.sh` gate re-run clean. |

No new findings introduced by the fix. The change is additive (test-only), touches no production code, and does not alter any previously-passing category.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | Unit-mismatch failures route through `UnitArithmetic.CombineAdditive`/`CombineMultiplicative`, which raise `CalcError`/`ErrorKind.UnitMismatch` anchored at the operator span. No bare exceptions, no swallowed errors in changed code. |
| Input Validation | PASS | Length-mismatch guard runs before unit combination (`DimensionMismatch`, not a confusing unit error). Empty vectors, single-element vectors, and NaN elements all verified correct; `NaNValue` guarded before every `ScaleValue` call in both `CombineVectorElementwise` and `BroadcastVectorScalar`. |
| Naming | PASS | `CombineVectorElementwise` follows PascalCase/no-stuttering conventions, consistent with neighboring private instance helpers (comment blocks instead of `///`, matching the file's established style for non-public members). |
| Code Organization | PASS | Change confined to `src/Calc.Core/Evaluation/Evaluator.cs`; no new dependency, no I/O introduced; `Calc.Core`'s zero-I/O boundary intact. Dropping `static` from `EvaluateElementwise` required zero call-site edits. Matrix arm and `BroadcastMatrixScalar` correctly left untouched (no container-unit model for matrices — explicitly out of scope). |
| Correctness | PASS | All 5 task behaviors, the regression-guard (dimensionless unchanged), broadcast consistency, and now the full-dimension-cancellation fix-up are all verified against the real binary and match expected output exactly. `.^` confirmed unchanged/unit-less. |
| Test Quality | PASS | The one gap identified in iteration 1 (uncovered multiplicative fix-up branch) is now closed. Tests are table-driven (`[Theory]`), assert exact `ErrorKind.UnitMismatch` where relevant, are backed by golden `#=>` examples and CLI integration tests exercising the real binary with exit-code assertions. |

## Test Coverage
- Project-wide line coverage: 94.6% (min 80%) — gate passes.
- `CombineVectorElementwise`'s magnitude-fix-up branch (`Evaluator.cs:2254-2257`), previously uncovered, is now exercised by two dedicated `[InlineData]` cases.
- All 5 task-YAML behaviors have direct test coverage (unit tests + golden examples + CLI integration tests).

## Gate Results (this iteration)
- `./scripts/ci-local.sh`: PASS — build (0 warnings/errors), tests (3769/3769: 176 Repl + 447 Golden + 2335 Core + 187 IO + 624 Integration), coverage 94.6%, `dotnet format --verify-no-changes` clean, golden corpus fresh, backlog/task reconciliation clean, smoke suite PASS.

## Summary
The single Medium finding from iteration 1 — a genuinely new code path (multiplicative full-dimension-cancellation fix-up) shipped without a pinning test — has been fully resolved via a minimal, test-only commit (`261ed8c`) that adds exactly the two cases the prior review recommended. No production code changed as part of the fix, and no new issues were introduced. The implementation remains a clean, well-scoped port of `EvaluateVectorBinary`'s unit-combination pattern onto the dotted elementwise path; every behavior/observable in the task YAML is now covered by a passing unit test, a golden example, and/or an integration test, and the full CI gate is green.
