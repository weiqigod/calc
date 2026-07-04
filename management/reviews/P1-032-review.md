# Code Review: P1-032

**Task:** Fix bound variables that share a name with a unit symbol breaking function-argument parsing
**Reviewer:** AI
**Date:** 2026-07-04
**Branch:** feature/P1-032-unit-symbol-variable-shadowing

## Verdict: PASS

## Findings

None.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No new error paths introduced; existing `CalcError` usage in `Parser.cs`/`Session.cs` untouched. No swallowed exceptions; `try/finally` blocks in `PushScope`/`PopScope` usage are for scope restoration, not error suppression. |
| Input Validation | PASS | New 3-arg `Parser` constructor accepts `IEnumerable<string>? knownBindings`, correctly nullable-typed and null-checked (`knownBindings is null ? ... : ...`), no null-forgiving operator. |
| Naming | PASS | `_boundNames`, `RecordBinding`, `PushScope`/`PopScope` follow `_camelCase`/`PascalCase` conventions; new public constructor has full XML doc comments including `<param>` tags; private helpers appropriately undocumented (XML docs required only for public members). |
| Code Organization | PASS | Change confined to `Calc.Core` (Parser, Session) — no I/O/console dependency introduced. Dependency flow unaffected. `_boundNames` is a mutable field consistent with existing `_pos`/`_inUnderscoreLambdaBody`/`_inComprehensionSource` idiom in the same class. Scope save/restore uses copy-on-enter/restore-on-exit, avoiding shared mutable state leaking across siblings. |
| Correctness | PASS | Verified against the real binary (see below) for all 5 task behaviors plus edge cases (function-param shadowing, lambda-param shadowing, `min` as both builtin and bound name, the documented comprehension-loop-variable limitation). `switch` in `RecordBinding` only needs to handle `LetBinding`/`FunctionDefinition` (a no-op default for other statement kinds is correct — not a CalcValue DU, so the "handle every variant" rule doesn't strictly apply, and the two binding-producing cases are exhaustively listed). |
| Test Quality | PASS | AST-shape tests (`ParserTests.cs`), end-to-end value tests (`EvaluatorTests.cs`), cross-line REPL/session test (`SessionTests.cs`), golden `#=>` rows, and CLI integration tests (`CliTests.cs`) all present. `[Theory]` used for the multi-case edge tests. All 5 task behaviors have a directly corresponding test at multiple layers (parser, evaluator, golden, CLI). Two edge-case tests (function-param and lambda-param shadowing) were added beyond the plan's minimum, going further than required. |

## Test Coverage
- Coverage: 94.6% (project-wide, min 80%)
- Missing coverage: none identified specific to this change; the one documented limitation (comprehension loop variables don't shadow within their own body) is explicitly out of scope per the plan, spec-consistent (§920's own "avoid naming variables after units" gotcha), and does not regress any existing behavior — manually verified it produces the same pre-existing error, not a new failure mode.

## Verification Performed
- `./scripts/ci-local.sh`: PASS (validate-tasks, reconcile-backlog, golden-freshness, build with 0 warnings, `dotnet test` — 3717 tests passed across 5 projects, coverage 94.6%, `dotnet format --verify-no-changes` clean, smoke suite PASS).
- Manually re-verified the task's observable and all 5 behaviors against the real built binary (`dotnet run --project src/Calc.Cli`), plus additional edge cases (function-param shadowing, lambda-param shadowing, `min` as both a unit and a bound name producing the expected shadow warning, and the documented comprehension-loop-variable limitation producing the pre-existing — not new — error).
- Confirmed all `new Parser(...)` call sites: `Session.cs`'s 3 sites now seed `_environment.BoundNames` (REPL/`--continue` cross-line continuity); `Interpreter.cs`'s 3 sites (used only by the bare-stdin script path and the golden-test harness) correctly need no change since they parse an entire multi-statement program in one `ParseProgram()` call, and `RecordBinding` already accumulates bindings within a single parse.
- Confirmed spec citation (§920, "Gotcha: if a variable named `km` or `h` is in scope, it shadows the unit within the lambda body") is accurate against `calc-unified-spec.md`.
- Confirmed `git diff main...HEAD` scope: `Parser.cs`, `Session.cs`, four test files, golden corpus (both `.md` and generated `.tsv`), `CHANGELOG.md`, and task/backlog YAML — all additive/expected, no unrelated changes.

## Summary
The implementation matches the plan closely and precisely: a parse-time `_boundNames` scope tracker makes `CanStartArgument`'s `Identifier` arm binding-aware, so a `let`-bound name that collides with a unit symbol (e.g. `A` = ampere) is treated as a function argument rather than a postfix unit attachment, implementing the spec's own §920 shadowing rule. The fix is minimal (one changed predicate, additive scope-tracking state), correctly composes with the orthogonal P1-028 argument-granularity fix in the same method family, and is exercised at every layer (parser AST shape, evaluator end-to-end values, golden corpus, CLI integration, and REPL cross-line continuity). All behaviors are tested, the documented out-of-scope limitation is genuinely non-regressive, and the full CI gate is green with no warnings, no format drift, and coverage well above the 80% floor.
