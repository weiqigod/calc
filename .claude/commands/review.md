Review code for task: $ARGUMENTS

Pipeline: `/plan` → `/execute` → **`/review`** → `/improve` (if FAIL) → `/review` → `/verify`

**Assume the code is wrong until proven otherwise. Do not rubber-stamp.**

---

## Step 0: Pre-audit Gate (build + tests must be green)

A static audit of red code is worthless. Run the gate first — if it fails, the review is already a FAIL and there is no point doing the rest of the audit.

```bash
./scripts/ci-local.sh
```

This runs `dotnet build` (warnings as errors), `dotnet test`, coverage, `dotnet format --verify-no-changes`, and `./smoke/run.sh`.

**If the gate fails:**

1. Write `management/reviews/<TASK-ID>-review.md` with verdict **FAIL** and a single Critical finding:

   ```markdown
   ## Verdict: FAIL

   ## Findings
   | # | Severity | Category | File | Line | Finding | Recommendation |
   |---|----------|----------|------|------|---------|---------------|
   | 1 | Critical | Pre-audit Gate | — | — | `./scripts/ci-local.sh` failed at step `<step>` | Fix the failing gate before any static audit can be meaningful |
   ```

2. Paste the last ~40 lines of gate output into the report under a `## Gate Output` heading so `/improve` knows what broke.
3. Commit the review (same commit pattern as the FAIL path below) and tell the user to run `/improve <TASK-ID>`.
4. **Do NOT continue to Step 1.** Skip the rest of the static audit.

If the gate passes, continue.

---

## Step 1: Identify Changed Files

Run now:
```bash
git diff --name-only main...HEAD
```

If no remote tracking:
```bash
git diff --name-only main..HEAD
```

Read EVERY changed source file in full. Do NOT skip test files.

---

## Step 2: Re-read Standards

**MANDATORY: Read the "C# / .NET Development Standards" section in CLAUDE.md now. Do NOT work from memory.**

Also read the task definition and the plan:
```
Read management/tasks/<TASK-ID>.yaml
Read management/plans/<TASK-ID>-plan.md
```

---

## Step 3: Error Handling Audit

Find every `throw`, `catch`, and error path in changed files.

### Error Classification

**Expected failures (MUST raise `CalcError` with the right `ErrorKind`, never a bare exception):**
- Parse errors (malformed expression, unexpected token)
- Undefined variable / unknown unit / unknown function
- Arity mismatch (wrong number of arguments)
- Unit/dimension mismatch
- Division by zero, overflow, domain errors (sqrt of negative in real mode, etc.)
- Empty-collection operations, singular matrix
- File / CSV / JSON errors (in `Calc.IO`)

