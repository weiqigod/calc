# Improvement Report: P4-004

**Task:** JSON import: vars-seed shape with unit attachment and json-parse errors
**Date:** 2026-06-18
**Review:** management/reviews/P4-004-review.md (iteration 2)

## Resolved Findings

### Iteration 1 (resolved in prior improve run)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `json-parse` error message `"at line N: invalid JSON"` diverges from spec §11 example — omits offending token detail | Extracted the leading single-quoted token from `JsonException.Message` via an anchored regex. Message renders as `"at line N: unexpected token 'T'"` when token is present; falls back to `"at line N: invalid JSON"`. | ✓ tests pass |
| 2 | Medium | No test for malformed unit string (`"unit":"m/"`) in `JsonPipelineTests` — `ErrorKind.Parse` propagation path untested at pipeline level | Added `Process_VarsSeed_MalformedUnit_ThrowsParse` to `JsonPipelineTests.cs`. | ✓ tests pass |
| 3 | Low | `UnitFold.cs` XML doc says `InvalidOperationException` for empty factors but actual code threw `NullReferenceException` via null-forgiving `acc!.Value` | Added explicit `InvalidOperationException` guard; updated XML doc. | ✓ tests pass |
| 4 | Low | No tests for single-factor exponent≠1 (`"m^2"`) or denominator factor (`"m/s"`) in `UnitValueOpsTests` | Added two tests exercising the multi-factor loop and denominator branch. | ✓ tests pass |

### Iteration 2

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `unitEl.GetString()!` in `src/Calc.IO/JsonPipeline.cs` line 130 used null-forgiving operator without a one-line justification comment (CLAUDE.md: "do not silence with `!` without a one-line justification") | Added `// ! justified: ValueKind == String is checked on line 127; GetString() is non-null for string-kind elements.` immediately before the call. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (3014 total; 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.9% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 2e7ea37 | fix(units): explicit InvalidOperationException guard in UnitFold.Build; add loop-coverage tests | iter1 #3, #4 |
| 31b4fc9 | fix(io): precise json-parse message with extracted token detail; add pipeline tests | iter1 #1, #2 |
| 21376c5 | fix(io): add null-forgiving justification comment in JsonPipeline | iter2 #1 |

## Summary

5/5 findings resolved across both iterations. 0 deferred.
