# Verification Report: P2-016

**Task:** Add missing mol (amount-of-substance) unit to the built-in catalog
**Verified by:** AI
**Date:** 2026-07-05
**Branch:** feature/P2-016-add-mol-unit
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3903 tests total (Core 2427, Integration 644, Golden 464, Repl 181, IO 187), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 22/22 checks, smoke: PASS |
| Coverage | 94.7% | Meets >= 80% threshold |
| `python3 scripts/gen-golden.py --check` | PASS | 352 golden examples, corpus fresh |
| `validate-tasks` / `reconcile-backlog` | PASS | 105 tasks valid and consistent with git |

Full authoritative gate (`./scripts/ci-local.sh`) ran clean end to end: `=== ci-local: PASS ===`.

## Observable Output

```
$ dotnet run --project src/Calc.Cli -c Release -- -e "let R = 8.314 J/(mol*K); R"
8.314 J/(mol*K)
(exit code 0)
```

Expected: `8.314 J/(mol*K)` printed, exit 0 (previously `Error[undefined] undefined name 'mol'`).
Result: MATCH

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | `1 mol` attaches the amount dimension and prints `1 mol` | `Units_Mol_HasAmountDimension1`, `Resolve_Mol_HasAmountDimension1`, `Cli_MolExpressions_ProduceExpectedOutput("1 mol", "1 mol")` | PASS |
| 2 | `8.314 J/(mol*K)` (spec §16 ideal-gas-law) parses/evaluates with no undefined-unit error | `Cli_IdealGasConstant_Evaluates`, `Cli_MolExpressions_ProduceExpectedOutput("8.314 J/(mol*K)", ...)`, `ParseUnitAttachment_ParenthesizedDenominator_DistributesDivision` | PASS |
| 3 | `1000 mmol => mol` — SI-prefix auto-application works for `mol`, prints `1.0 mol` | `Resolve_PrefixedMol_HasExpectedScale`, `Cli_MolExpressions_ProduceExpectedOutput("1000 mmol => mol", "1.0 mol")` | PASS |
| 4 | `1 mol => kg` (dimension mismatch) raises `CalcError` with `ErrorKind.UnitMismatch` | `Eval_MolToKg_RaisesUnitMismatch`, `Cli_MolToKg_DimensionMismatch_Exit3` | PASS |

All four behaviors independently re-run in isolation via `dotnet test --filter` in this
verification pass; all green. Live CLI spot-checks (Release build) reproduce identical
output for all four cases plus `--help | grep -i mol` → `amount: mol`.

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | targeted `dotnet test --filter` runs, all green; full suite 3903/3903 | PASS |
| 2 | Observable output works as specified | `8.314 J/(mol*K)` / exit 0, matches task YAML `observable` verbatim | PASS |
| 3 | Test coverage >= 80% | `./scripts/ci-local.sh` coverage step: 94.7% | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build -c Release`: 0 Warning(s), 0 Error(s) | PASS |
| 5 | Golden test added for spec §16 ideal-gas-law example | `docs/golden/examples.md` "Amount-of-substance unit and ideal-gas constant (spec §16) — P2-016" block (4 `#=>` rows); regenerated into `tests/Calc.Golden.Tests/golden-examples.tsv`; `gen-golden.py --check` reports fresh | PASS |
| 6 | `--help`/`:units` output includes `mol` in the listed catalog | `--help \| grep -i mol` → `amount: mol`; `Cli_Help_ListsFullUnitCatalog` theory has `[InlineData("mol")]`/`[InlineData("amount")]` rows; `Dispatch_Units_ListsBuiltinCategories` asserts `:units` output contains both | PASS |

## Plan Completion

All 6 plan steps completed as written, in order:
1. RED tests added across `UnitCatalogTests.cs`, `UnitRegistryTests.cs`, `ParserTests.cs`,
   `EvaluatorTests.cs`, `CliTests.cs`, `ReplCommandsTests.cs` (commit `247765a`).
2. `mol` catalog row added to `units.tsv` as a pure data change (commit `f695a56`).
3. Empirical gap re-confirmation step — no code change, verification-only (per plan; folded
   into the TDD cycle, not a separate commit).
4. `ParseUnitExpr` extended with `ParseUnitFactor`/paren-group support (commit `ab70d6e`),
   later deduplicated into `AtUnitSeparator` (commit `d516ea3`, and again in review iteration
   2 via `f2f8834` removing the now-dead `NextTokenKind`).
5. Golden examples added and corpus regenerated (commit `05f9e76`).
6. Spec grammar (`unit_factor`), "Supported Unit Categories" (`Amount: mol`), and
   `CHANGELOG.md` updated (commit `05f9e76`).

