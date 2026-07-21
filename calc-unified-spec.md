# calc — Unified Product Specification

**Version:** 1.0-draft-r2\
**Status:** Draft\
**Updated:** 2026-03-03

---

## 0. TL;DR

A command-line calculator for engineers, scientists, and professionals. REPL and batch modes. F#-inspired `let` bindings. Type-safe units with dimensional checking. Scalars, booleans, complex numbers, vectors, matrices. Lightweight lambdas and filtered comprehensions for inline transforms. Data import from CSV and JSON with unit annotation. Deterministic text or JSON output. Composable with Unix pipelines.

---

## 1. Design Philosophy

- **Math-first syntax**: expressions should look like mathematical notation, not code
- **Progressive complexity**: simple calculations stay simple; power is available, never forced
- **Units as first-class citizens**: dimensional analysis catches errors before they become disasters
- **No programming knowledge required**: advanced features available but never mandatory
- **Clear over clever**: readability beats terseness; named functions for reusable logic, lightweight lambdas for inline transforms
- **Composable**: structured I/O makes calc a building block in larger workflows

### What We Include

- Mathematical notation that looks familiar
- Units with parse-time dimensional checking
- Named functions for reusable calculations
- Lightweight lambdas for inline transforms (arrow and underscore shorthand)
- Collection operations with clear, named functions
- Filtered comprehensions for building collections in one shot
- Practical built-ins for statistics and common operations
- Data import from CSV and JSON with unit annotation
- Structured output (text and JSON) for automation

### What We Exclude

- Complex type syntax — keep it simple
- Currying / partial application — not intuitive for the target audience
- Function composition operators — too abstract
- Lambdas as assignable values — lambdas are inline-only, never bound to names or returned from functions; use `let f x = ...` for named functions
- Programming concepts that don't help with calculations
- Network access, GUI, plotting (MVP)

---

## 2. Quick Start

```bash
# REPL
calc

# One-shot evaluation
calc -e "2 + 2 * 3"
calc -e "(3 m/s * 10 s) => km"

# Batch script
calc -f sample.calc

# Batch to JSON
calc -f sample.calc --format json -o results.json

# Load CSV data then run analysis script
calc -f readings.csv -f analysis.calc

# Piped input
echo "sqrt(144)" | calc
```

**sample.calc**

```
:precision 8
:angle deg

let g = 9.80665 m/s^2
let h t = 0.5 * g * t^2
h (2 s)
(g * 2.5 s) => km/h
```

---

## 3. CLI Reference

| Flag | Purpose | Default | Example |
|------|---------|---------|---------|
| `--repl` | Force REPL mode | on if no args | `calc --repl` |
| `-e EXPR` | Evaluate expression | — | `calc -e "2^10"` |
| `-f FILE` | Load file (repeatable; .calc, .csv, .tsv, .json) | — | `calc -f data.csv -f analysis.calc` |
| `-o FILE` | Write results to file | stdout | `calc -o out.json` |
| `--format text\|json` | Output format | text | `--format json` |
| `--notation auto\|scientific\|engineering` | Number notation | auto | `--notation engineering` |
| `--precision N` | Significant digits | 12 | `--precision 8` |
| `--angle rad\|deg\|grad` | Trig angle mode | rad | `--angle deg` |
| `--base 2\|8\|10\|16` | Integer print base | 10 | `--base 16` |
| `--timeout MS` | Evaluation timeout | none | `--timeout 500` |
| `--strict` | Stricter domain/unit rules | off | `--strict` |
| `--units on\|off` | Enable unit system | on | `--units off` |
| `--float64` | Use float64 engine | off | `--float64` |
| `--complex on\|off` | Complex number support | on | `--complex off` |
| `--continue` | Continue after errors in batch | off | `--continue` |
| `--show-expr` | Echo expressions in output | off | `--show-expr` |
| `--lang-version X.Y` | Lock language version | latest | `--lang-version 1.0` |
| `--log-level LEVEL` | Logging verbosity | info | `--log-level debug` |

With `--units off`, unit syntax remains accepted so the same script can run in either
mode, but unit attachments carry no metadata, dimensional checks are skipped, and `=>`
acts as an identity operation. For example, `calc --units off -e "5 m + 3"` prints `8`.
Explicit `--units on` is identical to the default behavior.

### `--float64` Mode

Switches the numeric engine from decimal (28-digit precision, exact base-10) to IEEE 754 double (15-17 digit precision, binary floating point). Intended for large matrix and vector operations where performance matters more than exact decimal representation.

Behavioural differences:
- `0.1 + 0.2` → `0.3` (decimal) vs `0.30000000000000004` (float64)
- Maximum precision: ~15 significant digits (vs 28-29)
- Float overflow still produces `Error[overflow]` (not IEEE 754 `Inf`)
- Large matrix operations may differ by rounding in the last few digits
- All other language semantics are identical

Use `--float64` when working with matrices over ~100×100 or vectors over ~10,000 elements. For financial or exact-decimal work, use the default decimal engine.

**Exit codes:** 0 ok, 2 parse error, 3 runtime error, 4 IO error, 5 timeout, 130 SIGINT.

**Stdin piping:** When input is piped via stdin (`echo "sqrt(144)" | calc`), it is treated as a script — equivalent to `-f -`. Piped input is processed **after** all `-f` files, in the same shared scope. `--continue` applies to piped input. Multi-line piped input is evaluated as a complete script, not line-by-line.

```bash
echo "sqrt(144)" | calc                                  # 12
echo -e "let x = 5\nx^2" | calc                         # 25
calc -f constants.calc <<< "g * (2 s)^2"                # uses g from constants.calc
```

---

## 4. Language at a Glance

### Literals

```
123              # integer
0xFF             # hex
0b1010           # binary
1.23e-4          # scientific notation
true, false      # booleans
3+4i             # complex
NaN              # Not a Number (propagates through arithmetic)
[1, 2, 3]        # vector
[1,2; 3,4]       # matrix (2×2)
3.5 m            # value with unit
9.81 m/s^2       # compound unit
```

### Operators

```
+ - * / ^ %                    # arithmetic
.+ .- .* ./ .^                 # elementwise (vectors/matrices)
== != < <= > >=                # comparison
&& || !                        # logical
..                             # range (inside brackets: [1..5], [0..2..10])
->                             # lambda arrow (inside parenthesized lambdas)
=>                             # unit conversion (loosest precedence)
;                              # statement separator (optional; newlines also separate)
```

### Bindings

```
let x = 42                     # immutable binding
let v = 3 m/s                  # binding with unit
let x = 100                    # shadowing (new x hides old x)
ans                            # last result
```

### Conditionals

```
if x > 0 then x else -x       # if/then/else is an expression (returns a value)
let abs x = if x < 0 then -x else x
let clamp x lo hi = if x < lo then lo else if x > hi then hi else x
```

Both branches are required — no dangling `else`. Parenthesise when used as a function argument: `f (if x > 0 then x else 0)`.

### Functions

```
let f x y = x + y              # define
f 2 3                           # call (space-separated args)
f(2, 3)                         # call (parenthesized, also valid)
```

### Lambdas (inline only)

```
map (x -> x * 2) [1, 2, 3]     # arrow lambda: [2, 4, 6]
filter (x -> x > 0) [-1, 0, 1] # arrow with predicate: [1]
map (_ * 2) [1, 2, 3]          # underscore shorthand: [2, 4, 6]
filter (_ > 0) [-1, 0, 1]      # underscore predicate: [1]
```

### Data Import

```
load "readings.csv"             # columns become named vectors
load "params.json"              # keys become named bindings
withUnit K temp                 # attach unit to dimensionless value
```

### Built-in Functions

```
# Math
sin cos tan asin acos atan atan2
exp log ln log10 sqrt cbrt abs sign
floor ceil round
hypot factorial gcd lcm
clamp lerp rem
nCr nPr

# Statistics
sum mean median min max
stdev variance count
nansum nanmean nanmedian nanstdev
any all

# Linear algebra
det transpose inv dot cross norm
solve identity

# Collections
map filter reduce
sort sortBy reverse
take drop first last
unique zip zipWith contains
length flatten shape

# Construction
zeros ones linspace

# Temperature
toK toCelsius toFahrenheit

# Data
withUnit
```

### Constants

```
pi                              # 3.14159...
tau                             # 6.28318... (2π)
e                               # 2.71828...
phi                             # 1.61803... (golden ratio)
```

### Comments

```
# single line comment
```

---

## 5. Operator Precedence

From tightest to loosest binding:

| Level | Operators | Associativity |
|-------|-----------|---------------|
| 1 | Function application | left |
| 2 | Indexing `[]` | left |
| 3 | Postfix unit attachment | — |
| 4 | `^` `.^` (power) | right |
| 5 | `* / %` `.* ./` | left |
| 6 | `+ -` `.+ .-` | left |
| 7 | `== != < <= > >=` | left |
| 8 | `&&` | left |
| 9 | `\|\|` | left |
| 10 | `if/then/else` | right |
| 11 | `=>` (conversion) | left |
| 12 | `->` (lambda arrow) | right |

`->` does not participate in normal expression precedence — it is only valid inside a parenthesized lambda `(params -> body)`, where it binds the entire body up to the closing `)`.

`if/then/else` binds looser than all arithmetic and comparisons but tighter than `=>`. This means `if x > 0 then x * 2 else 0 => km` parses as `(if x > 0 then (x * 2) else 0) => km`. Parenthesise when passing as a function argument: `f (if cond then a else b)`.

Function application binds tighter than `*`/`/`: `f x * y` parses as `(f x) * y`. Use parentheses to group arguments.

Unary minus binds looser than `^` (power), matching mathematical convention:

```
-2^2                             # -4 (parsed as -(2^2), not (-2)^2)
(-2)^2                           # 4  (parenthesise to negate first)
```

### Modulo Semantics

The `%` operator uses **floored modulo** (result has the sign of the divisor), matching mathematical convention. The `rem` function uses **Euclidean remainder** (result is always non-negative):

```
# Floored modulo (% operator): result has the sign of the divisor
 7 % 3                          #  1
-7 % 3                          #  2
 7 % -3                         # -2
-7 % -3                         # -1

# Euclidean remainder (rem function): result is always non-negative
rem  7  3                        #  1
rem -7  3                        #  2
rem  7 -3                        #  1
rem -7 -3                        #  2
```

Division by zero in `%` or `rem` is an error.

---

## 6. Units System

### Attaching Units

