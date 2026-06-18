# Code Review: P3-004

**Task:** Construction functions: zeros, ones, identity, linspace
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-004-construction-functions

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | `identity 0` edge case not tested. The plan explicitly notes "identity 0 → empty 0×0 MatrixValue, prints []" as an edge case and the existing code handles it correctly (returns `[]`), but there is no test for it. CLAUDE.md mandates checking "Boundary conditions: single-element vectors, 1×1 matrices." A 0×0 matrix is the minimal boundary. | Add `[InlineData("identity 0", "[]")]` to `Run_Construction_ProducesExpected`. |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | Domain error test for `ones 2.5` (fractional count) is absent. The other three construction functions each have a fractional-count Domain test (`zeros 2.5`, `linspace 0 1 2.5`, `identity 2.5`) but `ones` only has a negative-integer test (`ones -3`). The code path is the same (`ToVectorCount → ToNonNegativeInteger`), so this cannot hide a bug today, but the asymmetric coverage is a gap. | Add `[InlineData("ones 2.5")]` to `Run_ConstructionBadCount_RaisesDomain`. |
| 3 | Low | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | No FsCheck property tests for construction invariants. CLAUDE.md asks "Where an identity holds (commutativity, round-trip conversion), is there a property test (FsCheck)?" Construction functions have clear size invariants: `length(zeros n) == n` for any valid `n`, `length(ones n) == n`, `length(linspace a b n) == n`, and the endpoint identity `linspace a b 2 = [a, b]` for any `a`, `b`. These are exercised only by fixed table rows. | Add at least one `[Property]` test in `BuiltinFunctionPropertyTests` for a construction invariant, e.g. `Linspace_LengthEqualsCount(int n)` using `NonNegativeInt` from FsCheck. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All CalcErrors carry correct ErrorKind, SourceSpan, and Hint. Domain errors from `ToNonNegativeInteger` include the function name and the bad value. Overflow errors include the limit. No bare exceptions for user-facing failures. |
| Input Validation | PASS | Negative counts → Domain; fractional counts → Domain; over-limit counts → Overflow; empty/zero count → valid (returns `[]`). All paths verified by unit tests and confirmed at the CLI. |
| Naming | PASS | PascalCase methods (`Zeros`, `Ones`, `FilledVector`, `Identity`, `Linspace`, `ToVectorCount`), `camelCase` locals/params. Private constants `MaxVectorElements`, `MaxMatrixDimension` follow naming conventions. XML doc comments on all non-trivial private methods. |
| Code Organization | PASS | All logic stays in `Calc.Core.Functions.BuiltinFunctions`. No I/O or console dependencies. Dependency flow unchanged. Existing helpers (`ToNonNegativeInteger`, `ToDecimal`, `FromDecimal`) reused appropriately. |
| Correctness | PASS | `linspace` uses exact `decimal` arithmetic throughout, so endpoints re-tighten correctly (no floating-point endpoint drift). `FromDecimal` re-tightens whole-valued endpoints to `IntegerValue` (e.g. `linspace 0 1 5` → `[0, 0.25, 0.5, 0.75, 1]` not `[0.0, ..., 1.0]`). `identity 0` produces an empty 0×0 matrix without crash. `(int)n` cast in `ImmutableArray.CreateBuilder` is safe because counts are bounded to 1,000,000 and 1,000 respectively (both fit in `int`). `stepDenominator = n - 1` is type `long`; arithmetic in linspace loop correctly promotes to `decimal` via C# implicit widening. |
| Test Quality | FAIL | Happy-path table-driven tests, domain-error tests, overflow tests, info-metadata tests, golden tests (6 cases), and integration tests (4 happy + 2 error + help) all present. Two gaps: `identity 0` untested and `ones 2.5` fractional domain case absent. No FsCheck property test for construction invariants. |

## Test Coverage
- Coverage (Calc.Core): 95.05% line / 87.83% branch (gate threshold: 80%)
- Coverage (BuiltinFunctions.cs): 99.67% line / 97.57% branch
- Missing coverage: `identity 0` path (0-row loop body never executed by tests)

## Summary

The implementation is correct and well-structured. All required behaviors from the task YAML pass, the observables match the spec, error handling is solid with proper `CalcError` types and hints, and the `decimal`-arithmetic endpoint re-tightening works exactly as designed. The three findings are all test quality gaps — one untested edge case (`identity 0`), one asymmetric domain-error coverage gap (`ones 2.5`), and the absence of FsCheck property tests for construction invariants — none of which hide bugs in the current code.
