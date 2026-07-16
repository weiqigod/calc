# Tech Choices

Concise record of the language, tooling, and convention choices for calc. The
authoritative *rationale* for the internal design lives in
`calc-engineering-design.md`; this file is the quick reference and the place to
record choices that are not obvious from the code.

## Language and Runtime

- **C# 14 on .NET 10.** Records, sealed discriminated unions, pattern matching,
  nullable reference types, and `ImmutableArray<T>` are load-bearing for the
  value model (engineering §2).
- **`decimal` is the primary numeric type** (28–29 significant digits, exact
  base-10) so that `0.1 + 0.2 == 0.3`. The `--float64` engine is a separate,
  opt-in `double` path for large-matrix performance — not a fallback.
- **NativeAOT is the release format.** `scripts/publish.sh` produces the
  self-contained `calc` executable. Framework-dependent builds remain the fast
  development path; the published binary is the distribution and startup-performance path.

## Solution Layout (engineering §1)

```
Calc.sln
├── src/
│   ├── Calc.Core/   # Lexer, Parser, Ast, Types, Evaluation, Units, Functions, Errors — ZERO I/O deps
│   ├── Calc.IO/     # CSV/JSON pipelines, script loading
│   ├── Calc.Repl/   # REPL loop, line editor, tab completion, commands
│   └── Calc.Cli/    # Entry point + CLI argument parsing only
└── tests/
    ├── Calc.Core.Tests/
    ├── Calc.IO.Tests/
    ├── Calc.Integration.Tests/   # End-to-end against the real binary
    └── Calc.Golden.Tests/        # Spec-example golden tests
```

Dependency flow is strictly one-way: `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core`.
`Calc.Core` must remain embeddable and testable in isolation.

## Parsing

- **Pratt parser** (top-down operator precedence) over the 12-level binding-power
  table in engineering §4.2. Build and test all precedence levels before adding
  features.

## Errors

- User-facing failures throw **`CalcError`** carrying `ErrorKind`, `SourceSpan`,
  and optional `Hint`/`Suggestion`. Plain exceptions are reserved for programmer
  bugs. Did-you-mean suggestions use Levenshtein distance ≤ 2.

## Testing

- **xUnit** (decided over NUnit — spec §25 Design Decisions Log).
- **FsCheck.Xunit** for property-based tests.
- Four test layers: golden (spec examples), property (identities/algebra),
  parser fuzzing (1M inputs, no crashes), and CLI integration (real binary,
  flags, exit codes, REPL sequences).
- Table-driven via `[Theory]` + `[InlineData]`/`[MemberData]`. Name pattern:
  `Method_Scenario_Expected`.

## Tooling

| Concern | Tool |
|---------|------|
| Build / test | `dotnet build`, `dotnet test` |
| Coverage | coverlet (`--collect:"XPlat Code Coverage"`), threshold ≥ 80% |
| Format / lint | `dotnet format --verify-no-changes` + Roslyn analyzers (warnings as errors) |
| Smoke | `./smoke/run.sh` |
| Release binary | `./scripts/publish.sh` (self-contained NativeAOT) |
| Parser acceptance fuzz | `./scripts/parser-fuzz.sh` (1,000,000 seeded cases) |
| Spec performance evidence | `./scripts/spec-performance.sh` (machine-sensitive) |
| Authoritative gate | `./scripts/ci-local.sh` |

## Sanctioned Dependencies (engineering §15)

Standard library first. Beyond it: `System.Collections.Immutable`, a REPL line
editor (e.g. `Spectre.Console`), `xunit` + `FsCheck.Xunit`, `System.Text.Json`
(Phase 4), a TOML parser such as `Tomlet`/`Tommy` (Phase 5), and
`MathNet.Numerics` only for the optional float64 matrix path. Evaluate every
addition against its cost.
