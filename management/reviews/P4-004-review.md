# Code Review: P4-004

**Task:** JSON import: vars-seed shape with unit attachment and json-parse errors
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-004-json-vars-seed-units
**Iteration:** 2

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Documentation | `src/Calc.IO/JsonPipeline.cs` | 130 | `unitEl.GetString()!` uses a null-forgiving operator without a one-line justification comment. CLAUDE.md: "do not silence with `!` (null-forgiving) without a one-line justification." The suppression is correct (line 127 guards `unitEl.ValueKind == JsonValueKind.String`, and `JsonElement.GetString()` returns non-null for String-kind elements), but the justification is absent. | Add `// ! justified: ValueKind == String is checked on line 127; GetString() is non-null for string-kind elements.` immediately before or after the call. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` used throughout. `JsonException` caught and re-thrown as `ErrorKind.JsonParse` with extracted token detail (`"at line N: unexpected token 'T'"` or fallback `"invalid JSON"`). `UnknownUnit`/`Parse` propagate from `UnitValueOps.AttachUnit` through `ProcessVarsFormat`. `UnitFold.Build` throws `InvalidOperationException` (explicit) for the programmer-bug empty-factors case. No bare exceptions for expected failures. |
| Input Validation | PASS | Empty `vars` → 0 bindings, 0 warnings (tested). Missing `value` key in entry → skip with warning (tested). Unknown unit → `UnknownUnit` aborts load (tested). Malformed unit (`"m/"`) → `Parse` aborts load (tested at both unit-ops level and pipeline level). `GetString()` on a JSON string element is safe; `!` is correct but undocumented. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. No stuttering. XML doc comments on all new public types (`UnitValueOps`, `UnitFold`, `ParseUnitExpression`, `ImportedBinding.Descriptor`). Interface names and parameter names are idiomatic. |
| Code Organization | PASS | `Calc.Core` boundary maintained: `UnitValueOps` and `UnitFold` are in Core with no I/O/console/filesystem dependencies. `JsonPipeline` in `Calc.IO` delegates unit parsing to Core. Dependency flow is one-way. `JsonDocument` disposed correctly with `using (doc) { }` after the try/catch split. |
| Correctness | PASS | `decimal` used throughout. `SourceSpan.None` used correctly for file-level JSON errors (no column info). `UnitFold.Build` mirrors `Evaluator.BuildUnitDimension` for single-atom temperature units (offset preservation). `NormalizeDisplayName` called to canonicalize compound units. Unit-bearing vector is correctly stamped via `value with { Unit = ... }`. Integer-with-unit path covered by `IntegerValue { Unit: not null }` arm in `Descriptor`. JSON token extraction uses `Regex.Match` on structured STJ prefix — deterministic and culture-stable. `JsonException.LineNumber` handled correctly: 0-based nullable → `(ex.LineNumber ?? 0) + 1`. |
| Test Quality | PASS | All 6 task behaviors covered by dedicated tests. Both `ErrorKind.UnknownUnit` and `ErrorKind.Parse` propagation exercised at the pipeline level. `UnitFold.Build` multi-factor loop paths covered (`m^2` exponent≠1 path, `m/s` denominator-factor path). Golden tests for `params.json` fixture. Integration test exercises real binary with vars-seed load + bad.json error case. Test assertions are specific (exact `ErrorKind`, exact message format for json-parse). |

## Test Coverage
- Coverage: 94.9% (min 80% — passes)
- Missing coverage: none in changed code paths

## Iteration 1 Findings Status

All four findings from iteration 1 are confirmed resolved:
- Finding #1 (Medium): json-parse message format now extracts token via regex; tests assert exact format `"at line N: unexpected token 'T'"` with generic fallback. ✓
- Finding #2 (Medium): `Process_VarsSeed_MalformedUnit_ThrowsParse` added to `JsonPipelineTests.cs`. ✓
- Finding #3 (Low): `UnitFold.Build` now has explicit `InvalidOperationException` guard; doc updated to "Thrown (explicitly)". ✓
- Finding #4 (Low): `AttachUnit_SingleFactorExponentNotOne_FoldsThroughLoop` and `AttachUnit_NumeratorOverDenominator_FoldsDenominatorFactor` added to `UnitValueOpsTests.cs`. ✓

## Summary

The implementation is architecturally sound and all iteration 1 findings are resolved. One new low-severity finding: a null-forgiving `!` on `unitEl.GetString()!` in `JsonPipeline.cs` line 130 that is correct but lacks the project-required one-line justification comment. All behaviors are covered by tests, coverage is 94.9%, and the pre-audit gate passes cleanly.
