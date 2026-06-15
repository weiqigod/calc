# Code Review: P1-001

**Task:** Solution scaffold + additive/multiplicative arithmetic via `calc -e`
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-001-scaffold-arithmetic

## Verdict: FAIL

## Pre-audit Gate

`./scripts/ci-local.sh` — **PASS**. Build clean (0 warnings), 66 tests pass
(46 Core + 9 Golden + 11 Integration), line coverage 92.5% (min 80%),
`dotnet format --verify-no-changes` clean, smoke PASS, golden corpus fresh,
tasks valid, backlog reconciled. The static audit below is therefore meaningful.

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Error Handling | `src/Calc.Core/Evaluation/Evaluator.cs` | 31 | Division by zero (`5 / 0`, a reachable expression in this slice) throws a bare `System.DivideByZeroException` out of `Calc.Core`. `Interpreter.TryRun` only catches `CalcError`, so the raw exception escapes `Interpreter.Run` (the public Core API the golden seam and any embedder call). The CLI's top-level safety net masks it as `Error[runtime] Attempted to divide by zero.` (exit 3) — a .NET-internal message, not the modeled `Error[division-by-zero]`. Division shipped this slice (`5 / 2`), so its primary sad path must ship with it (completeness contract); an expected failure must be a `CalcError`, never a bare exception (CLAUDE.md). | In `EvaluateBinary`, detect a zero divisor and `throw new CalcError(ErrorKind.DivisionByZero, node.Span, "division by zero")`. The CLI already maps non-`Parse` kinds to exit 3, so this yields `Error[division-by-zero] ...` with no other change. |
| 2 | Medium | Input Validation | `src/Calc.Core/Lexing/Lexer.cs` | 63 | An integer literal exceeding `long.MaxValue` (e.g. `99999999999999999999999999`) makes `long.Parse` throw a bare `System.OverflowException` from the lexer, surfacing as `Error[runtime] Value was either too large or too small for an Int64.` (exit 3). The value fits in `decimal`, and the arithmetic path *already* promotes overflow to a decimal scalar (`9999999999 * 9999999999` → `99999999980000000001`, exit 0), so a *typed* big number fails while a *computed* one of the same magnitude succeeds — inconsistent, and a bare exception with a leaked .NET message for valid-syntax input. | Try `long.Parse`; on `OverflowException` fall back to `decimal.Parse` and emit a decimal-backed literal (consistent with the arithmetic promotion). If a literal is intended to be rejected, raise a `CalcError` with a clean message rather than letting `OverflowException` escape. |
| 3 | Low | Test Quality | `tests/` | — | No FsCheck property tests exist anywhere (no project references `FsCheck.Xunit`), although it is a sanctioned dependency and CLAUDE.md's testing standard names "arithmetic identities" as property-test targets. This slice ships commutative/associative `+` and `*`, which are natural, cheap property tests and would establish the pattern for later slices. | Add a minimal `FsCheck.Xunit` property test (e.g. integer `a+b == b+a`, `a*b == b*a`, associativity within a bounded range) to one Core test project. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Two reachable expected-failures (`5 / 0`, oversized literal) escape `Calc.Core` as bare framework exceptions instead of `CalcError`. The CLI safety net (D8) prevents a stack-trace crash, but Core's public surface violates the "never a bare exception for expected failures" rule and leaks .NET-internal messages. `CalcError`/`ErrorKind`/`ErrorFormatter` for the parse path are well-built (kebab kind, col/line-aware span). |
| Input Validation | FAIL | Empty/whitespace `-e` handled correctly (exit 0, no output). Parse errors anchored to the right column. Oversized integer literals are not validated (Finding 2). |
| Naming | PASS | .NET conventions followed throughout. Gerund namespaces (`Lexing`/`Parsing`) avoid the type/namespace collision cleanly. XML docs present on all public types/members. No stuttering. |
| Code Organization | PASS | `Calc.Core` has zero I/O/console/FS dependencies (only transitive nuget metadata in `obj/`). One-way flow `Cli → Repl → IO → Core` enforced by project refs. Immutable records / `init`-only props. Exhaustive `switch` over the value DU with a programmer-bug throw for impossible variants. |
| Correctness | PASS | Precedence, left-associativity (`10-2-3=5`, `20/5/2=2`), grouping, `/`-always-scalar, integer/decimal promotion, checked-overflow fallback, and trailing-zero trimming are all correct and hand-verified. The zero-divisor / max-literal edge cases are reported under Error Handling and Input Validation rather than double-counted here. |
| Test Quality | FAIL | Strong coverage of the happy path, parse sad paths, and key edges (empty/whitespace, `0`, integer overflow→scalar), with specific assertions (`ErrorKind.Parse`, exact column), `[Theory]` tables, 9 golden rows, and a real-binary integration suite. Gaps: no test for `5 / 0` or for an oversized literal; no FsCheck property test (Finding 3). |

## Test Coverage
- Coverage: 92.5% (line; min 80%)
- Missing coverage / cases: division-by-zero path, oversized-integer-literal path, and no property-based tests for arithmetic identities.

## Spec / Behavior Compliance
Every behavior in the task YAML has at least one test and passes:
`2+3=5`, `2+3*4=14`, `(2+3)*4=20`, `10-2-3=5`, `20/5/2=2`, `5/2=2.5`,
empty `-e` → exit 0, malformed `2 +` → `Error[parse] at col 4` → exit 2.
The one-way dependency (behavior 1) is enforced by the project references.
Not covered by behaviors but reachable and weak: the division and literal-overflow
sad paths (Findings 1–2).

## Summary
The arithmetic core is correct and well-built: the Pratt parser handles precedence,
associativity, and grouping exactly per spec; promotion, overflow-to-decimal, and
trailing-zero trimming are right; the module boundary and one-way dependency flow are
clean; and the test suite is genuinely strong on the happy and parse-error paths.
The review fails on the error-handling contract: two reachable expected failures
(division by zero and an oversized integer literal) escape `Calc.Core` as bare
framework exceptions with leaked .NET messages instead of `CalcError`s — the CLI
safety net hides the crash but not the standards violation — and there are no
FsCheck property tests despite the slice shipping natural arithmetic identities.

→ Run `/improve P1-001` to fix findings, then `/review P1-001` again.
