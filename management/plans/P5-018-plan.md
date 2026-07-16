# P5-018 — Implement `--show-expr` for text output

## Contract

In text mode, `--show-expr` labels every printable result. A scalar `let x = 2` renders
`x = 2`; a bare `x + 2` renders `x + 2 = 4`. Unit formatting stays on the value side.
Functions, unit definitions, and `load` remain silent because they have no printable value.
Without the flag, all current text output is byte-identical.

## Design

1. Use the evaluator's existing statement-item stream, already used by JSON output, to retain
   binding names and AST source spans while committing one session environment.
2. Add an optional `showExpr` argument to session text evaluation. When enabled, format scalar
   bindings as `name = value` and bare expressions as `source slice = value`.
3. Thread the option through fail-fast scripts, continue mode, trailing `-e`, piped stdin, and
   the REPL engine. Preserve JSON's existing structured behavior.
4. Parse settings that accompany explicit `--repl`, and route flagged piped stdin through the
   normal batch session so flags are not lost.
5. Update help text to describe both text and JSON behavior.

## TDD sequence

1. RED Core tests for binding, expression, unit, default, script, and continue rendering.
2. RED real-CLI tests for `-e`, `.calc`, piped stdin, continue, and forced REPL paths.
3. GREEN: add item-aware text formatting in `Session` and thread the flag through callers.
4. Verify existing JSON output is unchanged and run all affected suites.

## Non-regression requirements

- Default text output remains byte-identical.
- Expression labels preserve the user's source spelling rather than pretty-printing the AST.
- Errors and warnings remain on stderr with unchanged exit codes.
- JSON shape and function-binding suppression remain unchanged.
