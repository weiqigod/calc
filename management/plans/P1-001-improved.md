# Improvement Report: P1-001

**Task:** Solution scaffold + additive/multiplicative arithmetic via `calc -e`
**Date:** 2026-06-15
**Review:** management/reviews/P1-001-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | `5 / 0` (and any zero divisor) threw a bare `System.DivideByZeroException` out of `Calc.Core`, escaping `Interpreter.Run` and leaking a .NET-internal message (`Error[runtime]`, exit 3) instead of the modeled error. | `Evaluator.EvaluateBinary` now detects a zero divisor (`ToDecimal(right) == 0m`) and throws `CalcError(ErrorKind.DivisionByZero, node.Span, "division by zero")`. CLI already maps non-`Parse` kinds to exit 3 → renders `Error[division-by-zero]`. | ✓ tests pass (evaluator, interpreter-boundary, real-binary CLI) |
| 2 | Medium | An integer literal beyond `long.MaxValue` made `long.Parse` throw a bare `System.OverflowException` (leaked as `Error[runtime]`, exit 3) — yet a *computed* number of the same magnitude already promotes to a decimal scalar (exit 0), an inconsistency. | `Lexer` tries `long.TryParse`; on overflow falls back to `decimal.TryParse` and carries a boxed `decimal` (a non-integer-typed literal → `ScalarValue`, matching arithmetic promotion). A literal beyond `decimal` range raises a clean `CalcError(Parse)`. `Parser.ParsePrefix` accepts the decimal-backed `Integer` token; `Token` XML doc updated. | ✓ tests pass (lexer, evaluator, interpreter round-trip, real-binary CLI, >decimal rejection) |
| 3 | Low | No FsCheck property tests existed despite `FsCheck.Xunit` being a sanctioned dependency and CLAUDE.md naming arithmetic identities as a property-test target. | Added `FsCheck.Xunit` 2.16.6 (the v2 line, matching `xunit` 2.9.3) to `Calc.Core.Tests` and `ArithmeticIdentityTests.cs`: additive/multiplicative commutativity and additive associativity, evaluated over the AST so negative operands are exercised. Establishes the property-test pattern. | ✓ 3 property tests pass (100 cases each) |

## Out of Scope (Deferred)

No review findings deferred. All three findings resolved.

**One pre-existing issue surfaced and fixed (user-approved, outside the review):**

| Severity | Issue | Resolution |
|----------|-------|------------|
| — | `scripts/ci-local.sh` coverage step did `find ./TestResults ... \| head -1`, picking one arbitrary cobertura file. `TestResults` is gitignored and never cleaned, so reports accumulate across runs; the integration suite (binary run out-of-process → 0% in-process) or a stale file could be picked, flakily reporting `0.0%`. P1-001 is the first task with multiple test projects, which surfaced the latent single-file assumption. CI (`ci.yml`) does not check coverage, so this only affects the local gate / `/verify`. | Fixed (user-approved). Clear `TestResults` before collecting and report the highest root line-rate across the per-project reports; `grep -m1` keeps it `pipefail`-safe. Now reports a stable 93.2%. Commit `9facf3c`. |

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` (`-warnaserror`) | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (79 tests: 57 Core + 9 Golden + 13 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (`Calc.Core`, line) | 93.2% (234/251; min 80%) |
| `./scripts/ci-local.sh` (authoritative) | PASS (incl. golden-fresh, tasks valid, backlog reconciled, smoke) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `d8e557d` | fix(eval): raise CalcError for division by zero | #1 |
| `1ce8ac8` | fix(lexer): promote oversized integer literal to a decimal scalar | #2 |
| `5c39cac` | test(core): add FsCheck property tests for arithmetic identities | #3 |
| `9facf3c` | chore(ci): make ci-local coverage step deterministic | (pre-existing gate flakiness surfaced by this work) |

## Summary
3/3 review findings resolved. 0 deferred. One pre-existing local-gate flakiness
(coverage report selection) surfaced by this task's multi-project layout was
fixed with user approval. Coverage rose from 92.5% to a now-deterministic 93.2%;
the full authoritative gate passes.
