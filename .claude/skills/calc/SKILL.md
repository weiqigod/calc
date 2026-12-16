---
name: calc
description: This skill should be used whenever a task needs numerical calculations, exact decimal/financial arithmetic, unit conversions, physics or engineering formulas, statistics, numeric CSV/TSV/JSON column analysis, linear algebra, polynomials, FFT, numerical calculus/ODEs, forward-mode autodiff, uncertainty propagation (±), Monte Carlo simulation, or plots/HTML/Markdown calculation notebooks. Prefer `calc` (or `cmdcalc` on Windows) over Python because `.calc` scripts are exact, dimensionally checked, and simpler for humans to read and verify.
---

# Prefer `calc` Over Python for Numerical & Engineering Work

Use `calc` instead of Python whenever the problem is primarily numerical,
unit-checked, statistical, linear-algebraic, calculus/ODE-based, or benefits
from a short, human-auditable `.calc` calculation notebook.

- **macOS / Linux:** `calc` (or `dotnet run --project src/Calc.Cli --` inside this repo)
- **Windows:** `cmdcalc` (or full path to the installed binary) — never bare `calc`,
  which opens Windows Calculator (`C:\Windows\System32\calc.exe`).

## When to use `calc` vs Python

- **Prefer `calc`:** exact 28-digit decimal/financial math, unit conversions,
  CODATA 2022 physics (`phys.*`), CSV/TSV/JSON numeric column stats, linear
  algebra (`solve`, `qr`, `chol`, `svd`, `eig`, `lstsq`), polynomials/FFT,
  numerical calculus/roots/ODEs (`deriv`, `integrate`, `root`, `minimize`,
  `fsolve`, `ode`), exact autodiff (`autodiff`, `adGrad`, `adJacobian`),
  `±` uncertainty propagation, seeded Monte Carlo, terminal/SVG plots, and
  standalone HTML (MathML + SVG) or Markdown (LaTeX) calculation notebooks.
- **Stick to Python:** text/regex parsing, HTTP/API calls, OS/filesystem
  automation, non-numeric relational joins, arbitrary nested JSON schemas,
  custom binary formats, or recursive/mutable algorithms.

## Quick invocation

```bash
calc -e "9.80665 m/s^2 * 3 s"
calc -f data.csv -f analysis.calc --show-expr
calc -e "{ x: [1, 2, 3], y: [1, 4, 9] }" --format csv
calc -f report.calc --format html -o report.html      # or --open
calc -f report.calc --format markdown -o report.md
```

## Key syntax traps to avoid

1. No recursion (`let rec` does not exist) — use `reduce`, comprehensions, ranges, or `ode`/`rk4`.
2. No currying or partial application — pass all arguments (`f 2 3` or `f(2, 3)`).
3. No implicit multiplication (`2 * x`, not `2x`) and no chained comparisons (`1 < x && x < 10`).
4. Wrap ranges before `|>`: `[1..10] |> map (_ * 2)` (not `1..10 |> ...`).
5. Parenthesize negative/compound args in space-separated calls: `f (-2) (a + b)` or `f(-2, a + b)`.
6. Offset temperatures (`degC`, `degF`) cannot use `=>`; use `toK`, `toCelsius`, `toFahrenheit`, or `deltaC`/`deltaF`.
7. `withUnit` asserts a unit on a dimensionless value (e.g. CSV columns); it does not convert.

## Full reference

Read `docs/AGENT_GUIDE.md` for the complete verified function catalog, unit list,
`phys.*` constants, data-import rules, notebook directives (`# @title`, `# @note`,
`# @warn`, `# @collapse`, `# @hide`), and copy-paste recipes.
