# Code Review: P3-014

**Task:** Statistics: sum, mean, count, min, max (vector + scalar min/max)
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-014-statistics

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | No FsCheck property tests for statistics functions. CLAUDE.md explicitly requires property tests for "arithmetic identities, NaN propagation, empty-collection handling." Clear identities exist: `sum([x]) == x` for numeric x; `min a b == min b a` (commutativity); `count v == length v` when v has no NaN; `mean ([x]) == x` as float. | Add at least 3 `[Property]` tests in `BuiltinFunctionPropertyTests`: sum single-element identity, min commutativity, count-equals-length when NaN-free. |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | 957–960 | `MinMax_WithNaN_PropagatesNaN` covers `"min 3 NaN"` (NaN in second position) and `"min [1, NaN, 3]"` but never tests NaN in the first position for the two-scalar form (`"min NaN 3"`, `"max NaN 3"`). The implementation is symmetric (`args[0] is NaNValue \|\| args[1] is NaNValue`) but the first-position NaN path is not directly exercised by any test. | Add `[InlineData("min NaN 3", "NaN")]` and `[InlineData("max NaN 3", "NaN")]` to `MinMax_WithNaN_PropagatesNaN`. |
| 3 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 2150–2160 | `Cli_Statistics_PrintsResultExit0` covers only `sum`, `mean`, and `min 3 7` (scalar form). No integration test exercises `count`, `min [...]` (vector form), or `max` via the real binary. The DoD wording ("sum + mean + scalar min + empty-collection error") is met, but count and min/max vector form have no end-to-end binary coverage. | Extend the `[Theory]` with `[InlineData("count [1, NaN, 3]", "2")]` and `[InlineData("min [3, 1, 4, 1, 5]", "1")]`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with correct `ErrorKind` (`EmptyCollection`, `Type`, `Arity`). Error messages include WHERE (col N) and useful hints. `ErrorKind.EmptyCollection` is correctly appended to the enum without disturbing existing ordinals. |
| Input Validation | PASS | Empty vector → EmptyCollection for mean/min/max; zero-length vector → 0 for sum/count; non-vector args rejected with `Type`; NaN in elements propagates correctly; non-numeric elements (`true`, complex) raise `Type` via `ToDecimal`. |
| Naming | PASS | All private helpers use `camelCase` parameters and `PascalCase` method names. XML doc comments present on all new methods (`Sum`, `Mean`, `Count`, `MinMax`, `ContainsNaN`, `RequireVector`). No stuttering. |
| Code Organization | PASS | All new code is in `Calc.Core/Functions/BuiltinFunctions.cs`. Zero I/O dependencies. `RequireVector` / `ContainsNaN` helpers are private and only used within this file. Dependency flow unchanged. |
| Correctness | PASS | Float promotion is correct: `mean` always float-promotes; `sum` preserves natural type (float element → float result, integer-only → integer result). `min`/`max` return the original selected element (type preserved). NaN propagation order (early return before `ToDecimal`) is intentional and documented. The `2.0`-as-integer lexer normalization means `sum [1, 2.0, 3] = 6` (not 6.0), which is correct per the lexer's whole-number collapsing behavior. Dual-arity `min`/`max` dispatch is correct: 1-arg non-vector → Arity (not Type), 2-arg → scalar compare. |
| Test Quality | FAIL | Property tests required by CLAUDE.md are absent (Finding #1). First-position NaN in two-scalar `min`/`max` is untested (Finding #2). Integration test coverage for `count` and vector-form `min`/`max` is absent (Finding #3). |

## Test Coverage
- Coverage: 95.0% (above 80% minimum)
- Missing coverage: FsCheck property tests for statistics functions; first-position NaN for 2-scalar min/max

## Summary
The implementation is functionally correct and well-structured: `ErrorKind.EmptyCollection` is correctly introduced, the dual-arity `min`/`max` dispatch handles all edge cases properly, NaN propagation is consistent with the existing semantics, and all observable outputs match the spec. The gate passes cleanly. The FAIL verdict is driven by three test-quality gaps: the absence of FsCheck property tests (which CLAUDE.md explicitly mandates for arithmetic identities and NaN propagation), an untested first-position NaN path in the two-scalar `min`/`max` form, and thin CLI integration coverage for `count` and the vector form of `min`/`max`.
