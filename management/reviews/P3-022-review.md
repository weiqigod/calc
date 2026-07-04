# Code Review: P3-022

**Task:** Preserve container unit through elementwise `.+ .- .* ./` operators
**Reviewer:** AI
**Date:** 2026-07-04
**Branch:** feature/P3-022-elementwise-unit-preservation

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `src/Calc.Core/Evaluation/Evaluator.cs` | 2254-2257 | `CombineVectorElementwise`'s multiplicative full-dimension-cancellation fix-up (`if (magnitudeFixup != 1m && elem is not NaNValue) { elem = ScaleValue(elem, magnitudeFixup); }`) is genuinely new logic — there is no non-dotted equivalent, since `EvaluateVectorBinary`'s vector⊕vector arm explicitly rejects `*`/`/` between two vectors as a type error, so vector⊕vector unit-combination under `.* ./` did not exist anywhere in the codebase before this task. It is not exercised by any test: confirmed by grepping every test file (`EvaluatorTests.cs`, `CliTests.cs`, `docs/golden/examples.md`) for a vector `.* ./` pairing that fully cancels dimensions (e.g. `m ÷ km`), and by instrumented coverage (`TestResults/*/coverage.cobertura.xml`, the Calc.Core.Tests report) showing 0 hits on lines 2255-2257 while every other line of the new helper shows ≥1 hits. Manual verification via the built binary confirms the logic itself is currently correct (`[1000 m, 2000 m] ./ [1 km, 1 km]` → `[1, 2]`; `[NaN km, 2 km] ./ [1 m, 1 m]` → `[NaN, 2000]`), but nothing in the automated suite pins this behaviour, which is a direct gap against the mandatory TDD rule ("Never write implementation code without a failing test first") and the completeness contract. | Add a `[Theory]` case (e.g. to `Evaluate_UnitDottedElementwise_CarriesUnit`) pinning a full-dimension-cancellation scenario such as `[InlineData("[1000 m, 2000 m] ./ [1 km, 1 km]", "[1, 2]")]`, and ideally a NaN-interaction variant, so the fix-up wiring is protected by a regression test going forward. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All unit-mismatch failures route through `UnitArithmetic.CombineAdditive`/`CombineMultiplicative`, which raise `CalcError`/`ErrorKind.UnitMismatch` anchored at the operator span (unchanged, existing helper). No bare exceptions, no swallowed errors, in the changed code. |
| Input Validation | PASS | Length-mismatch guard runs before unit combination (verified: a length-mismatched pair reports `DimensionMismatch`, not a confusing unit error). Empty vectors (`[] .+ []`), single-element vectors, and NaN elements verified manually and via the new tests to behave correctly; `NaNValue` is guarded before every `ScaleValue` call (both in `CombineVectorElementwise` and `BroadcastVectorScalar`), preventing the documented `ToDecimal`-throws-on-NaN risk. |
| Naming | PASS | `CombineVectorElementwise` follows PascalCase/no-stuttering conventions; matches the file's existing private-instance-helper style (comment blocks instead of `///`, consistent with `EvaluateVectorBinary` and neighbouring methods — none of which are public, so XML doc comments are not required here). |
| Code Organization | PASS | Change confined entirely to `src/Calc.Core/Evaluation/Evaluator.cs`; no new dependency, no I/O introduced, `Calc.Core`'s zero-I/O boundary intact. Dropping `static` from `EvaluateElementwise` required zero call-site edits (both callers already instance methods, confirmed by build success). Matrix arm and `BroadcastMatrixScalar` correctly left untouched (no container-unit model exists for matrices — out of scope, explicitly documented). |
| Correctness | PASS (see Finding #1 for the accompanying test gap) | Manually re-derived and spot-checked every behavior: additive cross-scale pre-scaling (`[1 km, 2 km] .+ [500 m, 500 m]` → `[1.5, 2.5] km`), multiplicative unit×dimensionless (`[1 kg, 2 kg] .* [3, 4]` → `[3, 8] kg`), unit÷unit compound (`[6 m, 8 m] ./ [2 s, 2 s]` → `[3.0, 4.0] m/s`), NaN-with-unit propagation (`[NaN m, 5 m] .+ [1 m, 2 m]` → `[NaN, 7] m`), operand-order invariance for broadcast (`5 m .+ [10 m, 20 m]` == `[10 m, 20 m] .+ 5 m`), and the full-dimension-cancellation fix-up path (not covered by any test — Finding #1) all produced correct results against the real binary. `.^` (`DotPow`) confirmed unchanged/unit-less on both sides, matching the explicit out-of-scope call. |
| Test Quality | FAIL | New `[Theory]`/`[Fact]` tests are table-driven, assert exact `ErrorKind.UnitMismatch`, cover the regression/dimensionless-unchanged case, and are backed by a golden example and two integration tests exercising the real binary and exit codes — good coverage overall. The one gap is Finding #1: the multiplicative full-dimension-cancellation branch inside the new vector⊕vector helper has zero test coverage. |

## Test Coverage
- Coverage: 94.5% overall (project-wide, min 80%) — gate passes.
- Missing coverage: `CombineVectorElementwise` lines 2255-2257 (multiplicative magnitude fix-up applied per element on full dimension cancellation for `.* ./` between two unit-bearing vectors) — 0 hits in the Calc.Core.Tests coverage report; see Finding #1.

## Summary
The implementation is a clean, well-scoped port of `EvaluateVectorBinary`'s proven unit-combination pattern onto the dotted elementwise path, matches the plan closely, and every behavior/observable in the task YAML is covered by a passing test, a golden example, and an integration test. The one real gap is that the multiplicative full-dimension-cancellation fix-up — new logic with no prior analog in the codebase — shipped without a driving test; manual verification shows it is currently correct, but per the project's mandatory TDD rule this needs a pinning regression test before the task can be marked done.
