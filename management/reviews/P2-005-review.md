# Code Review: P2-005

**Task:** Mixed-unit arithmetic (auto-convert to left-hand unit) and unit comparisons
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-005-mixed-unit-arithmetic-and-comparisons

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.UnitMismatch`, `SourceSpan`, and hint on all unit-mismatch paths. `InvalidOperationException` reserved correctly for impossible-state programmer bugs in `switch` default arms. |
| Input Validation | PASS | Dimensionless vs. unit-bearing, incompatible dimensions, NaN (guarded before unit logic), boolean/complex/string type errors — all paths validated and tested. |
| Naming | PASS | `ReconcileForComparison`, `ToComparable`, `UnitNaming.CategoryName` — all follow .NET conventions. Full XML doc on all public members. Private helpers use `_camelCase` for fields and `camelCase` for locals/params. |
| Code Organization | PASS | All changes live in `Calc.Core` (Evaluation + Units). No I/O or console dependencies introduced. Dependency flow preserved. |
| Correctness | PASS | NaN guard runs before unit logic (correct ordering). Scaling formula `b * (r.Scale / l.Scale)` correctly converts the right magnitude into the left's unit scale. Exact decimal arithmetic avoids float rounding for the equal-after-scale case (`1 m <= 100 cm`). All five observable outputs verified against the real binary. |
| Test Quality | PASS | `[Theory]` tables for unit comparison happy path (7 cases) and mismatch cases (4 cases). Golden tests lock 5 exact evaluator outputs (all required by DoD). Integration tests cover mixed-unit add/subtract, conversion chain, comparison, mismatch-to-stderr/exit-3 paths. All 6 task behaviors have at least one test. |

## Test Coverage
- Coverage: 94.2% (gate minimum: 80%)
- Missing coverage: None in changed files.

## Behavior Traceability

| # | Behavior | Tests |
|---|----------|-------|
| 1 | `10 m + 4 ft` → `11.2192 m` (LHS unit wins) | Golden `examples.md:292`, `Cli_MixedUnitArithmetic` |
| 2 | `4 ft + 10 m` → `36.8083989501 ft` (LHS unit wins, non-SI) | Golden `examples.md:293`, `Cli_MixedUnitArithmetic` |
| 3 | `(4 ft + 10 m) => inch` → `441.700787402 inch` | Golden `examples.md:294`, `Cli_MixedUnitArithmetic` |
| 4 | `25 m - 4 ft` keeps meters | Golden `examples.md:295`, `Cli_MixedUnitArithmetic` |
| 5 | `30 cm < 0.5 m` → `true` | `Eval_UnitComparison_AutoConverts`, Golden `examples.md:296`, `Cli_UnitComparison` |
| 6 | `5 m < 3 s` → `Error[unit-mismatch]` | `Eval_IncompatibleComparison_RaisesUnitMismatch`, `Cli_IncompatibleComparison_WritesStderrExit3` |

**Note on task-YAML observable vs. actual output:** The observable section of the task YAML cites spec-illustrative rounded values (`36.8110 ft`, `441.732 inch`). The decimal engine produces exact values (`36.8083989501 ft`, `441.700787402 inch`). This is a known, documented discrepancy (plan Risk 1 + CHANGELOG note) — the spec uses single-`#` comments that are not scanned by `gen-golden.py`, so the golden corpus correctly locks the exact evaluator output, consistent with the P2-004 precedent.

## Summary

The implementation is correct, well-tested, and fully spec-compliant. The core logic (`ReconcileForComparison`) correctly converts the right operand into the left's scale before ordering comparison and raises `ErrorKind.UnitMismatch` on incompatible dimensions or mixed unit/dimensionless operands. Registry seeding for `cm` and `inch` is minimal, accurate (0.01 m and 0.0254 m exactly), and fully covered by tests. All 6 task behaviors are exercised at the unit, golden, and integration test layers. CI gate passes at 94.2% coverage with 0 warnings.
