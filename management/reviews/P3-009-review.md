# Code Review: P3-009

**Task:** List comprehensions with local scope and filtering
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-009-list-comprehensions

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Code Organization | `src/Calc.Core/Parsing/Parser.cs` | 1012–1015 | `_inComprehensionSource` is saved/restored with a plain assignment pattern in `ParseForClause`, but NOT via `try/finally`. If `ParseExpr(0)` throws, the flag is left as `true`. `ParseUnderscoreLambda` (line 1106–1121) correctly uses `try/finally` for the analogous `_inUnderscoreLambdaBody` flag. While the parser is single-use and a thrown `CalcError` always terminates parsing, the pattern is inconsistent and fragile against future reuse or caught-and-resumed callers. | Wrap the `_inComprehensionSource = true` / `ParseExpr(0)` / `_inComprehensionSource = savedSource` block in a `try/finally`, matching the `ParseUnderscoreLambda` pattern. |
| 2 | Low | Naming | `src/Calc.Core/Ast/Comprehension.cs` | 22 | `ComprehensionClause`'s primary constructor parameters (`Variable`, `Source`) have no `<param>` XML doc comments. The project convention (see `UnitFactor.cs` line 8–10) is to document every public constructor parameter with `<param name="...">`. | Add `<param name="Variable">` and `<param name="Source">` doc comments to `ComprehensionClause`, matching the `UnitFactor` pattern. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with correct `ErrorKind` (`ErrorKind.Type` for non-boolean filter and non-vector source, `ErrorKind.Parse` for malformed syntax, `ErrorKind.ReservedWord` for reserved loop variables). Error messages describe WHERE and WHAT. Hints present on all error paths. |
| Input Validation | PASS | Empty vector source → `[]`. Empty range source → `[]`. Non-vector/non-range source → `ErrorKind.Type`. Non-boolean filter → `ErrorKind.Type`. Null is not applicable (value union types). |
| Naming | FAIL | `ComprehensionClause` lacks `<param>` XML doc comments for its primary constructor parameters (`Variable`, `Source`). All other public types and the new methods have full XML docs. |
| Code Organization | FAIL | `_inComprehensionSource` save/restore in `ParseForClause` is not wrapped in `try/finally`, inconsistent with the identical pattern in `ParseUnderscoreLambda`. Module boundaries respected: all new code lives in `Calc.Core`. Dependency flow is clean. |
| Correctness | PASS | Loop variable scoping is correct — `Environment.Bind` is non-mutating, outer bindings are structurally preserved. Nested clause recursion passes the inner `scope` (not `env`) so inner clauses see outer variables. Filter evaluated only at the innermost clause. All observable outputs verified against spec. |
| Test Quality | PASS | All seven task behaviors covered by unit, integration, and golden tests. Theory tables used for multiple similar cases. Error `Kind` asserted specifically. Integration tests assert stdout, stderr, and exit code. Golden corpus locks spec examples. Hand-written golden test covers the two-output scoping case that `#=>` cannot express. |

## Test Coverage
- Coverage: 95.2% (gate minimum 80%)
- Missing coverage: none identified for P3-009 scope

## Summary

The implementation is functionally correct and spec-compliant. All seven defined behaviors are exercised by unit, integration, and golden tests. The two findings are both Low severity: the `_inComprehensionSource` flag in `ParseForClause` should use `try/finally` for consistency with `ParseUnderscoreLambda`, and `ComprehensionClause` is missing `<param>` doc comments on its two primary constructor parameters per the `UnitFactor` project convention.
