# `calc` v2.0 — Systematic Feature & Capability Roadmap

> [!NOTE]
> **Baseline (v1.0 complete):** Exact 28-digit decimal + `--float64` engines, 67+ built-in functions, ~70 SI/imperial/temperature/electrical/data units with dimensional checking & custom units, complex numbers, vectors/matrices (`det`/`inv`/`solve`), CSV/TSV/JSON pipelines (1M rows in `0.29 s`), REPL + `config.toml`, 4,313 automated tests, NativeAOT binary (`<10 ms` startup), and zero-dependency VS Code extension + LSP (`calc --lsp`).

This roadmap breaks down the remaining capabilities needed to make `calc` a comprehensive, showcase-grade engineering and scientific calculator. Every phase is decomposed into **vertical slices** following the project's existing rules: **TDD mandatory**, **zero I/O in `Calc.Core`**, **unit-aware wherever meaningful**, **decimal + `--float64` parity**, **NativeAOT-compatible**, and **synced with `Calc.Lsp`, the VS Code grammar, and `scripts/demo.sh`**.

---

## Dependency Overview

```mermaid
flowchart LR
    P6["Phase 6: Math, Complex, Stats & Bitwise"] --> P7["Phase 7: Calculus, Roots & ODEs"]
    P6 --> P8["Phase 8: Linear Algebra, Poly & FFT"]
    P9["Phase 9: Language Ergonomics (Closures, |>, Records)"] --> P7
    P9 --> P8
    P7 --> P10["Phase 10: Terminal & SVG Plotting"]
    P8 --> P10
    P7 --> P11["Phase 11: Autodiff (Duals) & Uncertainty (±)"]
    P10 --> P12["Phase 12: Perf, Packaging & Final Showcase"]
    P11 --> P12
```

> [!TIP]
> **Recommended execution order:** Merge the current VS Code / LSP branch (`feature/vscode-extension-lsp`) first, then execute **Phase 6 → Phase 9.1–9.3 (pipelines & tuples/records + closures) → Phase 7 (calculus & ODEs) → Phase 8 (linalg & FFT) → Phase 11 (autodiff & `±` uncertainty) → Phase 10 (plotting) → Phase 12 (perf & release)**. Putting Phase 9's tuples/records & closures early lets `qr`, `svd`, `eig`, `ode`, and `integrate` have first-class ergonomics from day one instead of retrofitting them later.

---

## Phase 6 — Core Math, Complex, Special Functions, Bitwise & Statistics

Closes every "wait, why isn't that built in?" gap for everyday engineering, physics, systems programming, and data analysis.

| Slice | Capabilities | Key Details & Edge Cases |
|---|---|---|
| **P6-001** | **Complex dissection & polar forms:** `re z`, `im z`, `conj z`, `arg z`, `polar r theta` | `arg` respects `--angle` (`rad`/`deg`/`grad`) and returns `0` for positive reals; `re`/`im`/`conj` work on real scalars too and preserve units (`re (3+4i Ohm)` → `3 Ohm`). |
| **P6-002** | **Hyperbolic, log & rounding functions:** `sinh`, `cosh`, `tanh`, `asinh`, `acosh`, `atanh`, `log2`, `logb base x`, `trunc`, `fract`, `mod` | Complex promotion matches `sqrt`/`ln` policy (respects `--complex off` / `--strict`). `mod` is Euclidean non-negative modulo (distinct from truncated `rem`). |
| **P6-003** | **Special functions:** `gamma x`, `lgamma x`, `erf x`, `erfc x`, `beta a b` | Lanczos approximation for `gamma`/`lgamma` (accurate to 15+ digits in float64 & ~25 digits in decimal; exact on positive integers `gamma 5 == 24`); domain error on non-positive integers. |
| **P6-004** | **Bitwise & programmer math:** `bitAnd`, `bitOr`, `bitXor`, `bitNot`, `shl`, `shr`, `popcount` | Integer-only (rejects floats and unit-bearing numbers); composes naturally with `0xFF`/`0b1010`/`0o755` literals and `:base 2\|8\|16`. |
| **P6-005** | **Extended descriptive & bivariate stats:** `percentile p v`, `quantile q v`, `iqr v`, `cov x y`, `corr x y`, `cumsum v`, `diff v`, `weightedMean w v` | Packed `VectorValue` fast paths; unit-preserving (`cumsum`, `diff`, `percentile`, `iqr`, `weightedMean` keep unit; `cov` multiplies units; `corr` is dimensionless); NaN propagation matches existing stats. |
| **P6-006** | **Probability distributions:** `normPdf x mu sigma`, `normCdf x mu sigma`, `normInv p mu sigma`, `binomPmf k n p`, `poissonPmf k lambda`, `tCdf x df` | `normCdf` built on `erf`; `normInv` via Acklam rational approximation + Halley polish; domain checks (`sigma <= 0`, `p` outside `(0,1)`). |

