# Code Review: P1-020

**Task:** Multi-line function bodies with local bindings and conditionals
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-020-multiline-function-bodies
**Iteration:** 2 (re-review after `/improve`)

## Verdict: PASS

## Findings

No findings.

All four findings from the iteration-1 review were resolved by commit `5ec2e51`:

| # | Prior Finding | Resolution Verified |
|---|---------------|-------------------|
| 1 | `Peek(int offset)` dead code in `Parser.cs` | Deleted; only `PeekInfix` remains. |
| 2 | `EvaluateStatement` duplicated inline `ans` guards (DRY violation) | Both inline blocks replaced with `GuardName(def.Name, def.Span)` / `GuardName(binding.Name, binding.Span)` at lines 70 and 80. |
| 3 | No test for top-level `FunctionDefinition` named `ans` | `EvaluateProgram_FunctionDefNamedAns_ThrowsReservedWord` added. |
| 4 | No test for nested `FunctionDefinition` named `ans` inside body | `EvaluateProgram_NestedFunctionDefAns_ThrowsReservedWord` added. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with correct `ErrorKind` throughout. Call-frame stamping is innermost-wins; argument evaluation correctly excluded from the try block. `WithCallSite` preserves kind/span/hint/suggestion. All `InvalidOperationException` throws are programmer-bug guards for impossible states only. |
| Input Validation | PASS | NRT enabled; no `!` suppressors. Empty programs, zero divisors, undefined names, arity errors, reserved-word rebinds all handled with appropriate `CalcError`. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields throughout. No stuttering. XML doc comments on all public types and members (`CallFrame`, `FunctionBody`, `WithCallSite`, `EvaluateBodyStatement`, `GuardName`). |
| Code Organization | PASS | `Calc.Core` has no I/O or console dependencies. Dependency flow is correct. Dead code (`Peek`) removed. `GuardName` helper now used consistently by both `EvaluateStatement` and `EvaluateBodyStatement` — single source of truth for `ans` guarding. |
| Correctness | PASS | All 6 behaviors implemented correctly. Nested def scoping via immutable environment child is sound. Call-frame semantics (innermost wins, arguments excluded) match spec §13. `FunctionBody.Statements` rename is compiler-enforced; all call sites updated. `decimal` used throughout. |
| Test Quality | PASS | 18 new test methods across unit, integration, and golden layers. All 6 behaviors from the task YAML are covered. Top-level and body-local `ans`-guarding paths both tested. Golden corpus updated with 2 single-line nested-def examples (lines 138–139 of `docs/golden/examples.md`). |

## Test Coverage

- Overall: **95.4%** (well above 80% minimum)
- `CallFrame.cs`: 100%
- `ErrorFormatter.cs`: 100%
- `FunctionBody.cs`: 100%
- `GuardName`: 100% (exercised by both `EvaluateStatement` and `EvaluateBodyStatement` paths)
- `EvaluateBodyStatement` `_ =>` arm: intentionally unreachable programmer-bug guard; acceptable at 0%
- No dead code remaining

## Summary

The implementation is correct and well-engineered. All findings from iteration 1 were cleanly resolved: the dead `Peek` method was removed, the `ans` guard was unified under `GuardName` in both statement dispatch paths, and two missing test cases were added to close the coverage gap. The core slice — nested local function definitions in bodies, call-site stamping on in-body errors, and scope isolation — is fully implemented, tested at three levels (unit, integration, golden), and compliant with all project standards.
