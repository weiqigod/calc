# Improvement Report: P5-003

**Task:** Help system: function signatures in --help, :help, and :info
**Date:** 2026-06-19
**Review:** management/reviews/P5-003-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `RenderSignature` used `Info[name]` directly, throwing `KeyNotFoundException` for unknown names instead of `InvalidOperationException` with a useful message, diverging from the `Apply()` programmer-error convention. | Added `TryGetValue` guard in `RenderSignature`: throws `InvalidOperationException($"'{name}' is not a built-in (caller must check IsBuiltin first)")`, mirroring `Apply()`. Added `RenderSignature_UnknownName_ThrowsInvalidOperation` `[Theory]` test covering two unknown names. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (3297 total: 2135 Core + 517 Integration + 383 Golden + 111 Repl + 151 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.3% (Calc.Core) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 5d0ce8c | fix(builtins): guard RenderSignature against unknown names | #1 |

## Summary
1/1 findings resolved. 0 deferred.
