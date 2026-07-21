# Code Review: P2-017

**Task:** Implement the `--units on|off` CLI flag
**Reviewer:** AI
**Date:** 2026-07-16
**Branch:** feature/P1-033-complete-remaining-backlog
**Verdict:** PASS

## Findings

None.

## Review Notes

The flag is validated at the CLI boundary and threaded through immutable session/evaluator settings. Disabled mode retains syntax while removing unit metadata and dimensional checks, including conversion identity behavior; the default path is unchanged. Core, golden, and real-binary tests cover on/off/default, invalid values, help, arithmetic, and conversion.

## Quality Gate

`scripts/ci-local.sh`: PASS — 3,986 tests, 91.8% coverage, zero build warnings, format and smoke clean.
