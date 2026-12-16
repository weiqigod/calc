# calc — User Guide

A complete, example-driven tour of everything calc can do **in the current
build**. Every example below was run against the binary and shows its real
output after the `#=>` marker.

> **Scope.** This guide reflects what the shipping binary actually does today —
> not the full product vision. For the authoritative (and partly forward-looking)
> specification see [`calc-unified-spec.md`](../calc-unified-spec.md); for a quick
> start see [`README.md`](../README.md). Features described in the spec but **not
> yet built** are listed under [Not yet supported](#not-yet-supported).

## Contents

- [Running calc](#running-calc)
- [Numbers and literals](#numbers-and-literals)
- [Operators and precedence](#operators-and-precedence)
- [Booleans and comparisons](#booleans-and-comparisons)
- [Bindings: `let` and `ans`](#bindings-let-and-ans)
- [Conditionals](#conditionals)
- [Functions](#functions)
- [Lambdas](#lambdas)
- [Units](#units)
- [Vectors and matrices](#vectors-and-matrices)
- [Ranges and construction](#ranges-and-construction)
- [Higher-order functions and comprehensions](#higher-order-functions-and-comprehensions)
- [Statistics](#statistics)
- [Function reference](#function-reference)
- [Output formats](#output-formats)
- [Data import (CSV / TSV / JSON)](#data-import-csv--tsv--json)
- [Batch mode and pipelines](#batch-mode-and-pipelines)
- [The REPL](#the-repl)
- [Configuration](#configuration)
- [Errors and exit codes](#errors-and-exit-codes)
- [CLI flag reference](#cli-flag-reference)
- [Not yet supported](#not-yet-supported)

---

## Running calc

There are three ways to run calc; all share the same language.

**One-shot** — evaluate an expression and exit:

```bash
calc -e "2 + 3 * 4"      #=> 14
```

**Interactive REPL** — start with no arguments at a terminal, or force it with
`--repl`:

```console
$ calc
calc(rad, p=12)> let v = [3, 4]
calc(rad, p=12)> norm(v)
5.0
calc(rad, p=12)> :quit
```

**Batch / piped** — run a script file or piped stdin as one shared scope:

```bash
calc -f script.calc                 # run a .calc file
echo "sqrt(144)" | calc             #=> 12
printf "let x=5\nx^2\n" | calc       #=> 25
```

Separate statements with `;` or a newline. `#` starts a comment.

---

## Numbers and literals

calc's default engine uses **exact decimal arithmetic** (28–29 significant
digits), so there are no binary floating-point surprises:

```calc
0.1 + 0.2      #=> 0.3
```

Integers stay integers; division and other operations promote to a float when
the result isn't a whole number (floats render with a trailing `.0`):

```calc
2 + 3.0        #=> 5
5 / 2          #=> 2.5
7 / 1          #=> 7.0
```

### Literal forms

```calc
0xFF           #=> 255      # hexadecimal
0b1010         #=> 10       # binary
1.5e2          #=> 150      # scientific notation
1.23e-4        #=> 0.000123
2e3 * 2        #=> 4000
```

### Strings

String literals support equality comparison but no ordering or arithmetic:

```calc
"hello"        #=> hello
"a" == "a"     #=> true
"a" == "b"     #=> false
```

### Complex numbers

Complex literals use an `i` suffix. They print in `a+bi` form and participate in
arithmetic and many functions:

```calc
3+4i              #=> 3+4i
5i                #=> 0+5i
(3+4i) * (1+2i)   #=> -5+10i
abs (3+4i)        #=> 5
sqrt -1           #=> 0+1i
```

(Complex promotion can be disabled with `--complex off` or `--strict`; then
`sqrt -1` raises `Error[domain]`.)

### NaN

`NaN` (not-a-number) propagates through arithmetic and is never equal to itself:

```calc
NaN + 5        #=> NaN
NaN == NaN     #=> false
NaN != NaN     #=> true
NaN < 5        #=> false
```

---

## Operators and precedence

| Category | Operators |
|---|---|
| Power | `^` (right-associative) |
| Unary | `-` (binds looser than `^`) |
| Multiplicative | `*` `/` `%` |
| Additive | `+` `-` |
| Comparison | `<` `<=` `>` `>=` `==` `!=` |
| Logical | `&&` `\|\|` `!` (short-circuit) |

```calc
2 + 3 * 4      #=> 14
(2 + 3) * 4    #=> 20
2 ^ 3 ^ 2      #=> 512     # right-associative: 2^(3^2)
-2^2           #=> -4      # unary minus is looser than ^
(-2)^2         #=> 4
5 ^ -1         #=> 0.2
```

`%` is **floored** modulo (the result takes the sign of the divisor); the `rem`
function is the Euclidean remainder (always non-negative):

```calc
-7 % 3         #=> 2
7 % -3         #=> -2
rem -7 3       #=> 2
```

---

## Booleans and comparisons

```calc
3 < 5          #=> true
5 >= 6         #=> false
2 == 2         #=> true
5 == 5.0       #=> true
true && false  #=> false
true || false  #=> true
!(3 > 5)       #=> true
```

Logical operators short-circuit, and comparisons yield `true`/`false` you can
feed into an `if`.

---

## Bindings: `let` and `ans`

`let` introduces an immutable binding. A later `let` with the same name shadows
the earlier one. Binding statements produce no output (unless `--show-expr`):

```calc
let x = 5; x ^ 2             #=> 25
let a = 2; let b = a + 3; b  #=> 5
let x = 1; let x = x + 1; x  #=> 2
```

In text mode, `--show-expr` prints value bindings as `name = value` and labels
bare results with the original expression:

```console
$ calc --show-expr -e "let x = 5; x ^ 2"
x = 5
x ^ 2 = 25
```

`ans` always refers to the previous result:

```console
calc> 2 + 3
5
calc> ans * 2
10
```

---

## Conditionals

`if/then/else` is an **expression** — both branches are required and it returns a
value:

```calc
if true then 1 else 2                       #=> 1
if false then 10 else 20 * 2                #=> 40
if false then 1 else if true then 2 else 3  #=> 2
```

---

## Functions

Define a function with `let name params = body`. Function calls are
**space-separated** (F#-style), and every call must supply all declared
arguments — calc does not support currying or partial application. Parentheses
accept either one argument or a comma-separated argument list:

```calc
let f x y = x + y; f 2 3        #=> 5
let area r = pi * r^2; area 5   #=> 78.5398163397
sqrt 49                          #=> 7
sqrt(49)                         #=> 7
gcd 24 36                        #=> 12
gcd(24, 36)                      #=> 12
nCr 5 2                          #=> 10
atan2 1 1                        #=> 0.785398163397
round 3.14159 2                  #=> 3.14
```

Function application binds tighter than operators (`sqrt 49 * 2` is `(sqrt 49) * 2
= 14`).

Bodies may span multiple indented lines, with local `let` bindings and nested
function definitions scoped to the body:

```
let f x =
    let y = x * 2     # local binding, scoped to the body
    let g z = z + 1   # nested function, also scoped to the body
    g y
```

```calc
let f x = let y = x * 2; y + 1; f 5                      #=> 11
let outer x = let inner z = z * z; inner x + 1; outer 3  #=> 10
```

---

## Lambdas

Anonymous functions use arrow syntax. The underscore `_` is shorthand for a
single-parameter lambda. Lambdas are most useful with the higher-order functions:

```calc
map (x -> x * 2) [1, 2, 3]               #=> [2, 4, 6]
map (_ * 2) [1, 2, 3]                      #=> [2, 4, 6]
reduce (x y -> x + y) 0 [1, 2, 3, 4]      #=> 10
sortBy (_ * -1) [3, 1, 4]                  #=> [4, 3, 1]
```

---

## Units

Attach a unit to a number with a space. Operators combine dimensions, and
mismatched dimensions are an error rather than a silent bug.

```calc
5 m              #=> 5 m
9.8 m/s^2        #=> 9.8 m/s^2
10 m + 5 m       #=> 15 m
10 m * 5 s       #=> 50 m*s
10 m / 5 s       #=> 2.0 m/s
(5 m)^2          #=> 25 m^2
10 m / 2 m       #=> 5.0        # dimensions cancel → dimensionless
1 km + 500 m     #=> 1.5 km     # auto-converts to the left operand's unit
```

### Conversion with `=>`

```calc
10 ft => m       #=> 3.048 m
60 mph => km/h   #=> 96.56064 km/h
1 kWh => J       #=> 3600000.0 J
180 deg => rad   #=> 3.14159265359 rad
```

Converting incompatible dimensions is an error:

```console
$ calc -e "10 m => kg"
Error[unit-mismatch] at col 9: cannot convert length to mass
  10 m => kg
          ^^
  hint: convert only between units of the same dimension
```

### SI prefixes

SI prefixes (`k`, `m`, `µ`, `n`, …) resolve automatically when a prefixed name
isn't already in the catalog:

```calc
1 kN => N        #=> 1000.0 N
10 µs => s       #=> 0.00001 s
5 mL => L        #=> 0.005 L
```

### Temperature

Celsius and Fahrenheit are offset scales, so `=>` cannot convert them — use the
conversion functions. The `delta` units are temperature **differences** and *are*
`=>`-convertible:

```calc
toK(20 degC)          #=> 293.15 K
toCelsius(300 K)      #=> 26.85 degC
toFahrenheit(20 degC) #=> 68 degF
5 deltaC => deltaF    #=> 9.0 deltaF
20 degC + 5 deltaC    #=> 25 degC
25 degC - 20 degC     #=> 5 deltaC
```

### Custom units and `withUnit`

Define your own units at the top level. `withUnit` stamps a unit onto a
dimensionless value without converting its magnitude (compound units normalize to
their named derived unit, e.g. `kg*m/s^2` → `N`):

```calc
unit min2 = 60 s; 90 min2 => h            #=> 1.5 h
unit fortnight = 14 day; 3 fortnight => day  #=> 42.0 day
withUnit K 20.1                            #=> 20.1 K
withUnit kg*m/s^2 5                        #=> 5 N
```

### Complex numbers with units

```calc
(3+4i) Ohm                  #=> (3+4i) Ohm
(3+4i) Ohm * (2 A)         #=> (6+8i) V
abs((3+4i) Ohm)             #=> 5 Ohm
```

### Built-in unit catalog

~70 units across 14 categories. Run `:units` in the REPL (or `calc --help`) for
the live list.

| Category | Units |
|---|---|
| length | mm, cm, m, km, inch, ft, yard, mile |
| mass | mg, g, kg, tonne, oz, lb, ton |
| time | ms, s, min, h, day, week, month, year |
| temperature | K, degC, degF, deltaC, deltaF |
| volume | mL, L, gal, qt, pt, cup, fl_oz |
| speed | mph, knot |
| force | N, lbf, kgf |
| energy | J, kJ, cal, kcal, Wh, kWh |
| power | W, kW, MW, hp |
| pressure | Pa, kPa, bar, psi, atm |
| area | acre, hectare |
| data | B, KB, MB, GB, TB |
| electrical | A, V, Ohm, F, H |
| angle | rad, deg, grad |

---

## Vectors and matrices

Vectors are 1-D, 0-indexed. Matrices are 2-D literals with `;` separating rows.

```calc
[1, 2, 3]          #=> [1, 2, 3]
[1, 2, 3][0]       #=> 1
[]                 #=> []
[1, 2; 3, 4]       #=> [1, 2; 3, 4]
[1, 2; 3, 4][1, 0] #=> 3
```

### Arithmetic and broadcasting

`+` and `-` are elementwise; a scalar broadcasts across `+ - * /`:

```calc
[1, 2, 3] + [4, 5, 6]   #=> [5, 7, 9]
[1, 2, 3] * 2           #=> [2, 4, 6]
[1, 2, 3] + 5           #=> [6, 7, 8]
[1, 2, 3] / 2           #=> [0.5, 1.0, 1.5]
```

`*` on matrices is matrix multiplication; the `.`-prefixed operators (`.*` `./`
`.^` `.+` `.-`) are elementwise:

```calc
[1,2; 3,4] * [5,6; 7,8]     #=> [19, 22; 43, 50]
[1,2; 3,4] .* [5,6; 7,8]    #=> [5, 12; 21, 32]
[1,2,3] .^ 2                #=> [1, 4, 9]
```

### Linear algebra

```calc
det [1, 2; 3, 4]            #=> -2.0
transpose [1, 2; 3, 4]      #=> [1, 3; 2, 4]
inv [1, 2; 3, 4]            #=> [-2, 1; 1.5, -0.5]
dot [1, 2, 3] [4, 5, 6]     #=> 32
cross [1, 2, 3] [4, 5, 6]   #=> [-3, 6, -3]
norm [3, 4]                 #=> 5.0
solve [2, 1; 5, 3] [4, 7]   #=> [5, -6]
```

### Unit-aware collections

Vectors can carry units; a homogeneous-unit vector displays the unit once, and
mixed-but-compatible units normalize to the first element's unit:

```calc
[60, 85, 120] km/h    #=> [60, 85, 120] km/h
[5 m, 300 cm]         #=> [5, 3] m
mean [180 cm, 175 cm, 183 cm, 178 cm]  #=> 179 cm
sum [10 m/s, 20 m/s, 30 m/s]           #=> 60 m/s
sort [5 m, 300 cm, 1 km]               #=> [3, 5, 1000] m
```

---

## Ranges and construction

Inclusive integer ranges, optional step (`[start..step..stop]`):

```calc
[1..5]          #=> [1, 2, 3, 4, 5]
[0..2..10]      #=> [0, 2, 4, 6, 8, 10]
[10..-2..0]     #=> [10, 8, 6, 4, 2, 0]
[5..1]          #=> []
```

Construction helpers:

```calc
zeros 5         #=> [0, 0, 0, 0, 0]
ones 3          #=> [1, 1, 1]
identity 3      #=> [1, 0, 0; 0, 1, 0; 0, 0, 1]
linspace 0 1 5  #=> [0, 0.25, 0.5, 0.75, 1]
```

---

## Higher-order functions and comprehensions

`map`, `filter`, `reduce`, `zipWith`, and `sortBy` take a function as their first
argument:

```calc
map (x -> x * 2) [1, 2, 3]                  #=> [2, 4, 6]
filter (_ > 0) [-2, -1, 0, 1, 2]            #=> [1, 2]
reduce (x y -> x + y) 0 [1, 2, 3, 4]        #=> 10
zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]  #=> [5, 7, 9]
sortBy (_ * -1) [3, 1, 4]                    #=> [4, 3, 1]
```

List comprehensions support filtering and multiple clauses:

```calc
[x^2 for x in 1..5]                  #=> [1, 4, 9, 16, 25]
[x^2 for x in 1..10 if x % 2 == 0]   #=> [4, 16, 36, 64, 100]
[a + b for a in 1..3, for b in 1..a] #=> [2, 3, 4, 4, 5, 6]
```

---

## Statistics

Standard aggregates plus NaN-skipping variants and boolean aggregation. Note the
distinction between `length` (element count) and `count` (non-NaN count):

```calc
sum [1, 2, 3, 4, 5]    #=> 15
mean [1, 2, 3, 4, 5]   #=> 3.0
median [1, 2, 3, 4]    #=> 2.5
variance [1, 2, 3, 4, 5] #=> 2.5
stdev [1, 2, 3, 4, 5]  #=> 1.58113883008
length [1, NaN, 3]     #=> 3
count [1, NaN, 3]      #=> 2
sum [1, NaN, 3]        #=> NaN
nansum [1, NaN, 3]     #=> 4
nanmean [1, NaN, 3]    #=> 2.0
any [true, false]      #=> true
all [true, false]      #=> false
```

---

## Function reference

All built-ins, grouped. `:info NAME` in the REPL prints a function's signature and
description. (Signatures show argument *names*; calls are space-separated, e.g.
`atan2 1 1`.)

| Group | Functions |
|---|---|
| Elementary | `sqrt` `cbrt` `abs` `sign` `floor` `ceil` |
| Trigonometric | `sin` `cos` `tan` `asin` `acos` `atan` `atan2` `hypot` |
| Exp / log | `exp` `ln` `log` (base-10) `log10` |
| Rounding | `round` (optional 2nd arg = decimal places) |
| Interpolation | `clamp` `lerp` |
| Integer | `gcd` `lcm` `rem` |
| Combinatorics | `factorial` `nCr` `nPr` |
| Temperature | `toK` `toCelsius` `toFahrenheit` |
| Linear algebra | `transpose` `det` `inv` `norm` `dot` `cross` `solve` |
| Construction | `zeros` `ones` `identity` `linspace` |
| Collections | `shape` `length` `first` `last` `reverse` `take` `drop` `sort` `unique` `zip` `flatten` `contains` |
| Higher-order | `map` `filter` `reduce` `zipWith` `sortBy` |
| Statistics | `sum` `mean` `count` `min` `max` `median` `variance` `stdev` |
| NaN-skipping stats | `nansum` `nanmean` `nanmedian` `nanstdev` |
| Boolean aggregation | `any` `all` |

A few worth noting:

```calc
log 100        #=> 2     # log is base-10
ln(e)          #=> 1     # ln is natural log
hypot 3 4      #=> 5
clamp 15 0 10  #=> 10
lerp 0 100 0.25 #=> 25
take 3 [1, 2, 3, 4, 5]   #=> [1, 2, 3]
drop 2 [1, 2, 3, 4, 5]   #=> [3, 4, 5]
unique [1, 2, 2, 3]      #=> [1, 2, 3]
contains [1, 2, 3] 2     #=> true
```

---

## Output formats

### Text (default)

One result per line. `let` bindings are silent.

### Notation modes (`--notation`)

| Mode | `12345.6` |
|---|---|
| `auto` (default) | `12345.6` |
| `scientific` | `1.23456e4` |
| `engineering` (exponent in multiples of 3) | `12.3456e3` |

```bash
calc -e "12345.6" --notation scientific    #=> 1.23456e4
calc -e "12345.6" --notation engineering   #=> 12.3456e3
```

### Precision, base, angle

```bash
calc -e "pi" --precision 4     #=> 3.142
calc --base 16 -e "255"        #=> 0xff
calc --base 2 -e "10"          #=> 0b1010
calc --angle deg -e "sin 90"   #=> 1
calc --angle deg -e "tan 45"   #=> 1.0
```

### Float64 engine

`--float64` switches real arithmetic from exact base-10 `decimal` to IEEE-754
binary64. It is intended for large vector and matrix calculations where throughput
matters more than exact decimal representation. Units, errors, parsing, and other
language semantics are unchanged; non-finite results still raise `Error[overflow]`.

```console
$ calc -e "0.1 + 0.2"
0.3
$ calc --float64 -e "0.1 + 0.2"
0.30000000000000004
```

An explicit angle unit always overrides the angle mode, e.g. `sin(90 deg)` is `1`
even in radians mode.

### JSON (`--format json`)

calc emits a single envelope with a `results` array, the active `precision`/`angle`,
and an `errors` array:

```console
$ calc -e "let x = 42; x + 8" --format json
{"results":[{"expr":"x + 8","value":50}],"precision":12,"angle":"rad","errors":[]}
```

Type-specific value shapes:

```console
$ calc -e "3+4i" --format json
{"results":[{"expr":"3+4i","value":{"re":3,"im":4}}],"precision":12,"angle":"rad","errors":[]}

$ calc -e "[60, 85, 120] km/h" --format json
{"results":[{"expr":"[60, 85, 120] km/h","value":[60,85,120],"unit":"km/h"}],"precision":12,"angle":"rad","errors":[]}

$ calc -e "[1,2; 3,4]" --format json
{"results":[{"expr":"[1,2; 3,4]","value":[[1,2],[3,4]]}],"precision":12,"angle":"rad","errors":[]}
```

In JSON mode, `--show-expr` also emits non-function `let` bindings as `name` entries.
Function definitions remain silent. Numbers
beyond ~15 significant digits carry both a machine `value` and a lossless `repr`:

```console
$ calc -e "1.234567890123456789" --format json
{"results":[{"expr":"1.234567890123456789","repr":"1.234567890123456789","value":1.2345678901234567}],...}
```

### Output to a file (`-o`)

```bash
calc -e "2+2" -o result.txt    # writes "4" to result.txt; warnings/errors still go to stderr
```

---

## Data import (CSV / TSV / JSON)

Load external data with `-f FILE` (repeatable, shared scope), the `load "file"`
statement inside a script, or `:load` in the REPL — all three run the same
pipeline. File type is detected by extension (`.calc`, `.csv`, `.tsv`, `.json`).

### CSV / TSV

Each **numeric column** becomes a named vector binding; the header row supplies
the names (sanitized to valid identifiers). Empty cells become `NaN`; non-numeric
columns are skipped with a warning.

Given `sample/readings.csv` (`time_s,voltage_mv,current_ma`):

```bash
calc -f sample/readings.csv -e "voltage_mv"     #=> [4.98, 5.02, 5.01, 4.99, 5.03]
calc -f sample/readings.csv -e "mean voltage_mv" #=> 5.006
```

In the REPL, `:load` prints a summary:

```console
calc(rad, p=12)> :load sample/readings.csv
  loaded 3 columns: time_s (5 values), voltage_mv (5 values), current_ma (5 values)
calc(rad, p=12)> mean voltage_mv
5.006
```

Since calc can't know a column's physical unit, annotate after loading:

```
let voltage = withUnit mV voltage_mv => V
```

### JSON

A JSON **object** binds each key as a variable; a top-level **array** binds to the
file's name stem; nested arrays become vectors/matrices and `{re, im}` becomes a
complex number.

Given `testdata/config.json` (`{"gravity":9.81,"readings":[20.1,20.5,21.0,21.3],...}`):

```bash
calc -f testdata/config.json -e "gravity"       #=> 9.81
calc -f testdata/config.json -e "mean readings" #=> 20.725
```

Given `testdata/samples.json` (a bare array `[1.5,2.3,4.1,3.8,2.9]`):

```bash
calc -f testdata/samples.json -e "sum samples"  #=> 14.6
```

---

## Batch mode and pipelines

Run a whole script and chain a follow-up expression:

```bash
calc -f model.calc -e "result"      # files run first, then -e, in one scope
calc -f params.json -e "g * t^2"    # load bindings, then evaluate
```

A `.calc` file (e.g. `sample/linear-algebra.calc`) prints one result per
non-binding statement:

```console
$ calc -f sample/linear-algebra.calc
-2.0
[1, 3; 2, 4]
[-2, 1; 1.5, -0.5]
[5, -6]
32
[-3, 6, -3]
5.0
```

By default a batch **fails fast** on the first error. `--continue` evaluates every
statement, sending results to stdout and errors to stderr; in JSON mode the errors
appear in the `errors` array:

```console
$ printf "1+1\nsqrt(-1)\n3 m + 2 s\n" | calc --format json --continue
{"results":[{"expr":"1+1","value":2},{"expr":"sqrt(-1","value":{"re":0,"im":1}}],"precision":12,"angle":"rad","errors":[{"kind":"unit-mismatch","message":"cannot add length [L] and time [T]"}]}
```

Piped stdin is evaluated as one script in a shared scope when it isn't a terminal.

---

## The REPL

Start with `calc` (at a terminal) or `calc --repl`. The prompt shows the active
angle mode and precision, e.g. `calc(rad, p=12)>`. Multi-line input continues
until the expression is complete. Up/Down recall retained history (including the
current session); Left/Right, Home/End, and Tab provide line editing and completion.

| Command | Description |
|---|---|
| `:help` | Show REPL help |
| `:vars` | List bound variables and functions |
| `:type EXPR` | Show the type of an expression |
| `:info NAME` | Show a built-in's signature and description |
| `:units` | List unit categories and any user-defined units |
| `:clear` | Remove all bindings (and `ans`) |
| `:undo` | Revert the last binding/clear |
| `:load FILE` | Run a `.calc`/`.csv`/`.tsv`/`.json` file into the session |
| `:reload` | Re-run the last loaded file (clears its prior bindings) |
| `:watch FILE` / `:unwatch` | Auto-re-run a file on save / stop watching |
| `:reset` | Clear bindings and re-run the loaded/watched file |
| `:precision N` | Set significant digits |
| `:angle rad\|deg\|grad` | Set angle mode |
| `:base 2\|8\|10\|16` | Set integer display base |
| `:complex on\|off` | Toggle complex promotion |
| `:strict on\|off` | Toggle strict mode |
| `:quit` | Exit |

`:type` reports calc's value types — `integer`, `scalar` (non-integer real),
`complex`, `boolean`, `string`, `vector`, `matrix`:

```console
calc> :type 3+4i
  3+4i : complex
calc> :type [1,2,3]
  [1,2,3] : vector
```

---

## Configuration

On startup calc reads `$XDG_CONFIG_HOME/calc/config.toml` (falling back to
`~/.config/calc/config.toml`):

```toml
[display]
precision = 12          # significant digits (>= 1)
notation  = "auto"      # auto | scientific | engineering
angle     = "rad"       # rad | deg | grad

[behavior]
history_size = 1000     # retain the newest 1 .. 1000000 persisted entries
```

Precedence: **CLI flags override config, config overrides defaults.** A malformed
or unknown key prints a `Warning[config]` to stderr and is ignored — configuration
is never fatal.

The REPL also runs `~/.config/calc/init.calc` at startup if present, so your own
`let` bindings and functions are ready at the first prompt. (The startup script
runs only in the REPL — never for `-e`, `-f`, or piped batch input.)

---

## Errors and exit codes

Errors are structured: an `ErrorKind`, the source location, a caret pointing at
the offending span, and — where useful — a hint or "did you mean" suggestion.

```console
$ calc -e "sqartt 9"
Error[undefined] at col 1: unknown function 'sqartt'; did you mean 'sqrt'?
  sqartt 9
  ^^^^^^

$ calc -e "1 / 0"
Error[division-by-zero] at col 3: division by zero
  1 / 0
    ^
  hint: check that the divisor is non-zero

$ calc -e "2 +"
Error[parse] at col 4: unexpected end of input
  2 +
     ^
```

### Exit codes

| Code | Meaning |
|---|---|
| 0 | Success |
| 2 | Parse / usage error |
| 3 | Runtime error (unit mismatch, domain, division by zero, overflow, …) |
| 4 | I/O error (file not found, unsupported format, CSV/JSON parse) |
| 5 | Timeout (`--timeout` exceeded) |
| 130 | Interrupted (Ctrl-C / SIGINT) |

### Strict mode

`--strict` tightens domain and unit rules: no implicit complex promotion, and
`exp`/`log`/trig require dimensionless (or angle) arguments. Float underflow to
zero emits a `Warning[underflow]` (result still printed, exit 0).

```console
$ calc --strict -e "sin(2 m)"
Error[unit-mismatch] at col 1: strict mode requires a dimensionless or angle argument to sin
  sin(2 m)
  ^^^
  hint: pass a plain number or an angle (rad/deg/grad)
```

### Timeouts and performance warnings

`--timeout MS` aborts a long non-interactive evaluation with `Error[timeout]`
(exit 5). Advisory `Warning[performance]` notes go to stderr (exit unaffected) for
very large collections (>10,000 elements), large data files (>10 MB), and deep
call chains (>500 levels); `--log-level error` suppresses them.

Call chains are capped at 1,000 active calls. Expression delimiters may nest up to
512 levels; deeper syntax returns `Error[parse]` instead of risking a host-stack crash.

```console
$ calc -e "sum(zeros(20000))"
0
Warning[performance] vector has 20000 elements (over 10000); operations may be slow
```

---

## CLI flag reference

| Flag | Purpose |
|---|---|
| `-e <expr>` | Evaluate an expression |
| `-f FILE` | Load a `.calc`/`.csv`/`.tsv`/`.json` file (repeatable; shared scope) |
| `-o FILE` | Write results to FILE instead of stdout |
| `--repl` | Start the interactive REPL |
| `--lsp` | Start the LSP 3.17 language server over stdin/stdout |
| `--format text\|json\|csv\|html\|markdown` | Output format (default `text`; `md` aliases `markdown`) |
| `--open` | Open rendered HTML notebook in the default browser (requires `--format html`; `CALC_NO_OPEN=1` skips launch) |
| `--notation auto\|scientific\|engineering` | Number notation (default `auto`) |
| `--precision N` | Significant digits (default 12) |
| `--float64` | Use IEEE-754 binary64 arithmetic instead of exact decimal |
| `--angle rad\|deg\|grad` | Trig angle mode (default `rad`) |
| `--base 2\|8\|10\|16` | Integer display base (default 10) |
| `--units on\|off` | Enable dimensional units (default `on`); `off` treats unit syntax as dimensionless |
| `--complex on\|off` | Complex-number support (default `on`) |
| `--strict` | Stricter domain/unit rules + underflow warnings |
| `--continue` | Continue past errors in a batch |
| `--timeout MS` | Abort evaluation after MS milliseconds |
| `--log-level debug\|info\|warn\|error` | Diagnostic verbosity (default `info`) |
| `--lang-version X.Y` | Pin the language version (supported: 1.0) |
| `--show-expr` | Label text results and emit value `let` bindings (text and JSON) |
| `--help`, `-h` | Full help (includes the live unit catalog) |

---

## v2.0 Scientific & Notebook Extensions

Beyond the core v1 tour above, the current build also includes:

- **Expressive language:** left-associative pipelines (`|>`), immutable records (`{ q: Q, r: R }`, `r.q`, `keys r`), and first-class closures.
- **CODATA 2022 constants:** `phys.c`, `phys.g0`, `phys.h`, `phys.hbar`, `phys.kB`, `phys.NA`, `phys.R`, `phys.G`, `phys.qe`, `phys.me`, `phys.mp`, `phys.eps0`, `phys.mu0`, `phys.sigma`.
- **Calculus, roots & ODEs:** `deriv`, `deriv2`, `grad`, `integrate`, `trapz`, `root`, `minimize`, `fsolve`, `rk4`, `rk4Trace`, `ode` (all unit-aware).
- **Advanced linear algebra, polynomials & FFT:** `qr`, `chol`, `lstsq`, `eig`/`eigvals`, `svd`, `pinv`, `rank`, `cond`, complex matrix `solve`/`det`/`inv`/`conjTranspose`, `polyfit`/`polyval`/`polyroots`, `fft`/`ifft`/`fftfreq`/`hann`/`hamming`.
- **Forward-mode autodiff & `±` uncertainty:** `autodiff`, `adGrad`, `adJacobian`, `(10 +- 0.1) m`, `nominal`, `uncertainty`, `relErr`.
- **Monte Carlo, plots & notebooks:** `randSeed`/`rand`/`randUniform`/`randNorm`, `plot`/`plotXY`/`plotMulti`/`semilogx`/`loglog`/`hist`/`bode`/`saveSvg`, plus `--format csv`, `--format html` (`--open`), and `--format markdown`.

See [`docs/AGENT_GUIDE.md`](AGENT_GUIDE.md) for the complete compact reference and [`sample/showcase/`](../sample/showcase/) for runnable scripts covering every capability.

---

## Not yet supported

These appear in [`calc-unified-spec.md`](../calc-unified-spec.md) as part of the
product vision but are **not in the current build**:

- **Recursive functions / `let rec`** — a function name is not in scope inside its
  own body, so self-recursion raises `Error[undefined]`. Use `reduce`,
  comprehensions, or ranges instead.
- **Chained comparisons** — `1 < 2 < 3` is not supported (the inner comparison
  yields a boolean, which has no ordering). Combine with `&&`: `1 < 2 && 2 < 3`.
- **Implicit multiplication** (`2x` for `2*x`) and configurable default unit
  systems — listed as future options in the spec.

See the spec's *Future Enhancements* section for the full forward-looking list.
