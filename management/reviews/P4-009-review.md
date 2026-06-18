# Code Review: P4-009

**Task:** Notation modes: scientific and engineering output formatting
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-009-data-analysis-workflow
**Iteration:** 2 (all iteration-1 findings resolved)

## Verdict: PASS

## Findings

No findings. All three findings from iteration 1 were resolved:
- **Finding #1 (Medium):** JSON+notation integration test added (`Cli_JsonFormat_InheritsEngineeringNotation` in `tests/Calc.Integration.Tests/CliTests.cs`).
- **Finding #2 (Medium):** CHANGELOG.md updated with a comprehensive `[Unreleased] ### Added` entry covering `--notation`, `FormatExponential`, the latent text-precision fix, and spec §10 conformance.
- **Finding #3 (Low):** `management/tasks/P4-009.yaml` `status` field corrected to `review`.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No new user-facing error paths added. `FormatExponential` returns `"0"` for zero (no throw). `FormatNumber` dispatcher covers every `NotationMode` variant. CLI `--notation` parse errors emit correct messages and exit 2. No swallowed exceptions. |
| Input Validation | PASS | Null inputs blocked by non-nullable type system. Zero handled by early return in `FormatExponential`. Negative values handled (absolute value with sign restoration). NaN handled via the `NaNValue` switch arm. CLI validates missing/unknown `--notation` arg with exit 2. |
| Naming | PASS | `NotationMode` (enum), `FormatExponential`, `FormatExplicitScientific`, `FormatEngineering`, `FormatNumber`, `Pow10Signed` all follow PascalCase conventions. `CliRequest` record extended with `Notation` field (PascalCase). XML `///` doc comments on all new public types, methods, properties, and the `Notation` field of `JsonRunResult`. |
| Code Organization | PASS | `Calc.Core` has zero I/O dependencies (confirmed). Dependency flow one-way: `Cli → Repl → IO → Core`. `NotationMode` correctly placed in `Calc.Core.Evaluation`. Old positive-only `Pow10` removed; replaced by `Pow10Signed` supporting both signs. Auto path retains the pre-existing `FormatScientific(value, magnitude)` overload for byte-identical output. |
| Correctness | PASS | Engineering exponent snapping uses `(int)Math.Floor(magnitude / (double)exponentStep) * exponentStep` — correct for negative magnitudes (e.g. `-5 → -6` at step 3, not `-3`). Rounding-carry renormalization is correct and cannot double-carry. Auto mode is byte-identical to pre-P4-009. Latent text-precision bug fixed: `Session.Evaluate` and `Interpreter.Run` now thread precision through. Spec §10 table values confirmed correct by golden and integration tests. |
| Test Quality | PASS | Scientific and engineering unit tests cover spec §10 table values, precision independence, edge cases (zero, negative, rounding-carry, exact powers). JSON unit test (`FormatValue_Engineering_UsesNotation`) and JSON integration test (`Cli_JsonFormat_InheritsEngineeringNotation`) cover behavior 6. Session precision test (`Evaluate_TextPrecision_HonoredInOutput`) covers the latent-bug fix. `NotationGoldenTests` locks spec §10 table values via the real pipeline. Integration tests cover both observables, the full precision-6 table, bad-value/missing-arg error paths, and `--help` documentation. All 7 behaviors from the task YAML are covered by tests. |

## Test Coverage
- Coverage: 94.6% (min 80% — well above the DoD threshold)
- Missing coverage: None identified.

## Summary
All three findings from iteration 1 have been fully resolved. The implementation is correct and complete: `FormatExponential` handles all edge cases including engineering negative-magnitude floor-division and mantissa-rounding renormalization; AUTO mode remains byte-identical to pre-P4-009; precision and notation thread correctly through all paths (text, JSON, vector, matrix, complex). The test suite is thorough with unit, golden, and real-binary integration tests covering every behavior in the task YAML. Code quality is high with no standard violations found.
