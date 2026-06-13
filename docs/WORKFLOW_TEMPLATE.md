# Workflow Template

A reference walkthrough of the task-managed development workflow for calc. The
slash commands enforce the mechanics; this document is the mental model.

## The Loop

```
/backlog P1          # once per phase: decompose Phase N into vertical-slice tasks
   │
   ▼
/plan P1-001  →  /execute P1-001  →  /review P1-001  →  /verify P1-001
                                          │
                                          └─ FAIL ─→ /improve P1-001 ─→ /review (again)
```

`/pipeline P1-001` runs the whole chain automatically (each phase in an isolated
agent context). `/pipeline next` picks the highest-priority ready task;
`/pipeline all` walks the backlog until it's exhausted or a task fails.

## Roles of each command

| Command | Reads | Writes | Transitions status |
|---------|-------|--------|--------------------|
| `/backlog <P>` | spec phase, milestone-mapping | `tasks/*.yaml`, `backlog.yaml` | — → `backlog` |
| `/plan <ID>` | task YAML, spec, design | `plans/<ID>-plan.md` | `backlog` → `planned` |
| `/execute <ID>` | plan, task | source + tests (TDD) | `planned` → `in_progress` → `review` |
| `/review <ID>` | diff, standards, task | `reviews/<ID>-review.md` | (no transition) |
| `/improve <ID>` | review findings | fixes + `plans/<ID>-improved.md` | (no transition) |
| `/verify <ID>` | everything | `plans/<ID>-verified.md`, CHANGELOG, PR | `review` → `done` |

Communication between phases happens through files in `management/` — never
through memory. Every command **re-reads** the files it needs at the start.

## State machine

```
backlog ──/plan──▶ planned ──/execute──▶ in_progress ──/execute──▶ review
                                                                     │
                                              ┌──/improve──/review──┘ (loop until PASS)
                                              ▼
                                            /verify ──▶ done
```

`blocked` is set by hand when a task can't proceed (e.g. an external decision).
Only `/verify` moves a task to `done`.

## The TDD inner loop (inside `/execute`)

For each step in the plan:

1. **RED** — write a failing xUnit test (`[Theory]` + `[InlineData]`/`[MemberData]`
   for table cases). Run it. Confirm it fails *for the right reason* (feature
   missing — not a compile error or bad setup). Commit `test(scope): ...`.
2. **GREEN** — write the minimum code to pass. Run **all** tests, not just the
   new ones. Commit `feat(scope): ...`.
3. **REFACTOR** — clean up with tests green. Commit `refactor(scope): ...` if
   anything changed.

After each cycle, run the step-level gate: `dotnet build && dotnet test &&
dotnet format --verify-no-changes`.

## Definition of Done (every task)

- All behavior tests pass; observable command produces the specified output.
- Coverage ≥ 80%; no build warnings or analyzer errors.
- Golden test added for any new spec example; property test where an identity
  applies; integration test that launches the real binary.
- Help / REPL text updated if user-facing. CHANGELOG updated. PR merged.

## Worked example: `P1-001` (scaffold + `calc -e`)

1. `/backlog P1` generates `P1-001 … P1-0NN` from spec §21 Phase 1.
2. `/plan P1-001` — Plan agent reads the spec/design, proposes the solution
   layout (`Calc.Core`, `Calc.Cli`, test projects), the lexer→parser→evaluator
   skeleton for integer/decimal arithmetic, and names the first test cases.
3. `/execute P1-001` — RED: `Evaluate_Addition_ReturnsSum`. GREEN: minimal lexer
   + Pratt parser + evaluator for `+ - * /`. Wire `Calc.Cli` so
   `calc -e "2 + 2"` prints `4`. Add an integration test that launches the binary.
4. `/review P1-001` — audits error handling, the `CalcValue` model, naming, test
   quality. Any finding → FAIL.
5. `/verify P1-001` — runs `./scripts/ci-local.sh`, verifies the observable,
   updates CHANGELOG, opens and merges the PR. Status → `done`.
6. Next: `/pipeline next`.
