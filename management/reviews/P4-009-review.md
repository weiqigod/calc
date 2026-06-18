# Code Review: P4-009

**Task:** Notation modes: scientific and engineering output formatting
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-009-notation-modes

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | — | Behavior 6 ("JSON output inherits notation mode") is covered only by a unit test (`JsonValueFormatterTests.FormatValue_Engineering_UsesNotation`), not by a real-binary integration test. The DoD requires an integration test exercising the real binary, and behavior 6 is the one JSON-mode behavior in the task's behavior list. | Add a `Cli_Notation_Json_UsesEngineering` integration test calling `RunCli("-e", "12345.6", "--format", "json", "--notation", "engineering")` and asserting the `"value":12.3456e3` appears in stdout. |
| 2 | Medium | Completeness | `CHANGELOG.md` | — | `CHANGELOG.md` was not updated. The Definition of Done explicitly lists "CHANGELOG.md updated" and every prior P-series task has a CHANGELOG entry. The diff against `main` shows zero changes to this file. | Add a `### Added` entry under `[Unreleased]` describing `--notation auto\|scientific\|engineering`, `FormatExponential`, the latent text-precision fix, and spec §10 conformance. |
| 3 | Low | Consistency | `management/tasks/P4-009.yaml` | 4 | `status` field still reads `planned` while `management/backlog.yaml` correctly reads `review` (set by the `chore(task): mark P4-009 as review` commit, which only updated `backlog.yaml`). | Set `status: review` in `management/tasks/P4-009.yaml` to match `backlog.yaml`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No new user-facing error paths introduced. `FormatExponential` early-returns "0" for zero, and the `FormatNumber` dispatcher handles every `NotationMode` variant. No swallowed exceptions. |
| Input Validation | PASS | Null cannot arise (non-nullable CalcValue). Zero handled (`value == 0m` early return). Negative values handled (absolute value + sign re-prefixed). NaN handled (routes to "NaN" via the `NaNValue` arm unchanged). Precision ≥ 1 enforced by the CLI arg-parser. |
| Naming | PASS | `NotationMode`, `FormatExponential`, `FormatExplicitScientific`, `FormatEngineering`, `FormatNumber`, `Pow10Signed` — all PascalCase/camelCase as required. XML `///` docs on all public types and members including the new `Notation` field of `JsonRunResult` and all `Session`/`Interpreter` overloads. |
| Code Organization | PASS | `Calc.Core` has zero console/I/O dependencies (confirmed via grep). Dependency flow one-way (`Cli → Repl → IO → Core`). `NotationMode` placed in `Calc.Core.Evaluation` per plan decision 1. The old `Pow10` (positive-only) was replaced with `Pow10Signed` (positive and negative) without leaving a dead copy. |
| Correctness | PASS | Engineering exponent snapping uses `(int)Math.Floor(magnitude / (double)exponentStep) * exponentStep` — correct floor-division for negative magnitudes (`-5 → -6` at step 3). Mantissa-rounding-carries-into-exponent renormalization is correct and cannot double-carry (proved: after one bump, mantissa is in `[1, 10^step)` and cannot round to `10^step` again). AUTO mode is byte-identical to pre-P4-009: the old `FormatScientific(value, magnitude)` is retained as the auto path; the new `FormatExplicitScientific(value, precision)` is used only for the explicit `--notation scientific` mode. Edge cases confirmed: `999.9`→`1e3`, `0.0000994`→`99.4e-6`, negative values, exact powers. Latent text-precision bug (text mode ignoring `--precision`) correctly fixed by threading `precision`/`notation` into `Session.Evaluate`/`Interpreter.Run`. |
| Test Quality | FAIL | All unit and golden tests are correct and thorough (scientific/engineering column from spec §10, negative magnitudes, rounding renormalization, zero, NaN, unit suffix, integer-origin scalars, session precision threading). Missing: integration test for behavior 6 (JSON + notation). See finding #1. |

## Test Coverage
- Coverage: 94.6% (min 80% — exceeds DoD threshold)
- Missing coverage: Behavior 6 (JSON + notation) is not exercised end-to-end via the real binary.

## Summary
The implementation is correct and complete: `FormatExponential` handles all edge cases including engineering exponent floor-division for negative magnitudes and mantissa-rounding-carry renormalization; AUTO mode stays byte-identical to pre-P4-009; precision and notation thread correctly through all paths (text, JSON, vector, matrix, complex). The two Medium-severity gaps are mechanical: the CHANGELOG entry is missing and behavior 6 lacks a real-binary integration test. The Low finding is a one-line YAML field mismatch.
