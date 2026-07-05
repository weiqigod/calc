# Code Review: P2-014

**Task:** Allow general expressions as the coefficient in custom unit definitions
**Reviewer:** AI
**Date:** 2026-07-05
**Branch:** feature/P2-014-general-expr-unit-coefficient

## Verdict: PASS

## Findings

None.

## Iteration 2 Notes

This is a fresh full review pass (not just a re-check of the prior finding), performed
after commit `2f2b78e` ("fix(units): guard `IntegerValue` coefficient against
unit-bearing values") resolved the sole High-severity finding from iteration 1.

**Verification of the fix (`src/Calc.Core/Evaluation/Evaluator.cs:848-858`):**
`CoerceUnitCoefficient` now reads:
```csharp
private static decimal CoerceUnitCoefficient(CalcValue value, SourceSpan span) => value switch
{
    IntegerValue { Unit: null } i => i.Value,
    ScalarValue { Unit: null } s => s.Value,
    IntegerValue or ScalarValue => throw new CalcError(ErrorKind.Type, span,
        "a unit coefficient must be dimensionless",
        hint: "put the unit after the coefficient, e.g. '2 rad/s' not '(2 rad) /s'"),
    _ => throw new CalcError(ErrorKind.Type, span,
        "a unit coefficient must be a real number",
        hint: "use a real-valued constant expression for the coefficient"),
};
```
The `IntegerValue` arm now carries the same `Unit: null` guard as `ScalarValue`, and both
unit-bearing cases share one merged throw arm — matching the codebase's established
`value.Unit is { }` idiom (e.g. `EvaluateWithUnit`, line 607). Manually reproduced against
the real binary, both before-buggy-case and its previously-correct sibling now behave
identically:
- `unit z2 = (withUnit rad 5) m; 1 z2 => m` → `Error[type] ... a unit coefficient must be
  dimensionless`, exit 3 (previously silently registered and printed `5.0 m`).
- `unit z = (withUnit rad 5.5) m; 1 z => m` → same error, exit 3 (unchanged, was already
  correct).
A regression test, `Evaluate_IntegerUnitBearingCoefficient_RaisesType`
(`tests/Calc.Core.Tests/EvaluatorTests.cs:1688-1692`), pins this. All quality gates
(`dotnet build`, `dotnet test`, coverage, `dotnet format`, smoke, golden-corpus-fresh) pass
per `management/plans/P2-014-improved.md`, independently re-confirmed below.

**Fresh audit performed for iteration 2** (not limited to the prior finding):
- Re-read `src/Calc.Core/Ast/UnitDefinition.cs`, `Parser.cs`, `Evaluator.cs` diffs in full
  against `main`, plus every changed test file (`ParserTests.cs`, `EvaluatorTests.cs`,
  `CliTests.cs`) and doc/golden/backlog changes.
- Confirmed `ReadNumericCoefficient` and the old 3-arg `ComputeUnitDefinitionDimension`
  are fully removed with no remaining callers (only stale, gitignored coverage XML
  artifacts from prior local runs still mention the old method names — not part of the
  diff, not tracked).
- Confirmed `_inUnitCoefficient` is the *only* consumer needed at the *only* postfix
  unit-attachment site (`grep -n "BindingPower.UnitAttachment"` returns exactly one match,
  guarded correctly), and its save/restore in `ParseCoefficientExpr` mirrors the existing
  `_inComprehensionSource`/`_inUnderscoreLambdaBody` idiom precisely.
- Manually re-verified all 4 task behaviors plus every edge case called out in the plan's
  "Risks and Edge Cases" section against the real binary: spec §6 `(2*pi/60) rad/s`
  (→ `6.28318530718 rad/s`, exit 0); bare-literal regression unchanged; unparenthesized
  `2*3 m` consistent with parenthesized form; div-by-zero (`(1/0) s` → exit 3,
  `Error[division-by-zero]`); overflow (`1e400 m` and `(1e400) m` → exit 3,
  `Error[overflow]`, both bare and parenthesized paths); `NaN` (bare → parse error as
  before, parenthesized → clean `Error[type]`, not a crash); nonsensical nested-unit
  coefficient `(5 m) s` → clean `Error[parse] ... expected ')'`, not a crash.
- Re-ran the full CI gate (`./scripts/ci-local.sh`) end to end: build (0 warnings), all 5
  test projects (3849 tests total, 0 failed), coverage 94.7% (min 80%), format clean,
  smoke suite green, golden corpus fresh (344 examples), backlog/task-schema reconciliation
  clean.
- Working tree is clean; `management/backlog.yaml` and `management/tasks/P2-014.yaml`
  correctly reflect `status: review` with the branch/planned_date recorded.

**Minor observation (not a finding):** no test exercises a unit-bearing `ScalarValue`
coefficient (e.g. `unit z = (withUnit rad 5.5) m`) directly in the P2-014 test additions —
only the previously-broken `IntegerValue` case (`Evaluate_IntegerUnitBearingCoefficient_
RaisesType`) and the `_` fallback case (`Evaluate_ComplexCoefficient_RaisesType`) are
covered by dedicated tests. This is not flagged as a finding: after the fix, `IntegerValue`
and `ScalarValue` unit-bearing coefficients are handled by the *same* merged switch arm
(`IntegerValue or ScalarValue => throw ...`), so the existing regression test already
exercises that exact line/branch; a second test for the `ScalarValue` variant of the same
arm would be redundant, not more correct. Manually confirmed the `ScalarValue` case
(`(withUnit rad 5.5) m`) still raises the same error.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | Every failure path in the diff (division-by-zero, overflow, complex, NaN, non-numeric, unit-bearing `IntegerValue`/`ScalarValue`) raises `CalcError` with the correct `ErrorKind`, a `SourceSpan`, and a `Hint`. No bare exceptions for expected failures; `InvalidOperationException`/`!`-justified asserts are reserved for genuinely impossible states (non-empty `Factors`, pre-validated unit names). |
| Input Validation | PASS | The coefficient gate (`Integer`/`Float`/`LParen`) is deliberately narrow and documented; every input outside that gate or that fails to fold cleanly produces a `CalcError`, not a crash (verified above for NaN, overflow, div-by-zero, nested-unit nonsense, unit-bearing values). |
| Naming | PASS | `ParseCoefficientExpr`, `_inUnitCoefficient`, `CoerceUnitCoefficient` follow `PascalCase`/`_camelCase`; no stuttering; `UnitDefinition.Coefficient`'s XML doc updated to describe the new `Expr` type and eval-time fold. |
| Code Organization | PASS | `Calc.Core` module boundary intact (no I/O); `Parser.cs` still has zero dependency on `Evaluation`; dead code (`ReadNumericCoefficient`) removed in the same commit as its sole call site; single postfix-unit-attachment site correctly guarded. |
| Correctness | PASS | All 4 required behaviors plus every edge case in the plan's risk analysis verified against the real binary; the iteration-1 asymmetry (unit-bearing `IntegerValue` silently accepted) is fixed and regression-tested. |
| Test Quality | PASS | Parser-level, evaluator-level, and CLI-integration tests for all 4 behaviors; golden `#=>` example added and corpus regenerated/fresh; regression test added for the fixed finding. |

## Test Coverage
- Coverage: 94.7% line coverage (project-wide, `./scripts/ci-local.sh` gate; min 80%).
- Missing coverage: none identified that affects correctness (see "Minor observation" above — a stylistic test-redundancy note only, not a coverage gap in any executed code path).

## Summary
The iteration-1 High finding is correctly and completely fixed: `CoerceUnitCoefficient`'s `IntegerValue` arm now carries the same `Unit: null` guard as `ScalarValue`, both unit-bearing cases share one merged, correctly-message error arm, and the fix is pinned by a new regression test plus manual verification against the real binary showing the previously-asymmetric cases (`IntegerValue` vs. `ScalarValue` unit-bearing coefficients) now behave identically. A fresh full audit of the parser, evaluator, and test changes — not limited to the prior finding — found no further issues: module boundaries, naming, error handling, and edge-case behavior (overflow, NaN, div-by-zero, nested-unit nonsense) are all correct and clean. The full CI gate passes end to end.
