# Code Review: P1-008

**Task:** Logical operators && || ! with short-circuit
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-008-logical-operators

## Verdict: PASS

## Findings

No findings. Code meets all standards.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError(ErrorKind.Type, operatorSpan, …)` with hint for all user-facing failures: `EvaluateLogical` → `RequireBoolean` for non-boolean `&&`/`||` operands; `EvaluateUnary.Not` arm for non-boolean `!` operand. Short-circuit path correctly bypasses right-operand type-check (`false && 1` → `false`, not a type error). Programmer-bug states (`InvalidOperationException`) correctly reserved for impossible unhandled variants. No swallowed exceptions. |
| Input Validation | PASS | Non-boolean left and right operands of `&&`/`||`/`!` raise `ErrorKind.Type`. Single `&` / `|` raise `ErrorKind.Parse`. Short-circuit semantics documented and explicitly tested, including `false && (1/0==0)` and `false && 1`. All task-YAML behaviors covered. |
| Naming | PASS | `EvaluateLogical`, `RequireBoolean`, `AmpAmp`, `PipePipe`, `Bang`, `And`, `Or`, `Not` — all .NET PascalCase. No stuttering. XML doc comments on all new public symbols (`TokenKind`, `BinaryOperator`, `UnaryOperator`). `BindingPower` correctly `internal`. |
| Code Organization | PASS | All changes confined to `Calc.Core` (Lexing/Ast/Parsing/Evaluation). No I/O, console, or filesystem dependencies. Dependency flow one-way. `EvaluateLogical` factored out of `EvaluateBinary` as a private helper — correct separation. |
| Correctness | PASS | Binding-power renumber verified: `Conditional` 10→6, `Or=(8,9)`, `And=(10,11)`, `Equality=(12,13)`. All existing orderings preserved. `&&` tighter than `\|\|` (L=10 > L=8); both looser than equality (L=12); both tighter than `if/then/else` floor (Conditional=6 < L=8). `decimal` used throughout (no `double`). Short-circuit branch intercepts `And`/`Or` before eager evaluation in `EvaluateBinary`. `!` parsed at `UnaryPrefix=21`, far above `And.L=10`. All 7 task behaviors implemented and verified correct. Comment fixed in `Lexer.cs` (iteration-1 finding #1). |
| Test Quality | PASS | Coverage 95.6% (≥80%). Lexer: `Tokenize_LogicalOperator_ProducesExpectedKind`, `BangEquals_StillProducesBangEqual`, `AmpAmp_HasLengthTwoAndCorrectColumn`, `SingleAmpOrPipe_IsUnexpectedCharacter`. Parser: `Parse_LogicalInfix_ProducesBinaryOp`, `Parse_Not_*`, precedence/associativity shape tests for both `&&` and `\|\|` (iteration-1 finding #2 resolved — `Parse_Or_IsLeftAssociative` added), `Parse_LogicalFeedsIfCondition`, `Parse_Not_CapturesOperatorSpan`. Evaluator: truth-table `[Theory]`, both short-circuit facts, non-boolean left/right type errors, explicit short-circuit-skips-type-check tests. FsCheck property tests: double negation, `&&`/`\|\|` commutativity, De Morgan, truth-table against C# reference. Golden corpus: 8 spec examples in TSV. Integration: `Cli_Logical_PrintsResultExit0` Theory + both short-circuit DoD tests + type-error tests. Smoke: 3 assertions. CHANGELOG updated. |

## Test Coverage
- Coverage: 95.6% (minimum 80%)
- Missing coverage: none identified

## Summary

The implementation is complete and correct: all two findings from the iteration-1 review have been resolved — the stale comment in `Lexer.cs` was updated and `Parse_Or_IsLeftAssociative` was added. All 7 task behaviors are implemented and covered by unit, property, golden, integration, and smoke tests. The CI gate passes with 605 tests and 0 warnings.
