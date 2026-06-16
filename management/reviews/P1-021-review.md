# Code Review: P1-021

**Task:** Reserved-word enforcement for identifiers and bindings
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-021-reserved-word-enforcement
**Iteration:** 3 (post-improve, second iteration)

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.ReservedWord`, `SourceSpan`, and `Hint` used correctly throughout. `ReservedWords.Validate` single-sources the reserved-word policy. `GuardName` backstop in `Evaluator` correctly delegates to `ReservedWords.Validate`. Warning channel (`CalcWarning`) never throws, never alters exit code. `SafeWarnings` correctly returns an empty array when `Warnings.IsDefault` (the error path in both `Session.Evaluate` and `Interpreter.TryRun`). All `catch` blocks either re-surface as `CalcError` or convert `OverflowException` to a user error — none are swallowed. |
| Input Validation | PASS | Empty/whitespace input handled in both `Interpreter.TryRun` and `Session.Evaluate`. All public methods take non-nullable strings. Nullable reference types enabled project-wide. No null-forgiving operators in new or modified code. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. No stuttering or redundant qualifiers. XML doc comments on all new public types and members (`ReservedWords`, `CalcWarning`, `RunResult`, `SessionResult`, `EvaluateProgramWithWarnings`). |
| Code Organization | PASS | Module boundary respected — `Calc.Core` has no I/O. Dependency flow is one-way: `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core`. `using Calc.Core.Ast` in `ReservedWords.cs` is required for `SourceSpan` (confirmed). Warning loop in `ReplEngine` runs unconditionally after the if/else block and is safe because `SafeWarnings` returns an empty array when `Warnings.IsDefault`. |
| Correctness | PASS | All 13 reserved words (`let if then else for in true false ans unit load NaN _`) are blocked at parse time with `ErrorKind.ReservedWord` (exit 3) in both binding-name and function-parameter positions. This iteration confirmed `let f let = 5` now correctly produces `Error[reserved-word]` exit 3 (the finding from iteration 2). `_warnings.Clear()` at the top of `EvaluateProgramWithWarnings` correctly resets the builder for each top-level evaluation on the shared `Session._evaluator` instance. Shadow warning fires once at bind/define time, not per call. `ans` reference (reading) is unaffected — `ReservedWords.Validate` is only called on binding/parameter names in `ParseLet`, never on identifier references in `ParsePrefix`. Valid identifiers with embedded underscores (`my_var`, `_x`, `ans2`) pass through. |
| Test Quality | PASS | All three iteration-2 findings are resolved: `[InlineData("let f let = 5")]` is now in both `Parse_LetReservedWordParameter_ThrowsReservedWord` (ParserTests.cs:848) and `Cli_LetReservedWord_WritesStderrExit3` (CliTests.cs:1113). All task behaviors are covered: every reserved word at binding-name position (13 words), all four reserved-word parameter cases, valid-name non-regression, shadow-warning surfaced in evaluator/interpreter/CLI/REPL layers, and the observable (`let if = 5` → exit 3, `let my_var = 5; my_var` → "5" exit 0). Integration tests launch the real binary and assert on stdout/stderr/exit code. |

## Verification of Key Scenarios (confirmed live)

| Command | Expected | Actual |
|---------|----------|--------|
| `calc -e "let if = 5"` | `Error[reserved-word]` exit 3 | PASS |
| `calc -e "let f let = 5"` | `Error[reserved-word]` exit 3 | PASS |
| `calc -e "let my_var = 5; my_var"` | stdout `5`, no stderr, exit 0 | PASS |
| `calc -e "let sin x = x + 1; sin 2"` | stdout `3`, `Warning[shadow]` on stderr, exit 0 | PASS |

## Test Coverage
- Coverage: 94.6% (minimum 80%)
- Missing coverage: none

## Summary

All three findings from iteration 2 are resolved. The `let f let = body` case now correctly produces `Error[reserved-word]` (exit 3) via an explicit `TokenKind.Let` guard added inside the parameter loop in `ParseLet`. The companion parser-layer and integration-layer test cases (`[InlineData("let f let = 5")]`) are present in both `ParserTests` and `CliTests`. The full reserved-word enforcement is correct, well-tested, and spec-compliant. The warning channel for built-in shadowing is cleanly additive and never affects exit codes.
