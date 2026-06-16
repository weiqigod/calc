# Code Review: P1-017 (Iteration 2)

**Task:** String literals with equality-only semantics
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-017-string-literals

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | ~450 | `"a" + NaN` returns `NaN` (exit 0) instead of `Error[type]` (exit 3). The NaN dominance check (`if (left is NaNValue || right is NaNValue) return new NaNValue()`) runs **before** any string type guard in `EvaluateBinary`. The spec (§12 "String Literals") says "Arithmetic: `Error[type]` — strings cannot participate in arithmetic" with no exception for NaN operands. Verified: `dotnet run --project src/Calc.Cli -- -e '"a" + NaN'` prints `NaN` and exits 0. Same for `NaN - "a"`, `NaN * "a"`. | Move the string operand check **before** the NaN propagation guard in `EvaluateBinary`. If either operand is a `StringValue`, call `ToDecimalOperand` (or an equivalent guard) to surface `ErrorKind.Type` before the NaN short-circuit fires. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | One Critical finding: `"a" + NaN` / `NaN * "a"` etc. bypass the string type check via the NaN dominance guard and silently return `NaN` instead of `Error[type]`. All other error paths (`ToDecimalOperand`, `ToComparable`, `ToComplex`, unary `Negate`) correctly raise `CalcError`. |
| Input Validation | PASS | Empty string handled. Unterminated string raises `ErrorKind.Parse`. `null` not reachable. Cross-type equality, ordering, arithmetic (non-NaN operands) all raise `ErrorKind.Type` with hints. |
| Naming | PASS | `StringValue`, `StringLiteral` follow `PascalCase`. XML doc comments on both new public types. `String` token kind is documented. All three previous iteration-1 doc/naming findings were fixed. |
| Code Organization | PASS | `Calc.Core` has no I/O or console dependencies. Dependency flow respected. `sealed record`s, immutable collections. No unused usings or members. |
| Correctness | FAIL | The NaN+string interaction bypasses the string type guard (see finding #1). All other correctness aspects pass: string equality uses `StringComparison.Ordinal`, string arm placed before boolean/complex arms in `EvaluateRelational`, `decimal` used throughout. |
| Test Quality | PASS | All three iteration-1 test-quality findings resolved: `>=` ordering case added, stderr assertion added to success-path integration test. The NaN+string gap (`"a" + NaN` is not tested as a type error) is a consequence of finding #1; a test should be added when the bug is fixed. |

## Test Coverage
- Coverage: 94.7% (above 80% threshold)
- Missing coverage: `"a" + NaN`, `NaN * "a"` and similar NaN-plus-string arithmetic cases — currently untested because the behaviour is wrong (returns `NaN` instead of raising `ErrorKind.Type`)

## Summary

The three Low findings from iteration 1 were fully resolved. However, a Critical correctness bug was found during this review: mixing a `StringValue` with a `NaN` operand in any arithmetic operator silently returns `NaN` instead of raising `Error[type]`. This is a spec violation (§12 says strings cannot participate in arithmetic, with no NaN exception). The fix is to add a string operand guard before the NaN propagation short-circuit in `EvaluateBinary`, plus a test covering `"a" + NaN` and symmetric cases.
