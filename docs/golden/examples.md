# Golden Examples

Curated, hand-verified input→output examples that lock calc's behaviour to the
specification. `scripts/gen-golden.py` extracts these into the golden-test
corpus; `Calc.Golden.Tests` runs them against the real evaluator.

## Convention

Golden assertions live only in code fences tagged `calc` (a deliberate opt-in —
plain fences and prose are never scanned). Inside such a fence, an assertion is
**one line**: the input, the `#=>` marker, then the expected output.

For example, a `calc`-tagged fence containing `2 + 2   #=> 4` becomes one golden
test. A plain `#` is just a comment (the spec uses `123  # integer` for
descriptions), so it's never mistaken for an assertion. One input, one expected
output, single line.

As `calc-unified-spec.md` adopts `` ```calc `` fences with `#=>` on its examples,
those flow into the corpus automatically — this file is the curated seed.

> **Invisible until built.** Only examples the current build can evaluate live in
> a `` ```calc `` fence. Examples for not-yet-implemented capabilities sit in a
> plain (unscanned) fence below until the slice that lands them moves them up.

## Arithmetic and precedence (spec §5) — P1-001

```calc
2 + 2          #=> 4
2 * 3 + 1      #=> 7
(1 + 2) * 3    #=> 9
10 - 4 - 3     #=> 3
2 + 3 * 4      #=> 14
(2 + 3) * 4    #=> 20
10 - 2 - 3     #=> 5
5 / 2          #=> 2.5
7 / 1          #=> 7.0
20 / 5 / 2     #=> 2.0
100000000000 / 1 #=> 100000000000.0
```

## Power, modulo, unary minus (spec §5) — P1-002

```calc
2 ^ 10         #=> 1024
2 ^ 3 ^ 2      #=> 512
-2^2           #=> -4
(-2)^2         #=> 4
5 ^ -1         #=> 0.2
7 % 3          #=> 1
-7 % 3         #=> 2
7 % -3         #=> -2
-7 % -3        #=> -1
2 * 3 % 4      #=> 2
```

## Statement separators and comments (spec §5) — P1-003

```calc
2+2;           #=> 4
5 # comment    #=> 5
```

## let bindings (spec §6) — P1-004

```calc
let x = 5; x ^ 2              #=> 25
let x = 1; let x = 100; x     #=> 100
let a = 2; let b = a + 3; b   #=> 5
let x = 1; let x = x + 1; x   #=> 2
let m = 3; m                   #=> 3
```

## Boolean literals and if/then/else (spec §9) — P1-006

```calc
true                                        #=> true
false                                       #=> false
if true then 1 else 2                       #=> 1
if false then 10 else 20                    #=> 20
if false then 1 else if true then 2 else 3  #=> 2
if true then 10 else 20 * 2                 #=> 10
if false then 10 else 20 * 2               #=> 40
```

## Constants and core math builtins (spec §4, §8) — P1-009

```calc
pi             #=> 3.14159265359
tau            #=> 6.28318530718
e              #=> 2.71828182846
phi            #=> 1.61803398875
sqrt 49        #=> 7
sqrt(49)       #=> 7
cbrt 27        #=> 3
abs -42        #=> 42
floor 3.7      #=> 3
floor -2.3     #=> -3
ceil 3.2       #=> 4
ceil -2.7      #=> -2
sign -5        #=> -1
sign 0         #=> 0
sqrt 49 * 2    #=> 14
```

## Comparison and equality operators (spec §5, §1467) — P1-007

```calc
3 < 5          #=> true
5 <= 5         #=> true
5 > 3          #=> true
5 >= 6         #=> false
2 == 2         #=> true
2 != 3         #=> true
2 + 2 == 5     #=> false
5 == 5.0       #=> true
2 < 3 == true  #=> true
if 3 < 5 then 1 else 0 #=> 1
```

## User-defined functions (spec §8, §12) — P1-018

```calc
let f x y = x + y; f 2 3                                              #=> 5
let g x = x^2; g(4)                                                   #=> 16
let f x y = x + y; f(2, 3)                                           #=> 5
let g x = x^2; g 4                                                    #=> 16
let area r = pi * r^2; area 5                                         #=> 78.5398163397
let quadratic a b c x = a*x^2 + b*x + c; quadratic 1 -2 1 3          #=> 4
let myabs x = if x < 0 then -x else x; myabs (-7)                     #=> 7
let f x = let y = x * 2; y + 1; f 5                                   #=> 11
let f x y = x + y; let a = 2; let b = 3; f a b                        #=> 5
```

## Multi-line bodies with nested functions (spec §8) — P1-020

Single-line equivalents (via `;`) of the multi-line body behaviors; lock the
nested-function scoping rule in the unfakeable corpus.

```calc
let f x = let g y = y + 1; g x; f 4                                   #=> 5
let outer x = let inner z = z * z; inner x + 1; outer 3               #=> 10
```

## Logical operators && || ! with short-circuit (spec §5) — P1-008

```calc
true && false          #=> false
true || false          #=> true
!true                  #=> false
!false                 #=> true
1 < 2 && 2 < 3         #=> true
!(3 > 5)               #=> true
false && true          #=> false
true || false && false  #=> true
```

## Multi-argument math builtins (spec §5, §8) — P1-011

```calc
hypot 3 4        #=> 5
atan2 1 1        #=> 0.785398163397
atan2 0 1        #=> 0
clamp 15 0 10    #=> 10
clamp -3 0 10    #=> 0
clamp 5 0 10     #=> 5
lerp 0 100 0.25  #=> 25
gcd 12 8         #=> 4
lcm 4 6          #=> 12
rem 7 3          #=> 1
rem -7 3         #=> 2
rem 7 -3         #=> 1
rem -7 -3        #=> 2
```

## Explicit angle units override the angle mode (spec §12)

An angle unit on a trig argument is converted from THAT unit, regardless of the
session angle mode. In the default radians mode, `sin(90 deg)` therefore computes
`sin(pi/2) = 1` — not `sin(90 rad) ≈ 0.894`.

```calc
sin(1 rad)       #=> 0.841470984808
sin(30 deg)      #=> 0.5
sin(90 deg)      #=> 1
cos(180 deg)     #=> -1
tan(45 deg)      #=> 1.0
sin(100 grad)    #=> 1
```

## Scientific notation + hex/binary literals — P1-013

```calc
0xFF           #=> 255
0xff           #=> 255
0b1010         #=> 10
1.23e-4        #=> 0.000123
1.5e2          #=> 150
2e3            #=> 2000
0xFF + 1       #=> 256
2e3 * 2        #=> 4000
```

## Complex numbers (spec §12) — P1-014

```calc
3+4i             #=> 3+4i
5i               #=> 0+5i
3-4i             #=> 3-4i
1.5e2+3i         #=> 150+3i
1+3e2i           #=> 1+300i
(3+4i) + (1+2i)  #=> 4+6i
(3+4i) * (1+2i)  #=> -5+10i
abs (3+4i)       #=> 5
sqrt -1          #=> 0+1i
(-1) ^ 0.5       #=> 0+1i
```

## Numeric edge cases (spec §10, §12) — P1-016

```calc
9223372036854775807 + 1  #=> 9.22337e18
0 ^ 0                    #=> 1
5 / 2                    #=> 2.5
7 / 1                    #=> 7.0
2 + 3.0                  #=> 5
```

## Combinatorics (spec §8) — P1-012

```calc
factorial 5   #=> 120
factorial 0   #=> 1
nCr 10 3      #=> 120
nCr(10, 3)    #=> 120
nPr 10 3      #=> 720
nCr 3 5       #=> 0
nPr 3 5       #=> 0
```

## NaN semantics (spec §"Special Values") — P1-015

```calc
NaN                              #=> NaN
NaN + 5                          #=> NaN
NaN * 0                          #=> NaN
5 - NaN                          #=> NaN
NaN == NaN                       #=> false
NaN != NaN                       #=> true
NaN < 5                          #=> false
NaN > 5                          #=> false
let missing = NaN; missing + 5   #=> NaN
NaN m + 5 m                      #=> NaN m
NaN * 5 m                        #=> NaN m
NaN + 5 m                        #=> NaN m
5 m + NaN                        #=> NaN m
```

## String literals (spec §12) — P1-017

```calc
"hello"            #=> hello
"Grade: A"         #=> Grade: A
"a" == "a"         #=> true
"a" != "b"         #=> true
"a" == "b"         #=> false
```

## Unit attachment (spec §6) — P2-001

```calc
5 m            #=> 5 m
9.8 m/s^2      #=> 9.8 m/s^2
30 km/h        #=> 30 km/h
```

## Unit arithmetic (spec §6) — P2-002

```calc
10 m + 5 m     #=> 15 m
10 m - 3 m     #=> 7 m
10 m * 5 s     #=> 50 m*s
10 m / 5 s     #=> 2.0 m/s
(5 m)^2        #=> 25 m^2
10 m / 2 m     #=> 5.0
5 m * 3        #=> 15 m
1 km + 500 m   #=> 1.5 km
```

## Variables with units and application-vs-unit precedence (spec §6) — P2-003

```calc
let height = 1.8 m; height                                              #=> 1.8 m
let height = 1.8 m; let weight = 70 kg; weight / height^2              #=> 21.6049382716 kg/m^2
let f x = x * 2; f 5 m                                                  #=> 10 m
let f x = x * 2; f (5 m)                                                #=> 10 m
sqrt 4 m                                                                 #=> 2 m
```

## Unit conversion (spec §6) — P2-004

```calc
10 ft => m     #=> 3.048 m
1.8 m => ft    #=> 5.90551181102 ft
1 km => m      #=> 1000.0 m
```

## Mixed-unit arithmetic & comparisons (spec §6, §12) — P2-005

Exact evaluator output is locked here; the spec's `#` comments show rounded
illustrations (`36.8110 ft`, `441.732 inch`) but the decimal engine produces
the values below.

