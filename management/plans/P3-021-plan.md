# Implementation Plan: P3-021

Track callable bindings separately from general bound names in the parser. A following
bracket starts an argument for built-ins, undefined callees, and known user functions,
while an ordinary bound value keeps postfix indexing semantics. Seed callable names from
the live Session environment so the rule also works across REPL submissions. Lock parser,
Core, golden-error, and real-CLI behavior, including `v[1,2]` regression coverage.
