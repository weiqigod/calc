# Code Review: P1-001

**Task:** Solution scaffold + additive/multiplicative arithmetic via `calc -e`
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-001-scaffold-arithmetic

> Re-review after the Cycle-2 `/improve` (whole-number float display `7/1 → 7.0`,
> unknown-option test). Those two prior findings are confirmed fixed. This is a
> fresh, full static audit; it surfaces a division-by-zero spec divergence not
> examined in earlier rounds, plus a dead/duplicated arm in the evaluator.

## Verdict: FAIL

## Pre-audit Gate

`./scripts/ci-local.sh` — **PASS**. Build clean (0 warnings under `-warnaserror`),
83 tests pass (59 Core + 10 Golden + 14 Integration), line coverage **93.3%**
(min 80%), `dotnet format --verify-no-changes` clean, smoke PASS, golden corpus
fresh (10 examples), tasks valid, backlog reconciled. The static audit below is
therefore meaningful.

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness / Spec Compliance | `src/Calc.Core/Evaluation/Evaluator.cs` | 35 | The division-by-zero error is anchored at `node.Span`, which `Parser.SpanOf` sets to the **start of the whole expression**. So `calc -e "1 / 0"` prints `Error[division-by-zero] at col 1: division by zero`. The authoritative spec (`calc-unified-spec.md:1765-1767`) shows `1 / 0 → Error[division-by-zero] at col 3: division by zero` — anchored at the `/` **operator** — followed by `hint: check that the divisor is non-zero`. The implementation diverges on the column (`col 1` vs `col 3`) and emits no hint (`ErrorFormatter` renders none, and the `CalcError` carries none). This ships user-visible, spec-contradicting output — the same class of issue as the prior whole-number-float finding. Confirmed at runtime: `1 / 0`, `5 / (3 - 3)` both print `at col 1`. | Anchor the division-by-zero `CalcError` at the operator's source position (capture the operator token's `Span` in `Parser.ParseExpr` — e.g. add an operator span to `BinaryOp` — and use it for the error), so it renders `at col 3`. Supply the spec's hint (`check that the divisor is non-zero`) and render `Hint` in `ErrorFormatter` (or, if the full div-by-zero UX is genuinely P1-002, fix the column now and explicitly defer only the hint). Lock the corrected column with a test — `EvaluatorTests.Eval_DivisionByZero_ThrowsCalcError` and `CliTests.Cli_DivisionByZero_WritesStderrExit3` currently assert only the `ErrorKind`/substring, never the span, so the spec column is uncovered. |
| 2 | Low | Code Organization / Error Handling | `src/Calc.Core/Evaluation/Evaluator.cs` | 75 | `DecimalArithmetic` has a `BinaryOperator.Div => left / right` arm that is **unreachable**: `EvaluateBinary` handles `Div` via an early return (with the zero-guard, lines 30-39) before `DecimalArithmetic` is ever called, and `IntegerArithmetic`'s overflow fallback only passes `Add/Sub/Mul`. The dead arm also duplicates division semantics **without** the zero-guard — a latent trap: a future refactor routing division through `DecimalArithmetic` would silently drop the guard and throw a bare `DivideByZeroException` out of Core. | Keep a single source of truth for division. Remove the unreachable `Div` arm from `DecimalArithmetic` and let `Div` fall to the existing `_ => throw new InvalidOperationException(...)` programmer-bug guard (it is only ever called for `Add/Sub/Mul`), making the unreachability explicit. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | User failures are modeled `CalcError`s with correct `ErrorKind` (`Parse`, `DivisionByZero`) and exit codes (parse → 2, division-by-zero → 3, matching spec §3 / line 119). Prior bare-exception leaks (div-by-zero, oversized literal) stay fixed. Programmer-bug guards correctly use `InvalidOperationException`. The *content* of the div-by-zero error diverges from spec — tracked under Correctness (Finding 1). |
| Input Validation | PASS | Empty/whitespace `-e` → exit 0, no output; `-e` with no argument degrades to empty input; parse errors anchored to the correct column (`@` at col 3, EOF at col 4); oversized literal validated against `decimal` range with a clean `CalcError(Parse)` past 29 digits; unknown option → stderr, exit 2. |
| Naming | PASS | .NET conventions throughout; gerund namespaces (`Lexing`/`Parsing`) avoid the type/namespace collision; no stuttering (`RunResult`, not `InterpreterRunResult`); XML docs on every public type/member. (`GenerateDocumentationFile` is off, so CS1591 is not build-enforced — docs verified complete by manual audit.) |
| Code Organization | FAIL | `Calc.Core` carries zero I/O/console/FS dependencies; one-way flow `Cli → Repl → IO → Core` enforced by project references; immutable records / `init`-only props; exhaustive `switch` over `CalcValue` with programmer-bug throws; single `Interpreter` facade shared by CLI and golden seam. The lone defect: an unreachable, guard-less duplicate division arm in `DecimalArithmetic` (Finding 2). |
| Correctness | FAIL | Precedence, left-associativity (`10-2-3 → 5`, `20/5/2` tree = `((20/5)/2)`), grouping, `/`-always-scalar, integer/decimal promotion, checked-overflow fallback, fractional trailing-zero trimming, and whole-number-float `.0` retention (`7/1 → 7.0`, `20/5/2 → 2.0`) are all correct and hand/runtime-verified. The defect: the division-by-zero error column (and missing hint) contradict the authoritative spec (Finding 1). |
| Test Quality | PASS (with gap) | Strong coverage: happy path, every parse sad path, division-by-zero (3 cases incl. `5 / (3 - 3)`), oversized/over-decimal literals, empty/whitespace, integer overflow → scalar, the real binary via integration tests with explicit exit codes; specific assertions (exact `ErrorKind`, exact column for parse); `[Theory]` tables; 10 golden rows including `7 / 1 → 7.0`; FsCheck identity properties on the integer path. Gap: the div-by-zero tests assert only the kind, not the span, so they neither catch nor would lock the spec column (folded into Finding 1). |

## Test Coverage
- Coverage: **93.3%** (line; min 80%).
- Missing coverage / cases: the spec-mandated division-by-zero **column** is unasserted (Finding 1); the top-level `catch (Exception)` safety net in `Program.cs` is intentionally defensive and not externally triggerable now that all modeled failures are `CalcError` (acceptable); `DecimalArithmetic`'s `Div` arm is dead code (Finding 2).

## Spec / Behavior Compliance
Every behavior in the task YAML has a passing test, and the two Cycle-2 findings
are resolved. The one new spec-vs-implementation divergence: `1 / 0` renders
`at col 1` with no hint, where the authoritative spec
(`calc-unified-spec.md:1765-1767`) requires `at col 3` (the operator) plus
`hint: check that the divisor is non-zero`. Division-by-zero was pulled forward
from its planned P1-002 home as a modeled `CalcError` (correctly, to replace a
bare-exception leak); since it now ships user-visible output, that output is held
to the spec — consistent with how the prior whole-number-float divergence was
treated.

## Summary
The arithmetic core remains genuinely well-built: precedence, associativity,
promotion, overflow fallback, and the now-correct `7/1 → 7.0` float display are
all verified against the real binary, and prior findings stay fixed. The review
fails on one Medium spec-compliance defect (the division-by-zero error anchors at
`col 1` and omits the hint, versus the spec's `col 3` + hint) and one Low
maintainability defect (an unreachable, guard-less duplicate division arm in
`DecimalArithmetic`). Both are small and localized to the evaluator.

→ Run `/improve P1-001` to fix findings, then `/review P1-001` again.
