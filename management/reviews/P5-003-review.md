# Code Review: P5-003

**Task:** Help system: function signatures in --help, :help, and :info
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-003-help-function-signatures

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Error Handling | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 307 | `RenderSignature` uses `Info[name]` directly; an unknown name throws `KeyNotFoundException` instead of `InvalidOperationException` with a useful message. The XML doc documents the precondition ("must be a known built-in") but no guard is present. All current callers are safe (ReplCommands checks `TryGetInfo` first; `BuildCatalog` only passes keys from `Info`), but the inconsistency with `Apply()` — which explicitly throws `InvalidOperationException($"'{name}' is not a built-in function")` for programmer errors — makes the failure mode harder to diagnose if a future caller violates the contract. | Add a guard: `if (!Info.TryGetValue(name, out var entry)) throw new InvalidOperationException($"'{name}' is not a built-in (caller must check IsBuiltin first)"); var sig = entry.Signature;` — mirroring the pattern in `Apply()`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | One Low finding: `RenderSignature` throws `KeyNotFoundException` rather than `InvalidOperationException` for programmer-error (unknown name). All user-facing errors are correctly routed as `CalcError`. |
| Input Validation | PASS | All public methods that accept user input guard correctly; `TryGetInfo` → `RenderSignature` chain is safe. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, XML doc comments on all public types and members including the new `Signature` record, `BuiltinInfo` extensions, `RenderSignature`, `ClosestBuiltin`, and `Catalog`. |
| Code Organization | PASS | Module boundaries respected: `Calc.Core` is I/O-free; `ClosestBuiltin` wraps internal `StringDistance` into a public method so `Calc.Repl` never needs `InternalsVisibleTo`. Dependency flow upheld. `Catalog` is computed once (static init), appropriate for help-text generation. |
| Correctness | PASS | All 67 `Info` entries have `RequiredCount <= Parameters.Length`; all categories are covered by `CategoryOrder`; `BuildCatalog` preserves insertion order within a category; all 6 spec behaviors are correctly implemented; spec §9 example updated (Step 5). |
| Test Quality | PASS | All 6 behaviors covered by unit tests and integration tests. `EveryBuiltin_HasSignatureAndCategory` enforces the registry invariant at test time. `RenderSignature_Builtin_ProducesExpected` is a `[Theory]` covering required/optional/return-hint variants. Integration tests exercise the real binary for `--help` Functions section and piped `:info` session. A no-close-match test for `ClosestBuiltin` is present. |

## Test Coverage
- Coverage: 94.3% (well above 80% minimum)
- Missing coverage: `RenderSignature` with an unknown name (the programmer-error path that currently throws `KeyNotFoundException`; not tested because no test documents the expected exception type — adding the guard would also enable a test for this path).

## Summary
The implementation is complete, correct, and well-tested: all 6 spec behaviors pass, both observables work as specified, the spec §9 example is updated, and 94.3% test coverage is maintained. The single finding is a Low-severity inconsistency in `RenderSignature` — all internal callers are safe today, but the method throws `KeyNotFoundException` (not `InvalidOperationException`) for unknown names, diverging from the `Apply()` programmer-error convention. Fix the guard to match the established pattern before marking done.
