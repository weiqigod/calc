# Verification Report: P1-029

**Task:** Allow newlines inside if/then/else branches and bracket literals ([...], matrices, comprehensions)
**Verified by:** AI
**Date:** 2026-07-03
**Branch:** feature/P1-029-multiline-if-brackets
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3691 tests (176 Repl + 436 Golden + 2284 Core + 187 IO + 608 Integration), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 21/21 scenarios, exit 0 |
| Coverage | 94.5% | Meets >= 80% threshold |

## Observable Output

Ran both spec §16 examples verbatim via a `-f` script against the built
`calc.dll` (Release):

```
--- grading ---
B
exit: 0
--- pythagorean ---
[[3, 4, 5], [5, 12, 13], [6, 8, 10], [8, 15, 17], [9, 12, 15], [12, 16, 20]]
exit: 0
```

Expected: `B` for the grading example (score 85 → "B" branch of a multi-line
`if`/`elseif`/`else` chain); the documented six-triple list for the
Pythagorean-triples comprehension (multi-line, trailing comma before the
`if` filter).
Result: MATCH

(Note: `dotnet run --project src/Calc.Cli -- -f <script>` intermittently
hung post-output in this sandboxed shell after printing correct stdout —
an artifact of `dotnet run`'s file-watcher/stdin handling in this
environment, not an application defect. Re-ran directly against the built
`calc.dll` with `< /dev/null` and it exited cleanly with code 0 both times;
this is also exactly how the passing integration tests invoke the CLI via
`RunCli`, which do not exhibit this hang.)

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | Multi-line if/then/else indented branch bodies evaluate identically to single-line form | `Parse_IfThenElse_NewlineBeforeElse_ParsesSameAsSingleLine`, `Evaluate_MultiLineIf_MatchesSingleLineSemantics` | PASS |
| 2 | Multi-line vector literal `[1,\n2,\n3]` evaluates to `[1, 2, 3]` | `Tokenize_MultiLineVector_HasNoNewlineInsideBrackets`, `Evaluate_MultiLineBracketLiteral_MatchesSingleLineSemantics` | PASS |
| 3 | Multi-line matrix literal (rows split across lines) evaluates to the same matrix | `Evaluate_MultiLineBracketLiteral_MatchesSingleLineSemantics` (matrix case), `Golden_MultiLineMatrix_MatchesSingleLine` | PASS |
| 4 | Multi-line comprehension evaluates identically to single-line form | `Golden_MultiLineComprehension_MatchesSingleLine`, `Evaluate_MultiLineBracketLiteral_MatchesSingleLineSemantics` | PASS |
| 5 | Spec §16 grading-function example verbatim via `-f` produces documented output | `Evaluate_SpecSection16GradingFunction_Verbatim_ProducesB`, `Cli_RunFile_SpecSection16GradingFunction_Exit0PrintsB` | PASS |
| 6 | Spec §16 Pythagorean-triples example verbatim via `-f` produces documented output | `Golden_PythagoreanTriples_CommaBeforeFilter_MatchesSpecOutput`, `Cli_RunFile_SpecSection16PythagoreanTriples_Exit0` | PASS |
| 7 | Existing single-line if/then/else and bracket-literal programs unchanged | Full existing `LexerTests`/`ParserTests`/`EvaluatorTests`/golden corpus suite (3691 total) — all green, none modified in behavior | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test`: 3691/3691 pass | PASS |
| 2 | Observable output works as specified | `-f` scripts for grading + Pythagorean examples both exit 0 with documented stdout | PASS |
| 3 | Test coverage >= 80% | `ci-local.sh` coverage step: 94.5% | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build`: 0 Warning(s), 0 Error(s) | PASS |
| 5 | Golden tests added for multi-line if/then/else, vector, matrix, comprehension | `tests/Calc.Golden.Tests/MultiLineLiteralGoldenTests.cs` (4 facts) + `Golden_PythagoreanTriples_CommaBeforeFilter_MatchesSpecOutput` | PASS |
| 6 | Integration test runs spec §16 grading and Pythagorean examples verbatim | `Cli_RunFile_SpecSection16GradingFunction_Exit0PrintsB`, `Cli_RunFile_SpecSection16PythagoreanTriples_Exit0` in `CliTests.cs` | PASS |
| 7 | Full existing test suite passes unmodified | 3691/3691 pass; no existing test bodies altered (only additive tests) | PASS |