Units follow values separated by a space. Compound units use `*`, `/`, and `^`:

```
5 m                             # 5 meters
10.5 kg                         # 10.5 kilograms
9.8 m/s^2                       # acceleration
30 km/h                         # speed
```

### Unit Arithmetic

```
10 m + 5 m                      # 15 m
10 m * 5 s                      # 50 m*s
10 m / 5 s                      # 2 m/s
(5 m)^2                         # 25 m^2
10 m / 2 m                      # 5 (dimensionless)
```

### Unit Conversion

The `=>` operator converts between compatible units:

```
10 ft => m                      # 3.048 m
60 mph => km/h                  # 96.5606 km/h
1.8 m => ft                     # 5.9055 ft
```

### Mixed Unit Arithmetic

When adding or subtracting compatible but different units, the result adopts the left-hand unit:

```
10 m + 4 ft                     # 11.2192 m
4 ft + 10 m                     # 36.8110 ft
(4 ft + 10 m) => inch           # 441.732 inch
```

### Incompatible Units

```
> 3 m + 2 s
Error[unit-mismatch] at col 5: 3 m + 2 s
  left:  [L]
  right: [T]
  hint:  convert compatible units before adding

> 10 m => kg
Error[unit-mismatch]: cannot convert length to mass
```

### Variables with Units

```
let height = 1.8 m
let weight = 70 kg
let bmi = weight / height^2     # 21.6 kg/m^2
```

### Custom Units

```
unit myforce = kg*m/s^2
unit inch2   = 2.54 cm
unit min2    = 60 s
unit L2      = 0.001 m^3
unit rpm     = (2*pi/60) rad/s
unit Ohm2    = kg*m^2/(s^3*A^2)
```

Rules:
- Cannot redefine built-in units
- Redefining a user unit is an error
- Units occupy a separate namespace from values
- SI prefixes apply automatically: `kN`, `mL`, `µs`, `nOhm`
- Offset units (°C, °F): see Temperature Conversions below

### Attaching Units to Imported Data

The `withUnit` function stamps a unit onto a dimensionless value. This is the primary way to annotate data loaded from external files:

```
withUnit K 20.1                  # 20.1 K
withUnit kPa [101.3, 101.2]     # [101.3, 101.2] kPa
```

Applied to imported CSV columns:

```
load "readings.csv"
let temp = withUnit K temp
let pressure = withUnit kPa pressure
let time = withUnit s time
```

Shadowing replaces the raw dimensionless vectors with unit-typed versions. All subsequent operations carry the units through.

`withUnit` errors if the value already carries a unit — this prevents accidental double-annotation:

```
> withUnit m (5 kg)
Error[already-has-unit] value already has unit 'kg'; cannot attach 'm'
```

### Supported Unit Categories (built-in)

- **Length**: mm, cm, m, km, inch, ft, yard, mile
- **Mass**: mg, g, kg, tonne, oz, lb, ton
- **Time**: ms, s, min, h, day, week, month, year
- **Temperature**: K, degC, degF (see Temperature Conversions); deltaC, deltaF for differences
- **Amount**: mol
- **Volume**: mL, L, m^3, gal, qt, pt, cup, fl_oz
- **Speed**: m/s, km/h, mph, knot
- **Force**: N, lbf, kgf
- **Energy**: J, kJ, cal, kcal, Wh, kWh
- **Power**: W, kW, MW, hp
- **Pressure**: Pa, kPa, bar, psi, atm
- **Area**: m^2, ft^2, acre, hectare
- **Data**: B, KB, MB, GB, TB
- **Electrical**: A, V, Ohm, F, H
- **Angle**: rad, deg, grad

### Temperature Conversions

Celsius and Fahrenheit are **offset scales** — their zero points differ from absolute zero. This means `0 degC` is not `0 K`; it's `273.15 K`. The multiplicative `=>` operator cannot handle offsets, so temperature conversions use dedicated built-in functions.

**Absolute temperature conversions:**

```
toK(20 degC)                    # 293.15 K
toK(68 degF)                    # 293.15 K
toCelsius(300 K)                # 26.85 degC
toCelsius(68 degF)              # 20 degC
toFahrenheit(300 K)             # 80.33 degF
toFahrenheit(20 degC)           # 68 degF
```

**Temperature differences** are purely multiplicative (no offset), so they use separate units and support `=>`:

```
5 deltaC => deltaF              # 9 deltaF
10 deltaF => deltaC             # 5.5556 deltaC
1 deltaC => K                   # 1 K (same magnitude)
```

**Why functions, not `=>`:** The `=>` operator is defined as a multiplicative scale factor. Offset conversions require an additive term (`T_K = T_C + 273.15`), which breaks the algebraic model. Dedicated functions keep the unit system honest.

**Arithmetic with temperature units:**

```
20 degC + 5 deltaC              # 25 degC (absolute + difference = absolute)
25 degC - 20 degC               # 5 deltaC (absolute - absolute = difference)
20 degC + 20 degC               # Error[unit-mismatch]: cannot add two absolute temperatures
20 degC * 2                     # Error[unit-mismatch]: scaling an absolute temperature is meaningless
5 deltaC * 2                    # 10 deltaC (scaling a difference is fine)
```

### Complex Numbers with Units

Complex numbers can carry units. Both the real and imaginary parts share the same unit:

```
(3+4i) Ohm                     # complex impedance: 3 Ohm + 4i Ohm
(3+4i) m                       # complex displacement
```

Arithmetic follows normal complex and unit rules simultaneously:

```
(3+4i) Ohm + (1+2i) Ohm        # (4+6i) Ohm
(3+4i) Ohm * (2 A)             # (6+8i) V
abs((3+4i) Ohm)                # 5 Ohm (magnitude)
```

Complex-unit values require compatible units for addition, just like real-valued units.

---

## 7. Collections

### Vectors

```
let v = [1, 2, 3]
v[0]                            # 1 (0-based indexing)
sum v                           # 6
length v                        # 3
dot [1,2,3] [4,5,6]            # 32
norm [3, 4]                     # 5 (Euclidean norm)
```

**Empty vectors** are valid: `[]`. They can arise from `filter` and are handled consistently:

```
filter (_ > 100) [1, 2, 3]     # [] (empty — no matches)
sum []                          # 0
length []                       # 0
mean []                         # Error[empty-collection]
```

### Matrices

```
let M = [1,2; 3,4]
M[0,1]                          # 2
det M                           # -2
transpose M                     # [1,3; 2,4]
inv M                           # [-2, 1; 1.5, -0.5]
```

Matrix `*` is matrix multiply; `.*` is elementwise. Shape checks enforced at runtime.

**Dimensions and shape:**

```
length [1, 2, 3]                 # 3 (vector length)
length [1,2; 3,4]               # 4 (total element count, consistent with flatten)

shape [1, 2, 3]                  # [3] (vector: single dimension)
shape [1,2; 3,4]                 # [2, 2] (rows, columns)
```

**Linear system solving:**

```
let A = [2,1; 5,3]
let b = [4, 7]
solve A b                       # [5, -6]  (solves Ax = b)
```

`solve A b` is preferred over `inv(A) * b` for numerical stability.

### Ranges

```
[1..5]                          # [1, 2, 3, 4, 5]
[0..2..10]                      # [0, 2, 4, 6, 8, 10]
```

### List Comprehensions

```
[x^2 for x in 1..5]            # [1, 4, 9, 16, 25]

# Filtered comprehension
[x^2 for x in 1..10 if x % 2 == 0]     # [4, 16, 36, 64, 100]
[x for x in readings if x > 300 K]      # filter with units
```

### Construction Functions

```
zeros 5                         # [0, 0, 0, 0, 0]
ones 3                          # [1, 1, 1]
identity 3                      # [1,0,0; 0,1,0; 0,0,1]
linspace 0 1 5                  # [0, 0.25, 0.5, 0.75, 1]
```

### Higher-Order Functions

Named functions, arrow lambdas, or underscore shorthand:

```
# Named function (best for reusable logic)
let double x = x * 2
map double [1, 2, 3]            # [2, 4, 6]

# Arrow lambda (best for complex inline transforms)
map (x -> x * 2) [1, 2, 3]     # [2, 4, 6]
filter (x -> x > 0) [-2, -1, 0, 1, 2]   # [1, 2]

# Underscore shorthand (best for simple single-param transforms)
map (_ * 2) [1, 2, 3]           # [2, 4, 6]
filter (_ > 0) [-2, -1, 0, 1, 2]        # [1, 2]

# Reduce — accumulate with a two-parameter function
reduce (x y -> x + y) 0 [1, 2, 3, 4]    # 10
reduce (x y -> x * y) 1 [1, 2, 3, 4]    # 24
```

Canonical signature: `reduce FUNCTION INITIAL COLLECTION`. `FUNCTION` is a two-parameter lambda or named function, `INITIAL` is the starting accumulator, `COLLECTION` is the vector to fold over. `reduce f init []` → `init`.

```
# zipWith — combine two vectors element-by-element
zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]  # [5, 7, 9]
```

`map` applied to a matrix operates element-wise (consistent with `.*`, `./`, `.^`):

```
map (_ * 2) [1,2; 3,4]          # [2,4; 6,8]
```

For row-wise operations, use comprehensions or manual indexing.

### Collection Operations

```
sort [3, 1, 4, 1, 5]            # [1, 1, 3, 4, 5]
```

Sorting with units: all elements must have compatible units. Elements are normalised to a common unit for comparison:

```
sort [5 m, 300 cm, 1 km]        # [3, 5, 1000] m
sort [5 m, 3 kg]                 # Error[unit-mismatch]
```

```
sortBy (_ * -1) [3, 1, 4]       # [4, 3, 1]  (descending)
reverse [1, 2, 3]               # [3, 2, 1]
take 3 [1, 2, 3, 4, 5]          # [1, 2, 3]
drop 2 [1, 2, 3, 4, 5]          # [3, 4, 5]
first [1, 2, 3]                  # 1
last [1, 2, 3]                   # 3
unique [1, 2, 2, 3, 3, 3]       # [1, 2, 3]
zip [1, 2, 3] [4, 5, 6]         # [[1,4], [2,5], [3,6]] (matrix; calc has no tuple type)
flatten [[1,4], [2,5], [3,6]]   # [1, 4, 2, 5, 3, 6]
contains [1, 2, 3] 2            # true
```

No dedicated `tail`/`init` functions; use `drop`/`take`:

