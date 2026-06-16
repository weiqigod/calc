# Code Review: P1-019

**Task:** INDENT/DEDENT lexer tokens with a single indented function body
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-019-indent-dedent-lexer

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.Core/Lexing/Lexer.cs` / `src/Calc.Core/Parsing/Parser.cs` | Lexer 183–199 / Parser 153–165 | Blank line inside an indented block causes end-to-end parse failure. Behavior 3 says "the block continues" — lexer test passes (no extra DEDENT), but the blank line's `Newline` token remains in the stream. `ParseIndentedBody` calls `ExpectSeparator` after a local `let`, which consumes the real `Newline`, leaving the blank line's `Newline` as `Current` when `ParseExpr(0)` is called; `ParsePrefix` rejects it as "unexpected token '\\n'". Verified: `dotnet run … -e $'let f x =\n    let y = x*2\n\n    y + 1\nf 5'` → `Error[parse]`. | Add a `SkipSeparators()` call inside `ParseIndentedBody` between `ExpectSeparator` and the return-expression parse (i.e., skip consecutive blank-line `Newline` tokens within the block). |
| 2 | High | Correctness | `src/Calc.Core/Parsing/Parser.cs` | 108 | Comment-only line before the first indented body line breaks `ParseFunctionBody`'s lookahead. Behavior 4 says the comment-only line "does not alter the indentation stack" — the lexer test passes, but the comment line's trailing `Newline` token remains in the stream so `Peek(1)` returns `Newline` instead of `Indent`. `ParseFunctionBody` falls through to `ParseInlineBody`, which then fails on the actual `Newline`. Verified: `dotnet run … -e $'let f x =\n    # note\n    y\nf 5'` → `Error[parse]`. | Change the lookahead in `ParseFunctionBody` from the one-step `Peek(1) == Indent` to a scan that skips over consecutive `Newline` tokens to find an `Indent`. A small helper like `private bool NextNonNewlineIsIndent()` that iterates from `_pos+1` until it finds a non-`Newline` token and checks if it is `Indent` would work. |
| 3 | Medium | Error Handling | `src/Calc.Core/Lexing/Lexer.cs` | 260 | `EmitDedents` silently accepts mismatched dedent levels. The inconsistency guard at line 260 is `if (targetDepth != indentStack.Peek() && indentStack.Peek() > 0)`. When `targetDepth=2` (a depth never pushed) and the stack has been reduced to `[0]`, `Peek()=0` which is not `>0`, so the error is suppressed. The orphaned depth-2 line is then re-processed by the INDENT branch and emits a spurious `Indent` token, causing an unhelpful "unexpected token ''" error downstream. | Remove the `&& indentStack.Peek() > 0` guard: `if (targetDepth != indentStack.Peek())` throws `CalcError(ErrorKind.Parse, …, "inconsistent indentation")` unconditionally after the while-loop, giving a precise "inconsistent indentation" error instead of a misleading "unexpected token ''" from the parser. |
| 4 | Low | Documentation | `CHANGELOG.md` | P1-019 entry | CHANGELOG states "blank and comment-only lines are transparent to the indentation stack" without qualification. This is accurate only at the *lexer* level; end-to-end both cases currently fail (see findings 1 and 2). Once those are fixed, the CHANGELOG claim becomes accurate. | No separate action needed — fixing findings 1 and 2 makes the CHANGELOG accurate. |
| 5 | Low | Code Quality | `src/Calc.Core/Parsing/Parser.cs` | 176–179 | `while (Current.Kind == TokenKind.Newline) { Advance(); }` inside `ParseIndentedBody` is dead code under the current token ordering. The post-pass always places `DEDENT` *before* the closing `Newline`, so `Current` after parsing `returnExpr` is always `DEDENT`, never `Newline`. The comment says it is "a safety guard for the EOF-flushed DEDENT case", but in that case there is no `Newline` either (stream ends `... returnExpr DEDENT EOF`). The loop never executes and misleads future readers. | Either remove it (relying on the token ordering invariant) or replace it with an `Assert.False` / `Debug.Assert` that fires if `Current` is `Newline` here, to surface a stream-ordering regression early. If fixing finding 1 (blank-line NEWLINEs) by adding `SkipSeparators` before `ParseExpr`, that call naturally absorbs blank-line `Newline` tokens and makes this guard meaningful again — in which case keep it and update the comment to reflect this. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures use `CalcError` with `ErrorKind.Parse`. Finding 3 is a wrong guard condition (bad error quality) rather than a missing error. `InvalidOperationException` at parser line 296 is appropriate (programmer-bug impossible state). |
| Input Validation | FAIL | Blank lines and comment-only lines in/before indented blocks are not properly handled by the parser, causing unhelpful parse errors (findings 1 and 2). |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. No stuttering. New `ApplyIndentation`, `EmitDedents`, `ComputeLineDepths`, `LeadingDepth`, `NextSignificantDepth`, `ParseIndentedBody`, `ParseInlineBody`, `ParseFunctionBody`, `Peek` all follow conventions. |
| Code Organization | PASS | `Calc.Core` has zero I/O/console dependencies. Dependency flow is correct. Methods have single responsibilities. `_source` is `readonly`. |
| Correctness | FAIL | End-to-end behavior for blank lines in blocks (behavior 3) and comment-only lines before blocks (behavior 4) is broken. Mismatched dedent produces an unhelpful error (finding 3). |
| Test Quality | FAIL | Behaviors 3 and 4 tests are lexer-only and pass, but there are no integration tests or parser-level tests proving "the block continues" end-to-end. The `while(Newline)` dead-code in `ParseIndentedBody` is untested and conceptually incorrect. Missing test: mismatched dedent level should raise `Error[parse]` with a useful message. |

## Test Coverage
- Coverage: 93.8% (above the 80% minimum)
- Missing coverage:
  - End-to-end path for blank line inside an indented block (behavior 3)
  - End-to-end path for comment-only line before a block body (behavior 4)
  - Mismatched dedent error path (finding 3)
  - `while(Newline)` loop in `ParseIndentedBody` (unreachable under current ordering)

## Summary

The core slice — INDENT/DEDENT token emission and parsing of a single indented function body — is implemented correctly and all specified tests pass (93.8% coverage, observable output `11`, gate green). However, two behaviors whose descriptions say "the block continues" (behaviors 3 and 4) are only verified at the lexer level; the parser does not tolerate the `Newline` tokens that blank/comment lines inject into the stream, causing silent end-to-end regressions. A secondary quality issue is that `EmitDedents` suppresses the "inconsistent indentation" error for mismatched dedent levels due to an over-guarded condition. These three issues (two High, one Medium) must be fixed before the task can be marked done.
