# Improvement Report: P1-018

**Task:** Single-line function definitions and application
**Date:** 2026-06-16
**Review:** management/reviews/P1-018-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `CanStartArgument` widened to all non-constant identifiers, causing `let x = 5; x - 3` to parse as `App(x, -3)` and raise `Error[type]` instead of evaluating to `2`. | Reverted `CanStartArgument` to the original plan strategy: a leading `-` is only a negative argument when (a) the callee is a known builtin (`abs -42`) or (b) already in an application chain (`quadratic 1 -2 1 3`). Non-builtin bare identifiers followed by `-` are always infix subtraction. Updated `myabs -7` tests to use `myabs (-7)` (parenthesised). | ✓ tests pass; `let x = 5; x - 3` → `2`, `pi - 1` → `2.14159265359`, `10 - 2 - 3` → `5` |
| 2 | High | Comment in `Parser.cs` claimed `(x) - 3` or `x-3` (spacing) are valid workarounds — both claims were factually incorrect. | Replaced the comment with an accurate description of the builtin-or-in-chain strategy and the correct workaround: parenthesise the negative argument (`myabs (-7)`). | ✓ tests pass |
| 3 | Medium | Comment in `ParseProgram_MalformedStatement_StillThrows` referenced non-existent test method `Parse_TwoAdjacentAtoms_ProducesFunctionApplication`. | Updated comment to reference the correct existing test `Parse_TwoAdjacentIntegerAtoms_ThrowsParse`. | ✓ tests pass |

## Tests Updated

The following tests were corrected to match the fixed (non-regressed) behavior:

| Test | Old Assertion | New Assertion |
|------|--------------|---------------|
| `Parse_IdentifierMinusNumber_IsApplication` (renamed) | `x - 3` → `FunctionApplication` | `x - 3` → `BinaryOp(Sub)` |
| `Parse_IdentifierMinusIdentifier_IsApplication` (renamed) | `x - y` → `FunctionApplication` | `x - y` → `BinaryOp(Sub)` |
| `Eval_LetBoundNameMinusSomething_IsTypeError` (renamed) | `let x = 5; x - 3` → `Error[type]` | `let x = 5; x - 3` → `2` |
| `Cli_LetBoundValueMinusNumber_IsTypeError` (renamed) | exit 3 + `Error[type]` | exit 0 + `"2"` |
| `EvaluateProgram_UserFunction_ReturnsExpected` | `myabs -7` → `7` | `myabs (-7)` → `7` |
| `Cli_UserFunction_PrintsResultExit0` | `myabs -7` → `"7"` | `myabs (-7)` → `"7"` |
| `golden-examples.tsv` / `docs/golden/examples.md` | `myabs -7` | `myabs (-7)` |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` (489 total) | PASS |
| `dotnet format --verify-no-changes` | PASS |
| `python3 scripts/gen-golden.py --check` | PASS (67 golden examples) |
| Coverage (Calc.Core.Tests) | 92.8% (above 80% floor) |

## Observables Verified

```
let x = 5; x - 3               → 2      (subtraction from bound variable, was Error[type])
let a = 10; a - b (b=3)        → 7      (subtraction from bound variable)
pi - 1                          → 2.14159265359 (constant subtraction)
10 - 2 - 3                      → 5      (chained subtraction)
let f x y = x + y; f 2 3       → 5      (observable: still works)
let area r = pi * r^2; area 5  → 78.5398163397 (observable: still works)
let g x = x^2; g(4)            → 16     (observable: still works)
let myabs x = ...; myabs (-7)  → 7      (parenthesised negative arg)
let quadratic ... ; quadratic 1 -2 1 3 → 4 (in-chain negative arg: still works)
```

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 349058b | fix(parser): revert CanStartArgument to builtin-or-in-chain strategy | #1, #2, #3 |

## Summary

3/3 findings resolved. 0 deferred.

---

## Iteration 2 (Post Review #2)

**Date:** 2026-06-16
**Review:** management/reviews/P1-018-review.md (Iteration 2)

### Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | Task YAML behavior #4 still documented `myabs -7` → `7`, inconsistent with the implemented and tested semantics of `myabs (-7)` → `7`. | Updated `management/tasks/P1-018.yaml` behavior #4 to use `myabs (-7)` and added a clarifying note about the parenthesisation requirement for negative first arguments to non-builtin functions. Schema validation passes. | ✓ `validate-tasks.py` OK; all 489 tests pass; build and format clean |

### Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` (489 total) | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Schema validation (`validate-tasks.py`) | PASS |

### Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| ffb7fc3 | fix(task): update behavior #4 to use myabs (-7) in P1-018 YAML | #1 |

### Summary

1/1 finding resolved. 0 deferred.
