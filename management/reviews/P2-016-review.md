# Code Review: P2-016

**Task:** Add missing mol (amount-of-substance) unit to the built-in catalog
**Reviewer:** AI
**Date:** 2026-07-05
**Branch:** feature/P2-016-add-mol-unit
**Iteration:** 2 (post-`/improve`)

## Verdict: PASS

## Findings

None.

## Verification of Iteration-1 Fixes

| # | Severity | Original Finding | Fix Commit | Verification |
|---|----------|------------------|------------|--------------|
| 1 | High | `Expect(RParen, "expected ')' to close unit group")` failure path (unclosed paren group) had zero test coverage. | `390597a` | `ParseUnitAttachment_UnclosedParenGroup_RaisesParseError` added (`tests/Calc.Core.Tests/ParserTests.cs`), asserting `ErrorKind.Parse`, the exact message, and column 11 for `"1 J/(mol*K"`. Re-ran in isolation: passes. Confirmed `Expect`'s throw (`Parser.cs:1600-1608`) uses `Current.Span` (the EOF token) when `RParen` is missing, matching the asserted column. Traced the manufactured-RED claim in the improvement report and it is consistent with the code shape. |
| 2 | Medium | No test exercised 2+ levels of nested parenthesized unit groups. | `390597a` | `ParseUnitAttachment_TwoLevelNestedParenGroup_DistributesDivisionAtEachLevel` added for `"1 m/(s*(kg/A))"`, asserting all four factor exponents (`m=+1, s=-1, kg=-1, A=+1`) and `DisplayName`. Re-ran in isolation: passes. Hand-verified the sign algebra independently: `m/(s*(kg/A))` = `m/(s*kg/A)` = `m*A/(s*kg)` → `m^+1, s^-1, kg^-1, A^+1` — matches the assertion. |
| 3 | Medium | `NextTokenKind()` was functionally identical to `TokenKindAt(1)`, called from exactly one place next to a direct `TokenKindAt(2)` call — duplicate logic from this task's own diff. | `f2f8834` | `git grep -n "NextTokenKind" -- '*.cs'` returns no matches — fully removed from all tracked source and test files (only pre-existing gitignored `TestResults/*.xml` build artifacts from prior runs still mention it, which is expected and irrelevant). Both call sites in the new `AtUnitSeparator()` helper now use `TokenKindAt(1)`/`TokenKindAt(2)` consistently. `AtUnitSeparator()` is itself shared between `ParseUnitExpr`'s outer loop and `ParseUnitFactor`'s inner (in-group) loop — a net reduction in duplication versus iteration 1's diff, which had inlined the same condition twice. |
| 4 | Low | New `#=>` block in `docs/golden/examples.md` had one comment marker one column off from the other three. | `b75209c` | All four markers in the `## Amount-of-substance unit and ideal-gas constant` block now land at the same column. `gen-golden.py --check` still reports "fresh" (whitespace around `#=>` is normalized by the generator), confirmed by the full `ci-local.sh` run below. |

All four fixes are real, targeted, and verified independently (not just re-reading the improvement report) — re-ran the two new/changed test methods directly, grepped for dead references, and re-diffed the markdown.

## Fresh Full Review (iteration 2, not limited to the four findings)