```
drop 1 [1, 2, 3, 4]             # [2, 3, 4]  (like tail)
take (length v - 1) v            # all but last (like init)
```

### Statistical Functions

```
sum [1, 2, 3, 4, 5]             # 15
mean [1, 2, 3, 4, 5]            # 3
median [1, 2, 3, 4, 5]          # 3
stdev [1, 2, 3, 4, 5]           # 1.58
variance [1, 2, 3, 4, 5]        # 2.5
count [1, 2, 3, 4, 5]           # 5
```

`count` counts non-NaN elements; `length` counts all elements (including NaN):

```
length [1, NaN, 3]              # 3
count [1, NaN, 3]               # 2
```

```
# Works with units
let heights = [180 cm, 175 cm, 183 cm, 178 cm]
mean heights                     # 179 cm
```

**NaN-skipping variants** for working with data that has missing values (from CSV empty cells):

```
nansum [1, NaN, 3]              # 4 (skips NaN)
nanmean [1, NaN, 3]             # 2 (skips NaN)
nanmedian [1, NaN, 3]           # 2
nanstdev [1, NaN, 3]            # 1.41
```

The standard versions (`sum`, `mean`, etc.) propagate NaN: `mean [1, NaN, 3]` → `NaN`.

**Boolean aggregation:**

```
any [true, false, true]          # true
all [true, true, true]           # true
all [true, false, true]          # false
any (map (_ > 100) readings)     # are any readings over 100?
```

**Scalar min/max** (in addition to vector forms):

```
min 3 7                          # 3 (two-argument form)
max 3 7                          # 7
min [3, 1, 4, 1, 5]             # 1 (vector form)
```

---

## 8. Functions

### Definition and Usage

```
let circleArea r = pi * r^2
circleArea 5                     # 78.5398

let fahrenheit c = c * 9/5 + 32
fahrenheit 100                   # 212

let quadratic a b c x = a*x^2 + b*x + c
quadratic 1 -2 1 3              # 4
```

### Functions with Conditionals

`if/then/else` is an expression, so it works naturally inside functions:

```
let abs x = if x < 0 then -x else x
let safe_div a b = if b == 0 then 0 else a / b
let clamp x lo hi = if x < lo then lo else if x > hi then hi else x
let relu x = if x > 0 then x else 0
```

### Multi-Line Function Bodies

Function bodies can span multiple lines using indentation. Lines indented deeper than the `let` keyword are part of the body. Local `let` bindings are scoped to the function. The last expression is the return value:

```
let beamStress appliedLoad length width height =
    let moment = appliedLoad * length / 4
    let sectionModulus = width * height^2 / 6
    moment / sectionModulus

beamStress (500 lbf) (3 m) (0.1 m) (0.2 m) => psi
```

Multi-line bodies can combine local bindings with conditionals:

```
let classify_bmi weight height =
    let bmi = weight / height^2
    if bmi < 18.5 then -1
    else if bmi > 25 then 1
    else 0
```

**Rules:**
- The body is all contiguous lines indented deeper than the `let` line
- Local `let` bindings are scoped to the function body — they do not leak into the enclosing scope
- The last expression in the body is the return value
- Local functions (nested `let f x = ...`) are allowed
- A blank line at the outer indentation level ends the body

**Semicolons for one-liners:** Functions can also be written on a single line using `;` to separate statements:

```
calc -e "let f x = let y = x * 2; y + 1; f 5"
```

### Functions with Units

Units flow through function arguments naturally:

```
let momentum mass velocity = mass * velocity
momentum (10 kg) (5 m/s)        # 50 kg*m/s

let kinetic_energy m v = 0.5 * m * v^2
kinetic_energy (10 kg) (5 m/s)  # 125 J
```

### Core Math Functions

Standard math functions work on scalars (and propagate units where applicable):

```
# Trigonometric (angle mode: rad by default)
sin (pi / 6)                     # 0.5
cos (pi / 3)                     # 0.5
tan (pi / 4)                     # 1.0

# Inverse trigonometric (return radians by default)
asin 0.5                         # 0.5236 (pi/6)
acos 0.5                         # 1.0472 (pi/3)
atan 1                           # 0.7854 (pi/4)

# Exponentials and logarithms
exp 1                            # 2.71828 (e^x)
ln (exp 3)                       # 3 (natural log)
log 1000                         # 3 (base-10 log, alias: log10)
log10 100                        # 2
```

**Note:** `log` is base-10 in calc, matching scientific calculators. Use `ln` for natural log (base *e*). If you're used to `log` meaning natural log (Python, C, Julia), use `ln` instead.

```
# Roots and absolute value
sqrt 49                          # 7
cbrt 27                          # 3
abs -42                          # 42
abs (3+4i)                       # 5 (complex magnitude: sqrt(re² + im²))
abs ((3+4i) Ohm)                 # 5 Ohm (magnitude preserves unit)
```

Note: the `let abs x = if x < 0 then -x else x` definition earlier in §8 is an illustrative example of conditionals, not the actual built-in implementation. The built-in `abs` dispatches by type and handles both real and complex arguments.

```
# Rounding
floor 3.7                        # 3
floor -2.3                       # -3
ceil 3.2                         # 4
ceil -2.7                        # -2

# Remainder (Euclidean — result is always non-negative)
rem  7  3                        # 1
rem -7  3                        # 2
rem  7 -3                        # 1
rem -7 -3                        # 2
```

### Additional Math Functions

Beyond the core functions, calc provides commonly needed engineering and scientific functions:

```
# Trigonometric (extended)
atan2 1 1                        # 0.7854 (pi/4) — quadrant-correct arctangent
hypot 3 4                        # 5 — sqrt(x^2 + y^2) without overflow

# Rounding with precision
round 3.14159                    # 3 (nearest integer)
round 3.14159 2                  # 3.14 (to N decimal places)

# Sign and clamping
sign -5                          # -1 (returns -1, 0, or 1)
sign 0                           # 0
clamp 15 0 10                    # 10 (bound to [lo, hi])
lerp 0 100 0.25                  # 25 (linear interpolation: a + t*(b-a))

# Integer math
factorial 5                      # 120 (non-negative integers only)
gcd 12 8                         # 4
lcm 4 6                          # 12

# Combinatorics
nCr 10 3                         # 120 (combinations: n choose r)
nPr 10 3                         # 720 (permutations)
```

---

## 8a. Lambdas

Lambdas are lightweight anonymous functions for inline use. They are **only valid as arguments to higher-order functions** (`map`, `filter`, etc.) — they cannot be bound to names or returned from functions.

### Arrow Lambdas

```
(x -> x * 2)                    # single parameter
(x y -> x + y)                  # multiple parameters
```

The arrow `->` binds the entire body up to the closing `)`, so `(x -> x * 2 + 1)` parses as `(x -> ((x * 2) + 1))`.

```
map (x -> x^2) [1, 2, 3]                  # [1, 4, 9]
filter (x -> x > 0 && x < 10) values      # compound predicate
map (x -> (x - mean data) / stdev data) data  # z-score normalization
```

Multi-parameter lambdas are used with higher-order functions that pass multiple arguments (`zipWith`, `reduce`):

```
zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]   # [5, 7, 9]
reduce (acc x -> acc + x^2) 0 [1, 2, 3]       # 14 (sum of squares)
```

### Underscore Shorthand

For simple single-parameter transforms, `_` acts as an implicit parameter:

```
(_ * 2)                          # equivalent to (x -> x * 2)
(_ > 0)                          # equivalent to (x -> x > 0)
(_ => km/h)                      # equivalent to (x -> x => km/h)
```

Each `_` in an underscore lambda refers to the same single parameter. Multiple `_` occurrences do **not** create multiple parameters:

```
map (_ * _) [2, 3, 4]           # [4, 9, 16] — squares, not two-param
```

For multi-parameter cases, use an arrow lambda instead.

### Lambdas with Units

Units flow through lambdas just as they do through named functions:

```
let speeds = [10 m/s, 20 m/s, 30 m/s]
map (_ => km/h) speeds                     # [36, 72, 108] km/h
filter (_ > 15 m/s) speeds                 # [20, 30] m/s
map (v -> 0.5 * 10 kg * v^2) speeds       # kinetic energies in J
```

Inside lambdas, unit attachment follows the same precedence rules as in top-level expressions. A bare identifier following a number literal or unit expression is parsed as unit attachment, regardless of context:

```
# Unit attachment inside a lambda body:
filter (_ < 130 km/h) speeds
# Parses as: filter (_ < (130 km/h)) speeds
# 130 is a number literal, so km attaches as a unit.
# Then / h divides by the unit h (hours).
```

**Gotcha:** if a variable named `km` or `h` is in scope, it shadows the unit within the lambda body. Avoid naming variables after units.

### Restrictions

Lambdas are inline-only. They cannot be bound to names, stored in variables, or returned from functions:

```
> let f = (x -> x * 2)
Error[lambda-not-value] lambdas cannot be assigned to names; use 'let f x = x * 2' instead

> let make_adder n = (x -> x + n)
Error[lambda-not-value] lambdas cannot be returned from functions
```

This keeps calc as a calculator with convenient inline notation, not a functional programming language.

---

## 9. REPL

### Prompt

```
calc(rad, p=12)> ans
```

Prompt shows current angle mode and precision.

### Commands

| Command | Effect |
|---------|--------|
| `:help` | Show help |
| `:vars` | List variables and functions (see format below) |
| `:units` | List available units |
| `:type EXPR` | Show the type, unit, and shape of a binding or expression |
| `:info NAME` | Show details about a built-in function (arity, description) |
| `:precision N` | Set significant digits |
| `:angle rad\|deg\|grad` | Set trig angle mode |
| `:base 2\|8\|10\|16` | Set integer display base |
| `:load FILE` | Load a file (.calc, .csv, .tsv, .json; bindings merge into session) |
| `:reload` | Re-run the last `:load`ed file |
| `:watch FILE` | Run a script and re-run on file change |
| `:unwatch` | Stop watching |
| `:undo` | Revert the last statement (unbind or restore shadowed value) |
| `:clear` | Clear all user bindings |
| `:reset` | Clear bindings and reload watched/loaded file |
| `:quit` | Exit |

### `:vars` Output Format

```
calc> :vars
  g         = 9.80665 m/s^2
  h         = function (1 param)
  readings  = vector (100 values, unit: K)
  M         = matrix (3×3)
```

Shows name, value summary (truncated for large collections), unit if present, and "function" with arity for functions. Bindings are listed in definition order. Rebinding an existing name moves it to the position of its newest definition; the reserved `ans` binding is not listed.

