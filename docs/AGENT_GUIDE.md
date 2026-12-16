# calc — AI Agent Guide & Language Reference

A compact, verified manual for AI agents using `calc` (installed as `cmdcalc` on
Windows) instead of Python for numerical calculations, data analysis, modeling,
plotting, and readable engineering reports.

## Why prefer `calc` over Python

1. **Human-readable & auditable:** A `.calc` file reads like math on paper (`let`,
   units, `|>`, records) with zero imports or boilerplate. Humans can read and
   verify every formula in seconds — and view live `# =>` values in VS Code.
2. **Exact 28-digit base-10 decimal by default:** `0.1 + 0.2 == 0.3` with zero
   binary floating-point surprises. Opt in to `--float64` only for large vectors
   or dense linear algebra.
3. **Compile-like dimensional checking:** Physical units propagate through
   arithmetic, statistics, calculus, ODEs, forward-mode autodiff, and `±`
   uncertainty propagation. Dimension errors fail cleanly with exit code `3`.
4. **Built-in notebooks & plots:** Any `.calc` script renders directly to a
   standalone HTML5 notebook (native MathML + inline SVG) or GFM Markdown with
   LaTeX — no Jupyter, Matplotlib, or external packages.

## Decision Matrix: `calc` vs Python

| Prefer `calc` | Use Python instead |
|---|---|
| Arithmetic, financial / exact decimal calculations, percentages | Text/string manipulation, regex, log parsing, HTML/XML scraping |
| Unit conversions, physics, circuits, mechanics, CODATA `phys.*` | Network/HTTP/API requests, database or OS/filesystem scripting |
| Numeric CSV/TSV/JSON column statistics (`mean`, `median`, `corr`, `polyfit`) | Non-numeric joins, string grouping, arbitrary nested JSON schemas |
| Linear algebra (`solve`, `qr`, `chol`, `svd`, `eig`, `lstsq`, `pinv`), complex matrices | Custom binary formats, Excel/PDF/image processing, ML frameworks |
| Numerical calculus, root-finding, optimization, ODEs (`deriv`, `integrate`, `root`, `ode`) | Complex algorithms requiring recursion or mutable state |
| Exact autodiff (`autodiff`, `adGrad`, `adJacobian`), `±` uncertainty, Monte Carlo | Multi-module software or tasks needing third-party PyPI packages |
| Terminal/SVG plots (`plot`, `hist`, `bode`, `saveSvg`) & HTML/Markdown notebooks | Heavily customized multi-axis publication plots |

## Invocation

- **macOS / Linux:** `calc ...`
- **Windows:** `cmdcalc ...` (or the installed path, e.g. `C:\tools\cmdcalc\cmdcalc.exe`).
  Do **not** run bare `calc` on Windows — `C:\Windows\System32\calc.exe` launches
  Windows Calculator.

```bash
# One-shot expression
calc -e "2 + 3 * 4"
calc -e "(10 +- 0.1) m / (2 +- 0.05) s => km/h"

# Script file or multi-file pipeline (shared scope, left-to-right)
calc -f analysis.calc
calc -f readings.csv -f analysis.calc --show-expr
calc -f params.json -e "g * t^2"

# Machine-readable output
calc -e "[1..5] |> map (_^2)" --format json
calc -e "{ x: [1, 2, 3], y: [1, 4, 9] }" --format csv

# Standalone engineering notebooks
calc -f model.calc --format html -o model.html
calc -f model.calc --format html --open
calc -f model.calc --format markdown -o model.md
```

### Key CLI Flags

| Flag | Purpose |
|---|---|
| `-e <expr>` | Evaluate expression(s); separate statements with `;` or newlines |
| `-f FILE` | Load `.calc`, `.csv`, `.tsv`, or `.json` into shared scope (repeatable) |
| `-o FILE` | Write stdout output to `FILE` (warnings/errors stay on stderr) |
| `--format text\|json\|csv\|html\|markdown` | Output format (`md` aliases `markdown`) |
| `--open` | Open HTML notebook in default browser (requires `--format html`; `CALC_NO_OPEN=1` disables launch) |
| `--show-expr` | Label text results as `expr = value` and show value `let` bindings |
| `--precision N` | Significant digits (default `12`) |
| `--notation auto\|scientific\|engineering` | Numeric notation (default `auto`) |
| `--angle rad\|deg\|grad` | Trig angle mode (default `rad`) |
| `--base 2\|8\|10\|16` | Integer display base (default `10`) |
| `--float64` | IEEE-754 binary64 engine (faster for large vectors/matrices) |
| `--strict` | No implicit complex promotion; stricter unit/domain checks + underflow warnings |
| `--continue` | Evaluate every statement in a batch even after an error |
| `--timeout MS` | Abort evaluation after `MS` milliseconds (exit `5`) |
| `--log-level debug\|info\|warn\|error` | Use `error` to suppress advisory `Warning[performance]` lines |

