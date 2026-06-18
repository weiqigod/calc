# Code Review: P4-010

**Task:** `-o FILE`: write results (text or JSON) to a file instead of stdout
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-010-output-to-file

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | Medium | Documentation | `CHANGELOG.md` | — | No entry for P4-010 in the `[Unreleased]` section. Every prior task (P4-009, P4-005, P4-002, P3-020, etc.) has a bullet under `### Added`. This is a pattern carried through from prior reviews as a finding. | Add a `### Added` bullet under `[Unreleased]` describing the `-o FILE` flag, its behaviour, and the exit-4 mapping for file-open failures, citing `(P4-010)`. |
| 2 | Low | Task YAML | `management/tasks/P4-010.yaml` | 3 | `status: backlog` — but `management/backlog.yaml` records the same task at `status: review`. The two files are inconsistent. The task is clearly in the review phase. | Change `status: backlog` to `status: review` in `management/tasks/P4-010.yaml`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `StreamWriter` open failures are caught via `when` clause covering all relevant exception types (`DirectoryNotFoundException`, `UnauthorizedAccessException`, `IOException`, `NotSupportedException`, `SecurityException`). Error message follows the `Error[io]` label pattern used by the rest of the file. No swallowed exceptions. The `using (writer)` block guarantees flush/dispose on every exit path including evaluation errors. Errors and warnings stay on `Console.Error`; `output` receives results only — this is correct. |
| Input Validation | PASS | `-o` with no argument returns exit 2 with the `"missing argument for -o; try --help"` message (consistent with `-f` and `--format`). A missing parent directory, an unwritable path, and a path that is a directory all hit the exception catch and map to exit 4 before any evaluation runs. |
| Naming | PASS | `_camelCase` private fields not applicable (no new fields introduced); `PascalCase` types/members correct; `camelCase` locals consistent. `CliRequest.Output` is an appropriate name for the nullable string. `RunBatchTo` follows the existing naming style. XML doc comments present on `OutputFormat` and `CliRequest` (the only public types added/changed in this slice). Top-level static helpers in `Program.cs` are not `public`, so XML doc comment requirement does not strictly apply — comment blocks are present on all helpers as single-line comments. |
| Code Organization | PASS | `Calc.Core` is untouched. The `StreamWriter` open is in `Calc.Cli` (correct — the IO boundary `Calc.IO` is read-only). Dependency flow preserved. `Console.Out` is never disposed in the default path (the `req.Output is null` branch calls `RunBatchTo` directly without a `using`). `IDisposable` via `using (writer)` on the `StreamWriter` path covers every exit path through `RunBatchTo`, including when `RunBatchTo` throws (the `using` block will still invoke `Dispose`). |
| Correctness | PASS | The four `RunSession*` helpers each receive `TextWriter output` as their last parameter; all `Console.Out.WriteLine(...)` result calls have been updated to `output.WriteLine(...)` while `Console.Error.WriteLine(...)` calls for errors and warnings are untouched. The `in CliRequest` parameter is passed correctly to `RunBatchTo` without copying issues. `new StreamWriter(path)` uses UTF-8 without BOM and creates/truncates — matching `>` shell redirection semantics as documented. Exit codes from `RunBatchTo` flow back through `RunBatch` unchanged; `-o` does not mask evaluation exit codes. |
| Test Quality | PASS | Ten integration tests cover all six task behaviors plus four edge cases: text mode (writes file, empty stdout), JSON mode (writes envelope, empty stdout), bad directory (exit 4), path-is-directory (exit 4), `--continue` with errors (results to file, errors to stderr, non-zero exit), no `-o` flag (stdout unchanged), warnings to stderr not file, overwrite existing file, empty result creates file, `--help` documents `-o`, missing argument (exit 2). Tests use temp paths with `try/finally` cleanup. Assertions are specific (exact file content, exact exit code, stderr content). The `Cli_OutputFile_Continue_WritesResults_ErrorsToStderr` test uses `RunCliWithStdin` — the correct harness for piped stdin + `--continue`. |

## Test Coverage

- Coverage: 94.6% (above the 80% minimum required by the DoD)
- Missing coverage: none identified for the changed scope; `Program.cs` is covered by the integration test suite

## Pre-audit Gate

`./scripts/ci-local.sh` passed:
- Build: 0 warnings, 0 errors
- Tests: 3159 total, 0 failed (all five test suites)
- Coverage: 94.6%
- Format: clean
- Smoke: PASS (21/21 checks)

## Summary

The implementation is technically correct and complete. The `StreamWriter` lifecycle is handled properly with `using`; errors and warnings continue to flow to `Console.Error`; exit codes are not masked by `-o`; all six task behaviors are covered by integration tests. Two administrative issues prevent a PASS: the CHANGELOG entry is missing (consistent finding with prior tasks in this branch), and the task YAML status field disagrees with `backlog.yaml`. Fix both and the task is ready for `/verify`.
