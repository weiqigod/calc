# P3-026 — Allow built-ins as higher-order callables

## Contract

Higher-order functions accept a named function wherever they accept a lambda. Built-in names
must therefore resolve through the same callable slot without becoming printable first-class
runtime values. A user binding with the same name remains authoritative.

## Design

1. Keep the existing AST-level callable model: higher-order arguments remain an `Identifier`,
   `ArrowLambda`, or user-defined `FunctionValue` lookup.
2. After checking the environment, resolve an unbound identifier against
   `BuiltinFunctions.IsBuiltin`.
3. Invoke through `BuiltinFunctions.Apply` with the active angle, complex, strict, and float64
   settings so behavior and errors match an ordinary direct call.
4. Pass exactly one value from `map`/`filter`/`sortBy` and exactly two from
   `reduce`/`zipWith`; let the built-in registry enforce its own arity contract.
5. Preserve shadowing: any environment binding, including a non-function value, prevents
   fallback to the built-in of the same name.

## TDD sequence

1. RED: `map sqrt`, `sortBy abs`, `reduce max`, and `zipWith hypot`.
2. RED: unary/binary arity mismatches and a user-defined `sqrt` shadow.
3. GREEN: add built-in cases to the one- and two-argument callable dispatchers.
4. Add real-CLI coverage and run Core/full regressions.

## Non-regression requirements

- Bare `sqrt` outside a higher-order callable position remains non-printable/undefined.
- Existing lambda and user-function call frames, errors, and shadowing remain unchanged.
- Built-in calls retain unit, strict, angle, complex, and float64 semantics.
