Execute TDD implementation for task: $ARGUMENTS

Pipeline: `/plan` → **`/execute`** → `/review` → `/improve` (if FAIL) → `/review` → `/verify`

---

## Step 0: Verify Branch

Run now:
```bash
git branch --show-current
```

**STOP** if on `main`. Say:
> "You are on `main`. Switch to the task's feature branch: `git checkout feature/<TASK-ID>-description`"

**STOP** if no feature branch exists for this task. Say:
> "No feature branch found. Run `/plan <TASK-ID>` first to create the plan and branch."

---

## Step 1: Pre-flight Checks

Read these files now. Do NOT work from memory:

1. `management/tasks/<TASK-ID>.yaml`
2. `management/plans/<TASK-ID>-plan.md`
3. `management/backlog.yaml`

**STOP** if task status is not `planned` or `in_progress`. Say:
> "Task <TASK-ID> status is `<status>`. Expected `planned` or `in_progress`. Run `/plan <TASK-ID>` first."

**STOP** if plan file does not exist. Say:
> "No plan found at `management/plans/<TASK-ID>-plan.md`. Run `/plan <TASK-ID>` first."

Verify all dependency tasks are `done` in backlog.yaml.

**STOP** if any dependency is not `done`. Say:
> "Dependency <DEP-ID> is `<status>`. All dependencies must be `done` before execution."

---

## Step 2: Internalize the Plan

**Do not write any code until this step is complete.**

Read the plan thoroughly. Then read every file listed in the plan's "Files to Modify" tables — the actual files on disk, not just the plan's snippets.

### Reconciliation Check

Compare current code against the plan's "Current Code" snapshots. If code has changed since planning:

**STOP** and say:
> "Code has changed since the plan was written. The following files differ: <list>. Updating plan to reflect current state."

Update the plan file, commit:
```bash
git add management/plans/<TASK-ID>-plan.md
git commit -m "$(cat <<'EOF'
docs(plan): reconcile plan with current code for <TASK-ID>

Refs: <TASK-ID>
EOF
)"
```

---

## Step 3: Update Status

If task status is `planned`, update to `in_progress` in `management/backlog.yaml`:

```bash
git add management/backlog.yaml
git commit -m "$(cat <<'EOF'
chore(task): mark <TASK-ID> as in_progress

Refs: <TASK-ID>
EOF
)"
```

---

## Step 4: TDD Implementation Loop

For each step in the plan, execute the full RED → GREEN → REFACTOR cycle:

### RED Phase

1. Write failing tests using xUnit. Use `[Theory]` with `[InlineData]`/`[MemberData]` for table-driven cases, the exact case names from the plan.
2. Run:
   ```bash
   dotnet test --filter "FullyQualifiedName~<TestClassOrMethod>"
   ```
3. **Verify the test fails for the RIGHT reason.** Read the failure output. The test should fail because the feature is not yet implemented (assertion mismatch / `NotImplementedException`), NOT because of a compile error, missing using, or wrong test setup.

**STOP** if the test fails for the wrong reason. Fix the test first.

4. Commit:
   ```bash
   git add <test_files>
   git commit -m "$(cat <<'EOF'
   test(scope): add failing tests for <feature>

   Refs: <TASK-ID>
   EOF
   )"
   ```

### GREEN Phase

1. Implement the **minimum code** to make the failing tests pass. No more, no less.

2. **C# Standards Checklist** — After writing implementation code, verify ALL of these:

   - [ ] User-facing failures throw `CalcError` with the right `ErrorKind`, `SourceSpan`, and a `Hint` where useful — never a bare exception or sentinel return
   - [ ] Plain exceptions reserved for programmer bugs (impossible states), never for expected failures
   - [ ] No swallowed errors; context says *where*, not just *what*
   - [ ] Value types are sealed records; collections use `ImmutableArray<T>`; properties are `init`-only
   - [ ] `switch` expressions over the `CalcValue` DU handle **every** variant (no lazy `_ =>` that hides a missing case)
   - [ ] `decimal` used for numeric values (not `double`, unless on the explicit `--float64` path)
   - [ ] Nullable reference types respected; no `!` without justification
   - [ ] XML doc comments on all public types/members
   - [ ] No stuttering or redundant qualifiers in names
   - [ ] `Calc.Core` gains no I/O / console / filesystem dependency
   - [ ] `CancellationToken` threaded where the operation can be subject to `--timeout`
   - [ ] Minimal dependencies — standard library first

3. Run:
   ```bash
   dotnet test
   ```
   **All tests must pass.** Not just the new tests — ALL tests.

4. Commit:
   ```bash
   git add <implementation_files>
   git commit -m "$(cat <<'EOF'
   feat(scope): implement <feature>

   Refs: <TASK-ID>
   EOF
   )"
   ```

### REFACTOR Phase

Review the code just written against this checklist:

