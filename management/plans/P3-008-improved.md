# Improvement Report: P3-008

**Task:** Arrow lambdas and underscore shorthand (parse + arity, inline-only)
**Date:** 2026-06-17
**Review:** management/reviews/P3-008-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | `CanStartArgument` missing `TokenKind.Underscore` — `(abs _)` produced spurious parse error inside underscore-lambda body | Added `TokenKind.Underscore => _inUnderscoreLambdaBody` arm to `CanStartArgument` switch in `Parser.cs`. Added TDD test `Parse_UnderscoreLambda_FunctionApplicationBody_DesugarsToSingleParam` confirming `(abs _)` parses as `ArrowLambda(["_"], App(abs, Identifier("_")))`. | ✓ tests pass |
| 2 | Low | Missing test for `(x ->)` (arrow lambda with empty body) producing parse error | Added `Parse_ArrowLambda_EmptyBody_IsParseError` to `ParserTests.cs` asserting `ErrorKind.Parse` for `(x ->)`. | ✓ tests pass |
| 3 | Low | Missing test for reserved-word rejection in arrow lambda parameter position | Added `Parse_ArrowLambda_ReservedWordParam_ThrowsReservedWord` to `ParserTests.cs` asserting `ErrorKind.ReservedWord` for `(ans -> x)`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2036 total: 1437 Core + 309 Integration + 208 Golden + 73 Repl + 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.6% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 1c69338 | fix(parsing): add Underscore to CanStartArgument inside lambda body | #1, #2, #3 |

## Summary

3/3 findings resolved. 0 deferred.

**Finding #1 (High):** The production fix was a single arm addition to `CanStartArgument` in `Parser.cs`. Added `TokenKind.Underscore => _inUnderscoreLambdaBody` so that a bare `_` is a valid argument starter inside an underscore-lambda body (enabling `(abs _)`, `(sqrt _)`, and similar function application patterns), but remains a parse error outside the body — preserving the existing `Parse_BareUnderscore_OutsideLambda_IsParseError` test. Applied TDD: wrote the failing test first (confirmed RED), then applied the fix (confirmed GREEN).

**Findings #2 and #3 (Low):** Pure test additions. Both behaviors already worked correctly at runtime; the tests lock the behaviors as regression guards.