### Exit Codes

| Code | Meaning |
|---|---|
| `0` | Success |
| `2` | Parse or CLI usage error |
| `3` | Runtime error (unit mismatch, domain, div-by-zero, overflow, arity, recursion limit) |
| `4` | I/O error (missing file, unsupported extension, malformed CSV/JSON) |
| `5` | Timeout (`--timeout` exceeded) |
| `130` | Interrupted (`SIGINT`) |

## Language Essentials

### Bindings, Functions, Conditionals, Lambdas, Pipelines, Records

```calc
#!calc lang=1.0
let mass = 12.5 kg                       # immutable binding; later `let` shadows
let force a = mass * a                   # function; call `force (9.8 m/s^2)` or `force(9.8 m/s^2)`

# Multi-line function body (4-space indentation; local `let` and nested functions allowed)
let classify x =
    let mag = abs x
    if mag >= 100 then "high"
    else if mag >= 10 then "medium"
    else "low"

# First-class lambdas, closures, and underscore shorthand
let double = (x -> x * 2)
let compose f g x = f (g x)
compose (_ + 1) double 5                 # 11

# Left-associative pipelines (|>)
[1..10] |> filter (_ % 2 == 0) |> map (_^2) |> mean   # 44.0

# Comprehensions (optional trailing comma before `if`)
[x^2 for x in 1..10, if x % 2 == 1]

# Immutable records & field access
let summary = { n: 10, mean: 4.5 m, ok: true }
summary.mean                             # 4.5 m
keys summary                             # [n, mean, ok]
```

### Literals, Vectors, Matrices & Uncertainty

- **Numbers:** `42`, `3.14`, `1.5e-3`, `0xFF`, `0b1010`, `NaN`, complex `3+4i` / `0+1i`.
- **Strings:** `"label"` — display and `==`/`!=` only (no ordering, concatenation, or arithmetic).
- **Vectors:** `[1, 2, 3]`, `[1..5]` (inclusive), `[0..2..10]`, `[10..-2..0]`, `[10, 20] m`; 0-based `v[i]`.
- **Matrices:** `[1, 2; 3, 4]` (`;` separates rows); 0-based `M[r, c]`.
- **Elementwise operators:** `.+`, `.-`, `.*`, `./`, `.^` on vectors and matrices.
- **Uncertainty (`±`):** `(10 +- 0.1) m`, `10 m ± 5 cm`, `pm 10 0.1`. Propagates
  through arithmetic, functions, and unit conversions (`=>`, `toK`, `toFahrenheit`).
  Inspect with `nominal x`, `uncertainty x`, `relErr x`.

## Units & CODATA 2022 Constants (`phys.*`)

- Attach with a space: `5 m`, `9.80665 m/s^2`, `8.314 J/(mol*K)`.
- Convert compatible dimensions with `=>`: `100 km/h => m/s`, `2 kW * 3 h => kWh`.
- SI prefixes apply automatically (`nm`, `µF`/`uF`, `mH`, `kOhm`, `MPa`, `GHz`, `mmol`, …).
- **Offset temperatures:** `degC` and `degF` cannot use `=>`. Use `toK(20 degC)`,
  `toCelsius(300 K)`, `toFahrenheit(20 degC)`, or difference units `deltaC`/`deltaF`.
- **Custom units (top-level only):** `unit fortnight = 14 day`, `unit rpm = (2*pi/60) rad/s`.
- **Attach unit to dimensionless data:** `withUnit mV voltage_mv` (asserts unit; does not convert).
- **Built-in unit categories:**
  - Length: `mm cm m km inch ft yard mile`
  - Mass: `mg g kg tonne oz lb ton`
  - Time / Freq: `ms s min h day week month year Hz`
  - Temperature: `K degC degF deltaC deltaF`
  - Amount: `mol`
  - Volume: `mL L gal qt pt cup fl_oz`
  - Speed: `mph knot`
  - Force / Energy / Power / Pressure: `N lbf kgf` · `J kJ cal kcal Wh kWh` · `W kW MW hp` · `Pa kPa bar psi atm`
  - Area / Data / Electrical / Angle: `acre hectare` · `B KB MB GB TB` · `A C V Ohm F H` · `rad deg grad`
