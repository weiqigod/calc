# Code Review: P2-002

**Task:** Unit arithmetic: dimensional checking for + - * / ^
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-002-unit-arithmetic
**Iteration:** 5 (post-improve × 4)

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness | `src/Calc.Core/Units/UnitArithmetic.cs` | 45, 61 | Double-space in mismatch messages for compound or higher-power dimensions. `DimensionCategory` returns `""` for any dimension that is not a simple single-base unit at exponent +1 (e.g. `m/s`, `m^2`, `m/s^2`). The format strings on lines 45 and 61 then produce `"cannot add  [L/T] and length [L]"` — two spaces between the verb and the bracket summary. Confirmed live: `calc -e "1 m/s + 3 m"` → `cannot add  [L/T] and length [L]` and `calc -e "(5 m^2) + 3 s"` → `cannot add  [L^2] and time [T]`. These are user-visible error messages with a formatting defect. | Change the format strings to trim or conditionally include the category: e.g. use a helper `string Cat(UnitDimension d) { var c = DimensionCategory(d); return c.Length > 0 ? c + " " : ""; }` so the bracket summary immediately follows the verb when no category name applies: `$"cannot {verb} {Cat(l)}{leftSummary} and {Cat(r)}{rightSummary}"`. Both call-sites (line 45 and 61) need the same fix. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | — | No test asserts the message content for a mismatch involving a compound or higher-power dimension (e.g. `m/s + m`, `m^2 + s`). The double-space defect in finding #1 is therefore not caught by the test suite. All existing mismatch message tests only exercise simple single-base units (`m` → `[L]`, `s` → `[T]`), where `DimensionCategory` returns a non-empty string and no double-space occurs. | Add a theory or fact that asserts the mismatch message for a compound-dimension operand does NOT contain a double space and does include the correct bracket summary; e.g. assert `!ex.Message.Contains("  ")` (no double space) for a `m/s + m` case. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.UnitMismatch`, `SourceSpan`, and `Hint` on all mismatch paths. `[L]`/`[T]` dimension summaries present. `InvariantCulture` used for the fractional exponent value (iteration-4 fix confirmed present and tested). No bare exceptions for expected failures. |
| Input Validation | PASS | Null dimensionless fast paths handled correctly. `null / unit` correctly produces `1/m` display name. NaN dominance short-circuits before unit checking. Boolean/string type errors raised correctly before arithmetic reaches the unit path. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. No stuttering. XML doc comments on all public types, methods, and properties. |
| Code Organization | PASS | All new code in `Calc.Core/Units` and `Calc.Core/Evaluation`. No I/O or console dependencies in `Calc.Core`. Module boundary respected. Dependency flow is one-way. |
| Correctness | FAIL | The double-space in mismatch messages for compound/higher-power dimensions is a user-visible formatting defect (finding #1). All arithmetic behaviors from the task YAML produce correct numeric results and unit labels. Division scale fixup is correctly applied. |
| Test Quality | FAIL | The compound-dimension mismatch message format defect is not covered by any test (finding #2). All 8 behaviors from the task YAML are otherwise covered by at least one test. |

## Test Coverage
- Coverage: 94.6% line (passes the 80% gate)
- Total tests: 1368 (911 core, 144 golden, 234 integration, 70 REPL, 9 IO)
- All tests pass
- All 8 task behaviors are covered by at least one test

## Summary

Both findings from iteration 4 (InvariantCulture formatting of the decimal exponent in `CombinePower`, and the companion regression test) are correctly fixed and confirmed. A new formatting defect was identified: `DimensionCategory` returns an empty string for compound or higher-power dimensions (e.g. `m/s`, `m^2`), and the format strings that embed its return value before the bracket summary produce a double space in the user-visible error message. No test exercises the mismatch message content for compound-dimension operands, so this defect was not previously detected. Fix is straightforward — eliminate the space when `DimensionCategory` returns empty — and a companion test should assert the message never contains a consecutive double space.
