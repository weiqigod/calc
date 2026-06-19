# Code Review: P5-004

**Task:** Tab completion for functions, variables, units, REPL commands, and file paths
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-004-tab-completion

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Test Quality | `tests/Calc.Repl.Tests/CompleterTests.cs` | 192–211 | The plan's Step B explicitly specifies a `[Property]` (FsCheck) test for the invariant "every candidate starts with the queried prefix". The implementation delivers only a `[Theory][InlineData]` with 11 fixed prefixes. CLAUDE.md §Testing mandates FsCheck property tests "where an identity holds". This invariant — that filtered candidates all share the queried prefix — is exactly the kind of algebraic property FsCheck was introduced for. A fixed set of known-good prefixes is not a substitute. | Add a genuine `[Property]` test using FsCheck.Xunit: generate a random string prefix and assert `Assert.All(r.Candidates, c => c.StartsWith(prefix, StringComparison.Ordinal))`. See the Calc.Core.Tests pattern for reference. |
| 2 | Medium | Test Quality | `tests/Calc.Repl.Tests/CompleterTests.cs` | — | The `withUnit` branch of the unit-position heuristic (`IsUnitPosition`) is untested. The plan documents three unit-position triggers: a trailing numeric literal (`10 k`), the `=>` operator (`10 ft => m`), and the `withUnit` keyword. Tests exist for the first two, but there is no test case like `Complete("5 withUnit m", caret)` or `Complete("42 withUnit k", caret)` that exercises the `before.EndsWith("withUnit", ...)` path in `Completer.IsUnitPosition`. | Add one `[Theory]` or `[Fact]` that calls `Complete("5 withUnit k", 15)` (caret at end of `k`) and asserts `kg`/`km` are in the candidates. |
| 3 | Medium | Code Organization | `tests/Calc.IO.Tests/InMemoryFiles.cs` and `tests/Calc.Repl.Tests/TestHelpers.cs` | 1–64 | Two verbatim copies of `InMemoryFiles` are maintained in lock-step across two test projects. The plan acknowledges this as a known cost, but keeping them in sync is an ongoing maintenance liability. Any future changes to `IFileSystem` (new methods) must be applied in both places; a missed update will cause a build failure that could have been prevented. | Move `InMemoryFiles` to a shared test-helper assembly (`tests/Calc.TestHelpers/`) referenced by both test projects, eliminating the duplication. Alternatively, if that feels heavy, at minimum add a CI-level diff check that fails if the files diverge. (Low urgency for shipping, but a real quality issue.) |
| 4 | Low | Test Quality | `tests/Calc.Repl.Tests/CompleterTests.cs` | 161–169 | The path-completion test `Complete_Load_OffersMatchingPaths` uses loose assertions (`c.Any(x => x.Contains("RE"))`) rather than asserting on exact expected candidates. After adding `./README.calc` and `./REPORT.csv`, the test should assert both appear in the candidate list by exact value, mirroring the specificity of the other tests in this file. | Replace with `Assert.Contains("./README.calc", c)` and `Assert.Contains("./REPORT.csv", c)` (exact values, ordinal), matching the style of `Complete_Commands_Un_OffersUndoUnitsUnwatch`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No expected failures are left as bare exceptions. `Completer.Complete` is purely functional — it cannot fail. `FileSystem.EnumerateEntries` wraps IO in a catch that returns empty on error (correct). `InteractiveLineReader` degrades gracefully on `InvalidOperationException`. |
| Input Validation | PASS | `caret` is clamped to `[0, text.Length]`. Empty prefix is guarded (returns `None`). `null` is excluded by nullable reference types being enabled and no `!` suppressions. `InMemoryFiles.ReadAllText` throws `FileNotFoundException` on missing files (appropriate — test infrastructure should surface misuse). |
| Naming | PASS | All public symbols follow .NET conventions (`PascalCase`/`camelCase`). XML doc comments present on all public types and members. No stuttering. Interface `ILineReader` correctly prefixed. |
| Code Organization | PASS | `Calc.Core` has zero I/O: `Completer` lives in `Calc.Repl`, `IFileSystem` in `Calc.IO`. Dependency flow is respected. `LineBuffer` is pure/testable; `InteractiveLineReader` wraps the console-bound `ReadKey` loop with `LineBuffer` doing the heavy lifting. `IDisposable` resources (`ScriptCommands`) remain in `ReplEngine` unchanged. No unused usings or members visible in changed files. |
| Correctness | PASS | Context-detection logic is sound: command position (Context 1) correctly fires only when the active token is the first token, with no space between command start and caret; path position (Context 2) correctly gates to `:load`/`:watch`; unit position (Context 3) uses a backwards walk that handles integer and decimal literals; identifier position (Context 4) merges functions, constants, and live bindings de-duplicated. `LongestCommonPrefix` is correct — it mutates a `length` counter pairwise against all candidates (not just adjacent pairs). `FilterPrefix` deduplicates before returning. `LineBuffer.ApplyCompletion` removes the correct span. |
| Test Quality | FAIL | Two gaps: (1) Missing FsCheck `[Property]` test for the prefix-invariant (planned and documented in the plan, not delivered); (2) `withUnit` branch in `IsUnitPosition` has no test coverage. The loose assertion in the path-completion test is a minor quality issue (finding #4). Overall test count is high (158 in Calc.Repl.Tests) and the REPL integration tests are thorough. `InteractiveLineReader` is 0% covered, which is acceptable because it requires an interactive TTY — `LineBuffer` (100%) covers the pure editing logic and `ReadLineReader` (100%) covers the non-TTY path. |

## Test Coverage

- Overall CI coverage: **94.3%** (min 80%) — passes the gate.
- `InteractiveLineReader.cs`: **0%** (intentional — requires `Console.ReadKey`; the plan explicitly designates this the "thin untestable shell"; `LineBuffer` and `ReadLineReader` cover the testable logic).
- `Completer.cs`: **~99%** per Repl.Tests coverage report.
- `LineBuffer.cs`: **100%**.
- `ReadLineReader.cs`: **100%**.
- Missing coverage from gap: the `withUnit` branch of `IsUnitPosition` at `Completer.cs:162`.

## Summary

The implementation is architecturally sound: the `ILineReader` seam cleanly separates TTY-bound logic from testable logic; the `Completer` is pure and well-covered; all seven task behaviors are implemented and most are tested. The DoD is nearly complete — `:help` mentions Tab, command names are exported, the piped-input fallback works, and all behaviors have at least some test coverage.

Two issues prevent a PASS: the plan explicitly specified a FsCheck `[Property]` test for the all-candidates-start-with-prefix invariant and that was not delivered (a `[Theory]` was substituted), and the `withUnit` branch of the unit-position heuristic is untested. Both are straightforward to fix.
