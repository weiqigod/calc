# Code Review: P4-012

**Task:** Support nested loading of `.calc` files
**Reviewer:** AI
**Date:** 2026-07-16
**Branch:** feature/P1-033-complete-remaining-backlog
**Verdict:** PASS

## Findings

None.

## Review Notes

Nested scripts flow through the injected Core/IO resolver boundary, preserving `Calc.Core`'s zero-I/O rule. Canonical paths provide deterministic circular-load detection, relative paths resolve from the containing script, imported bindings merge through the existing provenance path, and nested errors retain source-file attribution. Nested data loads remain on the established path.

## Quality Gate

Full local CI PASS; integration coverage includes success, nested parse failure, and circular load.