- [ ] **Duplication** — any copy-pasted logic that should be extracted?
- [ ] **Single responsibility** — does each method/type do one thing?
- [ ] **Naming** — do names communicate intent to an unfamiliar reader?
- [ ] **Allocations** — `StringBuilder` for string building; pre-sized collections where the size is known; avoid LINQ in hot paths (lexer/parser/evaluator inner loops)
- [ ] **Data structure fit** — `HashSet<T>` for sets, `Dictionary` for keyed lookup, `ImmutableArray<T>` for value sequences
- [ ] **Magic values** — any unexplained constants that should be named?
- [ ] **Exported surface** — is anything `public` that should be `internal`?

If ANY changes are needed:
1. Refactor
2. Run `dotnet test` — all tests must still pass
3. Commit:
   ```bash
   git add <refactored_files>
   git commit -m "$(cat <<'EOF'
   refactor(scope): <what changed>

   Refs: <TASK-ID>
   EOF
   )"
   ```

If no changes needed, skip this commit.

---

## Step 5: Step-level Gate

After EACH RED+GREEN+REFACTOR cycle, run the full quality gate:

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
```

**STOP** if any command fails. Fix before continuing to the next step.

Review your own diff:
```bash
git diff HEAD~N..HEAD
```
(where N is the number of commits in this cycle)

Cross-reference against the plan's test impact table. If an existing test broke and the plan didn't predict it, update the plan.

---

## Step 6: Track Progress

After each completed step, note which plan steps are done and any deviations. If deviations are significant, update the plan file and commit:

```bash
git add management/plans/<TASK-ID>-plan.md
git commit -m "$(cat <<'EOF'
docs(plan): update plan with deviations for <TASK-ID>

Refs: <TASK-ID>
EOF
)"
```

---

## Step 7: Final Review

After all plan steps are implemented:

1. **Full diff review:**
   ```bash
   git log --oneline main..HEAD
   git diff main..HEAD
   ```

2. **Standards spot-check.** Search for common issues:
   ```bash
   grep -rn "throw new Exception" src/        # too-generic exceptions
   grep -rn "// TODO\|// FIXME" src/           # abandoned half-implementations
   grep -rn "!\." src/                          # null-forgiving without justification
   ```

3. **Definition of Done check** — Read each item from the task YAML and verify.

4. **Observable verification** — Run the binary with the task's observable command. Verify output matches expectations.

5. **Integration test** — Run the end-to-end test that launches the real binary:
   ```bash
   dotnet test --filter "FullyQualifiedName~Integration"
   ```

---

## Step 8: Completion

Run full quality gate:
```bash
dotnet build
dotnet test --collect:"XPlat Code Coverage"
dotnet format --verify-no-changes
./smoke/run.sh
```

Coverage must be >= 80%.

Update task status to `review` in `management/backlog.yaml`:
```bash
git add management/backlog.yaml
git commit -m "$(cat <<'EOF'
chore(task): mark <TASK-ID> as review

Refs: <TASK-ID>
EOF
)"
```

Push:
```bash
git push -u origin feature/<TASK-ID>-description
```

Output: "Implementation complete. Run `/review <TASK-ID>` for code review."

---

## Commit Scopes (calc-specific)

| Scope | Project / Area |
|-------|---------------|
| `cli` | `src/Calc.Cli/`, CLI wiring |
| `lexer` | `src/Calc.Core/Lexer/` |
| `parser` | `src/Calc.Core/Parser/` |
| `eval` | `src/Calc.Core/Evaluation/` |
| `types` | `src/Calc.Core/Types/` (CalcValue, units) |
| `units` | `src/Calc.Core/Units/` |
| `funcs` | `src/Calc.Core/Functions/` |
| `errors` | `src/Calc.Core/Errors/` |
| `repl` | `src/Calc.Repl/` |
| `io` | `src/Calc.IO/` |
| `output` | output formatting |
| `plan` | `management/plans/` |
| `verify` | `management/plans/*-verified.md` |
| `review` | `management/reviews/` |
| `task` | `management/tasks/`, `management/backlog.yaml` |

---

## When the Plan is Wrong

Plans are written before implementation and may be wrong. Handle deviations by severity:

### Small Correction
A test case name change, minor signature adjustment, trivial difference.
- Update the plan inline
- Continue implementation
- No special commit needed

### Medium Correction
A missing step, different approach for one component, unexpected test impact.
- Update the plan with a "Deviations" section explaining what changed and why
- Commit the plan update
- Continue implementation

### Large Correction
The approach is fundamentally wrong, a major assumption was invalid, multiple steps need rethinking.
- **STOP.** Do not continue writing code.
- Update the plan with findings
- Commit the plan update:
  ```bash
  git add management/plans/<TASK-ID>-plan.md
  git commit -m "$(cat <<'EOF'
  docs(plan): flag major deviation for <TASK-ID>

  Refs: <TASK-ID>
  EOF
  )"
  ```
- Say: "Major deviation found. The plan needs to be revised. Suggest re-running `/plan <TASK-ID>` to address: <summary of issues>."
