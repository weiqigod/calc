# P4-015 — Propagate warnings through in-script loads

## Contract

The three load entry points share one import pipeline. An import reached from a calc script
must therefore surface the same non-fatal advisories as a direct data-file load, while keeping
the load statement silent on stdout and preserving successful exit status. Warnings from
nested scripts remain in evaluation order and appear once.

## Design

1. Extend Core's `ImportResult` with a never-default warning view so Calc.IO can carry import
   and file-size advisories without introducing an IO dependency into Calc.Core.
2. Convert CSV/JSON advisory strings to `CalcWarning("import", message)` only at the Core/IO
   boundary; retain the existing direct-load presentation.
3. Attach the 10 MB advisory when the resolver reads any nested file, including `.calc`.
4. In `Evaluator.EvaluateLoad`, append the resolved file's warnings before evaluating a nested
   script or merging data bindings. Nested evaluator warnings are then appended naturally,
   preserving depth-first source order without duplication.
5. Let `ScriptLoader.Load` retain evaluation warnings in `LoadResult`, and route script-load
   warnings to the REPL diagnostic channel.

## TDD sequence

1. RED IO tests: embedded messy CSV and skipped JSON warnings reach `SessionResult` and nested
   script warnings retain source order exactly once.
2. RED real-CLI test: `calc -f analysis.calc` writes import warnings to stderr and exits zero.
3. GREEN: add warning transport to `ImportResult` and merge in `Evaluator`.
4. GREEN: preserve warnings through `ScriptLoader.Load`/REPL and file-size advisories.
5. Run focused Core, IO, REPL, integration, and full regressions.

## Non-regression requirements

- `load` remains silent on stdout in scripts.
- Direct `-f data.csv` and `:load data.csv` output remains unchanged.
- `--log-level error` suppresses imported advisories without suppressing errors.
- Warning propagation does not affect bindings, rollback behavior, or exit codes.
