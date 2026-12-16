# CLAUDE.md

## Hard Rules

- **Never take an action that may incur real-world cost (cloud spend, API charges, paid service usage) without explicit user approval.**
- **Never commit to `main`.** All development happens on feature branches (see Git Workflow).

## Project Overview

**calc** is a command-line calculator for engineers, scientists, and professionals — REPL and batch modes, F#-inspired `let` bindings, type-safe units with dimensional checking, and structured (text/JSON) output composable with Unix pipelines.

**One codebase:** a .NET 11 / C# 15 solution distributed as a single self-contained NativeAOT binary (`calc`; install under an alternate name such as `cmdcalc` on Windows to avoid colliding with `C:\Windows\System32\calc.exe`). There is no backend or network component — calc is self-contained and offline by design.

**Current Status:** v2.0 implemented. All 112 v1 backlog tasks (`P1`–`P5`) are complete, plus v2 phases (scientific math, calculus/ODEs, linear algebra/FFT, pipelines/records/closures, CODATA `phys.*`, Braille/SVG plotting, forward-mode autodiff, `±` uncertainty propagation, HTML/Markdown presentation notebooks, `Calc.Lsp`, and the zero-dependency VS Code extension under `editors/vscode/`).

## Key Documentation

- **`calc-unified-spec.md`** — the authoritative v1 product specification (what calc does: syntax, semantics, behaviour, examples). Authoritative for *behaviour*.
- **`calc-engineering-design.md`** — the engineering design (how to build it: types, parser strategy, module boundaries, algorithms). Authoritative for *implementation strategy*. If the two disagree on behaviour, the product spec wins.
- **`docs/AGENT_GUIDE.md`** — concise, verified language & CLI reference for AI agents using `calc` over Python.
- **`docs/USER_GUIDE.md`** — example-driven user guide.
- **`docs/ROADMAP_V2.md`** — v2.0 feature phases (`P6`–`P12`) and vertical-slice architecture.
- **`docs/PERFORMANCE.md`** — measured NativeAOT and Release DLL benchmarks.
- **`docs/DEVELOPMENT_PHILOSOPHY.md`** — always-runnable, vertical slices, the completeness contract.
- **`docs/TECH_CHOICES.md`** — language, tooling, and convention choices.
- **`docs/WORKFLOW_TEMPLATE.md`** — reference walkthrough of the task-managed workflow.

## Development Philosophy

### Test-Driven Development (Mandatory)

**All development MUST follow TDD. No exceptions.**

1. **RED**: Write a failing test first that defines expected behaviour.
2. **GREEN**: Write the minimum code to make the test pass.
3. **REFACTOR**: Improve code quality while keeping tests green.

**Never write implementation code without a failing test first.**

### Vertical Slice Approach

**Every task delivers observable, runnable output.** Tasks are organized by capability (what the user can compute), not by technical layer. A slice cuts thinly through lexer → parser → evaluator → formatter and ends at something you can run — `calc -e "..."` producing a specific result.

### Always Runnable

At every commit on `main`, the binary must build cleanly, start without errors, and do what its help text claims. Features not yet built are **invisible** — no flags, commands, or syntax that exist but fail. See `docs/DEVELOPMENT_PHILOSOPHY.md`.

### Completeness Contract

Every slice is complete before moving on: input to output, error handling included (the sad path ships with the happy path), help/REPL text updated, and at least one integration test that exercises the real binary.

## C# / .NET Development Standards

### Numeric and Value Model
- `decimal` is the primary numeric type (28–29 digits, exact base-10). Do **not** prototype with `double` — precision behaviour differs and tests won't transfer. The `--float64` engine is a separate, deliberate path.
- Runtime values are an **immutable discriminated union**: a sealed `record` hierarchy under `CalcValue` (`ScalarValue`, `IntegerValue`, `BooleanValue`, `ComplexValue`, `VectorValue`, `MatrixValue`, `NaNValue`, `StringValue`, `RecordValue`, `FunctionValue`, `DualValue`, `UncertainValue`, `PlotValue`). Keep `IntegerValue` distinct from `ScalarValue` (see engineering §2.1).
- Immutability everywhere: `init`-only properties, `ImmutableArray<T>` for collections. This keeps the environment snapshot-able for `:undo`.

### Error Handling
- User-facing failures are signalled with `CalcError` (carries `ErrorKind`, `SourceSpan`, optional `Hint`/`Suggestion`) — never a bare `Exception` or a returned sentinel value. The `ErrorKind` enum is the canonical list of failure modes (parse, runtime, unit-mismatch, undefined, arity, division-by-zero, overflow, domain, …).
- Reserve plain exceptions (`InvalidOperationException`, `ArgumentException`) for **programmer bugs** that must never reach a user — impossible states, broken invariants.
- Never swallow an error. Add context that says *where*, not just *what*. Compute did-you-mean suggestions (Levenshtein ≤ 2) for undefined names and units.

