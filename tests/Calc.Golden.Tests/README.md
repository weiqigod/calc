# Calc.Golden.Tests

Spec-as-oracle golden tests. The spec's worked examples *are* the test suite.

## How it works

1. Annotated examples live in `calc-unified-spec.md` and `docs/golden/*.md` as
   `<input>  #=> <expected>` lines inside code fences.
2. `scripts/gen-golden.py` extracts them into `golden-examples.tsv` (generated —
   do not hand-edit).
3. `SpecGoldenTests.cs` reads the TSV and asserts each example against the real
   evaluator via the `CalcRunner.Evaluate` seam.
4. CI runs `gen-golden.py --check` so the corpus can never drift from the source.

This corpus cannot be faked: the cases are machine-generated from the source of
truth, and the freshness check fails the build if they're out of sync.

## Wiring (part of P1-001 scaffold scope)

When the solution is scaffolded, create `Calc.Golden.Tests.csproj` here that:

- references `Calc.Core` (and `Calc.Cli`/runner if evaluation routes through it),
- copies the corpus to the output directory:

  ```xml
  <ItemGroup>
    <None Include="golden-examples.tsv" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
  ```

- provides the `CalcRunner.Evaluate(string input) -> string` adapter that
  evaluates an expression and formats the result exactly as the CLI prints it:

  ```csharp
  namespace Calc.Golden.Tests;
  public static class CalcRunner
  {
      public static string Evaluate(string input) => /* Interpreter + formatter */;
  }
  ```

Until then, `SpecGoldenTests.cs` is inert (no csproj includes it).

## Provisional outputs

Seed expected values in `docs/golden/examples.md` follow the spec's documented
formatting. The formatter lands in P1; the first golden run reconciles any
detail, and the corpus is the lock thereafter.
