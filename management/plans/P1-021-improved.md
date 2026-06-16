# Improvement Report: P1-021

**Task:** Reserved-word enforcement for identifiers and bindings
**Date:** 2026-06-16
**Review:** management/reviews/P1-021-review.md

## Resolved Findings (Iteration 1 — from first review)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `let let = 5` produced `Error[parse]` (exit 2) instead of `Error[reserved-word]` (exit 3) — `TokenKind.Let` was excluded from `IsReservedKeywordToken` to avoid false-positives in the parameter loop, but that exclusion also covered the binding-name position | Added an explicit `Current.Kind == TokenKind.Let` check at the binding-name position in `ParseLet`, *before* entering the parameter loop. | ✓ tests pass, binary verified (exit 3) |
| 2 | High | `Parse_LetReservedWordName_ThrowsReservedWord` theory missing `[InlineData("let let = 5")]` | Added `[InlineData("let let = 5")]` to the theory | ✓ tests pass |
| 3 | High | `Cli_LetReservedWord_WritesStderrExit3` integration theory missing `[InlineData("let let = 5")]` | Added `[InlineData("let let = 5")]` to the theory | ✓ tests pass |
| 4 | Low | Review claimed `using Calc.Core.Ast;` in `ReservedWords.cs` was unused | **Finding was incorrect** — `SourceSpan` is in `Calc.Core.Ast`; using is required. No change. | ✓ build clean |
| 5 | Low | Warning loop in `ReplEngine.cs` placed unconditionally was "misleading" | Added comment explaining `SafeWarnings` returns empty on error path | ✓ tests pass |

## Resolved Findings (Iteration 2 — from second review)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `let f let = body` produced `Error[parse]` (exit 2) instead of `Error[reserved-word]` (exit 3). The parameter loop checked `IsReservedKeywordToken` which intentionally excludes `TokenKind.Let`, so `let` in parameter position exited the loop and fell through to `Expect(Equals)` which raised a parse error. | Widened the `while` loop condition to also enter on `Current.Kind == TokenKind.Let`, and added an explicit `TokenKind.Let` check inside the loop body (mirroring the binding-name guard). | ✓ tests pass, binary verified (exit 3) |
| 2 | Medium | `Parse_LetReservedWordParameter_ThrowsReservedWord` missing `[InlineData("let f let = 5")]` | Added the inline data; test was RED before fix #1, GREEN after. | ✓ tests pass |
| 3 | Medium | `Cli_LetReservedWord_WritesStderrExit3` missing `[InlineData("let f let = 5")]` | Added the inline data; end-to-end test now verifies exit 3 and `Error[reserved-word]` on stderr. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved across both iterations.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (1168 tests: 133 Golden + 9 IO + 60 Repl + 753 Core + 213 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.64% (gate: 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| af2931d | fix(parser): enforce reserved-word error for 'let' in binding-name position | Iter 1 #1, #2, #3, #5 |
| (no change — false positive) | — | Iter 1 #4 |
| ad0cf2b | fix(parser): reject 'let' token in function parameter position as reserved-word | Iter 2 #1, #2, #3 |

## Summary
8/8 findings resolved across 2 improvement iterations. 0 deferred. Iteration 2 fixed the remaining gap: `let` used as a *function parameter* name now correctly raises `Error[reserved-word]` (exit 3) instead of `Error[parse]` (exit 2). All reserved keyword tokens (if/then/else/true/false/NaN/let) and soft-keyword/bare-underscore identifiers are correctly rejected in both binding-name and parameter-name positions.
