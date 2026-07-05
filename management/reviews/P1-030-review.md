# Code Review: P1-030

**Task:** Support parenthesized multi-argument function calls f(a, b, c)
**Reviewer:** AI
**Date:** 2026-07-04
**Branch:** feature/P1-030-parenthesized-multi-arg-calls

## Verdict: PASS

## Findings

None.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | New `Expect(TokenKind.RParen, "expected ')' to close the argument list")` raises `CalcError(ErrorKind.Parse, ...)` via the existing `Expect` helper; falls through to the existing generic "unexpected token" path for trailing commas / bare tuples. No bare exceptions on any expected-failure path. Manually verified: `f(2)` on a 2-arg function → `Error[arity] 'f' requires 2 arguments, got 1` (exit 3); `sqrt(1, 2)` → `Error[arity] 'sqrt' requires 1 argument, got 2` (exit 3); `(2, 3)` → `Error[parse]` at the comma (exit 2); `f(2, 3,)` → `Error[parse]` (exit 2). |
| Input Validation | PASS | `ParenHasTopLevelComma` is bounded by `_tokens.Count` and short-circuits on `Eof`, so malformed/unterminated input (`f(2, 3` with no close) cannot loop or index out of bounds — verified by trace and by the trailing-comma/bare-tuple tests. |
| Naming | PASS | `ParenHasTopLevelComma`, `ParseCallArguments` — PascalCase, no stuttering, consistent with surrounding `Parser.cs` private-method conventions. Both are `private`, so no `///` XML doc is required; inline `//` comments match the file's existing style for private lookahead helpers (mirrors `ContainsTopLevelUnderscoreBeforeRParen`). |
| Code Organization | PASS | Change is fully confined to `Calc.Core/Parsing/Parser.cs` (no `Evaluator.cs` change, as the plan intended and verified) plus tests/docs. No I/O introduced into `Calc.Core`. New methods placed directly after `ParseApplication()`, consistent with "keep application-related parsing together." |
| Correctness | PASS | See disambiguation audit below. `switch`/`if-else` over `TokenKind` handles all structurally relevant tokens for the lookahead (parens, brackets, comma, EOF); this is a non-exhaustive scan (by design, mirroring the pre-existing `ContainsTopLevelUnderscoreBeforeRParen` idiom), not a `CalcValue` DU dispatch, so CLAUDE.md's "handle every variant" rule does not apply here. |
| Test Quality | PASS | All 5 task behaviors covered by dedicated tests (parser AST-shape + evaluator value/arity + golden `#=>` + CLI integration). Edge cases covered: 3+ args, nested calls, negative/expression args, unit-bearing args, vector args (single vs. two), lambda-as-argument, bare comma tuple, trailing comma, under-/over-arity via the paren form for both user functions and builtins. |

## Disambiguation Audit (parser change, per review brief)

Traced `ParenHasTopLevelComma()` / `ParseCallArguments()` by hand against the token stream and cross-checked against the real binary for each case:

