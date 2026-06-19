# Improvement Report: P5-005

**Task:** Session settings model: `:precision` / `:angle` / `:base` commands, angle-aware trig, base display, dynamic prompt
**Date:** 2026-06-19
**Review:** management/reviews/P5-005-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | `EvaluateJson` missing `.WithAngleMode(Settings.AngleMode)` — trig evaluated via JSON path (e.g. `--format json`) silently used radians regardless of session's `:angle` setting. Also three hardcoded `"rad"` literals in the same method caused the `JsonRunResult.Angle` metadata to always report `"rad"` even in deg/grad mode. | Added `.WithAngleMode(Settings.AngleMode)` chain in `EvaluateJson` (matching the text `Evaluate` path). Replaced all three `"rad"` literals with `Settings.AngleLabel` so the Angle metadata field correctly reflects `"deg"`/`"grad"`/`"rad"`. TDD: wrote two failing tests first (`EvaluateJson_AfterSetAngleDegrees_SinNinety_ReturnsOne`, `EvaluateJson_AfterSetAngleDegrees_ReflectsAngleInResult`), then applied fix. | ✓ tests pass |
| 2 | Medium | Two consecutive `<summary>` XML doc blocks on `BuiltinFunctions.Apply` — the first was a stale pre-angle-mode copy; the second was accurate. Duplicate `<summary>` blocks produce compiler XML-doc lint warnings and confuse IDE tooling. | Removed the stale first `<summary>` + `<exception>` block (7 lines deleted). Merged the arity-validation detail into the second, now-sole summary block. Direct structural fix (no TDD needed — no behaviour change). | ✓ build 0 warnings |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (3261 tests: 2111 Core, 380 Golden, 512 Integration, 151 IO, 107 Repl) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core line-rate) | 94.2% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `ed9bf25` | fix(functions): remove stale duplicate XML doc summary from Apply | #2 |
| `ee8dbe7` | fix(session): EvaluateJson now threads AngleMode and correct angle label | #1 |

## Summary

2/2 findings resolved. 0 deferred.
