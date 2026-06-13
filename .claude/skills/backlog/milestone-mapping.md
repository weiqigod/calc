# Milestone Mapping

Milestones map 1:1 onto the implementation phases in `calc-unified-spec.md` §21.
Milestone `P<N>` = spec **Phase N**. Engineering guidance per phase is in
`calc-engineering-design.md` §12.

Slice counts are **estimates** to bound the Plan agent (±20%); the agent decides
the true decomposition. Only P1 carries a hand-drawn DAG — later phases get their
DAG when `/backlog` is run for them and the spec around them has firmed up.

---

## Phase 1 — Core Calculator (P1)

Task ID prefix `P1-`. The foundation: lexer, Pratt parser, tree-walking
evaluator, REPL, and CLI. Follow the engineering §12 build order — get the Pratt
parser and `decimal` arithmetic right before anything else.

| Capability Key | Description | Spec | Est. Slices |
|----------------|-------------|------|-------------|
| `scaffold_arithmetic` | Solution scaffold + lexer/parser/evaluator for `+ - * / ^ %`, precedence, parens, statement separators; `calc -e` works | §4–5, §21 | 3 |
| `bindings` | `let` (immutable, shadowing), environment/scope, `ans` | §4, §12 | 2 |
| `conditionals` | `if/then/else` expressions | §8, §12 | 1 |
| `functions` | Single-line function defs; then INDENT/DEDENT in lexer; then multi-line bodies | §8, §12 | 3 |
| `numbers` | Complex literals, scientific notation, hex/binary; NaN, division-by-zero→error, overflow→error, numeric promotion | §12 | 3 |
| `booleans_logic` | `true`/`false`, comparison operators, `&& \|\| !`, comparison chaining | §4, §12 | 2 |
| `math_functions` | sqrt/cbrt/abs/round/floor/ceil; trig + inverse; log/ln/log10/exp; atan2/sign/hypot/clamp/lerp/factorial/gcd/lcm/nCr/nPr; constants | §8 | 3 |
| `repl` | REPL loop, history, multiline continuation, `:quit/:help/:vars/:clear/:undo/:type/:info`, `:load/:reload/:watch/:unwatch/:reset` | §9 | 5 |
| `cli_core` | `-e`, `--repl`, stdin piping (script semantics), exit codes 0/2/3, reserved-word enforcement | §3, §12 | 3 |
| | | **Total** | **~25** |

### P1 Dependency Graph (DAG)

```
P1-001 (scaffold + arithmetic, calc -e)
   ├─ bindings ──┬─ conditionals ─── functions(single) ─┬─ INDENT/DEDENT ── multi-line bodies
   │             │                                       └─ math_functions
   ├─ numbers (complex, bases, NaN/divzero/overflow)
   ├─ booleans_logic
   └─ repl (needs bindings) ─── repl commands (:load/:watch need functions+bindings)

cli_core grows alongside: -e ships in P1-001; stdin piping + exit codes after the
evaluator is stable.
```

Everything roots at `scaffold_arithmetic` (P1-001), which creates the solution and
the first runnable `calc -e`. `bindings` unblocks the REPL and functions; the
lexer INDENT/DEDENT work is the prerequisite for multi-line function bodies and is
the trickiest part of the phase.

---

## Phase 2 — Units and Conversion (P2)

Task ID prefix `P2-`. Units become first-class. Depends on a stable evaluator and
value model from P1.

| Capability Key | Description | Spec | Est. Slices |
|----------------|-------------|------|-------------|
| `unit_attachment` | `5 m`, `9.8 m/s^2`; unit arithmetic with dimensional checking | §6 | 3 |
| `conversion` | `=>` operator, mixed-unit arithmetic (auto-convert to LHS), SI prefix auto-application | §6 | 3 |
| `unit_catalog` | Built-in categories (length, mass, time, speed, force, energy, …) | §6 | 1 |
| `temperature` | `toK/toCelsius/toFahrenheit`, `deltaC/deltaF`, temperature arithmetic rules | §6 | 2 |
| `custom_units` | `unit N = kg*m/s^2`; `withUnit` for dimensionless values | §6 | 2 |
| `complex_units` | Complex numbers with units (e.g. `(3+4i) Ohm`); `:units` REPL command | §6 | 1 |
| | | **Total** | **~12** |

