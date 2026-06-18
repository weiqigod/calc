# Code Review: P4-007

**Task:** --continue batch mode: collect results and errors instead of fail-fast
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-006-data-analysis-workflow

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 2991–2996 | `Cli_ContinueParseErrorMidScript_ContinuesPastIt` does not assert that the parse error is reported on stderr. It verifies stdout (`"2\n6"`) and exit code (`2`) but never checks `r.Stderr`. Behavior 2 requires every error be reported on stderr. | Add `Assert.Contains("Error[parse]", r.Stderr)` (or equivalent) so the stderr channel is verified for the parse-error path. |
| 2 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 2911–3007 | Behavior 2 ("each error is reported on stderr, non-zero exit") is only exercised at the integration level with a single error. There is no integration test for the **multiple-errors** case in text mode where both error messages must appear on stderr. `SessionContinueTests.EvaluateContinue_MultipleErrors_CollectsAllInOrder` covers the Core layer but not the CLI output path. | Add one integration test (e.g. `Cli_ContinueMultipleErrors_AllLandOnStderr`) that pipes `"1+1\nundef1\nundef2\n3+3\n"` with `--continue` and asserts that both `"undef1"` and `"undef2"` appear in stderr, both valid results appear in stdout, and exit code is 3. |
| 3 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 2945–2958 | Behavior 6 ("with no errors, behavior and exit code are identical to a normal run") is tested only for text mode. There is no JSON-mode parity test: `calc --continue --format json` with no errors should produce an envelope byte-identical to `calc --format json`. | Add `Cli_ContinueNoErrors_JsonParity` that compares the JSON output of `--continue --format json` against `--format json` alone for a clean multi-statement script. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures return `CalcError` with correct `ErrorKind`. `SafeErrors` fallback correctly bridges the fail-fast `Error` field and the continue-mode `Errors` array. No swallowed exceptions. |
| Input Validation | PASS | Blank/whitespace source returns empty results; `SplitStatements` guards against blank chunks at statement start. `EvaluateJsonContinue` inherits null-safety from `EvaluateJson`. |
| Naming | PASS | `PascalCase` types, `camelCase` locals, `_camelCase` privates. `SessionBatchResult`, `EvaluateContinue`, `EvaluateJsonContinue`, `RunSessionTextContinue`, `RunSessionJsonContinue` are all well-named. No stuttering. |
| Code Organization | PASS | `Calc.Core` boundary intact: `Session.EvaluateContinue`/`EvaluateJsonContinue` are pure, I/O-free. CLI helpers live in `Program.cs`. Dependency flow respected. `SplitStatements` extracted into a shared private static helper used by `LoadSource`, `EvaluateContinue`, and `EvaluateJsonContinue` — good deduplication. |
| Correctness | PASS | Fail-fast happy path is byte-identical: `SafeErrors` falls back through `Error`→single-element/empty, so existing JSON envelopes are unchanged. `ImmutableArray<T>.Empty.IsDefaultOrEmpty == true` confirmed, so the `!Errors.IsDefaultOrEmpty` guard in `SafeErrors` correctly handles the empty-errors case from `EvaluateJsonContinue`. Exit-code policy (`ExitCodeFor(firstError.Kind)`) is deterministic and source-order. Data-file IO errors stay fatal under `--continue` as designed. `TrailingSource` correctly opens stdin for both the files+stdin and bare-continue-stdin cases. |
| Test Quality | FAIL | Three low-severity test gaps (see findings 1–3). Core unit tests (`SessionContinueTests`, `JsonOutputFormatterTests`) and the golden test are thorough. CLI integration tests cover all six behaviors at a basic level but miss multi-error stderr verification and JSON no-error parity. |

## Test Coverage
- Coverage: 94.6% (min 80%) — passes.
- Missing coverage areas: the three test gaps above are qualitative rather than line-coverage gaps; the new methods are exercised but not all assertion dimensions are verified.

## Summary

The implementation is architecturally sound and correct: the fail-fast happy path is provably byte-identical, the `SplitStatements` refactor cleanly unifies chunk semantics across all three callers, and all six task behaviors are implemented. The exit-code policy is deterministic and consistent with the existing `ExitCodeFor` contract. The three findings are all Low-severity test quality gaps: one missing `stderr` assertion in a parse-error test, one missing multi-error integration test, and one missing JSON-mode parity test for the no-errors case. These are real gaps that should be closed before the task is marked done — behavior 2 in particular is only half-verified at the integration level.
