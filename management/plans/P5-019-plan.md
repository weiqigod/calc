# P5-019 — Parser fuzz and performance acceptance gates

## Contract

Spec §22 requires one million random parser inputs with no crashes. Spec §18 separately sets
three machine-sensitive performance targets: process startup below 60 ms on a typical laptop,
warm trivial evaluation below 1 ms, and 1000×1000 float64 matrix work within memory.

## Design

1. Add a deterministic xUnit fuzz harness that generates syntactically well-formed token
   objects in arbitrary sequences, always appends EOF, and accepts either a parsed program or
   any modeled `CalcError`. Every other exception fails with seed, case index, and token trace.
2. Use a fixed, locally implemented PRNG so a seed reproduces the same stream across runtimes.
   Generate one case at a time to keep memory bounded independently of case count.
3. Run 10,000 cases in ordinary CI as a fast deterministic tripwire. Provide a wrapper whose
   default is the normative 1,000,000-case acceptance run.
4. Add a separate Release performance harness. Measure process startup, amortized in-process
   parse/evaluate throughput, and peak RSS for a 1000×1000 float64 matrix workload separately.
5. Keep wall-clock/RSS thresholds out of default CI. Record the exact environment and results
   in `docs/PERFORMANCE.md` after running the normative commands.

## TDD and verification sequence

1. Add and run the deterministic fuzz test at 10,000 then 100,000 cases.
2. If an unmodeled exception appears, minimize it, add a fixed regression, and repair first.
3. Run the one-million-case command and record seed, cases, modeled-error count, valid count,
   runtime, OS, architecture, and .NET version.
4. Run all three Release performance measurements and record direct current evidence.
5. Wire only the 10,000-case deterministic fuzz tripwire into local CI.

## Non-regression requirements

- Fuzz input tokens carry valid payload types; failures must test parser totality, not violate
  the lexer-to-parser token contract.
- The million-case run uses bounded memory and requires no network or paid service.
- Machine-sensitive performance evidence is reproducible but not a flaky merge blocker.