### Pattern Matching and Dispatch
- Use `switch` expressions over the `CalcValue` DU. Handle **every** variant — an unhandled variant is a bug, not a default case to paper over.
- Prefer pattern matching to `is`/cast chains.

### Naming and Surface
- Follow .NET conventions: `PascalCase` for types/members, `camelCase` for locals/parameters, `_camelCase` for private fields.
- No stuttering or redundant qualifiers (`Parser.Config`, not `Parser.ParserConfig`); the namespace already qualifies.
- XML doc comments (`///`) on all public types and members.
- Nullable reference types are **enabled**; do not silence with `!` (null-forgiving) without a one-line justification.

### Concurrency and Cancellation
- The `--timeout` path uses `CancellationToken` threaded through evaluation — the .NET analog of cancellation; no shared mutable state.

### Code Organization (from engineering §1)
- `Calc.Core` has **zero** I/O, console, or filesystem dependencies — it must be testable in isolation and embeddable (editor plugins, WASM). This boundary is load-bearing; do not breach it.
- Module boundaries: `Calc.Core` (`Lexing`, `Parsing`, `Ast`, `Types`, `Evaluation`, `Units`, `Functions`, `Numerics`, `Plotting`, `Presentation`, `Errors`) → `Calc.IO` (CSV/JSON/script/config/SVG I/O) → `Calc.Repl` + `Calc.Lsp` → `Calc.Cli` (entry point only), plus zero-dependency VS Code extension in `editors/vscode/`.
- Dependency flow is strictly one-way: `Calc.Cli → Calc.Repl / Calc.Lsp → Calc.IO → Calc.Core`.

### Dependencies
- Standard library first; NativeAOT-compatible everywhere. `Calc.Core`, `Calc.Repl`, `Calc.Lsp`, and `Calc.Cli` have **zero** external NuGet dependencies; `Calc.IO` uses only `Tommy` for `config.toml`; tests use `xunit`, `FsCheck.Xunit`, and `coverlet.collector`. All numerical linear algebra, calculus, ODE, FFT, autodiff, and plotting routines are pure C#.

### Testing (xUnit + FsCheck)
- Framework: **xUnit** (decided over NUnit, spec §25). Property tests via **FsCheck.Xunit**.
- Table-driven tests use `[Theory]` with `[InlineData]` / `[MemberData]`. Name tests `Method_Scenario_Expected`.
- **Golden tests**: every code example in `calc-unified-spec.md` becomes a locked input→output test (engineering §11.1).
- **Property tests**: arithmetic identities, unit algebra, conversion round-trips, NaN propagation, empty-collection handling.
- **Parser fuzzing**: random token sequences must never crash the parser (target 1M inputs, spec §22).
- **Integration tests**: launch the real binary and assert on stdout/stderr/exit code (flags, exit codes 0/2/3/4/5/130, piped input, REPL sequences).

## Task Management

Tasks are managed in the `management/` folder:

- **`management/backlog.yaml`** — task index organized by capability/milestone.
- **`management/tasks/<TASK-ID>.yaml`** — individual task definitions.
- **`management/plans/<TASK-ID>-plan.md`** — implementation plans.
- **`management/plans/<TASK-ID>-verified.md`** — verification reports.
- **`management/plans/<TASK-ID>-improved.md`** — improvement reports.
- **`management/reviews/<TASK-ID>-review.md`** — code review reports.

Task workflow: `backlog → planned → in_progress → review → done`.

Slash commands:
- `/backlog <PHASE>` — decompose a phase into vertical-slice tasks (e.g. `/backlog P1`).
- `/plan <TASK-ID>` — create implementation plan.
- `/execute <TASK-ID>` — TDD implementation.
- `/review <TASK-ID>` — code quality audit.
- `/improve <TASK-ID>` — fix review findings.
- `/verify <TASK-ID>` — final verification + PR.
- `/pipeline <TASK-ID>|next|all` — run the whole lifecycle automatically.
- `/status` — project dashboard. `/spec <topic>` — spec lookup. `/test <target>` — write tests. `/commit` — conventional commit helper.

Lifecycle: `/plan` → `/execute` → `/review` → `/improve` (if FAIL) → `/review` → `/verify`.

### Milestones map to spec Phases

