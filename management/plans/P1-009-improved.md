# Improvement Report: P1-009

**Task:** Constants (pi/tau/e/phi) + function application with core unary math builtins
**Date:** 2026-06-15
**Review:** management/reviews/P1-009-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `CanStartArgument` includes `TokenKind.Minus`, causing `pi - 1` and `let x = 5; x - 3` to be mis-parsed as `FunctionApplication(pi, Negate(1))` instead of subtraction, producing `Error[undefined]` at runtime | Changed `CanStartArgument` to accept the callee `Expr`; `Minus` is only treated as an argument-start token when the callee is a known builtin function name (`BuiltinFunctions.IsBuiltin`). `abs -42` still works (abs is a builtin); `pi - 1` and `x - 3` are now correctly parsed as subtraction. | ✓ tests pass |
| 2 | Critical | No test covering `identifier - expr` made the parser bug in #1 invisible to the entire test suite (346 tests all passed while the regression existed) | Added 5 targeted regression tests: `Parse_ConstantMinusNumber_IsSubtraction`, `Parse_IdentifierMinusIdentifier_IsSubtraction`, `Eval_ConstantMinusNumber_IsSubtraction`, `Eval_LetBoundNameMinusNumber_IsSubtraction`, `Cli_IdentifierMinusExpr_IsSubtractionNotApplication`. | ✓ tests pass |
| 3 | High | `EvaluateApplication` fell through to `BuildUndefinedError` for any non-builtin identifier callee, including names that ARE bound as values (e.g. `let f = 5; f 3` gave `Error[undefined: 'f']` with hint `did you mean 'f'?` — internally incoherent) | Before reaching `BuildUndefinedError`, `EvaluateApplication` now checks `env.TryLookup` and `Constants.Lookup`. If the name IS bound (as a value or constant), `ErrorKind.Type` is thrown with a clear message ("'f' is a value, not a function"). Only truly unknown names fall through to `Undefined`. Added `Eval_BoundValueInFunctionPosition_ThrowsType` and `Cli_BoundValueInFunctionPosition_WritesTypeErrorExit3`. | ✓ tests pass |
| 4 | High | `Floor` and `Ceil` cast to `(long)` without a checked cast or range guard; `floor 9999999999999999999999.5` threw an unhandled `OverflowException` that the CLI rendered as bare `Error[runtime]`, violating the completeness contract | Added `ErrorKind.Overflow` to the enum. Both `Floor` and `Ceil` now use `checked((long)...)` inside a try/catch, re-throwing `OverflowException` as `CalcError(ErrorKind.Overflow, ...)` with a clear hint about the 64-bit integer range. Added `Apply_FloorCeil_OnOutOfRangeScalar_ThrowsOverflow` property test. | ✓ tests pass |
| 5 | Medium | Levenshtein distance algorithm was duplicated verbatim in `Evaluator.cs` (private static) and `Environment.cs` (private static); any future fix needs two-site maintenance | Extracted to `src/Calc.Core/Errors/StringDistance.cs` — an `internal static class` with `Levenshtein(string, string)` and `ClosestMatch(string, IEnumerable<string>)`. Both `Environment.DidYouMean` and `Evaluator.BuildUndefinedError` now delegate to the shared utility. No behaviour change. | ✓ tests pass |
| 6 | Low | No FsCheck property tests for builtin math identities (`abs(abs x) = abs x`, `abs(-x) = abs(x)`, `sign(x)*abs(x)=x`, `floor(x) ≤ x < floor(x)+1`) as required by CLAUDE.md test standards | Added `BuiltinFunctionPropertyTests` class (in `BuiltinFunctionsTests.cs`) with 4 `[Property]` tests covering the four non-trivial identities listed above. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (248 Core + 50 Golden + 64 Integration = 362 total) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 95.7% (above 80% threshold) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `6d53817` | fix(parser): restrict unary-minus-as-argument to known builtin callees | #1, #2 |
| `1c339cd` | fix(eval): distinguish bound-value-in-function-position from undefined name | #3 |
| `8c3d4b7` | fix(builtins): guard floor/ceil against long overflow; add ErrorKind.Overflow | #4, #6 |
| `64d3f21` | refactor(core): extract Levenshtein to shared StringDistance utility | #5 |

## Summary

6/6 findings resolved. 0 deferred.

The critical parser bug (finding #1) was fixed by making `CanStartArgument` callee-aware: `Minus` is now only treated as an argument-start when the callee is a known built-in function name. This preserves the required `abs -42` behavior while correctly parsing `pi - 1` and `x - 3` as subtraction. The fix is within `Calc.Core` and does not cross any assembly boundary.
