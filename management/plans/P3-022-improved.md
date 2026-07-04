# Improvement Report: P3-022

**Task:** Preserve container unit through elementwise `.+ .- .* ./` operators
**Date:** 2026-07-04
**Review:** management/reviews/P3-022-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `CombineVectorElementwise`'s multiplicative full-dimension-cancellation fix-up (`src/Calc.Core/Evaluation/Evaluator.cs:2254-2257`) is genuinely new logic — no non-dotted equivalent exists, since `EvaluateVectorBinary` rejects `*`/`/` between two vectors outright. It shipped with zero automated coverage (confirmed by grep across all test files and 0 hits on those lines in the coverage report), a direct gap against the mandatory TDD rule despite the logic being manually verified correct. | Added two `[InlineData]` cases to `Evaluate_UnitDottedElementwise_CarriesUnit` in `tests/Calc.Core.Tests/EvaluatorTests.cs`: `[1000 m, 2000 m] ./ [1 km, 1 km]` → `[1, 2]` (full dimension cancellation exercising the magnitude fix-up), and `[NaN km, 2 km] ./ [1 m, 1 m]` → `[NaN, 2000]` (same fix-up path combined with the NaN-skip guard). No production code changes were needed — the review confirmed the logic itself was already correct. | Both cases pass in isolation (8/8 in the parent theory); full suite green (3769/3769) |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (3769/3769 — 447 Golden + 176 Repl + 2335 Core + 187 IO + 624 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.5%+ (min 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 261ed8c | test(eval): cover full-dimension-cancellation fix-up in dotted elementwise ops | #1 |

## Summary
1/1 findings resolved. 0 deferred.
