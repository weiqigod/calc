# Code Review: P2-001

**Task:** Unit foundation: dimension model, registry, and unit attachment parsing
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-001-unit-foundation

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.Core/Units/UnitDimension.cs` | 55–71 | `Pow(int exponent)` computes wrong `Scale` for negative exponents on units with `Scale ≠ 1`. The loop starts at `scale = Scale` and divides `|exponent| - 1` times, yielding `Scale / Scale^(|exponent|-1) = Scale^(2-|exponent|)` instead of `Scale^exponent = 1/Scale^|exponent|`. For `km.Pow(-1)` the result is Scale=1000 (should be 0.001); for `h.Pow(-2)` the result is Scale=1 (should be ~6.17e-9). Tests pass only because `Pow_NegativeExponent_NegatesComponents` uses Scale=1 (m) and checks only the exponent vector, not Scale. This will silently produce wrong conversion factors in P2-002/P2-004. | Fix the loop: for positive exponent start at 1 and multiply `exponent` times (`Scale^n`); for negative exponent start at 1 and divide `|exponent|` times (`1/Scale^|n|`). Alternatively: `Math.Pow((double)Scale, exponent)` cast back to decimal. Add a test: `Assert.Equal(0.001m, new UnitRegistry().Resolve("km")!.Value.Pow(-1).Scale)`. |
| 2 | Medium | Correctness | `src/Calc.Core/Parsing/Parser.cs` | 524–531 | `ParseUnitExpr` greedily consumes `*` and `/` tokens. This means `5 m * 3` produces `Error[parse] at col 7: expected a unit name` instead of evaluating `(5 m) * 3`. The `*` in arithmetic context after a unit is swallowed by the unit-expression loop, preventing any scalar multiplication of a unit-bearing value. The same issue applies to division: `5 m / 2` fails. Since unit arithmetic (P2-002) is not yet implemented, a user can't do `5 m * 3 m` either — but they also can't do dimensionally-unambiguous operations like `5 m * 3`. | After parsing the first `UnitAtom`, only consume a `*` or `/` token as a unit separator when the token *following* it is an `Identifier` (a potential unit name), not when it is a number or expression start. This lookahead avoids the ambiguity for the common arithmetic case without changing compound unit parsing for the cases tested here. |
| 3 | Low | Code Organization | `src/Calc.Core/Ast/UnitExpr.cs` | 12 | `UnitExpr` inherits from `Expr` and is therefore a legal node in the expression tree from the type system's perspective. The `Evaluate` switch in `Evaluator.cs` does not have an explicit arm for `UnitExpr`, falling through to the programmer-bug catch-all (`throw new InvalidOperationException(...)`). Unlike `LetBinding`, `Program`, and `FunctionDefinition` (which all have explicit guard arms), `UnitExpr` is silently unhandled. If ever emitted directly (e.g. by a future parse path), the error message will be generic. | Add an explicit guard arm in `Evaluate`: `UnitExpr => throw new InvalidOperationException("UnitExpr is an internal AST node and must only appear as UnitAttachment.Unit; it must not be evaluated directly")`. This mirrors the `LetBinding`/`Program` pattern and makes the contract explicit. |
| 4 | Low | Test Quality | `tests/Calc.Core.Tests/Units/UnitDimensionTests.cs` | — | No property tests (FsCheck) for `UnitDimension` algebra, despite CLAUDE.md requiring property tests for "unit algebra" and `Combine`/`Pow` being public, in-scope, and exercised by P2-001. Identities that should hold: `d.Combine(d.Pow(-1), -1)` is dimensionless, `d.Pow(n).Combine(d.Pow(m), 1)` = `d.Pow(n+m)`, Scale commutativity of `Combine`. These would have caught finding #1. | Add a `[Property]` test class (e.g. `UnitDimensionPropertyTests.cs`) with at least: (a) `d.Pow(0)` is dimensionless with Scale=1 for any generated dimension; (b) for non-zero scale, `d.Pow(n).Scale == d.Scale^n` for small integer `n` (using `Math.Pow`). |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError(ErrorKind.UnknownUnit, ...)` raised at the correct column; did-you-mean suggestion via Levenshtein for unknown units; no swallowed exceptions; parse errors use `ErrorKind.Parse`. |
| Input Validation | PASS | Null/empty inputs handled by existing parser infrastructure; unknown unit names raise `CalcError` with span; bare numbers produce `null` unit (dimensionless). All CLI observables produce correct output and exit codes. |
| Naming | PASS | `PascalCase` for types and members, `_camelCase` for private fields; no stuttering; XML doc comments on all public types and members; `IEnumerable<string>` surface minimal. |
| Code Organization | PASS | `Calc.Core` has zero I/O or console dependencies; `UnitRegistry`/`UnitDimension` are pure value types; dependency flow respected; `BindingPower.UnitAttachment` is `internal`. Minor concern: `UnitExpr : Expr` (finding #3) is an organization smell but not a boundary violation. |
| Correctness | FAIL | `UnitDimension.Pow` computes incorrect `Scale` for negative exponents on non-unit-scale units (finding #1). Grammar ambiguity causes arithmetic operations after unit attachment to fail with parse errors (finding #2). |
| Test Quality | FAIL | No property tests for unit algebra (finding #4). Existing test `Pow_NegativeExponent_NegatesComponents` does not assert `Scale`, masking finding #1. |

## Test Coverage
- Coverage: 94.8% (well above 80% minimum)
- Missing coverage: `Pow` with negative exponent on non-unit-scale units; `ParseUnitExpr` with arithmetic operators following unit attachment.

## Summary

The implementation delivers all stated P2-001 behaviors correctly and all tests pass at 94.8% coverage. However, `UnitDimension.Pow` has a subtle Scale computation bug for negative exponents on non-base-scale units (e.g. `km^-1`) that is not caught by the test suite because the only negative-exponent test uses Scale=1. Additionally, `ParseUnitExpr` greedily consumes `*`/`/` tokens in arithmetic context, making `5 m * 3` a parse error rather than evaluating correctly. Both issues will surface in P2-002 if not fixed now.
