# calc v1 Specification Gaps

> **ARCHIVED — historical, do not action.** The gaps catalogued below have been resolved and folded into the current `calc-unified-spec.md` and `calc-engineering-design.md` (e.g. `if/then/else`, string values). This document is retained for provenance only; its present-tense "what's missing" claims describe the spec *before* those revisions and no longer reflect calc's design. It is not an open work list.

**Purpose:** Catalogue everything missing or underspecified in `calc-unified-spec.md` that should be resolved before shipping a solid v1. Each item includes rationale for why it matters and a suggested resolution direction. Organised by priority tier.

---

## Tier 1 — Blocks Real Usage

These are gaps that will cause users to hit walls in normal workflows. A v1 without them will feel incomplete.

---

### 1.1 Conditional Expressions (`if / then / else`)

**What's missing:** There is no way to branch. The language has booleans, comparison operators, and logical operators — but nothing to act on their results.

**Why it matters:** Without conditionals, functions can't express piecewise logic, guards, safe defaults, or domain clamping. These are bread-and-butter patterns for engineering calculations:

```
let safe_div a b = if b == 0 then 0 else a / b
let clamp x lo hi = if x < lo then lo else if x > hi then hi else x
let relu x = if x > 0 then x else 0
let piecewise_tax income =
    if income < 50000 then income * 0.20
    else income * 0.35
```

**Suggested resolution:** Add `if EXPR then EXPR else EXPR` as an expression (not a statement — it returns a value). Both branches are required; no dangling-else ambiguity. Fits naturally into `let` bodies:

```
let f x = if x > 0 then x else -x
```

**Grammar addition:**
```
primary = ... | 'if' expr 'then' expr 'else' expr ;
```

**Precedence:** `if/then/else` should bind looser than all arithmetic but tighter than `=>`. Parenthesise if used inside an argument: `f (if x > 0 then x else 0)`.

---

### 1.2 Multi-Line Function Bodies

**What's missing:** The spec shows a multi-line function (§16, `beamStress`) with nested `let` bindings inside a function body, but the grammar and semantics sections never define how multi-line function bodies work.

**Why it matters:** Without this, functions are limited to single expressions. That makes most real engineering calculations awkward or impossible:

```
let beamStress load length width height =
    let area = width * height
    let moment = load * length / 4
    moment / area
```

