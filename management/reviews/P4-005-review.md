# Code Review: P4-005

**Task:** CLI `-f` for .csv/.tsv/.json data files + shared-scope multi-file batch
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-005-cli-data-file-batch

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | Medium | Correctness | `src/Calc.Cli/Program.cs` | 181, 186 | `.calc` file-not-found emits `Error[file-not-found] file '...' not found` (no colon) via a hand-rolled message, while `.csv/.tsv/.json` file-not-found routes through `ErrorFormatter.Format` which emits `Error[file-not-found]: file '...' not found` (with colon). The task YAML observable and spec say `Error[file-not-found] file '/tmp/missing.csv' not found` (no colon). Verified: `dotnet run … -f /tmp/missing.calc` → no colon; `dotnet run … -f /tmp/missing.csv` → has colon. | Either (a) hand-roll the `.calc` file-not-found message through `ErrorFormatter` so it gets the colon too, or (b) emit the data-file case directly without `ErrorFormatter` to match the no-colon form. Easiest: in the `catch (CalcError e)` block for data files, use the same `$"Error[file-not-found] file '{path}' not found"` pattern as the `.calc` path (bypassing `ErrorFormatter` for this specific IO case), so both produce the same format. |
| 2 | Low | Code Organization | `management/tasks/P4-005.yaml` | 3 | `status: backlog` — has not been updated to reflect implementation. | Update to `status: in_progress` (or `review` per the pipeline stage). |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` used throughout; `ExitCodeFor` centrally maps IO-family errors to exit 4; no swallowed exceptions; no bare `throw new Exception` for expected failures. One inconsistency in message format noted above (finding #1). |
| Input Validation | PASS | `string.IsNullOrWhiteSpace` guards on `EvaluateJson` and `Evaluate`; null-safe with non-nullable reference types; file existence checked before reading. |
| Naming | PASS | `PascalCase` types, `camelCase` locals; no stuttering; XML doc comments on all new public types (`EvaluateJson`, `MultiFileWorkflowGoldenTests`); `_camelCase` private fields. |
| Code Organization | PASS | `Calc.Core` boundary intact — `EvaluateJson` is pure (no I/O), `EvaluateProgramItems` overload is `internal`; `Calc.Cli` depends on `Calc.IO` and `Calc.Core` as intended; `ScriptLoader` and `Session` signatures unchanged. |
| Correctness | PASS | `EvaluateJson` commits `_environment = next` only on success (mirroring `Evaluate`); `FunctionValue` items correctly skipped in JSON output (even under `showExpr`); `CombineForJson` handles all empty/non-empty combinations; JSON mode defers .calc evaluation for single-envelope output; fail-fast batch ordering correct. |
| Test Quality | PASS | All 6 task behaviors have integration tests; `EvaluateJson` has 7 unit tests covering bare expression, prior bindings, error capture, empty input, let binding (silent/showExpr), and function skip; golden tests cover spec §14 examples with `Assert.Contains` guards that acknowledge the unit-simplification limitation; `WriteTemp`/`FixturePath` helpers prevent path collisions. |

## Test Coverage
- Coverage: 94.5% (min threshold: 80%) — well above the required minimum.
- Missing coverage: The `IOException` catch arm at line 185 (`"cannot read '{path}': ..."`) is not covered by any test (it fires on permissions errors, not file-not-found); acceptable as a defensive arm.

## Summary

The implementation is architecturally sound and nearly complete. The stateful-session model, `ExitCodeFor` centralization, JSON single-envelope path, and `EvaluateJson` commit semantics are all implemented correctly. The primary finding is a **medium correctness inconsistency**: the `file-not-found` error message format differs between `.calc` files (no colon, hand-rolled) and data files (with colon, via `ErrorFormatter`). This directly contradicts the task YAML observable (`Error[file-not-found] file '/tmp/missing.csv' not found`). The task YAML `status` field was not updated during the lifecycle, which is a minor housekeeping gap.
