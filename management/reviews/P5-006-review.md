# Code Review: P5-006

**Task:** CLI flags: --angle, --base, --complex, --log-level wired to the settings model
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-006-cli-settings-flags

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Test Quality | `tests/Calc.Golden.Tests/AngleBaseGoldenTests.cs` | 68–75 | `Settings_AngleDeg_Sin90_IsOne` is identical to `Trig_SinNinety_InDegrees_IsOne` (line 15); `Settings_Base16_255_IsHex` is covered by `Integer_BaseDisplay` (line 43, `InlineData("255", 16, "0xff")`). The DoD calls for golden tests for the "CLI settings path" but both new tests exercise the exact same code path (`CalcRunner.EvaluateWithSettings`) with identical inputs and assertions as existing tests — pure duplication, zero new coverage. | Either remove the two new tests (the existing coverage already satisfies the DoD intent) or rename them to demonstrate a distinct aspect. |
| 2 | Low | Correctness/Documentation | `src/Calc.Cli/Program.cs` | 399 | The comment `// seed --angle/--base/--complex/--precision (spec §3, §12)` is misleading. `ApplySettings` seeds `Settings.Precision` but the batch text path never reads it: `RunSessionText` receives `req.Precision` explicitly, which bypasses the settings object. The session's `Settings.Precision` (set by `ApplySettings`) is only consumed when the parameterless `session.Evaluate()` overload is used (REPL path). The wiring is not broken (both `req.Precision` and `settings.Precision` are set from the same `precision` variable), but the comment creates a false impression. | Update the comment to accurately describe what `ApplySettings` seeds for the batch path: `// seed --angle/--base/--complex into the session (--precision flows via req.Precision to RunSessionText)`. |
| 3 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 3675–3679 | `Cli_ComplexOff_SqrtNegOne_Accepted` only asserts `exit == 0` but makes no output assertion. Since `--complex off` is "threaded only" in P5-006 and `sqrt(-1)` must still return `0+1i` (complex mode not yet enforced), a complete test should assert the stdout contains `0+1i` to document and lock the current behavior, making it clear P5-007 will change this. | Add `Assert.Equal("0+1i", stdout.Trim())` and destructure stdout from the RunCli call. |
| 4 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 3656–3663 | `Cli_Base_255_PrintsInRadix` tests `--base 16` and `--base 2` but not `--base 8`. The valid values documented in help are 2, 8, 10, 16. Base 8 (octal prefix `0o`) is a distinct output format. The `Integer_BaseDisplay` unit test covers it, but there is no integration test exercising the real binary with `--base 8`. Similarly, `--angle grad` is only tested as an invalid-value target; a valid `--angle grad` integration case is absent. | Add `[InlineData("8", "0o377")]` to `Cli_Base_255_PrintsInRadix` and add an `--angle grad` happy-path integration test. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures return `CalcError` through the standard pipeline; new flags exit 2 with usage messages; no bare exceptions |
| Input Validation | PASS | Missing argument guard (`args.Length <= i + 1`), invalid value guard, and unknown flag handling are all present and tested |
| Naming | PASS | `LogLevel` enum, `ApplySettings`, `SetComplex` follow .NET conventions; XML doc comments on all new public members |
| Code Organization | PASS | `LogLevel` enum lives in `Program.cs` (CLI-private); `ApplySettings`/`SetComplex` live in `Calc.Core` (zero I/O); module boundary respected |
| Correctness | PASS | `--angle deg` → `sin(90) = 1`, `--base 16` → `0xff`, `--complex off` accepted, `--log-level debug` produces no extra output — all verified by CI and manual run |
| Test Quality | FAIL | See findings 1, 3, and 4: duplicate goldens, incomplete `--complex off` assertion, missing `--base 8` and `--angle grad` integration cases |

## Test Coverage
- Coverage: 94.3% (above the 80% minimum)
- Missing coverage: `--base 8` and `--angle grad` at integration level (covered in unit tests); the parameterless `ApplySettings` path for precision is not exercised from the batch path

## Summary

The implementation is functionally correct and complete for P5-006 — all four flags parse, validate, and wire into `CalcSettings`, all observables work, and the CI gate is green at 94.3% coverage. The findings are all Low severity: two golden tests duplicate already-passing coverage, one integration test omits an output assertion that should lock the `--complex off` current behavior, and two happy-path scenarios (`--base 8`, `--angle grad`) lack CLI integration coverage. These need fixing before marking the task done per the all-or-nothing rule.
