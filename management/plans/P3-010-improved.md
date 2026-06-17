# Improvement Report: P3-010 (Iteration 2)

**Task:** Higher-order: map and filter (lambda + named function + underscore)
**Date:** 2026-06-17
**Review:** management/reviews/P3-010-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | Spec §1578 explicitly names `map` in the list of built-in function names that should produce a shadow warning when overridden; `WarnIfShadowsBuiltin` only checked `BuiltinFunctions.IsBuiltin`, so `let map x = ...` emitted no warning | Added `|| HigherOrderFunctions.IsHigherOrder(name)` to `WarnIfShadowsBuiltin` in `Evaluator.cs`; added theory `EvaluateProgram_ShadowHigherOrderBuiltin_RecordsShadowWarning` covering both `map` and `filter` | ✓ tests pass |
| 2 | Low | Three `ApplyCallable` code paths lacked test coverage: (a) named-fn with body statements, (b) `CalcError` inside applied fn body wrapped with `CallFrame`, (c) `default` arm (identifier bound to non-function) | Added `Evaluate_MapNamedFunctionWithBodyStatements_ProducesExpected`, `Evaluate_MapNamedFunctionRaising_WrapsWithCallFrame`, `Evaluate_MapIdentifierBoundToNonFunction_RaisesType` | ✓ tests pass |
| 3 | Low | `EvaluateHigherOrder` arity guard (map/filter with < 2 arguments) had no test | Added `Evaluate_MapMissingCollection_RaisesArity` (`map (_ * 2)` → `ErrorKind.Arity`) | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.88% line (Calc.Core.Tests, up from 94.5%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 174a67a | fix(evaluation): warn when shadowing map/filter (spec §1578) | #1 |
| 94f2c5e | test(evaluation): cover uncovered ApplyCallable paths and arity guard (P3-010) | #2, #3 |

## Summary
3/3 findings resolved. 0 deferred.