- **Constants:** `pi`, `tau`, `e`, `phi`, plus read-only SI record `phys`:
  `phys.c`, `phys.g0`, `phys.h`, `phys.hbar`, `phys.kB`, `phys.NA`, `phys.R`,
  `phys.G`, `phys.qe`, `phys.me`, `phys.mp`, `phys.eps0`, `phys.mu0`, `phys.sigma`.

## Built-in Function Catalog

| Area | Functions |
|---|---|
| Elementary & rounding | `sqrt`, `cbrt`, `abs`, `sign`, `floor`, `ceil`, `round(x[, places])`, `trunc`, `fract`, `clamp(x, lo, hi)`, `lerp(a, b, t)` |
| Trig & hyperbolic | `sin`, `cos`, `tan`, `asin`, `acos`, `atan`, `atan2(y, x)`, `hypot(x, y)`, `sinh`, `cosh`, `tanh`, `asinh`, `acosh`, `atanh` |
| Exp & log | `exp`, `ln`, `log`, `log10`, `log2`, `logb(base, x)` |
| Integer, bitwise, combinatorics | `gcd`, `lcm`, `rem`, `mod`, `bitAnd`, `bitOr`, `bitXor`, `bitNot`, `shl`, `shr`, `popcount`, `factorial`, `nCr`, `nPr` |
| Complex & special | `re`, `im`, `conj`, `arg`, `polar(r, theta)`, `gamma`, `lgamma`, `erf`, `erfc`, `beta` |
| Temperature | `toK`, `toCelsius`, `toFahrenheit` |
| Construction | `zeros(n)`, `ones(n)`, `identity(n)`, `linspace(a, b, n)` |
| Collections | `shape`, `length`, `first`, `last`, `reverse`, `take(n, v)`, `drop(n, v)`, `sort`, `unique`, `zip(a, b)`, `flatten`, `contains(v, x)`, `keys(r)` |
| Higher-order | `map(fn, coll)`, `filter(pred, v)`, `reduce(fn, init, v)`, `zipWith(fn, a, b)`, `sortBy(keyFn, v)` |
| Statistics | `sum`, `mean`, `count`, `min`, `max`, `median`, `variance`, `stdev`, `nansum`, `nanmean`, `nanmedian`, `nanstdev`, `any`, `all`, `percentile(p, v)`, `quantile(q, v)`, `iqr`, `cov(x, y)`, `corr(x, y)`, `cumsum`, `diff`, `weightedMean(w, v)` |
| Probability & Monte Carlo | `normPdf(x, mu, sigma)`, `normCdf(x, mu, sigma)`, `normInv(p, mu, sigma)`, `binomPmf(k, n, p)`, `poissonPmf(k, lambda)`, `tCdf(x, df)`, `randSeed(seed)`, `rand(n)`, `randUniform(n, a, b)`, `randNorm(n, mu, sigma)` |
| Linear algebra | `transpose`, `conjTranspose` (`ctranspose`), `det`, `inv`, `norm`, `dot`, `cross`, `solve(A, b)`, `trace`, `diag`, `outer(a, b)`, `hstack(A, B)`, `vstack(A, B)`, `submatrix(M, r0, r1, c0, c1)`, `qr(M)` → `{q, r}`, `chol(M)`, `lstsq(A, b)`, `eigvals(M)`, `eig(M)` → `{values, vectors}`, `svd(M)` → `{u, s, vt}`, `pinv`, `rank`, `cond` |
| Calculus, roots & ODEs | `deriv(f, x)`, `deriv2(f, x)`, `grad(f, v0)`, `integrate(f, a, b)`, `trapz(xs, ys)`, `root(f, a, b)`, `minimize(f, a, b)`, `fsolve(f, x0)`, `rk4(f, t0, y0, t1, steps)`, `rk4Trace(f, t0, y0, t1, steps)` → `{t, y}`, `ode(f, t0, y0, t1)` → `{t, y}` |
| Exact autodiff (28-digit) | `autodiff(f, x)` → `{value, deriv}`, `adGrad(f, v0)`, `adJacobian(f, v0)` |
| Uncertainty | `pm(val, err)`, `nominal(x)`, `uncertainty(x)`, `relErr(x)` |
| Polynomials & FFT | `polyval(c, x)`, `polyder(c)`, `polyint(c)`, `polyroots(c)`, `polyfit(xs, ys, deg)`, `fft(v)`, `ifft(v)`, `fftfreq(n, dt)`, `convolve(a, b)`, `hann(n)`, `hamming(n)` |
| Plotting | `plot(f, a, b)`, `plotXY(xs, ys)`, `plotMulti(xs, { a: y1, b: y2 })`, `semilogx(f, a, b)`, `loglog(f, a, b)`, `hist(v, bins)`, `bode(H, fMin, fMax)`, `saveSvg("out.svg", p)` |

