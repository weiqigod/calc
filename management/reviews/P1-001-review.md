# Code Review: P1-001

**Task:** Solution scaffold + additive/multiplicative arithmetic via `calc -e`
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-001-scaffold-arithmetic

> Iteration 3. Prior finding (null-forgiving `!` without justification comment in
> `CliTests.cs`) was fixed in the preceding `/improve` cycle. This is a fresh,
> full static audit against the current state of the branch.

## Verdict: PASS

## Pre-audit Gate

`./scripts/ci-local.sh` — **PASS**. Tasks valid (27), backlog reconciled, golden
corpus fresh (11 examples), build clean (0 warnings under `-warnaserror`), **94
tests pass** (69 Core + 11 Golden + 14 Integration), line coverage **92.8%**
(min 80%), `dotnet format --verify-no-changes` clean, smoke PASS.

## Findings

No findings.

## Confirmed Fixed (all prior cycles)

| Prior Finding | Severity | Status |
|---------------|----------|--------|
| `.0`-retention for whole-number division results with ≥ 12 integer digits was broken — `FormatFloat` now unconditionally re-adds `.0` when no `.` survives, covering both F0 and post-trim paths. `IsFloat` flag added to `ScalarValue` to distinguish division floats from oversized integer literals. Golden row `100000000000 / 1 #=> 100000000000.0` added. | Medium | FIXED |
| No auto→scientific notation for reachable extreme magnitudes; plan's "unreachable" claim was false. Characterization tests lock interim fixed-point rendering with comments pointing to spec §1097. | Low | FIXED (documented deferral) |
| `BindingPower` was `public` but is only referenced within `Calc.Core`. | Low | FIXED (`internal static class BindingPower`) |
| Null-forgiving operator `!` on `Path.GetDirectoryName(baseDir)!` in `CliTests.cs` line 132 lacked a one-line justification comment (CLAUDE.md requirement). | Low | FIXED — comment added on line 131: "AppContext.BaseDirectory is always a deep test-output path (e.g. bin/Debug/net10.0), never a filesystem root, so GetDirectoryName returns a non-null parent directory." |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user failures are `CalcError` with the right `ErrorKind` (`Parse`, `DivisionByZero`) and anchored spans. Div-by-zero anchored at the `/` operator (col 3 for `5 / 0`) with hint. Exit codes spec-correct (parse → 2, runtime → 3). Programmer-bug guards use `InvalidOperationException` with descriptive messages. CLI safety net catches all unhandled exceptions without dumping a stack trace. No swallowed exceptions. |
| Input Validation | PASS | Empty/whitespace → exit 0, no output. Unknown option → stderr, exit 2. Oversized literal (> 29 digits) → clean `CalcError(Parse)` anchored at column 1. Lexer error anchored at the offending character's column. Division by zero caught three ways (`5/0`, `0/0`, `5/(3-3)`). |
| Naming | PASS | .NET conventions throughout. `PascalCase` types and methods, `camelCase` locals and parameters, `_camelCase` private fields (`_source`, `_tokens`, `_pos`). No stuttering (namespace `Lexing` contains type `Lexer`, not `LexerLexer`). XML doc comments (`///`) on all public types, constructors, methods, and properties. `BindingPower` is `internal`. |
| Code Organization | PASS | `Calc.Core` has zero I/O / console / filesystem dependencies in hand-written source. One-way dependency flow `Cli → Repl → IO → Core` enforced via project references. Immutable records with `init`-only properties. `switch` over `CalcValue` in `ValueFormatter` handles every variant exhaustively (no default catch-all for programmer bugs). `BindingPower` is `internal`, not visible outside `Calc.Core`. |
| Correctness | PASS | Precedence (`*` > `+`), left-associativity (`10-2-3 = 5`, `20/5/2 = 2.0`), grouping, `/`-always-scalar (`IsFloat: true`), integer/decimal promotion, checked-overflow fallback, `.0` retention for division floats at all magnitudes (including ≥ 12-digit whole numbers where the `F0` format produces no `.`), zero-valued scalar returns `"0"` (not `"0.0"`), oversized literals stored as `decimal` with `IsFloat: false` and rendered bare — all correct and verified at runtime. The `(double)` cast in `Math.Log10` is only for the platform API call, not a data-path precision issue. `SpanOf` is correct for single-line expressions (P1-001 scope). |
| Test Quality | PASS | Happy path, all parse error paths, division-by-zero (3 inputs), error column + hint assertions, oversized literals (lexer + evaluator + CLI), empty/whitespace, integer overflow → scalar, property tests (commutativity + associativity via FsCheck), integration tests with real binary and explicit exit-code assertions, exact `ErrorKind` and column assertions, `[Theory]` tables throughout, 11 golden rows, characterization tests for interim formatter regime. All task behaviors have a passing test. |

## Test Coverage
- Coverage: **92.8%** (line; min 80%)
- Missing coverage: the top-level `catch (Exception)` safety net in `Program.cs` is intentionally defensive and not triggerable via modeled failures. Acceptable.

## Spec / Behavior Compliance

Every behavior in the task YAML has a passing test:
- Build succeeds with 0 warnings: CI PASS (0 errors, 0 warnings)
- `2 + 3` → `5` exit 0: `Cli_EvalExpression_PrintsResultExit0`, integration
- `2 + 3 * 4` → `14`: unit + integration + golden
- `(2 + 3) * 4` → `20`: unit + integration + golden
- `10 - 2 - 3` → `5`: unit + integration + golden
- `20 / 5 / 2` → `2.0`, `5 / 2` → `2.5`: unit + integration + golden
- Empty `-e` → nothing, exit 0: `Cli_EmptyExpression_PrintsNothingExit0`
- `2 +` → `Error[parse]` to stderr, exit 2: `Cli_ParseError_WritesStderrExit2`

## Summary

After four improvement cycles the arithmetic core is correct and clean. The
single Low finding from the previous iteration (missing null-forgiving
justification) has been correctly fixed with a one-line comment. All standards
categories pass, coverage is 92.8%, and every task behavior is covered by at
least one test. The code is ready to proceed to `/verify`.
