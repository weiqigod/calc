# Code Review: P5-002

**Task:** Hints and did-you-mean across all ErrorKind variants
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-002-hints-did-you-mean

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected `CalcError` kinds are used correctly. `ErrorHints` constants provide consistent wording. DYM moved inline per spec §13 for function/unit/variable. No swallowed exceptions. All HOF-specific arity sites now carry `hint: ErrorHints.Arity` (finding #1 from iteration 1 resolved). |
| Input Validation | PASS | `Suggest(name, candidates)` handles empty candidates and far-miss inputs gracefully. Synonym map is guarded: target must be in live candidate set before it is offered. All empty-collection paths carry hints. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals. No stuttering. XML doc comments present on all new public/internal symbols. `ErrorHints`, `StringDistance.Suggest`, `BuildUnknownFunctionError` all follow project conventions. |
| Code Organization | PASS | `Calc.Core` boundary maintained — zero I/O or console dependencies introduced. `ErrorHints` is `internal static` in `Calc.Core.Errors`, accessible to tests via `InternalsVisibleTo`. Dependency flow unchanged. Additive changes only. |
| Correctness | PASS | `decimal` used everywhere. Synonym map consulted before Levenshtein (correct priority). DYM is in the message only, never double-rendered via `Hint`. `Suggestion` field preserved for JSON output. `Environment.Lookup` correctly leaves `hint` null when DYM moves to message. ArrowLambda arity errors retain context-specific hints (more informative than the generic `ErrorHints.Arity`). |
| Test Quality | PASS | Golden tests lock all 8 §13 error examples (message + hint). `StringDistanceTests` covers all `Suggest` branches. Integration tests cover domain (factorial), DYM-function (averge), and DYM-variable (let xs = 1; x) — variable DYM integration test added (finding #3 from iteration 1 resolved). Task YAML observable updated to `averge 42` (finding #2 from iteration 1 resolved). |

## Test Coverage
- Coverage: 94.3% (well above 80% minimum)
- No missing coverage areas identified.

## Behavior Coverage

| Behavior | Tests | Status |
|----------|-------|--------|
| B1: `factorial -1` → domain + hint | `Golden_Domain_Factorial_Negative_MessageAndHint`, `Run_Factorial_Negative_HasNonNegativeHint`, `Cli_FactorialNegative_PrintsDomainHint_Exit3` | PASS |
| B2: `inv [1,2; 2,4]` → singular-matrix + hint | `Golden_SingularMatrix_HasHint` | PASS |
| B3: `mean []` → empty-collection + hint | `Golden_EmptyCollection_Mean_MessageAndHint`, `Run_Mean_Empty_HasHint` | PASS |
| B4: `1e308 * 10` → overflow + hint | `Golden_Overflow_HasHint` | PASS |
| B5: `let if = 5` → reserved-word + hint | `Golden_ReservedWord_HasHint` | PASS |
| B6: misspelled fn/unit/var → DYM inline in message | `Golden_UnknownFunction_DidYouMeanInMessage`, `Golden_UnknownUnit_DidYouMeanInMessage`, `Cli_UnknownFunction_PrintsDidYouMean_Exit3`, `Cli_MisspelledVariable_PrintsDidYouMeanInline_Exit3`, `EnvironmentTests.Lookup_NearMiss_MessageIncludesDidYouMean` | PASS |
| B7: `sin 1 2` → arity + hint | `Golden_Arity_Sin_MessageAndHint`, `Eval_Sin_WrongArity_HasArityHint` | PASS |

## Summary

All three findings from the first review iteration (missing HOF arity hints, stale YAML observable, missing variable DYM integration test) were resolved cleanly. The implementation is correct and complete: synonym-aware `Suggest`, centralized `ErrorHints` constants, DYM in message (never hint), all §13 error examples locked as golden tests, and integration coverage for all three DYM categories (function, unit, variable). No new issues found.
