# Improvement Report: P4-007

**Task:** --continue batch mode: collect results and errors instead of fail-fast
**Date:** 2026-06-18
**Review:** management/reviews/P4-007-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `Cli_ContinueParseErrorMidScript_ContinuesPastIt` did not assert the parse error appears on stderr | Added `Assert.Contains("Error[parse]", r.Stderr)` to verify the parse-error token appears on stderr (confirmed the exact token by running the CLI on `)bad` input) | ✓ tests pass |
| 2 | Low | No multi-error text-mode integration test confirming both errors land on stderr | Added `Cli_ContinueMultipleErrors_AllErrorsOnStderr`: pipes `"1+1\nundef1\nundef2\n3+3\n"` with `--continue`, asserts `"undef1"` and `"undef2"` both appear in stderr, both valid results in stdout, exit code 3 | ✓ tests pass |
| 3 | Low | No JSON-mode parity test for behavior 6 (no-errors case) | Added `Cli_ContinueNoErrors_JsonParity`: compares `--continue --format json` stdout against `-f file --format json` stdout (the non-continue batch JSON path), asserts empty errors array and byte-identical JSON envelope | ✓ tests pass |

Note on finding #3 approach: the review suggested comparing against `calc --format json` (piped stdin without `--continue`), but that path routes through `RunStdinScript` which ignores `--format` and produces text output. The parity test uses `-f file --format json` instead, which exercises the same JSON batch path as `--continue --format json`, making the byte-identical comparison sound.

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (3083 tests: 2029 core, 468 integration, 348 golden, 151 IO, 87 REPL) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.56% (line-rate) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 1d66ea5 | fix(tests): resolve three test-coverage gaps in P4-007 CLI integration tests | #1, #2, #3 |

## Summary
3/3 findings resolved. 0 deferred.