**Documented deviation (per plan's own "Scope note"):** the task's literal scope text
("add the catalog row") was insufficient to satisfy the task's own observable; the plan
empirically proved this (exact error text/kind fingerprinting) before extending
`ParseUnitExpr` to accept parenthesized unit groups. This is justified, reproducible, and
scoped additively (superset guard; verified no existing unit-expression parse path changes
shape). Documented in `management/plans/P2-016-plan.md` "Scope note" section and again in
the review's "Fresh Full Review" call-site audit.

Two review iterations occurred (review iteration 1 found 4 findings — test-coverage gaps
for the unclosed-paren-group error path and 2-level nesting, a dead-code duplicate
(`NextTokenKind` vs `TokenKindAt`), and a cosmetic `#=>` column-alignment issue — all fixed
in `management/plans/P2-016-improved.md`, commits `390597a`, `f2f8834`, `b75209c`). Review
iteration 2 (`management/reviews/P2-016-review.md`, commit `1641661`) is a clean PASS with
no new findings, plus an independent fresh full review beyond the four original items.

## Code Review

| Check | Status |
|-------|--------|
| Error handling (`CalcError` + correct `ErrorKind`) | PASS |
| Naming conventions (non-stuttering, PascalCase) | PASS |
| Code organization (`Calc.Core` boundary, one-way dependency flow) | PASS |
| Test quality (table-driven, non-vacuous assertions) | PASS |

**Branch A (review PASS trusted, spot-checked):** `management/reviews/P2-016-review.md`
iteration 2 has verdict PASS. Spot-checks performed independently in this verification pass:

1. **Error site:** `ParseUnitFactor`'s `Expect(TokenKind.RParen, "expected ')' to close unit
   group")` (`src/Calc.Core/Parsing/Parser.cs:1514`) — confirmed `Expect` raises `CalcError`
   with `ErrorKind.Parse` on a missing `)`; `ParseUnitAtom`'s unknown-unit path
   (`Parser.cs:1543-1551`) raises `ErrorKind.UnknownUnit` with a did-you-mean suggestion.
   Both use `CalcError`, never a bare exception.
2. **Public symbol:** no new public API surface was added (`ParseUnitFactor`,
   `AtUnitSeparator` are `private`); the pre-existing public `ParseUnitExpression()` entry
   point (used by `Calc.IO` for CSV unit columns) is unchanged in signature and still has its
   original XML doc comment — confirmed by reading the call-site list in the review's "Fresh
   Full Review" section and independently grepping `Parser.cs` for `public.*Unit`.
3. **Random test:** `ParseUnitAttachment_TwoLevelNestedParenGroup_DistributesDivisionAtEachLevel`
   (`tests/Calc.Core.Tests/ParserTests.cs:1318`) — re-ran in isolation (passes) and hand
   re-derived the dimension algebra for `1 m/(s*(kg/A))`: `m/(s*(kg/A)) = m*A/(s*kg)` →
   `m^+1, s^-1, kg^-1, A^+1`, matching the test's own assertions. Test exercises exactly what
   it claims.

Spot-check raised no issues; Branch A stands. Additionally independently re-verified (not
just re-reading the review): `git grep -n "NextTokenKind"` across tracked files returns no
matches (dead code fully removed); the `units.tsv` `mol` row's column values against the
file's documented header order; and all five `ParseUnitExpr` call sites route through the
same extended grammar with no special-casing.

## Commits

| Hash | Message |
|------|---------|
| `863693c` | docs(plan): add implementation plan for P2-016 |
| `d8beba4` | chore(task): mark P2-016 as planned |
| `9d09239` | chore(task): mark P2-016 as in_progress |
| `247765a` | test(units): add failing tests for mol unit and unit-group parens |
| `f695a56` | feat(units): add mol (amount-of-substance) to the built-in catalog |
| `ab70d6e` | feat(parser): accept parenthesized unit-expression groups |
| `d516ea3` | refactor(parser): extract AtUnitSeparator to dedupe continuation guard |
| `05f9e76` | docs(golden): add mol/ideal-gas-law golden examples; update spec+changelog |
| `be7bcbb` | chore(task): mark P2-016 as review |
| `6c35e00` | docs(review): add review with findings for P2-016 |
| `390597a` | test(parser): cover unclosed unit group and 2-level paren nesting |
| `f2f8834` | refactor(parser): remove duplicate NextTokenKind in favor of TokenKindAt |
| `b75209c` | docs(golden): align #=> comment markers in P2-016 example block |
| `b7614eb` | docs(review): add improvement report for P2-016 |
| `1641661` | docs(review): add passing review for P2-016 |

All commits reference P2-016 (via message/branch context), follow conventional commit
format, and show the TDD pattern (`test` → `feat` → `refactor` → `docs`) with each commit
building cleanly.

## Files Changed

| File | Action | Notes |
|------|--------|-------|
| `src/Calc.Core/Parsing/Parser.cs` | modified | `ParseUnitExpr`/new `ParseUnitFactor`/`AtUnitSeparator`/`TokenKindAt` |
| `src/Calc.Core/Units/units.tsv` | modified | new `# amount (SI base: mol)` row |
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | modified | `mol`/`amount` catalog assertions |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modified | `mol` resolution + SI-prefix assertions |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified | 5 paren-group parse/regression tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | `1 mol => kg` mismatch test |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | observable + behavior CLI tests, help-listing rows |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modified | `:units` mol/amount assertions |
| `docs/golden/examples.md` | modified | new ideal-gas-law golden block |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated | +4 golden rows |
| `calc-unified-spec.md` | modified | `unit_factor` grammar rule; `Amount: mol` category |
| `CHANGELOG.md` | modified | `[Unreleased]` entry |
| `management/tasks/P2-016.yaml`, `management/backlog.yaml` | modified | status transitions |
| `management/plans/P2-016-plan.md`, `-improved.md`, `management/reviews/P2-016-review.md` | added | pipeline artifacts |

## Issues Found
None.

## Recommendation
PASS — ready for PR. Per pipeline instructions, the PR is left open for the coordinator to
merge with the user directly.