**Observable showcase milestone:** Complete AC phasor breakdown (`polar`, `arg`), statistical tolerance & correlation analysis on `telemetry.csv`, and hex/bitmask calculations.

---

## Phase 7 — Numerical Calculus, Root Finding, Optimization & ODEs

Turns `calc` into a genuine numerical analysis engine where **calculus respects physical units**.

| Slice | Capabilities | Algorithm & Unit Rules |
|---|---|---|
| **P7-001** | **Numerical derivatives:** `deriv f x`, `deriv2 f x`, `grad f v0` | Richardson-extrapolated central difference with scale-adaptive step $h$. **Unit rule:** $\frac{d(y\text{ [U]})}{d(x\text{ [V]})}$ carries unit `U/V` (`deriv (t -> 0.5 * 9.8 m/s^2 * t^2) (3 s)` → `29.4 m/s`). |
| **P7-002** | **Adaptive integration & sampled quadrature:** `integrate f a b`, `trapz xs ys` | Adaptive **Gauss–Kronrod G7/K15** quadrature with subdivision cap and `CancellationToken` checks. **Unit rule:** $\int f(x)\,dx$ multiplies units (`m/s * s` → `m`). `trapz` integrates CSV columns directly. |
| **P7-003** | **1D Root finding & minimization:** `root f a b`, `minimize f a b` | **Brent's method** for bracketed roots (verifies sign change at endpoints, unit-aware); Brent's golden-section + parabolic interpolation for 1D minimization on `[a, b]`. |
| **P7-004** | **Nonlinear systems solver:** `fsolve f x0` | Damped Newton / Broyden solver with finite-difference Jacobian + `solve` linear step for $F(\mathbf{x}) = \mathbf{0}$ (handles both scalar and vector $\mathbf{x}$). |
| **P7-005** | **Fixed-step ODE solver:** `rk4 f t0 y0 t1 steps`, `rk4Trace f t0 y0 t1 steps` | 4th-order Runge–Kutta for scalar and **coupled vector-state** systems $\mathbf{y}' = \mathbf{f}(t, \mathbf{y})$ (damped pendulum, Lorenz attractor, orbital mechanics, RC/RLC transient response). |
| **P7-006** | **Adaptive ODE solver:** `ode f t0 y0 t1` (Dormand–Prince **RK45**) | Embedded 4th/5th-order adaptive step control (the algorithm behind MATLAB `ode45` / SciPy `solve_ivp`), returning structured trajectory `{ t, y }` with `CancellationToken` & max-step guards. |

**Observable showcase milestone:** Solve a damped nonlinear pendulum with `ode`, compute work $\int F(x)\,dx$ in Joules directly from a force function, and find resonant frequencies with `root`.

---

## Phase 8 — Advanced Linear Algebra, Polynomials & Signal Processing

Brings `calc` up to MATLAB / NumPy core numerical parity while remaining 100% pure C# and NativeAOT-fast.

| Slice | Capabilities | Algorithm & Details |
|---|---|---|
| **P8-001** | **Matrix utilities & slicing:** `trace M`, `diag x`, `outer a b`, `hstack A B`, `vstack A B`, `submatrix M r0 r1 c0 c1`, `norm` matrix/Frobenius support | `diag` works both ways (vector → diagonal matrix, matrix → diagonal vector). Clean dimension-mismatch errors. |
| **P8-002** | **QR, Cholesky & Least Squares:** `qr M`, `chol M`, `lstsq A b` | Householder QR (`{ q, r }`); Cholesky (`L` where $A = LL^T$, raises `Error[domain]` if not symmetric positive definite); `lstsq` solves overdetermined/underdetermined linear systems via QR without squaring the condition number. |
| **P8-003** | **Eigenvalues & Eigenvectors:** `eigvals M`, `eig M` | Symmetric Jacobi for exact real symmetric matrices + Hessenberg reduction & implicit Francis double-shift QR for general real matrices (returning complex eigenvalues when non-real!). |
| **P8-004** | **Singular Value Decomposition:** `svd M`, `pinv M`, `rank M`, `cond M` | Golub–Kahan bidiagonalization + QR iteration (`{ u, s, vt }`); immediately powers Moore–Penrose pseudoinverse `pinv`, numerical `rank`, condition number `cond`, and PCA. |
| **P8-005** | **Complex matrix algebra:** complex support in `det`, `inv`, `solve`, `transpose`, `conjTranspose` (`ctranspose`) | Unlocks multi-node AC circuit nodal analysis ($Y\mathbf{V} = \mathbf{I}$), RF S-parameter conversions, and complex transfer functions. |
| **P8-006** | **Polynomials & curve fitting:** `polyval c x`, `polyder c`, `polyint c`, `polyroots c`, `polyfit xs ys deg` | Horner's method for `polyval`; Aberth–Ehrlich iteration for `polyroots` (finds all real & complex roots simultaneously with cubic convergence); QR-backed `polyfit`. |
| **P8-007** | **FFT & spectral signal processing:** `fft v`, `ifft v`, `fftfreq n dt`, `convolve a b`, `hann n`, `hamming n` | Cooley–Tukey radix-2 FFT + Bluestein chirp-z transform for arbitrary lengths $N$ ($O(N\log N)$); `fftfreq` carries `1/dt` frequency units (`Hz` when `dt` is in `s`!). |

