# Code Review: P5-005

**Task:** Session settings model: `:precision` / `:angle` / `:base` commands, angle-aware trig, base display, dynamic prompt
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-005-session-settings

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.Core/Evaluation/Session.cs` | 506 | `EvaluateJson` creates the per-call evaluator with `.WithCancellation(cancellation)` but does NOT chain `.WithAngleMode(Settings.AngleMode)`. If a user sets `:angle deg` and then a JSON-output path is invoked (e.g., CLI `--format json --continue`), trig functions will silently use radians instead of the session's angle mode. The text `Evaluate` path at line 173-175 correctly chains both, but `EvaluateJson` is missing the angle-mode wire. | Change line 506 to `var evaluator = _evaluator.WithCancellation(cancellation).WithAngleMode(Settings.AngleMode);` to match the text path. |
| 2 | Medium | Naming / Docs | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 215–228 | `Apply` carries two consecutive `<summary>` XML doc blocks. The first (lines 215–221) is a stale copy from before the angle-mode overload was introduced; only the second (lines 222–228) is accurate. Having two `<summary>` blocks on one member produces a compiler warning in strict XML-doc lint and will confuse tooling and IDE popups. | Remove the first (stale) `<summary>` + `<exception>` block (lines 215–221); keep only the second block which accurately describes the current signature. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raised as `CalcError` with correct `ErrorKind` and `Hint`. Invalid REPL command args return `Fail(...)` without mutating settings. Domain errors on `asin`/`acos` carry spans. |
| Input Validation | PASS | `null`/whitespace guarded in `Session.Evaluate`. `:precision 0`, `:base 7`, `:angle bogus` all return usage errors without changing state. `long.MinValue` handled safely in `FormatInteger` via unsigned arithmetic. |
| Naming | PASS (with note) | `.NET` conventions followed throughout. One stale XML doc block on `Apply` (Finding 2). No stuttering or redundant qualifiers. |
| Code Organization | PASS | `Calc.Core` boundary intact — no I/O dependencies. `AngleMode`/`CalcSettings` correctly live in `Calc.Core/Evaluation`. Dependency flow one-way. `ReplCommands` / `ReplEngine` remain in `Calc.Repl`. `CalcSettings` is a sealed immutable record with `init`-only properties. |
| Correctness | FAIL | `EvaluateJson` does not thread angle mode (Finding 1). All other code paths (`Evaluate`, `EvaluateContinue`, `LoadSource`) are correct. `FormatInteger` handles `long.MinValue` safely. Base display falls back gracefully for non-`IntegerValue` types. Angle conversions (`ToRadians`/`FromRadians`) use correct `Math.PI/180` and `Math.PI/200` constants. Inverse trig converts output back to session mode. |
| Test Quality | PASS | All seven task behaviors are covered by at least one unit test. Theory-driven tests for angle/base/precision commands. Integration tests exercise the real binary. Golden tests lock angle-mode trig and base display. The `EvaluateJson` angle-mode gap is consistent with no test covering that code path (there is no CLI test for `--format json` + `:angle`), but the functional bug exists regardless. |

## Test Coverage
- Coverage: 94.2% (min 80%)
- Missing coverage: `EvaluateJson` with non-default `AngleMode` (no test exists for the JSON path after `:angle` change).

## Summary

The implementation is largely excellent: `CalcSettings` is a clean immutable record, the trig conversions are correct on the text evaluation path, base display handles edge cases (zero, negatives, `long.MinValue`) correctly, and the REPL command layer validates inputs and leaves settings unchanged on bad args. Two issues require fixing before the task can be marked done: a functional bug where `EvaluateJson` does not apply the session's angle mode to trig evaluation (the JSON output path ignores `:angle` settings), and a stale duplicate XML doc block on `Apply` that should be pruned. Both are straightforward one-line/one-block fixes.
