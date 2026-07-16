# P5-020 Final v1 Conformance Verification

**Date:** 2026-07-16

**Branch:** `feature/P1-033-complete-remaining-backlog`

**Decision:** PASS — every normative v1 requirement in `calc-unified-spec.md` §§0–23 is implemented and has executable or static evidence. Section 24 is explicitly Post-MVP and is excluded from v1 conformance.

## Final gates

| Gate | Result |
|---|---|
| `scripts/ci-local.sh` | PASS |
| Build | PASS, 0 warnings, 0 errors |
| Tests | PASS, 4,095 total: Core 2,557; Integration 679; Golden 474; I/O 198; REPL 187 |
| Line coverage | 87.0% (minimum 80%) |
| Task schema / backlog reconciliation | PASS, 112 task files |
| Generated golden corpus | Fresh, 354 generated examples |
| Format / smoke | PASS |
| Parser acceptance fuzz | PASS, 1,000,000 cases, seed 12648430, 0 unmodeled exceptions |
| NativeAOT performance | PASS: startup 0.00 s, trivial evaluation 0.002 ms, 1000×1000 float64 matrix workflow 0.01 s / 25.8 MB |

## Requirement matrix

| Product spec | Status | Implementation and evidence |
|---|---|---|
| §§0–2 product contract and Quick Start | PASS | `Calc.Cli`, `Session`, the smoke suite, `SpecGoldenTests`, and real-binary integration tests cover calculator, script, unit, function, and pipeline workflows. The Quick Start unit/function examples are dimensionally valid and executable. |
| §3 CLI reference | PASS | `src/Calc.Cli/Program.cs` parses and applies every documented flag, stdin/file ordering, output routing, timeout, SIGINT, and exit-code rule. `CliTests` exercises valid, invalid, missing-argument, batch, piped, and real-file paths. |
| §§4–5 language and precedence | PASS | `Lexer`, Pratt `Parser`, AST, and `Evaluator` cover literals, bindings, conditionals, comments, separators, application, unary/binary/logical/dotted/conversion precedence, and modeled syntax errors. Lexer/parser/property tests lock tokenization and AST behavior. |
| §6 units | PASS | `UnitCatalog`, `UnitRegistry`, `UnitArithmetic`, `TemperatureRules`, evaluator unit attachment/conversion, custom units, prefixes, complex units, and `withUnit` cover the complete catalog and dimensional rules. Unit property tests and `UnitCollectionAlgebraTests` cover scalar and collection algebra. |
| §7 collections | PASS | Immutable vectors/matrices, ranges, comprehensions, construction, indexing, aggregation, statistics, NaN variants, collection operations, dotted arithmetic, and linear algebra are implemented in `Evaluator`/`BuiltinFunctions`. Core, golden, and CLI tests cover happy paths, shape errors, empty inputs, NaN, float64, and units. |
| §§8–8a functions and lambdas | PASS | Named multi-parameter functions, lexical scope, closures, local bindings, no currying/recursion, inline arrow/underscore lambdas, and HOFs are implemented. Built-ins are accepted as HOF callables while user bindings retain normal shadowing priority. |
| §9 REPL | PASS | `ReplEngine`, `ReplCommands`, `ScriptCommands`, completion, watch/reload/reset, multiline handling, bounded persisted history, and Up/Down history navigation cover the interactive contract. REPL unit and real-process integration suites pass. |
| §10 output | PASS | Text/JSON formatters cover notation, precision, integer bases, complex/collection/unit schemas, high-precision `repr`, errors, and `--show-expr` across batch, file, pipe, continue, and REPL paths. Golden output is fresh. |
| §11 data import | PASS | `ScriptLoader`, CSV/TSV and JSON pipelines implement all documented shapes, header sanitization, NaN, unit annotations, nesting/file/column limits, warnings, and error mapping. Direct and nested loads preserve warnings exactly once. |
| §12 detailed semantics | PASS | Session/evaluator tests cover promotion, overflow, division/modulo, NaN, comparison, shadowing, reserved names, load/withUnit, language versions, and scope. Collection comparison and all audited user failures are modeled `CalcError` outcomes. |
| §13 error model | PASS | Closed `ErrorKind`, source spans, caret rendering, hints/suggestions, call-site attribution, warnings, log filtering, and exit-code mapping are implemented. No production user path found in the audit emits a stack trace or unmodeled exception. |
| §14 file mode | PASS | Repeatable mixed `-f`, shared state, `-e`/stdin ordering, nested literal-path loads, circular detection, continue/fail-fast behavior, and `-o` are covered by `ScriptLoaderTests`, golden workflows, and `CliTests`. |
| §15 configuration | PASS | XDG config/init/history paths, TOML parsing, precedence, nonfatal warnings, display settings, and enforced `history_size` are implemented. Future-commented keys remain intentionally inert as specified. |
| §16 practical examples | PASS | Every example carrying an expected result is covered by generated or hand-written golden tests; contextual grading, triples, material selection, temperature, data analysis, engineering, and file workflows have real integration coverage. Manual final checks matched the corrected spec outputs. |
| §17 system limits | PASS | Vector/matrix, recursion, syntactic nesting, file, CSV, JSON, line, and identifier limits are enforced with modeled errors. The 1,000-call guard covers user, built-in, and HOF callable paths; a 512-level delimiter preflight prevents parser stack overflow. |
| §18 performance | PASS | `scripts/publish.sh` produces the shipping NativeAOT binary; `scripts/spec-performance.sh` directly measures all three targets. Current machine evidence is recorded in `docs/PERFORMANCE.md`. |
| §19 security | PASS | Static audit found no production network, shell/process launch, dynamic-code, plugin-load, or native-call APIs. `Calc.Core` has no host I/O other than its embedded unit resource. Host reads/writes are restricted to the explicit documented file/config/history/completion paths. |
| §20 grammar | PASS | Product and engineering grammars now agree with lexer/parser behavior for strings, dotted operators, application, `withUnit`, coefficients, grouped unit expressions, and identifier character sets. Parser tests and the million-case fuzz exercise the implementation. |
| §21 implementation phases | PASS | All P1–P5 capability tasks and final remediation slices are implemented; `management/backlog.yaml` and task files are the traceability index. |
| §22 definition of done | PASS | Build, all tests, golden freshness, property tests, 1M fuzz, CLI/REPL integration, coverage, format, smoke, and performance evidence pass. |
| §23 versioning | PASS | v1 language version `1.0`, `--lang-version`, first-line pragmas, conflict handling, and usage-error mapping are implemented and tested. |
| §24 future enhancements | EXCLUDED | Explicitly labeled Post-MVP: currency/live rates, write-back, symbolic math, plotting, plugins, remote data, recursion/`let rec`, Unicode identifiers, and the other listed future items are not v1 requirements. |
| §25 design decisions | PASS | Non-normative rationale is internally consistent with the implemented language and the engineering design. |

## Static boundary audit

- Production search found no `HttpClient`, socket, web request, `Process.Start`, dynamic assembly load, scripting compiler, or P/Invoke use.
- Production dependency direction is `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core`; `Calc.Core` has no console or filesystem dependency.
- The only production directory enumeration is interactive path completion. Writes are explicit `-o` output and bounded REPL history.
- NativeAOT publish and real-binary smoke/performance tests prove the shipping path, not only framework-dependent development output.

## Remaining work

Zero normative v1 implementation items remain. Only the explicitly excluded §24 Post-MVP backlog remains.
