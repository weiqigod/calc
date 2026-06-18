# Code Review: P3-012

**Task:** Collection ops: length, first, last, reverse, take, drop
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-012-collection-ops-first-last-reverse-take-drop

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | Medium | Error Handling / UX | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 1699–1702 | `RequireVector` generates a misleading hint for `take` and `drop`. When `take 1 5` or `drop 1 true` raises a type error, the hint reads `"take is defined for vectors, e.g. take [1, 2, 3]"` — omitting the required count argument. A user following the hint would type `take [1, 2, 3]` and get an arity error. The hint should reflect the two-argument signature. | Change the hint to read `$"{fn} is defined for vectors, e.g. {fn} [1, 2, 3]"` only for unary ops; for `take`/`drop` pass a custom hint to the `CalcError`, e.g. `"take is defined for vectors with a count, e.g. take 3 [1, 2, 3]"`. |
| 2 | Low | Spec Compliance | `management/tasks/P3-012.yaml` | behavior #7 | Task YAML behavior #7 states `"Given take -1 [1,2,3], when evaluated, then a CalcError with ErrorKind.Domain is raised"`. In practice, `take -1 [1, 2, 3]` (without parentheses) fails with a **parse error** (exit 2), not a domain error (exit 3), because the parser interprets `-1` as `take`'s count and then tries to index into the result with `[1, 2, 3]`. The correct form `take (-1) [1, 2, 3]` does raise Domain. The implementation is correct; the task YAML and (by extension, the `:help` text) mislead users who try the bare form. | Update task YAML behavior #7 to use `take (-1) [1,2,3]` (with parentheses). Optionally add a note to the `:help` text that negative counts require parentheses: `take (-n) v`. |
| 3 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 2235–2242 | Integration tests cover `first []` → empty-collection exit 3, but do not cover `last []`. Task behavior #3 states both raise `EmptyCollection`. The unit test covers both; the integration seam has a gap. | Add `Cli_LastEmpty_WritesEmptyCollectionExit3` matching the existing `Cli_FirstEmpty_*` pattern. |
| 4 | Low | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | ~1126 | No test for unit preservation of `take`, `drop`, or `reverse` on unit-bearing vectors (e.g., `take 2 [1, 2, 3] cm` → `[1, 2] cm`). `First_PreservesElementUnit` covers element units; the vector-unit case for the other ops is untested. The plan acknowledges this risk and the implementation is correct (verified manually), but the test gap leaves the unit-preservation contract unenforced. | Add `[InlineData("take 2 [1, 2, 3] cm", "[1, 2] cm")]` and `[InlineData("drop 1 [1, 2, 3] cm", "[2, 3] cm")]` to the happy-path Theory, or add a dedicated `TakeDropReverse_PreservesVectorUnit` Fact. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Finding #1: `RequireVector` hint is misleading for binary ops `take`/`drop`; it omits the count argument from the example, leading users toward an arity error when they follow the hint. All `CalcError` instances carry `ErrorKind` and `SourceSpan`; no swallowed exceptions. |
| Input Validation | PASS | Empty vector, zero count, count > length, fractional count, negative count, matrix/scalar/bool argument all handled and tested. `take 0 []` → `[]`, `drop 0 []` → `[]`, `take 99999999999999999 [1,2,3]` → `[1,2,3]` — all correct. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals. `VectorSlice`, `ToCount`, `RequireVector` follow convention. XML doc comments on all new private methods. No stuttering. |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies. New functions are in the P3-012 region of `BuiltinFunctions.cs`. `VectorSlice` helper is private and correctly scoped. Dependency flow respected. |
| Correctness | PASS | Slice bounds are correct: `Take` uses `VectorSlice(0, k)`, `Drop` uses `VectorSlice(k, len-k)`. `v with { Elements = ... }` pattern preserves vector unit. `first`/`last` return the original element (type and unit preserved). NaN flows through all ops transparently. Clamping via `Math.Min(n, v.Elements.Length)` is correct. `ToCount` fractional-integer check uses `d != Math.Truncate(d)` which is correct for decimal. |
| Test Quality | FAIL | Findings #3 and #4: integration gap for `last []`; no test for unit preservation on `take`/`drop`/`reverse`. |

## Test Coverage
- Coverage: 95.1% (min 80%) — PASS
- Missing coverage: `last []` at integration level (unit tests cover it); `take`/`drop`/`reverse` unit preservation for vector-level units.

## Summary

The implementation is functionally correct and well-structured. All five operations (`first`, `last`, `reverse`, `take`, `drop`) produce correct results across the full range of edge cases (empty vectors, clamping, NaN flow-through, large counts, unit preservation, matrix/scalar rejections). The pre-audit gate (CI) passes cleanly at 95.1% coverage. There are four findings: one Medium (misleading error hint for binary ops that inherits a unary-shaped hint from `RequireVector`), and three Low-severity issues (inaccurate task YAML behavior description, missing `last []` integration test, missing vector-unit preservation tests for `take`/`drop`/`reverse`). Per the all-or-nothing rule these must be addressed before the task is marked done.
