# Code Review: P5-011

**Task:** Performance warnings: large collections, large files, deep recursion
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-011-performance-warnings

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | 2711 | Test method `Eval_TwoDifferentLargeSizes_WarnsTwice` has a misleading name. The test only verifies the second top-level evaluation (zeros(30000)) produces one warning; it does NOT verify that two different sizes in a single evaluation produce two separate warnings. The comment on line 2718 confirms this ("Each top-level evaluation resets; zeros(30000) in isolation → one perf warning"), directly contradicting the name "WarnsTwice". | Rename to `Eval_SecondEvalWithDifferentSize_ProducesItsOwnWarning` or add a new test that evaluates `zeros(20000); zeros(30000)` in a single `Evaluate()` call and asserts two `performance` warnings, covering the distinct-messages path of the dedup set. |
| 2 | Low | Correctness | `src/Calc.IO/ScriptLoader.cs` | 47–53 | `PerfFileSizeBytes = 10L * 1024 * 1024` is 10 MiB (10,485,760 bytes), but the warning message and help text display it as "10 MB" (which conventionally means 10,000,000 bytes in SI). The `mb` formatter at line 48 also divides by 1,048,576 (binary MiB) while labelling the result "MB". This creates a small but visible inconsistency: a 10,500,000-byte file shows "~10 MB" in the warning, but a 10,000,001-byte file (just over 10 SI-megabytes) would not trigger the warning because it is under 10 MiB. | Either (a) change the constant to `10L * 1000 * 1000` (SI megabytes) to match the documented "10 MB" threshold, updating the `mb` divisor to `1_000_000.0`, or (b) display "MiB" in the message to match the binary threshold. Option (a) is simpler and matches spec §17's literal wording. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No bare exceptions for expected failures. `WarnIfLargeCollection` uses the `CalcWarning` channel, not throws. File-size errors are properly raised as `CalcError` with appropriate `ErrorKind`. |
| Input Validation | PASS | Empty collections, boundary values (exactly 10,000 elements, exactly 10 MiB), NaN propagation all handled correctly. `WarnIfLargeCollection` uses a guard-and-return pattern; no crash paths reachable. |
| Naming | PASS | `PerfCollectionThreshold`, `PerfRecursionThreshold`, `PerfFileSizeBytes`, `WarnIfLargeCollection`, `EmitWarnings`, `SafePerformanceWarnings` all follow conventions. One misleading test name (finding #1). |
| Code Organization | PASS | `Calc.Core` remains I/O-free. `WarnIfLargeCollection` is private to the Evaluator. `PerfWarningFor` is `public static` on `ScriptLoader` (Calc.IO) enabling CLI reuse — correct placement. Dependency flow Cli→IO→Core unviolated. |
| Correctness | PASS | Boundary conditions (>10,000 vs ≤10,000; `_stackWarned` latch; dedup-set reset at each `EvaluateProgramWithWarnings` entry) implemented correctly. Higher-order functions (map/filter/sortBy/zipWith/reduce) intentionally excluded from `WarnIfLargeCollection` per the plan — warning fires on construction sites, not consumer sites; dedup suppresses repeated messages from same-size results. |
| Test Quality | PASS (with caveat) | All seven task behaviors have at least one test. Boundary cases (exactly 10,000/10 MiB, just-over), dedup, reset across evaluations, matrix variant, recursion warning emission and depth-counter reset, log-level gating, help-text documentation all covered. Golden tests lock the exact observable text. Integration tests launch the real binary and assert stderr/stdout/exit code. One misleading method name (finding #1). |

## Test Coverage
- Coverage: 94.4% (min 80%) — gate PASSED
- Missing coverage: None identified for the P5-011 scope. The single-evaluation "two different sizes produce two warnings" scenario (finding #1) is the only gap.

## Summary

The implementation is solid: all three performance-warning thresholds (collections, files, recursion) are wired correctly, properly deduplicated, gated by `--log-level`, routed to stderr, and backed by thorough tests at every layer. The pre-audit gate (build, tests, coverage, format, smoke) passed with 0 failures and 94.4% coverage. Two Low-severity issues were found: a misleading test name that could confuse future maintainers about the dedup-in-single-evaluation path, and a MB/MiB inconsistency in the file-size threshold that means the effective soft limit is 10 MiB (10,485,760 bytes) even though every user-visible surface says "10 MB".
