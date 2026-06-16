# Code Review: P1-021

**Task:** Reserved-word enforcement for identifiers and bindings
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-021-reserved-word-enforcement

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness / Spec Compliance | `src/Calc.Core/Parsing/Parser.cs` | 75–77 | `let let = 5` produces `Error[parse]` (exit 2) instead of `Error[reserved-word]` (exit 3). The `let` keyword is excluded from `IsReservedKeywordToken` to handle nested body-let, but that exclusion also prevents the binding-name position from catching it. The task behavior spec and `calc-unified-spec.md §"Reserved Words"` both list `let` in the reserved set. | At the binding-name check (after consuming the outer `let` keyword, before the parameter loop), add an explicit check for `Current.Kind == TokenKind.Let` and call `ReservedWordError("let", Current.Span)`. This is safe because in the parameter loop `let` starts a body statement — the loop condition excludes it already — so adding the check only at the binding-name position does not create a regression. |
| 2 | High | Test Quality | `tests/Calc.Core.Tests/ParserTests.cs` | 826–843 | `Parse_LetReservedWordName_ThrowsReservedWord` theory is missing `"let let = 5"`, leaving the correctness bug in finding #1 uncaught by tests. The task YAML behavior explicitly lists `let` as a member of the reserved set that must be blocked. | Add `[InlineData("let let = 5")]` to `Parse_LetReservedWordName_ThrowsReservedWord`. The test will fail until finding #1 is fixed. |
| 3 | High | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 1107–1118 | `Cli_LetReservedWord_WritesStderrExit3` integration theory does not include `"let let = 5"`. The integration test is the spec-observable gate (exit 3 + `Error[reserved-word]`), so the regression is invisible end-to-end. | Add `[InlineData("let let = 5")]` to the theory. |
| 4 | Low | Code Organization | `src/Calc.Core/Parsing/ReservedWords.cs` | 3 | `using Calc.Core.Ast;` is present but unused — no `Ast` types are referenced anywhere in the file. CLAUDE.md standards require "No unused usings, fields, or members." | Remove the unused `using Calc.Core.Ast;` directive. |
| 5 | Low | Code Organization | `src/Calc.Repl/ReplEngine.cs` | 102–107 | The `foreach (var warning in evalResult.SafeWarnings)` loop is placed unconditionally after the `if (error) / else if (output)` block. Conceptually, warnings only exist on the success path (the `Evaluate` catch arm returns `SafeWarnings` as empty-by-default), so the placement is safe but misleading — a reader must trace `SessionResult` to confirm no warnings leak through the error path. | Move the warning loop into the `else` branch (after the output write), or add a comment immediately above the loop explaining why it is safe to run unconditionally. This is a clarity issue only; the runtime behaviour is correct. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.ReservedWord`, `SourceSpan`, and `Hint` used correctly. `ReservedWords.Validate` single-sources the policy. `GuardName` backstop retained. Warning channel never throws or alters exit code. |
| Input Validation | PASS | Empty/whitespace input handled in both `Interpreter.TryRun` and `Session.Evaluate`. Null-safe: all public methods take non-nullable strings. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. No stuttering. XML docs on all new public types and members. |
| Code Organization | FAIL | Unused `using Calc.Core.Ast;` in `ReservedWords.cs` (finding #4). Module boundary respected — `Calc.Core` has no I/O. Dependency flow is one-way. |
| Correctness | FAIL | `let let = 5` exits 2 (`Error[parse]`) instead of 3 (`Error[reserved-word]`), violating the task spec and `calc-unified-spec.md §"Reserved Words"` (finding #1). All other reserved-word cases (`if`, `then`, `else`, `true`, `false`, `NaN`, `for`, `in`, `ans`, `unit`, `load`, `_`) are correctly blocked. Warning channel (`_warnings.Clear()` at start of `EvaluateProgramWithWarnings`) correctly resets per-evaluation; thread-safety is not a concern (each `TryRun` creates a new `Evaluator`). Exit-code mapping for `ReservedWord` is correct: `error.Kind == ErrorKind.Parse ? 2 : 3` → 3. |
| Test Quality | FAIL | `let let = 5` not in parser theory (finding #2) or integration theory (finding #3). All other reserved-word cases are well-covered with unit tests at `ReservedWords`, parser, evaluator, interpreter, CLI integration, and REPL layers. Shadow-warning tests are complete and verify both `Kind` and `Message` content. |

## Test Coverage

- Coverage: 94.6% (gate: 80%)
- Missing coverage: The `let let = 5` code path in `ParseLet` (the `Current.Kind == TokenKind.Let` binding-name position) is not reachable with a `ReservedWord` error under the current implementation — it falls through to the generic `ErrorKind.Parse` branch. Once finding #1 is fixed, a test must be added (findings #2 and #3).

## Summary

The implementation correctly enforces reserved-word policy for 12 of the 13 members of the reserved set (all except `let` itself), properly threads a non-fatal warning channel through `Evaluator` → `RunResult`/`SessionResult` → CLI/REPL without altering exit codes, and introduces the `ReservedWords` static policy module as a clean single source of truth. However, `let let = 5` produces the wrong error kind (`parse`, exit 2) instead of `reserved-word` (exit 3), a bug that is directly called out in the task behavior spec. Two test gaps allow this regression to go undetected. One unused `using` directive and a minor code-clarity issue round out the findings.
