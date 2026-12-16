# calc

A command-line scientific and engineering calculator — with F#-inspired `let`
bindings, pipelines (`|>`), records, first-class closures, type-safe units that
carry dimensions through calculus and uncertainty propagation, exact 28-digit
decimal math, terminal Braille & SVG plotting, and structured (`text`/`json`/`csv`)
output composable with Unix pipelines.

calc is a single self-contained NativeAOT binary (`< 10 ms` startup). There is
no backend and no network component — it is offline by design.

```console
$ calc -e "9.8 m/s^2 * 3 s"
29.4 m/s^2*s

$ calc -e "(10 +- 0.1) m / (2 +- 0.05) s => km/h"
18 ± 0.484664832642 km/h

$ calc -e "deriv (t -> 0.5 * phys.g0 * t^2) (3 s)"
29.41995 m/s

$ calc -e "let f x = x^3 - 4*x^2 + 2*x + 7; autodiff f 3"
{ value: 4, deriv: 5 }
```

## Highlights (v2.0)

- **170+ built-in functions** across elementary, trig, hyperbolic, special
  functions (`gamma`, `lgamma`, `erf`, `erfc`, `beta`), bitwise ops,
  probability distributions (`normPdf`/`normCdf`/`normInv`, `binomPmf`,
  `poissonPmf`, `tCdf`), extended statistics (`percentile`, `iqr`, `cov`,
  `corr`, `cumsum`, `diff`, `weightedMean`), and NaN-skipping variants.
- **Units with dimensional checking & CODATA 2022 constants.** Attach a unit
  with a space (`5 m`, `9.8 m/s^2`), convert with `=>` (`100 km/h => m/s`),
  define custom units (`unit fortnight = 14 day`), and use exact SI physical
  constants via `phys.*` (`phys.c`, `phys.g0`, `phys.h`, `phys.hbar`,
  `phys.kB`, `phys.NA`, `phys.R`, `phys.G`, `phys.qe`, `phys.me`, `phys.mp`,
  `phys.eps0`, `phys.mu0`, `phys.sigma`).
- **Exact 28-digit decimal arithmetic** by default (`0.1 + 0.2 == 0.3`), plus
  an opt-in `--float64` binary64 engine for large-scale numerical workloads.
- **Expressive F#-inspired language** — immutable `let` bindings, multi-line
  functions, first-class closures, `if/then/else`, arrow & `_` lambdas,
  left-associative pipelines (`xs |> filter (_ > 0) |> mean`), immutable
  records (`{ q: Q, r: R }`, `res.q`, `keys r`), ranges, and comprehensions.
- **Unit-preserving calculus, root finding & ODEs** — Richardson-extrapolated
  `deriv`/`deriv2`/`grad`, adaptive Gauss–Kronrod `integrate`, sampled `trapz`,
  Brent's `root`/`minimize`, damped-Newton `fsolve`, fixed-step `rk4`/`rk4Trace`,
  and adaptive Dormand–Prince RK45 `ode`.
- **Advanced linear algebra, polynomials & FFT** — `qr`, `chol`, `lstsq`,
  `eig`/`eigvals`, `svd`, `pinv`, `rank`, `cond`, `trace`, `diag`, `outer`,
  `hstack`/`vstack`, `submatrix`, complex matrix `det`/`inv`/`solve`/`conjTranspose`,
  `polyfit`/`polyval`/`polyder`/`polyint`/`polyroots`, and arbitrary-length
  `fft`/`ifft`/`fftfreq` (with `Hz` units), `convolve`, `hann`/`hamming`.
- **28-digit forward-mode automatic differentiation & `±` uncertainty
  propagation** — exact dual-number `autodiff`, `adGrad`, `adJacobian` (through
  transcendentals, `if/then/else`, and units), plus automatic Gaussian error
  propagation with `+-` / `±` / `pm`, `nominal`, `uncertainty`, and `relErr`.
- **Deterministic Monte Carlo simulation** — seeded Xoshiro256\*\* PRNG
  (`randSeed`, `rand`, `randUniform`, `randNorm` with unit-bearing parameters).
