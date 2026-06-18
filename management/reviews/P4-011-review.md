# Code Review: P4-011

**Task:** --timeout flag, exit codes 4/5/130, and cross-cutting IO error audit
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-011-timeout-exit-codes-io-audit

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | High | Completeness (DoD) | `CHANGELOG.md` | — | CHANGELOG.md has no entry for P4-011. The task DoD explicitly lists "CHANGELOG.md updated" as a required item. No mention of `--timeout`, SIGINT (130), the no-colon formatter fix, or the IO-error consolidation audit. | Add a `### Added` bullet for P4-011 covering: `--timeout MS` flag (exit 5 on expiry), SIGINT → exit 130, `ErrorKind.Timeout`, and the `ErrorFormatter` space-vs-colon fix that unifies all None-span IO errors. |
| 2 | Medium | Correctness | `src/Calc.Cli/Program.cs` | 516–522 | `RunSource()` (the bare-stdin-no-files path invoked by `RunStdinScript()`) uses a hand-coded `error.Kind == ErrorKind.Parse ? 2 : 3` instead of the shared `ExitCodeFor()`. If a `Timeout` `CalcError` ever reached this path it would exit 3 instead of 5; if a future IO-kind error reached it (e.g. from a `load` inside the piped script), it would also exit 3 instead of 4. The comment on `RunSource` says "maps to 0/2/3" which documents the deviation, but it is inconsistent with the established `ExitCodeFor` contract that all other paths honour. | Replace `error.Kind == ErrorKind.Parse ? 2 : 3` with `ExitCodeFor(error.Kind)`. The bare-stdin path with no files and no `--timeout` cannot currently trigger Timeout or IO exits, but the contract should be consistent for future robustness. |
| 3 | Medium | Correctness | `src/Calc.Cli/Program.cs` | 245–250 | `sigintRequested` is a captured `bool` local written by the `Console.CancelKeyPress` handler (which fires on a different thread) and read on the main thread. It is not declared `volatile` and no memory barrier (`Volatile.Read`, `Interlocked`, or `Thread.MemoryBarrier`) protects the read. Under the C# memory model this is technically a data race: the main thread is not guaranteed to observe the signal handler's write. In practice the risk is low because `cts.Cancel()` (called immediately after) creates an internal memory fence that propagates the write before the token is observed, but reliance on this is fragile. | Declare the flag as a captured reference via `bool[]` (e.g. `var sigintFlags = new bool[1]`) and access `sigintFlags[0]`, OR use `volatile bool sigintRequested` at a field level; the simplest fix is `Volatile.Write(ref sigintRequested, true)` in the handler and `Volatile.Read(ref sigintRequested)` at the read site. |
| 4 | Low | Correctness | `src/Calc.Cli/Program.cs` | 56 | When `--timeout` is given but no `-e` and no `-f`, and stdin is redirected, the code falls through to `RunStdinScript()` which calls `RunSource()` without a cancellation token — the timeout flag is silently ignored. The plan acknowledges this ("`--timeout` applies to the batch path only; REPL plumbing is not in scope"), but there is no guard or user-visible warning. A user running `echo "reduce ... [1..1000000]" | calc --timeout 1` would not get a timeout. | Either: (a) route this specific path through `RunBatch` (which threads the token), or (b) emit a warning to stderr (`Warning: --timeout is not supported for bare piped stdin with no -f files; ignoring`). Option (a) is cleaner and matches spec intent. If the plan's decision to leave this out-of-scope is intentional, document it in the `--help` text. Currently `--help` says "--timeout bounds non-interactive -e / -f / piped evaluation" which implies it SHOULD work with piped evaluation. |
| 5 | Low | Test Coverage | `tests/Calc.Integration.Tests/CliTests.cs` | 3388–3416 | Behavior 5 ("consistent across all entry points") requires testing the piped-stdin `load "MISSING"` path as well as `-f MISSING`. The two P4-011 integration tests (`Cli_DataImportError_FileNotFound_Exit4` and `Cli_DataImportError_UnsupportedFormat_Exit4`) only exercise the `-f FILE` path. The piped-stdin `load` path through `RunSessionText` → `Session.Evaluate` → `EvaluateLoad` → `ScriptLoader` is not exercised. | Add a test that pipes `load "/tmp/does-not-exist-${uuid}.csv"` to `calc` via stdin (using `RunCliWithStdin`) and asserts exit 4 and `Error[file-not-found]` with no colon. This closes behavior 5's "in-script load" and "piped stdin" entries. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError(Timeout)` is raised at every seam (Evaluator, Interpreter, Session); `OperationCanceledException` is never exposed to users; SIGINT 130 / timeout 5 discrimination is correct. |
| Input Validation | PASS | `--timeout 0`, negatives, and non-integers all exit 2 with the expected message. `--timeout` with no trailing arg handled. |
| Naming | PASS | PascalCase types/members, camelCase locals; XML docs on all public additions. |
| Code Organization | PASS | Core boundary respected; token never persisted on shared `_evaluator`; `WithCancellation` creates a per-call copy. |
| Correctness | FAIL | Finding #2 (`RunSource` exit-code inconsistency) and #3 (non-volatile SIGINT flag). |
| Test Quality | FAIL | Finding #5 (missing piped-stdin entry-point coverage for behavior 5). |

## Test Coverage
- Coverage: 94.3% (above 80% minimum)
- Missing coverage: piped-stdin `load "MISSING"` path for behavior 5 consistency assertion.

## Special Audit: ErrorFormatter.Format change (space vs colon for SourceSpan.None)

The change is consistent: `span.Line == 0 ? " " : ": "` fires only when `Line == 0` (the `SourceSpan.None` sentinel). All location-present errors (parse errors, CSV-parse row errors, JSON-parse line errors) continue to get the colon. The `Golden_NoneSpan_NoColonAfterKindTag` and `Format_NoLocation_OmitsColon` tests lock this. The `Format_WithLocation_KeepsColon` test locks the positive case. No non-file errors use `SourceSpan.None` in normal flow, so no non-file error messages were silently changed. The formatter is the single source of truth and is now consistent across all entry points.

## Special Audit: Cancellation correctness

The cancellation token is never persisted onto the shared `_evaluator` in Session: `_evaluator.WithCancellation(cancellation)` returns a copy used only for that call. The persistent `_environment` and `_evaluator` are unaffected. Under `--continue`, a `Timeout` stops the batch immediately (not collected-and-continued) via the `err.Kind == ErrorKind.Timeout` early-return in `EvaluateContinue` and `EvaluateJsonContinue`. `OperationCanceledException` is caught at every Session/Interpreter seam before it can leak as `Error[runtime]`. The `Execute` function in Program.cs has a belt-and-suspenders `catch (OperationCanceledException)` before the generic `catch (Exception)`. Fast expressions with a live (not yet fired) token complete normally.

## Summary

The implementation is architecturally sound: the cancellation threading is correct, the `ErrorFormatter` fix is consistent across all error surfaces, and the SIGINT/timeout discrimination logic is implemented correctly. The primary DoD failure is the missing CHANGELOG entry (a required deliverable). Medium findings are: (1) `RunSource` bypasses `ExitCodeFor` creating a latent inconsistency, and (2) `sigintRequested` should use `volatile` or a memory barrier for correctness. Low findings cover a scoping edge case and a missing test for one entry point in behavior 5.
