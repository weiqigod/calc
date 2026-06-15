# Code Review: P1-001

**Task:** Solution scaffold + additive/multiplicative arithmetic via `calc -e`
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-001-scaffold-arithmetic

> Re-review after Cycle-4 `/improve` (`.0`-retention at all magnitudes; `BindingPower`
> made `internal`; characterization tests added for interim fixed-point formatter).
> All three prior findings are confirmed fixed. This is a fresh, full static audit
> of the current state of the branch.

## Verdict: FAIL

## Pre-audit Gate

`./scripts/ci-local.sh` — **PASS**. Tasks valid (27), backlog reconciled, golden
corpus fresh (11 examples), build clean (0 warnings under `-warnaserror`), **94
tests pass** (69 Core + 11 Golden + 14 Integration), line coverage **92.8%**
(min 80%), `dotnet format --verify-no-changes` clean, smoke PASS.

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Correctness / Naming | `tests/Calc.Integration.Tests/CliTests.cs` | 130 | Null-forgiving operator `!` used without a justification comment: `Path.GetDirectoryName(baseDir)!`. `Path.GetDirectoryName` returns `null` when given a root path. While `AppContext.BaseDirectory` is never a root in practice, CLAUDE.md requires "do not silence with `!` (null-forgiving) without a one-line justification." The `!` is silent. | Add a one-line comment explaining why null is impossible here, e.g. `// BaseDirectory is always a deep test-output path, never a root — GetDirectoryName returns non-null`. |

## Confirmed Fixed (Cycle-4)

| Prior Finding | Severity | Status |
|---------------|----------|--------|
| `.0`-retention for whole-number division results with ≥ 12 integer digits was broken — `FormatFloat` now unconditionally re-adds `.0` when no `.` survives, covering both F0 and post-trim paths. `IsFloat` flag added to `ScalarValue` to distinguish division floats from oversized integer literals. Golden row `100000000000 / 1 #=> 100000000000.0` added. | Medium | FIXED |
| No auto→scientific notation for reachable extreme magnitudes; plan's "unreachable" claim was false. Characterization tests lock interim fixed-point rendering with comments pointing to spec §1097. | Low | FIXED (documented deferral) |
| `BindingPower` was `public` but is only referenced within `Calc.Core`. | Low | FIXED (`internal static class BindingPower`) |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user failures are `CalcError` with the right `ErrorKind` (`Parse`, `DivisionByZero`) and anchored spans. Div-by-zero at `col 3` with hint. Exit codes spec-correct (parse → 2, runtime → 3). Programmer-bug guards use `InvalidOperationException`. CLI safety net catches all unhandled exceptions without dumping a stack trace. No swallowed exceptions. |
| Input Validation | PASS | Empty/whitespace → exit 0, no output. Unknown option → stderr, exit 2. Oversized literal (> 29 digits) → clean `CalcError(Parse)`. Lexer error anchored at the correct column. |
| Naming | PASS | .NET conventions throughout. `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. No stuttering. XML doc comments on all public types and members. |
| Code Organization | PASS | `Calc.Core` has zero I/O/console/FS dependencies. One-way dependency flow `Cli → Repl → IO → Core` enforced. Immutable records with `init`-only props. Exhaustive `switch` over value DU. `BindingPower` is now `internal`. |
| Correctness | PASS | Precedence, left-associativity, grouping, `/`-always-scalar, integer/decimal promotion, checked-overflow fallback, `.0` retention for division floats at all magnitudes (including 12+ digit whole numbers) are all correct and verified at runtime. |
| Test Quality | PASS | Happy path, every parse sad path, division-by-zero (3 cases), error column + hint assertions, oversized literals, empty/whitespace, integer overflow → scalar, integration tests with real binary and explicit exit codes, exact `ErrorKind` and column assertions, `[Theory]` tables, 11 golden rows, FsCheck identity properties, characterization tests for interim formatter. One Low test-code finding (#1). |

## Test Coverage
- Coverage: **92.8%** (line; min 80%)
- Missing: the top-level `catch (Exception)` safety net in `Program.cs` is intentionally defensive and not externally triggerable via modeled failures (acceptable).

## Spec / Behavior Compliance

Every behavior in the task YAML has a passing test:
- Build succeeds with 0 warnings: CI PASS
- `2 + 3` → `5` exit 0: `Cli_EvalExpression_PrintsResultExit0`, integration
- `2 + 3 * 4` → `14`: test + golden
- `(2 + 3) * 4` → `20`: test + golden
- `10 - 2 - 3` → `5`: test + golden
- `20 / 5 / 2` → `2.0`, `5 / 2` → `2.5`: test + golden
- Empty `-e` → nothing, exit 0: `Cli_EmptyExpression_PrintsNothingExit0`
- `2 +` → `Error[parse]` to stderr, exit 2: `Cli_ParseError_WritesStderrExit2`

## Summary

The arithmetic core is well-built after four improvement cycles. All three prior
findings have been correctly resolved: the `.0`-retention now holds at every
magnitude (including 12+ digit whole-number division results), `BindingPower` is
`internal`, and the interim formatter limitation is consciously documented. The
only remaining finding is a single Low: a null-forgiving operator in a test helper
method lacks the one-line justification comment required by project standards. This
is a trivial one-line fix.

→ Run `/improve P1-001` to fix the one Low finding, then `/review P1-001` again.
