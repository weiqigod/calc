# Code Review: P3-020

**Task:** JSON output for vectors and matrices, and sample scripts
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** chore/backlog-P3

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness | `src/Calc.Core/Evaluation/JsonValueFormatter.cs` | 45 | `--show-expr` with a function definition (`let f x = x + 1`) reaches `FormatValue(FunctionValue)`, which throws `InvalidOperationException`. The outer `Execute()` catch turns this into `Error[runtime] a FunctionValue is not JSON-serialisable; ...` (exit 3). The `EvaluateProgramItems` method in `Evaluator.cs` correctly yields `(node, FunctionValue, bindingName)` for function defs, and `TryRunJson` with `showExpr: true` adds the item — but then passes a `FunctionValue` to `JsonOutputFormatter.Format` → `JsonValueFormatter.FormatValue`, which throws. | Either skip function-definition items in `TryRunJson` when `showExpr` is true (most conservative), or emit a sentinel like `"<function>"` for `FunctionValue` in `JsonValueFormatter.FormatValue` instead of throwing `InvalidOperationException`. The `InvalidOperationException` guard is correct for the bare-expression arity-error path but not for the `--show-expr` path. |
| 2 | Medium | Correctness | `src/Calc.Core/Interpreter.cs` | 102–112 | `SourceSlice` is wrong for parenthesized expressions. When a statement is `(3+4i) Ohm` or `(5) m`, the parser's `ParseAtom` case for `LParen` returns the inner expression node (dropping the `(`). The inner node's `Span.Column` points to `3` or `5`, not the `(`, so `SourceSlice` produces `"3+4i) Ohm"` instead of `"(3+4i) Ohm"` and `"5) m"` instead of `"(5) m"`. The closing `)` survives because `Span.Length` counts from the inner start to the end of the outer expression (including `)` and any trailing unit). Verified: `dotnet run ... -e "(3+4i) Ohm" --format json` → `"expr":"3+4i) Ohm"`. None of the task behaviors exercise parenthesized expressions, but the bug makes the spec §10 example `"expr": "3+4i"` fragile for round-trip consumers. | Adjust `SourceSlice` to look one character backward in `source` (at `offset - 1`) and if that character is `(`, extend the offset and length to include it. Alternatively, widen `Span` tracking in the parser so grouped expressions record the outer `(` in their span. |
| 3 | Medium | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 2449+ | There is no integration test for `--show-expr` at all. The unit test `Format_LetSilentByDefault_EmittedWithShowExpr` only exercises `let x = 5` (scalar); it does not exercise function definitions and would not have caught finding #1. | Add an integration test `Cli_JsonFormat_ShowExpr_FunctionDef_DoesNotCrash()` that calls `RunCli("-e", "let f x = x + 1", "--format", "json", "--show-expr")` and asserts exit code is 0 (not 3). |
| 4 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 2449+ | No integration test for the `-f` + `--format json` combination. The three `-f` tests use text mode; the JSON tests use `-e`. A file loaded via `-f` and formatted as JSON is a distinct code path (the `source` variable concatenated from file content, not from `-e`). | Add `Cli_RunFile_WithJsonFormat_EmitsEnvelope()` that calls `RunCli("-f", SamplePath("linear-algebra.calc"), "--format", "json")` and asserts the result is valid JSON (contains `"results"` and `"errors"` keys) with exit 0. |
| 5 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 2449+ | No integration test for a non-`.calc` file extension returning exit 4. The `TryLoadSources` logic in `Program.cs` rejects non-`.calc` files with exit 4, but this path is untested in the real binary. | Add `Cli_RunFile_NonCalcExtension_Exit4()` that creates or uses a `.json` or `.txt` file path and asserts `RunCli("-f", "something.json").ExitCode == 4`. |
| 6 | Low | Code Organization | `src/Calc.Core/Evaluation/JsonValueFormatter.cs` | 1 | `using System.Collections.Immutable;` is unused. `ImmutableArray<T>` does not appear anywhere in the file body. The build passes only because the project does not treat IDE0005 (remove unused usings) as an error. | Remove the unused `using System.Collections.Immutable;` from `JsonValueFormatter.cs`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | `--show-expr` with function definitions propagates `InvalidOperationException` as a user-visible runtime error instead of a clean behaviour. The error path for JSON errors (results empty, errors array populated) is correctly implemented for `CalcError`; the regression is `InvalidOperationException` escaping the `TryRunJson` catch block. |
| Input Validation | PASS | Empty source, parse errors, runtime errors, and missing files all handled correctly with proper exit codes. `--format` unknown value, `--precision` non-positive, and missing `-f` argument all return exit 2 with a message. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. No stuttering. XML doc comments on all public types and methods. `internal` used correctly for `FormatMagnitude` and `EvaluateProgramItems`. |
| Code Organization | PASS | `Calc.Core` zero-I/O boundary respected — `JsonValueFormatter` and `JsonOutputFormatter` are pure string producers. File I/O (reading `-f` files) lives in `Calc.Cli/Program.cs`. Dependency flow is one-way. |
| Correctness | FAIL | Two correctness issues: (1) `--show-expr` + function def crashes; (2) `SourceSlice` produces wrong `expr` text for parenthesized statements. The named task behaviors (vector/matrix JSON, unit vectors, sample scripts) all work correctly. |
| Test Quality | FAIL | Missing coverage for `--show-expr` with function definitions (finding #1 is a regression this would have caught), `-f` + `--format json` combination, and non-`.calc` file extension exit 4. |

## Test Coverage
- Coverage: 94.8% (above 80% minimum)
- Missing coverage areas: `--show-expr` with function definitions; `-f` + `--format json` integration path; non-`.calc` file rejection path

## Summary

The core JSON output path is correct and complete: vectors serialize as JSON arrays, matrices as nested arrays, homogeneous-unit collections emit a single `"unit"` key, NaN serializes as `"NaN"`, complex values as `{"re":…,"im":…}`, and the spec §10 envelope structure (results/precision/angle/errors) is exact. The sample scripts run with exit 0 and produce documented output. Exit codes 0/2/3/4 are correct for all tested paths.

However, `--show-expr` with a function definition (`let f x = x + 1 --show-expr`) throws `InvalidOperationException` that escapes as a user-visible `Error[runtime]` (exit 3). This is a real user-facing breakage for any script that defines functions and uses `--show-expr`. Additionally, `SourceSlice` produces malformed `expr` strings for any parenthesized top-level expression (drops the leading `(`), and three test coverage gaps leave the regression undetected.
