# Code Review: P1-010

**Task:** Trig + inverse trig, exp/log/ln/log10, round(x[,n])
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-010-trig-exp-log-round

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | Medium | Spec Compliance | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 165, 172 | `tan (pi / 4)` outputs `"1"` (IntegerValue) but spec §8 prescribes `"1.0"` (float). The `FromRoot`/`FromDouble` re-tightening converts `(decimal)Math.Tan(...)` = `1m` to `IntegerValue(1)`. The spec comment shows `1.0` alongside `0.5` for sin/cos, clearly intending trig results to print as floats. While the plan (Decision #3) rationalises this, the spec is authoritative per CLAUDE.md. The same issue applies to `sin 0` → `"0"` and `cos 0` → `"1"` (not tested, but the formatting is wrong for any trig result that happens to be an integer via double round-trip). | Use `new ScalarValue(asDecimal, IsFloat: true)` instead of `FromRoot`/`FromDouble` for all transcendental functions (trig, exp, ln, log). Reserve integer re-tightening only for cases where the result is mathematically exact (e.g. `log 1000 = 3` is exact; trig results are never exact integers). Alternatively: in `FromDouble`/`FromRoot`, do not re-tighten unless the result is within an epsilon of an integer AND the computation is known to be exact (not applicable to trig). |
| 2 | Medium | Error Handling | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 233–235 | The `Log10` private method is shared by both `"log"` and `"log10"` table entries. Its domain-error message is hardcoded to `"log is defined only for positive arguments"`. When a user calls `log10 -1`, the error reads `Error[domain] at col 1: log is defined only for positive arguments` — the word `"log10"` never appears, producing a confusing message. Verified: `dotnet run -e "log10 -1"` shows `"log is defined only for positive arguments"`. | Pass a `name` parameter to `Log10` (or create a wrapper), and use it in the error message: `$"{name} is defined only for positive arguments"`. The table entries would be `["log"] = Unary("log", arg => Log10(arg, span, "log"))` and `["log10"] = Unary("log10", arg => Log10(arg, span, "log10"))`, or split into two separate methods sharing a helper. |
| 3 | Medium | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | 179–190 | No test covers `log10` domain violations. The `Run_DomainViolation_RaisesDomain` theory tests `log -1`, `log 0`, `ln 0`, `ln -2`, `asin 2`, `acos -3` — but omits `log10 -1` and `log10 0`. Given that `log10` shares the `Log10` implementation with `log`, a test confirming `log10`'s domain guard exists is needed and would also expose Finding #2 (the wrong error message). | Add `[InlineData("log10 -1")]` and `[InlineData("log10 0")]` to the `Run_DomainViolation_RaisesDomain` theory. |
| 4 | Low | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | 193–197 | No test for invalid `round` places argument (negative, non-integer, or > 28). The guard at line 270–274 of `BuiltinFunctions.cs` raises `ErrorKind.Domain` for these, but there is no unit test covering this path. | Add a `[Theory]` with `[InlineData("round 3.14 -1")]`, `[InlineData("round 3.14 1.5")]`, and `[InlineData("round 3.14 29")]` asserting `ErrorKind.Domain`. |
| 5 | Low | Correctness | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 259–278 | `round(x, 0)` returns `ScalarValue(3m, IsFloat: true)` → `"3.0"`, while `round(x)` returns `IntegerValue(3)` → `"3"`. The two forms produce different formatted output for the same mathematical operation, with no spec guidance justifying the difference. The `Round_ZeroPlaces_EqualsSingleArg` property test passes only because it compares `decimal.Parse` (numeric equality), not string output. | When the 2-arg `round` result is a whole number (i.e. `places == 0` and the value truncates to an integer in long range), return an `IntegerValue` rather than `ScalarValue(IsFloat: true)`. This aligns with the 1-arg form's behaviour and avoids the `"3.0"` vs `"3"` inconsistency. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Log10 domain error message is wrong when called as `log10` (Finding #2). All other error paths (asin/acos domain, ln domain, round arity, sqrt domain) use proper `CalcError` with `ErrorKind` and `SourceSpan`. |
| Input Validation | PASS | Null inputs are impossible (non-nullable types). Empty/zero/negative handled: domain guards fire before the `double` call, so no NaN escapes. Non-numeric values raise `ErrorKind.Type` via `DomainOrType`. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` fields. No stuttering. XML doc comments on all public members. |
| Code Organization | PASS | All changes in `Calc.Core` with no I/O, console, or filesystem dependencies. Dependency flow maintained. `Round` and `ArityError` are clean and single-responsibility. |
| Correctness | FAIL | `tan(pi/4)` outputs `"1"` (integer) instead of `"1.0"` (float) per spec §8 (Finding #1). `round(x, 0)` outputs `"3.0"` while `round(x)` outputs `"3"` for the same numeric result (Finding #5). |
| Test Quality | FAIL | Missing `log10` domain tests (Finding #3); missing invalid-places tests for `round` (Finding #4). The property test `Round_ZeroPlaces_EqualsSingleArg` is misleading — it asserts numeric equality but not output equivalence. |

## Test Coverage
- Coverage: 95.9% (passes ≥ 80% gate)
- Missing coverage: `log10` domain guard path; `round` invalid-places guard path; formatting of trig results that happen to be integer-valued

## Summary

The core architecture change (variadic dispatch registry, Evaluator simplification) is clean and well-structured. The math implementations are correct for the happy path, all task YAML behaviors have integration tests, and the ci-local gate passes at 95.9% coverage. However, three genuine issues require fixing: the spec-prescribed output of `tan(pi/4)` is `"1.0"` (float) but the implementation emits `"1"` (integer) due to over-aggressive `FromRoot` re-tightening; the `Log10` error message embeds the wrong function name when called via `log10`; and test coverage gaps exist for `log10` domain violations and `round` invalid-places input.
