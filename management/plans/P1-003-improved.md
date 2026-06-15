# Improvement Report: P1-003

**Task:** Statement separators (semicolons + newlines); last statement is the result
**Date:** 2026-06-15
**Review:** management/reviews/P1-003-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `Program : Expr` creates an incomplete switch: CLAUDE.md requires every `Expr` variant to be handled in `Evaluate(Expr)`, but `Program` fell to the wildcard arm. | Added an explicit `Ast.Program` arm to `Evaluate(Expr)` that throws `InvalidOperationException` with a clear message ("Program node must be evaluated via EvaluateProgram, not Evaluate"), satisfying the "every variant handled" standard while preserving the correct routing through `EvaluateProgram`. | ✓ tests pass |
| 2 | Low | `TokenKind` XML doc comment was stale — listed "integer literals, six arithmetic operators, grouping parentheses, and end-of-input marker" but omitted the two new members `Semicolon` and `Newline`. | Updated the summary to describe statement separators (`;` and newline) and `#` comment stripping at a level that won't go stale again. | ✓ tests pass |
| 3 | Low | Behavior 4 from the task YAML (`;;2+2;;` with redundant separators prints `4`) was covered only at unit/interpreter level but had no integration test against the real binary. | Added `Cli_RedundantSeparators_PrintsSingleResult` integration test to `CliTests.cs`. Total integration tests: 25 (was 24). | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (163 total: 115 core, 23 golden, 25 integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 93.96% line rate (86.06% branch rate) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| b3f9294 | fix(lexing): update stale TokenKind XML doc comment | #2 |
| 415a3c9 | fix(evaluation): add explicit Program arm to Evaluate(Expr) switch | #1 |
| 825471c | test(integration): add redundant-separator integration test | #3 |

## Summary
3/3 findings resolved. 0 deferred.