```calc
10 m + 4 ft                  #=> 11.2192 m
4 ft + 10 m                  #=> 36.8083989501 ft
(4 ft + 10 m) => inch        #=> 441.700787402 inch
25 m - 4 ft                  #=> 23.7808 m
30 cm < 0.5 m                #=> true
```

## Built-in unit catalog & derived-unit naming (spec §6) — P2-006

The spec's `#` comments round for readability (e.g. `96.5606 km/h`,
`6.89476 bar`); the decimal engine renders 12 significant digits and
division promotes to float. The exact engine output is locked below.

```calc
60 mph => km/h               #=> 96.56064 km/h
1 kWh => J                   #=> 3600000.0 J
1 gal => L                   #=> 3.785411784 L
1 acre => hectare             #=> 0.40468564224 hectare
1 MB => KB                   #=> 1024.0 KB
180 deg => rad                #=> 3.14159265359 rad
100 psi => bar                #=> 6.89475729317 bar
1 kg * 1 m / 1 s^2           #=> 1.0 N
```

## Temperature conversions (spec §6) — P2-008

```calc
toK(20 degC)          #=> 293.15 K
toK(68 degF)          #=> 293.15 K
toCelsius(300 K)      #=> 26.85 degC
toCelsius(68 degF)    #=> 20 degC
toFahrenheit(300 K)   #=> 80.33 degF
toFahrenheit(20 degC) #=> 68 degF
```

