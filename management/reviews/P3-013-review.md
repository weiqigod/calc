# Code Review: P3-013

**Task:** Collection ops: sort, unique, zip, flatten, contains
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-013-collection-ops-sort-unique-zip-flatten-contains

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | Critical | Correctness | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 1234 | `Sort` returns early for `Length <= 1` *before* the `ContainsNaN` guard, so `sort [NaN]` (single-element NaN vector) silently returns `[NaN]` instead of raising `ErrorKind.Domain`. The behaviour is inconsistent: `sort [1, NaN, 2]` (3 elements) correctly raises Domain, but `sort [NaN]` (1 element) does not. The CHANGELOG and XML doc both promise "a NaN element raises `Error[domain]`" without any single-element exception. | Move the `ContainsNaN` check before the `Length <= 1` early-return (or restructure: check NaN first unconditionally, then return early only for `Length == 0 \|\| Length == 1 && !ContainsNaN`). The simplest fix is: swap the two guards so `ContainsNaN` runs first, then the `Length <= 1` short-circuit. |
| 2 | High | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | 1273–1275 | `Sort_VectorWithNaN_RaisesDomain` only covers the multi-element case `sort [1, NaN, 2]`. The single-NaN case `sort [NaN]` is untested and the bug in finding #1 would have been caught by it. | Add `[InlineData("sort [NaN]")]` to the `Sort_VectorWithNaN_RaisesDomain` test (or a separate fact for the single-element case) to cover the boundary. |
| 3 | Low | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | 1285–1291 | `CollectionOps2_WrongArity_RaisesArity` covers wrong-arity for `sort`, `zip`, `contains`, and `flatten` but omits `unique [1] [2]` (two arguments to a unary). All other unary ops in P3-012 and P3-013 have their own wrong-arity case; `unique` should too for completeness. | Add `[InlineData("unique [1] [2]")]` to the `CollectionOps2_WrongArity_RaisesArity` theory. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Finding #1: NaN guard order produces inconsistent Domain behaviour for single-element sort. All other error paths (`RequireVector` → Type, arity adapters → Arity, zip length → DimensionMismatch) are correctly implemented with `CalcError` + `ErrorKind` + `SourceSpan` + hints. |
| Input Validation | PASS | Empty vector, zero-length zip, non-vector arguments, wrong-arity all handled correctly (modulo the NaN ordering bug). |
| Naming | PASS | PascalCase types/members, camelCase locals, XML doc comments on all new private methods, no stuttering. |
| Code Organization | PASS | All code in `BuiltinFunctions.cs`; zero I/O dependencies; one-way dependency flow respected; `ImmutableArray` used throughout. |
| Correctness | FAIL | Finding #1: `sort [NaN]` wrong result. All other observable paths (`unique`, `zip`, `flatten`, `contains`) are correct, including integer/float numeric equality in `ElementsEqual` (`contains [1,2,3] 2.0` → `true`), first-occurrence `unique`, row-major `flatten` for both matrix and vector-of-vectors, N×2 zip matrix. |
| Test Quality | FAIL | Finding #2 (critical gap) + Finding #3 (minor gap). All task YAML behaviors are covered except the single-NaN sort case. Golden corpus, integration tests, and `:help` / `--help` assertions are all present and complete. |

## Test Coverage

- Coverage: 95.1% (project-wide, well above 80% minimum)
- Missing coverage: `sort [NaN]` single-element path (the `Length <= 1` early-return masks it)

## Summary

The implementation is structurally sound and largely correct: five collection builtins are properly registered, help text updated in both REPL and CLI, golden corpus added, and integration tests exercise the real binary for all five ops. The one concrete correctness bug is the ordering of the NaN guard in `Sort`: the `Length <= 1` early-return comes before `ContainsNaN`, so a single-element NaN vector passes through silently instead of raising `ErrorKind.Domain`. This contradicts the stated semantics ("a NaN element raises `Error[domain]`") and is an easy fix — swap the two guard checks. The missing test for `sort [NaN]` (single-element) and the absent `unique [1] [2]` arity case should also be added.