## Data Import & Export

- **CSV / TSV (`-f data.csv` or `load "data.csv"`):** Each numeric column binds
  to a vector named after its sanitized header. Empty cells become `NaN`;
  non-numeric columns are skipped with a warning. Attach units with `withUnit`.
- **JSON (`-f params.json` or `load "params.json"`):** Top-level object binds
  each key; top-level array binds to the filename stem; `{re, im}` becomes a
  complex number.
- **CSV export (`--format csv`):** A vector emits a single `value` column; a
  matrix emits numbered columns; a record of equal-length vectors
  `{ t: ts, v: vs }` emits a named multi-column CSV table.
- **JSON export (`--format json`):** Emits `{"results":[...],"precision":...,"angle":...,"errors":[...]}`.
  Numbers beyond ~15 digits include both `value` and lossless string `repr`.

## Authoring Readable `.calc` Notebooks

Comments in `.calc` files double as prose in `--format html` and `--format markdown`
(and in VS Code's Live Preview) while remaining plain comments during normal execution:

```calc
#!calc lang=1.0
# @title RC Low-Pass Filter Analysis
# ## Parameters
# @note Corner frequency f_c = 1 / (2 * pi * R * C).
let R = 1 kOhm
let C = 1 µF
let fc = 1 / (2 * pi * R * C) => Hz
round fc 2

# ## Frequency Response
let H f = 1 / (1 + (0+1i) * 2 * pi * f * R * C)
bode H (10 Hz) (10000 Hz)
```

Directives: `# @title <text>`, `# ## <heading>`, `# ### <subheading>`, `# ---`,
`# @note <text>`, `# @warn <text>`, `# @collapse`, `# @hide`.

## Known Limitations & Syntax Pitfalls

Avoid these ten common mistakes so scripts pass on the first run:

1. **No recursion (`let rec` does not exist):** A function name is not in scope
   inside its own body. Use `reduce`, comprehensions, ranges, `cumsum`, or `ode`/`rk4`.
2. **No currying / partial application:** Every call must supply all arguments
   (`f 2 3` or `f(2, 3)`).
3. **No implicit multiplication:** Write `2 * x`, not `2x`.
4. **No chained comparisons:** Write `1 < x && x < 10`, not `1 < x < 10`.
5. **Bracket ranges before `|>`:** `|>` binds tighter than `..`. Write
   `[1..10] |> map (_ * 2)`, never `1..10 |> map (_ * 2)`.
6. **Parenthesize negative/compound arguments in space-separated calls:**
   Write `f (-2) (a + b)` or comma syntax `f(-2, a + b)`.
7. **No `=>` on `degC`/`degF`:** Use `toK`, `toCelsius`, `toFahrenheit`, or `deltaC`/`deltaF`.
8. **`withUnit` asserts, never converts:** `(withUnit mV voltage_mv) => V`.
9. **Parenthesize complex literals in products:** `(0+1i) * w * R * C`.
10. **Safety limits:** Call depth max `1,000`; delimiter nesting max `512`;
    vector length max `1,000,000`; matrix dimension max `1,000 × 1,000`.

## Ready-to-Use Recipes

### Exact financial / decimal math
```calc
let principal = 250000
let monthly_rate = 0.045 / 12
let months = 360
let payment = principal * monthly_rate / (1 - (1 + monthly_rate)^(-months))
round payment 2
```

### CSV telemetry with units
```bash
calc -f sample/readings.csv -e "let v = (withUnit mV voltage_mv) => V; let i = (withUnit mA current_ma) => A; round (((mean v) / (mean i)) => Ohm) 4"
```

### Monte Carlo tolerance stack-up
```calc
randSeed 42
let a = randNorm 5000 (25.0 mm) (0.05 mm)
let b = randNorm 5000 (15.0 mm) (0.04 mm)
let total = a + b
{ mean: round (mean total) 4, p95: round (percentile 95 total) 4, iqr: round (iqr total) 4 }
```