## Temperature differences and arithmetic (spec §6) — P2-009

The spec's `#` comments round for readability; `=>` results render with IsFloat
formatting (trailing `.0` for whole numbers), matching the conversion contract.

```calc
5 deltaC => deltaF    #=> 9.0 deltaF
10 deltaF => deltaC   #=> 5.55555555556 deltaC
1 deltaC => K         #=> 1.0 K
20 degC + 5 deltaC    #=> 25 degC
25 degC - 20 degC     #=> 5 deltaC
5 deltaC * 2          #=> 10 deltaC
```

## Custom unit definitions (P2-010)

Users can define their own units with `unit NAME = [coefficient] <unit-expr>` at the
top level. Defined units resolve in arithmetic and `=>` conversions. The `=>` conversion
of a user compound unit (`myforce`) to a derived SI unit (`N`) produces a float suffix
formatting (trailing `.0` for whole numbers), matching the conversion contract.

```calc
unit min2 = 60 s; 90 min2 => h            #=> 1.5 h
unit myforce = kg*m/s^2; 10 myforce => N  #=> 10.0 N
unit L2 = 0.001 m^3; 5 L2 => m^3          #=> 0.005 m^3
unit inch2 = 2.54 cm; 10 inch2 => cm      #=> 25.4 cm
unit rpm = (2*pi/60) rad/s; 60 rpm => rad/s  #=> 6.28318530718 rad/s
```

