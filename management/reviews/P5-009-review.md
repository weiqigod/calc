# Code Review: P5-009

**Task:** Configuration file: load config.toml defaults for precision, notation, angle, history_size
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-009-config-toml

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness | `src/Calc.IO/ConfigLoader.cs` | 110 | Unchecked `(int)precNode.Value` cast overflows for large TOML integers. Tommy's `AsInteger.Value` is `long` (Int64). A value like `precision = 9999999999` (9.9e9, fits in Int64, overflows Int32) wraps to `1410065407`, passes the `>= 1` guard, gets stored as precision, and then causes a crash in the formatter: `Error[runtime] Format specifier was invalid.` The process exits with code 3 rather than printing `Warning[config]` and using the default. This directly violates behavior #6 ("config is never fatal") and #7 ("out-of-range key produces Warning[config], default is used"). | Change line 110 to `var v = (long)precNode.Value;` and add an upper-bound guard (e.g. `v is >= 1 and <= 999`) matching the formatter's constraint, then warn-and-null outside that range. The `history_size` section already does this correctly at lines 191–196 (`var v = (long)hsNode.Value; if (v is >= 1 and <= 1_000_000)`). Apply the same pattern to `precision`. |
| 2 | Medium | Test Quality | `tests/Calc.IO.Tests/ConfigLoaderTests.cs`, `tests/Calc.Integration.Tests/CliTests.cs` | — | No test for an oversized TOML integer for `precision` (e.g. `precision = 9999999999`). The test suite checks `precision = 0` and `precision = -1` (negative wrap) but not values that wrap to a positive out-of-range int — the case that causes the crash. | Add `Parse_PrecisionHuge_Rejected()` to `ConfigLoaderTests` asserting `result.Precision is null` and a warning is emitted. Optionally add an integration test `Cli_HugePrecisionInConfig_Rejected_WarnsDefaultUsed` to confirm exit 0 and `Warning[config]` in stderr. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `ConfigLoader` never throws; IO exceptions caught and converted. All modelled failures routed as `ConfigResult.Empty` or per-key warnings. `ConfigResult.Warnings` correctly uses `IReadOnlyList<CalcWarning>` (finding #2 from iteration 1 fixed). |
| Input Validation | FAIL | `precision` Int64→Int32 cast is unchecked; values in `(Int32.MaxValue, Int64.MaxValue]` that happen to be ≥ 1 after wrapping pass validation and crash the formatter. The `history_size` validation is correctly done with `long` range checks (finding #1 above). |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. XML doc comments on all public types and members. No stuttering. |
| Code Organization | PASS | `Calc.Core` has no I/O. `ConfigLoader` lives in `Calc.IO`. Dependency flow respected. Double-load issue (iteration 1 finding #1) correctly fixed: the ParseArgs fall-through path uses `RunReplWithSettings(request.Settings)` and the fixture file is wired into `Calc.IO.Tests.csproj` (iteration 1 findings #1 and #3 resolved). |
| Correctness | FAIL | Large `precision` values that overflow Int32 cause a runtime crash (exit 3) instead of a graceful `Warning[config]` and fallback. Confirmed with `precision = 9999999999` producing `Error[runtime] Format specifier was invalid.` |
| Test Quality | FAIL | All seven task behaviors covered; iteration 1 gaps addressed. However, the precision overflow path (Int64 > Int32.MaxValue wrapping to positive) is not tested, and the underlying bug is real and reproducible. |

## Test Coverage
- Coverage: 94.3% (CI gate confirms; exceeds the 80% threshold)
- Missing coverage: The unchecked Int64→Int32 cast path in `ParseDisplaySection` for precision values that overflow to a valid positive int is not exercised.

## Summary

The implementation is well-structured and all three findings from the first review iteration have been correctly resolved: `ConfigResult.Warnings` uses `CalcWarning` records, the double-load on the ParseArgs fall-through path is eliminated, and the `testdata/config-fixture` file is properly wired into the IO test project. One new Critical finding was discovered during this review: the `precision` key validation uses an unchecked `(int)precNode.Value` cast on what Tommy returns as `long`, allowing TOML integers that overflow Int32 but wrap to a positive value to bypass the `>= 1` guard, ultimately crashing the formatter at runtime. This violates the core "config is never fatal" invariant. The fix mirrors the existing (correct) `history_size` handling which already casts to `long` before range-checking.
