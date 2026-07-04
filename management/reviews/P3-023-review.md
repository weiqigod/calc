# Code Review: P3-023

**Task:** Make median, variance, and stdev unit-aware like mean and sum
**Reviewer:** AI
**Date:** 2026-07-04
**Branch:** feature/P3-023-unit-aware-median-variance-stdev

## Verdict: PASS

## Findings

None.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No new throw sites. Existing `CalcError` usages (`EmptyCollection`, `Domain`, `UnitMismatch`) in `Median`/`TrySampleVariance` are untouched; verified against the real binary that all three error paths still fire with unit-bearing input. |
| Input Validation | PASS | Empty vector, single-element (n-1=0), NaN-bearing, and incompatible-unit vectors all verified against the built binary to behave identically to before, including with units attached. |
| Naming | PASS | `PascalCase`/`camelCase` conventions followed; new private overload `ReattachAggregateUnit(UnitDimension?, CalcValue, bool)` is a legitimate overload (not stuttering); XML doc comments present on all three modified public-facing functions (`Median`, `Variance`, `Stdev` are private but documented per existing file convention); stale doc comment ("Unit-aware median is deferred to P3-019") corrected. |
| Code Organization | PASS | Single file (`Calc.Core/Functions/BuiltinFunctions.cs`) touched in `src/`; no I/O/console/filesystem dependency introduced; `Calc.Core.csproj` unchanged. The unit-taking `ReattachAggregateUnit` overload is a clean, behavior-preserving refactor — `Sum`/`Mean` delegate through the `VectorValue` overload unchanged. |
| Correctness | PASS | Independently verified against the running binary (not just the test suite): `median [180 cm, 175 cm, 183 cm]` → `180 cm`, `stdev [...]` → `4.04145188433 cm`, `variance [...]` → `16.3333333333 cm^2`; dimensionless, empty, single-element, NaN, and incompatible-unit cases all unchanged. `Variance`'s use of `UnitArithmetic.CombinePower` (not the task-YAML-suggested `CombineMultiplicative`) is the correct choice — confirmed by direct testing that `CombineMultiplicative` would have produced `cm*cm` instead of `cm^2`. |
| Test Quality | PASS | New `[Theory]` tests cover unit-carrying, dimensionless regression, empty-collection, single-element domain error, NaN propagation, and incompatible-unit-mismatch cases for all three functions, matching the established `Stats_*` precedent from P3-018. Golden `#=>` examples and CLI integration tests (real-binary, exit-code + stdout/stderr assertions) both added. All behaviors in the task YAML map to at least one test. |

## Test Coverage
- Overall solution line coverage: 94.6% (min 80%)
- No missing coverage identified in the diff; both branches of `ReattachAggregateUnit` (unit-bearing / dimensionless) and both outcomes of `TrySampleVariance` (unit-bearing / dimensionless × success/NaN) are exercised by the new theories.

## Verification Performed
- `./scripts/ci-local.sh` — full gate: build (0 warnings), test (3804 tests across 5 assemblies, 0 failures), coverage 94.6%, `dotnet format --verify-no-changes` clean, golden corpus fresh, smoke suite PASS.
- Diff read in full: `src/Calc.Core/Functions/BuiltinFunctions.cs`, `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs`, `tests/Calc.Integration.Tests/CliTests.cs`, `docs/golden/examples.md`, `tests/Calc.Golden.Tests/golden-examples.tsv`, `CHANGELOG.md`, `management/backlog.yaml`, `management/tasks/P3-023.yaml`, `management/plans/P3-023-plan.md`.
- Manually re-ran the observable command and additional edge cases (compound units `m/s`, negative values, single-element NaN vector) directly against the built CLI, independent of the checked-in test suite.
- Confirmed no stale references to "unit-aware median deferred" remain anywhere in the codebase.
- Confirmed `Calc.Core` has no I/O/console/filesystem dependency (module boundary intact).

## Note (does not affect verdict)
Squaring a *compound* unit (e.g. `variance [10 m/s, 20 m/s, 30 m/s]` → `100 m/s^2`, dimensionally `m²/s²` but spelled ambiguously) inherits a pre-existing display-naming quirk in `UnitArithmetic.CombinePower`/`UnitNaming.Power` that already exists on the plain `^` operator (`(10 m/s)^2` produces the identical spelling on `main`, unrelated to this diff). This is out of scope for P3-023 — the task's contracted behaviors only cover simple base units (`cm`, `km`), which are correctly spelled (`cm^2`, `km^2`) — and no file implementing `CombinePower`/`UnitNaming` was touched by this change. Flagging for awareness only, not as a review finding.

## Summary
The implementation is a faithful, minimal execution of the plan: a pure refactor splits `ReattachAggregateUnit` into a unit-taking primitive plus a `VectorValue`-delegating overload, then `Median`/`Stdev` reuse it directly (same-unit rule) and `Variance` computes the squared unit via `UnitArithmetic.CombinePower` before reattaching. All five task behaviors are covered by unit tests, a golden corpus entry, and a CLI integration test, and every claim in the plan (including the correction from the task YAML's `CombineMultiplicative` hint to the correct `CombinePower`) was independently re-verified against the running binary rather than taken on faith. No regressions, no build warnings, format-clean, coverage well above the 80% floor.
