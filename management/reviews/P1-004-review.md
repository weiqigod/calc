# Code Review: P1-004

**Task:** let bindings (immutable, shadowing) with an environment/scope
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-004-let-bindings-environment

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Naming / Stuttering | `src/Calc.Core/Evaluation/CalcEnvironment.cs` | 14 | `CalcEnvironment` carries a `Calc` prefix that is redundant given the `Calc.Core.Evaluation` namespace. CLAUDE.md requires "no stuttering or redundant qualifiers — the namespace already qualifies." The avoidance of the BCL `System.Environment` collision is a valid technical concern, but it is handled better by a using alias (`using Environment = Calc.Core.Evaluation.CalcEnvironment;`) or by keeping the name inside the namespace where `System.Environment` is never ambiguous (no `using System;` in `Evaluator.cs`). | Rename to `CalcEnvironment` → `Environment` inside `Calc.Core.Evaluation` and add a `global using` alias or simply rely on the namespace qualification everywhere (no BCL ambiguity in practice — `System.Environment` is not imported in any `Calc.Core` file). |
| 2 | Low | Stale Documentation | `src/Calc.Core/Errors/ErrorKind.cs` | 7 | The class-level XML doc comment still reads "the P1-001 slice only ever produces `Parse`." P1-004 actively produces `ErrorKind.Undefined`, making this statement incorrect. | Update the comment to remove the P1-001-specific constraint: e.g. "the closed set of user-facing failure modes; grows as later slices introduce new failures." |
| 3 | Low | Test Coverage Gap | `tests/Calc.Integration.Tests/CliTests.cs` | 161–172 | `Cli_LetBinding_PrintsResultExit0` covers 4 of 5 golden `let` examples — `let m = 3; m` → `3` is absent from the integration-level `[InlineData]` set. All 5 are covered by the golden tests (which exercise the real evaluator), but a consistency gap exists between the integration test table and the golden corpus. | Add `[InlineData("let m = 3; m", "3")]` to the `Cli_LetBinding_PrintsResultExit0` theory. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | Every expected failure raises `CalcError` with the correct `ErrorKind`, a `SourceSpan`, and a `Hint` where helpful. `InvalidOperationException` is used correctly for programmer-bug guard arms (`LetBinding`/`Program`/unhandled node reaching `Evaluate`). No swallowed exceptions. |
| Input Validation | PASS | Empty expression handled by `Interpreter.Run`. Undefined names raise `ErrorKind.Undefined` with a did-you-mean suggestion (Levenshtein ≤ 2). `let` with missing name / missing `=` raises `ErrorKind.Parse` at the correct span. Identifier adjacent to digits lexed correctly. |
| Naming | FAIL | One stuttering violation: `CalcEnvironment` in namespace `Calc.Core.Evaluation`. All other symbols follow PascalCase/camelCase/`_camelCase` conventions correctly. XML doc comments present on all public members. |
| Code Organization | PASS | `Calc.Core` has zero I/O / console / filesystem dependencies. Dependency flow is one-way. `CalcEnvironment` uses `ImmutableDictionary<string, CalcValue>` and `Bind` returns a new instance — immutability is fully honoured. `EvaluateStatement` correctly gates null-returns through `EvaluateProgram`. |
| Correctness | PASS | All 5 task behaviors are correctly implemented and verified. RHS-sees-prior-env ordering is correct (evaluate-then-bind). Levenshtein two-row DP implementation is correct including the zero-length edge cases. The `=` single-char token is added without disturbing existing single-char dispatch. |
| Test Quality | FAIL | Two gaps: (1) stale doc comment on `ErrorKind`; (2) `let m = 3; m` missing from the integration `[Theory]` — minor, but inconsistent with the golden corpus. `EnvironmentTests` covers bind/lookup/shadow/undefined/empty-env/distant-name. Parser and lexer sad paths covered. Property tests still pass. |

## Test Coverage
- Coverage: 95.0% (well above the 80% minimum)
- Missing coverage: No meaningful uncovered paths in the new code. The identified gaps are in test completeness (extra `[InlineData]`) rather than exercised-code coverage.

## Summary

The implementation is architecturally correct and complete: the immutable `CalcEnvironment`, `LetBinding`/`Identifier` AST nodes, lexer identifier scanning, parser `let` rule, evaluator threading, did-you-mean hints, and golden/integration tests all land cleanly. The CI gate passes with 95% coverage and zero warnings. The three findings are all Low severity: one naming convention violation (`CalcEnvironment` prefix stuttering), one stale doc-comment, and one missing `[InlineData]` entry in the integration test. These must be fixed per the all-or-nothing rule before the task can be marked done.