### `:type` and `:info`

```
calc> :type resistance
  resistance : scalar, unit: Ohm

calc> :info atan2
  atan2 : built-in function, signature: atan2(y, x), arity: 2
  Quadrant-correct arctangent of y/x. Respects the --angle mode.
```

### Script Development Workflow

The REPL is designed to support iterative script development. When you `:load` a file, its bindings merge into your session so you can inspect and test them interactively. This works with `.calc` scripts, CSV, and JSON files:

```
calc> :load physics.calc
  loaded 4 bindings: g, h, freefall, terminal_v

calc> h (2 s)
19.6133 m

calc> g
9.80665 m/s^2
```

Loading data files works the same way:

```
calc> :load readings.csv
  loaded 3 columns: time (100 values), temp (100 values), pressure (100 values)

calc> mean temp
20.725

calc> let temp = withUnit K temp
calc> mean temp
20.725 K
```

`:reload` re-runs the last loaded file, which is useful when you've edited it externally. It clears bindings from the previous load before re-executing, so removed definitions don't linger:

```
# edit physics.calc in your editor, then:
calc> :reload
  loaded 5 bindings: g, h, freefall, terminal_v, drag

calc> drag (10 m/s)
0.5 N
```

`:watch FILE` goes a step further — it monitors the file for changes and automatically re-runs it whenever you save. Output from each re-run is printed to the REPL so you see results immediately. This gives you a live feedback loop: edit in your editor, save, see results in the REPL, poke at values interactively:

```
calc> :watch physics.calc
  watching physics.calc (press :unwatch to stop)
  loaded 5 bindings: g, h, freefall, terminal_v, drag

# you save physics.calc externally:
  [reloaded] loaded 5 bindings: g, h, freefall, terminal_v, drag

calc> :unwatch
  stopped watching physics.calc
```

`:reset` clears all user bindings and then re-runs the loaded/watched file, giving you a clean slate without restarting the REPL.

Script errors during `:load`, `:reload`, or `:watch` are displayed inline but don't crash the REPL — you fix the script and reload:

```
calc> :reload
  Error[parse] at line 12, col 8: unexpected token '+'
  hint: check expression after 'let drag ='
  3 of 5 bindings loaded (stopped at first error)

calc> # fix the file, then:
calc> :reload
  loaded 5 bindings: g, h, freefall, terminal_v, drag
```

### Multiline Input

The REPL auto-detects incomplete expressions and shows a continuation prompt:

```
calc> let beamStress appliedLoad length width height =
....>     let moment = appliedLoad * length / 4
....>     let sectionModulus = width * height^2 / 6
....>     moment / sectionModulus
```

**Continuation triggers:** The REPL enters multiline mode when a line ends with an incomplete expression — unclosed `(`, `[`, a trailing `=` on a `let` binding, `if` without matching `else`, or a trailing operator. The `....>` continuation prompt indicates multiline mode.

**Explicit continuation:** A trailing `\` forces continuation on the next line, even for complete expressions.

**Cancel:** An empty line at the continuation prompt cancels the multiline input and returns to the main prompt.

### History

Arrow key navigation through previous inputs. History persisted at `$XDG_STATE_HOME/calc/history`. Multiline entries are stored as a single history item.

### Tab Completion

Complete function names, variable names, unit names, and REPL commands. Tab-completes file paths after `:load` and `:watch`.

---

## 10. Output Formats

### Notation Modes

The `notation` setting (via the config file or `--notation`) controls how numbers are formatted in output:

| Mode | Description | `0.00123` | `12345.6` | `1234567890` |
|------|-------------|-----------|-----------|--------------|
| `auto` | Fixed for readable values; switches to scientific when magnitude > 10^precision or < 10^-4 | `0.00123` | `12345.6` | `1.23457e9` |
| `scientific` | Always one digit before the decimal point | `1.23e-3` | `1.23456e4` | `1.23457e9` |
| `engineering` | Exponents in multiples of 3 (matches SI prefixes) | `1.23e-3` | `12.3456e3` | `1.23457e9` |

Default is `auto`. All modes respect the `--precision` setting for significant digits.

### Text Output

One result per line. `let` bindings are silent unless `--show-expr` is set.

```
calc> let x = 42
calc> x + 8
50
calc> 10 m => ft
32.8084 ft
```

### Vector Display

When all elements of a vector share the same unit, the unit is displayed once after the closing bracket:

```
[60, 85, 120, 150, 200] km/h
```

When elements have compatible but different units (e.g., m and cm), they are normalised to the first element's unit before display:

```
[5 m, 300 cm]                   # displayed as [5, 3] m
```

In JSON output, a homogeneous-unit vector emits a single `"unit"` key:

```json
{ "value": [60, 85, 120, 150, 200], "unit": "km/h" }
```

### JSON Output

```json
{
  "results": [
    { "name": "x", "value": 42 },
    { "expr": "x + 8", "value": 50 },
    { "expr": "10 m => ft", "value": 32.8084, "unit": "ft" },
    { "expr": "det M", "value": -2 },
    { "expr": "[1,2]", "value": [1, 2] },
    { "expr": "3+4i", "value": { "re": 3, "im": 4 } }
  ],
  "precision": 12,
  "angle": "rad",
  "errors": []
}
```

Additional JSON type examples:

```json
{ "expr": "[1,2; 3,4]", "value": [[1, 2], [3, 4]] }
{ "expr": "[1,2; 3,4] m", "value": [[1, 2], [3, 4]], "unit": "m" }
{ "expr": "true", "value": true }
{ "expr": "grade 85", "value": "B" }
```

High-precision numbers that exceed ~15 significant digits emit both a machine `value` and a lossless `repr`:

```json
{ "repr": "1.234567890123456789", "value": 1.2345678901234567 }
```

### Batch Error Handling

Default: fail-fast on first error, return non-zero exit code.

With `--continue`: collect all results and errors in output. JSON includes an `errors` array alongside `results`.

---

## 11. Data Import

### The `load` Statement

`load` reads an external data file and introduces named bindings into the current scope. It works in REPL sessions, `.calc` scripts, and via CLI `-f`:

```
load "readings.csv"              # in a script
```

```
calc> :load readings.csv         # in the REPL (via : command)
```

```bash
calc -f readings.csv -f analysis.calc   # from the CLI
```

All three are equivalent — they run the same internal pipeline and produce the same bindings.

**Supported file types** (detected from extension):

| Extension | Format | Pipeline |
|-----------|--------|----------|
| `.calc` | Calc script | Parsed and executed as calc statements |
| `.csv` | Comma-separated values | CSV pipeline (see below) |
| `.tsv` | Tab-separated values | CSV pipeline with tab delimiter |
| `.json` | JSON | JSON pipeline (see below) |

**Path resolution**: relative to the script's directory (for scripts), or the current working directory (for REPL and CLI). Paths must be string literals — they cannot be computed at runtime.

**Scope**: bindings from `load` merge into the current scope. In scripts, they're visible from the point of the `load` statement onward. In the REPL, they persist for the session. Re-loading the same file (via `:reload` or re-executing `load`) clears previous bindings from that file before reintroducing them.

### CSV Pipeline

CSV files are parsed into named vector bindings — one per numeric column.

**Processing steps:**

1. **Delimiter detection**: `.csv` uses comma; `.tsv` uses tab
2. **Header row**: the first row is treated as column headers
3. **Header sanitization**: column names are converted to valid calc identifiers — spaces and hyphens become underscores, non-ASCII characters are stripped, names starting with a digit get a leading underscore. If sanitization changes a name, a warning is printed
4. **Column parsing**: each column is parsed as numeric values. Integers stay as integers; values with decimal points become floating point
5. **Empty cells**: treated as `NaN`
6. **Non-numeric columns**: skipped entirely with a warning (CSV string data is not imported; see String Literals in §12 for calc's limited string support)
7. **Result**: each numeric column becomes a named vector binding
8. **Duplicate column names**: if two or more columns have the same name after sanitisation, suffixes `_2`, `_3`, etc. are appended to disambiguate. A warning is printed when duplicates are detected (e.g., headers `"value"`, `"value"` → bindings `value`, `value_2`)

**Example:**

Given `sensor_data.csv`:

```
time,temp_celsius,pressure_kpa,location
0,20.1,101.3,lab-a
1,20.5,101.2,lab-a
2,21.0,101.1,lab-b
3,21.3,101.0,lab-b
```

```
calc> :load sensor_data.csv
  loaded 3 columns: time (4 values), temp_celsius (4 values), pressure_kpa (4 values)
  skipped 1 non-numeric column: location

calc> mean temp_celsius
20.725

calc> temp_celsius
[20.1, 20.5, 21.0, 21.3]
```

**Annotating with units:**

```
let temp_celsius = withUnit K temp_celsius     # if data is actually in Kelvin
let pressure_kpa = withUnit kPa pressure_kpa
let time = withUnit s time

mean pressure_kpa                               # 101.15 kPa
```

**Naming convention tip**: since calc has no way to know what units the data represents, it helps to encode units in CSV column headers (`temp_celsius`, `pressure_kpa`, `time_s`). The header names flow through as binding names, making the annotation step self-documenting.

**Accessing rows**: CSV data is column-oriented. To access "row N" across all columns, index each column vector:

```
load "data.csv"
# Columns: time (100 values), temp (100 values), pressure (100 values)

time[2]                          # 3rd time value (0-based)
temp[2]                          # 3rd temp value
pressure[2]                     # 3rd pressure value

# Or build a row vector:
let row2 = [time[2], temp[2], pressure[2]]
```

### JSON Pipeline

JSON files are parsed into named bindings based on their structure. The pipeline handles several common JSON shapes.

**Shape 1: Object with `"vars"` key (seed format)**

The most explicit format. Each entry specifies a value and optional unit:

```json
{
  "vars": {
    "g": { "value": 9.80665, "unit": "m/s^2" },
    "t": { "value": 2.5, "unit": "s" },
    "samples": { "value": [1.2, 3.4, 5.6] }
  }
}
```

```
calc> :load params.json
  loaded 3 bindings: g (9.80665 m/s^2), t (2.5 s), samples (vector, 3 values)
