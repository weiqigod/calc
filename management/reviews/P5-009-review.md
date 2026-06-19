# Code Review: P5-009

**Task:** Configuration file: load config.toml defaults for precision, notation, angle, history_size
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-009-config-toml

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `ConfigLoader` never throws: IO exceptions caught and converted to `ConfigResult.Empty`. Whole-file parse error → exactly one `CalcWarning("config", …)`. Per-key schema errors → one `CalcWarning` each; valid keys still applied. `ConfigResult.Warnings` is `IReadOnlyList<CalcWarning>` (structured type, not pre-formatted string). Exit code unaffected. |
| Input Validation | PASS | `precision` uses `long` range check `[1, 999]` (999 = .NET F-specifier ceiling) before `(int)` cast — guards against Int64→Int32 overflow wrap-around. `history_size` mirrors same pattern with `[1, 1_000_000]`. Enum strings are case-sensitive lowercase matching `--angle`/`--notation` flag rules. `null` guard on `Load(path)` via `File.Exists` before read. |
| Naming | PASS | `PascalCase` types/members (`ConfigLoader`, `ConfigResult`, `ResolvePath`, `Load`, `Parse`), `camelCase` locals/params, `_camelCase` private fields (`_initialSettings` in `ReplEngine`). XML doc comments on all public types and members. No stuttering or redundant qualifiers. |
| Code Organization | PASS | `Calc.Core` has zero I/O. `ConfigLoader` and `ConfigResult` live in `Calc.IO`. Tommy pinned only in `Calc.IO.csproj`. Dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core` respected. Double-load eliminated: `--repl` → `RunRepl()` (loads once, delegates to `RunReplWithSettings`); `ParseArgs` fall-through → `RunReplWithSettings(request.Settings)` (reuses already-derived settings). |
| Correctness | PASS | Precedence `flags > config > defaults` correctly implemented via nullable `precisionOpt`/`notationOpt`/`angleOpt` in `ParseArgs` with null-coalescing overlay (`flagOpt ?? config.Field ?? default`). `Session.Evaluate(string)` uses `Settings.Notation` instead of hardcoded `Auto`. `ReplEngine` 5-arg ctor seeds `_initialSettings`; `Run()` calls `session.ApplySettings(_initialSettings)` at startup. `CalcSettings` gains `Notation` and `HistorySize` fields with correct defaults. |
| Test Quality | PASS | All 7 task behaviors covered at integration level. Golden tests cover precision/angle/notation/engineering. ConfigLoader unit tests cover: happy-path overlay, all angle values, notation theory, history_size, syntax errors, unknown keys, unknown sections, precision zero/negative/wrong-type/huge, notation wrong-type/wrong-case, angle wrong-case/wrong-type/radians-word, history_size huge, empty string, future-key silent ignore. `ReplEngine` seeded-settings test confirms prompt and evaluation. `Session.Evaluate_NoArg_UsesSettingsNotation_Scientific` confirms notation threading. Path-resolution and file-load tests present. |

## Test Coverage
- Overall CI coverage: 94.3% (passes 80% gate)
- ConfigLoader coverage: 93.98% line / 95.45% branch
- Missing coverage: one uncovered branch within the `ref precision` pass-through when the `AsInteger` node exists AND value passes the range check but has a type-coercion edge — not a real gap; the uncovered portion is an implicit compiler-generated path in the pattern matching, not user-visible logic. All user-visible branches are covered.

## Summary

All seven task behaviors are exercised by integration tests, the `--help` text documents the config.toml path and recognised keys, the `testdata/config-fixture/calc/config.toml` fixture is wired into the test project, and all prior critical and medium findings from iterations 1–3 have been resolved (double-load eliminated, `CalcWarning` structured type, Int32 overflow guard, all rejection-path tests for notation and angle). The implementation is correct, well-tested, and conforms to all project standards.
