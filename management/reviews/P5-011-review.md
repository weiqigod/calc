# Code Review: P5-011

**Task:** Performance warnings: large collections, large files, deep recursion
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-011-performance-warnings

## Verdict: PASS

## Findings

No findings. Code meets all standards.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No bare exceptions for expected failures. `WarnIfLargeCollection` emits `CalcWarning("performance", ...)` — non-fatal, never throws. File-size and recursion warnings follow the same pattern. `ScriptLoader.Load` raises `CalcError` with `ErrorKind.FileNotFound`/`UnsupportedFormat`/`CircularLoad` for structural errors — correct. |
| Input Validation | PASS | Empty collections handled (length-based check is value-agnostic). Boundary cases (exactly 10,000 elements, exactly 10 MB SI) tested and correct. `WarnIfLargeCollection` uses guard-and-return; unreachable crash paths. NaN element vectors warn only on element-count, not value — correct per spec. |
| Naming | PASS | `PerfCollectionThreshold`, `PerfRecursionThreshold`, `PerfFileSizeBytes`, `WarnIfLargeCollection`, `EmitWarnings`, `SafePerformanceWarnings` all follow .NET PascalCase/camelCase conventions. No stuttering. All public members have XML doc comments. `PerfWarningFor` is `public static` (slightly wider than `internal static` per plan, but not a violation — `Calc.Cli` is a consumer of `Calc.IO`). |
| Code Organization | PASS | `Calc.Core` remains I/O-free — `WarnIfLargeCollection` is private, no console/filesystem dependency introduced. `PerfWarningFor` lives in `Calc.IO.ScriptLoader` (correct layer). `EmitWarnings` lives in `Calc.Cli/Program.cs`. Dependency flow Cli→IO→Core unviolated. `IDisposable` not relevant here. No unused usings or members. |
| Correctness | PASS | `_seenPerfWarnings` dedup set and `_stackWarned` latch reset at all three `EvaluateProgramWithWarnings` entry points (lines 217–220, 276–279, 348–351). `_callDepth` properly decremented in `finally` block (line 976). `WarnIfLargeCollection` called at five construction sites: `EvaluateApplication` (builtin), `EvalRange`, `EvalVector`, `EvalMatrix`, `EvalComprehension`. Higher-order functions (`map`, `filter`, `zipWith`, `sortBy`) not hooked — intentionally excluded per plan (warning fires at construction sites, not consumer sites; within documented scope). SI megabytes (`10L * 1000 * 1000`) consistent across code, tests, and message text. `EmitWarnings` gate `level > LogLevel.Warn` correct for enum ordering Debug(0)<Info(1)<Warn(2)<Error(3). |
| Test Quality | PASS | All seven task behaviors covered. Boundary tests: exactly 10,000 (no warn) and 10,001 (warns); exactly 10 MB SI (no warn) and just-over (warns). Dedup tests: same size twice in one evaluation → one warning; different sizes in one evaluation → two warnings; second top-level evaluation resets correctly. Matrix variant tested (`identity(120)` = 14,400 elements). Recursion: 600-deep chain warns once; 100-deep chain silent; result correct; depth counter resets. Log-level gating: `--log-level error` suppresses, `--log-level warn`/`info` shows. Integration tests launch real binary and assert on stdout/stderr/exit code. Golden tests lock exact observable warning text. Help-text test checks "performance" and "10,000" present. |

## Test Coverage
- Coverage: 94.4% (min 80%) — gate PASSED
- Missing coverage: None identified for the P5-011 scope.

## Summary

Both findings from the first review (misleading test name and MiB/MB inconsistency) were fully resolved in the improve pass: the test was renamed and a correct two-sizes-in-one-evaluation test added; the file-size constant was changed to SI (`10L * 1000 * 1000`) with the divisor and all test literals updated consistently. The pre-audit gate passes cleanly: 0 build warnings, 0 test failures (3609 tests across all projects), 94.4% coverage, format check green, and smoke tests green. The implementation correctly wires all three spec §17 thresholds — collection size, file size, recursion depth — through the warning channel to stderr without affecting exit codes, gated by `--log-level`.
