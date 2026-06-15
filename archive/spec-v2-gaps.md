# calc v1 Specification Gaps — Round 2

> **ARCHIVED — historical, do not action.** The contradictions and gaps catalogued below have since been reconciled into the current `calc-unified-spec.md` and `calc-engineering-design.md` (e.g. string values are now first-class). This document is retained for provenance only; its present-tense findings describe the documents *before* those revisions and no longer reflect calc's design. It is not an open work list.

**Purpose:** Fresh audit of `calc-unified-spec.md` (r2) and `calc-engineering-design.md`, cataloguing gaps, contradictions, and underspecified behaviour that remain after the original gap analysis was fully incorporated. Each item includes the relevant spec/design-doc references, why it matters, and a suggested resolution.

**Methodology:** Line-by-line read of all three project documents, cross-referencing the spec against the engineering design doc and the original (now-resolved) gap analysis.

---

## Tier 0 — Spec Contradictions and Blockers

These are internal inconsistencies between the two documents, or places where the spec's own examples contradict its stated rules. An implementer following one source will produce code that violates the other.

---

### 0.1 String Type: Spec Says None, Examples Use Them

**The contradiction:**

- Spec §11 (line 1090): non-numeric CSV columns are "skipped entirely" because "calc has no string type."
- Spec §16 (lines 1743–1759): `select_material` and `grade` return string literals like `"stainless steel"`, `"carbon steel"`, `"A"`, `"B"`, `"F"`.

These cannot both be true. If calc has no string type, those example functions are invalid.

**The engineering doc noticed this** (§14.5, lines 1510–1518) and proposes a `StringValue` display-only type that can be returned from `if/then/else`, printed, and compared for equality — but cannot carry units, participate in arithmetic, or be stored in vectors. This is a reasonable resolution, but **it only exists in the engineering doc.** The spec itself never defines string semantics.

**Why it matters:** This is the single largest gap in the spec. Without it, an implementer has no guidance on:

- String literal syntax in expressions (the grammar only allows `STRING` inside `LoadStmt`)
- What operations strings support (equality? ordering? concatenation?)
- How strings interact with `let` bindings, `ans`, `:vars`, `:type`
- How strings appear in JSON output
- Whether `map`, `filter`, `reduce` can operate on string-containing collections

**Suggested resolution:** Add a "String Literals" subsection to §12 (Detailed Semantics):

```
### String Literals

Calc supports string literals as display-only values. Strings are delimited
by double quotes and can contain any characters:

    "hello"
    "stainless steel"
    "Grade: A"

String operations:
- Equality comparison: "a" == "a" → true, "a" != "b" → true
- All other comparisons: Error[type] — strings have no ordering
- Arithmetic: Error[type] — strings cannot participate in arithmetic
- Units: Error[type] — strings cannot carry units
- Collections: strings cannot appear in vectors or matrices
- Assignment: strings can be bound with `let` and returned from functions
- Output: printed as-is (no quotes) in text mode; quoted in JSON mode
- `ans`: strings can be the value of `ans`

Strings are intended for labelling and classification in conditional
expressions. They are not a general-purpose data type.
```

**Grammar addition:** Add `STRING` to the `primary` production in §20:

```
primary = ... | STRING ;
```

---

### 0.2 `withUnit` Parsing: Unit Identifier as Function Argument

**The problem:**

Spec §12 (line 1494) defines the signature as `withUnit UNIT VALUE`, giving the example `withUnit K 20.1 → 20.1 K`. But `withUnit` is treated as a regular function — it appears in the built-in function list (§4), not as a statement like `load` or `unit`.

If it's a regular function, then `withUnit K 20.1` parses via the standard application chain: the parser evaluates `K` as an identifier lookup. But `K` is a *unit name*, not a value binding. The parser has no way to know that the first argument to `withUnit` should be resolved as a unit rather than a variable — unless `K` also happens to be bound as a value (which it isn't, by default).

**Why it matters:** This will cause an `Error[undefined] undefined variable 'K'` at runtime. Every `withUnit` call in the spec's own examples would fail.

