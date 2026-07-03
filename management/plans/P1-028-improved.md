# Improvement Report: P1-028

**Task:** Bound arity: stop bare-identifier arguments from swallowing the outer call's remaining arguments
**Date:** 2026-07-03
**Review:** management/reviews/P1-028-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | No `[Unreleased]` `CHANGELOG.md` entry for this user-facing behavior fix (bare-identifier non-final arguments in multi-arg juxtaposed calls were previously swallowed by a nested greedy application chain, causing spurious `Error[arity]`/`Error[type]` on spec examples like `map addTax prices`, `dot v1 v2`, `cross v1 v2`). Project precedent (`management/reviews/P4-011-review.md`, finding #1) treats this as High severity. | Added a `### Fixed` bullet under `## [Unreleased]` in `CHANGELOG.md` describing the bug, the root cause (`ParseApplication`'s argument parse re-entering its own greedy loop via `ParseExpr(BindingPower.Application)`), the fix (a new `ParseArgument()` seam bounding each juxtaposition argument to a single `ParsePrefix()` atom), and the user-visible consequence (unparenthesized nested application `f g x` now means `f(g, x)`, not the previous unintentional `f(g(x))` — nesting requires explicit parens `f (g x)`). | dotnet build/test/format all pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (3651/3651: 2253 Calc.Core.Tests, 605 Calc.Integration.Tests, 430 Calc.Golden.Tests, 187 Calc.IO.Tests, 176 Calc.Repl.Tests) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.4% (project-wide, unchanged from review — this fix is documentation-only, no production code touched) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `ad3bdbf` | docs(changelog): add Unreleased entry for P1-028 bound-arity fix | #1 |

## Summary
1/1 findings resolved. 0 deferred.
