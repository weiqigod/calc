# Code Review: P4-011

**Task:** --timeout flag, exit codes 4/5/130, and cross-cutting IO error audit
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-011-timeout-exit-codes-io-audit
**Iteration:** 2 (post-improvement)

## Verdict: PASS

## Findings

No new findings. All five findings from iteration 1 were resolved and verified:

| # | Original Severity | Finding | Resolution Verified |
|---|-------------------|---------|---------------------|
| 1 | High | Missing CHANGELOG entry | CHANGELOG.md now contains a comprehensive P4-011 bullet covering `--timeout`, `ErrorKind.Timeout`, SIGINT→130, and the `ErrorFormatter` space-vs-colon unification. ✓ |
| 2 | Medium | `RunSource()` used hardcoded `error.Kind == ErrorKind.Parse ? 2 : 3` instead of `ExitCodeFor()` | `RunSource` (line 530) now calls `ExitCodeFor(error.Kind)` with a correctly updated doc-comment. ✓ |
| 3 | Medium | `sigintRequested` flag not volatile — data race | Handler uses `Volatile.Write(ref sigintRequested, true)`; both read sites in `RunBatch` use `Volatile.Read(ref sigintRequested)`. ✓ |
| 4 | Low | `--timeout` with piped stdin (no `-e`/`-f`) silently ignored | Dispatch condition (Program.cs line 52) routes through `RunBatch` when `TimeoutMs is not null && Console.IsInputRedirected`; `TrailingSource` (line 480) also guards for this case so piped stdin is consumed as the trailing source. Two-edit fix is sound — neither edit alone would work. ✓ |
| 5 | Low | Behavior 5 missing piped-stdin `load` path test | `Cli_PipedScript_LoadCall_IoErrorExit4` (line 3451) pipes `load "MISSING"` via stdin and asserts exit 4 + `Error[(unsupported-format|file-not-found)]`. ✓ |

No regression introduced by any of the fixes.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError(Timeout)` raised at every seam (Evaluator, Interpreter, Session.Evaluate, Session.EvaluateJson); `OperationCanceledException` never escapes Core; SIGINT 130 / timeout 5 discrimination is correct via `Volatile`-guarded flag. |
| Input Validation | PASS | `--timeout 0`, negatives, and non-integers all exit 2 with the expected message; missing `--timeout` arg handled. |
| Naming | PASS | PascalCase types/members, camelCase locals; XML doc comments on all public additions. |
| Code Organization | PASS | Core boundary respected; `WithCancellation` returns a per-call copy; token never persisted onto shared `_evaluator`. `EvaluateContinue` and `EvaluateJsonContinue` stop immediately on `Timeout` (not collected). |
| Correctness | PASS | `RunSource` exit-code inconsistency fixed; `sigintRequested` volatile barriers in place; `--timeout` + piped-stdin correctly routed through batch path. |
| Test Quality | PASS | Piped-stdin `load` entry-point coverage added; `Cli_PipedStdin_WithTimeout_*` tests cover the routing fix; golden tests lock all four spec §11 IO error strings and the `ErrorKind.Timeout` rendering. |

## Test Coverage
- Coverage: 94.3% (above 80% minimum)
- Missing coverage: none identified

## Special Audit: Iteration-1 Fix Correctness

### Fix #4 (TrailingSource / RunBatch piped-stdin routing)
The two-edit fix is correct and non-regressive:
- **Dispatch guard** (Program.cs line 52-55): `(request.Continue || request.TimeoutMs is not null) && Console.IsInputRedirected` routes the path through `RunBatch` so the CTS is created and the SIGINT handler wired before any evaluation.
- **TrailingSource guard** (Program.cs line 478-483): `(req.Continue || req.TimeoutMs is not null) && req.Expr is null` ensures bare piped stdin is consumed as the trailing source in the `RunBatch` body when `Files.Count == 0` and `Expr == null`.
- Without both edits: dispatch alone enters `RunBatch` but `TrailingSource` returns null (no trailing source, no files) → exits 0 silently. Both edits are required and each is independently coherent.

### Fix #2 + Fix #5 interaction
The piped-stdin consistency test (`Cli_PipedScript_LoadCall_IoErrorExit4`) served as the TDD regression guard for Fix #2: it confirmed exit 3 on the old hardcoded mapping and green on `ExitCodeFor`. The test correctly accepts either `unsupported-format` or `file-not-found` since the bare-stdin path (no import resolver) raises `UnsupportedFormat` today and this is a valid IO-family kind.

### Fix #3 memory model analysis
`Volatile.Write` in the handler + `Volatile.Read` at read sites is the correct pattern for a one-way latch. The subsequent `cts.Cancel()` in the handler also creates a memory fence, but the explicit `Volatile` barriers make the guarantee independent of that implementation detail — correct on any conforming .NET runtime.

## Summary

The implementation is architecturally sound and all five iteration-1 findings are fully resolved without introducing regressions. The cancellation threading is correct end-to-end, the `ErrorFormatter` fix is consistent across all IO error surfaces, the `--timeout` piped-stdin routing fix is complete and tested, and the cross-cutting exit-code contract is uniformly applied through `ExitCodeFor` on all paths including `RunSource`.