- **Nested parens/brackets**: `f(g(1, 2), 3)` — the inner comma sits at depth 2 (nested call) and is correctly skipped; the comma between `g(1,2)` and `3` sits at depth 1 and is correctly detected. `f([1, 2, 3])` — internal vector commas sit at depth 2 (nested `[`), correctly identified as a single argument. `dot([1, 2], [3, 4])` — the comma between the two vector literals sits at depth 1 (outside both `[...]`), correctly detected as two arguments. Verified with `dotnet run -- -e "let f x y = x + y; let g x y = x * y; [f(2, 3), g(4, 5)]"` → `[5, 20]`.
- **Lambda arrow forms**: neither `(x -> x * 2)` nor `(_ * 2)` contains a top-level comma (no comma operator in the language), so `ParenHasTopLevelComma` never fires for them; `LooksLikeArrowLambda`/`ContainsTopLevelUnderscoreBeforeRParen` in `ParsePrefix` are reached unchanged. `f((x -> x * 2), 5)` correctly disambiguates: the outer paren-comma-list path detects the top-level comma between the lambda and `5`, then recursion into `ParseExpr(0)` for the first argument re-enters `ParsePrefix`'s `LParen` case, which independently and correctly identifies the inner `(x -> ...)` as a lambda (test `Parse_ParenCallWithLambdaArg_DisambiguatesCorrectly`).
- **Zero-arg calls `f()`**: no top-level comma → falls through to the pre-existing single-argument path → `ParsePrefix` on `)` hits the switch's default arm → `Error[parse] unexpected token ')'`, identical to pre-P1-030 behavior (verified: same error before and after this change on `main`). This is explicitly and correctly scoped out by the plan (no task behavior requires it; the language has no nullary-call convention today) — not a regression.
- **Grouping parens with no callee**: `(2 + 3)` — `ParenHasTopLevelComma` is only consulted inside `ParseApplication`'s while-loop body, which requires an already-parsed applicable `callee` (`Identifier`/`FunctionApplication`); a leading `(` with no callee is handled entirely by `ParsePrefix`'s original grouping branch and never reaches the new code. Confirmed via `Parse_GroupedExpression_NotACall` and manual run (`(2 + 3)` → `5`). `(2, 3)` with no callee is likewise never routed through the new helpers and correctly remains `Error[parse]` at the comma (no tuple type).
- **`withUnit`/unit-attachment**: `withUnit` is a soft keyword consumed entirely inside `ParsePrefix`'s `Identifier` case (dispatches to `ParseWithUnit` before ever becoming a plain `Identifier`), so it never becomes an applicable `callee` for `ParseApplication`'s loop — the new paren-comma logic cannot interact with it. Verified empirically: `withUnit(m, 5)` → `Error[parse] expected a unit name` (rejected as before/unrelated to this change; `withUnit` never used parens/commas). Postfix unit attachment (`f(2 m, 3 s)`) is correctly treated as two unit-bearing arguments (each parsed via `ParseExpr(0)`, which includes the postfix unit-attachment floor) — verified by test and manual trace.
- **Depth-tracking calling convention vs. the existing helper**: `ParenHasTopLevelComma` is invoked *before* the `(` is consumed (`_pos` at the `LParen` itself, so the first token processed increments depth 0→1), whereas `ContainsTopLevelUnderscoreBeforeRParen` is invoked *after* the `(` is consumed (starts at depth 0 = "top level"). The two helpers use different depth conventions but each is internally consistent and independently correct — confirmed by manual trace of both and by the fact all new/existing tests pass. This calling-convention difference is explicitly called out in the code comments and the plan's own risk log, and is not a bug.
- **Multi-line calls** (interaction with the P1-029 bracket-depth-aware lexer): `f(\n  2,\n  3\n)` parses and evaluates to `5` (verified via `-f`) — no interaction issue between the two features.

## Test Coverage

- Aggregate line coverage: 94.6% (gate minimum 80%) — reported by `./scripts/ci-local.sh`.
- New-code coverage: essentially complete. The sole uncovered line is the final `return false;` fallback in `ParenHasTopLevelComma` (line 773) — unreachable in practice because the token stream always terminates with an `Eof` token, which is handled inside the loop (`else if (k == TokenKind.Eof) return false;`) on every real input. This is not a new pattern: the pre-existing, already-merged `ContainsTopLevelUnderscoreBeforeRParen` has the identical structure and an identical 0-hit trailing `return false;` (verified directly against the coverage report) — the new code faithfully mirrors an accepted codebase idiom rather than introducing a new gap.
- All 5 task behaviors have direct test coverage (parser + evaluator + golden + CLI integration), plus additional edge-case tests beyond the minimum (nested calls, vector args, lambda args, trailing comma, bare tuple, arity errors in both directions for both user functions and builtins).

## Summary

The implementation is exactly what the plan specified: a two-helper, additive change confined to `ParseApplication()` in `Parser.cs`, with zero `Evaluator.cs` changes, that correctly desugars `f(a, b, c)` into the same curried `FunctionApplication` chain as `f a b c`. I independently re-derived and hand-traced the bracket-depth-aware comma lookahead against nested calls, vector/matrix arguments, both lambda forms, `withUnit`, grouping parens, zero-arg calls, and multi-line calls, and cross-checked each against the real binary — no disambiguation bug found. All behaviors, DoD items, and standards checks pass; the pre-audit gate (`./scripts/ci-local.sh`) is green (build 0 warnings, 3829 tests passed, 94.6% coverage, format clean, smoke clean).
