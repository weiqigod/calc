# Code Review: P1-020

**Task:** Multi-line function bodies with local bindings and conditionals
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-020-multiline-function-bodies

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Code Organization | `src/Calc.Core/Parsing/Parser.cs` | 399–403 | `Peek(int offset)` method is declared but never called anywhere in the parser — zero-coverage dead code (`line-rate=0.0`). It was superseded by `NextNonNewlineIsIndent()` but not removed. | Delete the `Peek(int offset)` private method. |
| 2 | Medium | Code Organization | `src/Calc.Core/Evaluation/Evaluator.cs` | 67–73, 86–93 | `EvaluateStatement` still performs two inline `ans` checks instead of calling the new `GuardName` helper. The plan explicitly stated "refactor the two existing inline `ans` checks to call it." The inline checks and `GuardName` can silently drift apart (e.g. if the hint text changes, only one site gets updated). | Replace the two inline guards in `EvaluateStatement` with `GuardName(def.Name, def.Span)` and `GuardName(binding.Name, binding.Span)`, matching `EvaluateBodyStatement`. |
| 3 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | No test for `let ans x = x` (top-level `FunctionDefinition` named `ans`). Lines 67–72 of `Evaluator.cs` are uncovered. The path is correct in implementation but untested. | Add `EvaluateProgram_FunctionDefNamedAns_ThrowsReservedWord`: `Assert.Throws<CalcError>(() => EvaluateAll("let ans x = x"))` and verify `error.Kind == ErrorKind.ReservedWord`. |
| 4 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | No test for a nested `FunctionDefinition` named `ans` inside a multi-line body (`let f x =\n    let ans z = z\n    z + 1`). `GuardName` handles both LetBinding and FunctionDefinition cases in `EvaluateBodyStatement`, but only the LetBinding arm is tested (line 584). | Add `EvaluateProgram_NestedFunctionDefAns_ThrowsReservedWord` to exercise `GuardName` via the `FunctionDefinition` arm of `EvaluateBodyStatement`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with correct `ErrorKind` throughout; call-frame stamping is innermost-wins; argument errors correctly excluded from frame. `WithCallSite` preserves kind/span/hint. |
| Input Validation | PASS | `null`-safe (NRT enabled, no `!` suppressions); empty programs, zero divisors, undefined names all handled with correct `CalcError`. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. No stuttering. XML doc on all public/new types and members. `CallFrame`, `FunctionBody`, `GuardName` all follow conventions. |
| Code Organization | FAIL | `Peek(int offset)` is dead code (finding #1). `EvaluateStatement` duplicates the `ans` guard instead of calling `GuardName` (finding #2). `Calc.Core` has no I/O dependencies; dependency flow is correct. |
| Correctness | PASS | Behaviors 1–6 all implemented correctly. Nested def scoping via immutable environment child is sound. Call-frame innermost-wins logic is correct. `FunctionBody.Statements` rename is compiler-enforced; all call sites updated. `decimal` used throughout. |
| Test Quality | FAIL | Parser tests (3 new), evaluator tests (6 new), error-formatter tests (4 new), integration tests (4 new) all present and well-structured. Golden corpus updated. Two low-severity gaps noted (findings #3 and #4): top-level FunctionDefinition named `ans` untested; nested FunctionDefinition named `ans` in body untested. |

## Test Coverage

- Overall coverage: **94.6%** (well above 80% threshold)
- `ErrorFormatter.cs`: 100%
- `CallFrame.cs`: 100%
- `FunctionBody.cs`: 100%
- `GuardName` method: 100%
- `EvaluateBodyStatement`: 81.8% — the `_ => throw InvalidOperationException` arm is intentionally unreachable (programmer-bug guard); acceptable.
- `Parser.Peek`: 0% — dead code, should be removed (finding #1).
- Lines 67–72 in `Evaluator.EvaluateStatement`: 0% — the top-level `FunctionDefinition` named `ans` guard (finding #3).

## Summary

The core implementation is correct and well-engineered: nested local function definitions are scoped correctly via the immutable environment, the call-frame stamping matches the spec exactly (innermost frame wins, arguments excluded), and the `FunctionBody.Statements` rename is clean and compiler-enforced. Two medium-severity issues prevent a PASS: dead code (`Peek` in Parser) and a DRY violation (the plan's intended refactoring of inline `ans` guards to `GuardName` was not completed). Two low-severity test gaps round out the findings. No functional bugs were found.