```

This is the only JSON shape where units are attached automatically — because the format explicitly declares them.

**Shape 2: Plain object (key-value)**

Each key becomes a binding. Values are mapped by type:

```json
{
  "gravity": 9.81,
  "readings": [20.1, 20.5, 21.0, 21.3],
  "transform": [[1, 0], [0, 1]],
  "impedance": { "re": 3.0, "im": 4.0 }
}
```

```
calc> :load config.json
  loaded 4 bindings: gravity (scalar), readings (vector, 4 values),
    transform (matrix, 2×2), impedance (complex)
```

Type mapping rules:
- Number → scalar
- Array of numbers → vector
- Array of equal-length arrays of numbers → matrix
- Object with `"re"` and `"im"` keys → complex number
- Boolean → boolean
- Everything else (strings, nested objects, mixed arrays) → skipped with warning

**Shape 3: Array of uniform objects (tabular)**

Treated like CSV — each key becomes a column vector:

```json
[
  { "time": 0, "temp": 20.1, "pressure": 101.3 },
  { "time": 1, "temp": 20.5, "pressure": 101.2 },
  { "time": 2, "temp": 21.0, "pressure": 101.1 }
]
```

```
calc> :load measurements.json
  loaded 3 columns: time (3 values), temp (3 values), pressure (3 values)
```

This produces the same result as loading an equivalent CSV. Unit annotation via `withUnit` works identically.

**Shape 4: Array of numbers**

Produces a single vector binding named after the file stem:

```json
[1.5, 2.3, 4.1, 3.8, 2.9]
```

```
calc> :load samples.json
  loaded 1 binding: samples (vector, 5 values)
```

### Complete Data Analysis Workflow

A typical workflow combining CSV data with a `.calc` analysis script:

**readings.csv:**

```
time_s,voltage_mv,current_ma
0.0,4.98,10.1
0.1,5.02,10.0
0.2,5.01,9.98
0.3,4.99,10.02
0.4,5.03,9.99
```

**analysis.calc:**

```
# Load and annotate data
load "readings.csv"
let time_s = withUnit s time_s
let voltage_mv = withUnit mV voltage_mv
let current_ma = withUnit mA current_ma

# Convert to base units
let voltage = voltage_mv => V
let current = current_ma => A

# Analysis
let mean_voltage = mean voltage
let mean_current = mean current

# Compute resistance (Ohm's law: R = V/I)
let resistance = mean_voltage / mean_current

mean_voltage
mean_current
round (resistance => Ohm) 4
```

**Running it:**

```bash
calc -f analysis.calc
```

Output:

```
0.005006 V
0.010018 A
0.4997 Ohm
```

Or interactively:

```
calc> :load readings.csv
  loaded 3 columns: time_s (5 values), voltage_mv (5 values), current_ma (5 values)

calc> mean voltage_mv
5.006

calc> let voltage_mv = withUnit mV voltage_mv
calc> mean voltage_mv
5.006 mV

calc> mean voltage_mv => V
0.005006 V
```

### Data Import Errors

```
> load "missing.csv"
Error[file-not-found] file 'missing.csv' not found

> load "image.png"
Error[unsupported-format] unsupported file type '.png'; expected .calc, .csv, .tsv, or .json

> load "malformed.csv"
Error[csv-parse] at row 15: expected 4 columns, found 3
  hint: check for missing or extra delimiters on this row

> load "bad.json"
Error[json-parse] at line 8: unexpected token ']'
  hint: check for trailing commas or missing values
```

Header sanitization warnings:

```
calc> :load messy_headers.csv
  loaded 3 columns: sensor_id (50 values), temp_c (50 values), rel_humidity (50 values)
  warning: renamed columns: "Sensor ID" -> sensor_id, "Temp (°C)" -> temp_c,
    "Rel. Humidity" -> rel_humidity
```

---

## 12. Detailed Semantics

### Angles and Trig

- If `--angle deg`, numeric trig arguments are treated as degrees
- Explicit units override: `sin(1 rad)` works regardless of angle mode
- Inverse trig returns values in current angle mode
- Strict mode requires dimensionless arguments for `exp`, `log`, and trig unless an angle unit is provided

### Comparisons with Units

- Auto-convert compatible units before comparison: `30 cm < 0.5 m` → `true`
- Incompatible dimensions raise `unit-mismatch`

### Comparison Chaining

Chained comparisons are **not supported** in v1. The expression `1 < x < 10` parses as `(1 < x) < 10`, which compares a boolean to a number and produces a type error.

Use the explicit form instead:

```
1 < x && x < 10                # correct
```

This avoids parsing ambiguity and keeps the grammar simple. Chained comparisons may be considered for a future version.

### Special Values: Division by Zero, NaN, and Overflow

**Division by zero:**

```
1 / 0                           # Error[division-by-zero]
0 / 0                           # Error[division-by-zero]
5 % 0                           # Error[division-by-zero]
```

Calc does not produce `Inf` or `-Inf` — all divisions by zero are errors. This keeps behaviour predictable.

**Power edge cases:**

```
0 ^ 0                           # 1 (standard mathematical convention, IEEE 754 pow)
(-1) ^ 0.5                      # 0+1i (default mode, complex enabled)
(-1) ^ 0.5                      # Error[domain] (strict mode or --complex off)
```

**NaN semantics:**

NaN arises from CSV empty cells (§11) and propagates through operations:

- Arithmetic: `NaN + x` → `NaN`, `NaN * 0` → `NaN`
- Comparisons: `NaN == NaN` → `false`, `NaN != NaN` → `true`, `NaN < 5` → `false`
- Statistics: `mean [1, NaN, 3]` → `NaN` (use `nanmean` to skip NaN values)
- Units: NaN preserves its unit — `NaN m + 5 m` → `NaN m`

`NaN` can be used as a literal in expressions:

```
let missing = NaN
missing + 5                     # NaN
NaN == NaN                      # false
```

**Integer overflow:**

Integer overflow silently promotes to float (no wraparound):

```
9223372036854775807 + 1          # 9.22337e18 (float)
```

**Float overflow:**

```
1e308 * 10                      # Error[overflow]
```

Float underflow to zero is acceptable. In `--strict` mode, underflow produces a warning.

### Numeric Type Promotion

All division produces float results — there is no integer division:

```
5 / 2                           # 2.5 (not 2)
7 / 1                           # 7.0
5 ^ -1                          # 0.2
```

For explicit integer division, use `floor(a / b)`.

When integers and floats are mixed in an operation, the integer is promoted to float before evaluation. This applies to all arithmetic operators.

### Decimal Semantics

- Decimal engine targets IEEE 754-like behavior with round half-even
- Precision is significant digits, controlled by `--precision N`
- Power with units: integer exponents allowed for dimensioned bases; non-integer requires dimensionless

### Strict Mode

When `--strict` is enabled:
- No implicit promotion to complex; `sqrt(-1)` errors
- `exp`, `log`, `sin`, `cos`, `tan` require dimensionless input (unless explicit angle unit for trig)
- Comparisons between incompatible units are errors (instead of coercion attempts)
- Float underflow produces a warning

### Identifiers

- ASCII letters, digits, `_`; cannot start with a digit
- A bare `_` is reserved as the lambda placeholder — it is not a valid user identifier. Underscores within identifiers (`my_var`, `temp_c`) are unaffected
- `ans` is a reserved built-in name (last expression result)
- Unicode identifiers deferred to post-MVP

### Reserved Words

The following keywords cannot be used as user-defined identifiers:

`let`, `if`, `then`, `else`, `for`, `in`, `true`, `false`, `ans`, `unit`, `load`, `NaN`

Built-in function names (`sin`, `cos`, `map`, etc.) are not reserved — they can be shadowed by user bindings, though doing so produces a warning.

### Statement Separators

Statements are separated by newlines or by semicolons (`;`). Semicolons allow multiple statements on one line, which is essential for CLI `-e` usage:

```bash
calc -e "let x = 5; let y = 10; x + y"        # 15
calc -e "let f x = x^2; f 7"                   # 49
```

In scripts, newlines are the primary separator. Semicolons are optional but allowed everywhere.

### Function Application vs. Unit Attachment

Function application (precedence 1) binds tighter than unit attachment (precedence 3). This means:

```
let f x = x * 2
f 5 m                           # (f 5) m → 10 m (unit attached to result)
f (5 m)                         # f(5 m) → 10 m (unit passed as argument)
```

In this case both produce `10 m`, but the distinction matters when the function interacts with units differently. **Rule of thumb:** always parenthesise unit-bearing arguments to avoid ambiguity: `f (5 m)`.

### Comprehension Scoping

Comprehension variables are local to the comprehension and do not affect outer bindings:

```
let x = 10
[x^2 for x in 1..5]             # [1, 4, 9, 16, 25]
x                                # 10 (unchanged)
```

**Multi-clause comprehensions** create nested iteration. Inner clauses can reference variables from outer clauses:

```
[a + b for a in 1..3, for b in 1..a]
# a=1: b in 1..1 → [2]
# a=2: b in 1..2 → [3, 4]
# a=3: b in 1..3 → [4, 5, 6]
# Result: [2, 3, 4, 4, 5, 6]
```

Scoping rules for multi-clause comprehensions:
- Each `for` variable is local to the comprehension
- Inner clauses can reference outer clause variables (e.g., `for b in 1..a`)
- The `if` clause can reference all loop variables
- The body expression can reference all loop variables
- Comprehension variables shadow outer bindings within the comprehension; outer bindings are restored after the comprehension completes

### `unit` Statement Scoping

`unit` definitions are **top-level only** — they cannot appear inside function bodies. They are valid in scripts, the REPL, and in files loaded via `load`. All `unit` definitions are global (they go into the unit namespace, not the value namespace).

### Complex Literal Parsing

Complex literals use the form `NUMBER+NUMBERi` or `NUMBERi`:

```
3+4i                            # 3 + 4i
1.5e2+3i                        # 150 + 3i (scientific notation in real part)
1+3e2i                          # 1 + 300i (scientific notation in imaginary part)
5i                              # 0 + 5i (purely imaginary)
```

The `i` suffix binds to the immediately preceding number. The `+` or `-` between real and imaginary parts is part of the literal syntax, not addition.

### REPL Output

- `let` bindings are silent unless `--show-expr` is active
- Bare expressions print the value
- With `--show-expr`: print `expr = value [unit]`

### `load` Semantics

- `load` is a statement, not an expression — it does not produce a value
- The path argument must be a string literal; computed paths are a parse error
- Bindings introduced by `load` are visible from the point of the statement onward (in scripts) or for the session (in REPL)
- Re-loading a file clears bindings from the previous load of that same file before reintroducing them
- Circular loads (A loads B which loads A) are detected and produce an error
- `load` of a `.calc` file is equivalent to executing that file's statements in the current scope
- **Name collisions**: bindings from `load` shadow existing bindings with the same name (standard shadowing rules apply). Use `:undo` to revert the load if needed. The `:reload` command clears bindings from the previous load before reintroducing them, but does not restore pre-load user bindings

### `withUnit` Semantics

- `withUnit UNIT VALUE` → returns the value with the specified unit attached
- Works on scalars: `withUnit K 20.1` → `20.1 K`
- Works on vectors: `withUnit kPa [101.3, 101.2]` → `[101.3, 101.2] kPa`
- Errors with `already-has-unit` if the value already carries a unit
- The unit argument must be a valid unit identifier or compound unit expression
- `withUnit` does not perform conversion — it asserts the value is already in the given unit
- **Parsing**: `withUnit` is syntactically special — the first argument is parsed as a unit expression (like the right-hand side of `=>`), not as a value/variable lookup. This means `withUnit K 20.1` parses `K` as the unit kelvin, not as an identifier lookup. See the grammar in §20

### String Literals

Calc supports string literals as display-only values. Strings are delimited by double quotes and can contain any characters:

```
"hello"
"stainless steel"
"Grade: A"
```

String operations:
- Equality comparison: `"a" == "a"` → `true`, `"a" != "b"` → `true`
- All other comparisons: `Error[type]` — strings have no ordering
- Arithmetic: `Error[type]` — strings cannot participate in arithmetic
- Units: `Error[type]` — strings cannot carry units
- Collections: strings cannot appear in vectors or matrices
- Assignment: strings can be bound with `let` and returned from functions
- Output: printed as-is (no quotes) in text mode; quoted in JSON mode
- `ans`: strings can be the value of `ans`

Strings are intended for labelling and classification in conditional expressions. They are not a general-purpose data type.

### Lambda Semantics

- **Arrow lambdas** `(x -> expr)`: introduce one or more named parameters. The body `expr` can reference the parameters and any names in the enclosing scope (closures over the lexical environment)
- **Underscore lambdas** `(_ op expr)`: desugar to a single-parameter arrow lambda. All occurrences of `_` in the expression bind to the same parameter. `(_ * _)` is `(x -> x * x)`, not `(x y -> x * y)`
- **Arity**: arrow lambdas have arity equal to the number of named parameters. Underscore lambdas always have arity 1
- **Restriction**: lambdas are only valid syntactically as arguments to function calls. The parser rejects lambdas in `let` binding right-hand sides, in function return positions, and as standalone expressions
- **Type behavior**: lambdas are not values in calc's type system. They cannot be stored, passed through collections, or inspected. They exist only as transient arguments to higher-order built-ins
- **Unit propagation**: units flow through lambda bodies the same way they flow through named function bodies — no special rules

### Recursion

Recursion is **not supported** in v1. A function's closure captures the environment at definition time, so the function cannot reference itself:

```
let factorial n = if n <= 1 then 1 else n * factorial (n - 1)
factorial 5    # Error[undefined] undefined variable 'factorial'
```

The name `factorial` is not yet bound when the function body's closure is created, so recursive calls produce an `Error[undefined]`. Use iterative approaches (`reduce`, comprehensions) instead. Recursive definitions via `let rec` are planned for a future version (see §24).

### `ans` Semantics

- `ans` holds the result of the last evaluated bare expression (not `let` bindings)
- In batch mode, `ans` tracks the last expression result sequentially
- At REPL startup and after `:clear`, `ans` is undefined — referencing it before any expression is evaluated produces an `undefined` error

### Language Versioning

- `--lang-version X.Y` pins behavior for reproducibility
- Scripts may declare a header pragma: `#!calc lang=1.0`

