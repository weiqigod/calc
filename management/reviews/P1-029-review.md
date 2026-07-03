# Code Review: P1-029

**Task:** Allow newlines inside if/then/else branches and bracket literals ([...], matrices, comprehensions)
**Reviewer:** AI
**Date:** 2026-07-03
**Branch:** feature/P1-029-multiline-if-brackets

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `src/Calc.Core/Lexing/Lexer.cs` | 276-279 | The stray/unbalanced closing-bracket clamp (`bracketDepth = Math.Max(0, bracketDepth - 1)`) is explicitly called out in the plan's own "Risks and Edge Cases" section and in the task's pipeline instructions as a load-bearing correctness path ("the bracket-depth counter is correctly balanced on every code path, including error paths"), but has zero automated test coverage. Manually verified via the real binary that `1 ] 2` still produces a clean `Error[parse] ... unexpected token ']'` (not swallowed) and that a stray `]` does not corrupt subsequent newline suppression — but nothing in `LexerTests.cs`/`ParserTests.cs` locks this in. Without the clamp, a stray `]` would drive `bracketDepth` negative, and every subsequent `\n` in the file would fail the `bracketDepth == 0` check and be silently suppressed (a systemic mis-tokenization of the rest of the file), so this is a real regression risk, not a decorative guard. | Add a `LexerTests` case asserting depth is clamped, e.g. `Tokenize_StrayClosingBracket_ClampsDepthAtZero` — confirm `Kinds("]\n1")` (or similar) still contains `TokenKind.Newline` after the stray `]`, proving the clamp prevents cascading suppression. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All new/changed error paths (`ParseIf`'s `Expect(Else)`/`Expect(Dedent)`, the comprehension comma-loop's retained `"expected 'for' after ','"` throw) still raise `CalcError` with `ErrorKind.Parse` and a span. Manually re-verified: `if true then 1` (missing else) still errors; `[x for x in 1..5, 3]` still errors with the original message. No bare exceptions introduced. Lexer's stray-bracket clamp degrades gracefully to a downstream parser error rather than a lexer crash (see Finding 1 re: test coverage). |
| Input Validation | PASS | Manually exercised edge cases beyond the written tests: stray unbalanced `]` (clean parse error, not swallowed), unclosed bracket at EOF (`expected ']' to close the vector literal` with correct line/col), comment-only line inside a bracket (parses correctly, comment content never reaches the bracket-depth counter), mixed tab/space indentation on a bracket-continuation line (correctly *not* an error, matching the plan's stated design). All behaved correctly. |
| Naming | PASS | New methods (`ParseBranch`, `SkipNewlines`) are private, `PascalCase`, no stuttering; consistent with sibling `Parse*` methods. New locals (`bracketDepth`, `lineStartsInBracket`, `lineCount`) are `camelCase`. No new public surface added — `Tokenize()`'s signature is unchanged, matching the plan's explicit no-public-API-change constraint. |
| Code Organization | PASS | Changes confined to `Calc.Core` (`Lexing/Lexer.cs`, `Parsing/Parser.cs`, `Parsing/InputCompleteness.cs`); no I/O/console/filesystem references introduced (verified by grep). Dependency flow unaffected — no new project references. |
| Correctness | PASS | Independently re-traced the Form A / Form B / nested-`let`-body balance proofs from the plan against the actual committed code (not just the plan's prose) and confirmed them by hand-tracing token streams; also verified additional combinations not explicitly covered by the plan's own examples (e.g. a multi-line vector literal nested *inside* an if-branch, mixed Form A/B elseif chains) via the real binary — all produced correct results and correct error spans on malformed input. `switch`/`decimal` conventions unaffected by this change (no new `CalcValue` handling). |
| Test Quality | PASS except Finding 1 | All 6 task behaviors have direct test coverage at parser, evaluator, golden, and CLI-integration layers (`ParserTests`, `EvaluatorTests` `[Theory]` cases, `MultiLineLiteralGoldenTests`, `ComprehensionGoldenTests`, `CliTests` `-f`-based spec §16 verbatim tests). Regression guards are present for the pre-existing single-line/no-bracket paths (`Tokenize_TwoStatementsOnSeparateLines_StillHasNewline`, `Tokenize_NewlineAfterClosedBracket_IsStillEmitted`, `Classify_UnclosedParen_StillReturnsContinueExpression`, `Parse_ComprehensionCommaBeforeNonForNonIf_ThrowsParse`). One documented, safety-critical error-path branch (stray-bracket clamp) lacks a test — Finding 1. |
| Spec Compliance | PASS | All 6 `behaviors` list items map to at least one test each and were independently re-verified against the real binary, including the spec §16 grading (`grade 85` → `"B"`) and Pythagorean-triples (`[[3, 4, 5], [5, 12, 13], [6, 8, 10], [8, 15, 17], [9, 12, 15], [12, 16, 20]]`) examples run verbatim via `-f`. The task `observable` field additionally names the spec §16 "material-selector" example; investigation (independently reproduced) confirms it fails on a *single-line* unit-comparison construct (`toCelsius (450 K) < -40` → `Error[unit-mismatch] cannot compare temperature and dimensionless`) unrelated to parsing/newlines, so its exclusion from this task's `behaviors`/DoD (documented transparently in the plan's Root-Cause Analysis) is a legitimate, correctly-scoped decision, not a gap introduced by this change. |

## Test Coverage
- Coverage: 94.5% (project-wide, `ci-local.sh`), well above the 80% minimum.
- Missing coverage: the stray/unbalanced-closing-bracket clamp branch in `Lexer.cs` (Finding 1). No other gaps identified — new lexer/parser/REPL-continuation behaviors are otherwise covered at unit, golden, and integration layers, and the full pre-existing suite (3689 tests across 5 projects) passes unmodified.

## Pre-audit Gate
`./scripts/ci-local.sh` — PASS: task validation (105 tasks), backlog reconciliation, golden corpus freshness (326 examples), build (0 warnings, 0 errors), full test suite (176 Repl + 436 Golden + 2282 Core + 187 IO + 608 Integration = 3689, all passing), coverage 94.5%, `dotnet format --verify-no-changes` clean, smoke suite PASS (21/21 scenarios, exit 0).

Additionally ran the new P1-029 tests in isolation (28 Core + 5 Golden + 2 Integration, all pass) and independently re-verified all six task behaviors plus several combinations not explicitly named in the plan (if-branch containing a multi-line vector; elseif chain mixing Form A/B; stray bracket; unclosed bracket at EOF; comment-only and mixed-tab/space lines inside brackets; error-span accuracy on bracket-continuation lines) directly against the built `calc.dll` binary.

## Summary
This is a well-planned, carefully-executed lexer/parser change that closes a real, spec-mandated gap (multi-line `if`/`then`/`else` and bracket literals) with a sound hybrid design: lexer-level bracket-depth suppression for bracket-internal newlines, parser-level newline tolerance for `if`/`then`/`else`, and a companion `InputCompleteness` fix for REPL continuation. The balance proofs in the plan hold up under independent re-tracing and further manual testing beyond the written test suite, error spans remain accurate inside suppressed regions, and the material-selector exclusion is legitimately out of scope (proven to be a pre-existing, unrelated unit-comparison bug, not a parsing gap). The single finding is a real but narrow test-coverage gap: the lexer's stray-closing-bracket depth clamp is exactly the kind of "error path" the task's own risk analysis flags as needing verification, and it currently has none. Add the one recommended test and this is ready to pass.
