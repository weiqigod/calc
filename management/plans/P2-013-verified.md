# Verification Report: P2-013

**Task:** Normalize compound unit display to a base unit when no derived-unit name matches
**Verified by:** AI
**Date:** 2026-07-04
**Branch:** feature/P2-013-normalize-base-unit-display
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet build` | PASS | 0 warnings, 0 errors |
| `dotnet test` (full suite via `ci-local.sh`) | PASS | 3744 tests total (176 Repl + 442 Golden + 2319 Core + 187 IO + 620 Integration), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 21/21 smoke checks pass, including `:load testdata/physics.calc; h 2` → `19.6133` |
| Coverage | 94.6% | Meets >= 80% threshold |
| `scripts/gen-golden.py --check` | PASS | 332 golden examples fresh |
| `scripts/validate-tasks.py` | PASS | 105 task files valid |
| `scripts/reconcile-backlog.sh` | PASS | 105 tasks consistent with git |

## Observable Output

```
$ dotnet run --project src/Calc.Cli --no-build -- -e "let g = 9.80665 m/s^2; let h t = 0.5*g*t^2; h (2 s)"
19.6133 m
```

Expected (task YAML): `19.6133 m` (previously `19.6133 m/s^2*s^2`)
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `h (2 s)` prints `19.6133 m` (spec Quick Start / §9) | `CombineMultiplicative_WithRegistry_AccelTimesTimeSquared_NamesMetre`, `Cli_CompoundLeftoverDisplay_PrintsExpected_Exit0`, `Cli_QuickStartObservable_DoesNotRegressToOldCompoundString`, golden `#=>` example | PASS |
| 2 | `(g * 2.5 s) => km/h` converts correctly | `Cli_CompoundLeftoverDisplay_PrintsExpected_Exit0`, golden `#=>` example — verified live: `88.25985 km/h` | PASS |
| 3 | `5 N * 2 m` still prints `10 J` (derived-unit match unchanged) | `CombineMultiplicative_WithRegistry_KgMOverS2_NamesNewton` (pre-existing), `Cli_CompoundLeftoverDisplay_PrintsExpected_Exit0` — verified live: `10 J` | PASS |
| 4 | Genuinely-compound leftover falls back to compound display, no regression | `CombineMultiplicative_WithRegistry_MetreTimesSecond_KeepsCompound`, `CombineMultiplicative_WithRegistry_KmAccelTimesTimeSquared_KeepsCompound`, `Cli_CompoundLeftoverDisplay_PrintsExpected_Exit0` (`10 m * 5 s` → `50 m*s`) — verified live | PASS |

All targeted tests run explicitly via `dotnet test --filter`: 4/4 Core unit tests pass, 6/6 Integration tests pass (5 `[Theory]` cases + 1 regression `[Fact]`).

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `ci-local.sh` test step: 3744/3744 passed | PASS |
| 2 | Observable output works as specified | Live run: `19.6133 m` | PASS |
| 3 | Test coverage >= 80% | 94.6% reported by `ci-local.sh` | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build`: 0 Warning(s), 0 Error(s) | PASS |
| 5 | Golden test added locking spec's own `h (2 s)` Quick Start example | `docs/golden/examples.md:410` section "Compound-unit display normalizes to a base unit (spec Quick Start, §9) — P2-013"; regenerated `golden-examples.tsv` (332 examples, fresh) | PASS |
| 6 | Integration test exercises the real binary | `tests/Calc.Integration.Tests/CliTests.cs` — `Cli_CompoundLeftoverDisplay_PrintsExpected_Exit0` (5 cases) + `Cli_QuickStartObservable_DoesNotRegressToOldCompoundString` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — no new error paths; pure display-string lookup |
| Naming conventions | PASS — `UnitCatalog.Base`, `NormalizeBaseUnitName`, no stuttering, XML docs present |
| Code organization | PASS — confined to `Calc.Core/Units`; zero I/O; dependency flow unaffected |
| Test quality | PASS — table-driven `[Theory]` tests, golden `#=>` lock, CLI integration test |

**Branch A: Review PASS trusted** (`management/reviews/P2-013-review.md`, verdict PASS, no findings). Spot-checked:
1. `UnitArithmetic.cs:158-160` — confirmed the `??` chain wires `NormalizeDisplayName` → `NormalizeBaseUnitName` → `compoundName` exactly as reviewed; no bare exceptions introduced, this is a total function over `UnitDimension` (a struct), no new error path.
2. `UnitRegistry.NormalizeBaseUnitName` (`UnitRegistry.cs:192`) — confirmed public, has full XML doc comment describing behavior, params, and return.
3. `CombineMultiplicative_WithRegistry_KmAccelTimesTimeSquared_KeepsCompound` — confirmed it actually exercises the scale guard (km-scaled leftover), not just a smoke check — matches its stated intent.

No issues found; spot-check clean.

## Commits

| Hash | Message |
|------|---------|
| `8cff3c1` | docs(plan): add implementation plan for P2-013 |
| `c4b05a2` | chore(task): mark P2-013 as planned |
| `cedb551` | chore(task): mark P2-013 as in_progress |
| `247b9cf` | test(units): add failing tests for UnitCatalog.Base |
| `8e2fac8` | feat(units): add UnitCatalog.Base for SI base-unit lookup |
| `b798b20` | test(units): add failing tests for NormalizeBaseUnitName |
| `267c695` | feat(units): add UnitRegistry.NormalizeBaseUnitName |
| `1cee50a` | test(units): add failing tests for CombineMultiplicative base-unit normalization |
| `e96a3c2` | feat(units): normalize compound display to base unit in CombineMultiplicative |
| `96e2612` | test(golden): lock base-unit display normalization examples |
| `58f7b1e` | test(cli): add integration coverage for base-unit display normalization |
| `10b8386` | docs(changelog): record P2-013 base-unit display fix |
| `d72b0fc` | chore(task): mark P2-013 as review |
| `5b80bcc` | docs(review): add passing review for P2-013 |

TDD pattern confirmed: test-first commits precede each feat commit (`247b9cf`→`8e2fac8`, `b798b20`→`267c695`, `1cee50a`→`e96a3c2`). All commits reference `Refs: P2-013` and follow conventional commit format.

## Files Changed

| File | Action | Lines +/- |
|------|--------|-----------|
| `src/Calc.Core/Units/UnitCatalog.cs` | modified | +36 |
| `src/Calc.Core/Units/UnitRegistry.cs` | modified | +28 |
| `src/Calc.Core/Units/UnitArithmetic.cs` | modified | +18/-... (net +18) |
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | modified | +28 |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modified | +50 |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | modified | +47 |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | +29 |
| `docs/golden/examples.md` | modified | +15 |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated | +256/-134 (renumbered) |
| `CHANGELOG.md` | modified | +1 |
| `management/tasks/P2-013.yaml` | modified | +4/-4 (status transitions) |
| `management/backlog.yaml` | modified | +4/-4 (status transitions) |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