---

## 13. Error Model

### Error Structure

Every error includes:
- **Type**: categorized (parse, runtime, unit-mismatch, undefined, timeout, file-not-found, unsupported-format, csv-parse, json-parse, already-has-unit, lambda-not-value, division-by-zero, overflow, domain, empty-collection, reserved-word, singular-matrix, etc.)
- **Span**: position in source (line, column, length)
- **Message**: human-readable description
- **Hint**: actionable suggestion when possible

### Example Errors

```
> 5 m + 3 s
Error[unit-mismatch] at col 5: 5 m + 3 s
  left:  [L]
  right: [T]
  hint:  convert compatible units before adding

> let area = pi * r^2
Error[undefined] at col 16: undefined variable 'r'

> circleArea
Error[arity] 'circleArea' requires 1 argument, got 0

> 10 meters
Error[unknown-unit] unknown unit 'meters'; did you mean 'm'?

> averge [1, 2, 3]
Error[undefined] unknown function 'averge'; did you mean 'mean'?

> let f = (x -> x * 2)
Error[lambda-not-value] lambdas cannot be assigned to names; use 'let f x = x * 2' instead

> (x -> x * 2)
Error[lambda-not-value] lambdas are only valid as arguments to functions like map or filter

> 1 / 0
Error[division-by-zero] at col 3: division by zero
  hint: check that the divisor is non-zero

> factorial -1
Error[domain] 'factorial' requires a non-negative integer, got -1

> mean []
Error[empty-collection] 'mean' requires a non-empty vector

> inv [1,2; 2,4]
Error[singular-matrix] matrix is singular (determinant is 0); cannot invert

> 1e308 * 10
Error[overflow] result exceeds representable range

> let if = 5
Error[reserved-word] 'if' is a reserved keyword and cannot be used as an identifier

> let f x =
>     let y = x / 0
>     y + 1
> f 5
Error[division-by-zero] at line 2, col 17: division by zero
  in function 'f', called at line 4
  hint: check that the divisor is non-zero
```

### Additional Error Examples (cross-references)

Several error types are demonstrated in context within other sections of this specification:

- **already-has-unit**: see §6 (Units) — attaching a unit to an expression that already carries one, e.g. `(5 m) kg`.
- **csv-parse** / **json-parse**: see §11 (Data Import) — malformed CSV rows or invalid JSON structure during `load`.
- **file-not-found** / **unsupported-format**: see §11 (Data Import) — missing file or unrecognised file extension passed to `load`.
- **timeout**: see §3 (CLI Reference) — triggered when `--timeout MS` is set and an evaluation exceeds the time limit.

---

## 14. File Mode

### Script Files (.calc)

```
# monthly-budget.calc
let income = 5000
let rent = 1500
let food = 600
let transport = 200

let expenses = rent + food + transport
let savings = income - expenses
savings
```

Scripts execute top to bottom. `-f` is repeatable; files share state in order. This works for `.calc` scripts, CSV, and JSON data files:

```bash
# Load constants, then run analysis
calc -f constants.calc -f analysis.calc --format json -o results.json

# Load CSV data, then run analysis script against it
calc -f sensor_data.csv -f sensor_analysis.calc

# Load JSON parameters, then evaluate an expression
calc -f params.json -e "g * t^2"
```

### Modules

Scripts can load other scripts and data files using `load`:

```
# analysis.calc
load "constants.calc"           # import calc bindings
load "readings.csv"             # import CSV as column vectors
let temp = withUnit K temp
mean temp
```

---

## 15. Configuration

### Paths

- History: `$XDG_STATE_HOME/calc/history`
- Config: `$XDG_CONFIG_HOME/calc/config.toml`
- Startup: `$XDG_CONFIG_HOME/calc/init.calc` (runs on REPL start)

### Config File

```toml
[display]
precision = 6
notation = "auto"            # auto, scientific, engineering
angle = "rad"

[behavior]
implicit_multiply = false    # allow 2x instead of 2*x (future)
history_size = 1000

[units]
# default_system = "metric"  # future: affects default display units
```

---

## 16. Practical Examples

### Engineering

```
let beamStress appliedLoad length width height =
    let moment = appliedLoad * length / 4
    let sectionModulus = width * height^2 / 6
    moment / sectionModulus

beamStress (500 lbf) (3 m) (0.1 m) (0.2 m) => psi
```

### Scientific

```
let mass = 10 kg
let velocity = 5 m/s
let ke = 0.5 * mass * velocity^2    # 125 J

# Ideal gas law
let pressure = 101325 Pa
let volume = 0.0224 m^3
let R = 8.314 J/(mol*K)
let temp = 273.15 K
let moles = (pressure * volume) / (R * temp)
```

### Financial

```
let prices = [49.99, 29.99, 15.50]

# Named function approach
let addTax price = price * 1.08
let withTax = map addTax prices

# Or with underscore shorthand
let withTax = map (_ * 1.08) prices

sum withTax                          # total with tax

# With units (using custom currency units, post-MVP)
# let cost = 100 USD
# cost => EUR
```

### Data Analysis (inline)

```
let readings = [68, 72, 71, 69, 74]
mean readings                        # 70.8
stdev readings                       # 2.17

let temps = [20 K, 22 K, 19 K, 21 K, 23 K]
mean temps                           # 21 K
max temps - min temps                # 4 K
```

### Data Analysis (from CSV)

```
# Load external data
load "experiment.csv"

# Annotate with units
let time = withUnit s time
let voltage = withUnit mV voltage
let current = withUnit mA current

# Statistics
mean voltage                         # 5.006 mV
stdev current                        # 0.015 mA

# Derived quantity
let resistance = (mean voltage => V) / (mean current => A)
resistance => Ohm                    # 0.4997 Ohm
```

### Conditionals and Classification

```
# Material selector based on temperature
let select_material temp_k =
    let t = toCelsius temp_k
    if t < -40 degC then "stainless steel"
    else if t < 200 degC then "carbon steel"
    else if t < 600 degC then "alloy steel"
    else "nickel alloy"

select_material (450 K)              # "carbon steel"

# Grading function
let grade score =
    if score >= 90 then "A"
    else if score >= 80 then "B"
    else if score >= 70 then "C"
    else "F"

grade 85                             # "B"
```

### Sorting and Filtering

```
let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]

# Sort ascending
sort speeds                          # [60, 85, 120, 150, 200] km/h

# Filter highway-legal speeds (under 130 km/h)
filter (_ < 130 km/h) speeds        # [120, 85, 60] km/h

# Sort by absolute distance from 100
sortBy (x -> abs (x - 100 km/h)) speeds   # [85, 120, 60, 150, 200] km/h
```

### Aggregation with reduce

