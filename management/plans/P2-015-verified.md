# Verification Report: P2-015

**Task:** Preserve unit and unit-mismatch checking when a NaN operand appears in binary arithmetic
**Verified by:** AI
**Date:** 2026-07-05
**Branch:** feature/P2-015-nan-unit-preservation
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet build` | PASS | 0 warnings, 0 errors |
| `dotnet test` | PASS | 3,878 tests (181 Repl + 460 Golden + 2,413 Core + 187 IO + 637 Integration), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 22/22 |
| `python3 scripts/gen-golden.py --check` | PASS | 348 golden examples, fresh |
| Coverage | 94.7% (line, project-wide) | Meets >= 80% threshold |
| `./scripts/ci-local.sh` (authoritative gate) | PASS | All sub-gates green |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "NaN m + 5 m"
NaN m

$ dotnet run --project src/Calc.Cli -- -e "NaN m + 5 s"; echo "exit: $?"
Error[unit-mismatch] at col 7: cannot add length [L] and time [T]
  NaN m + 5 s
        ^
  hint: convert compatible units before adding
exit: 3

$ dotnet run --project src/Calc.Cli -- -e "NaN * 5 m"
NaN m

$ dotnet run --project src/Calc.Cli -- -e "NaN m + 5 m" --format json
{"results":[{"expr":"NaN m + 5 m","value":"NaN","unit":"m"}],"precision":12,"angle":"rad","errors":[]}
```

Expected (task YAML `observable`): `NaN m + 5 m` prints `NaN m` (previously printed bare `NaN`).
Result: MATCH.

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | `NaN m + 5 m` → `NaN m` (spec §12 line 1510) | `Eval_NaNWithUnit_PreservesUnit` (EvaluatorTests.cs), `Cli_NaNUnit_TextFormat_PrintsUnit` (CliTests.cs), golden `#=>` rows in `docs/golden/examples.md` | PASS |
| 2 | `NaN m + 5 s` (incompatible dims) → `CalcError` `ErrorKind.UnitMismatch`, not bare `NaN` | `Eval_NaNIncompatibleUnits_RaisesUnitMismatch` (EvaluatorTests.cs), `Golden_NaNIncompatibleUnits_RaisesUnitMismatch` (NaNUnitGoldenTests.cs), `Cli_NaNIncompatibleUnits_WritesStderrExit3` (CliTests.cs) | PASS |
| 3 | `NaN * 5 m` → `NaN m` | `Eval_NaNWithUnit_PreservesUnit` (`[InlineData("NaN * 5 m", "NaN m")]`) | PASS |
| 4 | `--format json` on `NaN m + 5 m` includes `"unit":"m"` | `Golden_NaNUnit_JsonIncludesUnitKey` (NaNUnitGoldenTests.cs), `Cli_NaNUnit_JsonFormat_EmitsUnitKey` (CliTests.cs) | PASS |

Targeted filter run (`dotnet test --filter "FullyQualifiedName~Eval_NaNWithUnit_PreservesUnit|...|NaNUnitGoldenTests"`) confirmed 17/17 matching tests pass (2 Golden, 12 Core, 3 Integration) with zero failures.

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test` — 3,878 passed, 0 failed | PASS |
| 2 | Observable output works as specified | `NaN m + 5 m` → `NaN m` confirmed against built binary | PASS |
| 3 | Test coverage >= 80% | 94.7% line coverage (ci-local.sh) | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` — 0 Warning(s), 0 Error(s) | PASS |
| 5 | Golden test added for `NaN <unit> + <value> <unit>` and incompatible-unit case | `docs/golden/examples.md` NaN-unit rows + `NaNUnitGoldenTests.Golden_NaNIncompatibleUnits_RaisesUnitMismatch` | PASS |
| 6 | Integration test exercises the real binary including `--format json` | `CliTests.Cli_NaNUnit_TextFormat_PrintsUnit`, `Cli_NaNUnit_JsonFormat_EmitsUnitKey`, `Cli_NaNIncompatibleUnits_WritesStderrExit3` | PASS |

## Code Review

