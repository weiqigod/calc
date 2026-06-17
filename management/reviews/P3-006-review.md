# Code Review: P3-006

**Task:** Linear algebra: det, inv, dot, cross, norm, solve
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-006-linear-algebra

## Verdict: PASS

No findings. Code meets all standards.

---

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|

*No findings.*

---

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures raise `CalcError` with `ErrorKind`, `SourceSpan`, and `Hint`. `SingularMatrix` error carries informative message with function name ("cannot invert" vs "cannot solve"). `DimensionMismatch` fires early for wrong shapes. `Type` for non-matrix/non-vector inputs. No bare exceptions for expected failures. |
| Input Validation | PASS | Non-matrix to `det`/`inv`/`solve` → `Type`. Non-vector to `norm`/`dot`/`cross` → `Type`. Non-square matrix → `DimensionMismatch`. Unequal dot lengths → `DimensionMismatch`. Non-3 cross → `DimensionMismatch`. b-length mismatch in solve → `DimensionMismatch`. Empty vector `norm []` → 0 (mathematically correct). `[]` to `det` → `Type` ([] is a vector, caught before shape check). |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals. Private helpers appropriately named. `SingularPivotTolerance` and `EliminationResultDecimalPlaces` as named constants. XML doc comments on the 6 implementation functions and the 2 shape-coercion helpers. New public surface `ErrorKind.SingularMatrix` has XML doc. |
| Code Organization | PASS | All new code in `Calc.Core.Functions.BuiltinFunctions` as `private static` members. Zero I/O / console / filesystem dependencies introduced. One-way dependency flow preserved. No new files or public types. |
| Correctness | PASS | Gaussian elimination with partial pivoting is algorithmically correct. Forward elimination for `det` (product of pivots × swap sign), Gauss-Jordan for `inv` ([A\|I] → [I\|A⁻¹]), forward elimination + back-substitution for `solve`. Cross-product formula verified (all three components). `RoundEliminationResult` (14 decimal places) correctly handles decimal accumulation noise in matrix and vector output. `ScalarValue(value, IsFloat: true)` correctly forces `.0` suffix for `det`/`norm`. `FromDecimal` per-element re-tighten correctly renders `[-2, 1; 1.5, -0.5]` and `[5, -6]`. `FormatFloat(0m)` returns `"0"` (established behavior), so `norm [0,0]` and `det [singular]` both print `"0"` — tests reflect this correctly. Singular detection via `SingularPivotTolerance = 1e-12m` catches exact-zero pivots and near-singular float inputs. Parser deviation from plan (adding `HeadIsBuiltin` for bracket-as-argument in multi-arg calls) is well-reasoned and correctly implemented. |
| Test Quality | PASS | Happy-path `[Theory]` tables for all 6 functions. Sad-path coverage: `SingularMatrix` (inv + solve), `DimensionMismatch` (7 cases), `Type` (5 cases). `ErrorFormatterTests` asserts `singular-matrix` kebab-case. Integration tests exercise the real binary for 6 expressions plus singular-matrix exit-3 and dimension-mismatch exit-3. Golden file adds 6 spec-locked examples. All 9 task-YAML behaviors have at least one test. FsCheck property tests (commutativity of dot, identity-matrix solve, 2×2 det formula) were deferred per plan guidance ("best-effort, skip brittle ones") — not a DoD requirement. |

---

## Test Coverage

- **Coverage:** 95.2% (min 80%) — PASS
- **Missing coverage:** No meaningful gaps in the new code. `RoundEliminationResult` is exercised by all matrix/vector result paths. Both `SingularMatrix` and `DimensionMismatch` branches are exercised. FsCheck property tests for linear-algebra invariants are absent (deferred by plan, no DoD requirement).

---

## Algorithm Correctness Spot-Checks

1. **`det [1,2; 3,4]`** → forward elimination: pivot=1, factor=3, row2 becomes [0,4-3*2]=[0,-2]; det = 1 × (-2) = -2. Correct.
2. **`inv [1,2; 3,4]`** → Gauss-Jordan yields `[-2, 1; 1.5, -0.5]`. Verified against analytic formula `(1/det)*[d,-b;-c,a]`. Correct.
3. **`solve [2,1; 5,3] [4,7]`** → solution `[5,-6]`; back-check `A*x = [2*5+1*(-6), 5*5+3*(-6)] = [4, 7]`. Correct.
4. **`cross [1,2,3] [4,5,6]`** → `[2*6-3*5, 3*4-1*6, 1*5-2*4] = [-3, 6, -3]`. Correct.
5. **`norm [3,4]`** → `sqrt(9+16) = sqrt(25) = 5.0`. Correct.
6. **`dot [1,2,3] [4,5,6]`** → `4+10+18 = 32`. Correct.

`FindPivot(aug, n, col)` is called correctly for the augmented matrix: `n` is the number of rows (not columns), so the row scan stays in-bounds.

`DeterminantByElimination` multiplies `det *= a[col, col]` before zeroing the column below — `a[col, col]` is not modified by the elimination loop (only rows `r > col` are touched). This is correct.

---

## Summary

P3-006 delivers all six linear-algebra builtins (`det`, `inv`, `dot`, `cross`, `norm`, `solve`) with correct O(n³) decimal Gaussian elimination, proper singular/dimension error handling, and a complete test suite covering all 9 task-YAML behaviors. The parser fix (`HeadIsBuiltin`) correctly enables multi-argument bracket expressions like `dot [v1] [v2]`. The `RoundEliminationResult` rounding at 14 decimal places is a sound fix for decimal accumulation noise. All DoD items are satisfied. Coverage is 95.2%.
