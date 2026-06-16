# Improvement Report: P1-019

**Task:** INDENT/DEDENT lexer tokens with a single indented function body
**Date:** 2026-06-16
**Review:** management/reviews/P1-019-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | Blank line inside indented block causes end-to-end parse failure (`ParsePrefix` rejects the blank line's `Newline` token). | Added `SkipSeparators()` inside `ParseIndentedBody` after `ExpectSeparator` (absorbs blank-line `Newline`s between statements) and before `Expect(Dedent)` (absorbs trailing blank lines before block close). | ✓ new integration test `Cli_BlankLineInsideIndentedBlock_BlockContinuesExit0` passes; binary prints `11` |
| 2 | High | Comment-only line before the first indented body line breaks `ParseFunctionBody` lookahead (`Peek(1)` returns `Newline` not `Indent`). | Replaced `Peek(1).Kind == TokenKind.Indent` with `NextNonNewlineIsIndent()` helper that scans past consecutive `Newline` tokens to find the first non-`Newline` and checks if it is `Indent`. Added `SkipSeparators()` inside `ParseIndentedBody` before `Expect(Indent)` to consume the extra `Newline`s that comment-only lines inject. | ✓ new integration test `Cli_CommentOnlyLineBeforeIndentedBlock_BlockParsedExit0` passes; binary parses block correctly |
| 3 | Medium | `EmitDedents` silently accepts mismatched dedent levels due to `&& indentStack.Peek() > 0` guard. | Removed the `> 0` guard so the inconsistency check fires unconditionally after the while-loop, giving a precise "inconsistent indentation" error for any mismatched dedent. | ✓ new lexer unit test `Tokenize_MismatchedDedentLevel_ThrowsCalcErrorParse` passes |
| 4 | Low | CHANGELOG states blank and comment-only lines are transparent without qualification (was only accurate at lexer level). | Resolved by fixing findings 1 and 2 — the CHANGELOG claim is now accurate end-to-end. No separate change needed. | ✓ CHANGELOG is accurate now |
| 5 | Low | Dead-code `while(Newline)` in `ParseIndentedBody` after `ParseExpr` (never executed; misleads future readers). | Removed the dead loop and replaced with `SkipSeparators()` (as part of fixing finding 1), which is now meaningful and handles both the inline-blank-line and EOF-flush cases. | ✓ code removed; SkipSeparators() is exercised by new tests |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (510/510) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core) | 93.98% (above 80% minimum) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| a8a5fa5 | fix(parser): handle blank/comment lines inside indented blocks end-to-end | #1, #2, #3, #4, #5 |

## Summary

5/5 findings resolved. 0 deferred.

All five review findings were fixed in a single commit:
- Two High correctness bugs in `Parser.cs`: `ParseIndentedBody` now skips blank-line
  `Newline` tokens between statements (finding 1), and `ParseFunctionBody` now uses
  `NextNonNewlineIsIndent()` to detect indented blocks even when comment-only lines
  inject extra `Newline`s before the `Indent` token (finding 2).
- One Medium error-quality bug in `Lexer.cs`: `EmitDedents` now raises
  "inconsistent indentation" unconditionally for mismatched dedent levels (finding 3).
- Two Low quality issues resolved as a by-product: the CHANGELOG claim is now
  accurate end-to-end (finding 4), and the dead `while(Newline)` loop was replaced
  with the meaningful `SkipSeparators()` call (finding 5).

New tests added: 2 integration tests (behaviors 3 and 4 end-to-end), 1 lexer unit
test (mismatched dedent error path).