```
let payments = [250, 475, 125, 890, 340]

# Running total
reduce (a b -> a + b) 0 payments     # 2080

# Largest single payment
reduce (a b -> if a > b then a else b) (first payments) (drop 1 payments)  # 890

# Compound interest: 5 years at different annual rates
let rates = [0.04, 0.05, 0.03, 0.06, 0.04]
let principal = 10000
reduce (bal r -> bal * (1 + r)) principal rates  # ≈ 12440.9
```

### Temperature Conversions

```
# Weather station readings (in Kelvin)
let readings_k = [280 K, 295 K, 310 K, 268 K, 303 K]

# Convert to Celsius for display
let readings_c = map (x -> toCelsius x) readings_k
readings_c                           # [6.85, 21.85, 36.85, -5.15, 29.85] degC

# Find freezing readings
filter (x -> toCelsius x < 0 degC) readings_k   # [268] K

# Boiling point check
let boiling = toK (100 degC)         # 373.15 K
```

### Comprehensions with Filtering

```
# Pythagorean triples up to 20
let triples = [
    [a, b, c]
    for a in 1..20,
    for b in a..20,
    for c in b..20,
    if a^2 + b^2 == c^2
]

# Unit price analysis: only items under $50
let prices = [29.99, 85.00, 12.50, 49.99, 105.00, 35.00]
let affordable = [p for p in prices if p < 50]
mean affordable                      # 31.87
```

### Linear Algebra

```
let A = [1,2; 3,4]
let B = [5,6; 7,8]
A * B                                # matrix multiply
det A                                # -2
transpose A                          # [1,3; 2,4]

let v = [1, 2, 3]
let w = [4, 5, 6]
dot v w                              # 32
cross v w                            # [-3, 6, -3]
```

---

## 17. System Limits

### Numeric

- **Integer range**: 64-bit signed (-9.2×10¹⁸ to 9.2×10¹⁸)
- **Default real engine**: decimal, 28–29 significant digits and exact base-10 arithmetic
- **`--float64` real engine**: IEEE 754 double precision (15–17 significant digits)

### Operational

- Maximum vector/list size: 1,000,000 elements
- Maximum matrix dimensions: 1000×1000 (all modes; `--float64` is recommended at this scale)
- Maximum recursion depth: 1,000 calls
- Maximum syntactic delimiter nesting: 512 levels (deeper input is a parse error)
- Maximum file size: 100 MB for scripts and data files
- Maximum CSV columns: 1,000
- Maximum JSON nesting depth: 50 levels
- Maximum line length: 10,000 characters
- Maximum identifier length: 255 characters

### Performance Warnings

- Lists over 10,000 elements trigger a performance note
- Files over 10 MB trigger a memory usage note
- Recursion over 500 levels triggers a stack note

Performance warnings are advisory: they go to stderr, the result is still computed normally,
and the exit code remains 0. Use `--log-level error` to suppress them.

```calc
sum(zeros(20000))  #=> 0
sum(zeros(5000))   #=> 0
```

---

## 18. Performance Targets

- Startup: < 60 ms on a typical laptop
- Trivial evaluation: < 1 ms
- Matrix operations up to 1000×1000 in float64 mode within memory

---

## 19. Security

- No network access
- No host-language eval, dynamic code generation, plugin loading, or shell-command execution
- Calc scripts have no general filesystem API, directory-listing primitive, or computed-path
  load. A script may read only `.calc`, `.csv`, `.tsv`, and `.json` through
  `load "literal-path"`.
- The CLI/REPL host has these controlled read paths: explicit `-f`, `load`/`:load`/`:watch`,
  the documented config/init/history paths, and interactive path completion after
  `:load`/`:watch`. Completion may list the directory explicitly being completed; this
  discovery is not exposed to calc programs.
- Filesystem writes are limited to an explicit `-o FILE` result and bounded REPL history at
  `$XDG_STATE_HOME/calc/history`. Calc scripts cannot initiate either write.
- Scripts execute only from explicit paths (CLI `-f`, `load`, `:load`, or `:watch`)
- Path resolution: relative to the script's directory (for scripts) or the current working directory (for REPL and CLI)

---

## 20. Grammar Sketch

```
program      = { stmt [ ';' ] } ;
stmt         = replcmd | unitdef | loadstmt | letbind | expr ;
loadstmt     = 'load' STRING ;
replcmd      = ':' ident { token } ;
unitdef      = 'unit' ident '=' [ coefficient ] unit_expr ;
coefficient  = constant_expr ;
              (* constant-foldable and dimensionless; syntactically begins with
                 NUMBER or '(' so the following unit_expr remains unambiguous *)
letbind      = 'let' ident { ident } '=' body ;
body         = expr                              # single-line
             | INDENT { stmt NEWLINE } expr DEDENT ;  # multi-line (indented block)
expr         = conversion ;
conversion   = conditional { '=>' unit_expr } ;
conditional  = 'if' expr 'then' expr 'else' expr
             | logic_or ;
logic_or     = logic_and { '||' logic_and } ;
logic_and    = equality { '&&' equality } ;
equality     = comparison { ( '==' | '!=' ) comparison } ;
comparison   = addition { ( '<' | '<=' | '>' | '>=' ) addition } ;
addition     = multiply { ( '+' | '-' | '.+' | '.-' ) multiply } ;
multiply     = power { ( '*' | '/' | '%' | '.*' | './' ) power } ;
power        = unary ( '^' | '.^' ) power | unary ;   # right-assoc
unary        = [ '!' | '-' ] apply ;
apply        = postfix { primary | '(' args ')' } ;
postfix      = primary { index } ;
index        = '[' expr { ',' expr } ']' ;
unit_expr    = unit_factor { ( '*' | '/' ) unit_factor } ;
unit_factor  = unit_atom | '(' unit_expr ')' ;
unit_atom    = UNIT_IDENT [ '^' INTEGER ] ;
              (* UNIT_IDENT uses the identifier character set plus the micro sign µ;
                 operators such as '*', '/', and '^' are separate tokens *)
primary      = NUMBER [ unit_expr ]
             | BOOLEAN
             | COMPLEX
             | STRING
             | 'NaN'
             | vector
             | matrix
             | range
             | comprehension
             | withunit_expr
             | IDENT
             | lambda
             | underscore_lambda
             | '(' expr ')' ;
lambda       = '(' ident { ident } '->' expr ')' ;
underscore_lambda = '(' underscore_expr ')' ;
             (* underscore_expr is any expr containing '_' as a placeholder;
                desugars to a single-param arrow lambda *)
vector       = '[' [ expr { ',' expr } ] ']' ;
matrix       = '[' row { ';' row } ']' ;
row          = expr { ',' expr } ;
range        = '[' expr '..' [ expr '..' ] expr ']' ;
comprehension = '[' expr for_clause { ',' for_clause } [ 'if' expr ] ']' ;
for_clause    = 'for' IDENT 'in' expr ;
withunit_expr = 'withUnit' unit_expr expr ;
              (* withUnit is syntactically special: the first argument is parsed
                 as a unit expression (like the RHS of =>), not as a value lookup *)
args         = expr { ',' expr } ;
```

**Notes:**
- Statements are separated by newlines or `;` (semicolons)
- Multi-line function bodies use indentation: all contiguous lines indented deeper than the `let` keyword belong to the body; the last expression is the return value
- `INDENT`/`DEDENT` are conceptual tokens representing increased/decreased indentation depth
- `if/then/else` is an expression (sits between `=>` and `||` in precedence); both branches are always required

---

## 21. Implementation Phases

### Phase 1: Core Calculator

- Basic arithmetic operators: `+ - * / ^ %` (floored modulo)
- Operator precedence and parentheses
- Semicolons as statement separators (in addition to newlines)
- Variable binding with `let` (immutable, shadowing)
- `if/then/else` conditional expressions
- Multi-line function bodies (indentation-scoped)
- `ans` for last result
- Math functions: sqrt, cbrt, abs, round (with optional precision), floor, ceil
- Additional math: atan2, sign, hypot, clamp, lerp, factorial, gcd, lcm, nCr, nPr
- Trig functions: sin, cos, tan, asin, acos, atan
- Log/exp: log, ln, log10, exp
- Constants: pi, tau, e, phi
- Booleans (`true`, `false`) and comparison operators (`==`, `!=`, `<`, `<=`, `>`, `>=`)
- Logical operators (`&&`, `||`, `!`)
- Complex number support (`3+4i`) with defined literal parsing rules
- Scientific notation and number formats (hex, binary)
- Division by zero → error (not Inf); integer overflow → float promotion; float overflow → error
- Numeric promotion: all division produces floats; integer/float mixed → float
- Reserved words enforcement
- NaN semantics (propagation through arithmetic and comparisons)
- REPL with history, arrow keys, multiline input (continuation prompt)
- REPL commands: `:quit`, `:help`, `:vars` (with defined format), `:clear`, `:undo`
- REPL commands: `:type`, `:info` for inspecting bindings and built-ins
- Script development: `:load` (.calc files), `:reload`, `:watch`, `:unwatch`, `:reset`
- CLI flags: `-e`, `--repl`
- Stdin piping (treated as script, processed after `-f` files)
- Exit codes: 0, 2, 3

### Phase 2: Units and Conversion

- Unit attachment: `5 m`, `9.8 m/s^2`
- Unit arithmetic with dimensional checking
- Conversion operator: `10 ft => m`
- Mixed unit arithmetic (auto-converts to left-hand unit)
- Built-in unit categories (length, mass, time, speed, force, energy, etc.)
- Temperature conversions: `toK`, `toCelsius`, `toFahrenheit` functions
- Temperature difference units: `deltaC`, `deltaF` (support `=>` conversion)
- Temperature arithmetic rules (absolute + difference, absolute - absolute)
- Custom unit definitions (`unit N = kg*m/s^2`)
- SI prefix auto-application
- Complex numbers with units (e.g., `(3+4i) Ohm` for impedance)
- `withUnit` function for attaching units to dimensionless values
- REPL `:units` command

### Phase 3: Functions, Collections, and Linear Algebra

