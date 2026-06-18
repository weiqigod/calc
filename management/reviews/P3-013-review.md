# Code Review: P3-013

**Task:** Collection ops: sort, unique, zip, flatten, contains
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-013-collection-ops-sort-unique-zip-flatten-contains

## Verdict: PASS

## Findings

No findings. All three issues from Review 1 are correctly resolved:

| Prior # | Severity | Finding | Resolution |
|---------|----------|---------|------------|
| 1 | Critical | `sort [NaN]` (single-element NaN) returned `[NaN]` instead of raising Domain, because `Length <= 1` early-return came before the `ContainsNaN` guard | Fixed: `ContainsNaN` guard (line 1237) now executes unconditionally before the `Length <= 1` early-return (line 1245). `sort [NaN]` now raises `ErrorKind.Domain`. |
| 2 | High | `Sort_VectorWithNaN_RaisesDomain` only covered `sort [1, NaN, 2]`; `sort [NaN]` was untested | Fixed: The `[Fact]` was converted to a `[Theory]` with two `[InlineData]` cases — the original multi-element case and the new `sort [NaN]` single-element case. |
| 3 | Low | `CollectionOps2_WrongArity_RaisesArity` was missing `unique [1] [2]` | Fixed: `[InlineData("unique [1] [2]")]` added to the theory. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with the correct `ErrorKind` (`Domain` for NaN sort, `DimensionMismatch` for unequal zip, `Type` for non-vector, `Arity` for wrong arg count), `SourceSpan`, and `hint` where helpful. No bare exceptions for user-facing failures. |
| Input Validation | PASS | Empty vector (`sort []`, `unique []`, `zip [] []`, `flatten []`, `contains [] x`) all handled correctly. NaN guard in `sort` runs before any early-return. Wrong arity caught by `Unary`/`Binary` adapters. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. XML doc comments on all new private methods (`Sort`, `Unique`, `Zip`, `Flatten`, `Contains`, `ElementsEqual`). No stuttering. |
| Code Organization | PASS | All code in `src/Calc.Core/Functions/BuiltinFunctions.cs` — zero I/O or console dependencies. `Calc.Core` boundary intact. `ImmutableArray<T>` used throughout; `v with { Elements = sorted }` correctly preserves the `Unit` property from the base `CalcValue` record. |
| Correctness | PASS | `Sort` NaN guard now precedes the short-circuit. `sort` uses stable `OrderBy`. `unique` preserves first-occurrence order. `zip` produces a correct N×2 `MatrixValue`. `flatten` handles both matrix (already row-major) and vector-of-vectors. `contains`/`unique` numeric equality via `ElementsEqual` correctly compares `IntegerValue` and `ScalarValue` by decimal magnitude (`contains [1,2,3] 2.0 → true`). |
| Test Quality | PASS | All task YAML behaviors covered. Theory tests for happy paths, empty inputs, type errors, arity errors, and NaN. `sort [NaN]` (single-element NaN) specifically tested. `unique [1] [2]` arity case present. Golden corpus entries in `docs/golden/examples.md` and regenerated TSV. Integration tests exercise all five ops against the real binary (sort, unique, zip, flatten, contains) plus zip unequal-length error (exit 3, `Error[dimension-mismatch]` on stderr). REPL and CLI `:help`/`--help` assertions verify all five names appear. |

## Test Coverage

- Coverage: 95.1% (well above 80% minimum)
- Missing coverage: none identified

## Summary

All three findings from Review 1 are correctly addressed. The critical correctness bug (NaN guard ordering in `Sort`) is fixed — `ContainsNaN` now runs unconditionally before the `Length <= 1` early-return, so `sort [NaN]` raises `ErrorKind.Domain` for all input sizes. The test suite covers the single-element NaN boundary and the `unique` arity edge case. The implementation is structurally sound, spec-compliant, and complete.
