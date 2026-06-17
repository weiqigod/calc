# Code Review: P3-010

**Task:** Higher-order: map and filter (lambda + named function + underscore)
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-010-map-filter

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness / Error Handling | `src/Calc.Core/Evaluation/Evaluator.cs` | 740–745 | `ApplyCallable`'s `default` arm fires for both "identifier is not in scope" and "identifier is bound to a non-function value", both producing `ErrorKind.Type`. When the identifier is unknown, the user receives `Error[type]: the first argument to map/filter must be a function or lambda` — but the correct error is `ErrorKind.Undefined` (the name is simply not defined). Example: `map undefined_func [1, 2, 3]` → `Error[type]` (actual); should be `Error[undefined]`. | Split the `Identifier` arm into two guarded cases: (a) `case Identifier id when env.TryLookup(id.Name, out var bound) && bound is Types.FunctionValue calledFn:` (already present); (b) `case Identifier id when !env.TryLookup(id.Name, out _):` → call `BuildUndefinedError(id.Name, span, env)` for a proper Undefined error with did-you-mean. The current `default:` arm is then only reached for the non-function-value case (Type error is correct there). |
| 2 | Medium | Error Handling | `src/Calc.Core/Evaluation/Evaluator.cs` | 775–779 | `BuildUndefinedError` assembles did-you-mean candidates from `env.BoundNames`, `Constants.Names`, and `BuiltinFunctions.Names` but omits `HigherOrderFunctions.Names`. A typo like `mao` or `filetr` will not suggest `map` or `filter` even though they are recognized names. | Add `.Concat(HigherOrderFunctions.Names)` to the candidate sequence in `BuildUndefinedError`. |
| 3 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | 1790–1828 | Behavior 8 in the task YAML covers "arity-2 lambda → Arity error". There is a separate code path in `ApplyCallable` for arity-2 *named* functions (`calledFn.Parameters.Length != 1` check at line 716). This path is exercised by the real binary (`let add x y = x + y; map add [1, 2, 3]` raises `ErrorKind.Arity`), but no unit test covers it. The named-function arity path is distinct from the lambda arity path. | Add a test: `Evaluate_MapArityTwoNamedFunction_RaisesArity` — `let add x y = x + y; map add [1, 2, 3]` should throw `CalcError` with `ErrorKind.Arity`. |
| 4 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | 1790–1828 | No test covers `filter` applied to an empty input vector (e.g., `filter (_ > 0) []` → `[]`). The `Evaluate_MapEmptyVector_ReturnsEmpty` test covers `map`, but `filter` on empty input exercises the `foreach` over zero elements in `EvalFilter`. While the logic is trivially correct, it is an edge case the task mentions. | Add `Evaluate_FilterEmptyVector_ReturnsEmpty`: `filter (_ > 0) []` should produce `"[]"`. |
| 5 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | 1790–1828 | No test covers `map` or `filter` receiving an undefined identifier as the function argument (finding #1 above). Once finding #1 is fixed to raise `ErrorKind.Undefined`, this behavior should be locked in by a test. | Add `Evaluate_MapUndefinedFunctionName_RaisesUndefined`: `map undefined_fn [1, 2, 3]` should throw `CalcError` with `ErrorKind.Undefined`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | `ApplyCallable` raises `Type` for an unknown identifier that is simply undefined; should be `Undefined`. `BuildUndefinedError` omits higher-order names from did-you-mean candidates. |
| Input Validation | PASS | `EvaluateHigherOrder` checks arg count; `EvalMap` and `EvalFilter` validate collection type; `ApplyCallable` checks lambda and named-function arity. Edge cases (empty vector, NaN propagation, non-collection) handled correctly. |
| Naming | PASS | PascalCase types/members, camelCase locals, `private static readonly All` follows existing `BuiltinFunctions` convention. XML docs on all public members. No stuttering. |
| Code Organization | PASS | `HigherOrderFunctions` is in `Calc.Core.Functions`; zero I/O dependency. Dependency flow respected. `HeadIsHigherOrder` is `private static`. `All` field is `IReadOnlySet<string>` (immutable). |
| Correctness | FAIL | Undefined identifier argument to `map`/`filter` produces wrong `ErrorKind.Type` instead of `ErrorKind.Undefined`. All other behaviors (arrow lambda, underscore, named function, matrix element-wise, empty result, filter non-boolean predicate, arity-2 lambda) are correct and verified. `decimal` used throughout (no `double`). |
| Test Quality | FAIL | Named-function arity-2 path (distinct code path at line 716) is not unit tested. Empty `filter` input not covered. No test locking the (currently broken) undefined-name behavior. All 8 task behaviors have tests, but 2 code paths and the error-kind correctness issue are untested. |

## Test Coverage

- Coverage: 94.4% (CI-reported, above 80% minimum)
- Missing coverage areas:
  - `ApplyCallable`'s implicit "Identifier not in env → falls to default" branch (once fixed, the new `Undefined` arm needs a test)
  - Named-function arity-2 path in `ApplyCallable` (line 716–720)
  - `EvalFilter` on empty vector input

## Summary

The implementation is architecturally sound and all 8 task behaviors pass their tests. The parser fix (`HeadIsHigherOrder`), evaluator intercept, three callable-form dispatch, matrix element-wise support, and help-text additions are all correct. However, `ApplyCallable` produces the wrong `ErrorKind.Type` (instead of `ErrorKind.Undefined`) when the function argument is an identifier that is not bound in scope, and `BuildUndefinedError` omits `HigherOrderFunctions.Names` from did-you-mean candidates — both are error-handling correctness gaps. Three missing test cases accompany these issues.
