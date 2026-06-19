# Code Review: P5-006

**Task:** CLI flags: --angle, --base, --complex, --log-level wired to the settings model
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-006-cli-settings-flags

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 3640–3646 | Only `--log-level debug` is tested as a valid, accepted value. The other three valid levels (`info`, `warn`, `error`) have no happy-path integration tests to confirm they parse without error. All four share the same `if/else if` dispatch arms; if `info`/`warn`/`error` were silently broken, no test would catch it. | Add a `[Theory]` with `[InlineData("info")]`, `[InlineData("warn")]`, `[InlineData("error")]` to the `Cli_LogLevel_Valid_NoOutputOnHappyPath` test (or a separate theory) asserting exit 0 and no stderr for each valid level. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures return proper usage errors (exit 2) with named valid values. No bare exceptions. CalcErrors flow through standard pipeline. |
| Input Validation | PASS | Missing-argument guard (`args.Length <= i + 1`) present for all four new flags; invalid-value guards name valid values; tested with integration tests. |
| Naming | PASS | `LogLevel` enum, `ApplySettings`, `SetComplex` follow .NET PascalCase conventions; XML doc comments on all new public members in Session.cs and on LogLevel enum in Program.cs. |
| Code Organization | PASS | `LogLevel` enum lives in `Program.cs` (CLI-private, no Core I/O breach); `ApplySettings`/`SetComplex` live in `Calc.Core` (zero I/O dependencies confirmed). Module boundary respected. |
| Correctness | PASS | `--angle deg` → `sin(90) = 1` ✓; `--base 16` → `0xff` ✓; `--base 2` → `0b11111111` ✓; `--base 8` → `0o377` ✓; `--complex off` accepted, exit 0, output locked to `0+1i` ✓; `--log-level debug` produces no extra output ✓; invalid `--angle radians` exits 2 with correct message ✓. All task YAML observables verified. |
| Test Quality | FAIL | See finding 1: valid `--log-level` values `info`, `warn`, `error` have no happy-path integration test. All previous review findings (round 1) are resolved: `--base 8` and `--angle grad` added, `--complex off` output assertion locked, DoD golden comments added, misleading comment corrected. |

## Test Coverage
- Coverage: 94.3% (well above the 80% minimum)
- Missing coverage: `--log-level info`, `--log-level warn`, `--log-level error` (all parse the same dispatch arm structure, but only `debug` is exercised at integration level)

## Summary

The implementation is functionally correct and well-structured for P5-006. All four flags (`--angle`, `--base`, `--complex`, `--log-level`) parse, validate, and wire into `CalcSettings` correctly. All task YAML observables pass, CI is green at 94.3% coverage, and all four findings from the first review iteration have been properly addressed. The single remaining finding is Low severity: the `--log-level` integration test only exercises the `debug` branch; the other three valid levels (`info`, `warn`, `error`) are untested at the integration level. Per the all-or-nothing rule, this requires a fix before marking the task done.
