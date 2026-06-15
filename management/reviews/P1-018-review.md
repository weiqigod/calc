# Code Review: P1-018

**Task:** Single-line function definitions and application
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-018-function-definitions-application
**Iteration:** 3 (post-improvement of iteration 2)

## Verdict: PASS

## Pre-audit Gate

`./scripts/ci-local.sh` passes: build clean (0 warnings), 489 tests pass (322 core + 67 golden + 88 integration + 12 repl), 94.4% line coverage, format clean, smoke PASS.

## Findings

No findings.

## Regression Verification (Iteration 2 Findings)

All findings from the iteration 2 review are confirmed resolved:

| Finding | Status | Verification |
|---------|--------|-------------|
| High: Task YAML behavior #4 documented `myabs -7` inconsistent with implementation | RESOLVED | `management/tasks/P1-018.yaml` behavior #4 now uses `myabs (-7)` with explanatory note; commit ffb7fc3 ✓ |

## Iteration 1 & 2 Regression Summary

| Finding | Status | Verification |
|---------|--------|-------------|
| Critical: `x - 3` parsed as `App(x, -3)` | RESOLVED | `let x = 5; x - 3` → `2` ✓ |
| Critical: `income - expenses` broken | RESOLVED | subtraction from any non-builtin identifier works ✓ |
| Critical: `pi - 1` broken | RESOLVED | `pi - 1` → `2.14159265359` ✓ |
| High: inaccurate comment about `(x) - 3` workaround | RESOLVED | comment accurately describes builtin-or-in-chain strategy ✓ |
| Medium: stale test comment | RESOLVED | references correct test name ✓ |
| High: Task YAML behavior #4 `myabs -7` vs `myabs (-7)` | RESOLVED | YAML updated to `myabs (-7)` ✓ |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.Arity` used correctly; arity messages pluralise correctly (`argument` vs `arguments`); `FunctionDefinition` reaching `Evaluate` guarded with `InvalidOperationException`; defensive `FunctionValue` arm in `ValueFormatter` in place; `ErrorKind.Arity` renders `"arity"` correctly in `ErrorFormatter` |
| Input Validation | PASS | Non-nullable types throughout; empty-program handled; arity errors for under/over-application (0, 3 args to 1-param functions tested); `ans` rebinding via function definition guarded with `ErrorKind.ReservedWord`; type error for applying a non-function value |
| Naming | PASS | `PascalCase` types/members (`FunctionValue`, `FunctionDefinition`, `FunctionBody`, `Flatten`, `ApplyUserFunction`, `ArityError`); `camelCase` locals/params; XML docs on all public types and members in all new files; no stuttering; all private helpers follow conventions |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies; all new types in correct namespaces (`Calc.Core.Types`, `Calc.Core.Ast`); `Calc.IO` untouched; dependency flow one-way `Cli→Repl→IO→Core` maintained; `Flatten` is a private static helper; immutable `ImmutableArray<T>` used for `Parameters` and `Locals` |
| Correctness | PASS | Call-by-value semantics correct (args evaluated in caller env); closure captures pre-definition env (recursion → undefined, confirmed); local lets scoped correctly (no leak, confirmed); negative in-chain arguments work (`quadratic 1 -2 1 3` → 4); subtraction from non-builtin identifier is infix (not application); `ParseApplication` loop guard properly parenthesized; `out var bound` scoping across lines 183/204 is valid C# |
| Test Quality | PASS | All 7 task behaviors covered by unit and integration tests; parser tree-shape tests verify AST structure; golden corpus updated (67 examples, includes all 7 P1-018 cases); integration tests launch real binary and assert stdout/stderr/exit-code; arity, over-application, recursion, local-let-leak, late-binding-closure, and silent-def tests present; `ErrorFormatterTests` covers `ErrorKind.Arity → "arity"`; smoke test exercises function definition and `area 5` |

## Spec Compliance Check

| Behavior | Test(s) | Status |
|----------|---------|--------|
| `f 2 3` → `5` (space-separated multi-arg call) | `Cli_UserFunction_PrintsResultExit0`, `EvaluateProgram_UserFunction_ReturnsExpected`, golden | PASS |
| `g(4)` and `g 4` → `16` (paren and space-separated single-arg calls) | Same theory rows | PASS |
| `quadratic 1 -2 1 3` → `4` (negative arg in application chain) | Same theory row + golden | PASS |
| `myabs (-7)` → `7` (conditional body; negative first arg parenthesised — documented tradeoff) | Same theory row + golden | PASS |
| `f` alone → `Error[arity]`, exit 3 | `Cli_FunctionArityError_WritesStderrExit3`, `BareFunctionReference_ThrowsArity` | PASS |
| `fac 5` → `Error[undefined]` (recursion unsupported) | `Cli_RecursiveFunction_WritesUndefinedErrorExit3`, `RecursiveCall_ThrowsUndefined` | PASS |
| `let f x = let y = ...; f 5` → `11` (local-let body) | Same theory row + integration test | PASS |

## Test Coverage
- Line coverage: 94.4% (well above the 80% floor)
- No meaningful gaps

## Summary

After three review iterations, P1-018 is in excellent shape. The core feature (user-defined functions with closures, single-line bodies, arity checking) is fully implemented, all seven task behaviors are verified end-to-end, and all previously found issues are resolved. The critical subtraction regression (iteration 1) and the task YAML inconsistency (iteration 2) are both confirmed fixed. Code quality, architecture, error handling, and test coverage all meet or exceed project standards.
