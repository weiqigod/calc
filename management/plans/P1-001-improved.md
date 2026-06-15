# Improvement Report: P1-001

**Task:** Solution scaffold + additive/multiplicative arithmetic via `calc -e`
**Review:** management/reviews/P1-001-review.md

This task has gone through three `/improve` cycles. The most recent cycle is first;
the earlier cycles are preserved below for history.

---

## Cycle 3 — 2026-06-15 (re-review findings)

The re-review (verdict FAIL) confirmed the Cycle-2 fixes and surfaced one
spec-compliance defect (division-by-zero column + missing hint) plus one
maintainability defect (an unreachable, guard-less duplicate division arm).

### Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | Division-by-zero error anchored at `node.Span` (whole-expression start → `col 1`) and emitted no hint, contradicting the authoritative spec (`calc-unified-spec.md:1765-1767`: `at col 3` at the `/` operator + `hint: check that the divisor is non-zero`). Held to the spec since it ships user-visible output, consistent with the Cycle-2 whole-number-float treatment. | Added `OperatorSpan` to `BinaryOp`; the Pratt loop captures the operator token span *before* advancing past it. The div-by-zero `CalcError` is thrown at `OperatorSpan` with the spec hint. `ErrorFormatter.Format` renders a non-null `Hint` on an indented second line (`  hint: …`); no-hint errors stay single-line. | ✓ tests pass; real binary: `1 / 0` and `5 / (3 - 3)` both print `at col 3` + hint, exit 3 |
| 2 | Low | `Evaluator.DecimalArithmetic` had an unreachable `BinaryOperator.Div => left / right` arm that duplicated division semantics **without** the zero-guard — a latent trap if a future refactor routed division through it. | Removed the dead `Div` arm; `Div` now falls to the `_ => throw InvalidOperationException` programmer-bug guard, making the unreachability explicit and keeping one guarded source of truth for division (the guarded early return in `EvaluateBinary`). | ✓ tests pass; build clean; line coverage rose (uncovered dead line removed) |

### Out of Scope (Deferred)

No findings deferred. Both findings were in `src/Calc.Core/Evaluation/Evaluator.cs`
(a file this task created) and were resolved.

### Implementation Notes

- **`BinaryOp.OperatorSpan` (new positional field).** No test constructs `BinaryOp`
  via the parser — the Pratt parser is the only production call site, and tests read
  `.Op/.Left/.Right`. One direct-construction helper not surfaced in the review,
  `ArithmeticIdentityTests.Bin`, was updated to pass `default` (those identities use
  no division, so the operator span is irrelevant there).
- **Span captured before `Advance()`.** Capturing after would read the right operand's
  first token and silently give the wrong column; `ParserTests.Parse_BinaryOp_CapturesOperatorSpan`
  locks the column at 3 for `5 / 0`.
- **Hint rendering is null-guarded**, so the two pre-existing single-line
  `ErrorFormatterTests` assertions still pass unchanged.
- **Tests added (RED→GREEN):** `EvaluatorTests.Eval_DivisionByZero_AnchorsAtOperatorWithHint`,
  `ErrorFormatterTests.Format_WithHint_RendersHintOnSecondLine`,
  `ParserTests.Parse_BinaryOp_CapturesOperatorSpan`, and an extended
  `CliTests.Cli_DivisionByZero_WritesStderrExit3` (`at col 3` + hint through the real
  binary). The 10 golden rows are all happy-path and were unaffected.

### Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` (`-warnaserror`) | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (86 tests: 62 Core + 10 Golden + 14 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (`Calc.Core`, line) | 94.3% (min 80%) |
| `./scripts/ci-local.sh` (authoritative) | PASS (incl. golden-fresh, format, smoke) |

### Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `b23c9ae` | fix(core): anchor division-by-zero at the operator and emit spec hint | #1 |
| `7253bab` | refactor(core): drop unreachable Div arm in DecimalArithmetic | #2 |

### Summary
2/2 re-review findings resolved. 0 deferred. Coverage rose 93.3% → 94.3%; the full
authoritative gate passes.

---

## Cycle 2 — 2026-06-15 (re-review findings)

The re-review (verdict FAIL) confirmed the three Cycle-1 fixes and surfaced one
spec-compliance defect plus one test gap.

### Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `ValueFormatter.FormatScalar` trimmed a whole-number `ScalarValue` (a float) down to a bare integer, so `7 / 1` printed `7` and `20 / 5 / 2` printed `2`. The authoritative spec requires all division to yield a float that keeps its decimal point (`5 / 2 # 2.5 (not 2)`, `7 / 1 # 7.0`, `tan(pi/4) # 1.0`), so a float stays visually distinct from an integer. The divergence was also baked into the task YAML behavior and the `20 / 5 / 2 #=> 2` golden row. | Per CLAUDE.md ("the product spec wins" on behavior disagreements), aligned to the spec. `FormatScalar` now restores a single `.0` when trimming removes the entire fractional part (`7.0`, `2.0`); redundant zeros are still trimmed (`2.50 -> 2.5`) and `IntegerValue` results stay bare. Oversized literals (magnitude ≥ precision → `F0`, no decimal point) are unaffected. Updated the task behavior (`20 / 5 / 2 -> 2.0`), the golden row, added the canonical `7 / 1 #=> 7.0` golden row, and reconciled the plan's deferral note. | ✓ tests pass (formatter unit, interpreter, real-binary CLI, golden corpus) |
| 2 | Low | The unknown-option CLI branch (`unknown option '<arg>'; try --help`, exit 2) in `Program.cs` was a reachable user-facing error path with no test. | Added integration test `CliTests.Cli_UnknownOption_WritesStderrExit2` (`calc --frobnicate` → stderr contains "unknown option", exit 2, empty stdout). Characterizes already-correct behavior; no production change. | ✓ test passes against the real binary |

