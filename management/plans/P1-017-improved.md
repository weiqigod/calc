# Improvement Report: P1-017 (Iteration 2)

**Task:** String literals with equality-only semantics
**Date:** 2026-06-16
**Review:** management/reviews/P1-017-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `"a" + NaN` / `NaN * "a"` / `NaN - "a"` returned `NaN` (exit 0) instead of `Error[type]` (exit 3). The NaN dominance short-circuit in `EvaluateBinary` ran BEFORE the string type guard, bypassing spec §12 ("strings cannot participate in arithmetic") for NaN operands. | Added an explicit `StringValue` guard in `EvaluateBinary` before the NaN propagation block. If either operand is a `StringValue`, `ToDecimalOperand` is called immediately, surfacing `ErrorKind.Type` before NaN short-circuit can fire. Added 6 new theory cases covering all symmetric string+NaN arithmetic combinations. | ✓ tests pass, binary verified |

### Iteration 1 Findings (previously resolved)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 2 | Low | `Cli_StringExpression_PrintsResultExit0` missing `Assert.Equal(string.Empty, result.Stderr.Trim())` — a spurious stderr write would not be caught | Added the stderr assertion after the Stdout assertion | ✓ tests pass |
| 3 | Low | `Evaluate_StringNonEqualityOperation_RaisesTypeError` theory missing `>=` ordering case | Added `[InlineData("\"a\" >= \"b\"")]` to the theory | ✓ tests pass |
| 4 | Low | `TokenKind` enum-level `<summary>` doc comment did not mention the new `String` token kind | Added `double-quoted string literals (<c>"..."</c>)` to the category enumeration in the summary | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (1109 tests across all projects) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 96.5% (Calc.Core) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| ee2a022 | fix(tests): address P1-017 review findings | #2, #3, #4 |
| e190466 | fix(evaluator): guard string operands before NaN short-circuit in EvaluateBinary | #1 |

## Binary Verification

```bash
$ dotnet run --project src/Calc.Cli -- -e '"a" + NaN'
Error[type] at col 5: arithmetic operands must be numbers, not strings
  hint: strings are display-only; they support == and != only
# Exit code: 3

$ dotnet run --project src/Calc.Cli -- -e 'NaN * "a"'
Error[type] at col 5: arithmetic operands must be numbers, not strings
# Exit code: 3

$ dotnet run --project src/Calc.Cli -- -e 'NaN + 5'
NaN
# Exit code: 0  (NaN behavior preserved)

$ dotnet run --project src/Calc.Cli -- -e '"a" == "a"'
true
# Exit code: 0  (string equality preserved)
```

## Summary

1/1 Critical finding resolved. 4/4 total findings resolved across both improvement iterations. 0 deferred.

The Critical bug was a subtle ordering error: the NaN dominance short-circuit in `EvaluateBinary` fired before any string type guard, causing `"a" + NaN` to silently return `NaN` (exit 0) instead of raising `Error[type]` (exit 3). The fix adds a 4-line string guard before the NaN block. All existing NaN propagation behavior (`NaN + 5` → `NaN`, `NaN / 0` → `NaN`) and string equality behavior remain intact.