- **Terminal Unicode Braille & standalone SVG plotting** — `plot`, `plotXY`,
  `plotMulti`, `semilogx`, `loglog`, `hist`, two-panel `bode` plots (Magnitude
  dB + unwrapped Phase deg), and standalone SVG export via `saveSvg`.
- **Three ways to run & five output formats** — one-shot (`-e`), interactive
  REPL, or batch over `.calc`/`.csv`/`.tsv`/`.json` files; emit human-readable
  text, `--format json`, `--format csv` tables, standalone interactive
  `--format html` notebooks (with native MathML & inline SVG plots), or
  `--format markdown` (`md`) reports with LaTeX equations.
- **NativeAOT Language Server (`calc --lsp`) & zero-dependency VS Code
  extension** — semantic highlighting, live `# => value` inlay hints, unit
  diagnostics + Quick Fixes, hover with SI dimensions, completions, and a
  side-by-side **Live Preview** panel rendering SVG plots and matrices.

## Requirements

- [.NET SDK 11.0](https://dotnet.microsoft.com/download) or later to build from
  source (pinned via `global.json`). Published NativeAOT binaries have zero
  runtime dependencies.

## Quick start

Run straight from source:

```bash
dotnet run --project src/Calc.Cli -- -e "2 + 3 * 4"   # prints 14
```

Everything after `--` is passed to `calc`.

### Build, release & package

Build a local self-contained NativeAOT binary:

```bash
./scripts/publish.sh
# or: ./scripts/publish.sh linux-x64 dist/linux-x64

./dist/osx-arm64/calc -e "2 + 2"        # prints 4
```

Cross-platform release archives (`osx-arm64`, `linux-x64`, `linux-arm64`,
`win-x64`) with `SHA256SUMS.txt`:

```bash
./scripts/release.sh --dry-run --all    # inspect planned commands & artifacts
./scripts/release.sh --rid osx-arm64    # build & archive for one RID
./scripts/release.sh --all              # build & archive all 4 release targets
```

Package the zero-dependency VS Code extension into a `.vsix` (uses `vsce` if
installed, otherwise a built-in zero-dependency Python 3 OPC packager):

```bash
./scripts/package-vscode.sh             # writes dist/release/calc-language-<ver>.vsix
```

A Homebrew formula template for macOS arm64 and Linux x64/arm64 release
tarballs lives at [`packaging/homebrew/calc.rb`](packaging/homebrew/calc.rb).

### Full capabilities showcase & dogfooding

Run the 14-chapter showcase to exercise every capability end-to-end (core math,
formats/JSON, dimensional units & temperatures, AC phasors, functions &
collections, linear algebra, CSV/TSV/JSON pipelines, REPL & `init.calc`,
`config.toml`, diagnostics & exit codes `0`/`2`/`3`/`4`/`5`, calculus & RK45
ODEs, QR/SVD/Eig/complex nodal analysis/FFT, autodiff & `±` uncertainty &
CODATA 2022 `phys.*`, and seeded Monte Carlo + Braille/Bode/SVG/`--format csv`):

```bash
./scripts/demo.sh                    # run all 14 chapters with live output
./scripts/demo.sh --list             # list available chapters
./scripts/demo.sh calculus autodiff  # run specific chapters
./scripts/demo.sh --pause            # presenter mode (pause between chapters)
./scripts/demo.sh --check            # strict dogfooding gate (219 assertions)
./scripts/demo.sh --binary ./dist/osx-arm64/calc --check  # dogfood NativeAOT binary
```

Individual runnable scripts (`01_` through `10_`) and datasets live under
[`sample/showcase/`](sample/showcase/).

### VS Code extension & Language Server (`calc --lsp`)

An offline, zero-dependency VS Code extension lives in
[`editors/vscode/`](editors/vscode/) and pairs with `calc --lsp`:

- **TextMate grammar** (synced with `Calc.Core` via
  `scripts/gen-vscode-grammar.py`) for `.calc` files and Markdown ` ```calc `
  code blocks
- **Semantic highlighting** (disambiguating physical units from shadowed
  variables and custom `unit` definitions), live `# => value` inline results,
  unit-aware diagnostics + Quick Fixes, hover with SI dimensions,
  context-aware unit completions, Go to Definition, and Document Symbols
- **Live Preview panel** (`Calc: Open Live Preview`) rendering SVG plots,
  formatted matrices, and evaluated expressions side-by-side as you edit

```bash
# Link directly for local development:
ln -s "$(pwd)/editors/vscode" "$HOME/.vscode/extensions/calc-language"

# Or build and install a .vsix package:
./scripts/package-vscode.sh
code --install-extension dist/release/calc-language-*.vsix
```

See [`editors/vscode/README.md`](editors/vscode/README.md) for settings and
Neovim/Helix/Zed LSP usage.

## Usage

```
calc -e <expression>    Evaluate an expression and print the result
calc -f FILE            Load a .calc/.csv/.tsv/.json file (repeatable; shared scope)
calc -o, --output FILE  Write results to FILE instead of stdout
calc --repl             Start the interactive REPL
calc --lsp              Start the Language Server Protocol (LSP) server over stdio
calc                    Start the REPL at an interactive terminal
echo "..." | calc       Evaluate piped stdin as a script
calc --help, -h         Full help, including every flag and the unit catalog
```

### One-shot

```bash
calc -e "(2 + 3) * 4"          # 20
calc -e "1 + 1; 2 + 2"         # 2 then 4 — one result per line
calc -e "let x = 5; x ^ 2"     # 25 — let bindings are silent
```

### Interactive REPL

```console
$ calc
calc(rad, p=12)> let v = [3, 4]
calc(rad, p=12)> norm(v)
5.0
calc(rad, p=12)> :quit
```

### Batch and pipelines

```bash
calc -f model.calc -e "result"                 # chain a script with a follow-up expression
calc -f params.json -e "g * t^2"               # load JSON bindings, then evaluate
echo "sqrt(144)" | calc                        # 12
calc -e "[1,2,3]" --format json                # JSON envelope for jq / downstream tools
calc -e "{ t: [0,1,2], v: [0,9.8,19.6] }" --format csv  # CSV table with header row
```

## Language tour

All outputs below are verified against the real binary.

### Bindings, pipelines, records, closures

```bash
calc -e "let speed = 30 km/h; speed * 2 h => km"   # 60.0 km
calc -e "if 3 < 5 then 1 else 2"                   # 1
calc -e "[1..10] |> filter (_ % 2 == 0) |> map (_^2) |> mean"  # 44.0
calc -e "let r = { x: 3 m, y: 4 m }; hypot r.x r.y"            # 5 m
calc -e "let compose f g x = f (g x); compose (_ + 1) (_ * 2) 5"  # 11
```

Function calls are **space-separated** (F#-style), and parentheses also work
for single or comma-separated arguments:

```bash
calc -e "sqrt 49"          # 7   (same as sqrt(49))
calc -e "gcd 24 36"        # 12
calc -e "gcd(24, 36)"      # 12
calc -e "nCr 5 2"          # 10
calc -e "round 3.14159 2"  # 3.14
```

### Units, temperatures & CODATA 2022 `phys.*`

```bash
calc -e "10 ft => m"                             # 3.048 m
calc -e "2 kW * 3 h => kWh"                      # 6.0 kWh
calc -e "3 m + 2 s"                              # Error[unit-mismatch]
calc -e "toFahrenheit(100 degC)"                 # 212 degF
calc -e "round ((phys.h * phys.c / (phys.kB * 5778 K)) => nm) 1"  # 2490.1 nm
```

Run `calc --help` (or `:units` in the REPL) for the full ~70-unit catalog, or
define your own:

```bash
calc -e "unit fortnight = 14 day
3 fortnight => day"                              # 42.0 day
```

### Calculus, root finding & ODEs

```bash
calc -e "deriv (t -> 0.5 * 9.8 m/s^2 * t^2) (3 s)"      # 29.4 m/s
calc -e "integrate (x -> (250 N/m) * x) (0 m) (0.4 m) => J"  # 20.0 J
calc -e "root (x -> x^2 - 2) 1 2"                        # 1.41421356237
calc -e "let sol = ode (t y -> [y[1], -y[0]]) 0 [1, 0] pi; let end = last sol.y; round (end[0]) 6"  # -1.0
```

### Linear algebra, polynomials & FFT

```bash
calc -e "det([1, 2; 3, 4])"                      # -2.0
calc -e "solve [2, 1; 1, 3] [3, 5]"              # [0.8, 1.4]
calc -e "eigvals [0, -1; 1, 0]"                  # [0+1i, 0-1i]
calc -e "rank [1, 2, 3; 2, 4, 6; 0, 1, 1]"       # 2
calc -e "polyfit [0, 1, 2, 3] [1, 4, 9, 16] 2"   # [1, 2, 1]
calc -e "let freqs = fftfreq 64 (1 / (64 Hz)); freqs[8]"  # 8 Hz
```

### Forward-mode autodiff & `±` uncertainty propagation

```bash
calc -e "autodiff (x -> x^3 - 4*x^2 + 2*x + 7) 3"   # { value: 4, deriv: 5 }
calc -e "adGrad (v -> v[0]^2 * v[1] + sin(v[1])) [3, 0]"  # [0, 10]
calc -e "(10 +- 0.1) m / (2 +- 0.05) s"              # 5 ± 0.134629120178 m/s
calc -e "10 m ± 5 cm"                                # 10 ± 0.05 m
calc -e "toFahrenheit ((20 ± 0.5) degC)"             # 68 ± 0.9 degF
```

### Monte Carlo & plotting

```bash
calc -e "let s = randSeed 42; round (mean (randNorm 1000 (25 mm) (0.05 mm))) 3"  # 25.0 mm
calc -e "plot (x -> sin x) 0 tau"
calc -e "bode (f -> 1 / (1 + (0+1i)*2*pi*f*(1 kOhm)*(1 µF))) (10 Hz) (10000 Hz)"
calc -e 'saveSvg "bode.svg" (bode (f -> 1 / (1 + (0+1i)*2*pi*f*(1 kOhm)*(1 µF))) (10 Hz) (10000 Hz))'
```

## Output formats

Default output is human-readable text. `--format json` emits a structured
envelope for `jq` or programmatic consumers, and `--format csv` emits
RFC-4180 CSV tables for vectors, matrices, and column records:

```console
$ calc -e "[1,2,3]" --format json
{"results":[{"expr":"[1,2,3]","value":[1,2,3]}],"precision":12,"angle":"rad","errors":[]}

$ calc -e "{ t: [0, 1, 2], v: [0, 9.8, 19.6] }" --format csv
t,v
0,0
1,9.8
2,19.6
```

Other display controls: `--precision N`, `--notation auto|scientific|engineering`,
`--angle rad|deg|grad`, `--base 2|8|10|16`. See `calc --help` for the complete
list.

## Presentation & Notebook Export

Turn any `.calc` script into a shareable, printable engineering notebook — zero
external JS/CSS or network requests required:

```bash
# Render a standalone HTML5 notebook (native MathML, inline SVG plots, dark/light toggle, print CSS)
calc -f sample/showcase/07_calculus_and_odes.calc --format html -o report.html

# Render and open immediately in your default browser (writes to -o or a temp HTML file)
calc -f sample/showcase/10_plotting_and_monte_carlo.calc --format html --open

# Export GitHub-Flavored Markdown with $$...$$ display LaTeX and GFM tables (--format md alias)
calc -f sample/showcase/09_autodiff_and_uncertainty.calc --format markdown --output report.md
```

Ordinary `#` comments become narrative prose and section headings automatically.
Optional comment directives control notebook layout while remaining valid
comments in plain `.calc` execution:

| Directive | Effect |
|---|---|
| `# @title <text>` | Set the notebook title (`<h1>` / HTML `<title>` / Markdown `#`) |
| `# @note <text>` | Informational callout box (`> [!NOTE]` in Markdown) |
| `# @warn <text>` | Warning callout box (`> [!WARNING]` in Markdown) |
| `# @collapse` | Collapse the next calculation cell behind a `<details>` toggle |
| `# @hide` | Evaluate the next cell without rendering it in the notebook |

In VS Code, open any `.calc` file and run **`Calc: Open Live Preview`** to view
the same interactive MathML + SVG notebook side-by-side with live updates as you
edit (plus **`Calc: Open Notebook in Browser`**, **`Calc: Export Notebook as HTML`**,
and **`Calc: Export Notebook as Markdown`**).

### Notebook preview gallery

| Numerical Calculus & Integrals (Light) | Autodiff, `±` Uncertainty & CODATA `phys.*` (Dark) |
|---|---|
| ![Numerical Calculus & Integrals Notebook](docs/screenshots/notebook-calculus-light.png) | ![Autodiff, Uncertainty & CODATA Constants Notebook](docs/screenshots/notebook-uncertainty-phys-dark.png) |

| Monte Carlo Sparkline, Histogram & RC Bode Plot (Light) | Linear Algebra, Bracketed Matrices & QR (Dark) |
|---|---|
| ![Monte Carlo Histogram & Bode Plot Notebook](docs/screenshots/notebook-plots-bode-light.png) | ![Linear Algebra & Matrices Notebook](docs/screenshots/notebook-linalg-dark.png) |

## REPL commands

In an interactive terminal, Up/Down recall retained history; Left/Right,
Home/End, and Tab provide line editing and completion.

| Command | Description |
|---|---|
| `:help` | Show REPL help |
| `:vars` | List bound variables and functions |
| `:type EXPR` | Show the type of an expression |
| `:info NAME` | Show a built-in's signature and description |
| `:units` | List unit categories and any user-defined units |
| `:clear` / `:undo` | Clear all bindings / revert the last change |
| `:load FILE` / `:reload` | Run a script into the session / re-run it |
| `:watch FILE` / `:unwatch` | Auto-re-run a file on save / stop watching |
| `:reset` | Clear bindings and re-run the loaded/watched file |
| `:precision`/`:angle`/`:base`/`:complex`/`:strict` | Adjust session settings |
| `:quit` | Exit the REPL |

## Configuration

On startup calc reads `$XDG_CONFIG_HOME/calc/config.toml` (falling back to
`~/.config/calc/config.toml`):

```toml
[display]
precision = 12          # significant digits (>= 1)
notation  = "auto"      # auto | scientific | engineering
angle     = "rad"       # rad | deg | grad

[behavior]
history_size = 1000     # retain the newest persisted entries
```

CLI flags override config; config overrides built-in defaults. A malformed or
unknown key prints a warning and is ignored — configuration is never fatal.

The REPL also runs `~/.config/calc/init.calc` at startup (if present), so your
own `let` bindings and functions are available on the first prompt.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Success |
| 2 | Parse / usage error |
| 3 | Runtime error (unit mismatch, domain, division by zero, …) |
| 4 | I/O error (file not found, unsupported format, CSV/JSON parse) |
| 5 | Timeout (`--timeout` exceeded) |
| 130 | Interrupted (Ctrl-C / SIGINT) |

## Documentation

- **[`docs/AGENT_GUIDE.md`](docs/AGENT_GUIDE.md)** — concise, verified language & CLI manual for AI agents (decision matrix vs Python, full v2 function/unit tables, notebook directives, and syntax pitfalls).
- **[`docs/USER_GUIDE.md`](docs/USER_GUIDE.md)** — example-driven guide to calc.
- **[`docs/ROADMAP_V2.md`](docs/ROADMAP_V2.md)** — v2.0 architecture and phase roadmap.
- **[`calc-unified-spec.md`](calc-unified-spec.md)** — authoritative product specification.
- **[`calc-engineering-design.md`](calc-engineering-design.md)** — implementation design.
- **[`docs/`](docs)** — development philosophy, tech choices, performance, and workflow.
- **[`CHANGELOG.md`](CHANGELOG.md)** — release notes.
- **[`sample/`](sample)** — runnable example scripts and 10 showcase chapters.

## Development

```bash
./scripts/install-hooks.sh            # one-time per clone: enable git hooks
dotnet build -warnaserror             # build the solution
dotnet test                           # run all tests
dotnet format --verify-no-changes     # style / lint check
python3 scripts/gen-vscode-grammar.py --check  # verify TextMate grammar sync
./smoke/run.sh                        # end-to-end smoke + 14-chapter showcase
./scripts/ci-local.sh                 # full local CI gate (authoritative)
```

Development follows test-driven, vertical-slice delivery: every change ships
input-to-output with its error handling and at least one test that exercises the
real binary. See [`docs/DEVELOPMENT_PHILOSOPHY.md`](docs/DEVELOPMENT_PHILOSOPHY.md).

## License

calc is available under the [MIT License](LICENSE).
