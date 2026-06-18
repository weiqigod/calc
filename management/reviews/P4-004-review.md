# Code Review: P4-004

**Task:** JSON import: vars-seed shape with unit attachment and json-parse errors
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-004-json-vars-seed-units
**Iteration:** 3

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` used throughout. `JsonException` caught and re-thrown as `ErrorKind.JsonParse` with extracted token detail (`"at line N: unexpected token 'T'"` or fallback `"invalid JSON"`). `UnknownUnit`/`Parse` propagate from `UnitValueOps.AttachUnit` through `ProcessVarsFormat`. `UnitFold.Build` throws `InvalidOperationException` (explicit) for the programmer-bug empty-factors case — correctly classified as a programmer bug, not a user error. No bare exceptions for expected failures. |
| Input Validation | PASS | Empty `vars` → 0 bindings, 0 warnings (tested). Missing `value` key in entry → skip with warning (tested). Unknown unit → `UnknownUnit` aborts load (tested). Malformed unit (`"m/"`) → `Parse` aborts load (tested at both unit-ops level and pipeline level). `GetString()` on a JSON string element is safe; `!` is correct and now has a justification comment per CLAUDE.md. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. No stuttering. XML doc comments on all new public types and members: `UnitValueOps`, `UnitFold`, `Parser.ParseUnitExpression`, `ImportedBinding.Descriptor`, `ErrorKind.JsonParse`. Interface names and parameter names are idiomatic. |
| Code Organization | PASS | `Calc.Core` boundary maintained: `UnitValueOps` and `UnitFold` are in Core with no I/O/console/filesystem dependencies. `JsonPipeline` in `Calc.IO` delegates unit parsing to Core. Dependency flow is one-way. `JsonDocument` disposed correctly with `using (doc) { }` after the try/catch split. |
| Correctness | PASS | `decimal` used throughout. `SourceSpan.None` used correctly for file-level JSON errors (no column info). `UnitFold.Build` mirrors `Evaluator.BuildUnitDimension` for single-atom temperature units (offset preservation). `NormalizeDisplayName` called to canonicalize compound units (e.g. `kg*m/s^2` → `N`). Unit-bearing vector is correctly stamped via `value with { Unit = ... }`. Integer-with-unit path covered by `IntegerValue { Unit: not null }` arm in `Descriptor`. JSON token extraction uses `Regex.Match` on structured STJ prefix — deterministic and culture-stable. `JsonException.LineNumber` handled correctly: 0-based nullable → `(ex.LineNumber ?? 0) + 1`. `VectorValue` descriptor ignores unit (shows "vector, N values") as per spec §11. |
| Test Quality | PASS | All 6 task behaviors covered by dedicated unit and integration tests. Both `ErrorKind.UnknownUnit` and `ErrorKind.Parse` propagation exercised at the pipeline level. `UnitFold.Build` multi-factor loop paths covered (`m^2` exponent≠1 path, `m/s` denominator-factor path). Golden tests for `params.json` fixture (`Golden_ParamsJson_VarsSeed_SummaryWithUnits`, `Golden_ParamsJson_G_RendersWithUnit`). Integration test exercises real binary with vars-seed load and bad.json error case. Assertions are specific: exact `ErrorKind`, exact message format for json-parse. `[Theory]` used for multiple integer-vs-float cases. |

## Resolved Findings (Iterations 1–2)

| Iteration | Finding | Status |
|-----------|---------|--------|
| 1 | json-parse message format: now extracts token via regex; tests assert exact `"at line N: unexpected token 'T'"` with generic fallback | Resolved ✓ |
| 1 | `Process_VarsSeed_MalformedUnit_ThrowsParse` added to cover `ErrorKind.Parse` propagation path | Resolved ✓ |
| 1 | `UnitFold.Build` now has explicit `InvalidOperationException` guard with doc update | Resolved ✓ |
| 1 | `UnitFold.Build` multi-factor loop paths covered by two new `UnitValueOpsTests` | Resolved ✓ |
| 2 | `unitEl.GetString()!` null-forgiving operator now has justification comment on line 130 | Resolved ✓ |

## Test Coverage
- Coverage: 94.9% (min 80% — passes)
- Missing coverage: none in changed code paths that represent distinct behaviors

## Summary

All five findings from iterations 1–2 are confirmed resolved. The implementation is architecturally sound: `UnitValueOps` lives in `Calc.Core` with no I/O dependencies, `JsonPipeline` in `Calc.IO` delegates cleanly to Core, and `UnitFold.Build` mirrors the evaluator's `withUnit` path exactly. Test coverage is 94.9% with all six spec behaviors exercised by unit, golden, and integration tests. No new findings.
