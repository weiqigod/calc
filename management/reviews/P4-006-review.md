# Code Review: P4-006

**Task:** End-to-end data-analysis workflow: CSV load, annotate, convert, aggregate
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-006-data-analysis-workflow

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | The plan explicitly called for a `Convert_VectorWithNaN_PropagatesNaNElementwise` test. The implementation correctly passes NaN through in the `=>` vector arm (`e is NaNValue ? e : MakeDimensionlessElement(...)`), but there is no test asserting this. The edge case is called out in the plan's "Risks and Edge Cases" section as required and is referenced in the plan's test table (Step 2 tests). | Add `[Fact] public void Convert_VectorWithNaN_PropagatesNaNElementwise()` asserting `withUnit mV [4.98, NaN, 5.02] => V` yields `[0.00498, NaN, 0.00502] V`. |
| 2 | Medium | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | — | Behavior #6 ("Given the interactive REPL transcript in spec §11 ... when replayed, then the printed values match") is listed in the task YAML `behaviors` list and in the plan's Step 6. No REPL transcript integration test (`Cli_Repl_DataAnalysis_Transcript`) was written. The golden tests cover the workflow at the Session+IO layer but not the real binary with piped REPL input. | Add the REPL integration test sketched in the plan's Step 6: pipe `:load sample/readings.csv`, `mean voltage_mv`, `let voltage_mv = withUnit mV voltage_mv`, `mean voltage_mv`, `mean voltage_mv => V`, `:quit` and assert the three expected output strings appear. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures use `CalcError` with the correct `ErrorKind`. `withUnit` on a unit-bearing vector raises `AlreadyHasUnit`; dimensionless vector `=> V` raises `UnitMismatch`; incompatible-dimension vector raises `UnitMismatch`; nested `.calc` load inside an in-script `load` raises `UnsupportedFormat` with a helpful hint. No bare exceptions for expected failures. |
| Input Validation | PASS | Empty-vector handled (`withUnit mV []` → `[] mV`; `[] => V` → `[] V`). NaN pass-through is implemented in the conversion arm (even though not tested). Boolean/String/Complex/NaN sources still rejected from `withUnit`. Dimensionless vector still blocked from `=>`. |
| Naming | PASS | All public symbols follow .NET conventions. XML doc comments present on all new public methods (`WireImportResolver`). No stuttering or redundant qualifiers found. |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies. `WireImportResolver` is correctly placed on `ScriptLoader` (Calc.IO), not on Core. Dependency flow one-way. The shared `BuildImportResolver` factory in `ScriptLoader` is a clean extraction that eliminates the prior code-duplication risk. |
| Correctness | PASS | Core changes are correct: `withUnit` vector arm stamps `VectorValue.Unit` (shared-unit model); `=>` vector arm scales each element using `source.Scale / target.Scale` and passes NaN through, mirrors `NormalizeVectorUnits`. `round` unit-preservation re-attaches `args[0].Unit` after rounding the stripped magnitude. `decimal` used throughout (not `double`). The `WireImportResolver` / `BuildImportResolver` extraction is behaviour-preserving for the `Execute` path. Observable output (`0.005006 V` / `0.010018 A` / `0.4997 Ohm`) locked and verified by golden + integration tests. |
| Test Quality | FAIL | Two gaps: (1) NaN-in-vector-conversion propagation not tested despite being called out in the plan. (2) REPL transcript (behavior #6 from task YAML) has no integration test. All other behaviors and error paths are covered. |

## Test Coverage
- Coverage: 94.5% (above the 80% minimum)
- Missing coverage: NaN propagation through `=>` on a unit-bearing vector (implementation exists, test absent); REPL transcript path for the §11 workflow.

## Summary

The implementation is correct and well-structured: the three Core gaps (`withUnit` on vectors, `=>` elementwise on unit-bearing vectors, `round` unit-preservation) are fixed cleanly and the CLI `WireImportResolver` seam closes the in-script `load` resolver gap. Sample fixtures, golden tests, and real-binary integration tests are all present and the observable output is locked. However, two test gaps remain from the plan: a NaN-in-converted-vector propagation test (the code is correct, but there is no assertion) and a REPL transcript integration test for the task's behavior #6 (present in the YAML, present in the plan's Step 6, absent in the implementation). Both are Medium-severity findings that must be addressed before the task can be marked done.