**The engineering doc doesn't address this.** The evaluator pseudocode (§5) shows standard function evaluation with no special case for `withUnit`.

**Possible resolutions:**

1. **Make `withUnit` a special form** (like `load`): the parser recognises the keyword and parses the first argument as a unit expression rather than a value expression. This is the cleanest solution but adds a new special form to the grammar.

2. **Make unit names available as values in scope**: register every unit name as a binding of type `UnitValue` (a new `CalcValue` variant representing a bare unit). `withUnit` then receives this value and attaches it. This is more general — it means units are first-class enough to pass around — but it adds complexity and blurs the value/unit boundary.

3. **Accept unit names as string arguments**: `withUnit "K" 20.1`. Simple but ugly and inconsistent with the rest of the language where units are bare identifiers.

**Suggested resolution:** Option 1. Add `withUnit` as a special form in the grammar:

```
withunit_expr = 'withUnit' unit_expr expr ;
```

Document that `withUnit` is syntactically special (like `load` and `unit`), not a regular function, even though it appears in function-call position. Add a note to §12 explaining this.

---

### 0.3 `rem` vs `%`: Missing Negative-Divisor Examples in Spec

**The issue:**

The spec (§5, lines 274–282) defines `%` as floored modulo with examples for positive and negative *dividends*:

```
 7 % 3    → 1
-7 % 3    → 2
```

But it omits negative *divisor* cases. The engineering doc (§14.6, lines 1520–1532) fills in the gap:

```
 7 % -3   → -2
```

This is a critical edge case — floored modulo with a negative divisor produces a negative result, which is surprising if you've only seen the positive-divisor examples.

**Additionally**, the spec says `rem` always produces non-negative results (§8, line 731):

```
rem 7 3    → 1
rem -7 3   → 2
```

But doesn't show `rem` with a negative divisor either. The engineering doc says `rem 7 -3 → 1` (Euclidean, always non-negative).

**Suggested resolution:** Expand the modulo section in §5 with the full truth table:

```
# Floored modulo (% operator): result has the sign of the divisor
 7 % 3     →  1
-7 % 3     →  2
 7 % -3    → -2
-7 % -3    → -1

# Euclidean remainder (rem function): result is always non-negative
rem  7  3  →  1
rem -7  3  →  2
rem  7 -3  →  1
rem -7 -3  →  2
```

---

### 0.4 Nested Comprehension Syntax Not in Grammar

**The problem:**

Spec §16 (lines 1815–1821) shows nested comprehensions:

```
let triples = [
    [a, b, c]
    for a in 1..20,
    for b in a..20,
    for c in b..20,
    if a^2 + b^2 == c^2
]
```

But the grammar in §20 (line 1940) only permits a single `for` clause:

```
comprehension = '[' expr 'for' IDENT 'in' expr [ 'if' expr ] ']' ;
```

The engineering doc's PEG grammar (§4.6, lines 622–624) *does* handle multiple `for` clauses:

```
/ Expr 'for' IDENT 'in' Expr
    (',' 'for' IDENT 'in' Expr)*
    ('if' Expr)?
```

**Why it matters:** The spec's grammar is the authoritative reference. An implementer working from §20 would build a parser that rejects the Pythagorean triples example.

**Suggested resolution:** Update the §20 grammar:

```
comprehension = '[' expr for_clause { ',' for_clause } [ 'if' expr ] ']' ;
for_clause    = 'for' IDENT 'in' expr ;
```

Also document scoping: inner `for` clauses can reference variables from outer clauses. The `if` clause can reference all loop variables. Each `for` variable is local to the comprehension.

---

### 0.5 `reduce` Argument Order: Engineering Doc's False Alarm

**The issue:**

