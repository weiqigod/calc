# Code Review: P1-008

**Task:** Logical operators && || ! with short-circuit
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-008-logical-operators

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Correctness (comment) | `src/Calc.Core/Lexing/Lexer.cs` | 126 | Stale inline comment says `!=` is "the only '!' form in this slice", but P1-008 added `Bang` as a second `!` form. The comment is now false and will mislead future readers. | Update to e.g. "… and `!=` takes priority over the bare `!` added in P1-008". |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/ParserTests.cs` | — | `Parse_And_IsLeftAssociative` is present but there is no parallel `Parse_Or_IsLeftAssociative` test. `||` left-associativity is assumed but never locked by a parse-shape assertion (only verified implicitly by the evaluator truth-table). | Add `Parse_Or_IsLeftAssociative` that parses `"false \|\| true \|\| false"` and asserts the root is `Or` with a left child that is also `Or`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError(ErrorKind.Type, operatorSpan, …)` with hint for all user-facing failures in `EvaluateLogical`, `RequireBoolean`, and `EvaluateUnary.Not`. Short-circuit path correctly bypasses right-operand type checking (documented). `RequireBoolean` correctly raises `CalcError` for non-boolean — this is an expected user-type failure, not a programmer bug, so `CalcError` is correct (not `InvalidOperationException`). Stale programmer-bug path remains in `EvaluateUnary.Negate` and `EvaluateBinary` for genuinely impossible states. |
| Input Validation | PASS | Non-boolean left and right operands raise `ErrorKind.Type`. Short-circuit semantics documented and explicitly tested (including `false && 1` returning `false` without type-checking the right). All spec-mandated error cases covered. |
| Naming | PASS | `EvaluateLogical`, `RequireBoolean`, `AmpAmp`, `PipePipe`, `Bang`, `And`, `Or`, `Not` — all follow .NET PascalCase conventions. No stuttering. XML docs present on all new public symbols. `BindingPower` is `internal` (correct). |
| Code Organization | PASS | All changes confined to `Calc.Core` (Lexing/Ast/Parsing/Evaluation). No I/O, console, or filesystem touches. Dependency flow one-way: integration test launches real binary but lives in `Calc.Integration.Tests`. `EvaluateLogical` factored out of `EvaluateBinary` — correct separation. |
| Correctness | PASS | Binding power renumber verified: `Conditional` lowered 10→6, `Or=(8,9)`, `And=(10,11)`, `Equality=(12,13)`. All existing orderings preserved. `&&` binds tighter than `\|\|` (L=10 > L=8). Both looser than equality (L=12 > L=10/8). Both tighter than `if/then/else` (min Conditional=6 < L=8). `decimal` used throughout (no `double`). Short-circuit implemented before eager evaluation in `EvaluateBinary`. `!` parsed at `UnaryPrefix=21`, far above `And.L=10`. All 7 task `behaviors` implemented correctly. |
| Test Quality | FAIL | Coverage 95.6% (above 80% threshold). Parser: `Parse_And_IsLeftAssociative` present, `Parse_Or_IsLeftAssociative` missing (finding #2). All evaluator behaviors covered: truth-table Theory, both short-circuit facts, non-boolean left/right type errors, explicit short-circuit-skips-type-check tests. Property tests via FsCheck: double-negation, commutativity (&&, \|\|), De Morgan, truth-table against C# reference. Golden corpus: all 8 spec examples promoted and regenerated into TSV. Integration tests: `Cli_Logical_PrintsResultExit0` Theory + short-circuit facts + type-error tests. Smoke: 3 assertions. CHANGELOG updated. |

## Test Coverage
- Coverage: 95.6% (minimum 80%)
- Missing coverage: `Parse_Or_IsLeftAssociative` is missing — left-associativity of `||` is exercised only indirectly through eval truth-table tests.

## Summary

The implementation is functionally complete and correct: tokens, AST, binding powers, parser, evaluator, property tests, golden corpus, integration tests, smoke, and CHANGELOG are all in place. Two low-severity findings prevent a PASS: a stale comment in `Lexer.cs` that became false when `Bang` was added (finding #1), and a missing `Parse_Or_IsLeftAssociative` test that leaves the `||` parse-shape associativity unverified at the parser level (finding #2). Fix both and re-review.
