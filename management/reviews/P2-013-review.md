# Code Review: P2-013

**Task:** Normalize compound unit display to a base unit when no derived-unit name matches
**Reviewer:** AI
**Date:** 2026-07-04
**Branch:** feature/P2-013-normalize-base-unit-display

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No new error paths introduced; this is a pure display-string lookup. Existing `CalcError` paths (unit mismatch etc.) untouched. |
| Input Validation | PASS | `NormalizeBaseUnitName` is a total function over `UnitDimension` (a struct) — no null/empty-string surface. Linear scan safely returns `null` when nothing matches (e.g. Amount/Luminosity dimensions, which have no catalog entry). |
| Naming | PASS | `UnitCatalog.Base`, `UnitRegistry.NormalizeBaseUnitName`, `IsBaseUnit` — PascalCase, no stuttering, consistent with sibling `Derived`/`NormalizeDisplayName`. XML doc comments present on all new public members; private `IsBaseUnit` follows the file's existing convention of plain comments for private helpers. |
| Code Organization | PASS | Change confined entirely to `Calc.Core/Units` (`UnitCatalog.cs`, `UnitRegistry.cs`, `UnitArithmetic.cs`) — zero I/O, no new dependencies, no usings added/removed. `Evaluator.cs` needed no changes since all 4 call sites already thread `_units` through (verified directly). New lookup deliberately kept separate from `NormalizeDisplayName` to avoid leaking into the two other (user-authored-spelling) call sites — a real design risk that was correctly identified and avoided. |
| Correctness | PASS | Verified end-to-end against the real binary: `h (2 s)` → `19.6133 m` (was `19.6133 m/s^2*s^2`); `(g * 2.5 s) => km/h` → `88.25985 km/h` (unaffected); `5 N * 2 m` → `10 J` (derived-unit match still wins, no regression); `10 m * 5 s` → `50 m*s` (genuinely-compound, unaffected); `6 m^2 / 2 m` → `3.0 m` (side-effect improvement). Confirmed the scale/offset guard is load-bearing: `let a = 2 km/s^2; a * 3 s^2` correctly stays `6 km/s^2*s^2` (a broader "any single-exponent-1" rule would have silently misreported this as `6 m`). `UnitDimension.Combine`/`Pow` always zero `Offset`, and `IsBaseUnit` rejects nonzero offset/non-unit scale, so no offset-unit (degC) or scaled-unit (km) leftover can be mislabeled. |
| Test Quality | PASS | TDD commit sequence is clean (test-first commit before each feat commit, verified via `git log`). New tests are table-driven (`[Theory]`) where there are multiple similar cases (`NormalizeBaseUnitName_SingleBaseDimensionScale1_ReturnsSymbol`, CLI `Cli_CompoundLeftoverDisplay_PrintsExpected_Exit0`). Edge cases covered: higher powers (m^2), compound leftovers, non-base scale, nonzero offset, derived-unit-shape exclusion, K/deltaC same-vector tie-break. A golden `#=>` example locks the spec's own Quick Start case, and a CLI integration test exercises the real binary plus a explicit `DoesNotContain` regression guard against the old buggy spelling. |

## Test Coverage
- Project-wide line coverage: 94.6% (min 80%) — reported by `./scripts/ci-local.sh`.
- All new production code paths (`UnitCatalog.Base`, `IsBaseUnit`, `NormalizeBaseUnitName`, the extended `??` chain in `CombineMultiplicative`) are exercised by both unit tests and the golden/integration tests.
- Missing coverage: none identified for this task's scope.

## Spec / Behavior Compliance

All 4 behaviors from `management/tasks/P2-013.yaml` verified against the real binary and covered by tests:

1. `let g = 9.80665 m/s^2; let h t = 0.5*g*t^2; h (2 s)` → `19.6133 m` — golden test (`docs/golden/examples.md` / `golden-examples.tsv`), CLI integration test, unit test (`CombineMultiplicative_WithRegistry_AccelTimesTimeSquared_NamesMetre`).
2. `(g * 2.5 s) => km/h` → `88.25985 km/h` — golden test, CLI integration test.
3. `5 N * 2 m` → `10 J` (derived-unit regression guard) — golden test, CLI integration test, pre-existing unit test (`CombineMultiplicative_WithRegistry_KgMOverS2_NamesNewton`).
4. Genuinely-compound fallback unaffected — `10 m * 5 s` → `50 m*s` (golden test, pre-existing), plus a new explicit km-scale regression unit test guarding against over-broad relabeling.

## Summary
This is a narrowly-scoped, well-reasoned display-string fix. The root cause was correctly diagnosed (string-only bug, magnitude always correct), the fix is isolated to `Calc.Core/Units` with a new `Base` catalog lookup kept deliberately separate from `NormalizeDisplayName` to avoid relabeling user-authored unit spellings elsewhere, and the scale/offset guard is verified against a concrete counter-example (`km`-scaled leftover) that would otherwise have silently misreported magnitude. Test coverage is thorough — unit, golden, and CLI integration tests all lock the fix and its regression boundaries. `./scripts/ci-local.sh` passes clean (build, 3744 tests, 94.6% coverage, format, smoke).