## SI prefix auto-application (spec §6) — P2-007

SI prefixes (k, m, µ, n, da, …) are resolved automatically when a prefixed name is
not in the catalog directly. Exact catalog entries (min, km, mL, kg) always win over
prefix-splitting so no collision occurs. Whole-number conversion results carry `.0`
per the float-display contract (P2-004).

```calc
1 kN => N        #=> 1000.0 N
10 µs => s       #=> 0.00001 s
1 nOhm => Ohm    #=> 0.000000001 Ohm
5 mL => L        #=> 0.005 L
1 min => s       #=> 60.0 s
```

## withUnit — attach a unit to a dimensionless value (spec §6) — P2-011

`withUnit <unit> <value>` stamps a unit onto a dimensionless number without
converting the magnitude. Compound units normalize to their named derived unit.

```calc
withUnit K 20.1        #=> 20.1 K
withUnit kg*m/s^2 5    #=> 5 N
withUnit m 5           #=> 5 m
```

## Complex numbers with units (spec §6) — P2-012

A `ComplexValue` can carry a `UnitDimension`. The unit renders parenthesized,
arithmetic combines the complex and unit channels simultaneously, and `abs`
preserves the unit.

```calc
(3+4i) Ohm                  #=> (3+4i) Ohm
(3+4i) Ohm + (1+2i) Ohm    #=> (4+6i) Ohm
(3+4i) Ohm * (2 A)         #=> (6+8i) V
abs((3+4i) Ohm)             #=> 5 Ohm
```

## Compound-unit display normalizes to a base unit (spec Quick Start, §9) — P2-013

`CombineMultiplicative` now checks the leftover dimension against the built-in SI
base units (m, kg, s, A, K, rad, B) before falling back to the raw compound
spelling — e.g. a `Length^1` leftover at base scale renders `"m"` instead of
`"m/s^2*s^2"`. Named derived units (N, J, W, …) and genuinely-compound leftovers
(two or more nonzero exponents, or a non-base scale like km) are unaffected.

```calc
let g = 9.80665 m/s^2; let h t = 0.5*g*t^2; h (2 s)   #=> 19.6133 m
let g = 9.80665 m/s^2; (g * 2.5 s) => km/h            #=> 88.25985 km/h
5 N * 2 m                                              #=> 10 J
6 m^2 / 2 m                                            #=> 3.0 m
```

## Vectors (spec §7) — P3-001

1-D vector literals, 0-based indexing, and the empty vector.

```calc
[1, 2, 3]       #=> [1, 2, 3]
[1, 2, 3][0]    #=> 1
[1, 2, 3][2]    #=> 3
[]              #=> []
[1.5, 2, 3]     #=> [1.5, 2, 3]
[1, 2, 3][1+1]  #=> 3
```

## Vector arithmetic: elementwise + broadcast (spec §7) — P3-002

Elementwise + and -, scalar broadcasting for + - * /, float-promoting division.

```calc
[1, 2, 3] + [4, 5, 6]   #=> [5, 7, 9]
[1, 2, 3] - [1, 1, 1]   #=> [0, 1, 2]
[1, 2, 3] * 2           #=> [2, 4, 6]
2 * [1, 2, 3]           #=> [2, 4, 6]
[1, 2, 3] + 5           #=> [6, 7, 8]
[1, 2, 3] / 2           #=> [0.5, 1.0, 1.5]
```

## Matrices (spec §7) — P3-005

2-D literals (';' separates rows), 2-D indexing, transpose, shape, and length.

```calc
[1, 2; 3, 4]            #=> [1, 2; 3, 4]
[1, 2; 3, 4][0, 1]      #=> 2
[1, 2; 3, 4][1, 0]      #=> 3
transpose [1, 2; 3, 4]  #=> [1, 3; 2, 4]
shape [1, 2; 3, 4]      #=> [2, 2]
shape [1, 2, 3]         #=> [3]
length [1, 2; 3, 4]     #=> 4
```

