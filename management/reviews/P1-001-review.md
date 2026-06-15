# Code Review: P1-001

**Task:** Solution scaffold + additive/multiplicative arithmetic via `calc -e`
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-001-scaffold-arithmetic

> Re-review after Cycle-3 `/improve` (division-by-zero anchored at the operator
> with hint; dead `Div` arm removed). Both prior findings are confirmed fixed and
> the div-by-zero column is now spec-correct (`at col 3` + hint), verified against
> the real binary. This is a fresh, full static audit. It surfaces a new
> spec-compliance defect in the value formatter at extreme magnitudes (a *direct
> continuation of the same `7/1 → 7.0` rule* Cycle-2 enforced, left incomplete),
> plus a minor public-surface deviation.

## Verdict: FAIL

## Pre-audit Gate

`./scripts/ci-local.sh` — **PASS**. Tasks valid (27), backlog reconciled, golden
corpus fresh (10 examples), build clean (0 warnings under `-warnaserror`), **86
tests pass** (62 Core + 10 Golden + 14 Integration), line coverage **94.3%**
(min 80%), `dotnet format --verify-no-changes` clean, smoke PASS. The static
audit below is therefore meaningful.

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness / Spec Compliance | `src/Calc.Core/Evaluation/ValueFormatter.cs` | 43-50 | The `.0`-retention that Cycle-2 added (so a division float stays visually distinct from an integer — `7 / 1 → 7.0`, spec `calc-unified-spec.md:1542-1543`) is **incomplete**. The `.0` is only re-appended inside `if (text.Contains('.'))`, but for a whole-number scalar with ≥ 12 integer digits `places` computes to 0, so `F0` yields a string with **no** decimal point and the `.0` is never added. Result: `calc -e "100000000000 / 1"` prints `100000000000`, `999999999999 / 1` prints `999999999999`, `1000000000000 / 1` prints `1000000000000` — all **division results (floats)** that the spec requires to keep their decimal point. The formatter's own XML doc (lines 8-12) promises it "always keep[s] a decimal point … so a float stays visually distinct from an integer," and the code violates that contract for this magnitude. Confirmed at runtime: `1000000000 / 1 → 1000000000.0` (correct) but `100000000000 / 1 → 100000000000` (wrong) — the boundary is exactly 12 integer digits. Root cause is twofold: the gating logic above, **and** the value model conflates a division float with an oversized integer literal — both are `ScalarValue(decimal)`, so the formatter cannot tell `100000000000 / 1` (wants `.0`) from the integer literal `99999999999999999999999999` (the integration test at `CliTests.cs:56` asserts it prints bare). No test exercises a division result with magnitude ≥ precision, so the gap is uncaught. | Make whole-number **division/float** scalars retain `.0` at every magnitude (append `.0` when the rendered text has no `.`), while keeping oversized *integer* literals bare. Since `ScalarValue` alone can't distinguish the two provenances, either give the formatter/value the needed signal (e.g. a float flag, or keep oversized literals integer-typed) or, if a BigInteger path is genuinely later scope, narrow the contract and say so. Lock the corrected behaviour with a test/golden row, e.g. `100000000000 / 1 #=> 100000000000.0`. |
| 2 | Low | Correctness / Spec Compliance | `src/Calc.Core/Evaluation/ValueFormatter.cs` | 32-53 | `FormatScalar` has no auto→scientific switch, so reachable extreme magnitudes diverge from the spec's `auto` notation (`calc-unified-spec.md:1097`: switch to scientific when magnitude `> 10^precision` or `< 10^-4`). `calc -e "1 / 10000000"` prints `0.0000001` where `auto` specifies `1e-7`; very large results print in full fixed instead of scientific. The plan (`P1-001-plan.md:357`) asserts "Scientific-notation branch is unreachable for all P1-001 inputs" — that premise is **false**: `1 / 10000000` and `1000000000000 / 1` are plain P1-001 syntax that reach exactly those regimes. | Notation modes are reasonably a later (number-formatting) slice — but make the deferral *conscious*, not silent: either implement the `auto` switch, or document the limitation and add a characterization test so a future reader knows `0.0000001` is a known interim rendering, not the intended `1e-7`. At minimum, correct the plan's "unreachable" claim. |
| 3 | Low | Code Organization | `src/Calc.Core/Parsing/BindingPower.cs` | 14 | `BindingPower` is `public`, but it is referenced only inside `Calc.Core` (`Parser.PeekInfix`, `Parser.cs:89-92`) — no test and no other project uses it, and there is no `InternalsVisibleTo`. This breaches the standard "Public surface is minimal — `internal` unless other projects need it" (CLAUDE.md, Code Organization). The other public Core types are all justified by direct test/CLI references; `BindingPower` is the lone exception. | Mark `BindingPower` `internal`. (Lexer/Parser/Evaluator/ValueFormatter/ErrorFormatter stay public because tests/CLI construct them directly.) |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | User failures are modeled `CalcError`s with the correct `ErrorKind` (`Parse`, `DivisionByZero`) and exit codes (parse → 2, div-by-zero → 3, matching spec §3 / line 119). Div-by-zero is now anchored at the operator (`col 3`) with the spec hint — Cycle-3 fix confirmed. Programmer-bug guards correctly use `InvalidOperationException` (Evaluator, ValueFormatter, Parser). The CLI safety net never dumps a stack trace. No swallowed exceptions. |
| Input Validation | PASS | Empty/whitespace `-e` → exit 0, no output; `-e` with no argument → empty input; parse spans anchored to the correct column (`@` at col 3, EOF at col 4); oversized literal → clean `CalcError(Parse)` past 29 digits; unknown option → stderr, exit 2. |
| Naming | PASS | .NET conventions throughout; gerund namespaces (`Lexing`/`Parsing`) dodge the type/namespace collision; no stuttering (`RunResult`, not `InterpreterRunResult`); XML docs on every public type/member. |
| Code Organization | FAIL | `Calc.Core` carries zero I/O/console/FS deps; one-way flow `Cli → Repl → IO → Core` enforced by project references; immutable records / `init`-only props; exhaustive `switch` over the value DU with programmer-bug throws; single `Interpreter` facade shared by CLI and golden seam; sanctioned deps only. Lone defect: `BindingPower` is needlessly `public` (Finding 3). |
| Correctness | FAIL | Precedence, left-associativity (`10-2-3 → 5`, `20/5/2` tree = `((20/5)/2)`), grouping, `/`-always-scalar, integer/decimal promotion, checked-overflow fallback, and `.0` retention for normal magnitudes (`7/1 → 7.0`, `20/5/2 → 2.0`) are correct and runtime-verified. Defects: the `.0` rule is dropped for ≥12-digit whole-number division results (Finding 1), and `auto`→scientific notation is unimplemented for reachable extreme magnitudes (Finding 2). |
| Test Quality | PASS (with gap) | Strong: happy path, every parse sad path, division-by-zero (3 cases incl. `5 / (3 - 3)`) now asserting the spec **column + hint**, oversized/over-decimal literals, empty/whitespace, integer overflow → scalar, the real binary via integration tests with explicit exit codes; specific assertions (exact `ErrorKind`, exact column); `[Theory]` tables; 10 golden rows incl. `7 / 1 → 7.0`; FsCheck identity properties. Gap: no formatter/golden case covers a scalar with magnitude ≥ precision, so Finding 1 is uncaught (the `Format_Scalar_KeepsFloatPoint` theory only spans single-digit magnitudes). |

