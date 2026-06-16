# Code Review: P1-017

**Task:** String literals with equality-only semantics
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-017-string-literals

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | ~1088 | `Cli_StringExpression_PrintsResultExit0` does not assert `Assert.Equal(string.Empty, result.Stderr.Trim())`. Every other success-path integration test in the file (e.g. `Cli_EvalExpression_PrintsResultExit0`) includes this assertion. The omission means a spurious stderr write would not be caught. | Add `Assert.Equal(string.Empty, result.Stderr.Trim());` after the `Stdout` assertion, matching the established pattern. |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | ~899 | `Evaluate_StringNonEqualityOperation_RaisesTypeError` theory covers `<`, `<=`, and `>` ordering operators but not `>=`. All four ordering operators route through `ToComparable` and must raise `Error[type]` on strings. The implementation is correct but `>=` is untested. | Add `[InlineData("\"a\" >= \"b\"")]` to the theory. |
| 3 | Low | Naming / Docs | `src/Calc.Core/Lexing/TokenKind.cs` | 3–15 | The enum-level `<summary>` doc comment enumerates all token categories (integers, floats, operators, keywords, etc.) but does not mention the new `String` (double-quoted string literal) token kind. The individual `String` member is documented, but the summary is stale. | Add `double-quoted string literals (<c>"..."</c>)` to the comma-separated list in the summary, e.g. after `the <c>NaN</c> not-a-number literal keyword`. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures raised as `CalcError` with correct `ErrorKind`. `StringValue` arms added to `ToDecimalOperand`, `ToComparable`, `ToComplex`, and unary `Negate` — preventing `InvalidOperationException` crashes. Cross-type equality and ordering all raise `ErrorKind.Type` with useful hints. Unterminated strings raise `ErrorKind.Parse` anchored at the opening quote. |
| Input Validation | PASS | Empty string `""` handled. Unterminated string and newline-spanning strings raise parse errors. `null` not reachable (nullable reference types enabled; `string Value` in `StringValue` record is non-nullable). |
| Naming | PASS | `StringValue`, `StringLiteral` follow `PascalCase`. Private helpers use `camelCase`. XML doc comments on both new public types. No stuttering. `String` in `TokenKind` enum is correctly named. |
| Code Organization | PASS | `Calc.Core` has no I/O or console dependencies. Dependency flow is respected. New types are `sealed record`s — immutable. No unused usings. |
| Correctness | PASS | String equality uses `StringComparison.Ordinal` (correct for non-locale-sensitive comparison). The string-equality arm in `EvaluateRelational` is placed before the boolean arm and the complex-equality arm, ensuring a `StringValue` operand is caught before reaching `ToComplexForEquality`. `decimal` is used throughout (no `double` leakage). `CancellationToken` not needed for this path. |
| Test Quality | FAIL | Three Low findings above: missing `>=` ordering case in type-error theory, missing stderr assertion in integration test, and stale enum-level doc comment. |

## Test Coverage
- Coverage: 94.7% (well above the 80% threshold)
- Missing coverage: `"a" >= "b"` ordering type-error path (functionally covered by the same `ToComparable` arm as `<`, `<=`, `>`, but not explicitly tested)

## Summary

The implementation is technically correct and complete: `StringValue` and `StringLiteral` are properly defined, the lexer handles unterminated strings with the right `ErrorKind`, the evaluator enforces equality-only semantics with clean `Error[type]` on all arithmetic and ordering operators, and the formatter prints strings unquoted. All six YAML behaviors are covered by tests. The three findings are all Low severity — a missing `>=` test case, a missing `stderr` assertion in one integration test, and a stale enum-level doc comment — but per the all-or-nothing rule these must be fixed before the task is marked done.