## Linear algebra (spec §7) — P3-006

Determinant, inverse, dot product, Euclidean norm, cross product, and system solve.

```calc
det [1, 2; 3, 4]            #=> -2.0
inv [1, 2; 3, 4]            #=> [-2, 1; 1.5, -0.5]
dot [1, 2, 3] [4, 5, 6]     #=> 32
norm [3, 4]                 #=> 5.0
cross [1, 2, 3] [4, 5, 6]   #=> [-3, 6, -3]
solve [2, 1; 5, 3] [4, 7]   #=> [5, -6]
let v1 = [1,0,0]; let v2 = [0,1,0]; dot v1 v2     #=> 0
let v1 = [1,0,0]; let v2 = [0,1,0]; cross v1 v2   #=> [0, 0, 1]
let A = [1,2;3,4]; det A                          #=> -2.0
let A = [1,2;3,4]; transpose A                    #=> [1, 3; 2, 4]
```

## Matrix multiply and elementwise operators (spec §7, §16) — P3-007

Matrix–matrix multiply, elementwise operators on matrices and vectors, scalar broadcast.

```calc
[1,2; 3,4] * [5,6; 7,8]        #=> [19, 22; 43, 50]
[1,2; 3,4] * [5,6,7; 8,9,10]   #=> [21, 24, 27; 47, 54, 61]
[1,2; 3,4] .* [5,6; 7,8]       #=> [5, 12; 21, 32]
[1,2,3] .^ 2                   #=> [1, 4, 9]
[1,2; 3,4] .+ [10,20; 30,40]   #=> [11, 22; 33, 44]
[1,2,3] .* [4,5,6]             #=> [4, 10, 18]
```

## Higher-order: map and filter (spec §7) — P3-010

Lambda (arrow), underscore shorthand, named function, empty result, matrix element-wise.

```calc
map (x -> x * 2) [1, 2, 3]                   #=> [2, 4, 6]
map (_ * 2) [1, 2, 3]                         #=> [2, 4, 6]
let double x = x * 2; map double [1, 2, 3]   #=> [2, 4, 6]
filter (_ > 0) [-2, -1, 0, 1, 2]             #=> [1, 2]
filter (_ > 100) [1, 2, 3]                   #=> []
map (_ * 2) [1, 2; 3, 4]                     #=> [2, 4; 6, 8]
let addTax price = price*1.08; let prices = [10,20,30]; map addTax prices   #=> [10.8, 21.6, 32.4]
```

## Ranges and step ranges (spec §7) — P3-003

Inclusive integer ranges, step ranges, the bare infix form, empty ranges, descending step.

```calc
[1..5]          #=> [1, 2, 3, 4, 5]
[0..2..10]      #=> [0, 2, 4, 6, 8, 10]
1..5            #=> [1, 2, 3, 4, 5]
[5..1]          #=> []
[1..2..10]      #=> [1, 3, 5, 7, 9]
[10..-2..0]     #=> [10, 8, 6, 4, 2, 0]
[3..3]          #=> [3]
```

## List comprehensions (spec §7, §11) — P3-009

Single-clause, filtered, and multi-clause comprehensions. The scoping example
(`let x = 10; [x^2 for x in 1..3]; x`) produces two output lines so it is covered
by a hand-written golden test in `ComprehensionGoldenTests.cs` instead.

```calc
[x^2 for x in 1..5]                  #=> [1, 4, 9, 16, 25]
[x^2 for x in 1..10 if x % 2 == 0]   #=> [4, 16, 36, 64, 100]
[a + b for a in 1..3, for b in 1..a] #=> [2, 3, 4, 4, 5, 6]
[x for x in 1..5 if x > 100]         #=> []
```

## Higher-order: reduce, zipWith, sortBy (spec §7, §16) — P3-011

Left fold, element-wise combine, and stable key-sort.

```calc
reduce (x y -> x + y) 0 [1, 2, 3, 4]          #=> 10
reduce (x y -> x * y) 1 [1, 2, 3, 4]          #=> 24
reduce (acc x -> acc + x^2) 0 [1, 2, 3]       #=> 14
reduce (x y -> x + y) 0 []                    #=> 0
zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]    #=> [5, 7, 9]
sortBy (_ * -1) [3, 1, 4]                      #=> [4, 3, 1]
```

