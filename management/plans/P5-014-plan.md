# P5-014 Implementation Plan

1. Add failing Session, golden, and real-CLI tests using the spec's Quick Start script verbatim.
2. Teach the shared script chunker to recognize standalone colon directives before lexing expressions.
3. Apply `:precision`, `:angle`, and `:base` to the live Session, with clear modelled errors for invalid or REPL-only directives.
4. Route normal and continue-mode text scripts through the shared batch evaluator while preserving existing REPL behavior.
5. Verify the directives persist for later expressions and loaded scripts.
