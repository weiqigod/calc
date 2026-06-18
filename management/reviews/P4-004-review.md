# Code Review: P4-004

**Task:** JSON import: vars-seed shape with unit attachment and json-parse errors
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-004-json-vars-seed-units

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Spec Compliance | `src/Calc.IO/JsonPipeline.cs` | 47 | The error message `"at line {line}: invalid JSON"` diverges from the spec §11 example: `Error[json-parse] at line 8: unexpected token ']'`. The spec shows the actual JSON token detail in the message; the implementation uses a generic `"invalid JSON"`. The plan documents this as deliberate (STJ messages are culture-variant), but the spec is authoritative over behaviour. | Either include `ex.Message` (trimmed/normalized) for the token detail, or add a spec-deviation note to the architecture doc and get explicit sign-off. The integration test only asserts `Contains("at line")`, not the full format. |
| 2 | Medium | Test Quality | `tests/Calc.IO.Tests/JsonPipelineTests.cs` | — | No test for a malformed unit string in the vars-seed path (e.g. `"unit":"m/"`). `UnitValueOpsTests` has `AttachUnit_MalformedUnit_ThrowsParse`, but `JsonPipelineTests` does not exercise `ErrorKind.Parse` propagation from a bad unit in `ProcessVarsFormat`. The behavior "unknown/malformed unit aborts the load" is partially covered (only `UnknownUnit`; `Parse` path is untested at pipeline level). | Add `Process_VarsSeed_MalformedUnit_ThrowsParse` to `JsonPipelineTests.cs`: `Assert.Throws<CalcError>` with `Assert.Equal(ErrorKind.Parse, ex.Kind)`. |
| 3 | Low | Documentation | `src/Calc.Core/Units/UnitFold.cs` | 21-24 | XML doc comment says `<exception cref="InvalidOperationException">` for empty factors, but the actual thrown exception when `acc` is null at line 60 is `NullReferenceException` (null dereference via `acc!.Value`). The `!` suppresses the warning, but the doc is incorrect. | Change the doc to `<exception cref="InvalidOperationException">` or restructure the code to explicitly throw `new InvalidOperationException(...)` when `unitExpr.Factors` is empty. |
| 4 | Low | Test Quality | `tests/Calc.Core.Tests/UnitValueOpsTests.cs` | — | No test for a single-factor unit with exponent ≠ 1 (e.g. `"m^2"`) or a leading-denominator unit (e.g. `"/s"`). These exercise the multi-factor loop path in `UnitFold.Build`, specifically the denominator-first initialisation (`sign < 0` branch). | Add `AttachUnit_SingleFactorExponentN_StampsDimension` (e.g. `"m^2"`) and `AttachUnit_LeadingDenominator_ThrowsOrHandles` tests. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` used throughout. `JsonException` correctly caught and re-thrown as `ErrorKind.JsonParse`. `UnknownUnit`/`Parse` propagate from `AttachUnit`. No bare exceptions for expected failures. |
| Input Validation | PASS | `null` not possible (non-nullable params with `!` justified). Empty `vars` → 0 bindings, 0 warnings (tested). Missing `value` key → skip with warning (tested). Empty unit string would raise `ErrorKind.Parse` via the lexer/parser path. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals. No stuttering. XML doc comments on all public types and members. `UnitValueOps`, `UnitFold`, `ParseUnitExpression` all appropriately named. |
| Code Organization | PASS | `Calc.Core` boundary respected — `UnitValueOps` and `UnitFold` are in `Calc.Core`, no I/O dependencies. `JsonPipeline` in `Calc.IO` correctly delegates unit parsing to Core. Dependency flow correct. |
| Correctness | PASS | `decimal` used throughout. `SourceSpan.None` used correctly for file-level JSON errors (no column info). `UnitFold.Build` mirrors `Evaluator.BuildUnitDimension` for single-atom temperature units. `NormalizeDisplayName` called to canonicalize compound units (`kg*m/s^2` → `N`). Vector with declared unit is correctly stamped via `value with { Unit = ... }`. `JsonDocument` disposal handled correctly with `using (doc) { ... }` after the try-catch split. |
| Test Quality | FAIL | Good happy-path and error coverage overall. Missing: (1) `ErrorKind.Parse` path via malformed unit in `JsonPipelineTests`; (2) `UnitFold.Build` single-factor exponent≠1 and leading-denominator paths untested in `UnitValueOpsTests`. Integration test covers the observable end-to-end. Golden tests for `params.json` fixture are present. |

## Test Coverage
- Coverage: 94.9% (min 80% — passes)
- Missing coverage: `UnitFold.Build` single-factor-exponent-not-1 branch; `JsonPipeline.ProcessVarsFormat` malformed-unit path.

## Summary

The implementation is architecturally sound: the `Calc.Core`/`Calc.IO` boundary is respected, error handling uses `CalcError` throughout, and the spec §11 vars-seed observable is correctly implemented. Two medium issues require attention: the `json-parse` error message format diverges from the spec example (omits the token detail), and the malformed-unit `ErrorKind.Parse` propagation path is not tested at the pipeline level. Two low-severity documentation/test-gap issues complete the list. No critical or high-severity issues were found.
