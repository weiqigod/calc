# P3-025 — Complete unit algebra for vectors and matrices

## Contract

Spec §6 says unit arithmetic follows the ordinary algebra rules, and §6's imported-data
workflow says every subsequent operation on an annotated collection carries its unit through.
Collections store one shared unit on the container and dimensionless magnitudes in their
elements, so every collection operator must combine the container-level unit exactly once.

The conformance audit reproduced silent drops in vector/scalar multiplication, elementwise
power, matrix multiplication, and all linear-algebra functions except `norm`.

## Unit laws

- Addition/subtraction: compatible dimensions only; adopt the left collection's unit and
  convert the right magnitude into its scale.
- Multiplication/division: add/subtract dimension exponents and apply any scale fix-up once.
- Integer scalar power: raise the collection unit to the exponent; reject a unit-bearing or
  fractional exponent for a unit-bearing base.
- Matrix multiplication: result unit is `leftUnit * rightUnit`.
- `norm(v)`: `unit(v)`.
- `dot(v,w)` and `cross(v,w)`: `unit(v) * unit(w)`.
- `det(M)`: `unit(M)^rows`.
- `inv(M)`: `unit(M)^-1`.
- `solve(A,b)`: `unit(b) / unit(A)`.

## TDD sequence

1. Add real-session RED tests for scalar broadcast, dotted vector/matrix operations, and
   matrix multiplication, including cancellation scale fix-ups and mismatch errors.
2. Centralize container unit combination and attach the result after element arithmetic.
3. Add RED tests for every linear-algebra unit law in both decimal and float64 modes.
4. Thread units through built-in kernels without attaching them to individual elements.
5. Run targeted, Core, golden, and full solution suites; then review for every path that
   constructs a `VectorValue` or `MatrixValue` from unit-bearing operands.

## Non-regression requirements

- Dimensionless collection output remains byte-identical.
- Container units never get duplicated onto elements.
- NaN, arity, shape, empty, singular, strict, and float64 behavior remains unchanged.
- No new dependency or external service is required.
