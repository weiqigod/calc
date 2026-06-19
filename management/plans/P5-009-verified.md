# Verification Report: P5-009

**Task:** Configuration file: load config.toml defaults for precision, notation, angle, history_size
**Verified by:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-009-config-toml
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3372 tests (112+179+390+2141+550), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | All 21 smoke checks passed |
| Coverage | 94.3% | Meets >= 80% threshold |

## Observable Output

```
# Observable 1: config deg + precision 6 -> sin(90)=1, prompt calc(deg, p=6)>
$ printf 'sin(90)\n:quit\n' | XDG_CONFIG_HOME=/tmp/calc-cfg dotnet run --project src/Calc.Cli -- --repl
calc(deg, p=6)> 1
calc(deg, p=6)>

# Observable 2: config precision 4 -> 1/3 = 0.3333
$ XDG_CONFIG_HOME=/tmp/calc-cfg dotnet run --project src/Calc.Cli -- -e "1/3"
0.3333
```

Expected:
- Prompt `calc(deg, p=6)>` and result `1` for `sin(90)` with deg+p=6 config
- `0.3333` for `1/3` with precision=4 config

Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | Config angle=deg → REPL default deg, sin(90)=1 | `Cli_Repl_ConfigDegP6_Sin90_PrintsOne_PromptShowsDegP6` | PASS |
| 2 | Config precision=4 → 4 sig digits in REPL/batch | `Cli_Batch_ConfigPrecision4_OneThird_Prints0p3333` | PASS |
| 3 | Config notation=scientific → scientific output | `Cli_ConfigScientific_Batch_UsesScientific` | PASS |
| 4 | CLI flag overrides config (flag wins) | `Cli_FlagOverridesConfig_Precision8_Wins` | PASS |
| 5 | No config.toml → defaults apply, no warning | `Cli_NoConfig_DefaultsApply_NoWarning` | PASS |
| 6 | Syntax error config → Warning[config] on stderr, still runs | `Cli_MalformedConfig_WarnsOnStderr_StillRuns` | PASS |
| 7 | Out-of-range value → Warning[config], default used | `Cli_PrecisionZeroInConfig_Rejected_WarnsDefaultUsed` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | dotnet test: 3372 passed, 0 failed | PASS |
| 2 | Observable output works as specified | sin(90)→1 with deg+p=6 config; 1/3→0.3333 with p=4 | PASS |
| 3 | Test coverage >= 80% | 94.3% overall; ConfigLoader 93.98% line / 95.45% branch | PASS |
| 4 | No build warnings or analyzer errors | dotnet build: 0 warnings, 0 errors | PASS |
| 5 | --help documents config.toml path and recognised keys | `Cli_Help_DocumentsConfigToml` integration test | PASS |
| 6 | Golden/fixture test for precision + angle | `Config_DegPrecision6_Sin90_IsOne`, `Config_Precision4_OneThird_Is0p3333` in ConfigGoldenTests.cs | PASS |
| 7 | Integration test with XDG_CONFIG_HOME fixture | 9 integration tests in CliTests.cs using per-test temp dirs | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — `ConfigLoader` never throws; IO exceptions → Empty; parse error → one CalcWarning; per-key schema errors → one CalcWarning each |
| Input validation | PASS — precision uses `long` range [1,999] before int cast; history_size [1,1_000_000]; case-sensitive enum matching |
| Naming conventions | PASS — PascalCase types/members, camelCase locals, _camelCase private fields; XML doc comments on all public symbols |
| Code organization | PASS — `Calc.Core` has zero I/O; `ConfigLoader`/`ConfigResult` in `Calc.IO`; Tommy pinned only in `Calc.IO.csproj`; dependency flow respected |
| Value types / immutability | PASS — `ConfigResult` is a sealed record with init-only fields; `IReadOnlyList<CalcWarning>` for warnings |
| Correctness | PASS — precedence flags>config>defaults via nullable `*Opt` accumulators; `Session.Evaluate(string)` uses `Settings.Notation`; double-load eliminated |
| Test quality | PASS — 28 ConfigLoader unit tests, 10 golden tests, 9 integration tests covering all 7 behaviors |

