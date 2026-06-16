# Code Review: P1-014

**Task:** Complex number literals, complex arithmetic, and complex promotion
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-014-complex-numbers

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Error Handling | `src/Calc.Core/Lexing/Lexer.cs` | 444 | Bare `catch` swallows all exceptions (including non-`CalcError` programmer bugs). Inside `TryScanComplexSuffix`, the block `try { ScanExponent(...) } catch { backtrack; return null; }` is intended to catch `CalcError` when the imaginary-part exponent is malformed and backtrack cleanly. However, the bare `catch` also silently suppresses `IndexOutOfRangeException`, `NullReferenceException`, and any other exception that might escape `ScanExponent` due to a programming error. CLAUDE.md states "Never swallow an error." | Change `catch` to `catch (CalcError)` so only expected parse errors cause backtracking; all other exceptions propagate normally. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Finding 1: bare `catch` at Lexer.cs:444 swallows all exceptions, not just `CalcError` |
| Input Validation | PASS | All public paths guard nulls via non-nullable types; empty/zero/malformed inputs handled cleanly |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, XML docs on all public symbols |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies; `MathHelpers` correctly extracted as `internal`; module boundaries respected |
| Correctness | PASS | All seven task behaviors verified correct; golden corpus covers all spec §12 examples; 94% line coverage |
| Test Quality | PASS | Property tests (FsCheck) for complex commutativity; golden tests for all spec examples; integration tests verify real binary; all behaviors covered |

## Test Coverage
- Coverage: 94.0% (min 80%)
- Missing coverage areas: none significant; the `_` arm of `ToComplexForEquality` is a defensive fallback for impossible states

## Summary

All four findings from the first review iteration have been resolved: complex `==`/`!=` now uses component equality with correct messaging, FsCheck property tests cover complex arithmetic identities, `SnapToInteger` is correctly extracted into `MathHelpers`, and the `==`/`!=` error paths are tested. The implementation is functionally correct across all seven task behaviors. A single new finding remains: a bare `catch` in `TryScanComplexSuffix` at `Lexer.cs:444` that silently swallows all exceptions rather than the intended `CalcError` only, violating the project's no-swallowed-exceptions rule. This is a one-character fix.
