# Implementation Plan: P1-033

## Goal

Make `:vars` render live user bindings in definition order. Rebinding a name moves it
to the newest position, while `ans` remains excluded and script-loader binding diffs
remain order-insensitive.

## TDD sequence

1. Add session and REPL regression tests for definition order, rebinding, and `ans`.
2. Extend the immutable `Environment` with explicit binding-order state and preserve it
   across `Bind`, `Unbind`, snapshots, undo, clear, and imports.
3. Remove `Session.Bindings`' alphabetical sort and update its public contract.
4. Document the ordering and rebinding rule in product spec section 9.
5. Run targeted Core/Repl tests, then the full repository gate during final verification.

## Compatibility checks

- `Session.BindingNames` remains explicitly ordinal-sorted for script-loader set diffs.
- `ScriptLoader` converts before-state summaries to a dictionary and compares by name,
  so changing display order does not alter load/reload semantics.
- Immutable environment snapshots retain their own order arrays, preserving `:undo`.
