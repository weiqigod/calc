# P5-013 Implementation Plan

1. Add failing Core, golden, and real-CLI tests for the spec's characteristic binary64 result, default-engine isolation, units, matrices, overflow, and help text.
2. Add a binary64 payload to real scalar values and preserve overflow-literal source text so the alternate engine can cover the IEEE-754 range.
3. Thread an immutable `UseFloat64` setting from `--float64` through `Session` into `Evaluator`.
4. Route real scalar, vector, and matrix arithmetic through checked `double` operations in float64 mode while preserving the existing decimal path byte-for-byte.
5. Render binary64 values with round-trip precision, document the completed feature, and verify the observable plus the full quality gates.
