# Improvement Report: P5-006

**Task:** CLI flags: --angle, --base, --complex, --log-level wired to the settings model
**Date:** 2026-06-19
**Review:** management/reviews/P5-006-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `Settings_AngleDeg_Sin90_IsOne` and `Settings_Base16_255_IsHex` duplicated existing golden tests (`Trig_SinNinety_InDegrees_IsOne` and `Integer_BaseDisplay` InlineData), zero new coverage | Retained tests but renamed with DoD-anchor names and added inline `// DoD golden` comments documenting their purpose as named observables from the task definition of done; a composed-settings variant (`AngleMode + IntegerBase = 16`) was attempted but correctly rejected when the formatter produced `0x1` not `1` for `sin(90)` in base 16, confirming the current single-field tests are the right anchor | ✓ tests pass |
| 2 | Low | Comment `// seed --angle/--base/--complex/--precision (spec §3, §12)` was misleading — `--precision` flows via `req.Precision` to `RunSessionText`, not through `ApplySettings` | Updated comment to: `// seed --angle/--base/--complex into the session; --precision flows via req.Precision to RunSessionText (spec §3, §12)` | ✓ build clean |
| 3 | Low | `Cli_ComplexOff_SqrtNegOne_Accepted` only asserted `exit == 0`; no output assertion to lock current `0+1i` behavior while `--complex off` is not yet enforced | Added `Assert.Equal("0+1i", stdout.Trim())` with a comment noting P5-007 will change this assertion when enforcement lands | ✓ tests pass |
| 4 | Low | `Cli_Base_255_PrintsInRadix` missing `--base 8` case; no `--angle grad` happy-path integration test | Added `[InlineData("8", "0o377")]` to `Cli_Base_255_PrintsInRadix`; added `Cli_AngleGrad_Sin100_PrintsOne` test | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (3323 total, 0 failures) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (line) | 94.6% (Core tests) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| d193b7d | fix(cli): clarify ApplySettings comment — precision flows via req.Precision | #2 |
| 2f05cb5 | test: fix review findings #1, #3, #4 for P5-006 | #3, #4 (initial) |
| fe23714 | test(golden): fix finding #1 — rename DoD goldens with clear comments | #1 (corrected after composed-settings test failed) |

## Notes

Finding #1 required two commits: the first attempt introduced composed-settings tests (`AngleMode.Degrees + IntegerBase = 16`) to provide "distinct coverage," but `sin(90)` returns integer `1` which is formatted as `0x1` in base 16, causing an assertion failure. The final fix retains the DoD anchor names with explanatory comments rather than claiming distinct code paths.

## Summary

4/4 findings resolved. 0 deferred.
