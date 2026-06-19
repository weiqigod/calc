# Code Review: P5-009

**Task:** Configuration file: load config.toml defaults for precision, notation, angle, history_size
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-009-config-toml

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.IO.Tests/ConfigLoaderTests.cs` | — | No tests for notation rejection paths: (a) wrong type — `notation = 42` should produce a `Warning[config]` and null notation; (b) wrong value / wrong case — `notation = "SCIENTIFIC"` should produce a `Warning[config]` and null notation. The implementation at `ConfigLoader.cs:122–142` handles both cases correctly but coverage confirms lines 125–127 (wrong-type branch) and 135–140 (wrong-value / null switch arm + warning) are never executed by the test suite. The analogous `angle` rejection paths have `Parse_AngleWrongCase_Rejected` and `Parse_AngleRadiansWord_Rejected`; `notation` has no equivalents. | Add `Parse_NotationWrongType_Rejected` (e.g., `notation = 42`) and `Parse_NotationWrongCase_Rejected` (e.g., `notation = "SCIENTIFIC"`) asserting `result.Notation is null`, `Assert.Single(result.Warnings)`, and `result.Warnings[0].Kind == "config"`. Mirror the existing `Parse_AngleWrongCase_Rejected` pattern. |
| 2 | Low | Test Quality | `tests/Calc.IO.Tests/ConfigLoaderTests.cs` | — | No test for angle wrong-type rejection (e.g., `angle = 42`). Lines 147–149 of `ConfigLoader.cs` are not covered. The plan listed `Parse_AngleWrongCase_Rejected` and `Parse_AngleRadiansWord_Rejected` but omitted the wrong-type case. By contrast, `Parse_PrecisionWrongType_Rejected` (wrong type for precision) is tested. | Add `Parse_AngleWrongType_Rejected` asserting `result.AngleMode is null`, `Assert.Single(result.Warnings)`, warning kind `"config"`, and message containing `"angle"`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `ConfigLoader` never throws; all IO exceptions caught and converted to `ConfigResult.Empty`. Per-key schema errors emit one `CalcWarning("config", …)` each. Whole-file parse error emits exactly one warning. `ConfigResult.Warnings` is `IReadOnlyList<CalcWarning>` (correct structured type, not pre-formatted strings). |
| Input Validation | PASS | `precision` overflow fix (iteration 2) correctly casts to `long` first with `[1, 999]` range check before `(int)` cast. `history_size` uses the same `long` pattern. All enum strings are case-sensitive lowercase, matching `--angle`/`--notation` flag semantics. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. XML doc comments on all public types and methods. No stuttering. |
| Code Organization | PASS | `Calc.Core` has zero I/O. `ConfigLoader` and `ConfigResult` live in `Calc.IO`. Dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core` respected. Tommy package pinned to `Calc.IO.csproj` only. Double-load eliminated (iteration 1 fix: `RunReplWithSettings` path reuses already-derived `request.Settings`). |
| Correctness | PASS | Precedence `flags > config > defaults` correctly implemented via nullable `precisionOpt`, `notationOpt`, `angleOpt` in `ParseArgs` with null-coalescing overlay. `Session.Evaluate(string)` now uses `Settings.Notation` instead of hardcoded `Auto`. `ReplEngine` 5-arg ctor seeds `_initialSettings` and calls `session.ApplySettings(_initialSettings)` at `Run()` start. |
| Test Quality | FAIL | All seven task behaviors covered at integration level. Golden tests cover notation/angle/precision settings. Unit-test coverage is 86.5% line / 86.4% branch for `ConfigLoader`. Three code paths are uncovered: `notation` wrong-type (lines 125–127), `notation` wrong-value (lines 135–140), and `angle` wrong-type (lines 147–149). The analogous `precision` wrong-type is covered; the gap is in the `notation` and `angle` branches. |

## Test Coverage
- Overall coverage: 94.3% (CI gate, exceeds 80% threshold)
- ConfigLoader coverage: 86.5% line / 86.4% branch
- Missing coverage: `notation` wrong-type path (lines 125–127), `notation` wrong-value path (lines 135–140), `angle` wrong-type path (lines 147–149). All are in `ConfigLoader.cs → ParseDisplaySection`.

## Summary

The implementation is correct and well-structured: all seven task behaviors are exercised by integration tests, the `--help` text documents the config path and recognised keys, the fixture file is wired into the test project, and the prior Critical overflow bug (`precision` Int64→Int32) and Medium double-load issue are cleanly resolved. Two test gaps remain: the `notation` rejection paths (wrong type and wrong value/case) have no unit tests, and the `angle` wrong-type path is also untested — both are exercised via valid happy-path tests only. These are the equivalents of the `Parse_PrecisionWrongType_Rejected` test that does exist for `precision`. Add the three missing tests to close coverage on the rejection branches.
