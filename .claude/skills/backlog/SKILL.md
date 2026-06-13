---
name: backlog
description: This skill should be used when the user asks to generate task definitions for a phase/milestone (e.g., "/backlog P1", "generate the P1 backlog", "create tasks for Phase 1"). Decomposes a phase from calc-unified-spec.md into vertical slices, writes one YAML task file per slice to management/tasks/, and updates management/backlog.yaml. Uses the Plan agent to do the decomposition.
---

# Backlog Generator

Generate task definitions for phase: $ARGUMENTS

Workflow position: `/backlog <P>` → (then per task) `/plan` → `/execute` → `/review` → `/improve` (if FAIL) → `/verify`

Not part of `/pipeline`. `/pipeline` operates on one already-generated task at a time.

Milestone `P<N>` corresponds to spec **Phase N** in `calc-unified-spec.md` §21.

---

## Step 0: Verify Argument and Prepare Branch

**STOP** if the phase argument is missing or does not match `^P[1-5]$`. Say:
> "Phase argument required. Example: `/backlog P1`. Received: `<arg>`."

Run now:
```bash
git branch --show-current
git status --porcelain
```

Branch handling:
- If on `main` with a **clean** working tree: create and switch to `chore/backlog-<P>` via `git checkout -b chore/backlog-<P>`, then proceed.
- If on `main` with **uncommitted changes**: **STOP**. Say:
  > "You are on `main` with uncommitted changes. Commit or stash them, then re-run `/backlog <P>`."
- If already on `chore/backlog-<P>`: proceed.
- If on any other branch: **STOP**. Say:
  > "You are on `<branch>`. Switch to `main` (or to `chore/backlog-<P>` if it exists) before running `/backlog <P>`."

---

## Step 1: Validate Phase

Read `milestone-mapping.md` now. Do NOT work from memory.

Capture from the phase's section:
- Capability keys (the sub-areas of the phase)
- Task ID prefix (e.g. `P1-`)
- Expected slice count (per capability and total)
- Any notes / sequencing constraints

**STOP** if the phase has no section in `milestone-mapping.md`. Say:
> "No entry for `<P>` in milestone-mapping.md. Add the phase section there first, then re-run."

---

## Step 2: Check Phase Completeness

Read `management/backlog.yaml` now. Do NOT work from memory.

**STOP** if this phase's tasks already exist AND are all `status: done`. Say:
> "Phase `<P>` is already complete. Nothing to generate."

**STOP** if the previous phase's tasks are not all `done`. Say:
> "Phase `<prev>` is not complete. Generate only when the prior phase's tasks are all `done`, to keep dependencies honest."

(Phase 1 has no predecessor — this check is skipped for P1.)

---

## Step 3: Inventory Existing Tasks

List every `management/tasks/<PREFIX>-*.yaml` and every entry in `management/backlog.yaml` under this phase's capability keys. Record:
- Highest existing ID number
- A `{id, title}` list to pass to the Plan agent (so it does not duplicate)

**STOP** if the state is inconsistent — task files exist that are not in `backlog.yaml`, or vice versa. Say:
> "Inconsistent state: <N> task files under `management/tasks/` not in `backlog.yaml` (or vice versa). Reconcile by hand before generating more."

---

## Step 4: Read Supporting Files

Read these files now. Do NOT work from memory:
- `task-template.md` — YAML schema, behavior guidelines, complexity criteria, common pitfalls
- The phase's section of `milestone-mapping.md` — capability keys, DAG, notes
- `calc-unified-spec.md` — locate the §21 Phase-`<N>` bullet list AND the detailed sections it references (e.g. §6 for units), and record the line ranges for each feature (do NOT read the whole spec)
- `calc-engineering-design.md` §12 — the phase-by-phase engineering notes and suggested build order for this phase

Emit the located spec line ranges in your notes — the Plan agent will read them directly.

---

## Step 5: Dispatch Plan Agent

**This is the most important step. Do not rush it.**

Use the **Agent tool** with `subagent_type: "Plan"` and `model: "opus"` to decompose the phase into vertical slices in a dedicated context.

Pass the Plan agent a prompt containing:

1. **Phase context** — from Step 1: capability keys, task ID prefix, expected slice count, notes.
2. **Existing tasks** — from Step 3: ID list and title list. The agent MUST NOT duplicate these.
3. **Spec anchors** — from Step 4: the specific `calc-unified-spec.md` line ranges for each capability, plus the relevant `calc-engineering-design.md` §12 build-order notes. Instruct the agent to read those ranges first, widen only as needed. Do NOT ask it to read the whole spec.
4. **Exploration instructions** — the agent must also read `task-template.md`, the relevant section of `milestone-mapping.md`, and `docs/DEVELOPMENT_PHILOSOPHY.md`.
5. **Reasoning instructions** — the agent must:
   - Identify every vertical slice for the phase (one slice = one task). Honour the always-runnable constraint: each slice ends at a runnable `calc` invocation.
   - Respect the suggested build order in engineering §12 (e.g. for P1: lexer → parser → evaluator → let → if → functions → INDENT/DEDENT → multi-line bodies → math built-ins).
   - Draft the full YAML payload per task: `id`, `title`, `behaviors` (4–10, strictly Given/When/Then), `scope`, `observable` (a concrete runnable command, not "tests pass"), `dependencies`, `complexity`, `estimated_effort`.
   - Build the dependency DAG across all drafted tasks and verify it is acyclic.
   - Flag any slice where the spec is ambiguous.
6. **Output format** — the agent must return:
   - An ordered list of task drafts, each with all YAML fields from the schema
   - The dependency graph as a summary table
   - Ambiguities and open questions from the spec

**STOP** if the agent returns a slice count outside ±20% of the mapping's expectation. Say:
> "Plan agent returned <N> slices; mapping expected ~<M>. Re-run with a narrower prompt, or adjust the mapping if the count is legitimately different."

Use the Plan agent's output as the sole input for Step 6.

---

## Step 6: Generate Task Files

For each draft returned by the Plan agent, create `management/tasks/<PREFIX>-<NNN>.yaml` following the schema in `task-template.md`. Rules:

- Zero-pad IDs to three digits (`001`, `002`, …)
- Continue numbering from the highest existing ID recorded in Step 3
- Do not deviate from the agent's draft without good reason. If you do, add a `# note:` comment in the YAML explaining why
- Set `status: backlog` and `created: <today YYYY-MM-DD>`

**STOP** before writing any file if a draft lacks any required schema field. Say:
> "Draft for `<PREFIX>-NNN` is missing required field `<field>`. Re-run Step 5 with stricter output instructions."

---

## Step 7: Update backlog.yaml

For each new task, add an entry under the correct capability key in `management/backlog.yaml`:

```yaml
- id: <PREFIX>-NNN
  status: backlog
```

If a capability key does not yet exist, create it with `description:` (from `milestone-mapping.md`) and `phase: <P>` fields. Add it under the existing phase sections so ordering stays readable.

---

## Step 8: Commit

Make exactly two commits on the `chore/backlog-<P>` branch — task files first, then the backlog index.

**Commit A — task files:**
```bash
git add management/tasks/<PREFIX>-*.yaml
git commit -m "$(cat <<'EOF'
chore(task): generate <P> task definitions

- <N> tasks across <K> capabilities
- See management/tasks/<PREFIX>-*.yaml

Refs: <P>
EOF
)"
```

**Commit B — backlog index:**
```bash
git add management/backlog.yaml
git commit -m "$(cat <<'EOF'
chore(task): add <P> tasks to backlog index

Refs: <P>
EOF
)"
```

---

## Step 9: Output

Emit a summary table (ID, title, complexity, dependency count), total tasks generated, and any ambiguities flagged by the Plan agent.

Close with:
> "Backlog for `<P>` generated. Run `/plan <PREFIX>-001` to start the first task, or `/status` to see the full board."

---

## Quality Checklist

- [ ] Phase argument validated against `milestone-mapping.md`
- [ ] On a `chore/backlog-<P>` branch, not `main`
- [ ] Previous phase confirmed complete (skipped for P1)
- [ ] Existing tasks inventoried; no duplicate titles
- [ ] `task-template.md`, `milestone-mapping.md`, spec line ranges, and engineering §12 all read now
- [ ] Plan agent prompt includes spec anchors (line ranges), not "read the whole spec"
- [ ] Every task has 4–10 Given/When/Then behaviors
- [ ] Every `observable` is a concrete, runnable `calc` command (not "tests pass")
- [ ] Every slice is vertical and ends at a runnable invocation (always-runnable)
- [ ] Every task has at least one `definition_of_done` item beyond "tests pass"
- [ ] Dependency graph verified acyclic
- [ ] Slice count within ±20% of the mapping's expectation
- [ ] All task files zero-padded to three digits
- [ ] Two commits made: task files first, then backlog index
