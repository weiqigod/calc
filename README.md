# calc

A command-line calculator for engineers, scientists, and professionals — with
`let` bindings, type-safe units that carry dimensions through your arithmetic,
exact decimal math, and structured (text/JSON) output that composes with Unix
pipelines.

calc is a single self-contained binary. There is no backend and no network
component — it is offline by design.

```console
$ calc -e "9.8 m/s^2 * 3 s"
29.4 m/s^2*s

$ calc -e "100 km/h => m/s"
27.7777777778 m/s

$ calc -e "let r = 5; pi * r^2"
78.5398163397
```

## Highlights

- **Units with dimensional checking.** Attach a unit with a space (`5 m`,
  `9.8 m/s^2`), and operators combine dimensions for you. Adding `3 m + 2 s` is
  an error, not a silent bug. Convert with `=>` (`10 ft => m`).
- **Exact decimal arithmetic.** The default engine uses 28–29 significant
  decimal digits, so `0.1 + 0.2` is exactly `0.3` — no binary floating-point
  surprises.
- **Complex numbers** out of the box: `sqrt(-1)` is `0+1i`.
- **Vectors, matrices, and linear algebra** — `det`, `transpose`, `inv`, `dot`,
  `cross`, `solve`, plus elementwise operators.
- **Collections and statistics** — `map`/`filter`/`reduce`, comprehensions,
  `mean`/`median`/`stdev`, and NaN-skipping variants.
- **F#-inspired language** — immutable `let` bindings, single- and multi-line
  function definitions, `if/then/else` expressions, arrow lambdas.
- **Three ways to run** — one-shot (`-e`), interactive REPL, or batch over
  `.calc`/`.csv`/`.tsv`/`.json` files — all composable with pipes.
- **Structured output** — human-readable text or machine-readable JSON
  (`--format json`).

## Requirements

- [.NET SDK 11.0](https://dotnet.microsoft.com/download) or later (the repo pins
  `11.0.100` via `global.json`).

> **Note:** There are no pre-built release binaries yet — build from source as
> shown below.

## Quick start

Run straight from source without building anything:

```bash
dotnet run --project src/Calc.Cli -- -e "2 + 3 * 4"   # prints 14
```

Everything after `--` is passed to calc.

### Build a standalone binary

Produce the self-contained NativeAOT `calc` executable (no .NET runtime needed
on the target machine). The helper detects the local macOS/Linux architecture;
an explicit runtime identifier can be supplied for another architecture supported
by the local NativeAOT toolchain:

```bash
./scripts/publish.sh
# or: ./scripts/publish.sh linux-x64 dist/linux-x64

./dist/osx-arm64/calc -e "2 + 2"        # prints 4
```

Then put the published `calc` binary somewhere on your `PATH`. NativeAOT is the
release path because it also satisfies the specification's startup target.

### Full capabilities showcase & dogfooding

Run the interactive 10-chapter showcase to demonstrate every capability end-to-end
(decimal vs `--float64`, display modes & JSON, dimensional units & temperatures,
AC complex phasors, multi-line functions & collections, linear algebra, CSV/TSV/JSON
pipelines, REPL commands & `init.calc`, `config.toml` precedence, and structured
diagnostics across exit codes `0`/`2`/`3`/`4`/`5`):

```bash
./scripts/demo.sh                    # run all 10 chapters with live output
./scripts/demo.sh --list             # list available chapters
./scripts/demo.sh units repl         # run specific chapters
./scripts/demo.sh --pause            # presenter mode (pause between chapters)
./scripts/demo.sh --check            # strict dogfooding gate (141 assertions)
./scripts/demo.sh --binary ./dist/osx-arm64/calc --check  # dogfood NativeAOT binary
```

Individual runnable scripts and datasets live under [`sample/showcase/`](sample/showcase/).

### VS Code extension & Language Server (`calc --lsp`)

An offline, zero-dependency VS Code extension lives in [`editors/vscode/`](editors/vscode/) and pairs with `calc --lsp`:

- **TextMate grammar** (synced with `Calc.Core` via `scripts/gen-vscode-grammar.py`) for `.calc` files and Markdown ` ```calc ` code blocks
- **Semantic highlighting** (disambiguating physical units from shadowed variables and custom `unit` definitions), live `# => value` inline results, unit-aware diagnostics + Quick Fixes, hover with SI dimensions, context-aware unit completions, Go to Definition, and Outline

```bash
ln -s "$(pwd)/editors/vscode" "$HOME/.vscode/extensions/calc-language"
```

See [`editors/vscode/README.md`](editors/vscode/README.md) for settings and Neovim/Helix/Zed LSP usage.

## Usage

```
calc -e <expression>    Evaluate an expression and print the result
calc -f FILE            Load a .calc/.csv/.tsv/.json file (repeatable; shared scope)
calc -o FILE            Write results to FILE instead of stdout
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
calc -f model.calc -e "result"      # chain a script with a follow-up expression
calc -f params.json -e "g * t^2"    # load JSON bindings, then evaluate
echo "sqrt(144)" | calc             # 12
calc -e "[1,2,3]" --format json     # JSON envelope for downstream tools
```

