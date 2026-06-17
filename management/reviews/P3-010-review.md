# Code Review: P3-010

**Task:** Higher-order: map and filter (lambda + named function + underscore)
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-010-map-filter

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Spec Compliance | `src/Calc.Core/Evaluation/Evaluator.cs` | 763–771 | Spec §1578 explicitly lists `map` (and `cos`, `sin`, etc.) as built-in function names that produce a shadow warning when overridden: "Built-in function names (`sin`, `cos`, `map`, etc.) are not reserved — they can be shadowed by user bindings, though doing so produces a warning." Currently `let map x = x * 2` produces no warning because `WarnIfShadowsBuiltin` only checks `BuiltinFunctions.IsBuiltin`, and `map`/`filter` are intentionally excluded from `BuiltinFunctions`. The plan justifies this as out-of-scope but mischaracterizes spec §1578 as "referencing only built-in function names" when it explicitly names `map` in its example. | Add `HigherOrderFunctions.IsHigherOrder(name)` as a second condition in `WarnIfShadowsBuiltin` (or extract a broader `IsKnownFunctionName` helper covering both registries), so shadowing `map`/`filter` emits the warning the spec requires. Add a test asserting the warning is emitted. |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | 1790–1848 | Three code paths in `ApplyCallable` (Evaluator.cs) have no unit test coverage: (a) lines 729–731 — named-function with body statements (inner `let` bindings): triggered by e.g. `let f x = let y = x*2; y+1; map f [1,2,3]`; (b) lines 735–737 — `CalcError` thrown inside the called function's body, wrapped with a `CallFrame`: triggered by e.g. `let bad x = 1/0; map bad [1,2,3]`; (c) lines 750–753 — `default` arm (an identifier bound to a non-function value passed as the function argument): triggered by e.g. `let x = 5; map x [1,2,3]`. All three are meaningful paths with distinct observable behavior. | Add three tests: `Evaluate_MapNamedFunctionWithBodyStatements_ProducesExpected` (`let f x = let y = x*2; y+1; map f [1,2,3]` → `[3, 5, 7]`), `Evaluate_MapNamedFunctionBodyThrows_WrapsCallFrame` (`let bad x = 1/0; map bad [1,2,3]` → `CalcError` whose message contains `"bad"`), and `Evaluate_MapNonFunctionIdentifier_RaisesType` (`let x = 5; map x [1,2,3]` → `ErrorKind.Type`). |
| 3 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | 1790–1848 | The arity-guard in `EvaluateHigherOrder` (lines 604–608), which fires when `map` or `filter` is called with only 1 argument (e.g. `map (_ * 2)` without a collection), is reachable at runtime (confirmed: `map (_ * 2)` exits 3 with `Error[arity]`) but has no unit or integration test covering it. | Add a unit test `Evaluate_MapMissingCollection_RaisesArity` (`map (_ * 2)` → `ErrorKind.Arity`) or an integration test asserting exit code 3 and `Error[arity]` in stderr. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All five findings from iteration 1 are fixed: `ApplyCallable` now raises `ErrorKind.Undefined` for unknown identifiers, `BuildUndefinedError` includes `HigherOrderFunctions.Names`. Type/Arity/Undefined errors all use `CalcError` with correct `ErrorKind`, `SourceSpan`, and helpful hints. |
| Input Validation | PASS | `EvaluateHigherOrder` checks arg count (2 required); `EvalMap`/`EvalFilter` validate collection type; `ApplyCallable` checks lambda arity and named-function arity. Empty vectors and matrices handled correctly. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. `HigherOrderFunctions` has XML docs on all public members. New private methods (all `private CalcValue`) do not require XML docs. No stuttering. |
| Code Organization | PASS | `HigherOrderFunctions` is in `Calc.Core.Functions` with zero I/O dependency. Dependency flow respected. `HeadIsHigherOrder` and all evaluator helpers are `private`. `All` field is `IReadOnlySet<string>` (immutable). |
| Correctness | PASS | All 8 task behaviors correct and verified: arrow lambda, underscore, named function, matrix element-wise, empty result, filter non-boolean predicate, arity-2 lambda, arity-2 named function. `decimal` used throughout. |
| Test Quality | FAIL | Three uncovered code paths in `ApplyCallable` (named-fn body statements, call-frame wrapping, non-function identifier `default` arm) and the `EvaluateHigherOrder` arity guard lack tests. |

## Previously Verified Fixes (Iteration 1 → Iteration 2)

All 5 findings from the iteration 1 review are confirmed fixed:

| # (iter 1) | Severity | Status | Evidence |
|------------|----------|--------|---------|
| 1 | High | Fixed | `ApplyCallable` now has `case Identifier id when !env.TryLookup(id.Name, out _):` that calls `BuildUndefinedError`; `map nope [1,2,3]` produces `Error[undefined]` |
| 2 | Medium | Fixed | `BuildUndefinedError` at line 790 now chains `.Concat(HigherOrderFunctions.Names)`; `map mapp [1,2,3]` suggests `'map'` |
| 3 | Medium | Fixed | `Evaluate_MapNamedFunctionArityTwo_RaisesArity` added (line 1808) |
| 4 | Low | Fixed | `InlineData("filter (_ > 0) []", "[]")` added to `Evaluate_HigherOrder_ProducesExpected` (line 1797) |
| 5 | Low | Fixed | `Evaluate_MapUnknownIdentifier_RaisesUndefined` and `Evaluate_MapMisspelledIdentifier_SuggestsMap` added (lines 1837–1847) |

## Test Coverage
- Coverage: 94.5% (CI-reported, above 80% minimum)
- Missing coverage areas (in Evaluator.cs `ApplyCallable`):
  - Lines 729–731: named-function body-statement loop (inner `let` bindings inside applied fn)
  - Lines 735–737: `CalcError` catch/re-throw with `CallFrame` wrapping inside named-fn application
  - Lines 750–753: `default` arm (non-function identifier or non-lambda/identifier expression as fn arg)
  - Lines 604–608: `EvaluateHigherOrder` arity guard (map/filter with fewer than 2 args)

## Summary

The iteration 1 improvements are complete and correct: all 5 previously identified findings are verified fixed. The implementation is architecturally sound and all 8 task behaviors are correct. Three new Low-severity test gaps remain: uncovered code paths in `ApplyCallable` (named-function body statements, call-frame error wrapping, and the default arm for non-function identifiers), and the `EvaluateHigherOrder` arity guard. Additionally, spec §1578 explicitly names `map` in its list of built-in function names that should produce a shadow warning — the current code omits this warning for higher-order names, which is a Low-severity spec compliance gap.
