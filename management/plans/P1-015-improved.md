# Improvement Report: P1-015

**Task:** NaN literal, propagation through arithmetic, comparison semantics
**Date:** 2026-06-16
**Review:** management/reviews/P1-015-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | Class-level XML doc for `TokenKind` enum did not mention the newly added `NaN` keyword in its summary list. | Added `the <c>NaN</c> not-a-number literal keyword,` to the enum's class-level `<summary>` alongside the other keyword mentions in `src/Calc.Core/Lexing/TokenKind.cs`. | ✓ tests pass |
| 2 | Low | `Cli_NaNSemantics_PrintsResultExit0` integration test covered `NaN < 5` and `NaN > 5` but not `NaN <= 5` and `NaN >= 5`, leaving two ordering comparisons unexercised through the real binary. | Added `[InlineData("NaN <= 5", "false")]` and `[InlineData("NaN >= 5", "false")]` to the theory in `tests/Calc.Integration.Tests/CliTests.cs`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (1067 tests: 670 core, 201 integration, 128 golden, 59 repl, 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.7% (Calc.Core; min 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 1d7dea6 | fix(core): add NaN to TokenKind doc and expand NaN comparison integration tests | #1, #2 |

## Summary

2/2 findings resolved. 0 deferred.
