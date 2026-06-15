# Code Review: P1-009 (Iteration 3)

**Task:** Constants (pi/tau/e/phi) + function application with core unary math builtins
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-009-constants-and-builtin-functions

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-reachable failures raise `CalcError` with correct `ErrorKind` and `SourceSpan`. `sqrt -1` → `Domain`; undefined name → `Undefined`; type mismatch → `Type`; `floor`/`ceil` out of `long` range → `Overflow`; `abs(long.MinValue)` → `Overflow` (fixed in iteration 2, verified working). `InvalidOperationException` used only for true programmer-bug impossible states. |
| Input Validation | PASS | Boolean inputs, non-numeric values, domain conditions, and undefined names all produce `CalcError`. Parser correctly distinguishes `abs -42` (application) from `pi - 1` (subtraction) and `x - y` (subtraction). `3.` raises `Error[parse]` at the dot. |
| Naming | PASS | All public symbols follow .NET PascalCase/camelCase. No stuttering. XML doc comments on all public types and members. |
| Code Organization | PASS | `Calc.Core` boundary maintained — zero I/O dependencies across all new code. `StringDistance` shared between `Environment` and `Evaluator`. Dependency flow respected. `BuiltinFunctions.Names`/`Constants.Names` exposed as `IEnumerable<string>` (`internal`-facing data). |
| Correctness | PASS | All observable behaviors from task YAML produce correct output. `BindingPower.Application = 30` is now referenced in `ParseApplication` (`ParseExpr(BindingPower.Application)`) with accurate XML doc. `decimal` used for all values. `switch` over `CalcValue` in `Abs`/`ToDecimal`/`DomainOrType` covers all handled variants. |
| Test Quality | PASS | `ErrorKind.Overflow` added to `KindToken_MapsToKebab` theory. `Apply_CbrtNonPerfectCube_ReturnsFloatScalar` added. Property tests cover `abs` idempotence, `sign * abs = x`, and `floor` bounds. Integration tests cover all task-YAML behaviors end-to-end including regression guards (`pi - 1` subtraction, `x - 3` subtraction, `let f = 5; f 3` type error). |

## Iteration 2 Findings — All Resolved

| # | Finding | Resolution |
|---|---------|-----------|
| 1 | `abs(long.MinValue)` escaped as unhandled `OverflowException` | `AbsInteger` helper wraps in `checked` try/catch → `CalcError(ErrorKind.Overflow, …)`. Confirmed via CLI: `let x = -9223372036854775807; let y = x - 1; abs y` → `Error[overflow]`. |
| 2 | `BindingPower.Application` was dead code with incorrect doc | Now referenced at Parser.cs line 129 (`ParseExpr(BindingPower.Application)`); XML doc updated to accurately describe its role. |
| 3 | `ErrorKind.Overflow` missing from formatter theory | `[InlineData(ErrorKind.Overflow, "overflow")]` added to `KindToken_MapsToKebab`. |
| 4 | `cbrt` non-perfect-cube float path untested | `Apply_CbrtNonPerfectCube_ReturnsFloatScalar` added, asserting `cbrt 2 → 1.25992104989` as float `ScalarValue`. |

## Test Coverage
- Coverage: 95.8% (above 80% threshold)
- All task YAML behaviors have corresponding unit tests, evaluator tests, and integration tests.
- Golden corpus: 15 new examples covering all constants and builtins; TSV regenerated.

## Summary

All four iteration-2 findings are resolved cleanly and verified against the running binary. The code is architecturally sound, maintains the `Calc.Core` zero-I/O boundary, uses `decimal` for all value arithmetic, raises `CalcError` for all user-reachable failures, and achieves 95.8% coverage with property, golden, and integration tests. No new issues found.
