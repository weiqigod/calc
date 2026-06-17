# Improvement Report: P3-010

**Task:** Higher-order: map and filter (lambda + named function + underscore)
**Date:** 2026-06-17
**Review:** management/reviews/P3-010-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | `ApplyCallable` default arm incorrectly produced `ErrorKind.Type` for an unknown identifier (should be `ErrorKind.Undefined`) | Added a new `case Identifier id when !env.TryLookup(id.Name, out _):` arm before `default` that delegates to `BuildUndefinedError`, providing proper Undefined error with did-you-mean | ✓ tests pass |
| 2 | Medium | `BuildUndefinedError` omitted `HigherOrderFunctions.Names` from did-you-mean candidates | Added `.Concat(HigherOrderFunctions.Names)` to the candidate chain in `BuildUndefinedError`; typos like `mapp` now suggest `map` | ✓ tests pass |
| 3 | Medium | No unit test for the named-function arity-2 code path in `ApplyCallable` (line 716) | Added `Evaluate_MapNamedFunctionArityTwo_RaisesArity`: `let add x y = x + y; map add [1, 2, 3]` throws `ErrorKind.Arity` | ✓ tests pass |
| 4 | Low | No test for `filter` on empty input vector | Added `[InlineData("filter (_ > 0) []", "[]")]` to the `Evaluate_HigherOrder_ProducesExpected` theory | ✓ tests pass |
| 5 | Low | No test locking the undefined-identifier behavior (finding #1) | Added `Evaluate_MapUnknownIdentifier_RaisesUndefined` (checks `ErrorKind.Undefined`) and `Evaluate_MapMisspelledIdentifier_SuggestsMap` (checks suggestion is `"map"` for near-miss `mapp`) | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.5% (Calc.Core.Tests line coverage) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 5d21696 | fix(eval): correct error handling in ApplyCallable for P3-010 | #1, #2 |
| a603beb | test(eval): add missing coverage for P3-010 review findings | #3, #4, #5 |

## Summary
5/5 findings resolved. 0 deferred.
