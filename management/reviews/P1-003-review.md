# Code Review: P1-003

**Task:** Statement separators (semicolons + newlines); last statement is the result
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-003-statement-separators

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Code Organization | `src/Calc.Core/Ast/Program.cs` | 12 | `Program` inherits from `Expr`, making it a sibling of value-producing nodes (`NumberLiteral`, `BinaryOp`, etc.). CLAUDE.md mandates the `Evaluate(Expr)` switch handles **every** variant; `Program` is now an `Expr` variant but is not handled in the switch (falls to `InvalidOperationException`). The plan intentionally routes `Program` through `EvaluateProgram` rather than `Evaluate`, but the type relationship creates an incomplete switch that violates the "handle EVERY variant" standard. | Give `Program` its own non-`Expr` base type (e.g., a `SyntaxNode` root that `Expr` also inherits from), so it is structurally impossible to pass a `Program` to `Evaluate(Expr)`. Alternatively, add an explicit `Program` arm to the switch that throws `InvalidOperationException` with a clear message ("Program node must be evaluated via EvaluateProgram, not Evaluate"), making the incompleteness visible to the compiler rather than relying on the wildcard arm. |
| 2 | Low | Naming / Docs | `src/Calc.Core/Lexing/TokenKind.cs` | 3–7 | The XML doc comment on `TokenKind` is stale: it lists "integer literals, the six arithmetic operators, grouping parentheses, and the synthetic end-of-input marker" but no longer covers the two new members `Semicolon` and `Newline`. | Update the summary to mention statement separators (`;` and newline) and `#` comment handling, or remove the exhaustive list and describe the enum at a higher level. |
| 3 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | — | Behavior 4 from the task YAML ("Given `;;2+2;;` with redundant separators, when evaluated, then it prints `4` and the empty statements are ignored") is covered only at unit/interpreter level but has no integration test against the real binary. The DoD requires at minimum an integration test for multi-statement programs; redundant separators are a distinct parsing concern. | Add a `Cli_RedundantSeparators_PrintsSingleResult` integration test analogous to `Cli_TrailingSemicolon_PrintsSingleResultExit0`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with the right `ErrorKind` and `SourceSpan`. Parse errors, unexpected characters, and integer literal overflows are all properly signalled. `InvalidOperationException` is used correctly for programmer bugs (unhandled AST variants, impossible states). |
| Input Validation | PASS | Empty string, whitespace-only, comment-only, trailing/leading/redundant separators all handled cleanly. Lexer and parser never crash on these inputs. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields all respected. No stuttering qualifiers. XML doc comments present on all new public types and methods. |
| Code Organization | FAIL | `Program : Expr` breaches the "every switch arm must be handled" standard (finding #1). All other module boundaries are respected — `Calc.Core` has zero I/O/console/filesystem deps, dependency flow is one-way, immutability is maintained throughout. |
| Correctness | PASS | Separators are correctly emitted (`\r\n` → single `Newline`), comments stripped in the lexer, redundant/trailing separators collapsed in the parser, all statement values formatted and joined with `\n`. `IsNullOrWhiteSpace` guard correctly passes comment-only input through to `EvaluateProgram` (which returns empty), yielding `""` and no stdout output. |
| Test Quality | FAIL | Coverage is 94.4% (well above the 80% minimum). All 6 behaviors from the task YAML have at least one test. However, behavior 4 (redundant separators) lacks an integration test (finding #3). |

## Test Coverage

- Coverage: 94.4%
- Missing coverage: Redundant-separator behavior (`;;2+2;;`) has no integration-level test.

## Summary

The implementation is correct and well-structured: the lexer, parser, evaluator, and interpreter all work together correctly for all specified behaviors, and the observable output matches the task YAML. The pre-audit gate passes cleanly (162 tests, 0 failures, 94.4% coverage, no build warnings). Two low-severity issues require attention: a stale XML doc comment on `TokenKind` and a missing integration test for redundant separators. One medium-severity design issue warrants fixing: `Program` inheriting from `Expr` creates an implicit contract violation against CLAUDE.md's "handle every switch variant" standard, even though the bug path is unreachable in practice.
