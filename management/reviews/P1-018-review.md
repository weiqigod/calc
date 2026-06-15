# Code Review: P1-018

**Task:** Single-line function definitions and application
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-018-function-definitions-application
**Iteration:** 2 (post-improvement)

## Verdict: FAIL

## Pre-audit Gate

`./scripts/ci-local.sh` passes: build clean (0 warnings), 489 tests pass, 94.4% line coverage, format clean, smoke PASS.

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | High | Spec Compliance | `management/tasks/P1-018.yaml` | 21 | Task YAML behavior #4 states: *"Given `let myabs x = if x < 0 then -x else x; myabs -7`, when evaluated, then it prints `7`"*. The implementation returns `Error[arity]` for `myabs -7`: the bare identifier `myabs` followed by `-7` is treated as infix subtraction (callee is a non-builtin Identifier with no consumed args, so `-` is not a negative argument). The accepted fix for the P1-018-review.md Critical finding (subtraction regression) required narrowing `CanStartArgument`, and the improvement report correctly updated tests and golden corpus to use `myabs (-7)`. However, the task YAML behavior itself was never updated. The behavior contract (`management/tasks/P1-018.yaml`) and the implementation are now inconsistent. | Update the task YAML behavior #4 to replace `myabs -7` with `myabs (-7)` to reflect the implemented and tested semantics. The workaround (parenthesise a negative first argument to a user function) is accurate and matches the improvement report. No code change is needed — only the task YAML needs updating. |

## Regression Verification (Iteration 1 Critical Findings)

All three findings from the iteration 1 review are confirmed resolved:

| Finding | Status | Verification |
|---------|--------|-------------|
| Critical: `x - 3` parsed as `App(x, -3)` | RESOLVED | `let x = 5; x - 3` → `2` ✓ |
| Critical: `income - expenses` broken | RESOLVED | `let income = 100; let expenses = 40; income - expenses` → `60` ✓ |
| Critical: `x - y` broken | RESOLVED | `let x = 10; let y = 3; x - y` → `7` ✓ |
| Critical: `pi - 1` broken | RESOLVED | `pi - 1` → `2.14159265359` ✓ |
| High: incorrect comment about `(x) - 3` workaround | RESOLVED | Comment now accurately describes builtin-or-in-chain strategy ✓ |
| Medium: stale test comment | RESOLVED | Comment updated to reference `Parse_TwoAdjacentIntegerAtoms_ThrowsParse` ✓ |
| Integration: `let f x y = x + y; f 2 3` | WORKS | Returns `5` ✓ |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.Arity` used correctly; arity messages pluralise correctly; `FunctionDefinition` reaching `Evaluate` guarded with `InvalidOperationException`; defensive `FunctionValue` arm in `ValueFormatter` in place; `ErrorKind.Arity` renders `"arity"` correctly |
| Input Validation | PASS | Non-nullable types throughout; empty-program handled; arity errors for under/over-application; `ans` rebinding via function definition guarded with `ErrorKind.ReservedWord` |
| Naming | PASS | `PascalCase` types/members (`FunctionValue`, `FunctionDefinition`, `FunctionBody`, `Flatten`, `ApplyUserFunction`, `ArityError`); `camelCase` locals/params; `_camelCase` private fields; XML docs on all public types and members; no stuttering |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies; dependency flow respected; all new types in correct namespaces (`Calc.Core.Types`, `Calc.Core.Ast`); `Calc.IO` untouched |
| Correctness | PASS | Core arithmetic (subtraction, application precedence), function evaluation, closure semantics, local-let scoping, arity checking, and recursion-undefined all correct per the spec |
| Test Quality | PASS | All 7 task observable behaviors covered by unit and integration tests; parser tree-shape tests verify AST structure; golden corpus updated (67 examples); integration tests launch real binary; arity, recursion, local-let-leak, and late-binding-closure tests all present and correct |

## Spec Compliance Check

| Behavior | Test(s) | Status |
|----------|---------|--------|
| `f 2 3` → `5` (space-separated multi-arg) | `Cli_UserFunction_PrintsResultExit0`, `EvaluateProgram_UserFunction_ReturnsExpected`, golden | PASS |
| `g(4)` and `g 4` → `16` (paren and space call) | Same theory rows | PASS |
| `quadratic 1 -2 1 3` → `4` (negative arg in chain) | Same theory row | PASS |
| `myabs (-7)` → `7` (conditional body; test uses parenthesized form) | Same theory row | PASS (but task YAML says `myabs -7`) |
| `f` alone → `Error[arity]` (exit 3) | `Cli_FunctionArityError_WritesStderrExit3`, `BareFunctionReference_ThrowsArity` | PASS |
| `fac 5` → `Error[undefined]` (recursion unsupported) | `Cli_RecursiveFunction_WritesUndefinedErrorExit3`, `RecursiveCall_ThrowsUndefined` | PASS |
| `f x = let y = ...; f 5` → `11` (local-let body) | Same theory row + integration test | PASS |

## Test Coverage
- Line coverage: 94.4% (above the 80% floor)
- Missing: No meaningful gaps. The single finding is a task YAML documentation issue, not a code gap.

## Summary

The iteration 1 Critical subtraction regression (`x - 3` parsed as function application) is fully and correctly resolved. All four requested regression cases (`let x = 5; x - 3` → `2`, `income - expenses`, `x - y`, `pi - 1`) produce the correct output. Legitimate function application (`let f x y = x + y; f 2 3` → `5`, multi-arg chains with in-chain negative arguments like `quadratic 1 -2 1 3` → `4`) still works. Code quality, architecture, error handling, and test quality are all strong.

One finding remains: the task YAML behavior #4 still documents `myabs -7` → `7`, but the implementation (correctly) requires `myabs (-7)` → `7` — a deliberate, documented tradeoff made in the improvement phase. The task YAML was not updated to reflect this accepted deviation. Fixing this requires a one-line update to `management/tasks/P1-018.yaml`, not a code change.
