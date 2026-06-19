# Code Review: P5-005 (iteration 2)

**Task:** Session settings model: `:precision` / `:angle` / `:base` commands, angle-aware trig, base display, dynamic prompt
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-005-session-settings

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.Core/Evaluation/Session.cs` | 405, 415 | `EvaluateJsonContinue` still has two hardcoded `"rad"` string literals for the `Angle` field of its returned `JsonRunResult` — both the timeout-abort path (line 405) and the normal-completion path (line 415). The parallel fix for `EvaluateJson` (iteration 1 Finding 1) correctly replaced the literals there with `Settings.AngleLabel`, but `EvaluateJsonContinue` (the `--format json --continue` CLI path, called from `Program.cs:467`) was not updated. A user who sets `:angle deg` in a session and then hits a CLI `--format json --continue` run will see `"angle": "rad"` in the envelope even though evaluation honours the correct mode. This is the exact same class of bug as the one just fixed in `EvaluateJson`. | Replace `"rad"` on line 405 with `Settings.AngleLabel` and on line 415 with `Settings.AngleLabel`. Add a test `EvaluateJsonContinue_AfterSetAngleDegrees_ReflectsAngleInResult` in `SessionContinueTests.cs` mirroring the new `EvaluateJson` test. |

## Prior Findings (resolved in iteration 1)

| # | Severity | Status |
|---|----------|--------|
| 1 (prior) | High — `EvaluateJson` missing `.WithAngleMode` | RESOLVED — fix confirmed at line 509 |
| 2 (prior) | Medium — duplicate `<summary>` on `Apply` | RESOLVED — single clean doc block confirmed at lines 215-223 |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raised as `CalcError` with correct `ErrorKind`. Invalid REPL args return `Fail(...)` without mutating settings. Domain errors on `asin`/`acos` carry spans and hints. |
| Input Validation | PASS | `null`/whitespace guarded in `Session.Evaluate`. `:precision 0`, `:base 7`, `:angle bogus` all return usage errors without changing state. `long.MinValue` handled safely via unsigned arithmetic in `FormatInteger`. |
| Naming | PASS | `.NET` conventions followed throughout. No stuttering or redundant qualifiers. Single clean XML doc block on `Apply`. |
| Code Organization | PASS | `Calc.Core` boundary intact — no I/O dependencies. `AngleMode`/`CalcSettings` live in `Calc.Core/Evaluation`. Dependency flow one-way. `CalcSettings` is a sealed immutable record with `init`-only properties. `ReplCommands`/`ReplEngine` remain in `Calc.Repl`. |
| Correctness | FAIL | `EvaluateJsonContinue` hardcodes `"rad"` for the Angle metadata field in its `JsonRunResult` return values (Finding 1). All other paths (`Evaluate`, `EvaluateJson`, `EvaluateContinue`, `LoadSource`) are correct. Trig conversions use correct `Math.PI/180` and `Math.PI/200` constants. Inverse trig converts output back to session mode. Base display handles zero, negatives, and `long.MinValue` safely. |
| Test Quality | FAIL | `EvaluateJsonContinue` with non-default `AngleMode` has no test. The existing `SessionContinueTests.cs` has no angle-related assertions, so the bug in Finding 1 is not caught by any test. All seven task behaviors have at least one test covering the text/REPL path. |

## Test Coverage
- Coverage: 94.2% (min 80%) — passes the gate
- Missing coverage: `EvaluateJsonContinue` angle-label output path after `:angle` change

## Summary

Both findings from iteration 1 are confirmed resolved. One new finding remains: the same hardcoded-`"rad"` bug that was fixed in `EvaluateJson` was not applied to its sibling method `EvaluateJsonContinue`, which is called by the CLI for `--format json --continue` batch runs. This is a correctness issue in the JSON envelope's `angle` metadata field, symmetrical to the prior finding. The fix is mechanical: replace the two `"rad"` literals with `Settings.AngleLabel` and add a parallel test.