Branch A: "Review PASS trusted, spot-check clean" — reviewed file `src/Calc.IO/ConfigLoader.cs` for CalcWarning usage (confirmed structured type), XML docs (present on all 5 public members), and `Calc.Core` I/O boundary (no I/O in Core source files).

## Commits

| Hash | Message |
|------|---------|
| a05e35a | docs(plan): add implementation plan for P5-009 |
| 1618b60 | chore(task): mark P5-009 as planned |
| b949f49 | chore(task): mark P5-009 as in_progress |
| 107a4ca | test(types): add failing tests for CalcSettings Notation and HistorySize |
| 156e735 | feat(types): add Notation and HistorySize fields to CalcSettings |
| 369ea16 | test(eval): add failing test for Settings.Notation in no-arg Evaluate |
| 1518002 | feat(eval): no-arg Session.Evaluate uses Settings.Notation |
| b66a3f8 | feat(io): add Tommy TOML package to Calc.IO |
| c515932 | test(io): add failing tests for ConfigLoader and ConfigResult |
| ec22d24 | feat(io): implement ConfigResult and ConfigLoader with TOML parsing |
| 7c6143f | test(repl): add failing test for ReplEngine seeded CalcSettings ctor |
| 9a5b6c0 | feat(repl): add CalcSettings ctor overload to ReplEngine and seed session |
| a08fcfd | feat(cli): wire config loading and precedence flags>config>defaults |
| 9baea21 | feat(cli): docs, fixture, golden tests, integration tests for config.toml |
| 728115c | docs(plan): update plan with deviation (Tommy vs Tomlet) |
| 05d2380 | chore(task): mark P5-009 as review |
| 4a98822 | fix(config): use CalcWarning for ConfigResult.Warnings, not pre-formatted strings |
| 52bf66a | fix(cli): eliminate double config load on ParseArgs fall-through to REPL |
| 7a2b876 | fix(tests): wire Load_FixtureFile_MapsValues to the actual checked-in fixture |
| ba67409 | fix(config): use long range check for precision to prevent Int32 overflow |
| b29e471 | test(config): add notation and angle wrong-type/wrong-case rejection tests |
| c229ac8 | docs(review): add passing review for P5-009 |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Evaluation/CalcSettings.cs` | modified — added `Notation` and `HistorySize` fields |
| `src/Calc.Core/Evaluation/Session.cs` | modified — no-arg Evaluate uses Settings.Notation |
| `src/Calc.IO/Calc.IO.csproj` | modified — Tommy NuGet package |
| `src/Calc.IO/ConfigResult.cs` | created |
| `src/Calc.IO/ConfigLoader.cs` | created |
| `src/Calc.Repl/ReplEngine.cs` | modified — CalcSettings ctor overload |
| `src/Calc.Cli/Program.cs` | modified — nullable flag accumulators, config loading, precedence, warnings |
| `testdata/config-fixture/calc/config.toml` | created |
| `tests/Calc.Core.Tests/CalcSettingsTests.cs` | modified |
| `tests/Calc.Core.Tests/SessionTests.cs` | modified |
| `tests/Calc.IO.Tests/ConfigLoaderTests.cs` | created |
| `tests/Calc.IO.Tests/Calc.IO.Tests.csproj` | modified — fixture copy |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modified |
| `tests/Calc.Golden.Tests/ConfigGoldenTests.cs` | created |
| `tests/Calc.Golden.Tests/CalcRunner.cs` | modified — Notation seeding |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — env-aware launch, 9 new tests |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge. All 7 behaviors verified by integration tests. Both observables confirmed. CI gate green. Coverage 94.3%. Review PASS (3 improvement iterations resolved all findings).
