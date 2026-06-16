# Code Review: P1-027

**Task:** CLI stdin piping as script, exit codes 0/2/3
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-027-cli-stdin-piping

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind` raised by `Interpreter.TryRun`; `RunSource` maps `ErrorKind.Parse` → exit 2, all other kinds → exit 3. The top-level `catch (Exception ex)` safety net is correctly reserved for programmer bugs. No bare exceptions for expected failures. |
| Input Validation | PASS | Empty stdin returns `""` → `Interpreter.TryRun("")` → empty output, exit 0 (locked by `Cli_PipedScript_EmptyStdin_PrintsNothingExit0`). Parse errors and runtime errors produce `CalcError` with `ErrorKind`, printed to stderr. `Console.In.ReadToEnd()` handles all valid stdin cases correctly. |
| Naming | PASS | `RunSource`, `RunStdinScript`, `EvaluateExpression`, `PrintHelp`, `RunRepl`, `Execute` all follow PascalCase for method names. Top-level statement methods are implicitly private to the program entry point; no public API surface. XML doc comments are not required for file-scoped entry-point methods (no public type). |
| Code Organization | PASS | All I/O (`Console.In.ReadToEnd()`) stays in `Calc.Cli`. `Calc.Core` is untouched. No new packages or csproj changes. Dependency flow `Cli → Repl → IO → Core` is preserved. `EvaluateExpression` correctly delegates to `RunSource`, creating a single source of truth for the 0/2/3 exit-code contract. |
| Correctness | PASS | `args.Length == 0` branch is guarded first (prevents IndexOutOfRange on `args[0]`). `Console.IsInputRedirected` correctly gates the piped-stdin path before falling back to the REPL. `--repl` flag is dispatched unconditionally before the no-args check, so it is never affected by `IsInputRedirected`. Help text does not advertise `-f` or `--continue` (correctly deferred to Phase 4). All 7 task behaviors are correctly implemented. |
| Test Quality | PASS | All 7 behaviors from the task YAML have dedicated integration tests. Error paths covered: parse error (exit 2), runtime error (exit 3), empty stdin (exit 0). Happy-path coverage: single expression, multi-line shared scope, multiple expressions one-per-line, `let` silence. `--repl` forcing confirmed. Help text documented. Tests use specific assertions on `ExitCode`, `Stdout.Trim()`, and `Stderr` contents. All tests pass. |

## Test Coverage
- Coverage: 95.4% (gate minimum: 80%)
- Missing coverage: None in changed files; coverage is well above the minimum.

## Summary

The implementation is clean, minimal, and correct. The refactor to extract `RunSource` as the shared 0/2/3 exit-code helper is a textbook behaviour-preserving refactor with zero blast radius on existing tests. The piped-stdin path (`RunStdinScript → RunSource`) is three lines, inherits all error handling from `Interpreter.TryRun`, and is locked by nine new integration tests covering all task behaviors. Module boundaries, help text accuracy, and spec compliance are all satisfied.
