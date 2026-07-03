# Code Review: P1-028

**Task:** Bound arity: stop bare-identifier arguments from swallowing the outer call's remaining arguments
**Reviewer:** AI
**Date:** 2026-07-03
**Branch:** feature/P1-028-bound-arity-argument-parsing

## Verdict: PASS

## Findings

None.

The single High-severity finding from the iteration-1 review (missing `CHANGELOG.md` entry) was resolved in commit `ad3bdbf` — verified present, correctly placed under `## [Unreleased]` / `### Fixed`, and matching project convention (bug, root cause, fix, and user-visible consequence, in the same style as neighboring entries). No new issues were found on this pass.

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No new error paths introduced; change is purely structural (parser AST shape). Existing eval-time `CalcError`/`ErrorKind.Arity`/`ErrorKind.Type` machinery is untouched; spot-checked `f a` (one bare-identifier arg) still raises `Error[arity]` as expected. |
| Input Validation | PASS | No new public API surface. `ParseArgument()` is a private one-line seam (`=> ParsePrefix()`); nothing new to validate. |
| Naming | PASS | `ParseArgument` follows the file's existing private `Parse*` family (`ParseApplication`, `ParsePrefix`, `ParseIf`, `ParseVectorLiteral`, ...); no stuttering; private member, consistent with the file's convention of `//` block comments (not `///`) on private parser methods — confirmed by scanning all sibling `private Expr Parse*` declarations. |
| Code Organization | PASS | Single-call-site swap plus one new private method, all within `Calc.Core/Parsing/Parser.cs`; no module-boundary or dependency-flow changes; `BindingPower.Application` remains a live, referenced constant (still used at the separately-scoped `withUnit` call site, line 204) — no dead code introduced. |
| Correctness | PASS | Re-traced the fix against the surrounding parser code (`ParseExpr`, `ParsePrefix`, `CanStartArgument`) independent of the plan's own trace: confirmed `ParseArgument()`'s `ParsePrefix()` call cannot re-enter `ParseApplication`'s greedy loop, confirmed `LParen`'s prefix arm parses a fully self-bounded `ParseExpr(0)` sub-expression so parenthesized nesting is unaffected, and confirmed the two explicitly-deferred call sites (`ParsePrefix`'s unary-minus operand and `ParseWithUnit`'s value argument) are untouched and out of this task's stated scope. All 6 task behaviors independently re-verified against the real built binary (`dotnet run ... -e "..."`), all producing the exact expected output. |
| Test Quality | PASS | All 6 task behaviors plus 3 edge cases (three-arg chains, parenthesized nesting, mixed literal/identifier args) covered at parser (AST-shape), evaluator, golden `#=>`, and CLI-integration layers. Ran the specific new/changed tests directly (14/14 pass) in addition to the full suite. Golden corpus confirmed fresh via `gen-golden.py --check`. |

## Test Coverage
- Coverage: 94.4% (project-wide, `ci-local.sh`), well above the 80% minimum.
- Missing coverage: none identified in changed files.

## Pre-audit Gate
`./scripts/ci-local.sh` — PASS (task validation, backlog reconciliation, golden freshness, build with 0 warnings, full test suite — 2253 Core + 605 Integration + 430 Golden + 187 IO + 176 Repl, all passing — coverage 94.4%, `dotnet format --verify-no-changes` clean, smoke suite PASS).

## Summary
The single finding from the prior review iteration (missing CHANGELOG entry) is fully resolved with a well-written, correctly-placed entry. Independent re-verification of the parser fix, the six task behaviors against the real binary, and the full test/golden/format/smoke gate all confirm the implementation is correct, minimal, and precisely scoped. No new findings. This task is ready for `/verify`.