**Observable showcase milestone:** Load a noisy multi-tone sensor signal from CSV, apply a Hann window, run `fft` + `fftfreq` to identify peak frequencies in `Hz`, and fit a smooth polynomial via `polyfit`.

---

## Phase 9 — Language Expressiveness & Ergonomics

Upgrades `calc` from "scriptable calculator" to a genuinely expressive F#-flavored mathematical language.

| Slice | Capabilities | Design Notes |
|---|---|---|
| **P9-001** | **Pipeline operator `\|>`:** `xs \|> filter (_ > 0) \|> map (_^2) \|> mean` | Left-associative infix operator with precedence just above `=>`; desugars `x \|> f` to `f x` and `x \|> f a` to `f a x`. Works with built-ins, lambdas, and user functions. |
| **P9-002** | **Records & field access:** `{ q: Q, r: R }`, `res.q`, `keys r` | New immutable `RecordValue` variant in `CalcValue` DU; JSON-serializes cleanly as a JSON object; makes multi-output algorithms (`qr`, `svd`, `eig`, `ode`, `linreg`) self-documenting instead of positional-index guesswork. |
| **P9-003** | **First-class function values & closures:** `let double = (x -> x * 2)`, `let compose f g x = f (g x)` | Allows passing lambdas and user/built-in functions to *user-defined* higher-order functions and returning closures. Keeps existing `f x` juxtaposition syntax and 1,000-frame call-depth guard intact. |
| **P9-004** | **Deterministic PRNG & Monte Carlo:** `randSeed s`, `rand n`, `randUniform n a b`, `randNorm n mu sigma` | Explicit seeded PRNG (Xoshiro256\*\*) stored in session state so scripts remain 100% deterministic and reproducible; supports unit-bearing bounds (`randUniform 10000 (9.9 mm) (10.1 mm)`). |
| **P9-005** | **CODATA physical constants (`phys.*`):** `phys.c`, `phys.g0`, `phys.h`, `phys.hbar`, `phys.kB`, `phys.NA`, `phys.R`, `phys.G`, `phys.qe`, `phys.me`, `phys.mp`, `phys.eps0`, `phys.mu0`, `phys.sigma` | Exposed as a built-in read-only `RecordValue` `phys` (so `phys.c`, `phys.h`, `phys.G` **never** collide with user variables `c`, `h`, `G`!), each carrying exact CODATA 2022 values and full SI units! |

**Observable showcase milestone:** Compute blackbody peak wavelength using `phys.h * phys.c / (phys.kB * 5778 K)`, run a 10,000-trial Monte Carlo tolerance stack-up in a `|>` pipeline, and write a reusable user-defined `let compose f g x = f (g x)`.

---

## Phase 10 — Visualization, Terminal Plotting & Reporting

Makes numerical output immediately visual—both in the terminal and in VS Code.

