# Code Review: P4-010

**Task:** `-o FILE`: write results (text or JSON) to a file instead of stdout
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-010-output-to-file

## Verdict: PASS

## Findings

_No findings._

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `StreamWriter` open failures are caught via a `when` clause covering all relevant exception types (`DirectoryNotFoundException`, `UnauthorizedAccessException`, `IOException`, `NotSupportedException`, `SecurityException`). Error message follows the `Error[io]` label pattern used consistently throughout the file. No swallowed exceptions. The `using (writer)` block guarantees flush/dispose on every exit path including throws inside `RunBatchTo`. Errors and warnings stay on `Console.Error`; `output` receives results only. |
| Input Validation | PASS | `-o` with no argument returns exit 2 with `"missing argument for -o; try --help"` (consistent with `-f`/`--format`/`--notation`/`--precision`). A missing parent directory, unwritable path, and path that is a directory all trigger the exception catch and map to exit 4 before any evaluation runs. |
| Naming | PASS | `_camelCase` private fields not applicable (no new private fields); `PascalCase` types/members correct; `camelCase` locals consistent. `CliRequest.Output` is appropriately named. `RunBatchTo` follows the existing naming style. XML doc comments present on `OutputFormat` and `CliRequest` (the public types). Top-level static helpers are file-scoped (not `public`), so the XML doc requirement does not strictly apply. |
| Code Organization | PASS | `Calc.Core` is untouched. `StreamWriter` open lives in `Calc.Cli` (correct — `Calc.IO` is read-only). Dependency flow preserved. `Console.Out` is never disposed in the default (`req.Output is null`) path. `IDisposable` via `using (writer)` on the `StreamWriter` path covers every exit from `RunBatchTo`, including exceptions. |
| Correctness | PASS | All four `RunSession*` helpers now accept `TextWriter output` as their last parameter; all `Console.Out.WriteLine(...)` result calls replaced with `output.WriteLine(...)`; `Console.Error.WriteLine(...)` error/warning calls untouched. Exit codes from `RunBatchTo` flow back through `RunBatch` unchanged — `-o` does not mask evaluation exit codes. `new StreamWriter(path)` uses UTF-8 without BOM and creates/truncates — matching `>` shell-redirection semantics. Prior iteration 1 review confirmed the implementation was correct on all six behaviors; iteration 2 confirms the administrative fixes (CHANGELOG, task YAML) were applied and no regressions introduced. |
| Test Quality | PASS | 11 integration tests cover all 6 task behaviors plus 5 edge cases: text mode (file written, stdout empty, exit 0); JSON mode (envelope written, stdout empty, exit 0); bad parent directory (exit 4, `io` on stderr); path-is-directory (exit 4, `io` on stderr); `--continue` with errors (results to file, errors to stderr, exit 3); no `-o` (stdout unchanged); warnings to stderr not file; overwrite existing file; empty result creates empty file; `--help` documents `-o`; missing `-o` argument (exit 2). Tests use GUID temp paths with `try/finally` cleanup, assert exact file content and exit codes, and use `RunCliWithStdin` correctly for the `--continue` case. |

## Test Coverage

- Coverage: 94.6% (above the 80% minimum required by the DoD)
- Missing coverage: none identified for the changed scope

## Pre-audit Gate

`./scripts/ci-local.sh` passed:
- Build: 0 warnings, 0 errors
- Tests: 3159 total (all five suites), 0 failed
- Coverage: 94.6%
- Format: clean
- Smoke: PASS (21/21 checks)

## Summary

The implementation is correct and complete. The prior iteration 1 FAIL findings (missing CHANGELOG entry and task YAML `status: backlog` inconsistency) have both been resolved: the CHANGELOG `[Unreleased]` section now contains a detailed `-o FILE` entry and the task YAML reads `status: review`. The technical implementation — `TextWriter` injection, `using`-scoped `StreamWriter` lifecycle, error/warning routing, exit code passthrough, and comprehensive integration tests — was verified correct in iteration 1 and remains unchanged.