## Language tour

All outputs below are real.

### Bindings, conditionals, functions

```bash
calc -e "let speed = 30 km/h; speed * 2 h => km"   # 60.0 km
calc -e "if 3 < 5 then 1 else 2"                   # 1
calc -e "let f x = x^2 + 1
map f [1,2,3]"                                      # [2, 5, 10]
```

Function calls are **space-separated** (F#-style), and every call must supply
all declared arguments — calc does not support currying or partial application.
Parentheses work for a single argument or a comma-separated argument list:

```bash
calc -e "sqrt 49"          # 7   (same as sqrt(49))
calc -e "gcd 24 36"        # 12
calc -e "gcd(24, 36)"      # 12
calc -e "nCr 5 2"          # 10
calc -e "atan2 1 1"        # 0.785398163397
calc -e "round 3.14159 2"  # 3.14
```

### Numbers and complex

```bash
calc -e "sqrt(-1)"             # 0+1i
calc -e "(3 + 4i) * (1 - 2i)"  # 11-2i
```

### Units and conversion

```bash
calc -e "10 ft => m"           # 3.048 m
calc -e "2 kW * 3 h => kWh"    # 6.0 kWh
calc -e "10 m / 5 s"           # 2.0 m/s
calc -e "3 m + 2 s"            # Error[unit-mismatch] — dimensions don't match
```

Temperatures are offset scales, so use the conversion functions rather than `=>`:

```bash
calc -e "toFahrenheit(100 degC)"   # 212 degF
```

Run `calc --help` (or `:units` in the REPL) for the full catalog — ~70 units
across length, mass, time, temperature, volume, speed, force, energy, power,
pressure, area, data, electrical, and angle. You can also define your own:

```bash
calc -e "unit fortnight = 14 day
3 fortnight => day"                # 42.0 day
```

### Collections, comprehensions, statistics

```bash
calc -e "[1..5]"                       # [1, 2, 3, 4, 5]
calc -e "[x^2 for x in [1..5]]"        # [1, 4, 9, 16, 25]
calc -e "map (x -> x^2) [1,2,3]"       # [1, 4, 9]
calc -e "filter (x -> x > 2) [1,2,3,4]"        # [3, 4]
calc -e "reduce (a b -> a + b) 0 [1,2,3,4]"    # 10
calc -e "mean([2, 4, 6, 8])"           # 5.0
calc -e "stdev([2,4,4,4,5,5,7,9])"     # 2.1380899353
```

### Linear algebra

Matrix literals use commas for columns and semicolons for rows:

```bash
calc -e "det([1, 2; 3, 4])"        # -2.0
calc -e "transpose([1, 2; 3, 4])"  # [1, 3; 2, 4]
calc -e "solve [2, 1; 1, 3] [3, 5]"   # [0.8, 1.4]
calc -e "dot [1,2,3] [4,5,6]"      # 32
```

## Output formats

Default output is human-readable text. `--format json` emits a structured
envelope suitable for piping into `jq` or another program:

```console
$ calc -e "[1,2,3]" --format json
{"results":[{"expr":"[1,2,3]","value":[1,2,3]}],"precision":12,"angle":"rad","errors":[]}
```

Other display controls: `--precision N`, `--notation auto|scientific|engineering`,
`--angle rad|deg|grad`, `--base 2|8|10|16`. See `calc --help` for the complete
list.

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

- **[`docs/USER_GUIDE.md`](docs/USER_GUIDE.md)** — the complete, example-driven
  guide to everything calc can do in the current build (every example verified
  against the binary).
- **[`calc-unified-spec.md`](calc-unified-spec.md)** — the authoritative product
  specification (full syntax and semantics).
- **[`calc-engineering-design.md`](calc-engineering-design.md)** — implementation
  design and architecture.
- **[`docs/`](docs)** — development philosophy, tech choices, and workflow.
- **[`CHANGELOG.md`](CHANGELOG.md)** — release notes.
- **[`sample/`](sample)** — runnable example scripts.

## Development

```bash
./scripts/install-hooks.sh    # one-time per clone: enable git hooks
dotnet build                  # build the solution
dotnet test                   # run all tests
dotnet format --verify-no-changes   # style / lint check
./scripts/ci-local.sh         # full local CI gate (authoritative)
```

Development follows test-driven, vertical-slice delivery: every change ships
input-to-output with its error handling and at least one test that exercises the
real binary. See [`docs/DEVELOPMENT_PHILOSOPHY.md`](docs/DEVELOPMENT_PHILOSOPHY.md).

Run `./scripts/ci-local.sh` before opening or merging a pull request. Automatic
GitHub Actions triggers are temporarily paused because of an account-level
billing/spending-limit issue; the workflow remains manually runnable and calls
the same local gate. See [`.github/CI_DISABLED.md`](.github/CI_DISABLED.md) for
the current policy and re-enable procedure.

## License

calc is available under the [MIT License](LICENSE).