**Truly exceptional (a plain exception indicating a programmer bug is acceptable):**
- Impossible states / broken invariants that must never reach a user
- Unhandled `CalcValue` variant (this is a bug — fix the switch, don't catch it)

For each error in changed code, verify:
- [ ] Raised as `CalcError` with `ErrorKind`, `SourceSpan`, and a `Hint` where helpful
- [ ] Did-you-mean suggestion present for undefined names/units (Levenshtein ≤ 2)
- [ ] Context message describes WHERE, not just WHAT
- [ ] No swallowed exceptions (caught and ignored, or caught and rethrown without context)
- [ ] No bare `throw new Exception(...)` for an expected failure

---

## Step 4: Input Validation Audit

For every public method accepting external input in changed files:

- What happens with `null`? → guarded, or non-nullable by type?
- What happens with an empty string / empty vector / zero?
- What happens with malformed input? → clear `CalcError`, not a crash?

**calc-specific input examples:**
- Empty expression / whitespace-only input
- `1 / 0`, `0 / 0`, overflow (`10^400`)
- Undefined variable `foo`, unknown unit `5 flurbs`
- Dimension mismatch `5 m + 3 s`
- Operation on `[]` (empty vector): `mean []`, `first []`
- NaN propagation through arithmetic and comparisons

---

## Step 5: Naming Audit

Every public symbol in changed files checked against .NET conventions:
- [ ] `PascalCase` types/members, `camelCase` locals/params, `_camelCase` private fields
- [ ] No stuttering or redundant qualifiers (`Parser.Config`, not `Parser.ParserConfig`)
- [ ] XML doc comments (`///`) on ALL public types, methods, properties
- [ ] Interface names prefixed `I`; single-method interfaces read as a role (`IUnitResolver`)

---

## Step 6: Code Organization Audit

- [ ] Module boundaries respected — `Calc.Core` has **no** I/O / console / filesystem dependency
- [ ] Dependency flow one-way: `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core`
- [ ] Single responsibility per type/namespace
- [ ] `IDisposable` resources released with `using`
- [ ] No unused usings, fields, or members
- [ ] Public surface is minimal — `internal` unless other projects need it
- [ ] Value types immutable (sealed records / `ImmutableArray<T>`), no mutable shared state

---

## Step 7: Correctness Audit

- [ ] Edge cases handled: null, empty, zero, negative, max values, NaN
- [ ] `decimal` used for values (not `double` off the float64 path)
- [ ] `switch` over `CalcValue` handles every variant
- [ ] `CancellationToken` honored where `--timeout` applies
- [ ] Precision behaviour matches spec (full internal precision, format only on output)
- [ ] Boundary conditions: off-by-one, single-element vectors, 1×1 matrices

---

## Step 8: Test Quality Audit

For every test file in changed files, verify:

1. Are error paths covered? (not just the happy path)
2. Are edge cases tested? (empty, null, boundary, NaN, units)
3. Are assertions specific? (assert the actual `ErrorKind` / value, not just "threw something")
4. Are `[Theory]` table-driven tests used where there are multiple similar cases?
5. Do spec examples have a corresponding **golden test**?
6. Where an identity holds (commutativity, round-trip conversion), is there a **property test** (FsCheck)?
7. Is there an **integration test** that launches the real binary and asserts on output + exit code?
8. Are ALL behaviors from the task YAML covered by at least one test?

---

## Step 9: Spec Compliance Check

Read the task's `behaviors` list from the YAML. For each behavior:
- Identify the test(s) that verify it
- Verify the implementation matches `calc-unified-spec.md` (behaviour is authoritative there)

If any behavior lacks test coverage, flag it.

---

## Step 10: Write Report

Create `management/reviews/<TASK-ID>-review.md` using this template:

```markdown
# Code Review: <TASK-ID>

**Task:** <title>
**Reviewer:** AI
**Date:** <YYYY-MM-DD>
**Branch:** feature/<TASK-ID>-description

## Verdict: PASS / FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Error Handling | `src/Calc.Core/...` | 42 | Bare exception for parse failure | Throw `CalcError` with `ErrorKind.Parse` |
| 2 | High | ... | ... | ... | ... | ... |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS/FAIL | <notes> |
| Input Validation | PASS/FAIL | <notes> |
| Naming | PASS/FAIL | <notes> |
| Code Organization | PASS/FAIL | <notes> |
| Correctness | PASS/FAIL | <notes> |
| Test Quality | PASS/FAIL | <notes> |

## Test Coverage
- Coverage: <X>%
- Missing coverage: <areas>

## Summary
<2-3 sentences on overall code quality>
```

### All-or-Nothing Rule

**The review FAILS if there are ANY findings at any severity level.**

This is intentional. Even Low-severity findings should be fixed before marking the task as done. The `/improve` command exists to efficiently process all findings.

---

## Output

### On PASS (zero findings)

```
## Review: PASS ✓

No findings. Code meets all standards.

Standards compliance: all categories PASS.
Test coverage: <X>%.

→ Run `/verify <TASK-ID>` to complete the task.
```

Commit the review:
```bash
git add management/reviews/<TASK-ID>-review.md
git commit -m "$(cat <<'EOF'
docs(review): add passing review for <TASK-ID>

Refs: <TASK-ID>
EOF
)"
```

### On FAIL (any findings)

```
## Review: FAIL ✗

Found <N> issues: <critical> critical, <high> high, <medium> medium, <low> low.

Top issues:
1. <most critical finding>
2. <second most critical>
3. <third>

→ Run `/improve <TASK-ID>` to fix findings, then `/review <TASK-ID>` again.
```

Commit the review:
```bash
git add management/reviews/<TASK-ID>-review.md
git commit -m "$(cat <<'EOF'
docs(review): add review with findings for <TASK-ID>

Refs: <TASK-ID>
EOF
)"
```
