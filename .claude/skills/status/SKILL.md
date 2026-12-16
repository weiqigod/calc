---
name: status
description: This skill should be used when the user asks for project status, progress, or a task dashboard (e.g., "/status", "show status", "what's the progress", "which tasks are done", "what's next", "what's blocked"). Reads management/backlog.yaml and management/tasks/*.yaml, computes phase progress, and prints a dashboard with current, next-up, and blocked tasks.
---

# Project Status Dashboard

Show the current project status.

## Instructions

1. **Load Backlog** — Read `management/backlog.yaml`. Collect all tasks across all capabilities.

2. **Load Task Details** — For each task with a YAML file in `management/tasks/`, read it to get full status, priority, and dependencies.

3. **Compute Statistics** — Count tasks by status:
   - `backlog` — Not yet planned
   - `planned` — Plan created, ready for execution
   - `in_progress` — Currently being implemented
   - `review` — Implementation done, under review
   - `done` — Verified and merged
   - `blocked` — Dependencies not met

4. **Phase Progress** — For each v1 phase in `management/backlog.yaml` (P1–P5):
   - **Complete** — All tasks done
   - **In Progress** — Some tasks done or in progress
   - **Ready** — Tasks generated, none started
   - **Not Generated** — No tasks exist yet
   - If all v1 phases (P1–P5) are complete, also note v2 phases (P6–P13) tracked in `docs/ROADMAP_V2.md` and `CHANGELOG.md`.

5. **Next Available Tasks** — Find tasks where:
   - Status is `backlog`
   - All dependencies are `done`
   - In the current (earliest incomplete) phase

6. **Blocked Tasks** — Find tasks where dependencies are not `done` and not `in_progress`.

7. **Output Dashboard**:

```
## Project Status: calc

Progress: [████░░░░░░░░░░░░░░░░] 20% (5/25 tasks done)

### Phases

| Phase | Status | Done | Total | Progress |
|-------|--------|------|-------|----------|
| P1: Core Calculator | In Progress | 5 | 25 | 20% |
| P2: Units and Conversion | Not Generated | 0 | 0 | — |
| P3: Functions, Collections, Linear Algebra | Not Generated | 0 | 0 | — |
| P4: I/O, Batch, Data Import | Not Generated | 0 | 0 | — |
| P5: Polish and Configuration | Not Generated | 0 | 0 | — |

### Current Tasks

| ID | Title | Status | Branch |
|----|-------|--------|--------|
| P1-006 | if/then/else conditional expressions | in_progress | feature/P1-006-conditionals |

### Next Up

| ID | Title | Complexity | Dependencies Met |
|----|-------|-----------|-----------------|
| P1-007 | Single-line function definitions | medium | ✓ |

### Blocked

| ID | Title | Waiting On |
|----|-------|-----------|
| P1-009 | Multi-line function bodies | P1-008 (INDENT/DEDENT) |
```

If no tasks exist yet, say: "No tasks generated. Run `/backlog P1` to decompose Phase 1 (Core Calculator) into vertical-slice tasks."
