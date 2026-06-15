# Code Review: P1-001

**Task:** Solution scaffold + additive/multiplicative arithmetic via `calc -e`
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-001-scaffold-arithmetic

> Re-review after `/improve` resolved the three prior findings (division-by-zero
> `CalcError`, oversized-literal promotion, FsCheck property tests). Those three
> are confirmed fixed. This pass is a fresh, full static audit and surfaces a
> spec-compliance divergence not examined in the first round.

## Verdict: FAIL

## Pre-audit Gate

`./scripts/ci-local.sh` — **PASS**. Build clean (0 warnings under
`-warnaserror`), 79 tests pass (57 Core + 9 Golden + 13 Integration), line
coverage 93.2% (min 80%), `dotnet format --verify-no-changes` clean, smoke PASS,
golden corpus fresh, tasks valid, backlog reconciled. The static audit below is
therefore meaningful.

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness / Spec Compliance | `src/Calc.Core/Evaluation/ValueFormatter.cs` | 40–45 | A `ScalarValue` whose value is a whole number is trimmed to a bare integer: `FormatScalar` produces `"2.00000000000"` then `TrimEnd('0').TrimEnd('.')` → `"2"`. So `calc -e "7 / 1"` prints `7` and `20 / 5 / 2` prints `2`. The authoritative spec (`calc-unified-spec.md` §"Numeric Type Promotion", lines 1539–1543) is explicit that **all division produces float results**: `5 / 2 # 2.5 (not 2)` and `7 / 1 # 7.0`; line 783 shows `tan (pi / 4) # 1.0`. A float result must keep its decimal point so it stays visually distinct from an integer. The trim erases that distinction for every whole-number division result. The divergence is also baked into the task YAML behavior (`20 / 5 / 2 → 2`) and the golden row `20 / 5 / 2 #=> 2`, and the plan deferred it as a "future slice to reconcile" — but it ships now as user-visible, spec-contradicting output. | Keep trimming redundant fractional zeros, but never strip a `ScalarValue` down to a bare integer — always retain at least one fractional digit (`2.0`, `7.0`, `1.0`), so float display ≠ integer display per spec. Integer-typed results (`IntegerValue`) stay bare. This spans three artifacts: `ValueFormatter.FormatScalar`, the task YAML behavior for `20 / 5 / 2` (→ `2.0`), and the golden row `20 / 5 / 2 #=> 2` (→ `2.0`). If bare-integer division output is genuinely intended, escalate for an explicit product decision and amend the spec example instead — do not let spec and behavior silently disagree. (`5 / 2 → 2.5` is already correct and unaffected.) |
| 2 | Low | Test Quality | `src/Calc.Cli/Program.cs` | 23 | The unknown-option branch (`unknown option '<arg>'; try --help`, exit 2) is a reachable user-facing error path with no test. `CliTests` covers eval, empty, parse error, division-by-zero, oversized literal, `--help`/`-h`, and no-args, but never an unrecognized flag (e.g. `calc --frobnicate`). | Add an integration case asserting an unknown option writes the message to stderr and exits 2. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | The two prior bare-exception leaks are fixed: division-by-zero now throws `CalcError(DivisionByZero)` from `Evaluator.EvaluateBinary` (caught by `Interpreter.TryRun` / the CLI), and an oversized literal is promoted to a decimal-backed scalar or rejected with a clean `CalcError(Parse)` in `Lexer.ParseInteger` rather than letting `OverflowException` escape Core. Programmer-bug guards correctly use `InvalidOperationException` (unhandled DU variants, integer-token-without-value). `ErrorFormatter` renders kebab kind + col/line-aware span. |
| Input Validation | PASS | Empty/whitespace `-e` → exit 0, no output. Parse errors anchored to the correct column (`@` at col 3, EOF at col 4). Oversized literals validated against `decimal` range with a clean parse error past 29 digits. `-e` with no following argument degrades to empty input. |
| Naming | PASS | .NET conventions throughout; gerund namespaces (`Lexing`/`Parsing`) avoid the type/namespace collision; no stuttering (`RunResult`, not `InterpreterRunResult`); XML docs present on every public type/member (note: `GenerateDocumentationFile` is off, so CS1591 is not build-enforced — docs are complete by manual audit). |
| Code Organization | PASS | `Calc.Core` carries zero I/O/console/FS dependencies; one-way flow `Cli → Repl → IO → Core` enforced by project references; immutable records / `init`-only props; exhaustive `switch` over the `CalcValue` DU with a programmer-bug throw for impossible variants; the `Interpreter` facade gives the CLI and golden seam a single byte-identical pipeline. |
| Correctness | FAIL | Precedence, left-associativity (`10-2-3=5`, `20/5/2` tree = `((20/5)/2)`), grouping, `/`-always-scalar, integer/decimal promotion, checked-overflow fallback, and fractional trailing-zero trimming are all correct and hand-verified. The single defect: whole-number float results print without their decimal point, contradicting the spec (Finding 1). |
| Test Quality | PASS (with gap) | Strong coverage of happy path, all parse sad paths, division-by-zero (3 cases incl. `5 / (3 - 3)`), oversized/over-decimal literals, empty/whitespace, integer overflow→scalar, and the real binary via integration tests with explicit exit codes; specific assertions (exact `ErrorKind`, exact column); `[Theory]` tables; 9 golden rows; FsCheck identity properties on the integer path. One reachable error branch untested (Finding 2). The golden row `20 / 5 / 2 #=> 2` locks the Finding-1 output, so it currently asserts spec-divergent behavior. |

## Test Coverage
- Coverage: 93.2% (line; min 80%)
- Missing coverage / cases: unknown-option CLI branch (Finding 2); the top-level `catch (Exception)` safety net is intentionally defensive and not externally triggerable now that all modeled failures are `CalcError` (acceptable).

## Spec / Behavior Compliance
Every behavior in the task YAML has a passing test, and the prior findings are
resolved. The one spec-vs-implementation divergence: the task YAML behavior
`20 / 5 / 2 → 2` (and its golden row) contradicts the authoritative spec, which
requires division to yield a float that retains its decimal point
(`5 / 2 # 2.5 (not 2)`, `7 / 1 # 7.0`, `tan(pi/4) # 1.0`). The implementation
faithfully follows the task YAML but therefore diverges from the spec
(Finding 1). This was a documented, deliberate deferral in the plan; it is
surfaced here because it ships user-visible, spec-contradicting output and the
spec is authoritative for behaviour.

## Summary
The arithmetic core is genuinely well-built and the three prior findings are
cleanly resolved — division-by-zero and oversized literals are now modeled
`CalcError`s, and FsCheck identity tests are in place. The review fails on one
Medium spec-compliance defect (whole-number division results print as bare
integers, e.g. `7 / 1 → 7` instead of the spec's `7.0`, collapsing the
float/integer display distinction the spec deliberately maintains) plus one Low
test gap (the unknown-option CLI path is untested). Resolving Finding 1 spans the
formatter, the `20 / 5 / 2` task behavior, and its golden row — or an explicit
product decision to amend the spec.

→ Run `/improve P1-001` to fix findings, then `/review P1-001` again.