---

## Phase 3 — Functions, Collections, and Linear Algebra (P3)

Task ID prefix `P3-`.

| Capability Key | Description | Spec | Est. Slices |
|----------------|-------------|------|-------------|
| `multiparam_functions` | Named functions with multiple parameters | §8 | 1 |
| `vectors` | Vectors, indexing, operations, empty-vector semantics | §7 | 2 |
| `construction` | `zeros/ones/identity/linspace`, ranges `[1..5]`, step ranges | §7 | 2 |
| `matrices` | `det/transpose/inv/dot/cross/norm`, `solve A b`, elementwise `.* ./ .^ .+ .-` | §7 | 3 |
| `comprehensions` | List comprehensions, filtered comprehensions, local scope | §7 | 2 |
| `lambdas` | Arrow lambdas, underscore shorthand (inline only) | §8a | 2 |
| `higher_order` | `map/filter/reduce/zipWith/sortBy` | §7 | 2 |
| `collection_ops` | `sort/reverse/take/drop/first/last/unique/zip/flatten/contains/length` | §7 | 2 |
| `statistics` | `sum/mean/median/stdev/variance/count/min/max` + nan-skipping variants; `any/all` | §7 | 3 |
| `unit_aware_collections` | Collections carrying units | §7 | 1 |
| | | **Total** | **~20** |

---

## Phase 4 — I/O, Batch, and Data Import (P4)

Task ID prefix `P4-`. The first phase that touches `Calc.IO`.

| Capability Key | Description | Spec | Est. Slices |
|----------------|-------------|------|-------------|
| `batch_mode` | `-f FILE` (repeatable), `--continue`, batch error handling | §3, §11, §14 | 2 |
| `output_formats` | `--format text\|json`, notation modes (auto/scientific/engineering), `-o FILE` | §10 | 3 |
| `csv_pipeline` | `load` of CSV/TSV: header parsing, column extraction, sanitization, NaN handling | §11 | 3 |
| `json_pipeline` | `load` of JSON: seed format, plain objects, tabular arrays, type mapping | §11 | 2 |
| `json_output` | JSON output schema (scalars, complex, vectors, matrices, units), high-precision serialization | §10 | 2 |
| `io_errors_timeout` | Data-import errors, `--timeout`, exit codes 4/5/130 | §3, §11 | 1 |
| | | **Total** | **~13** |

---

## Phase 5 — Polish and Configuration (P5)

Task ID prefix `P5-`.

| Capability Key | Description | Spec | Est. Slices |
|----------------|-------------|------|-------------|
| `error_polish` | Spans, hints, did-you-mean; full `ErrorKind` coverage (domain, singular-matrix, etc.) | §13 | 2 |
| `tab_completion` | Completion for functions, variables, units, REPL commands | §9 | 1 |
| `help_system` | Help with function signatures | §9 | 1 |
| `configuration` | `config.toml`, `init.calc` startup script | §15 | 2 |
| `modes` | `--strict` (incl. underflow warnings), `--lang-version`, script pragmas | §3, §12 | 2 |
| `cli_flags` | `--base/--angle/--precision/--complex/--show-expr/--log-level` | §3 | 2 |
| `perf_warnings` | Performance warnings for large data | §17 | 1 |
| | | **Total** | **~11** |

---

## Notes

- **Always-runnable** governs slicing: every task ends at a runnable `calc`
  invocation, never at "a layer is done." See `docs/DEVELOPMENT_PHILOSOPHY.md`.
- **Invisible, not broken**: a phase's features are not exposed (no flag, no
  syntax accepted-then-failed) until their slice lands.
- When you run `/backlog P<N>`, re-read the spec sections above — they are the
  source of truth, and this mapping is only a planning scaffold.
