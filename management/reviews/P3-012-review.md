# Code Review: P3-012

**Task:** Collection ops: length, first, last, reverse, take, drop
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-012-collection-ops-first-last-reverse-take-drop

## Verdict: PASS

## Findings

No findings. All four issues from the previous review have been resolved and verified:

| Previous # | Severity | Finding (prior review) | Status |
|------------|----------|------------------------|--------|
| 1 | Medium | `RequireVector` hint for `take`/`drop` omitted the count argument | Fixed: `hint` parameter added to `RequireVector`; `Take` passes `"take is defined for vectors with a count, e.g. take 3 [1, 2, 3]"` and `Drop` similarly. Verified with `take 1 5` → hint correctly shows count-argument form. |
| 2 | Low | Task YAML behavior #7 used `take -1 [1,2,3]` (bare, parses as index) | Fixed: updated to `take (-1) [1,2,3]` in `management/tasks/P3-012.yaml`. |
| 3 | Low | Missing `Cli_LastEmpty_WritesEmptyCollectionExit3` integration test | Fixed: test added at `CliTests.cs:2245`; passes. |
| 4 | Low | No test for vector-unit preservation on `take`/`drop`/`reverse` | Fixed: `TakeDropReverse_PreservesVectorUnit` `[Theory]` added at `BuiltinFunctionsTests.cs:1198–1203`, covering `take 2 [1,2,3] cm`, `drop 1 [1,2,3] cm`, `reverse [1,2,3] cm`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All five ops raise `CalcError` with the correct `ErrorKind` and a `SourceSpan`. `first`/`last` on empty → `EmptyCollection` with message. `take`/`drop` negative or fractional count → `Domain` with message naming the value. Non-vector argument → `Type` with actionable hint (binary ops now include the count argument in their hint). No bare exceptions, no swallowed errors. |
| Input Validation | PASS | Empty vector, zero count, count > length (clamped), fractional count, negative count, boolean/scalar/matrix argument, NaN elements — all handled and tested. |
| Naming | PASS | `PascalCase` for methods (`First`, `Last`, `Reverse`, `Take`, `Drop`, `VectorSlice`, `ToCount`), `camelCase` for locals. XML doc comments on all five implementations plus helpers. No stuttering. |
| Code Organization | PASS | `Calc.Core` has no I/O or console dependencies. New functions are grouped in a named P3-012 region within `BuiltinFunctions.cs`. `VectorSlice` and `ToCount` are private helpers with appropriate scope. Dependency flow respected. |
| Correctness | PASS | `Take` uses `VectorSlice(0, k)`, `Drop` uses `VectorSlice(k, len-k)`. `(int)Math.Min(n, v.Elements.Length)` safely bounds the cast because `Math.Min` clamps to `Length` (an `int`). `v with { Elements = ... }` preserves vector unit on `reverse`/`take`/`drop`. `first`/`last` return the original element (type and unit preserved). NaN propagates transparently. `d != Math.Truncate(d)` for decimal is correct and consistent with `round`'s existing use of the same idiom at line 456. |
| Test Quality | PASS | All task behaviors covered at unit level (BuiltinFunctionsTests) and integration level (CliTests). Golden corpus has 9 entries for P3-012 ops. Arity, type, domain, empty-collection error paths all covered. Vector-unit preservation covered. Init-idiom covered. REPL `:help` asserted. |

## Test Coverage
- Coverage: 95.1% (min 80%) — PASS
- All 2,517 tests pass (1768 Core + 388 Integration + 279 Golden + 73 Repl + 9 IO)
- 12 P3-012-specific integration tests pass
- 14 P3-012 `CollectionOps` unit tests + 6 `FirstLast` + 3 `TakeDropReverse` tests pass

## Summary

The implementation is correct, complete, and well-tested. All five operations (`first`, `last`, `reverse`, `take`, `drop`) produce correct results across the full edge-case space: empty vectors, clamping, NaN flow-through, large counts, unit preservation at both element and vector level, matrix/scalar/boolean rejection, fractional and negative count rejection. The four findings from the previous review are all verified fixed — most notably, the `take`/`drop` error hints now correctly show the two-argument signature so users following the hint don't immediately hit an arity error.