The engineering doc (§16, open question #5, line 1581) flags a contradiction between §7 and §16 in the spec regarding `reduce` argument order. It claims the compound interest example uses a different order.

**This is actually not a contradiction.** Both spec sections use `reduce f init collection`:

- §7: `reduce (x y -> x + y) 0 [1, 2, 3, 4]`
- §16: `reduce (bal r -> bal * (1 + r)) principal rates`

In both cases the second argument is the initial accumulator and the third is the collection. The engineering doc's concern appears to be a misreading.

**Suggested resolution:** Close open question #5 in the engineering doc. Add a brief note confirming the canonical signature:

```
reduce FUNCTION INITIAL COLLECTION
```

Where `FUNCTION` is a two-parameter lambda or named function, `INITIAL` is the starting accumulator, and `COLLECTION` is the vector to fold over. `reduce f init [] → init`.

---

## Tier 1 — Will Cause Implementation Confusion

These aren't contradictions, but an implementer will hit a wall or make a wrong assumption without clarification.

---

### 1.1 Unit Expressions Inside Lambdas

**The ambiguity:**

Spec §16 (line 1771) shows:

```
filter (_ < 130 km/h) speeds
```

Inside the parenthesized underscore lambda `(_ < 130 km/h)`, the body `_ < 130 km/h` is parsed as an expression. Following precedence:

- `130 km` → unit attachment (precedence 3)
- `(130 km) / h` → division (precedence 5)

So `130 km/h` becomes `(130 km) / h`. But `h` here is the unit "hours", not a variable. How does the parser know this? Inside a lambda body, `h` could be either.

**The broader question:** How does the parser disambiguate unit identifiers from variable identifiers inside lambda bodies? In top-level expressions, context helps (e.g., after a number literal). But inside a lambda, the argument `_` means the body contains a mix of variables, operators, numbers, and potential unit names.

**Why it matters:** If the parser resolves `h` as a variable lookup (and `h` is not defined), the user gets an unhelpful `Error[undefined]` instead of the intended unit-bearing comparison.

**Suggested resolution:** Add an explicit example to §8a (Lambdas) or §12 (Detailed Semantics) clarifying that unit attachment rules apply identically inside lambda bodies. The rule is: a bare identifier following a number literal or a unit expression is parsed as unit attachment, regardless of context. Add a worked example:

```
# Inside lambdas, unit attachment follows the same precedence rules:
filter (_ < 130 km/h) speeds
# Parses as: filter (_ < (130 km/h)) speeds
# The 130 is a number literal, so km attaches as a unit.
# Then / h divides by the unit h (hours).
```

Also note the edge case: if the user has a variable named `km` or `h` in scope, it shadows the unit. Document this as a gotcha.

---

### 1.2 Vector Display Format for Unit-Bearing Elements

**The ambiguity:**

Spec §16 (line 1768) shows:

```
sort speeds    # [60, 85, 120, 150, 200] km/h
```

But the input was `[120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]` — each element individually carries a unit. The output shows the unit once at the end, outside the brackets.

**Questions:**

- Is this a display optimization for homogeneous-unit vectors? (Factor out the common unit.)
- What about mixed-compatible units like `[5 m, 300 cm]`? Does it display as `[5, 3] m` after normalisation?
- What about vectors where some elements have units and some don't? (Can this even happen?)
- How does this interact with JSON output? The current JSON schema (§10) shows `"unit"` as a top-level key on the result — does a vector share a single unit, or does each element carry its own?

**The engineering doc's `CalcValue` design** (§2.1) puts `Unit` on the base class, meaning each individual element in a `VectorValue` carries its own unit. But the display format suggests a factored-out representation.

**Suggested resolution:** Add a "Vector Display" subsection to §10 (Output Formats):

```
### Vector Display

When all elements of a vector share the same unit, the unit is displayed
once after the closing bracket:

    [60, 85, 120, 150, 200] km/h

When elements have compatible but different units (e.g., m and cm), they
are normalised to the first element's unit before display:

    [5 m, 300 cm]    # displayed as [5, 3] m

In JSON output, a homogeneous-unit vector emits a single "unit" key:

    { "value": [60, 85, 120, 150, 200], "unit": "km/h" }
```

---

### 1.3 `map` on Matrices: Element-wise or Row-wise?

**The ambiguity:**

The spec never defines what `map f M` does when `M` is a matrix. Both interpretations are reasonable:

- **Element-wise:** `map (_ * 2) [1,2; 3,4]` → `[2,4; 6,8]` — consistent with `.*`
- **Row-wise:** `map (row -> sum row) [1,2; 3,4]` → `[3, 7]` — treats each row as a vector

The engineering doc (§14.2, line 1496) resolves this as element-wise, but the spec is silent.

**Suggested resolution:** Add to §7 (Collections) or §8 (Functions):

```
### map on Matrices

`map` applied to a matrix operates element-wise (consistent with .*, ./, .^):

    map (_ * 2) [1,2; 3,4]    # [2,4; 6,8]

For row-wise operations, use comprehensions or manual indexing.
```

---

### 1.4 `count` vs `length`: Same Function or Different?

**The ambiguity:**

Both `count` (§4 line 206, under Statistics) and `length` (§4 line 218, under Collections; §7 line 476) appear in the built-in function list. The spec never clarifies the relationship:

- Are they aliases? (`count v` ≡ `length v`)
- Does `count` skip NaN values? (Making it the NaN-aware version of `length`)
- Does `count` work on non-collection values? (Some languages let `count` take a predicate.)

**Why it matters:** If they're aliases, one should be documented as such. If they differ, both need explicit definitions.

**Suggested resolution:** Define them distinctly:

```
length v       → number of elements in v (including NaN)
count v        → number of non-NaN elements in v

length [1, NaN, 3]    # 3
count [1, NaN, 3]     # 2
```

This makes `count` the NaN-aware companion to `length`, paralleling the `nanmean`/`mean` pattern. If this isn't the intended distinction, they should be documented as aliases.

---

### 1.5 `abs` on Complex Numbers vs Reals

**The ambiguity:**

Spec §8 (line 644) defines `abs` via `if/then/else`:

```
let abs x = if x < 0 then -x else x
```

Spec §6 (line 461) shows:

```
abs((3+4i) Ohm)    # 5 Ohm (magnitude)
```

These are mathematically different operations: real absolute value vs complex magnitude (`sqrt(re^2 + im^2)`). The built-in `abs` must dispatch by type, but this isn't documented.

**Suggested resolution:** Add to §8 (Core Math Functions):

```
abs -42                    # 42 (real absolute value)
abs (3+4i)                 # 5 (complex magnitude: sqrt(re² + im²))
abs ((3+4i) Ohm)           # 5 Ohm (magnitude preserves unit)
```

Note: the `let abs x = if x < 0 then -x else x` definition in §8 is an illustrative example of conditionals, not the actual built-in implementation. The built-in `abs` handles both real and complex arguments.

---

### 1.6 `--float64` Mode: User-Visible Behaviour Differences

**The ambiguity:**

Spec §3 lists `--float64` as a CLI flag. The engineering doc (§13.1) explains that it switches from `decimal` to `double` arithmetic for performance. But the spec never tells the *user* what changes:

- `0.1 + 0.2` → `0.3` (decimal) vs `0.30000000000000004` (float64)
- Precision is ~15 digits (float64) vs 28-29 digits (decimal)
- Float overflow is `Inf` in IEEE 754 doubles — but the spec says "calc does not produce Inf." Does `--float64` change this?
- Matrix operations on large matrices may give slightly different results due to floating-point accumulation

**Suggested resolution:** Add a subsection to §3 (CLI Reference) or §12 (Detailed Semantics):

```
### --float64 Mode

Switches the numeric engine from decimal (28-digit precision, exact base-10)
to IEEE 754 double (15-17 digit precision, binary floating point). Intended
for large matrix and vector operations where performance matters more than
exact decimal representation.

Behavioural differences:
- 0.1 + 0.2 → 0.3 (decimal) vs 0.30000000000000004 (float64)
- Maximum precision: ~15 significant digits (vs 28-29)
- Float overflow still produces Error[overflow] (not IEEE 754 Inf)
- Large matrix operations may differ by rounding in the last few digits
- All other language semantics are identical

Use --float64 when working with matrices over ~100×100 or vectors over
~10,000 elements. For financial or exact-decimal work, use the default
decimal engine.
```

---

## Tier 2 — Underspecified Behaviour

Areas where an implementer would need to make a judgment call that should instead be a spec decision.

---

### 2.1 No `shape` / `size` / `dims` Function for Matrices

**What's missing:**

The original gap doc (2.3) suggested `size M` / `shape M` returning `[rows, cols]`. The spec added `length` for vectors, `zeros`, `ones`, `identity`, `linspace`, `norm`, and `flatten` — but never added a way to query matrix dimensions.

**Questions:**

- `length [1,2; 3,4]` → `2` (rows)? `4` (total elements)? Error?
- How do you get the number of rows or columns from a loaded CSV-turned-matrix?

**Suggested resolution:** Define `length` for matrices and add `rows`/`cols` or `shape`:

```
length [1, 2, 3]           # 3 (vector length)
length [1,2; 3,4]          # 4 (total element count, consistent with flatten)

shape [1,2; 3,4]           # [2, 2] (rows, columns)
shape [1, 2, 3]            # [3] (vector: single dimension)
```

Alternatively, if `shape` is too much for v1, at minimum document what `length` returns for matrices.

---

### 2.2 `log` Means Base-10: Potential Confusion

**The issue:**

Spec §8 (line 716):

```
log 1000    # 3 (base-10 log, alias: log10)
```

In mathematics, physics, and many programming languages (C, Python's `math.log`), `log` without qualification means natural log. The spec has made a deliberate choice to make `log` = `log10`, with `ln` as the natural log. This is valid — some scientific calculators do the same — but it's a common source of confusion.

**Suggested resolution:** Add a prominent note to §8 (Core Math Functions):

```
# IMPORTANT: log is base-10 in calc (matching scientific calculators)
log 1000     # 3 (base-10; alias: log10)
ln (exp 3)   # 3 (natural log, base e)

# If you're used to log meaning natural log (Python, C, Julia),
# use ln instead.
```

---

### 2.3 `default_system` Config Option: Undefined Behaviour

**The issue:**

Spec §15 (line 1655) shows:

```toml
[units]
default_system = "metric"    # metric, imperial
```

This option is never defined anywhere else. What does it do?

- Does it change the default output units for conversion? (`10 m` displays as `32.8 ft` in imperial?)
- Does it affect which units are suggested in error messages?
- Does it change the units of built-in constants?

**Suggested resolution:** Either define the semantics or remove it from the config example. If it's a future feature, mark it as such:

```toml
[units]
# default_system = "metric"    # future: affects default display units
```

---

### 2.4 `sort` with Mixed-Compatible Units

**The issue:**

The engineering doc (§14.1, line 1488) states:

> `sort [5 m, 3 m, 8 m]` should sort by numeric value within compatible units. `sort [5 m, 3 kg]` should error. `sort [5 m, 300 cm]` should work by converting to a common unit before comparison.

The spec doesn't cover this. The example in §16 (line 1768) only shows a homogeneous-unit vector.

**Suggested resolution:** Add to §7 (Collection Operations):

```
# sort with units: all elements must have compatible units
sort [5 m, 300 cm, 1 km]        # [300 cm, 5 m, 1 km] → [3, 5, 1000] m

# Mixed incompatible units: error
sort [5 m, 3 kg]                 # Error[unit-mismatch]
```

Also clarify: after sorting, are elements normalised to a common unit, or do they retain their original units? The engineering doc says "converts to a common unit," but does the *output* display in the common unit or the original units?

---

### 2.5 CSV with Duplicate Column Headers

**What's missing:**

Spec §11 defines CSV import but doesn't specify what happens when two columns have the same header:

```csv
time,value,value
0,1.0,2.0
1,1.5,2.5
```

After header sanitisation, both columns are named `value`. Does the second shadow the first? Is it an error? Does it append a suffix (`value`, `value_2`)?

**Suggested resolution:** Add to §11 (CSV Pipeline):

```
Duplicate column names after sanitisation: append _2, _3, etc.

    Headers: "value", "value" → bindings: value, value_2
    Headers: "x", "X" → bindings: x, x_2 (if sanitisation makes them identical)

A warning is printed when duplicates are detected.
```

---

### 2.6 Recursion: Silently Broken or Explicitly Forbidden?

**The issue:**

The spec lists recursion depth limit as 1,000 calls (§17) and mentions `let rec` as a future enhancement (§24). But it never says whether recursion works *at all* in v1.

Given the evaluation model — `let f x = ... f ...` would look up `f` in the environment at call time — recursion might just work because `f` is bound before the body executes. Or it might not work if the function's closure captures the environment *before* `f` is bound.

The engineering doc's `UserFunction` record (§5.2, line 764) captures `ClosureEnv` at definition time. If `f` is not yet in the environment when the closure is captured, recursive calls to `f` will fail with `Error[undefined]`.

**Why it matters:** Users will try recursion (Newton's method, recursive sequences, tree algorithms). If it silently fails, they'll waste time debugging.

**Suggested resolution:** Either:

1. **Make recursion work** by having the closure reference the environment *mutably* (so that later bindings of `f` are visible), or
2. **Explicitly document that recursion is not supported in v1** and show the error the user would see:

```
# Recursion is not supported in v1 (see let rec in §24)
let factorial n = if n <= 1 then 1 else n * factorial (n - 1)
factorial 5    # Error[undefined] 'factorial' is not defined inside its own body
```

Either way, the spec must state the behaviour. The current silence will cause confusion.

---

### 2.7 Multi-clause Comprehension Scoping Details

**The issue:**

The Pythagorean triples example (§16, lines 1815–1821) uses nested `for` clauses where inner variables reference outer ones:

```
[a, b, c]
for a in 1..20,
for b in a..20,      # b's range depends on a
for c in b..20,      # c's range depends on b
if a^2 + b^2 == c^2  # filter references all three
```

The engineering doc (§14.3) says each `for` clause creates a nested scope, and inner clauses can reference outer variables. But the spec never states this.

**Questions:**

- Can the iterable of an inner `for` reference outer variables? (The example implies yes.)
- Can the `if` clause reference all loop variables? (The example implies yes.)
- Can the body expression reference all loop variables? (The example implies yes.)
- What about shadowing? If `a` is defined outside, does `for a in ...` shadow it within the comprehension?

**Suggested resolution:** Add to §7 (List Comprehensions) or §12 (Comprehension Scoping):

```
### Multi-clause Comprehensions

Multiple `for` clauses create nested iteration. Inner clauses can
reference variables from outer clauses:

    [a + b for a in 1..3, for b in 1..a]
    # a=1: b in 1..1 → [2]
    # a=2: b in 1..2 → [3, 4]
    # a=3: b in 1..3 → [4, 5, 6]
    # Result: [2, 3, 4, 4, 5, 6]

Scoping rules:
- Each for variable is local to the comprehension
- Inner clauses can reference outer clause variables
- The if clause can reference all loop variables
- The body expression can reference all loop variables
- Comprehension variables shadow outer bindings within the comprehension
  (outer bindings are restored after the comprehension completes)
```

---

## Tier 3 — Missing Definitions and Polish

Not blocking, but their absence makes the spec less precise than it should be for a v1 reference.

---

### 3.1 `length` on Matrices: Undefined

As noted in 2.1, `length` is only defined for vectors. What does `length M` return when `M` is a matrix? This needs a one-line definition.

---

### 3.2 `zip` Returns a Matrix: Document the Design Choice

Spec §7 (line 574):

```
zip [1, 2, 3] [4, 5, 6]    # [[1,4], [2,5], [3,6]] (matrix)
```

This is technically a 3×2 matrix where rows are "pairs." The comment acknowledges this with "(matrix)." But the design trade-off — calc has no tuple/pair type, so `zip` produces a matrix — deserves a brief note:

```
# zip produces a matrix (calc has no tuple type):
zip [1, 2, 3] [4, 5, 6]    # [[1,4], [2,5], [3,6]] — 3×2 matrix
# Access pairs via indexing: (zip a b)[0] → [1, 4]
# For element-wise combination, prefer zipWith:
zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]    # [5, 7, 9]
```

---

### 3.3 No `tail` Equivalent

The original gap doc suggested `head` and `tail`. The spec went with `first` and `last` — but `tail` (all elements *except* the first) and `init` (all elements except the last) have no direct equivalents. Users must write `drop 1 v` and `take (length v - 1) v`.

This is fine for v1, but worth a note in §7:

```
# No dedicated tail/init functions; use drop/take:
drop 1 [1, 2, 3, 4]               # [2, 3, 4]  (like tail)
take (length v - 1) v              # all but last (like init)
```

---

### 3.4 Row-Access Pattern for CSV Data

Spec §25 acknowledges the trade-off: CSV columns become vectors, losing explicit row structure. But users will want to extract "row N" from a loaded CSV. A worked example would help:

```
# CSV data is column-oriented. To access "row 2" across all columns:
load "data.csv"
# Columns: time (100 values), temp (100 values), pressure (100 values)

time[2]          # 3rd time value (0-based)
temp[2]          # 3rd temp value
pressure[2]      # 3rd pressure value

# Or build a row vector:
let row2 = [time[2], temp[2], pressure[2]]
```

---

### 3.5 Unary Minus Precedence Relative to Power

**The ambiguity:**

What does `-2^2` evaluate to?

- If unary minus binds tighter than `^`: `(-2)^2 → 4`
- If `^` binds tighter than unary minus: `-(2^2) → -4`

The precedence table (§5) puts unary operators at binding power 20 (between multiplication at 18 and power at 22). The engineering doc confirms this:

```
Unary = 20;  // prefix - ! (between mult and power)
```

So `^` (22) binds tighter than unary minus (20), meaning `-2^2 → -(2^2) → -4`. This matches mathematical convention and most programming languages.

**But the spec never shows this example.** Since it's a classic gotcha, it deserves an explicit entry in §5 or §12:

```
# Unary minus binds looser than ^:
-2^2         # -4 (parsed as -(2^2), not (-2)^2)
(-2)^2       # 4  (parenthesise to negate first)
```

---

### 3.6 What Happens When `:load` Encounters a Name Collision with User Bindings?

**The ambiguity:**

Spec §12 (line 1077) says bindings from `load` "merge into the current scope." But what if the user already has a binding with the same name?

```
calc> let time = 42
calc> :load data.csv         # CSV has a "time" column
```

Does the CSV's `time` vector shadow the user's `time = 42`? Can the user recover the old value with `:undo`?

**Suggested resolution:** Add to §11 or §12:

```
Bindings from load shadow existing bindings with the same name (standard
shadowing rules apply). Use :undo to revert the load if needed. The :reload
command clears bindings from the previous load before reintroducing them,
but does not restore pre-load user bindings.
```

---

### 3.7 Error Span Reporting for Multi-Line Function Bodies

**The issue:**

The error model (§13) shows error spans as `line, col` pairs. But for multi-line function bodies, errors inside the body occur at an indented line that may be distant from the `let` definition. The spec doesn't show what this looks like:

```
> let f x =
>     let y = x / 0
>     y + 1
Error[division-by-zero] at line 2, col 17: division by zero
  hint: check that the divisor is non-zero
```

**Suggested resolution:** Add one multi-line error example to §13 showing the error span pointing to the correct line within a function body.

---

### 3.8 JSON Output for Matrices

**The issue:**

Spec §10 (JSON Output) shows examples for scalars, vectors, and complex numbers, but not matrices. What does `[1,2; 3,4]` look like in JSON?

**Suggested resolution:** Add to §10:

```json
{ "expr": "[1,2; 3,4]", "value": [[1, 2], [3, 4]] }
```

And for matrices with units:

```json
{ "expr": "[1,2; 3,4] m", "value": [[1, 2], [3, 4]], "unit": "m" }
```

---

### 3.9 JSON Output for Booleans and Strings

**The issue:**

Similarly, the JSON schema doesn't show how booleans or strings (if strings are added per §0.1) appear:

```json
{ "expr": "true", "value": true }
{ "expr": "grade 85", "value": "B" }
```

These are straightforward but should be documented for completeness.

---

### 3.10 `NaN` as a Literal in Expressions

**The issue:**

`NaN` is listed as a reserved word (§12, line 1423) and the grammar has `NaNLiteral` in the engineering doc's AST. But the spec never shows `NaN` being used as a literal in an expression:

```
let x = NaN           # valid?
NaN == NaN            # false (per §12)
```

It's implied — `NaN` appears in the reserved words list and in the engineering doc's lexer tokens — but the spec should have at least one explicit example of `NaN` as a literal.

**Suggested resolution:** Add to §4 (Language at a Glance) under Literals:

```
NaN                  # Not a Number (propagates through arithmetic)
```

And an example in §12:

```
let missing = NaN
missing + 5          # NaN
NaN == NaN           # false
```

---

## Summary Checklist

| # | Gap | Tier | Category |
|---|-----|------|----------|
| 0.1 | String type: spec says none, examples use strings | 0 | Type system |
| 0.2 | `withUnit` parsing: unit identifier as function argument | 0 | Parsing |
| 0.3 | `rem` vs `%`: missing negative-divisor examples | 0 | Semantics |
| 0.4 | Nested comprehension syntax not in grammar | 0 | Grammar |
| 0.5 | `reduce` argument order: engineering doc false alarm | 0 | Cross-doc |
| 1.1 | Unit expressions inside lambdas | 1 | Parsing |
| 1.2 | Vector display format for unit-bearing elements | 1 | Output |
| 1.3 | `map` on matrices: element-wise or row-wise | 1 | Semantics |
| 1.4 | `count` vs `length`: same or different | 1 | Functions |
| 1.5 | `abs` on complex numbers vs reals | 1 | Functions |
| 1.6 | `--float64` mode: user-visible behaviour differences | 1 | CLI |
| 2.1 | No `shape`/`size` function for matrices | 2 | Functions |
| 2.2 | `log` means base-10: potential confusion | 2 | Functions |
| 2.3 | `default_system` config option: undefined | 2 | Config |
| 2.4 | `sort` with mixed-compatible units | 2 | Semantics |
| 2.5 | CSV with duplicate column headers | 2 | Data import |
| 2.6 | Recursion: silently broken or explicitly forbidden | 2 | Semantics |
| 2.7 | Multi-clause comprehension scoping details | 2 | Semantics |
| 3.1 | `length` on matrices: undefined | 3 | Functions |
| 3.2 | `zip` returns a matrix: document design choice | 3 | Collections |
| 3.3 | No `tail` equivalent | 3 | Collections |
| 3.4 | Row-access pattern for CSV data | 3 | Data import |
| 3.5 | Unary minus precedence relative to power | 3 | Precedence |
| 3.6 | `:load` name collision with user bindings | 3 | REPL |
| 3.7 | Error spans for multi-line function bodies | 3 | Errors |
| 3.8 | JSON output for matrices | 3 | Output |
| 3.9 | JSON output for booleans and strings | 3 | Output |
| 3.10 | `NaN` as a literal in expressions | 3 | Literals |

---

**Total: 27 items** (5 Tier 0, 6 Tier 1, 7 Tier 2, 9 Tier 3)

The Tier 0 items (spec contradictions) should be resolved before implementation begins — they will cause conflicts between anyone reading the spec and anyone reading the engineering doc. The Tier 1 items will cause implementation confusion at the point each feature is built. Tier 2 and 3 can be resolved incrementally during implementation, but the sooner the better.
