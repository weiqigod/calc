# Improvement Report: P4-009

**Task:** Notation modes: scientific and engineering output formatting
**Date:** 2026-06-18
**Review:** management/reviews/P4-009-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | Behavior 6 ("JSON output inherits notation mode") covered only by a unit test, not a real-binary integration test | Added `Cli_JsonFormat_InheritsEngineeringNotation` to `tests/Calc.Integration.Tests/CliTests.cs`: calls `RunCli("-e", "12345.6", "--format", "json", "--notation", "engineering")` and asserts `"value":12.3456e3` appears in stdout, exit 0, empty stderr | ✓ tests pass (481 integration tests, 1 new) |
| 2 | Medium | CHANGELOG.md not updated; every prior P-series task has a CHANGELOG entry | Added `### Added` bullet at top of `[Unreleased]` section covering: `--notation auto\|scientific\|engineering` flag, `FormatExponential` renderer, `FormatExplicitScientific`/`FormatEngineering` delegates, text-mode `--precision` latent-bug fix, JSON inheritance via `JsonRunResult.Notation`, spec §10 conformance, and error messages | ✓ CHANGELOG reviewed |
| 3 | Low | `management/tasks/P4-009.yaml` `status` field read `planned` while `management/backlog.yaml` correctly read `review` | Set `status: review` in `management/tasks/P4-009.yaml` | ✓ files now consistent |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.2% (Calc.Core); exceeds DoD threshold of 80% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| dc12236 | fix(integration): add JSON-notation integration test and sync task status | #1, #3 |
| f114450 | docs(changelog): add P4-009 notation modes entry | #2 |

## Summary
3/3 findings resolved. 0 deferred.
