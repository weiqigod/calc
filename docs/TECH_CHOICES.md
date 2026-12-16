# Tech Choices

Concise record of the language, tooling, and convention choices for calc. The
authoritative *rationale* for the internal design lives in
`calc-engineering-design.md`; this file is the quick reference and the place to
record choices that are not obvious from the code.

## Language and Runtime

- **C# 15 on .NET 11.** Records, sealed discriminated unions, pattern matching,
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
│   ├── Calc.Core/   # Lexing, Parsing, Ast, Types, Evaluation, Units, Functions, Numerics, Plotting, Presentation, Errors — ZERO I/O deps
│   ├── Calc.IO/     # CSV/TSV/JSON pipelines, script/config loading, SVG export
│   ├── Calc.Repl/   # REPL loop, line editor, tab completion, commands
│   ├── Calc.Lsp/    # Zero-dependency LSP 3.17 language server (`calc --lsp`)
│   └── Calc.Cli/    # Entry point + CLI argument parsing only
├── editors/
│   └── vscode/      # Zero-dependency VS Code extension (TextMate + LSP + Live Preview)
└── tests/
    ├── Calc.Core.Tests/
    ├── Calc.IO.Tests/
    ├── Calc.Repl.Tests/
    ├── Calc.Lsp.Tests/
    ├── Calc.Integration.Tests/   # End-to-end against the real binary
    ├── Calc.Golden.Tests/        # Spec-example golden tests
    └── Calc.TestSupport/         # Shared in-memory test fixtures
```

Dependency flow is strictly one-way: `Calc.Cli → Calc.Repl / Calc.Lsp → Calc.IO → Calc.Core`.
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
| VS Code grammar & LSP | `python scripts/gen-vscode-grammar.py --check`, `node --test editors/vscode/test/extension.test.mjs` |
| Smoke | `./smoke/run.sh` |
| Release binary | `./scripts/publish.sh` (self-contained NativeAOT) |
| Parser acceptance fuzz | `./scripts/parser-fuzz.sh` (1,000,000 seeded cases) |
| Spec performance evidence | `./scripts/spec-performance.sh` (machine-sensitive) |
| Authoritative gate | `./scripts/ci-local.sh` |

## Dependencies (engineering §15)

Standard library first; NativeAOT-compatible everywhere:
- **`Calc.Core`, `Calc.Repl`, `Calc.Lsp`, `Calc.Cli`:** zero external NuGet dependencies.
  All numerical routines (QR, Cholesky, SVD, eigenvalues, FFT, Gauss–Kronrod quadrature,
  RK4/RK45 ODEs, dual-number autodiff, Braille/SVG plotting, MathML/LaTeX/HTML/Markdown
  rendering) and the LSP JSON-RPC layer are implemented in pure C# on the .NET BCL.
- **`Calc.IO`:** `Tommy` (3.1.2) for `config.toml` parsing.
- **Tests:** `xunit`, `FsCheck.Xunit`, `coverlet.collector`.
