# Code Review: P1-002

**Task:** Power (right-assoc), floored modulo, unary minus, full arithmetic precedence
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-002-power-modulo-unary-minus

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Naming / Doc | `src/Calc.Core/Lexing/TokenKind.cs` | 5 | Class-level doc comment still reads "the four arithmetic operators" but now documents six (`+ - * / ^ %`). Stale after P1-002 added `Caret` and `Percent`. | Update the summary to "six arithmetic operators" or list them explicitly. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | The `ScalarValue` branch of unary negation (`EvaluateUnary`, line 33) is untested. This path is reachable in P1-002 (e.g. `-(5/2)` produces a `ScalarValue` operand for negate). The coverage report confirms lines 33–34 are not hit. | Add a test case such as `"-(5/2)"` → `ScalarValue(-2.5m, IsFloat: true)` to `Eval_UnaryMinus_Cases` or a dedicated fact. |
| 3 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 28–33 | `Cli_ModuloByZero_WritesStderrExit3` does not assert the operator span or hint text. The analogous `Cli_DivisionByZero_WritesStderrExit3` asserts `"at col 3"` and `"hint: check that the divisor is non-zero"`. The implementation does anchor at the operator span and does include the hint (verified at runtime: `"Error[division-by-zero] at col 3: modulo by zero  hint: check that the divisor is non-zero"`), but the test does not lock this. | Add `Assert.Contains("at col 3", result.Stderr)` and `Assert.Contains("hint: check that the divisor is non-zero", result.Stderr)` to maintain parity with the division test. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with the correct `ErrorKind` and `SourceSpan`. Div-by-zero for `% 0` anchored at the operator span with hint. Programmer-bug paths use `InvalidOperationException` correctly. |
| Input Validation | PASS | Null not applicable (non-nullable types). Empty/zero/negative inputs handled: `% 0` → `DivisionByZero`, `0^0 = 1`, negative exponent → float. No crashes on boundary inputs. |
| Naming | FAIL | `TokenKind.cs` class-level doc comment is stale (see finding #1). All other symbols follow `.NET` conventions correctly: `PascalCase` types/members, `camelCase` locals/params, `_camelCase` private fields. XML docs present on all public types/members. No stuttering. |
| Code Organization | PASS | `Calc.Core` has zero I/O/console/filesystem dependencies. Dependency flow respected. `UnaryOp`/`UnaryOperator` are sealed/pure records. `BindingPower` is `internal`. `Power`/`Modulo`/`IntegerPow` helpers are private static. No unused usings/fields. |
| Correctness | PASS | Right-associativity correct (`Power = (22, 21)` with `R < L`). Floored modulo implemented correctly as `a - floor(a/b)*b` (not C# truncated `%`). `decimal` used throughout; no `double`. All four sign combinations of modulo correct. `0^0 = 1`. Negative exponent → float via `1m / denom`. Integer power stays `IntegerValue` unless overflows `long`. |
| Test Quality | FAIL | ScalarValue negation branch untested (finding #2). Integration test for `% 0` omits span/hint assertion (finding #3). Otherwise: all task behaviors have unit+integration coverage; `[Theory]` used for multi-case scenarios; golden tests cover all 10 new examples; TDD commit pattern followed (RED → GREEN → REFACTOR visible in git log). |

## Test Coverage
- Coverage: 92.3% (well above 80% minimum)
- Missing coverage from this slice: `EvaluateUnary` ScalarValue branch (line 33–34), `NegateInteger` overflow path (lines 48–50 — not practically reachable in P1-002 without let-bindings or negative integer literals), non-integer `Power` path (lines 167–168 — reachable via `(5/2)^2` but no test added).
- The most actionable uncovered branch is the ScalarValue negation (finding #2): it is reachable with P1-002 operators alone and the code explicitly handles it.

## Summary

The implementation is correct, well-structured, and the happy-path behavior is thoroughly verified by unit, golden, and integration tests. Two medium-severity issues prevent a PASS: a stale doc comment on `TokenKind` and a missing test for the reachable ScalarValue negation path. One low-severity issue (incomplete integration assertions for `% 0` span/hint) is a consistency gap with the analogous division test.