## Code Review

Branch A: `management/reviews/P1-029-review.md` verdict is **PASS** (iteration 2,
after resolving one Medium finding — missing coverage for the stray-bracket
depth clamp — in `management/plans/P1-029-improved.md`). Spot-checked:

| Check | Status |
|-------|--------|
| `ParseIf`/`ParseBranch`/`SkipNewlines` diff matches plan exactly, no bare exceptions, newline-only skip (not `;`) | PASS |
| `Lexer.cs` bracket-depth tracking clamps at 0 on stray close-bracket (`Math.Max(0, bracketDepth - 1)`), now covered by `Tokenize_StrayClosingBracket_ClampsDepthAtZero` | PASS |
| `InputCompleteness.cs` change is minimal, additive, preserves existing paren-only regression case | PASS |
| No `CalcError`/`ErrorKind` changes required — no new error paths introduced (confirmed by diff) | PASS |
| `Calc.Core` boundary untouched; no I/O added; `Tokenize()` public signature unchanged | PASS |

## Commits

| Hash | Message |
|------|---------|
| 6f38341 | docs(plan): add implementation plan for P1-029 |
| e45c023 | chore(task): mark P1-029 as planned |
| 862e456 | chore(task): mark P1-029 as in_progress |
| 6107289 | test(parser): add failing tests for comprehension comma-before-if filter |
| ac6fbd4 | feat(parser): allow comprehension comma immediately before if filter |
| 6b96346 | test(parser): add failing tests for if/then/else newline tolerance |
| 3279fd5 | feat(parser): tolerate newlines around if/then/else branches |
| 24124f0 | test(lexer): add failing tests for bracket-depth newline/indent suppression |
| f98a20e | feat(lexer): suppress newline/indent/dedent while bracket depth > 0 |
| 54b576b | test(repl): add failing tests for bracket-depth REPL continuation |
| 71ec893 | feat(repl): count bracket depth in InputCompleteness |
| 3f43696 | test(golden): lock spec section 16 grading and Pythagorean examples |
| 2e7aa40 | chore(task): mark P1-029 as review |
| 4cb2932 | docs(review): add review with findings for P1-029 |
| 313167d | test(lexer): cover stray-closing-bracket depth clamp |
| a105c0d | docs(review): add improvement report for P1-029 |
| 4511fa2 | docs(review): add passing review for P1-029 |

All 17 commits reference `Refs: P1-029`; conventional commit format throughout;
RED-then-GREEN (`test(...)` before `feat(...)`) visible for each of the three
production changes (comprehension comma fix, `ParseIf` newline tolerance,
lexer bracket-depth suppression).

## Files Changed

| File | Action | Notes |
|------|--------|-------|
| `src/Calc.Core/Lexing/Lexer.cs` | modified | Bracket-depth-aware Newline/Indent/Dedent suppression |
| `src/Calc.Core/Parsing/Parser.cs` | modified | `ParseBranch`/`SkipNewlines` helpers; comprehension comma-before-`if` fix |
| `src/Calc.Core/Parsing/InputCompleteness.cs` | modified | Bracket depth counted alongside paren depth for REPL continuation |
| `tests/Calc.Core.Tests/LexerTests.cs` | modified | Bracket-suppression token-sequence tests + stray-bracket clamp regression |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified | if/then/else newline tolerance + comprehension comma tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | Multi-line if/bracket-literal evaluation theories |
| `tests/Calc.Core.Tests/InputCompletenessTests.cs` | modified | Bracket-depth REPL-continuation tests |
| `tests/Calc.Golden.Tests/MultiLineLiteralGoldenTests.cs` | created | Multi-line vs single-line equivalence golden tests |
| `tests/Calc.Golden.Tests/ComprehensionGoldenTests.cs` | modified | Pythagorean-triples golden (single-line, comma-before-filter) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | `-f`-based integration tests for both §16 examples verbatim |
| `CHANGELOG.md` | modified | `### Added`/`### Fixed` entries under Unreleased |
| `management/tasks/P1-029.yaml`, `management/backlog.yaml`, `management/plans/*`, `management/reviews/*` | modified/created | Task lifecycle artifacts |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
