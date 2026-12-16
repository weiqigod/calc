# Workflow Hardening

The lifecycle commands (`/plan`, `/execute`, …) are **discipline** — prompts the
model is asked to follow. This document covers the **mechanism** layer that
refuses invalid state regardless of whether the prompt was followed. Principle:
*every "remember to X" is a bug; make the system reject the bad state.*

## What's enforced, and by what

| Guard | Catches | Enforced by | Bypass |
|-------|---------|-------------|--------|
| No commits to `main` | Committing on the protected branch | `.githooks/pre-commit` (git) + `.claude/hooks/git-guard.mjs` (cross-platform Node.js Claude PreToolUse) | `ALLOW_MAIN_COMMIT=1` / `--no-verify` |
| Conventional commit subject | Malformed commit messages | `.githooks/commit-msg` | `--no-verify` |
| Task YAML schema | Malformed/invalid-status task files | `scripts/validate-tasks.py` via `.claude/hooks/validate-task-edit.mjs` (PostToolUse), pre-push, CI | fix the file |
| Backlog ↔ git consistency | `done` tasks with no commits; index/file drift | `scripts/reconcile-backlog.sh` via pre-push, CI, `/status` | fix the state |
| Golden corpus freshness | Tests drifting from spec examples | `scripts/gen-golden.py --check` via pre-push, CI | regenerate + commit |
| VS Code grammar freshness | TextMate grammar drifting from `Calc.Core` | `scripts/gen-vscode-grammar.py --check` | regenerate + commit |
| Build · test · format | Broken / unformatted code | `scripts/ci-local.sh` (local, authoritative) + CI `gate` job | — |

Three layers run the same checks: **Claude hooks** (immediate, in-loop),
**git hooks** (catch manual commits too), and **CI** (the backstop on every PR).

## One-time setup per clone

```bash
./scripts/install-hooks.sh    # sets core.hooksPath = .githooks
```

Claude hooks (`.claude/settings.json`) are picked up automatically when the
project is opened in Claude Code.

## The components

### Task schema — `management/schemas/task.schema.json`
JSON Schema for task YAML. `validate-tasks.py` validates against it (using the
`jsonschema` package when present, a built-in structural check otherwise) and
adds soft warnings for non-Given/When/Then behaviors and non-runnable
observables. A task can't be saved malformed: the PostToolUse hook validates the
file the moment Write/Edit touches `management/tasks/*.yaml`.

### Backlog reconciliation — `scripts/reconcile-backlog.sh`
Verifies management state against git truth: every task file is in the index and
vice versa; every `done` task has a commit that `Refs:` it; every
`in_progress`/`planned` task has a `feature/<id>-*` branch. This is the check
that catches the "all tasks say done but nothing links to git" drift.

### Golden harness — `scripts/gen-golden.py` + `docs/golden/` + `tests/Calc.Golden.Tests/`
The spec is the test oracle. `#=>` lines in `calc-unified-spec.md` and
`docs/golden/*.md` are extracted into a generated corpus that
`Calc.Golden.Tests` runs against the real evaluator. CI fails if the corpus is
stale. The cases are machine-generated from the source of truth, so they can't
be faked. See `tests/Calc.Golden.Tests/README.md` for the P1 wiring step.

## Deliberately NOT built (theater for a solo dev)

Per-PR mutation testing (too slow, too much triage), metrics dashboards nobody
reads, five overlapping analyzers, GitHub branch-protection ceremony (a hook is
cheaper), and a packages/symbol index (premature until the codebase is large).
Revisit only if a real pain point appears.
