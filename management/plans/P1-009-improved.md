# Improvement Report: P1-009 (Iteration 2)

**Task:** Constants (pi/tau/e/phi) + function application with core unary math builtins
**Date:** 2026-06-15
**Review:** management/reviews/P1-009-review.md

## Resolved Findings (Iteration 1 — from prior improved.md)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `CanStartArgument` included `TokenKind.Minus` causing `pi - 1` to mis-parse as application | Made `CanStartArgument` callee-aware; `Minus` only permitted when callee is a known builtin | ✓ |
| 2 | Critical | No test covering `identifier - expr` | Added 5 regression tests | ✓ |
| 3 | High | `let f = 5; f 3` gave `Error[undefined: 'f']` (incoherent) | `EvaluateApplication` now checks binding/constant before falling through to undefined | ✓ |
| 4 | High | `floor`/`ceil` `(long)` cast could throw unhandled `OverflowException` | Wrapped in `checked` try/catch, rethrows as `CalcError(ErrorKind.Overflow)` | ✓ |
| 5 | Medium | Levenshtein duplicated in `Evaluator` and `Environment` | Extracted to `StringDistance` utility | ✓ |
| 6 | Low | No FsCheck property tests for builtin math identities | Added `BuiltinFunctionPropertyTests` class with 4 `[Property]` tests | ✓ |

## Resolved Findings (Iteration 2 — this report)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `abs(long.MinValue)` threw unhandled `OverflowException` instead of `CalcError(Overflow)` | Added `AbsInteger` helper with `checked` try/catch, rethrows as `CalcError(ErrorKind.Overflow)`. Added `Apply_Abs_OnLongMinValue_ThrowsOverflow` test (TDD: RED → GREEN). | ✓ tests pass |
| 2 | Medium | `BindingPower.Application = 30` defined but never referenced; XML doc was factually incorrect | Changed `ParseApplication`'s argument loop to `ParseExpr(BindingPower.Application)` (semantically equivalent since 30 > all current infix L values). Updated XML doc to accurately describe the constant's role. | ✓ tests pass |
| 3 | Low | `ErrorKind.Overflow` missing from `KindToken_MapsToKebab` formatter theory | Added `[InlineData(ErrorKind.Overflow, "overflow")]` row to lock the rendered form. | ✓ tests pass |
| 4 | Low | No test for `cbrt` of non-perfect cube returning float `ScalarValue` (asymmetry with `sqrt` test) | Added `Apply_CbrtNonPerfectCube_ReturnsFloatScalar` asserting `cbrt(2) ≈ 1.25992104989` returns float `ScalarValue`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (251 Core + 50 Golden + 64 Integration = 365 total) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | ≥95.7% (prior review; new tests add coverage paths) |

## Fix Commits (Iteration 2)

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| d542363 | fix(functions): wrap abs(long.MinValue) overflow as CalcError(Overflow) | #1 |
| 1bd91c8 | fix(parser): reference BindingPower.Application in ParseApplication loop | #2 |
| 2eae91f | test(core): lock Overflow formatter token; add cbrt float-scalar test | #3, #4 |

## Summary

4/4 iteration-2 findings resolved. 0 deferred.
