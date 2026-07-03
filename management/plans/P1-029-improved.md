# Improvement Report: P1-029

**Task:** Allow newlines inside if/then/else branches and bracket literals ([...], matrices, comprehensions)
**Date:** 2026-07-03
**Review:** management/reviews/P1-029-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | The stray/unbalanced closing-bracket clamp (`bracketDepth = Math.Max(0, bracketDepth - 1)` in `src/Calc.Core/Lexing/Lexer.cs`) is a load-bearing correctness path — without it a stray `]`/`)` would drive `bracketDepth` negative and cascade-suppress every subsequent `Newline` in the file — but had zero automated test coverage. | Added `Tokenize_StrayClosingBracket_ClampsDepthAtZero` (`[Theory]` in `tests/Calc.Core.Tests/LexerTests.cs`) covering both a stray `]` and a stray `)` (the clamp guards one shared `bracketDepth` counter for both). Each case tokenizes `"{stray}\n1\n2\n3"` and asserts all three subsequent depth-0 newlines are still emitted as `TokenKind.Newline` — a direct proof of "no cascading suppression," stronger than asserting a single surviving newline. Test-only change; no production code was modified since the clamp itself was already correct (confirmed by the Plan agent's re-reading of the finding and the code). | ✓ both theory cases pass; full suite green |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (3691/3691 — 436 Golden + 176 Repl + 2284 Core + 187 IO + 608 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| `./scripts/ci-local.sh` | PASS (build, test, coverage, format, smoke 21/21) |
| Coverage | 94.5% (min 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 313167d | test(lexer): cover stray-closing-bracket depth clamp | #1 |

## Summary
1/1 findings resolved. 0 deferred.