## Test Coverage
- Coverage: **94.3%** (line; min 80%).
- Missing coverage / cases: division results with magnitude ≥ precision (Finding 1) and the sub-`10^-4` / scientific regime (Finding 2) are entirely untested; the top-level `catch (Exception)` safety net in `Program.cs` is intentionally defensive and not externally triggerable now that all modeled failures are `CalcError` (acceptable).

## Spec / Behavior Compliance
Every behavior in the task YAML has a passing test, and the Cycle-3 findings stay
resolved. The new divergence is a continuation of the Cycle-2 `7/1 → 7.0` rule:
that rule was enforced for normal magnitudes but silently fails for whole-number
division results of 12+ digits (`100000000000 / 1 → 100000000000`, not
`100000000000.0`) because the `.0` re-add is gated on the presence of a decimal
point that `F0` never produces — and because `ScalarValue` cannot distinguish a
division float from an oversized integer literal. Held to the spec for the same
reason the prior whole-number-float and div-by-zero divergences were: it ships
user-visible output.

## Summary
The arithmetic core remains genuinely well-built — precedence, associativity,
promotion, overflow fallback, and the now-correct div-by-zero column/hint are all
verified against the real binary, and all prior findings stay fixed. The review
fails on one Medium spec-compliance defect (whole-number division results ≥ 12
digits drop the spec-mandated `.0`, an incomplete continuation of the Cycle-2
float-display rule, rooted in the `ScalarValue`/oversized-literal conflation), one
Low spec divergence (no `auto`→scientific notation for reachable extreme
magnitudes; the plan's "unreachable" premise is wrong), and one Low
public-surface deviation (`BindingPower` should be `internal`). All are localized
to the formatter and the precedence table.

→ Run `/improve P1-001` to fix findings, then `/review P1-001` again.