Branch A (trusted PASS review, spot-checked). `management/reviews/P2-015-review.md` iteration 2 verdict: **PASS**, following a Critical finding in iteration 1 (Pow arm of `CombineNaNUnit` dropping the exponent-dimensionless check for a unit-bearing NaN exponent) fixed in commit `5d5aeb7` and independently re-verified by the reviewer with a fresh full-pass audit (checked Div/Mul for the same bug class, Sites 2/3 parity, the additive one-null shortcut, and the golden corpus diff).

Spot-check performed independently during this verification pass:
1. **Error site** — read `UnitArithmetic.CombinePower` (`src/Calc.Core/Units/UnitArithmetic.cs:178-198`) directly: confirmed the `exponentUnit is not null` check (throwing `CalcError(ErrorKind.UnitMismatch, ..., hint: "use a plain number as the exponent")`) runs unconditionally *before* `exponentValue` is read — the dummy `0m` passed by `PowNaNUnit` for a NaN exponent is provably inert whenever the exponent carries a unit, matching the review's claim exactly.
2. **Public symbol / helper naming** — `CombineNaNUnit`, `AdditiveNaNUnit`, `MultiplicativeNaNUnit`, `PowNaNUnit` (`Evaluator.cs:1910-1988`) are private helpers with regular (non-XML-doc) comments, which is correct per the C# standard (XML doc comments required only on public symbols; these are private).
3. **Test claim check** — read `Eval_NaNPowUnitBearingExponent_RaisesUnitMismatch` (`EvaluatorTests.cs:983-990`): it asserts `Assert.Throws<CalcError>`, `ErrorKind.UnitMismatch`, and a "dimensionless" message substring for `5 ^ NaN m`, `5 ^ NaN kg`, `NaN ^ (2 m)` — genuinely exercises the fixed behavior, not merely "no exception."

No issues found; review verdict stands.

| Check | Status |
|-------|--------|
| Error handling (`CalcError` + `ErrorKind.UnitMismatch`) | PASS |
| Naming conventions | PASS |
| Code organization (`Calc.Core` I/O boundary respected) | PASS |
| Test quality (table-driven, golden, integration) | PASS |

## Commits

| Hash | Message |
|------|---------|
| d18f803 | docs(plan): add implementation plan for P2-015 |
| 4a51eff | chore(task): mark P2-015 as planned |
| acf00e3 | chore(task): mark P2-015 as in_progress |
| 11864de | test(eval): add failing tests for NaN unit preservation in scalar arithmetic |
| 7812a56 | feat(eval): preserve unit through NaN in scalar binary arithmetic |
| 703c759 | refactor(eval): fix switch-expression indentation in CombineNaNUnit |
| 4c3b612 | test(eval): lock container unit survives NaN vector element |
| f6f374c | feat(eval): propagate element unit for NaN in vector/matrix helpers |
| 6c32362 | test(eval): add golden corpus entries for NaN unit preservation |
| 5275ede | test(cli): add integration tests for NaN unit preservation |
| cd01898 | chore(task): mark P2-015 as review |
| f79047b | docs(review): add review with findings for P2-015 |
| 5d5aeb7 | fix(eval): raise UnitMismatch for a unit-bearing NaN exponent in Pow |
| a73cc74 | docs(review): add improvement report for P2-015 |
| 7d68a26 | docs(review): add passing review for P2-015 |

TDD pattern confirmed: `test(...)` commits (11864de, 4c3b612) precede their corresponding `feat(...)` commits (7812a56, f6f374c). Conventional commit format used throughout.

## Files Changed

| File | Action | Lines +/- |
|------|--------|-----------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified | +98/-x (net; includes new `CombineNaNUnit`/`AdditiveNaNUnit`/`MultiplicativeNaNUnit`/`PowNaNUnit` helpers) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | +76 |
| `tests/Calc.Golden.Tests/NaNUnitGoldenTests.cs` | created | +24 |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified (generated) | 414 lines churned (4 new rows; rest is line-reference shift, verified zero value changes by the reviewer's diff script) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | +29 |
| `docs/golden/examples.md` | modified | +4 new `#=>` rows in the NaN semantics fence |

## Issues Found
None.

## Recommendation
PASS — ready for PR.
