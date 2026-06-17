# Code Review: P3-003

**Task:** Ranges and step ranges ([1..5], [0..2..10])
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-003-ranges-step-ranges

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | 1887 | No FsCheck property test for range length identity. P3-001 and P3-002 each added a `[Property]` test establishing commutativity / round-trip identities. CLAUDE.md §Testing requires property tests for "arithmetic identities"; the canonical range identity (`length([a..b]) == b - a + 1` when `a <= b`) is untested via FsCheck. | Add a `[Property]` test: for any two `int` values `a <= b`, the length of `[a..b]` equals `b - a + 1`. Example signature: `public bool Range_LengthIsInclusiveDifferencePlusOne(int a, NonNegativeInt offset)` where `b = a + offset.Get`. |
| 2 | Low | Code Organization | `src/Calc.Core/Parsing/Parser.cs` | 836 | Stale comment in `ParseVectorLiteral`: `"Ranges/comprehensions are deferred (P3-002+)."` Ranges are now fully implemented by this task; only comprehensions remain deferred (P3-009). | Change to `"// Comprehensions are deferred (P3-009); ranges are handled above."` |
| 3 | Low | Code Organization | `management/tasks/P3-003.yaml` | 3 | Task YAML `status:` field is `backlog` but `management/backlog.yaml` already correctly shows `status: review`. The two should be consistent. | Update `status: backlog` → `status: review` in `management/tasks/P3-003.yaml`. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` raised with correct `ErrorKind` (`Domain` for zero step, `Overflow` for size limit, `Domain` for float endpoints). `SourceSpan` and `hint` present on all error paths. No bare exceptions for user-facing failures. |
| Input Validation | PASS | Null inputs not possible (non-nullable reference types enforced). Empty start/end covered by empty-range semantics. Zero step raises `Domain` before `RangeLength` is called (ordering is correct — would divide by zero otherwise). Float endpoints rejected via `RequireRangeInteger` → `Domain`. Overflow guard uses `checked` arithmetic and returns `long.MaxValue` to trigger the `> MaxCollectionElements` guard without allocating. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. No stuttering. XML doc comments on all public types (`RangeLiteral`, `DotDot` in `TokenKind`). |
| Code Organization | FAIL | One stale comment in `ParseVectorLiteral` (finding #2). All module-boundary rules met: no I/O or console dependencies in `Calc.Core`. Dependency flow is one-way. `RangeLiteral` is a sealed record with `init`-only properties. `ImmutableArray` used for the materialized vector. |
| Correctness | PASS | All 8 task behaviors verified correct: ascending ranges inclusive, step ranges, bare infix form, empty range when direction disagrees, endpoint-not-hit stops within bound, zero-step error, descending step, overflow guard. `RangeLength` formula verified for all edge cases. The `(int)count` cast is safe because count is guarded to ≤ 1,000,000 well within `int.MaxValue`. |
| Test Quality | FAIL | All 8 behaviors have table-driven unit tests and integration tests. Golden corpus updated (7 examples). Integration tests exercise real binary with exit codes and stderr. Missing: one FsCheck property test for range length identity (finding #1). Pattern established by P3-001 and P3-002 is not followed here. |

## Test Coverage

- Coverage: 94.9% overall (minimum 80% ✓)
- Missing coverage: No FsCheck property test for range length arithmetic identity.

## Summary

The implementation is functionally complete and correct: all 8 specified behaviors pass, error handling uses the correct `CalcError`/`ErrorKind` pattern throughout, the lexer/parser/evaluator changes are clean, and golden tests + integration tests are in place. Two low-severity housekeeping issues (a stale comment and a task YAML status field) and one medium-severity gap (no FsCheck property test for the range length identity, breaking the per-slice pattern established in P3-001 and P3-002) prevent a PASS verdict.
