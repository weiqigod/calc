# Improvement Report: P5-002

**Task:** Hints and did-you-mean across all ErrorKind variants
**Date:** 2026-06-19
**Review:** management/reviews/P5-002-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | Four HOF-specific arity `CalcError` throws in `Evaluator.cs` (lines 926, 942, 1153, 1214) were missing `hint: ErrorHints.Arity`. The plan (Step 3) explicitly required these sites. | Added `hint: ErrorHints.Arity` to all four sites: `reduce`/`zipWith` outer-arg guard, `map`/`filter`/`sortBy` outer-arg guard, `ApplyCallable` 1-arg named-function guard, and `ApplyCallable2` 2-arg named-function guard. | ✓ tests pass |
| 2 | Medium | Task YAML observable used `averge [1,2,3]` which the parser interprets as matrix indexing, producing a parse error rather than the intended `Error[undefined]` with did-you-mean. | Updated observable to `averge 42` which correctly exercises the function-call path and produces the expected did-you-mean message. | ✓ tests pass |
| 3 | Low | No integration test exercised the variable DYM case (behavior 6: "a misspelled variable does likewise"). | Added `Cli_MisspelledVariable_PrintsDidYouMeanInline_Exit3` to `CliTests.cs` verifying that `let xs = 1; x` produces `undefined name 'x'; did you mean 'xs'?` at exit 3. Note: at name position the message uses `undefined name` (per the plan's architectural decision and `JsonContinueGoldenTests` lock); the DYM suggestion is still rendered inline per spec §13. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core.Tests) | 94.2% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 8ca9dcc | fix(evaluator): add ErrorHints.Arity to all four HOF-specific arity throws | #1 |
| 1f104d1 | fix(task): update YAML observable from averge [1,2,3] to averge 42 | #2 |
| 0d28b91 | test(cli): add integration test for variable did-you-mean inline message | #3 |

## Summary

3/3 findings resolved. 0 deferred.
