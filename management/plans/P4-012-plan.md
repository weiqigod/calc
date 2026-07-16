# P4-012 Implementation Plan

1. Add failing IO, golden, and CLI tests for nested script bindings, nested-source errors, and circular loads.
2. Extend the Core import protocol so a resolver can return script source plus a resolver scoped to that script.
3. Evaluate nested source against the caller's environment while preserving settings, cancellation, warnings, and the innermost file span.
4. Track canonical paths through `ScriptLoader` and seed the root path on both `ScriptLoader.Load` and CLI `-f` paths.
5. Run affected suites and the real CLI observables before final project verification.