- **Pre-audit gate:** `./scripts/ci-local.sh` — full PASS. Build: 0 warnings/errors. Tests: 3903/3903 passing (Core 2427, Integration 644, Golden 464, Repl 181, IO 187). Coverage: 94.7% (min 80%). `dotnet format --verify-no-changes`: clean. `smoke/run.sh`: PASS (22/22 checks, including all pre-existing REPL/CLI/complex-number/logical smoke cases — no regression).
- **Call-site audit of `ParseUnitExpr`:** all five call sites (`unit` statement RHS, `withUnit` arg1, postfix unit attachment, `=>` conversion target, and the public `ParseUnitExpression()` used by `Calc.IO` for CSV unit columns) route through the same extended parser, so the parenthesized-group feature is available uniformly; none of the non-postfix call sites needed or received special-casing, matching the plan's "additive-only, superset guard" claim.
- **Dimension/data correctness:** `units.tsv`'s new `mol` row (`0 0 0 0 0 1 0 0 0 1 0`) matches the file's own documented column order (`L M T I Th N J A D Scale Offset`) and the `UnitDimension` record's field order (`Amount` is constructed from column index 6, confirmed in `UnitCatalog.cs:243`). `IsBaseUnit`'s pre-existing `(0,0,0,0,0,1,0,0,0) => true` branch and `ExtractCategoryName`'s "first word after `#`" logic are unmodified and correctly activate for `mol`/`"amount"` with zero code changes, exactly as claimed.
- **Boundary/edge cases spot-checked live against the built binary** (beyond the shipped test suite): `1 J/()` (empty group) → clean `Error[parse] ... unexpected token ')'`, exit 2, no crash. `10 m / (2 s)` still evaluates arithmetically (`5.0 m/s`), confirming the value-vs-unit-group disambiguation guard holds. A grammar-boundary case, `8.314 J/(mol*K)^2`, produces `69.122596 J/(mol*K)^2` (value correctly squared; unit *display* string not distributed) — traced this to the **evaluator's pre-existing `Pow`-of-unit-attached-value display path**, not this diff: reproduces identically with an ordinary value-level group, `(5 m/s)^2` → `25 m/s^2` (same non-distributed-exponent display shape), and this diff touches only `Parser.cs`/`units.tsv` in `src/Calc.Core` — no `Evaluator.cs` changes at all. Out of scope for P2-016 and not a regression it introduces.
- **Dead code / duplication:** no remaining references to the deleted `NextTokenKind` anywhere in tracked files. No other duplicate lookahead logic found elsewhere in `Parser.cs`.
- **Module boundaries:** all production changes confined to `src/Calc.Core/Parsing/Parser.cs` and `src/Calc.Core/Units/units.tsv` — no I/O/console dependency introduced, one-way dependency flow preserved.
- **Spec/doc consistency:** `calc-unified-spec.md` grammar (`unit_expr`/`unit_factor`) and "Supported Unit Categories" list, and `CHANGELOG.md`, all updated accurately and consistently with the shipped behavior (verified by direct diff read, not just the plan's description).
- **Task/backlog bookkeeping:** `management/tasks/P2-016.yaml` and `management/backlog.yaml` both correctly show `status: review`, `branch: feature/P2-016-add-mol-unit`, `planned_date: 2026-07-05` — consistent with each other and with git state.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All error paths (`Parse` for malformed/unclosed groups, `UnitMismatch` for `1 mol => kg`, `UnknownUnit` for unresolvable atoms) raise `CalcError` with the correct `ErrorKind`, a `SourceSpan`, and a descriptive message. No swallowed exceptions. The one previously-uncovered path (unclosed group) is now tested. |
| Input Validation | PASS | Empty group, unclosed group, and value-vs-unit-group disambiguation all fail gracefully or parse correctly; verified live against the binary in addition to the test suite. |
| Naming | PASS | `ParseUnitFactor`, `AtUnitSeparator`, `TokenKindAt` are PascalCase, non-stuttering, intention-revealing private helpers. No public API surface changed. |
| Code Organization | PASS | Confined to `Calc.Core.Parsing` and unit data; no boundary violation; the iteration-2 fix removed the last piece of duplicated lookahead logic. |
| Correctness | PASS | Dimension algebra independently re-derived for both the 1-level (`/(mol*K)`, `/(s/kg)`) and 2-level (`/(s*(kg/A))`) nesting cases; span-truncation fix verified; `mol` catalog row verified against the TSV's own documented column order. |
| Test Quality | PASS | Both previously-missing paths (unclosed group, 2-level nesting) now have dedicated, specific tests with non-vacuous assertions (exact `ErrorKind`, exact message, exact column; exact per-factor exponents and reconstructed `DisplayName`). All four task behaviors have direct unit + integration test coverage. Golden corpus fresh. |

## Test Coverage
- Overall project line coverage: 94.7% (min 80%) — `./scripts/ci-local.sh` gate passes.
- All four task behaviors (attach amount dimension, ideal-gas-law parse/eval, SI-prefix round-trip, dimension-mismatch error) have direct tests at the parser, evaluator, and CLI-integration layers, plus golden examples for the happy-path cases.
- No remaining coverage gaps identified in this pass.

## Summary
Both correctness (the `mol` catalog row and the `unit_factor = unit_atom | '(' unit_expr ')'` parser extension) and the two real test-coverage gaps from iteration 1 hold up under independent re-verification: I re-ran the two new regression tests in isolation, re-derived the dimension algebra by hand for both fixed cases, confirmed the dead `NextTokenKind` helper is fully gone from tracked sources, and re-ran the full CI gate (3903/3903 tests, 94.7% coverage, clean format, clean smoke). A fresh pass beyond the four original findings turned up no new issues; one exponent-after-paren-group display quirk was investigated and traced to pre-existing, out-of-scope evaluator behavior unrelated to this diff (reproduces identically without any unit-group parens at all). The task is complete and ready for `/verify`.
