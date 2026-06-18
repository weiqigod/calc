# Code Review: P4-005

**Task:** CLI -f for .csv/.tsv/.json data files + shared-scope multi-file batch
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-005-cli-data-file-batch

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` + `ErrorKind` used throughout; central `ExitCodeFor` covers all exit-code mappings; `FileNotFound` from data files special-cased (no-colon form) to match spec observable, documented with inline comment; `IOException` for `.calc` read failures correctly maps to exit 4; no swallowed errors |
| Input Validation | PASS | `EvaluateJson` guards `IsNullOrWhiteSpace`; `RunBatch` handles all extension, existence, parse, and IO failure paths fail-fast; data file warnings go to stderr without affecting exit code |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields; no stuttering; XML doc comments on all public types and members including the new `EvaluateJson` |
| Code Organization | PASS | `Calc.Core` boundary preserved — `Session.EvaluateJson` is pure (no I/O); dependency flow `Cli → IO → Core` intact; `ExitCodeFor` collocated with its callers in `Program.cs`; `CombineForJson` is a small pure helper with no side effects |
| Correctness | PASS | `decimal` used throughout; `EvaluateProgramItems(env, out finalEnv)` clears `_warnings` before iteration so `_evaluator.Warnings` is correctly fresh on each `EvaluateJson` call; commit-on-success (`_environment = next`) mirrors `Evaluate`; undo stack pushed only when env changed; `FunctionValue` guard replicates `Interpreter.TryRunJson` exactly; JSON mode accumulates `.calc` texts and evaluates once for single-envelope (preserves `Cli_RunFile_JsonFormat_EmitsJsonEnvelopeExit0`) |
| Test Quality | PASS | All 6 task YAML behaviors covered by integration tests; both observable outputs exercised (distance-with-unit, file-not-found exit 4); `MultiFileWorkflowGoldenTests.cs` adds 4 hand-written spec §14 golden tests; `EvaluateJson` unit tests cover bare expression, prior-binding visibility + commit, parse error capture, empty input, let binding silent + committed, let binding with `showExpr`, and `FunctionValue` skip; regression tests confirm `-e`-only session path is byte-identical to the prior path |

## Test Coverage

- Coverage: 94.5% (min 80%)
- Missing coverage: The `IOException` defensive arm at `Program.cs` line 185 (permissions errors distinct from file-not-found) is not directly exercised by a test; this is an acceptable defensive-programming guard on a path that cannot be trivially triggered in integration tests.

## Summary

The implementation correctly replaces the stateless text-concatenation approach with a stateful `Session` model. `RunBatch` drives one shared session through each `-f` file in argument order, routing `.calc` files through `Session.Evaluate` (printed output + persisted bindings) and data files through `ScriptLoader.Load` (bindings only, no stdout). JSON mode accumulates `.calc` texts and evaluates them once via the new `Session.EvaluateJson`, preserving the single-envelope spec §10 contract. Issues resolved in prior iterations (file-not-found message format, `CombineForJson` side effect, task YAML status) are all confirmed fixed. The `ExitCodeFor` centralisation, `--help` update, CHANGELOG entry, and full golden/integration test suite all meet the Definition of Done.
