# Implementation Plan: P3-024

Route vector results from `map` through shared-unit normalization. Reuse the literal-vector
normalizer for dimensionless, compatible, mixed, and invalid cases, with one map-specific
fast path that safely collapses identical offset units such as `degC` without conversion.
Lock text and JSON shapes plus the existing dimensionless behavior.