| Slice | Capabilities | Details |
|---|---|---|
| **P10-001** | **High-res Unicode Braille terminal plots:** `plot f a b`, `plotXY xs ys`, `hist v bins` | Uses Unicode Braille (`U+2800`–`U+28FF`, 2×4 subpixels per cell) for crisp 120×40-equivalent curves in a 60×10 terminal box, with axis min/max labels, zero axes, and unit suffixes! Pure string generation inside `Calc.Core` (still zero I/O!). |
| **P10-002** | **Multi-series & log/Bode plots:** `plotMulti`, `semilogx`, `loglog`, `bode` | Overlay analytical vs. RK4 numerical curves, or render magnitude (dB) + phase (deg) Bode plots for filter transfer functions. |
| **P10-003** | **SVG plot export & CSV output:** `--format csv`, `saveSvg` / `:plot-save` | Clean standalone SVG generation in `Calc.IO` (axes, gridlines, legend, smooth polylines) + symmetric CSV table export for Unix pipelines. |
| **P10-004** | **VS Code live plot / notebook preview:** | Extend `editors/vscode/` with a Webview preview panel (or VS Code Notebook controller) rendering SVG plots, matrices, and live results side-by-side as you edit `.calc` files. |

---

## Phase 11 — Differentiators: Forward-Mode Autodiff & Uncertainty Propagation

Two compact, mathematically deep features that immediately set `calc` apart from almost every CLI calculator in existence.

| Slice | Capabilities | Why It Shines |
|---|---|---|
| **P11-001** | **Forward-mode Automatic Differentiation (Dual numbers):** `autodiff f x` (returns `{ value, deriv }`), `adGrad f v0`, `adJacobian f v0` | Evaluates exact derivatives to full **28-digit decimal precision** (zero finite-difference truncation or cancellation error!) by propagating dual numbers $(a + b\varepsilon,\ \varepsilon^2 = 0)$ through arithmetic, `sin`/`cos`/`exp`/`ln`/`sqrt`, conditionals, units, and arbitrary user-defined functions! |
| **P11-002** | **Automatic Gaussian Uncertainty Propagation (`±` / `pm`):** `pm val err` (or syntax `10 +- 0.1 m`) | Propagates measurement uncertainties automatically using first-order partial derivatives (reusing dual-number derivatives!): `(10 +- 0.1) m / (2 +- 0.05) s` → `5.0 ± 0.1346 m/s`, with relative-error display and unit conversion (`=> km/h`). |

> [!IMPORTANT]
> Both `autodiff` and `±` uncertainty propagation share the exact same **dual-number arithmetic substrate** inside `Calc.Core` — a clean, textbook showcase of algebraic abstractions in C#.

---

## Phase 12 — Performance, Packaging & Showcase Polish

| Slice | Capabilities | Targets |
|---|---|---|
| **P12-001** | **Packed `MatrixValue` & UTF-8 streaming CSV:** | Contiguous `ImmutableArray<decimal>` / `ImmutableArray<double>` matrix storage + `Utf8Parser` streaming CSV reader (target: 1M-row CSV `< 0.15 s` and `< 100 MB` RSS). |
| **P12-002** | **Scientific benchmark suite:** | Add `fft` ($N = 65536$), `svd`/`eig` ($100\times 100$), `solve` ($500\times 500$), `ode` (10k steps), and `integrate` benchmarks to `docs/PERFORMANCE.md` and `smoke/perf.sh`. |
| **P12-003** | **Expanded showcase & VS Code sync:** | Add showcase chapters `07_calculus_and_odes.calc`, `08_linalg_and_fft.calc`, `09_autodiff_and_uncertainty.calc`, `10_plotting_and_monte_carlo.calc`; update `scripts/demo.sh`, `gen-vscode-grammar.py`, and `Calc.Lsp` hover/completion docs. |
| **P12-004** | **Release packaging:** | Cross-platform NativeAOT release builds (`osx-arm64`, `linux-x64`, `linux-arm64`, `win-x64`), `.vsix` VS Code extension package script, and Homebrew formula template. |

---

## Execution Rhythm (Per Slice)

For every slice above:
1. Cut a feature branch (`feature/P<N>-<NNN>-<slug>`).
2. **TDD:** write failing xUnit / FsCheck / integration tests first (both decimal & `--float64`, plus unit-propagation and sad-path `CalcError` cases).
3. Implement cleanly inside `Calc.Core` (zero I/O) → `Calc.IO` → `Calc.Lsp` → `Calc.Cli`.
4. Regenerate the VS Code grammar (`python3 scripts/gen-vscode-grammar.py`), update `BuiltinFunctions.Info` (automatically updates REPL `:info`, `--help`, and VS Code hover/completion!), and add showcase assertions.
5. Pass full gate (`dotnet format --verify-no-changes`, `dotnet build -warnaserror`, `dotnet test`, `./smoke/run.sh`, `node --test editors/vscode/test/extension.test.mjs`, NativeAOT `./scripts/publish.sh`) and merge via PR.
