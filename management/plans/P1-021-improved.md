# Improvement Report: P1-021

**Task:** Reserved-word enforcement for identifiers and bindings
**Date:** 2026-06-16
**Review:** management/reviews/P1-021-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `let let = 5` produced `Error[parse]` (exit 2) instead of `Error[reserved-word]` (exit 3) — `TokenKind.Let` was excluded from `IsReservedKeywordToken` to avoid false-positives in the parameter loop, but that exclusion also covered the binding-name position | Added an explicit `Current.Kind == TokenKind.Let` check at the binding-name position in `ParseLet`, *before* entering the parameter loop. The parameter loop exclusion is safe to retain because `let` at that position starts a body statement, not a name. | ✓ tests pass, binary verified (exit 3) |
| 2 | High | `Parse_LetReservedWordName_ThrowsReservedWord` theory missing `[InlineData("let let = 5")]` | Added `[InlineData("let let = 5")]` to the theory; test was RED before fix #1, GREEN after | ✓ tests pass |
| 3 | High | `Cli_LetReservedWord_WritesStderrExit3` integration theory missing `[InlineData("let let = 5")]` | Added `[InlineData("let let = 5")]` to the theory; integration test now verifies exit 3 and `Error[reserved-word]` on stderr end-to-end | ✓ tests pass |
| 4 | Low | Review claimed `using Calc.Core.Ast;` in `ReservedWords.cs` was unused | **Review finding was incorrect.** `SourceSpan` (used in the `Validate` method signature) is declared in the `Calc.Core.Ast` namespace. The using is required; removing it produces a compile error. The using was restored and no change is needed. | ✓ build clean, no unused usings |
| 5 | Low | Warning loop in `ReplEngine.cs` placed unconditionally after if/else block was described as "safe but misleading" | Added a comment above the `foreach` loop explicitly explaining that `SessionResult.SafeWarnings` returns an empty array on the error path (Evaluate catches CalcError and leaves Warnings at default), so no warnings leak through the error arm | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All 5 findings resolved (finding #4 was a false positive in the review — the using is needed).

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (1166 tests: 133 Golden + 9 IO + 60 Repl + 752 Core + 212 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.27% (gate: 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| af2931d | fix(parser): enforce reserved-word error for 'let' in binding-name position | #1, #2, #3, #5 |
| (finding #4 was a false positive — no code change needed) | — | #4 |

## Summary
5/5 findings resolved. 0 deferred. Finding #4 (unused using) was a false positive in the review — `using Calc.Core.Ast;` is required for `SourceSpan` used in the `Validate` method signature, as confirmed by a compile error when removed. The critical fix (finding #1) adds a `TokenKind.Let` check at the binding-name position in `ParseLet`, making `let let = 5` correctly raise `Error[reserved-word]` (exit 3) instead of `Error[parse]` (exit 2).
