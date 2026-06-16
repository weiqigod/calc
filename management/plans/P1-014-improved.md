# Improvement Report: P1-014

**Task:** Complex number literals, complex arithmetic, and complex promotion
**Date:** 2026-06-16
**Review:** management/reviews/P1-014-review.md

## Resolved Findings (Iteration 1 — prior review cycle)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `==`/`!=` on `ComplexValue` fell through to `ToComparable`, raising a misleading "complex numbers have no ordering" error when ordering and equality are distinct concepts | Implemented complex equality: added a `ComplexValue` arm in `EvaluateRelational` (before the `ToComparable` call for `Eq`/`Ne`) that promotes both operands to `ComplexValue` and compares real and imaginary parts component-wise. Added `ToComplexForEquality` helper. | ✓ tests pass |
| 2 | Medium | No FsCheck property tests for complex arithmetic identities (CLAUDE.md mandates property tests for arithmetic identities) | Added `ComplexArithmeticIdentityTests.cs` with `[Property]` tests for commutativity of `+` and `*` on `ComplexValue` | ✓ tests pass |
| 3 | Low | `SnapToInteger` duplicated between `Evaluator` and `BuiltinFunctions` | Extracted to `internal static class MathHelpers` in `Calc.Core.Evaluation`. Both classes now delegate to `MathHelpers.SnapToInteger`. | ✓ tests pass |
| 4 | Low | No test for the `==`/`!=` error path on complex (and no test for success cases) | Added five tests in `EvaluatorTests.cs` covering complex equality/inequality happy paths and the ordering-error sad path | ✓ tests pass |

## Resolved Findings (Iteration 2 — current review cycle)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | Bare `catch` in `TryScanComplexSuffix` (`Lexer.cs:444`) swallows all exceptions, including programmer-bug exceptions (`IndexOutOfRangeException`, `NullReferenceException`, etc.), violating CLAUDE.md "Never swallow an error" rule | Changed `catch` to `catch (CalcError)` so only expected parse errors trigger backtracking; all other exceptions propagate normally. Added `Tokenize_ComplexSuffix_MalformedImaginaryExponent_Backtracks` test to verify backtracking still works correctly (malformed imaginary exponent `3+4ei` produces a `CalcError` after backtracking, not a complex token). | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (839 total: 556 Core, 108 Golden, 163 Integration, 12 Repl) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.3% (min 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `343ce6d` | fix(evaluator): implement complex == / != using component equality | iter1 #1, #4 |
| `addecfb` | refactor(core): extract SnapToInteger into shared MathHelpers | iter1 #3 |
| `c81eb3c` | test(core): add FsCheck property tests for complex arithmetic identities | iter1 #2 |
| `5901dd8` | fix(lexer): narrow bare catch to catch (CalcError) in TryScanComplexSuffix | iter2 #1 |

## Summary
5/5 total findings resolved across 2 review iterations. 0 deferred.
