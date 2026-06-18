# Improvement Report: P3-020

**Task:** JSON output for vectors and matrices, and sample scripts
**Date:** 2026-06-18
**Review:** management/reviews/P3-020-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `--show-expr` with a function definition causes `JsonValueFormatter.FormatValue(FunctionValue)` to throw `InvalidOperationException`, escaping `TryRunJson`'s `CalcError`-only catch and surfacing as `Error[runtime]` (exit 3) | Added `not Types.FunctionValue` pattern guard in `TryRunJson`'s `showExpr` branch (Interpreter.cs:80). Function bindings are silently skipped — they have no JSON-serialisable value per spec §10. Tests added: `Format_ShowExpr_FunctionDef_SkipsBinding`, `Format_ShowExpr_FunctionDefThenCall_EmitsOnlyCallResult`. | ✓ tests pass |
| 2 | Medium | `SourceSlice` drops the leading `(` for parenthesized expressions because the parser's `ParseAtom` LParen arm returns the inner node directly (span starts after `(`). Produces `"3+4i) Ohm"` instead of `"(3+4i) Ohm"`. | Extended `SourceSlice` to check whether the char immediately before the computed offset is `(` and, if so, step left by one. Also extends right over the matching `)` when the span ends just before it (bare `(expr)` with no trailing unit). Tests added: `Format_ParenthesizedExpr_RoundTripsCorrectly` theory covering `(3+4i) Ohm`, `(5) m`, and `(2 + 3)`. | ✓ tests pass |
| 3 | Medium | No integration test for `--show-expr` at all; would have caught finding #1. | Added `Cli_JsonFormat_ShowExpr_FunctionDef_DoesNotCrash` integration test asserting exit 0, `"results":[]`, and empty stderr. | ✓ tests pass |
| 4 | Low | No integration test for `-f` + `--format json` combination. | Added `Cli_RunFile_JsonFormat_EmitsJsonEnvelopeExit0` integration test using `collections.calc`, asserting envelope structure and compact vector value `[2,4,6,8,10]`. | ✓ tests pass |
| 5 | Low | No integration test for non-`.calc` file extension returning exit 4. | Added `Cli_RunFile_NonCalcExtension_Exit4` integration test asserting exit 4 and `Error[unsupported]` in stderr. | ✓ tests pass |
| 6 | Low | `using System.Collections.Immutable;` unused in `JsonValueFormatter.cs`. | Removed the unused using directive. | ✓ build 0 warnings |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (2814 tests: 1974 + 434 + 324 + 73 + 9) |
| `dotnet format --verify-no-changes` | PASS |
| `python3 scripts/gen-golden.py --check` | PASS (314 golden examples, no change) |
| Coverage | ~94.8% (Calc.Core, above 80% minimum) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `0d3cb58` | fix(json): remove unused System.Collections.Immutable using | #6 |
| `b269991` | fix(json): skip FunctionValue bindings in TryRunJson with --show-expr | #1 |
| `7762da7` | fix(json): recover leading '(' in SourceSlice for parenthesized expressions | #2 |
| `9afc1cc` | test(cli): add --show-expr, -f+json, and non-.calc extension tests | #3, #4, #5 |

## Summary

6/6 findings resolved. 0 deferred.
