# Code Review: P3-010

**Task:** Higher-order: map and filter (lambda + named function + underscore)
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-010-map-filter

## Verdict: PASS

## Findings

No findings. Code meets all standards.

## Iteration 2 → Iteration 3: Fix Verification

All three findings from the iteration 2 review are confirmed fixed:

| # (iter 2) | Severity | Status | Evidence |
|------------|----------|--------|---------|
| 1 | Low | Fixed | `WarnIfShadowsBuiltin` (Evaluator.cs line 770) now checks `BuiltinFunctions.IsBuiltin(name) \|\| HigherOrderFunctions.IsHigherOrder(name)`; theory test `EvaluateProgram_ShadowHigherOrderBuiltin_RecordsShadowWarning` covers both `map` and `filter` (EvaluatorTests.cs line 977). |
| 2 | Low | Fixed | Three `ApplyCallable` path tests added: `Evaluate_MapNamedFunctionWithBodyStatements_ProducesExpected` (line 1868), `Evaluate_MapNamedFunctionRaising_WrapsWithCallFrame` (line 1874), `Evaluate_MapIdentifierBoundToNonFunction_RaisesType` (line 1883). |
| 3 | Low | Fixed | `Evaluate_MapMissingCollection_RaisesArity` test added (line 1862), asserting `ErrorKind.Arity` when `map (_ * 2)` is called without a collection argument. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All error paths use `CalcError` with correct `ErrorKind`, `SourceSpan`, and helpful hints. Undefined identifier arm uses `BuildUndefinedError` for did-you-mean. `InvalidOperationException` used only for the programmer-bug backstop in the name-switch default arm. No swallowed exceptions. |
| Input Validation | PASS | `EvaluateHigherOrder` checks arg count (exactly 2 required); `EvalMap`/`EvalFilter` validate collection type; `ApplyCallable` checks lambda arity and named-function arity. Empty vectors and matrices handled correctly. |
| Naming | PASS | PascalCase types/members, camelCase locals. `HigherOrderFunctions` has XML docs on all public members. Private evaluator helpers do not require XML docs. No stuttering. |
| Code Organization | PASS | `HigherOrderFunctions` is in `Calc.Core.Functions` with zero I/O dependency. Dependency flow respected. `HeadIsHigherOrder` and all evaluator helpers are `private`. `All` field is `IReadOnlySet<string>` backed by an immutable-at-startup `HashSet`. |
| Correctness | PASS | All 8 task behaviors correct and verified: arrow lambda, underscore, named function, matrix element-wise, empty result, filter non-boolean predicate, arity-2 lambda, arity-2 named function. `decimal` used throughout. Shadow warning for `map`/`filter` now emitted per spec §1578. |
| Test Quality | PASS | All code paths in `ApplyCallable` covered, including body-statement loop, `CallFrame` wrapping on error, and the default (non-function identifier) arm. `EvaluateHigherOrder` arity guard tested. Parser AST-shape tests for all three callable forms. Golden tests regenerated (6 rows). Integration tests cover happy paths, two error-exit-3 paths, and `--help` mentioning map/filter. |

## Test Coverage
- Coverage: 94.9% (CI-reported line coverage, above 80% minimum)
- No missing coverage areas identified in changed files.

## Summary

The implementation is architecturally sound: `HigherOrderFunctions` is a clean name-set registry; the parser extension (`HeadIsHigherOrder`) surgically fixes the bracket-argument parse failure; the evaluator intercepts `map`/`filter` before builtin dispatch while preserving user-binding shadowing semantics. All three iteration-2 findings are correctly resolved — the shadow warning for `map`/`filter` is now emitted per spec §1578, all `ApplyCallable` code paths have tests, and the arity guard has test coverage. CI passes cleanly with 94.9% line coverage.
