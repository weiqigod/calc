# Code Review: P1-009

**Task:** Constants (pi/tau/e/phi) + function application with core unary math builtins
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-009-constants-and-builtin-functions

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness | `src/Calc.Core/Parsing/Parser.cs` | 135–137 | `CanStartArgument` includes `TokenKind.Minus`. The application loop runs for any `Identifier` callee, so `pi - 1`, `x - 3` (any "identifier - expr") is parsed as `FunctionApplication(pi, Negate(1))` instead of subtraction. These produce `Error[undefined]` at runtime instead of computing the correct value. | Remove `TokenKind.Minus` from `CanStartArgument`. The unary-minus-as-argument case (`abs -42`) still works because `abs -42` means the callee `abs` is immediately followed by `-42` as a prefix; the test `Parse_AbsNegativeArgument_ConsumesUnaryMinus` confirms this. The distinction: `abs -42` has no infix `-` preceding a right operand, but `pi - 1` does. With `Minus` removed, `pi - 1` correctly falls through to the infix loop. |
| 2 | Critical | Test Coverage | `tests/Calc.Core.Tests/EvaluatorTests.cs`, `tests/Calc.Integration.Tests/CliTests.cs` | — | No test exercises `identifier - expr` (e.g. `let x = 5; x - 3` or `pi - 1`). The critical parser bug in finding #1 is entirely invisible to the current test suite. All 346 tests pass while this regression exists. | Add `[InlineData("pi - 1", ...)]` to `Cli_BuiltinAndConstant_PrintsResultExit0` and `[InlineData("let x = 5; x - 3", 2L)]` to `EvaluateProgram_LetBindings_ResolveThroughEnvironment`. These would have caught the bug before merge. |
| 3 | High | Error Handling | `src/Calc.Core/Evaluation/Evaluator.cs` | 138–141 | `EvaluateApplication` reaches `BuildUndefinedError` for any non-builtin callee identifier, including names that ARE bound as values (e.g. `let f = 5; f 3`). The error says `undefined name 'f'` with hint `did you mean 'f'?` — internally incoherent. A bound value used in function position is a type error, not an undefined-name error. | Before checking `IsBuiltin`, check whether the name is bound in `env`. If it is, throw `ErrorKind.Type` ("'f' is a value, not a function"); fall through to `BuildUndefinedError` only when the name is truly unbound. |
| 4 | High | Error Handling | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 68–71 | `Floor` and `Ceil` cast to `(long)` without a checked cast or range guard. `floor 9999999999999999999999.5` throws an unhandled `OverflowException` which the CLI's catch-all safety net renders as a bare `Error[runtime]` — not a `CalcError`. The project standard says user-reachable failures must be `CalcError` with an `ErrorKind`. | Wrap the cast in a `checked()` block and catch `OverflowException`, re-throwing as `CalcError(ErrorKind.Overflow, span, "result too large to represent as an integer")`. The plan defers this to P1-013, but the current code silently emits the wrong error kind and misses the completeness contract ("sad path ships with the happy path"). |
| 5 | Medium | Code Organization | `src/Calc.Core/Evaluation/Evaluator.cs` | 176–198 | The Levenshtein distance algorithm is duplicated verbatim between `Evaluator.cs` (private static) and `Environment.cs` (also private static). Any future fix needs to be applied in two places. | Extract to an `internal static class StringDistance` in `Calc.Core/Errors/` or `Calc.Core/Util/`, and call it from both sites. Both are in `Calc.Core` so no boundary is crossed. |
| 6 | Low | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | No property tests (FsCheck) for the mathematical identities that hold for the new builtins: `abs(abs x) = abs x`, `abs(-x) = abs x` for integers, `sign(x) * abs(x) = x` (excluding zero), `floor(x) ≤ x < floor(x)+1`. The CLAUDE.md test standard calls out "arithmetic identities" as a property-test requirement. | Add an `[Property]` test class (similar to `ArithmeticIdentityTests.cs`) covering at least the two non-trivial identities above. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | `floor`/`ceil` overflow reaches user as bare `Error[runtime]`; non-builtin bound name produces `Undefined` instead of `Type` |
| Input Validation | FAIL | `identifier - expr` misparsed as application (critical parser bug); no validation for `floor`/`ceil` out-of-range |
| Naming | PASS | PascalCase, no stuttering, XML docs on all public members |
| Code Organization | FAIL | Levenshtein duplicated across two files in the same assembly |
| Correctness | FAIL | `pi - 1`, `let x = 5; x - 3` produce wrong results; `let f = 5; f 3` gives wrong error kind |
| Test Quality | FAIL | No test for `identifier - expr`; no property tests for builtin math identities |

## Test Coverage
- Coverage: 95.2% (above 80% threshold)
- Missing coverage: `identifier - expr` subtraction path; `floor`/`ceil` out-of-`long`-range; bound-name-in-function-position path

## Summary

The implementation has a critical parser correctness bug: including `Minus` in `CanStartArgument` causes any expression of the form `identifier - expr` (such as `pi - 1` or `let x = 5; x - 3`) to be silently misparsed as function application, producing an erroneous `Error[undefined]` at runtime. This regression is invisible to the current test suite because no test exercises subtraction where the left-hand side is an identifier. Additionally, a bound value used in function position produces a misleading `Error[undefined]` instead of `Error[type]`, `floor`/`ceil` on large inputs exposes an unhandled `OverflowException`, and the Levenshtein algorithm is duplicated across two files. The constants, builtin registry, golden tests, and integration tests are otherwise well-structured and comprehensive — fixing the parser bug and its missing test coverage is the urgent priority.
