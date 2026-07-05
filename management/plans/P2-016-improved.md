# Improvement Report: P2-016

**Task:** Add missing mol (amount-of-substance) unit to the built-in catalog
**Date:** 2026-07-05
**Review:** management/reviews/P2-016-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | The `Expect(TokenKind.RParen, "expected ')' to close unit group")` failure path in `ParseUnitFactor` (Parser.cs:1514) — an unclosed/malformed parenthesized unit group (e.g. `1 J/(mol*K`) — had zero test coverage. | Added `ParseUnitAttachment_UnclosedParenGroup_RaisesParseError` in `tests/Calc.Core.Tests/ParserTests.cs`, asserting `ErrorKind.Parse`, the exact message `"expected ')' to close unit group"`, and column 11. Verified via manufactured-RED: temporarily changed the `Expect` message string, confirmed the test failed with the expected/actual mismatch, then reverted. | ✓ tests pass (270/270 ParserTests) |
| 2 | Medium | No test exercised 2+ levels of nested parenthesized unit groups (e.g. `1 m/(s*(kg/A))`); only one level (`1 m/(s/kg)`) was covered. | Added `ParseUnitAttachment_TwoLevelNestedParenGroup_DistributesDivisionAtEachLevel` for `1 m/(s*(kg/A))`, asserting all four factor exponents (`m=+1, s=-1, kg=-1, A=+1`) and the reconstructed `DisplayName`. Verified via manufactured-RED: temporarily flipped the inner-sign computation in `ParseUnitFactor` (`sign` instead of `-sign`), confirmed the test failed (`Expected: 1, Actual: -1`), then reverted. | ✓ tests pass |
| 3 | Medium | `NextTokenKind()` (Parser.cs:1592) was functionally identical to `TokenKindAt(1)` and was called from exactly one place (`AtUnitSeparator`), next to a direct `TokenKindAt(2)` call — duplicate logic introduced by this task's own diff. | Deleted `NextTokenKind()`; changed `AtUnitSeparator()`'s two call sites to `TokenKindAt(1)`; rewrote `TokenKindAt`'s doc comment to drop the now-stale reference to `NextTokenKind`. Confirmed the two methods were byte-for-byte equivalent (same `_pos + offset < _tokens.Count` bounds check, same `Eof` fallback) before deleting — the swap is a rename, not a semantic change. | ✓ full suite green (3903 tests, 0 failures) |
| 4 | Low | The new `#=>`-annotated block in `docs/golden/examples.md` (lines 719-723) had one comment marker one column off from the other three, deviating from the file's established convention of column-aligned `#=>` markers within a fenced block. | Added one space before `#=>` on line 720 so all four markers land at column 30. Confirmed `python3 scripts/gen-golden.py --check` still reports "fresh" (the generator strips whitespace around the marker before comparing), so no TSV regeneration was needed. | ✓ golden tests pass (464/464), corpus fresh |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (3903/3903: Core.Tests 2427, Integration.Tests 644, Golden.Tests 464, Repl.Tests 181, IO.Tests 187) |
| `dotnet format --verify-no-changes` | PASS |
| `python3 scripts/gen-golden.py --check` | PASS (fresh, 352 golden examples) |
| Coverage | 94.7% (Calc.Core.Tests root line-rate, ci-local.sh methodology; min 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `390597a` | test(parser): cover unclosed unit group and 2-level paren nesting | #1, #2 |
| `f2f8834` | refactor(parser): remove duplicate NextTokenKind in favor of TokenKindAt | #3 |
| `b75209c` | docs(golden): align #=> comment markers in P2-016 example block | #4 |

## Summary
4/4 findings resolved. 0 deferred. Fixes for #1 and #2 were verified to actually
bind the intended behavior (not vacuous assertions) via a manufactured-RED check:
each new test was confirmed to fail for the right reason against a deliberately
broken version of the corresponding production code, then the break was reverted.
Fix #3 was verified behavior-preserving by direct comparison of the two helper
methods' implementations before deletion. Fix #4 was verified not to require golden
corpus regeneration by running the generator's own `--check` mode. Full quality gate
is green.
