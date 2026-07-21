# P5-017 — Complete float64 semantics across the language

## Contract

Spec §3 makes the selected engine apply to real-number evaluation throughout the language,
with only the listed precision/rounding differences. A `ScalarValue.Binary64Value` is therefore
authoritative whenever the alternate engine is active; its decimal compatibility shadow must
never determine a result.

The 2026-07-16 audit reproduced four independent violations:

- `sqrt(1e308)` → `0`
- `exp(100)` → unmodelled decimal `OverflowException`
- `dot [1e200,1e200] [1,1]` → `0`
- `sum [0.1,0.2]` → decimal `0.3`

## Design

1. Thread `useFloat64` from `Evaluator` into `BuiltinFunctions.Apply`.
2. Keep one public built-in registry and its existing arity/error metadata. Dispatch only the
   numeric kernel by engine; do not duplicate the help catalog or name resolution.
3. Add engine-aware scalar helpers:
   - authoritative `double` extraction from integer/scalar values;
   - finite-result construction that retains `Binary64Value` and raises `CalcError(Overflow)`;
   - unit reattachment and strict/domain validation shared with decimal paths.
4. Convert categories in vertical increments:
   - elementary, trig, exp/log, rounding, interpolation;
   - temperature conversions and numeric collection ordering;
   - statistics and construction;
   - determinant, inverse, solve, norm, dot, and cross.
5. Integer-only combinatorics and structural collection functions remain engine-independent,
   but tests must prove they do not consume a decimal shadow.
6. Audit complex-number behavior separately before verification. If the existing decimal-pair
   representation cannot satisfy the v1 engine contract, extend it with authoritative binary64
   components rather than silently accepting a mixed engine.

## TDD sequence

### RED 1 — audited real-number failures

Add Session and real-CLI tests for large-range unary math, non-finite built-in overflow,
binary64 aggregate rounding, and large-range vector algebra. Run only those tests and capture
the failures.

### GREEN 1 — engine-aware dispatch and scalar math

Thread the engine flag and implement elementary/trig/exp/log/rounding/interpolation kernels.
Retain existing `CalcError` kinds, spans, units, angle mode, strict mode, and complex-promotion
gates.

### RED/GREEN 2 — statistics and construction

Lock sum/mean/median/variance/stdev and NaN variants with binary-rounding and outside-decimal
inputs. Implement double accumulation without changing empty/NaN/unit rules. Lock linspace.

### RED/GREEN 3 — linear algebra

Lock dot/cross/norm/det/inv/solve with values outside decimal range and rounding-sensitive
matrices. Implement double algorithms with partial pivoting and finite-result checks.

### REFACTOR and audit

Remove every float64-to-decimal-shadow path, add a source-level guard test where useful, run
the complete suite, golden freshness check, format check, and `scripts/ci-local.sh`.

## Non-regression requirements

- Default decimal output remains byte-identical.
- Existing integer tightening and visible `.0` conventions remain unchanged where specified.
- Units, angle modes, strict/complex flags, NaN propagation, cancellation, arity, domains, and
  error spans are unchanged except where the previous result was incorrect.
- No new package or paid service is required.