- Named function definitions with multiple parameters
- Vectors with indexing and operations
- Empty vector support (`[]`) with defined semantics
- Construction: `zeros`, `ones`, `identity`, `linspace`
- Matrices with `det`, `transpose`, `inv`, `dot`, `cross`, `norm`
- `solve A b` for linear systems
- Elementwise operators `.* ./ .^ .+ .-`
- Ranges `[1..5]`, step ranges `[0..2..10]`
- List comprehensions `[x^2 for x in 1..5]` (comprehension variables are local)
- Filtered comprehensions `[x for x in list if predicate]`
- Arrow lambdas `(x -> expr)` — inline only, valid as function arguments
- Underscore shorthand `(_ * 2)` — single-param lambda sugar
- Higher-order: `map`, `filter`, `reduce`, `zipWith`, `sortBy`
- Collection operations: `sort`, `reverse`, `take`, `drop`, `first`, `last`, `unique`, `zip`, `flatten`, `contains`, `length`
- Statistics: sum, mean, median, stdev, variance, count, min, max (scalar and vector forms)
- NaN-skipping variants: nansum, nanmean, nanmedian, nanstdev
- Boolean aggregation: `any`, `all`
- Unit-aware collections

### Phase 4: I/O, Batch, and Data Import

- Batch mode: `-f FILE` (repeatable for .calc, .csv, .tsv, .json), `--continue`
- Output formats: `--format text|json`
- Notation modes: auto, scientific, engineering
- File output: `-o FILE`
- `load` statement for data import within scripts and REPL
- CSV pipeline: header parsing, column extraction, sanitization, NaN handling
- JSON pipeline: seed format, plain objects, tabular arrays, type mapping
- JSON output schema (scalars, complex, vectors, matrices, units)
- High-precision number serialization
- Extend `:load` / `load` to support .csv, .tsv, .json (in addition to .calc from Phase 1)
- Data import errors (file-not-found, unsupported-format, csv-parse, json-parse)
- Exit codes: 4 (IO), 5 (timeout), 130 (SIGINT)
- `--timeout` flag

### Phase 5: Polish and Configuration

- Comprehensive error messages with spans, hints, and did-you-mean suggestions
- Error types: division-by-zero, overflow, domain, empty-collection, reserved-word, singular-matrix
- Tab completion for functions, variables, units, commands
- Help system with function signatures
- Configuration file (`config.toml`)
- Startup script (`init.calc`)
- `--strict` mode (including underflow warnings)
- `--lang-version` and script pragmas
- `--base`, `--angle`, `--precision` CLI flags
- `--complex on|off` flag
- `--show-expr`, `--log-level`
- Performance warnings for large data

---

## 22. Definition of Done

Applies to every phase:

- Documented behavior matches this specification
- Golden tests lock text and JSON output for every example that specifies an expected result;
  contextual file/REPL workflows have equivalent integration coverage
- Property tests cover arithmetic identities and unit algebra
- Parser fuzzing shows no crashes on 1M random inputs
- CLI integration tests cover flags, exit codes, and batch `--continue`
- REPL integration tests verify end-to-end feature operation
- All tests pass; no red builds

---

## 23. Versioning and Compatibility

- CLI releases follow Semantic Versioning
- The v1 language version is `1.0`; this build accepts only `--lang-version 1.0`
- Breaking language changes require a major version bump and migration notes
- `--lang-version` pins behavior; scripts may declare a first-line `#!calc lang=X.Y`
- When both are present they must match; an unsupported or conflicting version is a usage error

---

## 24. Future Enhancements (Post-MVP)

- Currency with live exchange rates
- CSV/JSON write-back from expressions
- Symbolic math (keep expressions symbolic until evaluation)
- Equation solving (solve for variables)
- Plotting (ASCII or graphical output)
- Streaming file I/O for large datasets
- Parallel operations on large collections
- Custom operators (user-defined infix)
- Optional type annotations for functions
- Unicode identifiers and unit names
- Slicing for vectors and matrices (`v[1..3]`, `M[0..2, 1..3]`)
- `let rec` for recursive functions
- Rationals and uncertainty propagation
- Plugin system
- Postfix `!` operator for factorial (in addition to `factorial` function)
- Percentage support (`%` as a unit-like postfix: `20% → 0.2`)
- Chained comparisons (`1 < x < 10`)
- Eigenvalues and eigenvectors
- `gamma` function (continuous generalisation of factorial)
- Matrix decompositions (LU, QR, SVD)

---

## 25. Design Decisions Log

This section records choices made when merging the Calcer and CalcMe specifications, with rationale.

### Unit Syntax: Space-separated (CalcMe) over angle brackets (Calcer)

Calcer used `5<m>`, CalcMe used `5 m`. Chose space-separated because:
- Closer to how math and physics are actually written
- `<>` conflicts with comparison operators and generics in error messages
- Less visual noise in compound units: `9.8 m/s^2` vs `9.8<m/s^2>`
- Trade-off: requires careful parser handling of `f x` (function application) vs `5 m` (unit attachment)

### Conversion Syntax: `=>` over `->` and `|>`

Calcer used `10<ft> |> <m>`, CalcMe used `10 ft -> m`. Originally chose `->`, then changed to `=>` to free `->` for lambda syntax (`(x -> expr)`). This decision paid off — `->` is now used for arrow lambdas (see §8a). `=>` works well for conversion — reads as "becomes" — and `->` carries stronger "maps to" / function connotations across F#, Haskell, Rust, and OCaml. `|>` was rejected because:
- `|>` has strong pipe semantics in F#/Elixir that would confuse those users
- Simpler to parse (no overloaded pipe operator)

### Test Framework: xUnit over NUnit

Both are solid. Chose xUnit for fresh start because:
- More idiomatic for modern .NET
- Better parallel test execution out of the box
- Simpler attribute model

### `ans` for last result (revised from `_`)

Originally chose `_` (CalcMe convention) over `ans` (Calcer convention) for brevity and consistency with F#/Scala/Python. Revised to `ans` to free `_` for underscore lambda shorthand (`map (_ * 2) list`). Rationale:
- `_` as lambda placeholder is a well-known convention (Scala, Kotlin) and is more visually natural than any alternative sigil
- `ans` is what physical calculators use — arguably more intuitive for the non-programmer target audience
- The conflict between `_` as "last result" and `_` as "lambda parameter" would create context-dependent parsing ambiguity that violates the "clear over clever" principle
- `ans` is only 3 characters — the brevity cost is minimal in a REPL

### REPL commands: `:prefix` (CalcMe) over bare words (Calcer)

CalcMe used `:help`, `:vars`. Calcer used `help`, `vars`. Chose `:prefix` because:
- No ambiguity with user-defined variables or functions named `help`, `vars`, etc.
- Clear visual distinction between commands and expressions
- Consistent with GHCi, IPython magic commands

### `mean` over `average`

CalcMe used `mean`, Calcer used `average`. Chose `mean` because:
- Standard mathematical terminology
- Shorter
- `average` is ambiguous (could mean mean, median, or mode depending on context)

### `load` as a statement (not a function) for data import

Data import via `load "file.csv"` is a statement (like `let` and `unit`), not a function call. Chose this because:
- Keeps the file-access surface area explicit and statically analyzable
- Paths must be string literals — no computed paths — which maintains the security boundary
- A function would imply it returns a value, but `load` introduces multiple named bindings (one per CSV column or JSON key)
- Consistent with how `:load` already works in the REPL

### `load` unifies `import` and `--seed`

Rather than having three separate mechanisms (`import` for scripts, `--seed` for JSON, and a new construct for CSV), `load` handles all data import uniformly. The `-f` CLI flag also accepts all supported file types. Chose this because:
- One concept to learn instead of three
- Same behavior whether used from CLI, REPL, or scripts
- File type detected from extension — no format flags needed
- The old `--seed` JSON format is just one of the accepted JSON shapes

### CSV columns as named vectors (not a table type)

CSV data maps directly to calc's existing type system — each column becomes a named vector binding. No new "table" or "dataframe" type. Chose this because:
- Works immediately with all existing operations (mean, stdev, map, filter, etc.)
- No new type system concepts to learn
- Shadowing (`let temp = withUnit K temp`) provides clean unit annotation
- Trade-off: loses explicit row structure, but row-oriented access is uncommon in the target use cases (engineering/scientific analysis is typically column-oriented)

### `withUnit` as a function (not annotation syntax)

Unit annotation on imported data uses a regular function (`withUnit K temp`) rather than special syntax. Chose this because:
- Works within the existing language — no new grammar for annotations
- Composes naturally with `map` for vector annotation
- The shadowing pattern (`let temp = withUnit K temp`) is idiomatic in calc
- No sidecar metadata files or CSV modifications needed
- Trade-off: slightly verbose for many columns, but explicit and transparent

### Two distinct pipelines for CSV and JSON

CSV and JSON are processed by separate internal pipelines rather than a unified "data import" pipeline. Chose this because:
- CSV is inherently tabular and uniform — the transformation is predictable (grid of text → named vectors)
- JSON is a tree with variable structure — the pipeline must inspect and branch based on shape
- Different error modes (csv-parse vs json-parse) with different diagnostics
- They converge at the output: both produce named bindings in calc's type system

### Three lambda forms: comprehensions, arrow, underscore

The original spec excluded lambdas entirely ("too confusing for non-programmers"). Revised to include three complementary forms after recognizing that:
- List comprehensions already *were* anonymous functions in disguise (`[x^2 for x in 1..5]` binds `x` in an anonymous scope)
- `map` and `filter` without inline lambdas forced users to define and name throwaway one-line functions, adding friction to exploratory REPL workflows
- The three forms sit on a complexity spectrum that maps to user intent: underscore shorthand for trivial transforms (`_ * 2`), arrow lambdas for anything involving named parameters or complex bodies (`x -> (x - mean data) / stdev data`), comprehensions for combined transform+filter in one shot

Key design choices:
- **No keyword** (`fun`, `fn`, `lambda`): the keyword-less `(x -> expr)` reads as mathematical "x maps to expr" and avoids a programming-language feel. Parsing is unambiguous — inside `(`, the sequence `IDENT ->` commits to a lambda
- **Parentheses required**: lambdas must always be wrapped in `()`. This eliminates precedence ambiguity and makes lambdas visually distinct from other expressions
- **Inline-only restriction**: lambdas cannot be bound to names (`let f = (x -> ...)` is an error) or returned from functions. This prevents calc from evolving into a functional programming language. For reusable logic, use `let f x = ...`
- **`_` as lambda placeholder**: uses the Scala/Kotlin convention. Freed by renaming last-result from `_` to `ans` (see design decision above)
- **`_ * _` is single-param**: all `_` occurrences in an underscore lambda refer to the same parameter. `map (_ * _) [2,3]` squares each element, it doesn't create a two-param lambda. For multi-param, use arrow form
- **Filtered comprehensions** (`[x for x in list if pred]`): added because comprehensions already existed and `filter` with an inline predicate was the most common gap. The `if` clause is natural English and requires no new concepts
