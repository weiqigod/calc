# Code Review: P1-009 (Iteration 2)

**Task:** Constants (pi/tau/e/phi) + function application with core unary math builtins
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-009-constants-and-builtin-functions

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Error Handling | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 60 | `Math.Abs(long.MinValue)` in the `IntegerValue` branch throws an unhandled `OverflowException` (no positive two's-complement counterpart). A user can trigger this via `let x = -9223372036854775807; let y = x - 1; abs y` — confirmed to print `Error[runtime] Negating the minimum value of a twos complement number is invalid.` (exit 3) instead of a proper `CalcError`. The project standard requires all user-reachable failures to be `CalcError` with an `ErrorKind`. | Wrap `Math.Abs(i.Value)` in a `checked` try/catch and rethrow as `CalcError(ErrorKind.Overflow, span, "abs of the minimum integer has no representable result")`. Pattern matches the `floor`/`ceil` overflow guards already present in this file. |
| 2 | Medium | Dead Code | `src/Calc.Core/Parsing/BindingPower.cs` | 45 | `BindingPower.Application = 30` is defined but never referenced in `Parser.cs`. The argument-parsing loop calls `ParsePrefix()` directly, not `ParseExpr(BindingPower.Application)`. The XML doc claims the constant is "used as the recursion floor for each argument in the prefix-tail loop" — this is incorrect; the constant is completely unused. The mismatch between documentation and reality is misleading for future maintainers. | Either reference the constant (replace `ParsePrefix()` in `ParseApplication`'s loop with `ParseExpr(BindingPower.Application)` — semantically the same since `ParsePrefix` already parses a single atom, but the floor then makes the precedence intent explicit) or remove the constant and update the docstring. |
| 3 | Low | Test Coverage | `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | 9–16 | `ErrorKind.Overflow` was added to the enum in this task but has no `[InlineData]` row in the `KindToken_MapsToKebab` theory. The formatter produces `"overflow"` generically, but there is no locked test that prevents a future name change from silently changing the rendered form. | Add `[InlineData(ErrorKind.Overflow, "overflow")]` to the `KindToken_MapsToKebab` theory in `ErrorFormatterTests.cs`. |
| 4 | Low | Test Coverage | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | No test for `cbrt` of a non-perfect cube (e.g. `cbrt 2 → 1.25992104989`) asserting it returns a float `ScalarValue`. The analogous `Apply_SqrtNonPerfectSquare_ReturnsFloatScalar` exists for `sqrt`. Minor coverage asymmetry. | Add `Apply_CbrtNonPerfectCube_ReturnsFloatScalar` mirroring the sqrt test. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | `abs(long.MinValue)` escapes as unhandled `OverflowException` → `Error[runtime]`. All other error paths (`sqrt -1` domain, `floor`/`ceil` overflow, type errors, undefined names) correctly wrapped in `CalcError`. |
| Input Validation | PASS | Boolean inputs, non-numeric values, domain conditions, and undefined names all produce `CalcError` with correct `ErrorKind` and `SourceSpan`. Parser correctly handles `abs -42` vs `pi - 1` distinction. |
| Naming | PASS | All public symbols follow .NET PascalCase/camelCase; no stuttering; XML doc comments on all public types and members. |
| Code Organization | PASS | `Calc.Core` boundary maintained (zero I/O dependencies). `StringDistance` correctly extracted to `Calc.Core/Errors/` and shared between `Environment` and `Evaluator`. Dependency flow respected. |
| Correctness | FAIL | `abs(long.MinValue)` overflow not handled (Finding #1). `BindingPower.Application` dead code with incorrect doc (Finding #2). All observable behaviors from task YAML produce correct output in CLI and tests. |
| Test Quality | FAIL | `ErrorKind.Overflow` missing from formatter theory (Finding #3). `cbrt` non-perfect-cube float path untested (Finding #4). |

## Test Coverage
- Coverage: 95.7% (above 80% threshold — passes)
- Missing coverage: `abs(long.MinValue)` overflow path in `BuiltinFunctions.Abs` (produces wrong error class); `ErrorKind.Overflow` formatter token not locked.

## Summary

The iteration-1 critical findings (parser `pi - 1` subtraction bug, `let f = 5; f 3` type-vs-undefined confusion, `floor`/`ceil` overflow, Levenshtein duplication) are all resolved cleanly. What remains are three lower-severity gaps: `abs(long.MinValue)` still emits `Error[runtime]` via uncaught `OverflowException` rather than a proper `CalcError`; `BindingPower.Application` is dead code whose doc comment is factually wrong; and two minor test coverage omissions (formatter `Overflow` row, `cbrt` float path). The architecture, test coverage at 95.7%, and observable behaviors are all in good shape.
