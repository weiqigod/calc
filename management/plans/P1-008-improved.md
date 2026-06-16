# Improvement Report: P1-008

**Task:** Logical operators && || ! with short-circuit
**Date:** 2026-06-16
**Review:** management/reviews/P1-008-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | Stale inline comment in `Lexer.cs` (line 126) said `!=` was "the only '!' form in this slice", which became false when `Bang` was added in P1-008. | Updated comment to: "`!=` takes priority over bare '!' (P1-008 added Bang as a second '!' form; '!=' still wins here)." | ✓ tests pass |
| 2 | Low | `Parse_Or_IsLeftAssociative` test missing — `\|\|` left-associativity was only verified indirectly through evaluator truth-table tests, not as a parse-shape assertion. | Added `Parse_Or_IsLeftAssociative` test: parses `"false \|\| true \|\| false"` and asserts the root is `Or` with a left child that is also `Or`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (605 tests: 400 Core + 77 Golden + 12 Repl + 116 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core) | ~95.6% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 54b9f08 | fix(lexer): update stale two-char comment to reflect Bang added in P1-008 | #1 |
| 3a9d647 | test(parser): add Parse_Or_IsLeftAssociative to lock \|\| parse shape | #2 |

## Summary
2/2 findings resolved. 0 deferred.
