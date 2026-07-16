# P5-020 — Reconcile v1 specification and prove final conformance

## Contract

The final v1 claim must be falsifiable: every normative product-spec section maps to current
code and executable evidence, while §24 remains explicitly post-MVP. The specification must
not simultaneously require and prohibit the shipped config, history, completion, load, watch,
or output-file behavior.

## Reconciliation decisions

1. Security constrains script-visible capabilities, not the documented CLI/REPL host shell.
   Controlled reads are explicit `-f`/`load`/`:load`/`:watch`, config/init/history, and
   interactive path completion. Controlled writes are explicit `-o` and bounded REPL history.
   There is still no network, host-language eval, general script filesystem API, or computed
   load path.
2. Add `--notation` to the canonical CLI table and describe current `--show-expr` text/JSON
   behavior consistently.
3. Align product and engineering grammars for custom-unit coefficients and grouped unit
   expressions.
4. State that v1 supports language version 1.0; release SemVer and language compatibility are
   separate concepts.
5. Treat the NativeAOT executable as the release/startup target and framework-dependent DLLs
   as development artifacts.

## Verification sequence

1. Audit every product-spec heading (§0–§25) and link it to implementation modules, tests,
   generated golden coverage, or the explicit post-MVP list.
2. Search the production dependency graph for prohibited network/runtime-code-execution APIs.
3. Review the complete diff for correctness, boundary violations, public documentation, and
   task-state consistency; fix findings before verification.
4. Run task validation, backlog reconciliation, golden freshness, format, full tests, smoke,
   coverage, the million-case fuzz command, and NativeAOT performance acceptance.
5. Write the final conformance report, changelog entries, per-slice verification notes, and
   mark all remediation tasks done only after every gate passes.
