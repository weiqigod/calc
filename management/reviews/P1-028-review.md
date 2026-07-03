# Code Review: P1-028

**Task:** Bound arity: stop bare-identifier arguments from swallowing the outer call's remaining arguments
**Reviewer:** AI
**Date:** 2026-07-03
**Branch:** feature/P1-028-bound-arity-argument-parsing

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Documentation / Quality Gate | `CHANGELOG.md` | — | No `[Unreleased]` entry was added for this fix. This is a user-facing behavior change (previously-broken spec examples `map addTax prices`, `dot v1 v2`, `cross v1 v2`, and any multi-arg call `f a b` with a bare-identifier non-final argument now work correctly instead of raising a spurious `Error[arity]`/`Error[type]`), and CLAUDE.md's "Quality Gates" section explicitly requires "CHANGELOG.md updated" before task completion. Project precedent (`management/reviews/P4-011-review.md`, finding #1) treats a missing CHANGELOG entry as a High-severity review finding for exactly this kind of user-visible fix. | Add an `### Fixed` bullet under `## [Unreleased]` in `CHANGELOG.md` describing the bug (bare-identifier non-final arguments were swallowed by a nested greedy application chain), the fix (`ParseApplication`'s argument parse now bounds each argument to a single `ParsePrefix()` atom via a new `ParseArgument()` seam instead of re-entering the greedy `ParseExpr(BindingPower.Application)`/`ParseApplication` loop), and the user-visible consequence (unparenthesized nested application `f g x` now means `f(g, x)`, not `f(g(x))` — nesting requires explicit parens `f (g x)`). |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No new error paths introduced; the change is purely structural (parser AST shape). Existing eval-time `CalcError`/`ErrorKind.Arity`/`ErrorKind.Type` machinery is untouched and verified still correct by manual spot-check (`f a` with one bare-identifier arg still raises `Error[arity]`). |
| Input Validation | PASS | No new public API surface. `ParseArgument()` is a private one-line seam (`=> ParsePrefix()`) with no new inputs to validate. |
| Naming | PASS | `ParseArgument` follows the existing `Parse*` naming family (`ParseApplication`, `ParsePrefix`, `ParseExpr`), no stuttering, private member so no `///` doc required — matches the file's existing convention of `//` block comments on private parser methods. |
| Code Organization | PASS | Single-call-site swap in `Calc.Core/Parsing/Parser.cs`; no module-boundary or dependency-flow changes; no I/O introduced into `Calc.Core`. |
| Correctness | PASS | Root-cause analysis is verified correct against source (confirmed `ParseExpr(minBp)` always calls the unbounded `ParseApplication()` regardless of `minBp`, so the old `ParseExpr(BindingPower.Application)` call was not "equivalent to `ParsePrefix()`" as the removed comment claimed). Fix matches the class-level doc comment's already-documented intended contract. Manually verified all 4 task observable commands via the real binary; all match expected output. Spec cross-check: `map addTax prices` is the exact form documented in `calc-unified-spec.md:1907`, confirming this restores documented behavior rather than introducing new semantics; spec explicitly excludes currying/partial application (line 39), consistent with the "argument = atom" design chosen over an arity-tracking parser. |
| Test Quality | PASS | All 6 task behaviors have a directly corresponding unit test (`EvaluatorTests.cs`), a golden `#=>` example (`docs/golden/examples.md` + regenerated `golden-examples.tsv`), and/or an integration test against the real binary (`CliTests.cs`). AST-shape tests in `ParserTests.cs` lock the exact new grammar including the "nested application requires parens" boundary. A latent gap in the plan's grep-based regression audit (an interpolated `transpose transpose {literal}` property test) was caught during execution by running the full suite and fixed correctly with a documented, isolated commit — good practice, not a defect. |

## Test Coverage
- Coverage: 94.4% (project-wide, `ci-local.sh`), well above the 80% minimum.
- Missing coverage: none identified in changed files. `ParseArgument()` is exercised by every existing and new application-parsing test (it is now the sole argument-parse path).

## Summary
The implementation is minimal, precisely targeted, and matches the approved plan exactly — a single call-site swap (`ParseExpr(BindingPower.Application)` → `ParseArgument()`, itself `ParsePrefix()`) plus a corrected doc comment, with no `CanStartArgument` changes, keeping this fix orthogonal to the separate P1-032 bug as planned. All 6 task behaviors are covered at the parser, evaluator, golden, and CLI-integration layers; the full existing regression suite (2253 core + 605 integration + 430 golden + 187 IO + 176 REPL tests) passes with zero build warnings and `dotnet format` clean. The one gap is process, not code: the CHANGELOG was not updated for this user-facing fix, which prior reviews in this project (P4-011) treat as a High-severity finding — that must be added before this task can pass.
