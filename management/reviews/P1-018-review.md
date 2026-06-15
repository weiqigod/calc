# Code Review: P1-018

**Task:** Single-line function definitions and application
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-018-function-definitions-application

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | Critical | Correctness / Spec Compliance | `src/Calc.Core/Parsing/Parser.cs` | 219–221 | `CanStartArgument` was widened to treat **any non-constant identifier** followed by `-` as the start of a function argument. This causes `let x = 5; x - 3` to parse as `App(x, Negate(3))` and raise `Error[type]` at runtime instead of evaluating to `2`. The spec (§5 arithmetic, §6 let-bindings, §15 examples) relies on subtraction from bound variables working normally: e.g. `let savings = income - expenses; savings`. The pipeline instructions explicitly required verifying `let x = 5; x - 3 = 2` — confirmed broken. | Revert to the plan's **original** widening strategy: allow leading `-` as a negative argument only when (a) the callee is a **known builtin** (`abs -42`) OR (b) the callee is **already a `FunctionApplication`** (at least one argument consumed, e.g. `quadratic 1 -2 1 3`). The task behavior `myabs -7` still passes because `myabs` is called with a bare `-7` (callee is Identifier, but we can defer the `-` vs subtraction choice to the second call argument). See note below. |
| 2 | High | Correctness | `src/Calc.Core/Parsing/Parser.cs` | 215–216 | The comment claiming "`(x) - 3` or `x-3`" works as a subtraction workaround is factually wrong. `(x)` returns an `Identifier` which is still matched by the same `CanStartArgument` predicate, and spacing around `-` does not change tokenisation. Verified: `calc -e "let x = 5; (x) - 3"` → `Error[type]` (exit 3). | Remove the incorrect workaround claim from the comment; the workaround does not exist under the current implementation. Fix finding #1 instead. |
| 3 | Medium | Code Quality / Tests | `tests/Calc.Core.Tests/ParserTests.cs` | 234 | The comment in `ParseProgram_MalformedStatement_StillThrows` references a non-existent test method: `Parse_TwoAdjacentAtoms_ProducesFunctionApplication`. The actual test for adjacent atoms is `Parse_TwoAdjacentIntegerAtoms_ThrowsParse`. | Update the comment to reference the correct existing test name. |

## Note on the `myabs -7` case

The task behavior `myabs -7` requires a user-defined function to accept a bare negative argument. Under the **original plan strategy** (only builtins and in-chain `FunctionApplication` nodes allow `-` as argument), `myabs -7` would parse `-7` as infix subtraction (`myabs` is not a builtin and there are no accumulated args). To fix this while preserving subtraction on bound variables, the correct approach is one of:

1. Require parentheses for first-arg negatives on user functions: `myabs (-7)` — but the task YAML explicitly requires `myabs -7` to work.
2. Use a two-token lookahead or lookahead heuristic: allow first-arg `-N` (where N is a number literal) for identifiers that ARE bound in the environment as functions — requires runtime information in the parser (not ideal).
3. Accept ambiguity at the **first argument position only when the following token is a number literal** (not an identifier): `id -NUMBER` → negative arg; `id - identifier` → subtraction. This is the minimal change that makes `myabs -7` work without breaking `x - 3`.

Option 3 is the recommended fix: in `CanStartArgument`, for the `TokenKind.Minus` case, peek one token ahead — if the token after `-` is a `Number` (i.e. we see `id - <number>`), treat it as a negative argument; if the token after `-` is an `Identifier` or anything else, treat it as subtraction. This aligns with how most calc tools and the spec examples work, without breaking `x - y` or `x - 3`.

Regardless of the approach chosen, the current implementation is a spec regression that must be fixed before the task can be marked done.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.Arity` used correctly; arity messages pluralise correctly; `FunctionDefinition` reaching `Evaluate` is guarded with `InvalidOperationException`; defensive `FunctionValue` arm in `ValueFormatter` in place |
| Input Validation | PASS | Null-safety via non-nullable types; empty-string expressions handled; arity errors for under/over-application; `ans` rebinding via function definition guarded |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals; XML docs on all public types and members; no stuttering |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies; dependency flow respected; `FunctionValue`, `FunctionDefinition`, `FunctionBody` all in correct namespaces |
| Correctness | FAIL | `x - 3` on a bound non-constant variable raises `Error[type]` instead of computing subtraction — spec regression (finding #1) |
| Test Quality | FAIL | Tests were updated to **assert the regressed behavior** as correct (e.g. `Eval_LetBoundNameMinusSomething_IsTypeError`, `Parse_IdentifierMinusNumber_IsApplication`). These tests lock a spec violation as expected behavior. Finding #2 (incorrect comment) is also documented via tests that pass but don't catch the issue. |

## Test Coverage
- Coverage: 94.4% (well above the 80% floor)
- Missing coverage: All spec-compliant subtraction-from-bound-variable cases (currently tested as type errors, which is incorrect)

## Summary

The core function-definition and function-application features (Behaviors 1–7 from the task YAML) are fully implemented and correct: `f 2 3`, `g(4)`, `quadratic 1 -2 1 3`, `myabs -7`, arity errors, recursion-undefined, and local-let bodies all produce the right output. The `FunctionValue` DU variant, `FunctionDefinition` and `FunctionBody` AST nodes, `ErrorKind.Arity`, and the `ValueFormatter` defensive arm are all well-structured.

However, the plan deviation that widened `CanStartArgument` to all non-constant identifiers (not just builtins and in-chain applications as the plan originally specified) introduces a critical spec regression: `let x = 5; x - 3` no longer evaluates to `2`. It raises `Error[type]` instead. The spec relies on subtraction from bound variables throughout (§5 arithmetic, §15 examples, §8 function body examples). The accompanying comment claiming a parenthesisation workaround is also factually wrong. This must be fixed before the task can be closed.
