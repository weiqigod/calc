# Code Review: P2-011

**Task:** withUnit for dimensionless values
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P2-011-withunit-dimensionless

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `AlreadyHasUnit` raised as `CalcError` with `ErrorKind.AlreadyHasUnit`, correct `SourceSpan`, and a clear hint. `UnknownUnit` comes from `ParseUnitAtom` (existing path) with did-you-mean suggestions. `Type` guard for non-numeric values is correct. No bare exceptions for user-facing failures. |
| Input Validation | PASS | Unknown unit raises `UnknownUnit` at parse time. Already-has-unit raises `AlreadyHasUnit` at eval time. Non-numeric values (boolean/string/complex/NaN) raise `Type`. `FunctionValue` cannot appear as the argument in practice (bare function reference raises `Arity` before reaching the type guard). Vector/matrix types are not yet implemented (P3), so the guard is complete for the current value set. |
| Naming | PASS | `WithUnit`, `EvaluateWithUnit`, `ParseWithUnit`, `WithUnitKeyword` — all follow .NET PascalCase/camelCase conventions. `WithUnit.cs` has full XML doc comments on the type and both record parameters. No stuttering. |
| Code Organization | PASS | `Calc.Core` has no I/O or console dependencies. `WithUnit` AST node lives in `Calc.Core/Ast`, parser change in `Calc.Core/Parsing`, evaluator change in `Calc.Core/Evaluation`. Dependency flow respected. `WithUnit` is a `sealed record` (immutable). |
| Correctness | PASS | `decimal` used throughout. `withUnit` does not convert magnitude — it only stamps the dimension (`value with { Unit = dimension with { DisplayName = displayName } }`). `NormalizeDisplayName` correctly maps `kg*m/s^2` → `N` and leaves `K` verbatim (base unit, no derived match). `BuildUnitDimension` reused unchanged. Switch arm (`WithUnit wu => EvaluateWithUnit(wu, env)`) placed before the catch-all `_ =>` arm — exhaustiveness preserved. Span for error points at the unit argument, which is the conflicting operand. |
| Test Quality | PASS | All 6 task behaviors have at least one test. Parser tests cover the `WithUnit` node shape, compound units, parenthesised values, and unknown-unit rejection. Evaluator tests cover success cases (3 data rows), already-has-unit, magnitude-unchanged assertion, shadowing (`Interpreter.Run`), and non-numeric type guard. Integration tests exercise the real binary for both success (exit 0, stdout) and error (exit 3, stderr). Golden corpus has 3 entries for the spec examples. |

## Test Coverage
- Coverage: 94.4% (min 80%)
- Missing coverage: none identified in changed files

## Summary

The implementation is correct and complete. The `withUnit` special form is properly recognized as a soft keyword in the parser prefix path (reusing `ParseUnitExpr` for the unit argument), the `WithUnit` AST node is clean with full XML docs, the evaluator stamps the unit without converting the magnitude, the `AlreadyHasUnit` error kind is correctly kebab-cased, and all six task behaviors are covered by unit tests, integration tests, and golden examples. All observable outputs from the task YAML are verified correct. CI gate (build, tests, coverage, format, smoke) passes cleanly.
