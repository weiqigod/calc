# Code Review: P5-001

**Task:** Error rendering: caret/underline line and span-length completeness
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-001-error-caret-rendering

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 3553–3558 | `Cli_UnknownUnit_UnderlinesWholeToken_Exit3` is missing `Assert.Equal(3, r.ExitCode)`. All sibling caret tests (div-by-zero, unit-mismatch, multi-line) assert the exit code; this one does not, leaving the exit-code contract for the unknown-unit path untested at the integration level. | Add `Assert.Equal(3, r.ExitCode);` after the `RunCli` call. |
| 2 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 3572 | `Cli_MultiLineScript_CaretOnOffendingLineWithFrame_Exit3` asserts `Assert.Contains("    let y = x / 0", err)` (4 spaces). The actual echoed line is `"      let y = x / 0"` (2-space prefix + 4-space indentation = 6 spaces). The substring match passes but silently accepts any prefix with 4+ spaces, so a regression that doubled the prefix would not be caught. | Change to `Assert.Contains("      let y = x / 0", err)` (6 spaces) to match the actual rendered output exactly. |
| 3 | Low | Task Management | `management/tasks/P5-001.yaml` | 2 | `status: backlog` — the task has been implemented and should reflect the current lifecycle state. | Update status to `in_progress` (or `review` now that the review is running). |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CaretBlock` returns null defensively on out-of-range line; `Format(error, string)` accepts non-nullable so callers are statically safe; None-span path unchanged; no swallowed exceptions. |
| Input Validation | PASS | `span.Line <= 0` and `span.Column < 1` guards in `CaretBlock`; line-out-of-range fallback; `Math.Max(1, span.Length)` for zero-length spans. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. No stuttering. All public members (`Format`, `KindToken`, `FormatCore`, `CaretBlock`) have XML doc comments. |
| Code Organization | PASS | `Calc.Core` takes `source` as a plain `string` — no I/O or filesystem dependency introduced. Dependency flow unchanged. `FormatCore` private shares logic between the two public overloads cleanly. |
| Correctness | PASS | Caret position math is correct (1-based `Column - 1` spaces indent, `Math.Max(1, Length)` carets, 2-space prefix mirrors hint indentation). `\r\n` normalised before split. Multi-line extraction uses correct 0-based array index (`span.Line - 1`). All behaviors from the task YAML are implemented and verified by the binary output. |
| Test Quality | FAIL | Two issues (findings #1 and #2): missing exit-code assertion in one integration test; imprecise substring assertion for echoed-line indent in another. Core unit tests, golden tests, and the remaining integration tests are thorough and use exact equality (`Assert.Equal`). |

## Test Coverage
- Coverage: 94.2% (min 80%) — PASS
- Missing coverage: No gaps identified in the changed files. The defensive `span.Column < 1` guard path is not separately exercised, but the overall coverage satisfies the 80% threshold.

## Summary

The core implementation is correct and well-structured: the `FormatCore` private method cleanly shares logic between the source-less and source-aware overloads, the `CaretBlock` helper is robust against all documented edge cases, and the wiring at the CLI and REPL seams is minimal and sound. All six task behaviors are implemented and locked by golden tests and exact-equality unit tests. Three Low-severity findings: two integration test assertions that are weaker than they should be (one missing exit-code check, one imprecise indent match), and the task YAML status not being updated to reflect implementation progress.