Task IDs use a `P<N>` prefix, where milestone `P<N>` = spec **Phase N** (`calc-unified-spec.md` §21):

| Prefix | Spec Phase | Theme |
|--------|-----------|-------|
| `P1` | Phase 1 | Core Calculator (lexer, parser, evaluator, REPL, CLI) |
| `P2` | Phase 2 | Units and Conversion |
| `P3` | Phase 3 | Functions, Collections, and Linear Algebra |
| `P4` | Phase 4 | I/O, Batch, and Data Import |
| `P5` | Phase 5 | Polish and Configuration |

See `.claude/skills/backlog/milestone-mapping.md` for the per-phase capability keys, slice counts, and dependency DAG.

### Task Definition Format

```yaml
id: P1-001
title: "Short descriptive title"
status: backlog
priority: 1
created: YYYY-MM-DD
phase: "P1: Core Calculator"
dependencies: []
observable: |
  What you can run to verify (a concrete command, e.g.
  `dotnet run --project src/Calc.Cli -- -e "2 + 2"` prints `4`)
behaviors:
  - "Given <condition>, when <action>, then <result>"
scope: |
  What needs to be built (reference specific projects/types/namespaces)
definition_of_done:
  - All behavior tests pass
  - Observable output works
  - Test coverage >= 80%
  - No build warnings or analyzer errors
complexity: low
estimated_effort: "2-3 hours"
```

## Git Workflow

### Never Commit to Main

**All development MUST happen on feature branches.**

### Branch Naming
- `feature/<TASK-ID>-description` — new features
- `fix/<TASK-ID>-description` — bug fixes
- `refactor/<TASK-ID>-description` — code improvements
- `chore/backlog-<PHASE>` — backlog generation

### Commit Messages
```
type(scope): brief description

- Detail 1
- Detail 2

Refs: <TASK-ID>
```

Types: `feat`, `fix`, `refactor`, `test`, `docs`, `chore`.

### TDD Commit Pattern
1. `test(scope): add failing tests for X` (RED)
2. `feat(scope): implement X` (GREEN)
3. `refactor(scope): extract helper for X` (REFACTOR)

## Build Commands

```bash
./scripts/install-hooks.sh                          # ONE-TIME per clone: enable git hooks
dotnet build -warnaserror                           # Build the solution
dotnet run --project src/Calc.Cli -- -e "2+2"       # Run the CLI
dotnet test                                         # Run all .NET tests
dotnet test --collect:"XPlat Code Coverage"         # Tests with coverage
dotnet format --verify-no-changes                   # Format / style check (lint)
python scripts/gen-vscode-grammar.py --check        # Verify VS Code grammar sync
node --test editors/vscode/test/extension.test.mjs  # Run VS Code extension & LSP tests
./smoke/run.sh                                      # Smoke test the built binary
./scripts/demo.sh --check                           # 14-chapter showcase assertions
./scripts/publish.sh                                # Self-contained NativeAOT binary
./scripts/ci-local.sh                               # Full local CI gate (authoritative)
```

## Enforced Guards (mechanism, not discipline)

Beyond the prompt-level rules above, these are enforced automatically — see
`docs/WORKFLOW_HARDENING.md`:

- **No commits to `main`** — git `pre-commit` hook + cross-platform Node.js Claude PreToolUse hook (`.claude/hooks/git-guard.mjs`).
- **Conventional commit subjects** — git `commit-msg` hook.
- **Task YAML schema** — `scripts/validate-tasks.py` (cross-platform Node.js PostToolUse hook `.claude/hooks/validate-task-edit.mjs` on task edits, pre-push, CI), against `management/schemas/task.schema.json`.
- **Backlog ↔ git consistency** — `scripts/reconcile-backlog.sh` (pre-push, CI).
- **Golden corpus freshness** — `scripts/gen-golden.py --check` (pre-push, CI):
  the spec's `#=>` examples are the unfakeable test oracle.
- **VS Code grammar freshness** — `scripts/gen-vscode-grammar.py --check`: keeps TextMate grammar synced with `Calc.Core`.

Run `./scripts/install-hooks.sh` once per clone to activate the git hooks.

## Quality Gates

Before any commit:
- [ ] On a feature branch (not `main`)
- [ ] `dotnet build` succeeds with no warnings
- [ ] `dotnet test` passes
- [ ] `dotnet format --verify-no-changes` passes

Before task completion (`/verify`):
- [ ] `./scripts/ci-local.sh` passes — the authoritative gate, mirrors CI
- [ ] Coverage >= 80%
- [ ] All Definition of Done items verified
- [ ] CHANGELOG.md updated