**Key questions to resolve:**
- **Delimiter:** What separates statements in a body? Newlines? Semicolons? Indentation-based?
- **Return value:** Is it always the last expression? (F#-style — fits the spec's stated inspiration.)
- **Scope:** Are `let` bindings inside a function body local to that body? (They should be.)
- **Nesting depth:** Can local functions contain their own local `let`s?

**Suggested resolution:** Newline-delimited, indentation-scoped (like Python/F#). The function body is all contiguous lines indented deeper than the `let` line. The last expression is the return value. Local `let` bindings are scoped to the function body.

Alternatively, if indentation-sensitivity is too complex for the parser: require an explicit block with `let ... in expr` syntax:

```
let beamStress load length width height =
    let area = width * height in
    let moment = load * length / 4 in
    moment / area
```

Either way, this needs a spec section and grammar rules.

---

### 1.3 Division by Zero, Infinity, and NaN Semantics

**What's missing:** The spec never defines what happens for:
- `1 / 0` — error? `Inf`?
- `0 / 0` — error? `NaN`?
- `0 ^ 0` — `1`? error?
- `-1 ^ 0.5` — complex? error? (non-strict vs strict)
- `Inf + 1`, `Inf - Inf`, `0 * Inf`
- `NaN` propagation through arithmetic, comparisons, and statistical functions
- `NaN` interaction with units (`NaN m + 5 m` → ?)

**Why it matters:** Every user will encounter at least one of these within their first session. CSV data with empty cells introduces `NaN` by design (§11). Without defined propagation rules, behaviour is implementation-dependent and surprising.

**Suggested resolution:** Define a dedicated subsection in §12 (Detailed Semantics):

```
### Special Values

- `1 / 0`       → Error[division-by-zero] (not Inf, to stay predictable)
- `0 / 0`       → Error[division-by-zero]
- `0 ^ 0`       → 1 (standard mathematical convention, matches IEEE 754 pow)
- `(-1) ^ 0.5`  → Error in strict mode; 0+1i in default mode (complex enabled)
- NaN arises only from CSV empty cells and explicit NaN propagation
- NaN in arithmetic: NaN op x → NaN (IEEE 754 propagation)
- NaN in comparisons: NaN == NaN → false; NaN != NaN → true
- NaN in statistics: `mean [1, NaN, 3]` → NaN
  - Provide `nanmean`, `nansum`, etc. for NaN-skipping variants
- NaN with units: preserves the unit — `NaN m + 5 m` → `NaN m`
- Inf: not a user-facing value in v1 (no literals, no operations produce it)
```

---

### 1.4 Temperature Conversion API

**What's missing:** §6 states: "Offset units (°C, °F) handled via conversion functions in MVP" — but never defines what those functions are. No names, no signatures, no examples.

**Why it matters:** Temperature conversion is one of the most common real-world unit conversion tasks. Telling engineers "we support units" but omitting °C/°F is a gap they'll hit immediately.

**The core problem:** Celsius and Fahrenheit are offset scales (0°C ≠ 0K), so they can't use the multiplicative `=>` conversion pipeline. `0 degC => K` should be `273.15 K`, not `0 K`.

**Suggested resolution:** Define built-in conversion functions and explain why they're functions rather than `=>`:

```
# Conversion functions (handle offset correctly)
toK(20 degC)          # 293.15 K
toK(68 degF)          # 293.15 K
toCelsius(300 K)      # 26.85 degC
toFahrenheit(300 K)   # 80.33 degF

# Temperature differences (no offset) — these CAN use =>
5 deltaC => deltaF    # 9 deltaF
```

Alternatively, some calculators use `degC` for absolute temperatures and `Cdeg` or `deltaC` for temperature differences. The spec should pick a convention and document it.

---

### 1.5 `atan2(y, x)`

**What's missing:** The two-argument arctangent is absent from the built-in function list.

**Why it matters:** `atan2` is arguably more important than `atan` for engineering and physics. It handles quadrant-correct angle computation and avoids division-by-zero at x=0. Used constantly in: coordinate transforms, signal processing, robotics, navigation, game physics, structural analysis.

**Suggested resolution:** Add `atan2 y x` to the built-in math functions. It should respect the `--angle` mode (return degrees if `--angle deg`). Document that argument order is `y, x` (matching the mathematical convention and every standard library).

---

## Tier 2 — Significant Gaps for a Calculator

These features aren't strictly blocking but their absence will feel like obvious oversights.

---

### 2.1 Missing Common Math Functions

The built-in function list (§4) is sparse for an engineering calculator. Functions that should be present in v1:

| Function | Purpose | Why v1 |
|----------|---------|--------|
| `atan2 y x` | Quadrant-correct arctangent | See §1.5 above |
| `sign x` / `signum x` | Returns -1, 0, or 1 | Fundamental for conditional-free sign logic |
| `hypot x y` | `sqrt(x^2 + y^2)` without overflow | Standard engineering function |
| `clamp x lo hi` | Bound a value to a range | Extremely common; requires `if/else` without built-in |
| `lerp a b t` | Linear interpolation `a + t*(b-a)` | Common in engineering, animation, data analysis |
| `mod a b` | Explicit modulo function (in addition to `%` operator) | Clarity — `%` semantics on negatives should be specified |
| `gcd a b` | Greatest common divisor | Basic number theory, useful for simplification |
| `lcm a b` | Least common multiple | Same |
| `factorial n` or `n!` | Factorial | Expected in any scientific calculator |
| `nCr n r` / `nPr n r` | Combinations / permutations | Standard scientific calculator functions |

---

### 2.2 Matrix Inverse and Linear System Solving

**What's missing:** `det` and `transpose` exist, but there's no `inv` (matrix inverse) or `solve A b` (linear system solver).

**Why it matters:** Linear systems are one of the primary use cases for matrix support. Without `inv` or `solve`, matrices are limited to multiply/determinant/transpose — useful for verification but not for solving actual problems.

**Suggested additions:**
```
inv M                    # matrix inverse (error if singular)
solve A b                # solve Ax = b (returns x; more numerically stable than inv(A) * b)
eigenvalues M            # could be post-v1, but inv and solve should be v1
```

---

### 2.3 Vector/Matrix Utility Functions

**What's missing:** No way to construct, query, or reshape vectors and matrices programmatically.

| Function | Purpose |
|----------|---------|
| `length v` | Number of elements in a vector |
| `size M` / `shape M` | Dimensions of a matrix (returns vector `[rows, cols]`) |
| `zeros n` | Vector of n zeros |
| `ones n` | Vector of n ones |
| `identity n` | n×n identity matrix |
| `linspace start end n` | n evenly-spaced values from start to end |
| `range` (as function) | Functional form of `[a..b]` and `[a..step..b]` |
| `flatten M` | Matrix → vector (row-major) |
| `reshape v rows cols` | Vector → matrix |
| `norm v` | Euclidean norm of a vector |

**Why it matters:** If someone loads a 500-row CSV and wants to create a matching zero vector, or build an identity matrix for a linear algebra operation, they currently can't. `linspace` is essential for any scientific plotting or sampling workflow.

---

### 2.4 `reduce` / `fold`

**What's missing:** Only `map` and `filter` are provided as higher-order collection functions. There's no general accumulation.

**Why it matters:** `sum` and `mean` cover common aggregations, but users can't express custom reductions: running products, cumulative sums, string-free concatenation of results, or any fold-based pattern.

**Suggested resolution:**
```
reduce (x y -> x + y) 0 [1, 2, 3, 4]     # 10
reduce (x y -> x * y) 1 [1, 2, 3, 4]     # 24
```

`reduce` takes an accumulator function (two-parameter arrow lambda), an initial value, and a collection. Underscore shorthand doesn't apply here (it's single-param only), which is fine — `reduce` inherently needs two parameters.

---

### 2.5 Sorting and Basic Collection Operations

**What's missing:** No `sort`, `reverse`, `take`, `drop`, `head`, `tail`, `unique`, or `zip`.

**Why it matters:** Data analysis workflows naturally need these. After loading a CSV, wanting to sort by a column, take the top 10 values, or find unique entries are immediate next steps.

**Suggested minimum for v1:**
```
sort [3, 1, 4, 1, 5]                    # [1, 1, 3, 4, 5]
sortBy (_ * -1) [3, 1, 4]               # [4, 3, 1]  (descending)
reverse [1, 2, 3]                        # [3, 2, 1]
take 3 [1, 2, 3, 4, 5]                  # [1, 2, 3]
drop 2 [1, 2, 3, 4, 5]                  # [3, 4, 5]
first [1, 2, 3]                          # 1
last [1, 2, 3]                           # 3
unique [1, 2, 2, 3, 3, 3]               # [1, 2, 3]
zip [1, 2, 3] [4, 5, 6]                 # [[1,4], [2,5], [3,6]] — or pairs?
contains [1, 2, 3] 2                    # true
```

**Design question:** `zip` raises a type question — calc has no tuples or pairs. Could return a matrix (2×n), or this could wait for `zipWith` which sidesteps the issue: `zipWith (x y -> x + y) [1,2] [3,4]` → `[4, 6]`.

---

### 2.6 `%` (Modulo) Semantics on Negative Numbers

**What's missing:** `%` is listed as an operator but its behaviour on negative operands is unspecified.

**Why it matters:** This is a classic source of bugs. `-7 % 3` could be `-1` (truncated division, like C/C#) or `2` (floored division, like Python). For a math-oriented calculator, the floored/Euclidean convention is usually more intuitive.

**Suggested resolution:** Define explicitly:
- `a % b` uses floored modulo (result has the sign of `b`): `-7 % 3 → 2`
- Or provide both: `%` for truncated, `mod` function for floored
- Specify behaviour when `b == 0`: error

---

### 2.7 Factorial / `n!` Syntax

**What's missing:** No factorial. This is a basic scientific calculator feature.

**Options:**
1. `factorial n` as a built-in function — simple, no syntax changes
2. Postfix `n!` operator — more natural mathematically but adds parser complexity (distinguish from `!` logical not)
3. Both — function for programmatic use, operator for interactive feel

**Suggested resolution:** Add `factorial n` as a built-in function for v1. Consider postfix `!` as a future syntax enhancement. Define domain: non-negative integers only; error on negative or non-integer input. Consider `gamma` function as a post-v1 extension for continuous generalisation.

---

## Tier 3 — Underspecified Behaviour

Areas where the spec describes *what* exists but not *how* it behaves in edge cases.

---

### 3.1 Implicit Integer-to-Float Promotion

**What's missing:** The spec lists integers and floats as separate literal forms but never specifies promotion rules.

**Questions:**
- `5 / 2` → `2` (integer division) or `2.5` (float)?
- `5.0 / 2` → `2.5`? (mixed promotion?)
- `5 ^ -1` → `0` or `0.2`?
- For a calculator, integer division is almost never what the user wants

**Suggested resolution:** All division produces float results (`5 / 2 → 2.5`). Provide `floor(a / b)` or an explicit `div` function for integer division if needed. Integers promote to floats when mixed with floats in any operation.

---

### 3.2 Overflow and Underflow Behaviour

**What's missing:** §17 states "64-bit signed integers" and "IEEE 754 double precision" but doesn't specify what happens at the boundaries.

**Questions:**
- `9223372036854775807 + 1` → error? wrap? promote to float?
- `1e308 * 10` → `Inf`? error?
- `1e-324 / 10` → `0`? underflow warning?

**Suggested resolution:** Integer overflow promotes to float (avoids silent wraparound). Float overflow produces an error (not `Inf`, consistent with the "no Inf" design from §1.3). Underflow to zero is acceptable with a warning in `--strict` mode.

---

### 3.3 Comparison Chaining

**What's missing:** Can users write `1 < x < 10`?

**Why it matters:** Mathematical notation uses chained comparisons naturally. Python allows them. Many other languages don't (they parse as `(1 < x) < 10` which compares a boolean to a number).

**Suggested resolution:** Either support chained comparisons (`1 < x < 10` → `1 < x && x < 10`) because it's math-natural, or explicitly state it's not supported and show the workaround. Don't leave it ambiguous — users *will* try it.

---

### 3.4 Empty Vector Behaviour

**What's missing:** What does `[]` mean? Is it valid? What type/unit does it carry?

**Questions:**
- `sum []` → `0`? error?
- `mean []` → error? `NaN`?
- `filter (_ > 100) [1, 2, 3]` → `[]`?
- `[] + [1, 2]` → error?

**Suggested resolution:** Empty vectors are valid. `sum [] → 0`, `mean [] → Error[empty-collection]`. Filter can produce empty vectors. Shape mismatches with empty vectors are errors.

---

### 3.5 Output Notation Modes

**What's missing:** The config file (§15) lists `notation = "auto" | "scientific" | "engineering"` but none of these are defined anywhere.

**Questions:**
- What does `auto` mean? At what magnitude does it switch to scientific notation?
- `scientific`: `1.23e4` or `1.23 × 10⁴`?
- `engineering`: exponents in multiples of 3? (`12.3e3` not `1.23e4`?)

**Suggested resolution:** Add a subsection to §10 (Output Formats) defining each mode with examples showing output for values like `0.00123`, `12345.6`, `1234567890`.

---

### 3.6 Stdin Piping Behaviour

**What's missing:** §2 shows `echo "sqrt(144)" | calc` but doesn't specify:
- Multi-line piped input — is each line evaluated separately?
- Does piped input act like batch mode (fail-fast)?
- What if both stdin and `-f` are provided? Order?
- Does `--continue` apply to piped input?

**Suggested resolution:** Piped stdin is treated as a script (equivalent to `-f -`). It's processed after all `-f` files, in the same scope. `--continue` applies. Document this in §3 (CLI Reference).

---

### 3.7 Comprehension Scope and Variable Shadowing

**What's missing:** Comprehension variables can shadow outer bindings, but this isn't stated:

```
let x = 10
[x^2 for x in 1..5]     # Does the inner x shadow the outer x?
x                         # Is this still 10?
```

**Suggested resolution:** Yes, comprehension variables are local to the comprehension. The outer `x` is unchanged. State this explicitly in §7 or §12.

---

### 3.8 Function Application vs. Unit Attachment Ambiguity

**What's missing:** The spec acknowledges this tension (§25, Design Decisions) but doesn't give the full resolution rules. Given:

```
let f x = x * 2
f 5 m      # Is this f(5) with unit m? Or f(5 m)?
```

**Suggested resolution:** Document the parser's disambiguation rule explicitly. Likely: `f 5 m` → `(f 5) m` because function application binds tighter than unit attachment (precedence level 1 vs 3). To pass a unit-bearing argument: `f (5 m)`. This is crucial enough to deserve an example in §5 or §12.

---

### 3.9 Complex Numbers with Units

**What's missing:** Can complex numbers carry units? If so, how?

```
(3+4i) m           # Valid? What does this mean physically?
(3+4i) Ohm         # Impedance — this is a real use case
(3 m) + (4i m)     # Same thing?
```

**Why it matters:** Complex impedance (`Z = R + jX` in ohms) is a major electrical engineering use case.

**Suggested resolution:** Allow complex numbers with units. Both real and imaginary parts carry the same unit. Addition requires unit compatibility. This should be documented in §6 (Units) and §12 (Detailed Semantics).

---

## Tier 4 — Missing Quality-of-Life Features

Not critical for v1 correctness, but their absence makes the tool feel unpolished.

---

### 4.1 `:type` / `:info` REPL Command

**What's missing:** No way to inspect a binding's type, unit, or provenance.

**Useful for:**
```
calc> :type resistance
resistance : scalar, unit: Ohm, defined at line 12

calc> :info mean
mean : built-in function, arity: 1
  Computes the arithmetic mean of a vector.
```

---

### 4.2 `:undo` in the REPL

**What's missing:** No way to undo a binding. `:clear` wipes everything; there's no middle ground.

**Suggested resolution:** Add `:undo` to revert the last statement (removes the binding or restores the shadowed value). Maintains a simple undo stack. Alternatively, add `:unlet x` to remove a specific binding.

---

### 4.3 Multiline Input in the REPL

**What's missing:** No mention of how multi-line expressions are entered in the REPL.

**Questions:**
- Can users type a multi-line function definition interactively?
- Is there a continuation prompt (like `...` in Python)?
- Can backslash `\` continue a line?

**Suggested resolution:** Define a continuation rule. Options: trailing `=` or operator triggers continuation; explicit `\` at end of line; or auto-detect incomplete expressions (unclosed `[`, `(`, or `if` without `else`). Show the continuation prompt in §9.

---

### 4.4 `:vars` Output Format

**What's missing:** `:vars` is listed as a REPL command but its output format is unspecified.

**Suggested resolution:** Define the format:
```
calc> :vars
  g         = 9.80665 m/s^2
  h         = function (1 param)
  readings  = vector (100 values, unit: K)
```

Show name, value summary (truncated for large vectors), unit if present, and "function" with arity for functions.

---

### 4.5 Percentage Support

**What's missing:** Percentages are natural in financial and everyday calculations. There's no `%` literal or percentage-aware arithmetic.

**Problem:** `%` is already the modulo operator.

**Options:**
- `percent` function: `percent 20` → `0.2` (too verbose)
- Postfix `pct`: `20 pct` → `0.2` (introduces a keyword)
- No special support (users write `0.20`) — acceptable for v1 but worth acknowledging

**Suggested resolution:** For v1, explicitly state that percentages are expressed as decimals (`0.20` for 20%). Consider `%` as a unit-like postfix in future versions. Document the convention in §2 (Quick Start) or §16 (Examples).

---

### 4.6 Aggregate Functions: `any` and `all`

**What's missing:** Boolean aggregation over vectors.

```
any [true, false, true]         # true
all [false, false, false]        # false
any (map (_ > 100) readings)     # are any readings over 100?
```

These are natural companions to `filter` and common in data validation.

---

### 4.7 `round` Precision Parameter

**What's missing:** `round` is listed but its signature isn't specified. Can it round to N decimal places?

```
round 3.14159                   # 3 (to nearest integer?)
round 3.14159 2                 # 3.14 (to 2 decimal places?)
```

**Suggested resolution:** `round x` rounds to nearest integer. `round x n` rounds to `n` decimal places. Same for `floor` and `ceil` — or provide separate `roundTo x n`.

---

## Tier 5 — Spec Clarity and Consistency Issues

Things that are present but could cause confusion during implementation.

---

### 5.1 Grammar Doesn't Cover Multi-Line Bodies or `if/then/else`

The grammar sketch (§20) will need updates for:
- `if/then/else` as a primary expression
- Multi-line function bodies (however they're delimited)
- `unit` definitions within function bodies (if allowed)
- Clarification on statement separators (newline vs semicolon)

---

### 5.2 `unit` Statement Interaction with Functions

**Can you define custom units inside a function body?** Inside a script loaded via `load`? The spec says units occupy a separate namespace and can't be redefined, but doesn't say where `unit` statements are valid.

**Suggested resolution:** `unit` definitions are top-level only (not inside function bodies). They are valid in scripts and the REPL. `load` of a `.calc` file can introduce unit definitions into the global unit namespace.

---

### 5.3 Semicolons as Statement Separators

**Are semicolons valid as statement separators?** The spec uses newlines everywhere, but never states whether `;` can be used for one-liners:

```
let x = 5; let y = 10; x + y
```

**Why it matters:** CLI `-e` flag evaluates a single string. Without semicolons, multi-statement `-e` usage is impossible:

```bash
calc -e "let x = 5; x^2"      # Does this work?
```

**Suggested resolution:** Allow `;` as an explicit statement separator everywhere. This is essential for `-e` usability and consistent with most REPL-based languages.

---

### 5.4 Reserved Words List

**What's missing:** No explicit list of reserved words. Implied from context: `let`, `if` (if added), `then`, `else`, `for`, `in`, `true`, `false`, `ans`, `unit`, `load`. But can a user write `let for = 5`? `let true = false`?

**Suggested resolution:** Add a "Reserved Words" section listing all keywords that cannot be used as identifiers.

---

### 5.5 Exponent Notation in Complex Literals

**What's missing:** Is `1e2+3i` valid? How is it parsed — `(1e2) + (3i)` → `100+3i`? Or `1e(2+3i)`? What about `1.5e2i`?

**Suggested resolution:** Complex literals are only `NUMBER+NUMBERi` or `NUMBERi`. Scientific notation in the real part is fine: `1.5e2+3i` → `150+3i`. Scientific notation in the imaginary coefficient is fine: `1+3e2i` → `1+300i`. Document the lexer rule.

---

## Summary Checklist

| # | Gap | Tier | Category |
|---|-----|------|----------|
| 1.1 | Conditional expressions (`if/then/else`) | 1 | Language |
| 1.2 | Multi-line function bodies | 1 | Language |
| 1.3 | Division by zero / Inf / NaN semantics | 1 | Semantics |
| 1.4 | Temperature conversion API | 1 | Units |
| 1.5 | `atan2` | 1 | Functions |
| 2.1 | Missing common math functions | 2 | Functions |
| 2.2 | Matrix inverse / `solve` | 2 | Linear algebra |
| 2.3 | Vector/matrix utilities (`length`, `zeros`, `linspace`, etc.) | 2 | Collections |
| 2.4 | `reduce` / `fold` | 2 | Collections |
| 2.5 | Sort, reverse, take, drop, unique, zip | 2 | Collections |
| 2.6 | `%` modulo semantics on negatives | 2 | Semantics |
| 2.7 | Factorial | 2 | Functions |
| 3.1 | Integer-to-float promotion rules | 3 | Semantics |
| 3.2 | Overflow / underflow behaviour | 3 | Semantics |
| 3.3 | Comparison chaining | 3 | Language |
| 3.4 | Empty vector behaviour | 3 | Semantics |
| 3.5 | Output notation modes (auto/scientific/engineering) | 3 | Output |
| 3.6 | Stdin piping behaviour | 3 | CLI |
| 3.7 | Comprehension scope and shadowing | 3 | Semantics |
| 3.8 | Function application vs. unit attachment ambiguity | 3 | Parsing |
| 3.9 | Complex numbers with units | 3 | Units |
| 4.1 | `:type` / `:info` REPL command | 4 | REPL |
| 4.2 | `:undo` or `:unlet` in REPL | 4 | REPL |
| 4.3 | Multiline REPL input | 4 | REPL |
| 4.4 | `:vars` output format | 4 | REPL |
| 4.5 | Percentage support | 4 | Language |
| 4.6 | `any` / `all` boolean aggregation | 4 | Functions |
| 4.7 | `round` precision parameter | 4 | Functions |
| 5.1 | Grammar updates for new features | 5 | Grammar |
| 5.2 | `unit` statement scoping rules | 5 | Semantics |
| 5.3 | Semicolons as statement separators | 5 | Language |
| 5.4 | Reserved words list | 5 | Language |
| 5.5 | Complex literal parsing rules | 5 | Parsing |
