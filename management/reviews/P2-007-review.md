# Code Review: P2-007

**Task:** SI prefix auto-application
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P2-007-si-prefix-auto-application

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `Resolve` returns `null` on unknown; existing parser path raises `CalcError(UnknownUnit)` unchanged. No new bare exceptions. `kzorp` correctly exits 3 with `Error[unknown-unit]`. |
| Input Validation | PASS | `name.Length <= prefix.Length` guard prevents split when no base would remain. Prefix-only names (e.g. `k`) and doubly-prefixed names (e.g. `kkN`) both return null → UnknownUnit. |
| Naming | PASS | `PascalCase` types/members, `_camelCase` private fields, `SiPrefixes` static table. XML docs on all public members. Private helpers have inline comments. No stuttering. |
| Code Organization | PASS | Changes confined to `Calc.Core/Lexing/Lexer.cs` and `Calc.Core/Units/UnitRegistry.cs` — no I/O or console deps introduced. `ResolvePrefixed` is `private`, not widening the public surface. |
| Correctness | PASS | Exact-match-first ordering is the load-bearing invariant; verified: `min`, `ms`, `mm`, `mg`, `cm`, `mL`, `km`, `kg` all resolve to catalog (not prefix-split). `da` (two-char prefix) listed before `d`, so `daN` → deca-newton, not deci-`aN`. `Offset` is forced to 0 in prefix-scaled results. `decimal` factors used throughout. All five observables confirmed in the real binary: `1 kN => N` → `1000.0 N`, `5 mL => L` → `0.005 L`, `10 µs => s` → `0.00001 s`, `1 nOhm => Ohm` → `0.000000001 Ohm`, `1 min => s` → `60.0 s`. |
| Test Quality | PASS | All six task behaviors have test coverage. Unit tests: scale, dimension-preservation, exact-match-wins, unknown/unparseable-prefix (null), offset-not-introduced, conversion-factor. Integration tests: all five observables + `kzorp` unknown-prefix exit-3. Five golden cases in corpus (`kN`, `µs`, `nOhm`, `mL`, `min`). Lexer test: three `µ`-prefixed identifiers tokenize as single Identifier token. |

## Test Coverage
- Coverage: 94.4% (CI-reported, minimum 80%)
- Missing coverage: none relevant to this task

## Spec Compliance

All six behaviors from the task YAML are verified:

1. `kN` → prefix `k` (1e3) + base `N` (scale 1) → scale 1000. `1 kN => N` = `1000.0 N`. ✓
2. `5 mL` → exact catalog entry (scale 1e-6), not m+L. `5 mL => L` = `0.005 L`. ✓
3. `µs` → µ (1e-6) + s (scale 1) → scale 1e-6. `10 µs => s` = `0.00001 s`. ✓
4. `nOhm` → n (1e-9) + Ohm (scale 1) → scale 1e-9. `1 nOhm => Ohm` = `0.000000001 Ohm`. ✓
5. `min` resolves as exact catalog match (scale 60, Time=1, Length=0) — not milli-`in`. ✓
6. `kzorp` → prefix k splits, base `zorp` unknown → null → `CalcError(UnknownUnit)`, exit 3. ✓

DoD golden cases: `kN`, `mL`, `µs`, `nOhm`, `min` all present in `golden-examples.tsv`. Integration test exercises all five conversions and the unknown-prefix error path. Build: 0 warnings, 0 errors. Format: clean.

## Summary

The implementation is correct, well-structured, and complete. The two-part approach — lexer change to admit µ (U+00B5) as a legal identifier character, and `UnitRegistry.ResolvePrefixed` fallback with exact-match-first ordering — handles all the specified cases cleanly. The `da` prefix ordering (longest first) correctly prevents `daN` from being misread as deci-`aN`. All task behaviors, DoD items, and spec observables are satisfied.
