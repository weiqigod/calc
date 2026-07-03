# Code Review: P1-029

**Task:** Allow newlines inside if/then/else branches and bracket literals ([...], matrices, comprehensions)
**Reviewer:** AI
**Date:** 2026-07-03
**Branch:** feature/P1-029-multiline-if-brackets
**Iteration:** 2 (re-review after `/improve`)

## Verdict: PASS

## Findings

None.

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Resolution of Prior Findings

| # | Severity | Prior Finding | Resolution |
|---|----------|---------------|------------|
| 1 | Medium | The stray/unbalanced closing-bracket clamp (`bracketDepth = Math.Max(0, bracketDepth - 1)` in `src/Calc.Core/Lexing/Lexer.cs`) had zero automated test coverage, despite being a load-bearing correctness path (without it, a stray `]`/`)` drives `bracketDepth` negative and cascade-suppresses every subsequent depth-0 `Newline` in the file). | Commit `313167d` adds `Tokenize_StrayClosingBracket_ClampsDepthAtZero` (`[Theory]`, `tests/Calc.Core.Tests/LexerTests.cs`), covering both a stray `]` and a stray `)` against the shared `bracketDepth` counter. Each case tokenizes `"{stray}\n1\n2\n3"` and asserts all three subsequent newlines are still `TokenKind.Newline`. Independently re-traced: without the clamp, the first stray bracket drives `bracketDepth` to -1, the `bracketDepth == 0` emission check never becomes true again, and the assertion would observe 0 newlines instead of 3 — the test is a precise, discriminating proof of the exact regression the finding described, not just a passthrough re-assertion. Re-ran in isolation (`dotnet test tests/Calc.Core.Tests --filter Tokenize_StrayClosingBracket_ClampsDepthAtZero`): 2/2 pass. Test-only change; no production code modified (the clamp was already correct). |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No new error paths since iteration 1; all still raise `CalcError` with `ErrorKind.Parse` and a span. No bare exceptions. |
| Input Validation | PASS | Stray/unbalanced bracket now has direct automated coverage (resolves prior finding) in addition to the manually-verified edge cases from iteration 1 (unclosed bracket at EOF, comment-only/blank lines inside brackets, mixed tab/space on continuation lines). |
| Naming | PASS | New test method `Tokenize_StrayClosingBracket_ClampsDepthAtZero` follows `Method_Scenario_Expected`; `[Theory]`/`[InlineData]` used appropriately for the two symmetric stray-bracket cases rather than duplicating the method. No new production symbols introduced by the improve commit. |
| Code Organization | PASS | Test-only diff, confined to `tests/Calc.Core.Tests/LexerTests.cs`. No boundary or dependency changes. |
| Correctness | PASS | Re-verified the full diff against `src/Calc.Core/Lexing/Lexer.cs`, `src/Calc.Core/Parsing/Parser.cs`, and `src/Calc.Core/Parsing/InputCompleteness.cs` end-to-end against the plan; all three match the plan's proposed code exactly. Independently hand-traced the newly-tested clamp behavior and confirmed the test would fail without the `Math.Max(0, ...)` guard. |
| Test Quality | PASS | All 6 task behaviors remain covered at parser/evaluator/golden/CLI-integration layers; the one previously-uncovered error path (stray-bracket clamp) now has direct, discriminating coverage. No other coverage gaps found on re-audit. |
| Spec Compliance | PASS | Re-verified spec §16 text directly against both new integration tests: the grading-function script (`Cli_RunFile_SpecSection16GradingFunction_Exit0PrintsB`) is character-for-character identical to `calc-unified-spec.md` lines 1965-1971 (including 4-space indentation); the Pythagorean-triples script (`Cli_RunFile_SpecSection16PythagoreanTriples_Exit0`) is character-for-character identical to lines 2027-2033, with a trailing `triples` statement added only to produce observable output (the spec text itself never prints the value). The documented material-selector exclusion remains a correctly-scoped, pre-existing units-comparison gap unrelated to this task. |

## Test Coverage
- Coverage: 94.5% (project-wide, `ci-local.sh`), well above the 80% minimum.
- Missing coverage: none identified. The prior gap (stray-bracket clamp) is now covered.

## Pre-audit Gate
`./scripts/ci-local.sh` — PASS: task validation (105 tasks), backlog reconciliation, golden corpus freshness (326 examples), build (0 warnings, 0 errors), full test suite (176 Repl + 436 Golden + 2284 Core + 187 IO + 608 Integration = 3691, all passing), coverage 94.5%, `dotnet format --verify-no-changes` clean, smoke suite PASS (21/21 scenarios, exit 0).

Additionally re-ran the specific new regression test in isolation (`dotnet test tests/Calc.Core.Tests --filter Tokenize_StrayClosingBracket_ClampsDepthAtZero`): 2/2 pass. Re-ran `dotnet build`: 0 warnings, 0 errors.

## Summary
This is iteration 2 of the review. The single Medium finding from iteration 1 — missing test coverage for the lexer's stray-closing-bracket depth clamp — has been resolved with a precisely targeted `[Theory]` test that discriminates the exact failure mode described in the finding (cascading newline suppression), verified independently to actually catch that regression if the clamp were removed. No production code changed since iteration 1's review (which already found the implementation itself correct); this was a test-only fix. A full re-audit of all changed files (`Lexer.cs`, `Parser.cs`, `InputCompleteness.cs`, and all test files) against the plan and against `calc-unified-spec.md` §16 turned up no new issues. All standards categories pass, all 6 task behaviors have direct test coverage, the pre-audit gate is green, and the spec §16 grading and Pythagorean-triples examples are verified verbatim. Ready to proceed to `/verify`.
