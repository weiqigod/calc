# Code Review: P1-019

**Task:** INDENT/DEDENT lexer tokens with a single indented function body
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-019-indent-dedent-lexer
**Iteration:** 2 (post-improve)

## Verdict: PASS

## Findings

No findings. All 5 findings from iteration 1 are confirmed resolved.

## Iteration 1 Findings — Resolved Confirmation

| # | Severity | Finding (iter 1) | Resolution |
|---|----------|-----------------|------------|
| 1 | High | Blank line inside indented block caused end-to-end parse failure | `SkipSeparators()` added after `ExpectSeparator` and before `Expect(Dedent)` in `ParseIndentedBody`. Binary verified: `let f x =\n    let y = x*2\n\n    y+1\nf 5` → `11`. |
| 2 | High | Comment-only line before first body line broke `ParseFunctionBody` lookahead | `NextNonNewlineIsIndent()` helper replaces `Peek(1).Kind == Indent`; `SkipSeparators()` before `Expect(Indent)` absorbs extra Newlines. Binary verified: `let f x =\n    # note\n    x+1\nf 5` → `6`. |
| 3 | Medium | `EmitDedents` silently accepted mismatched dedent levels (`&& indentStack.Peek() > 0` guard) | Guard removed; error is raised unconditionally after the while-loop. New lexer test `Tokenize_MismatchedDedentLevel_ThrowsCalcErrorParse` passes. |
| 4 | Low | CHANGELOG claimed blank/comment transparency only at lexer level | Resolved by fixing 1 & 2; CHANGELOG now accurate end-to-end. |
| 5 | Low | Dead `while(Newline)` loop after `ParseExpr` inside `ParseIndentedBody` | Removed; replaced by meaningful `SkipSeparators()` used for blank-line absorption. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures use `CalcError` with `ErrorKind.Parse` and `SourceSpan`. The one `InvalidOperationException` at parser line 329 is a programmer-bug impossible-state guard — correct per project standards. |
| Input Validation | PASS | Blank lines in blocks, comment-only lines before blocks, mixed tabs/spaces, EOF with open block, and mismatched dedent levels are all handled with clear `CalcError` messages. |
| Naming | PASS | `PascalCase` types/members (`ApplyIndentation`, `EmitDedents`, `ComputeLineDepths`, `LeadingDepth`, `NextSignificantDepth`, `ParseIndentedBody`, `ParseInlineBody`, `ParseFunctionBody`, `NextNonNewlineIsIndent`), `camelCase` locals, `_camelCase` private field `_source`. No stuttering. |
| Code Organization | PASS | `Calc.Core` has zero I/O/console/filesystem dependencies. Dependency flow is correct. `_source` is `readonly`. `ImmutableArray<T>` used for all AST collections. |
| Correctness | PASS | All 7 behaviors verified at unit and integration level. Observable (`let f x =\n    let y = x * 2\n    y + 1\nf 5` → `11`) confirmed via real binary. |
| Test Quality | PASS | All 7 behaviors in the task YAML have test coverage. Behaviors 3 and 4 now have both lexer-level unit tests AND integration tests exercising the real binary. Behavior 5 has an integration test asserting exit 2 and `Error[parse]`. The mismatched-dedent error path is covered. 94% line coverage (above 80% minimum). |

## Test Coverage
- Coverage: 94.0% (min 80%)
- Missing coverage: none identified in changed files

## Behavior Coverage Matrix

| Behavior | Unit Test | Integration Test |
|----------|-----------|-----------------|
| 1. INDENT/DEDENT at first deeper line | `Tokenize_IndentedBodyLine_EmitsIndentThenDedent` | `Cli_MultiLineIndentedBody_PrintsResultExit0` |
| 2. Nested indentation balanced | `Tokenize_NestedIndentation_BalancesIndentDedent` | (lexer-level; parser defers nested blocks to P1-020) |
| 3. Blank line inside block — block continues | `Tokenize_BlankLineInsideBlock_DoesNotEmitDedent` | `Cli_BlankLineInsideIndentedBlock_BlockContinuesExit0` |
| 4. Comment-only line — stack unaffected | `Tokenize_CommentOnlyLineAtDeeperIndent_DoesNotAlterStack` | `Cli_CommentOnlyLineBeforeIndentedBlock_BlockParsedExit0` |
| 5. Mixed tabs/spaces — Error[parse] | `Tokenize_MixedTabsAndSpaces_ThrowsCalcErrorParse` | `Cli_MixedTabsAndSpacesIndent_WritesParseErrorExit2` |
| 6. EOF with open block — flush DEDENTs | `Tokenize_EofWithOpenBlock_FlushesAllDedents`, `Tokenize_NestedEof_FlushesDedentsForAllOpenLevels` | (covered by parser test `ParseStatement_IndentedBodyAtEof_ClosesViaDedentFlush`) |
| 7. End-to-end multi-line script → 11 | `ParseStatement_IndentedBody_SplitsLocalsAndReturn` | `Cli_MultiLineIndentedBody_PrintsResultExit0` |

## Summary

The implementation is complete, correct, and fully tested. The two High-severity end-to-end regressions (behaviors 3 and 4) identified in iteration 1 are resolved in `Parser.cs` via `NextNonNewlineIsIndent()` and `SkipSeparators()`. The Medium inconsistent-indentation error-quality issue in `Lexer.cs` is resolved by removing the over-guarded `> 0` condition. The dead-code loop is removed. All 510 tests pass with 94% coverage; the gate is clean.