## Statistics (spec §7) — P3-014

sum, mean, count, min, max with NaN propagation and the count-vs-length contrast.
`mean []` is an error (no stdout) and is covered by unit + integration tests instead.

```calc
sum [1, 2, 3, 4, 5]        #=> 15
sum []                     #=> 0
mean [1, 2, 3, 4, 5]       #=> 3.0
count [1, 2, 3, 4, 5]      #=> 5
length [1, NaN, 3]         #=> 3
count [1, NaN, 3]          #=> 2
min [3, 1, 4, 1, 5]        #=> 1
max [3, 1, 4, 1, 5]        #=> 5
min 3 7                    #=> 3
max 3 7                    #=> 7
sum [1, NaN, 3]            #=> NaN
mean [1, NaN, 3]           #=> NaN
```

## Statistics — median, variance, stdev (spec §7) — P3-015

median picks the sorted-copy middle (mean of two middles for even counts);
variance/stdev are the sample statistic (divisor n-1). stdev's `#=>` is the
actual 12-significant-digit float render, not the spec's rounded `1.58`.

```calc
median [1, 2, 3, 4, 5]     #=> 3
median [1, 2, 3, 4]        #=> 2.5
median [3, 1, 2]           #=> 2
variance [1, 2, 3, 4, 5]   #=> 2.5
stdev [1, 2, 3, 4, 5]      #=> 1.58113883008
median [1, NaN, 3]         #=> NaN
variance [1, NaN, 3]       #=> NaN
stdev [1, NaN, 3]          #=> NaN
```

## NaN-skipping statistics and boolean aggregation (spec §7) — P3-016

nan* variants filter NaN then delegate; the `#=>` values are the ACTUAL render
(2.0, 1.41421356237), not the spec's rounded `2`/`1.41`. nansum on all-NaN is 0
(additive identity); nanmean/nanmedian/nanstdev on all-NaN are empty-collection
errors (no stdout) so they live in unit/integration tests. any/all aggregate
booleans; empty identities (any [] / all []) are unit-tested.

```calc
nansum [1, NaN, 3]         #=> 4
nansum [NaN, NaN]          #=> 0
nanmean [1, NaN, 3]        #=> 2.0
nanmedian [1, NaN, 3]      #=> 2.0
nanstdev [1, NaN, 3]       #=> 1.41421356237
any [true, false, true]    #=> true
any [false, false]         #=> false
all [true, true, true]     #=> true
all [true, false, true]    #=> false
```

## Construction functions (spec §7) — P3-004

zeros/ones build filled integer vectors, identity builds the n×n identity matrix,
and linspace produces n evenly-spaced points (endpoints re-tighten to integers).

```calc
zeros 5         #=> [0, 0, 0, 0, 0]
ones 3          #=> [1, 1, 1]
identity 3      #=> [1, 0, 0; 0, 1, 0; 0, 0, 1]
linspace 0 1 5  #=> [0, 0.25, 0.5, 0.75, 1]
zeros 0         #=> []
linspace 0 1 1  #=> [0]
```

## Collection ops (spec §7) — P3-012

length/first/last/reverse and the clamping take/drop. Error cases (first/last on [],
a negative count) produce no stdout and are covered by unit + integration tests instead.

```calc
length [1, 2, 3]               #=> 3
length []                      #=> 0
first [1, 2, 3]                #=> 1
last [1, 2, 3]                 #=> 3
reverse [1, 2, 3]              #=> [3, 2, 1]
take 3 [1, 2, 3, 4, 5]         #=> [1, 2, 3]
take 10 [1, 2, 3]              #=> [1, 2, 3]
drop 2 [1, 2, 3, 4, 5]         #=> [3, 4, 5]
drop 10 [1, 2, 3]              #=> []
```

## Collection ops: sort, unique, zip, flatten, contains (spec §7) — P3-013

Dimensionless sort, first-occurrence unique, the N×2 zip matrix, row-major flatten,
and membership. Error cases (zip unequal lengths) produce no stdout and are covered
by unit + integration tests instead.

