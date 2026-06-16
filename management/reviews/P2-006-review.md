# Code Review: P2-006

**Task:** Built-in unit catalog as a data file and compound-unit naming
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-006-unit-catalog-data-file

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `UnitCatalog.ParseEmbedded` throws `InvalidOperationException` (programmer-bug sentinel) when the embedded resource is missing — correct. `ParseRow` throws same for malformed row column count — correct (data corruption, not user input). All user-facing unit errors remain `CalcError` with `ErrorKind.UnitMismatch`. No swallowed exceptions. |
| Input Validation | PASS | `ParseRow` validates column count (≥ 12) before indexing. The guard on `c[12].Trim() == "1"` correctly handles absent 13th column. `NormalizeDisplayName` does a null-safe loop with exact vector+scale guard. No null-forgiving operators used without justification. |
| Naming | PASS | `UnitCatalog` (`internal static`), `UnitRegistry.NormalizeDisplayName` (`public`). All public members carry XML doc comments. No stuttering or redundant qualifiers. `_builtins`/`_userDefined` follow `_camelCase` private-field convention. |
| Code Organization | PASS | `UnitCatalog` uses `Assembly.GetManifestResourceStream` (in-memory, no filesystem path/`File`/`Directory` API) — the Core zero-I/O boundary is respected. `System.IO.StreamReader` over a manifest stream is the standard embedded-resource idiom and does not breach the constraint. Dependency flow unchanged. `UnitArithmetic.CombineMultiplicative` accepts an optional `UnitRegistry?` (default `null`) so existing test callers compile unchanged. |
| Correctness | PASS | All eight task observables verified against the live binary: `60 mph => km/h` → `96.56064 km/h`, `1 kWh => J` → `3600000.0 J`, `1 kg * 1 m / 1 s^2` → `1.0 N`, `100 psi => bar` → `6.89475729317 bar`, `1 gal => L` → `3.785411784 L`, `1 acre => hectare` → `0.40468564224 hectare`, `1 MB => KB` → `1024.0 KB`, `180 deg => rad` → `3.14159265359 rad`. Normalization exact-scale guard confirmed: `kg*km/s^2` (Scale 1000) does NOT normalize to `N`. `km*h` (no named unit) does NOT normalize. `kg/m^2` (BMI vector) does NOT normalize — preserves the existing `weight/height^2` golden. `decimal` used throughout; no `double` in the unit-data path. |
| Test Quality | PASS | All eight task behaviors have test coverage. `UnitCatalogTests` covers completeness (75+ unit names via `AllSpecUnitNames` theory), scale values, dimension vectors, derived-unit membership, and catalog count sanity. `UnitRegistryTests` covers catalog-seeded resolution, `ConversionFactor` for kWh→J and MB→KB, `NormalizeDisplayName` for all four SI-derived units (N, J, W, Pa) plus negative cases (no named unit, wrong scale, wrong vector). `UnitArithmeticTests` covers `CombineMultiplicative` with and without registry (Newton naming and compound-only fallback). Eight integration tests exercise the real binary for one conversion per category. Eight golden tests lock the 12-sig-fig engine output. Property tests and property-based round-trips are not required by the task scope (this is a data breadth slice); the behavior-driven theory tables cover the equivalence. |

## Test Coverage
- Coverage: 94.2% (ci-local measurement; well above 80% minimum)
- Missing coverage: none for the changed files; all new paths covered

## Summary

The implementation correctly replaces the eight hand-seeded unit entries with a 70+ entry embedded TSV catalog covering all 14 spec §6 categories. The embedded-resource approach (via `Assembly.GetManifestResourceStream`) is the appropriate pattern for keeping `Calc.Core` free of filesystem I/O. Display normalization in `UnitRegistry.NormalizeDisplayName` uses an exact vector+scale match guard, preventing over-eager relabeling of compounds like `kg*m^2` or `km*h`. All task behaviors, DoD items, and observables are verified.