### Out of Scope (Deferred)

| # | Severity | Finding | Rationale |
|---|----------|---------|-----------|
| — | — | `management/tasks/P1-016.yaml:18` states `7 / 1` prints `7` — the same spec divergence pre-baked into a future task. | P1-016 (`status: backlog`, not on this branch) is a different task; editing it here breaches scope. Flagged so P1-016 does not re-introduce `7 / 1 -> 7` when implemented. |
| — | — | A zero-valued `ScalarValue` still renders as bare `0` (not `0.0`). | No P1-001 expression produces a zero-valued scalar (e.g. `0 / 5`) and none is tested; changing it would be unverified scope creep with no spec backing in this slice. The `0 -> 0.0` zero-division display belongs with P1-016, which owns division/promotion semantics. |

### Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` (`-warnaserror`) | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (83 tests: 59 Core + 10 Golden + 14 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (`Calc.Core`, line) | 93.3% (min 80%) |
| `./scripts/ci-local.sh` (authoritative) | PASS (incl. golden-fresh, tasks valid, backlog reconciled, smoke) |

### Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `29d5c2c` | fix(core): keep decimal point on whole-number float results | #1, #2 |

### Summary
2/2 re-review findings resolved. 2 items deferred with rationale (a different
task's YAML and the zero-scalar display, both out of scope). Coverage 93.3%; the
full authoritative gate passes.

---

## Cycle 1 — 2026-06-15 (initial review findings)

### Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | `5 / 0` (and any zero divisor) threw a bare `System.DivideByZeroException` out of `Calc.Core`, escaping `Interpreter.Run` and leaking a .NET-internal message (`Error[runtime]`, exit 3) instead of the modeled error. | `Evaluator.EvaluateBinary` now detects a zero divisor (`ToDecimal(right) == 0m`) and throws `CalcError(ErrorKind.DivisionByZero, node.Span, "division by zero")`. CLI already maps non-`Parse` kinds to exit 3 → renders `Error[division-by-zero]`. | ✓ tests pass (evaluator, interpreter-boundary, real-binary CLI) |
| 2 | Medium | An integer literal beyond `long.MaxValue` made `long.Parse` throw a bare `System.OverflowException` (leaked as `Error[runtime]`, exit 3) — yet a *computed* number of the same magnitude already promotes to a decimal scalar (exit 0), an inconsistency. | `Lexer` tries `long.TryParse`; on overflow falls back to `decimal.TryParse` and carries a boxed `decimal` (a non-integer-typed literal → `ScalarValue`, matching arithmetic promotion). A literal beyond `decimal` range raises a clean `CalcError(Parse)`. `Parser.ParsePrefix` accepts the decimal-backed `Integer` token; `Token` XML doc updated. | ✓ tests pass (lexer, evaluator, interpreter round-trip, real-binary CLI, >decimal rejection) |
| 3 | Low | No FsCheck property tests existed despite `FsCheck.Xunit` being a sanctioned dependency and CLAUDE.md naming arithmetic identities as a property-test target. | Added `FsCheck.Xunit` 2.16.6 (the v2 line, matching `xunit` 2.9.3) to `Calc.Core.Tests` and `ArithmeticIdentityTests.cs`: additive/multiplicative commutativity and additive associativity, evaluated over the AST so negative operands are exercised. Establishes the property-test pattern. | ✓ 3 property tests pass (100 cases each) |

### Out of Scope (Deferred)

No review findings deferred. All three findings resolved.

**One pre-existing issue surfaced and fixed (user-approved, outside the review):**

| Severity | Issue | Resolution |
|----------|-------|------------|
| — | `scripts/ci-local.sh` coverage step did `find ./TestResults ... \| head -1`, picking one arbitrary cobertura file. `TestResults` is gitignored and never cleaned, so reports accumulate across runs; the integration suite (binary run out-of-process → 0% in-process) or a stale file could be picked, flakily reporting `0.0%`. P1-001 is the first task with multiple test projects, which surfaced the latent single-file assumption. CI (`ci.yml`) does not check coverage, so this only affects the local gate / `/verify`. | Fixed (user-approved). Clear `TestResults` before collecting and report the highest root line-rate across the per-project reports; `grep -m1` keeps it `pipefail`-safe. Now reports a stable 93.2%. Commit `9facf3c`. |

### Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `d8e557d` | fix(eval): raise CalcError for division by zero | #1 |
| `1ce8ac8` | fix(lexer): promote oversized integer literal to a decimal scalar | #2 |
| `5c39cac` | test(core): add FsCheck property tests for arithmetic identities | #3 |
| `9facf3c` | chore(ci): make ci-local coverage step deterministic | (pre-existing gate flakiness surfaced by this work) |

### Summary
3/3 review findings resolved. 0 deferred. One pre-existing local-gate flakiness
(coverage report selection) surfaced by this task's multi-project layout was
fixed with user approval. Coverage rose from 92.5% to a now-deterministic 93.2%;
the full authoritative gate passes.