```calc
sort [3, 1, 4, 1, 5]              #=> [1, 1, 3, 4, 5]
sort []                            #=> []
unique [1, 2, 2, 3, 3, 3]         #=> [1, 2, 3]
unique []                          #=> []
zip [1, 2, 3] [4, 5, 6]           #=> [1, 4; 2, 5; 3, 6]
flatten [[1, 4], [2, 5], [3, 6]]  #=> [1, 4, 2, 5, 3, 6]
contains [1, 2, 3] 2              #=> true
contains [1, 2, 3] 9              #=> false
```

## Vector display with shared and normalised units (spec §"Vector Display") — P3-017

```calc
[60, 85, 120] km/h    #=> [60, 85, 120] km/h
[5 m, 300 cm]         #=> [5, 3] m
[5 m, 10 m]           #=> [5, 10] m
[10 m/s, 20 m/s][1]   #=> 20 m/s
[1, 2, 3]             #=> [1, 2, 3]
```

## Unit-bearing map results use shared units (P3-024)

```calc
let readings_k = [280, 295] K; map (x -> toCelsius x) readings_k  #=> [6.85, 21.85] degC
let lengths = [1, 2]; map (x -> if x == 1 then 1 m else 100 cm) lengths  #=> [1, 1] m
```

## Unit-aware statistics and elementwise vector ops (spec §7) — P3-018

```calc
mean [180 cm, 175 cm, 183 cm, 178 cm]  #=> 179 cm
sum [10 m/s, 20 m/s, 30 m/s]           #=> 60 m/s
mean [5 m, 300 cm]                     #=> 4 m
[10 m/s, 20 m/s] + [5 m/s, 5 m/s]     #=> [15, 25] m/s
[10 m, 20 m] * 2                       #=> [20, 40] m
```

## Unit-aware sort, filter, and comprehensions (spec §7, §16) — P3-019

Unit-bearing vectors normalise at construction; sort orders bare magnitudes and preserves
the shared unit. filter, sortBy, and comprehensions re-attach the shared unit to each element
before predicate/key evaluation (spec §8a), then carry the unit through to the result.

```calc
sort [5 m, 300 cm, 1 km]                                                                               #=> [3, 5, 1000] m
sort [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]                                                 #=> [60, 85, 120, 150, 200] km/h
let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; filter (_ < 130 km/h) speeds          #=> [120, 85, 60] km/h
let r = [280 K, 350 K, 300 K]; [x for x in r if x > 320 K]                                            #=> [350] K
let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; sortBy (x -> abs (x - 100 km/h)) speeds  #=> [85, 120, 60, 150, 200] km/h
```

## Unit-bearing dotted elementwise operators (spec §6, §7) — P3-022

```calc
[1 m, 2 m] .+ [3 m, 4 m]      #=> [4, 6] m
[5 m, 8 m] .- [3 m, 4 m]      #=> [2, 4] m
[1 kg, 2 kg] .* [3, 4]        #=> [3, 8] kg
[6 m, 8 m] ./ [2 s, 2 s]      #=> [3.0, 4.0] m/s
[NaN m, 5 m] .+ [1 m, 2 m]    #=> [NaN, 7] m
```

## Unit-aware median, variance, and stdev (spec §7) — P3-023

median/stdev carry the input unit; variance carries the SQUARED unit
(variance of length data is dimensionally length²).

```calc
median [180 cm, 175 cm, 183 cm]     #=> 180 cm
stdev [180 cm, 175 cm, 183 cm]      #=> 4.04145188433 cm
variance [180 cm, 175 cm, 183 cm]   #=> 16.3333333333 cm^2
median [1, 2, 3, 4, 5]              #=> 3
```

## Amount-of-substance unit and ideal-gas constant (spec §16) — P2-016

```calc
1 mol                         #=> 1 mol
8.314 J/(mol*K)               #=> 8.314 J/(mol*K)
let R = 8.314 J/(mol*K); R    #=> 8.314 J/(mol*K)
1000 mmol => mol              #=> 1.0 mol
```

## Not yet evaluable (land in later slices)

These are hand-verified against the spec but the build cannot evaluate them yet,
so they live in a plain fence (never scanned into the corpus). Each moves up into
a `` ```calc `` fence in the slice noted beside it.

```text
# (all P1-008 examples have been promoted above)
```
