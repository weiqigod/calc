# Code Review: P5-002

**Task:** Hints and did-you-mean across all ErrorKind variants
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-002-hints-did-you-mean

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | 926, 942, 1153, 1214 | Four higher-order arity `CalcError` throws are missing `hint: ErrorHints.Arity`. The plan (Step 3) explicitly says "the arity hint to the `Evaluator.cs:1269` `ArityError` **plus the higher-order arity throws, for consistency**." The `ArityError` helper at 1274 was updated, but the four HOF-specific throw sites at lines 926 (`reduce`/`zipWith` outer arg count), 942 (`map`/`filter`/`sortBy` outer arg count), 1153 (user function needs 1-arg in HOF), and 1214 (user function needs 2-arg in HOF) were not updated. | Add `hint: ErrorHints.Arity` to all four sites. |
| 2 | Medium | Spec Compliance | `management/tasks/P5-002.yaml` | 14–15 | Task YAML observable states `dotnet run ... -e "averge [1,2,3]"` should print an `Error[undefined]` message with did-you-mean, but the actual output is `Error[parse] at col 12: expected ']' after index (...)`. The parser interprets `averge [1,2,3]` as matrix indexing, not function application. The plan acknowledges this in the Deviations section and uses `averge 42` for tests — but the YAML observable was never updated and remains wrong, misleading any reader who runs it. | Update the YAML observable to `averge 42` (or `averge(1,2,3)`) so it matches the actual correct behavior. |
| 3 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | — | Behavior 6 states "a misspelled unit and a misspelled variable do likewise [inline DYM in message]." The unit case is covered by `HintsDidYouMeanGoldenTests.Golden_UnknownUnit_DidYouMeanInMessage` and `ParserTests.Parse_UnknownUnit_MessageIncludesDidYouMean`. The variable case is covered only at unit level by `EnvironmentTests.Lookup_NearMiss_MessageIncludesDidYouMean`. No integration (real binary) test exercises `let xs = 1; x` → `undefined variable 'x'; did you mean 'xs'?`. | Add an integration test for variable DYM: `let xs = 1; x` should print the `did you mean 'xs'?` message inline. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected `CalcError` kinds are used correctly. `ErrorHints` constants provide consistent wording. DYM moved inline per spec §13. No swallowed exceptions. Minor gap: 4 HOF-specific arity sites lack the `Arity` hint (finding #1). |
| Input Validation | PASS | `Suggest(name, candidates)` handles null/empty candidates gracefully. Synonym map is guarded: target must be in live candidate set before it is offered. All empty-collection paths now carry hints. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals. No stuttering. XML doc comments present on all new public/internal symbols. `ErrorHints` and `StringDistance` follow project conventions. |
| Code Organization | PASS | `Calc.Core` boundary maintained — zero I/O or console dependencies introduced. `ErrorHints` is `internal static` in `Calc.Core.Errors`. Dependency flow unchanged. `StringDistance.Suggest` is a clean additive extension to the existing helper. |
| Correctness | PASS | `decimal` used everywhere. Synonym map consulted before Levenshtein (correct priority). `Suggest` returns null on empty candidates or far miss (no false positive). DYM is only in the message, never double-rendered via hint. `Suggestion` field preserved for JSON output. |
| Test Quality | PASS (with gap) | Golden tests lock all 8 §13 error examples (message + hint). `StringDistanceTests` covers all `Suggest` branches (synonym hit, synonym miss with fallthrough, Levenshtein hit, far miss, tie, empty candidates). Integration tests cover domain (factorial) and DYM-function (averge). Gap: no integration test for variable DYM (finding #3). |

## Test Coverage
- Coverage: 94.3% (well above 80% minimum)
- Missing coverage: HOF arity sites without hints are technically tested by existing arity tests but those tests do not assert `error.Hint` for these paths.

## Summary

The core implementation is correct and well-structured. The three new/modified source files (`ErrorHints.cs`, `StringDistance.cs`, `Environment.cs`) are clean and match the plan's design. The bulk of the §13 error catalogue is properly covered. The two medium-severity issues are: four HOF-specific arity throws omitted from the hint-addition pass (the plan was explicit about including them), and a stale YAML observable that gives incorrect shell output if a reviewer runs it. The low-severity gap is missing integration-test coverage for the variable DYM case (behavior 6). All three should be fixed before the task is marked done.
