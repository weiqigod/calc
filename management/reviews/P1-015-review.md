# Code Review: P1-015

**Task:** NaN literal, propagation through arithmetic, comparison semantics
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-015-nan-literal-propagation

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Naming / Docs | `src/Calc.Core/Lexing/TokenKind.cs` | 3–13 | Class-level XML doc comment lists `let`, `true`/`false`, `if`/`then`/`else` but does not mention the newly added `NaN` keyword. Every prior keyword addition updated this summary; `NaN` was missed. | Add `the <c>NaN</c> not-a-number literal keyword,` to the enum's class-level `<summary>` alongside the other keyword mentions. |
| 2 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 1055–1069 | `Cli_NaNSemantics_PrintsResultExit0` tests `NaN < 5` and `NaN > 5` through the real binary, but not `NaN <= 5` and `NaN >= 5`. The evaluator unit-test theory covers all six ordering comparisons; the integration test theory covers only four. The task YAML's Definition of Done says "Integration test exercises the real binary (NaN propagation + comparison semantics)"; `<=`/`>=` are part of comparison semantics. | Add `[InlineData("NaN <= 5", "false")]` and `[InlineData("NaN >= 5", "false")]` to `Cli_NaNSemantics_PrintsResultExit0`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with correct `ErrorKind` on all expected failures. `ReservedWord` raised (not `Parse`) for `let NaN = 5`. NaN short-circuit correctly placed before Div/Mod zero-guards so `NaN / 0` → NaN (not `DivisionByZero`). Hints provided where helpful. |
| Input Validation | PASS | Null safety maintained via non-nullable types. Empty input handled by existing paths. `NaN / 0`, `NaN % 0`, `NaN ^ 2`, `-NaN` all tested and handled correctly. |
| Naming | PASS (with Low finding) | New symbols follow conventions: `NaNValue`, `NaNLiteral`, `TokenKind.NaN`. XML doc comments on all public types. Class-level enum summary has the minor gap noted in Finding #1. |
| Code Organization | PASS | All changes confined to `Calc.Core`, `Calc.Cli`, and test projects. No I/O or console dependency in `Calc.Core`. Dependency flow respected. `NaNValue` is a sealed record (immutable). |
| Correctness | PASS | NaN short-circuit in `EvaluateBinary` is correctly ordered: after relational dispatch (which has its own IEEE NaN rules) and before the complex-promotion and Div/Mod/Pow guards. `ToComplex` is never reached with `NaNValue`. `ValueFormatter.Format` switch is exhaustive. `Evaluator.Evaluate` switch handles `NaNLiteral`. `EvaluateUnary.Negate` handles `NaNValue`; `!NaN` correctly yields a type error (plan-documented decision). |
| Test Quality | FAIL (Low) | Two real-binary cases (`NaN <= 5`, `NaN >= 5`) are verified in evaluator unit tests but not exercised through the binary in the integration test theory. All six behaviors from the task YAML are otherwise covered: literal, arithmetic propagation, equality/inequality, ordering, binding flow-through, and reserved-word enforcement. |

## Test Coverage

- Coverage: 94.7% (min 80%) — passes gate.
- Missing integration-level coverage: `NaN <= 5` and `NaN >= 5` through the real binary.

## Summary

The implementation is correct and complete for all six behaviors in the task YAML. NaN propagation, IEEE comparison semantics, reserved-word enforcement, and the real-binary observable outputs all work as specified. Two Low-severity gaps were found: the `TokenKind` enum class-level doc comment omits the new `NaN` keyword from its summary list, and the integration test theory for ordering comparisons covers only `<` and `>`, missing `<=` and `>=`. Per the all-or-nothing rule these must be fixed before the task can be marked done.
