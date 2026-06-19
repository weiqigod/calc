# Code Review: P5-007

**Task:** --complex on|off and --strict mode: domain errors, dimensionless trig, comparison strictness, underflow warning
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-007-complex-strict-modes

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | 2244–2247 | `(-1) ^ 0.5` with `--complex off` or `--strict` still returns `0+1i` instead of raising `Error[domain]`. The `Power` private static method calls `ComplexPow(baseDec, expDec)` unconditionally when the base is negative and the exponent is fractional. The `_complex` and `_strict` instance fields are not reachable from this static helper. The comment at line 2232 acknowledges the gap: "the --complex off strict-error path is a P5 concern" — but the fix was never implemented. Spec §1500 explicitly requires `(-1) ^ 0.5` to be `Error[domain]` in strict mode or `--complex off`, and the `--help` text says "no implicit complex promotion" which covers this case. Verified empirically: `dotnet run -- --complex off -e "(-1) ^ 0.5"` prints `0+1i` and exits 0. | Make `Power` instance-aware (non-static, or accept `bool complex, bool strict` parameters as `Sqrt` does). When `baseDec < 0` and exponent is fractional, check `(!complex \|\| strict)` and throw `CalcError(ErrorKind.Domain, ..., "a negative base with a fractional exponent requires complex mode", hint: "enable complex mode (--complex on) or omit --strict")`. Add unit tests and at least one integration test (`--complex off -e "(-1) ^ 0.5"` exits 3). |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with correct `ErrorKind` values, spans, and hints throughout (sqrt domain, trig/log UnitMismatch, comparison UnitMismatch). No bare exceptions for expected failures. |
| Input Validation | PASS | Null prevented by type system. Empty/blank handled by Session. All task-specified inputs (`sqrt(-1)`, `sin(5 m)`, `5 m < 3 s`, underflow) handled correctly. The power operator gap (Finding #1) is a correctness issue, not an input-validation issue. |
| Naming | PASS | `_complex`, `_strict`, `WithComplexStrict`, `WarnIfUnderflow`, `IsPureAngle`, `RequireAngleOrDimensionless`, `RequireDimensionless`, `IsZeroMagnitude` follow conventions. XML docs on all public members. `SetStrict` is correctly `public` and documented. |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies. Underflow warning flows through `_warnings` builder; stderr writing stays in `Program.cs`. Dependency flow Cli→Repl→IO→Core respected. `readonly` fields and `With*` copy constructors maintain immutability. |
| Correctness | FAIL | The `Power` operator's complex-promotion gate is absent (Finding #1). All other correctness checks pass: `sqrt` gating correct, trig/log strict unit checks correct (`atan2` fix from iteration 1 verified), underflow detection correctly guards Mul/Div/Pow with both-nonzero filter, comparison UnitMismatch comment/behavior correct. |
| Test Quality | PASS | After iteration-1 fixes: `atan2` strict tests added (5 cases covering both-arg validation, allowed dimensionless/angle, non-strict regression); Div/Pow underflow warning tests added; `CommandNames_ContainsAllDispatchedCommands` updated to include `:complex`/`:strict`. Integration tests cover all 5 CLI scenarios (complex-off sqrt, strict sqrt, default sqrt, strict unit comparison, strict underflow). Golden tests cover complex-off/strict/both/complex-input-allowed cases for `sqrt`. |

## Test Coverage
- Coverage: 94.4% (well above 80% minimum)
- Missing coverage: The `Power` negative-base fractional-exponent complex-promotion gate (the path at Evaluator.cs:2247) is not gated under `--complex off`/`--strict`, so the gate code doesn't exist yet — no test can cover what isn't there.

## Iteration 1 Findings — All Resolved
All four findings from the first review pass:
1. `atan2` now accepts `strict` parameter and calls `RequireAngleOrDimensionless` on both args — verified at BuiltinFunctions.cs:822, dispatch at line 413.
2. `Info["sqrt"]` description updated to reflect strict/complex-off behaviour — verified at line 138.
3. Div and Pow underflow warning tests added (`Divide_StrictUnderflowToZero_EmitsWarning`, `Power_StrictUnderflowToZero_EmitsWarning`) — verified in EvaluatorTests.cs lines 2506–2542.
4. `CommandNames_ContainsAllDispatchedCommands` now includes `:complex` and `:strict` — verified at ReplCommandsTests.cs line 340.

## Summary

The implementation is thorough and the four iteration-1 findings are correctly resolved. One correctness gap remains: the `Power` operator's negative-base fractional-exponent path (`(-1) ^ 0.5`) still promotes to complex regardless of `--complex off` or `--strict`. The spec explicitly requires this to raise `Error[domain]` in those modes (§1500), and the code comment at Evaluator.cs:2232 acknowledges the gap was deferred. This is a High-severity finding because it produces a wrong answer (silent complex promotion) when the user explicitly requested domain-error behaviour via a CLI flag.
