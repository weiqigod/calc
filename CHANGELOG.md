# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- **JSON import: plain object, tabular, and number-array shapes with type mapping (P4-003).** Loading a `.json` file via `:load` or in-script `load "FILE"` dispatches to a new `JsonPipeline` supporting three shapes: plain object (spec §11 Shape 2) — each key maps to a binding using the §11 type rules (number→scalar/integer, array-of-numbers→vector, equal-length array-of-arrays→matrix, `{re,im}`→complex, boolean→boolean; other types skipped with a per-key warning); tabular array of uniform objects (Shape 3) — each key becomes a column vector, matching the CSV result; array of bare numbers (Shape 4) — a single vector named after the file stem. Integer-vs-float detection uses raw JSON text: the presence of `.`/`e`/`E` → `ScalarValue(IsFloat:true)`, otherwise `IntegerValue`; Int64 overflow → `ScalarValue(IsFloat:false)`. Precision is `decimal` throughout. Ragged inner arrays, mixed-type arrays, and non-`{re,im}` objects are skipped with warnings. The `:load` summary line reads `loaded N binding[s]: name (descriptor), …` (e.g. `loaded 4 bindings: gravity (scalar), readings (vector, 4 values), transform (matrix, 2×2), impedance (complex)`). A `{"vars":{…}}` root is deferred (P4-004 seam). New: `JsonPipeline`, `JsonParseResult`, `ImportedBinding` (with `Descriptor`), `DataImporter.ImportKind.Json`, `LoadResult.IsBindingLoad`, `LoadResult.SafeBindings`. (P4-003)
- **CSV robustness: header sanitization, skipped columns, duplicates, csv-parse errors (P4-002).** The `:load` pipeline now sanitizes raw CSV/TSV headers into valid calc identifiers (spaces/hyphens to underscore, non-ASCII stripped, lowercased, leading digits get `_` prefix). Non-numeric columns are silently skipped with a `skipped N non-numeric column[s]: name` advisory. Duplicate sanitized names are disambiguated with `_2`/`_3` suffixes and a duplicate-columns warning is emitted. Ragged rows (column count mismatch) raise `Error[csv-parse] at row N: expected X columns, found Y` with a delimiter hint. All advisories are appended below the `loaded N column[s]:` summary in the REPL output. An internal RFC-4180 `DelimitedTextReader` handles quoted fields, escaped `""`, embedded delimiters and newlines, BOM markers, and mixed CRLF/LF line endings. TSV (`.tsv`) files use the tab delimiter. New: `ErrorKind.CsvParse`, `HeaderSanitizer`, `DelimitedTextReader`, `CsvParseResult`, `LoadResult.SafeWarnings`. (P4-002)
- **CSV import via `:load` (P4-001).** Loading a `.csv` or `.tsv` file via the REPL's `:load` command or the in-script `load "FILE"` statement creates one named `VectorValue` binding per column. Integer columns produce `IntegerValue` elements; columns containing any decimal point produce `ScalarValue(IsFloat:true)` elements (so `21.0` renders as `21.0`, not `21`); empty or whitespace cells become `NaNValue`. The `:load` summary line now reads `loaded N column[s]: name (k values), …` instead of the script-style bindings text. Re-loading the same file clears only that file's prior bindings before merging fresh ones (spec §11 reload semantics). The spec §11 sensor_data example is verified: `:load sensor_data.csv` followed by `mean temp_celsius` prints `20.725` and `temp_celsius` prints `[20.1, 20.5, 21.0, 21.3]`. New types/modules: `CsvPipeline` (pure text→columns function), `ImportedColumn`, `DataImporter` (extension dispatch). The Core boundary is preserved via an injected import-resolver delegate. CSV robustness, error handling, non-numeric column skipping, and JSON import are deferred to P4-002/003. (P4-001)
- **JSON output for vectors and matrices, and sample scripts (P3-020).** `--format json` now serialises vectors as JSON arrays (`[1,2,3]`) and matrices as nested arrays (`[[1,2],[3,4]]`). Homogeneous-unit vectors emit a single `"unit"` key alongside the value array (`"value":[60,85,120],"unit":"km/h"`). The `-f FILE` flag runs a `.calc` script file, `--precision N` controls decimal digits, and `--show-expr` includes the source expression in each result object. New bundled sample scripts `sample/linear-algebra.calc` (det/inv/dot/cross/norm/solve) and `sample/collections.calc` (map/filter/reduce/comprehension) serve as living documentation and regression fixtures. (P3-020)
- **Unit-aware sort, filter, and comprehensions with unit predicates (P3-019).** `sort` on unit-bearing vectors normalises all elements to the first element's unit before comparison: `sort [5 m, 300 cm, 1 km]` → `[3, 5, 1000] m`; incompatible units (`sort [5 m, 3 kg]`) raise `Error[unit-mismatch]` (exit 3). List comprehensions, `filter`, `sortBy`, and `map` over unit-bearing vectors now re-attach the shared unit to each element before evaluating predicates, keys, and bodies, so unit-aware comparisons work inside higher-order functions: `filter (_ < 130 km/h) speeds` → `[120, 85, 60] km/h`; `[x for x in r if x > 320 K]` → `[350] K`; `sortBy (x -> abs (x - 100 km/h)) speeds` → `[85, 120, 60, 150, 200] km/h`. Implemented via a shared `ReattachElementUnit` helper applied at all iteration call-sites. (P3-019)
- **Unit-aware statistics and elementwise vector ops (P3-018).** `sum` and `mean` now carry units through aggregation: `sum [10 m/s, 20 m/s, 30 m/s]` → `60 m/s`; `mean [180 cm, 175 cm, 183 cm, 178 cm]` → `179 cm` (cross-unit normalisation before aggregating, integral re-tightening applied). Elementwise vector `+`/`-` on unit-bearing vectors check dimensional compatibility per the existing scalar addition rules and raise `Error[unit-mismatch]` (exit 3) on incompatible pairs (`[10 m, 20 m] + [5 s, 5 s]` → error). Scalar broadcast `+`/`-` pre-scales the scalar to the vector's unit before applying (`[10 m, 20 m] + 5 cm` → `[10.05, 20.05] m`). Scalar broadcast `*`/`/` preserve the vector's unit (`[10 m, 20 m] * 2` → `[20, 40] m`). `nansum`/`nanmean` on unit-bearing vectors preserve the unit through NaN-filtering. (P3-018)
- **Vector display with shared and normalised units (P3-017).** A `VectorValue` whose elements all carry the same (or compatible) unit now displays the unit once after the closing bracket: `[60, 85, 120] km/h` instead of per-element suffixes. Elements with compatible-but-different units (e.g. `[5 m, 300 cm]`) are normalised to the first element's unit at construction time and display as `[5, 3] m`. Incompatible element units (e.g. `[5 m, 3 kg]`) raise `Error[unit-mismatch]` (exit 3). Indexing into a unit-bearing vector re-attaches the shared unit to the scalar result (`[10 m/s, 20 m/s][0]` → `10 m/s`). Dimensionless vectors display without a unit suffix. NaN elements in a unit-bearing vector propagate as dimensionless `NaN` inside the normalised result. `first`, `last`, `min`, `max` re-attach the shared unit after element extraction. (P3-017)
- **NaN-skipping statistics `nansum`, `nanmean`, `nanmedian`, `nanstdev` and boolean aggregators `any`/`all` (P3-016).** Six new aggregate functions. `nansum [1, NaN, 3]` → `4`; `nanmean [1, NaN, 3]` → `2.0`; `nanmedian [1, NaN, 3]` → `2`; `nanstdev [1, NaN, 3]` → `≈1.41`. All four nan-variants skip NaN elements before delegating to their base implementations; all-NaN input raises `Error[empty-collection]` for `nanmean`/`nanmedian`/`nanstdev` (no non-NaN elements remain), while `nansum [NaN, NaN]` → `0` (additive identity). Error messages name the calling nan-variant, not the base function. `any v` / `all v` aggregate boolean vectors: `any [true, false, true]` → `true`; `all [true, false, true]` → `false`; empty `any []` → `false`, empty `all []` → `true`. Non-boolean elements (including integers) raise `Error[type]`. (P3-016)
- **Statistics `median`, `variance`, `stdev` (P3-015).** Three sample-statistic aggregate functions over vectors. `median v` returns the middle element of a sorted copy (mean of the two middle elements for even counts; `median [1,2,3,4,5]` → `3`, `median [1,2,3,4]` → `2.5`). `variance v` computes the sample variance (divisor n-1; `variance [1,2,3,4,5]` → `2.5`). `stdev v` is the square root of the sample variance (`stdev [1,2,3,4,5]` → `1.58113883008`). Empty vectors raise `Error[empty-collection]` (exit 3); single-element input to `variance`/`stdev` raises `Error[domain]` (n-1=0, exit 3); NaN propagates through all three. Unsorted input to `median` is sorted on a copy. (P3-015)
- **Collection ops `sort`, `unique`, `zip`, `flatten`, `contains` (P3-013).** Five dimensionless list-manipulation functions. `sort v` returns the elements in ascending order (`sort [3, 1, 4, 1, 5]` → `[1, 1, 3, 4, 5]`; `sort []` → `[]`); a NaN element raises `Error[domain]` (no defined ordering position, exit 3); unit-aware sort deferred to P3-019. `unique v` returns elements with duplicates removed, preserving first-occurrence order (`unique [1, 2, 2, 3, 3, 3]` → `[1, 2, 3]`; `unique []` → `[]`). `zip a b` pairs two equal-length vectors into an N×2 matrix (calc has no tuple type; `zip [1, 2, 3] [4, 5, 6]` → `[1, 4; 2, 5; 3, 6]`); unequal lengths raise `Error[dimension-mismatch]` (exit 3). `flatten c` row-major-flattens a vector-of-vectors or a matrix (`flatten [[1, 4], [2, 5], [3, 6]]` → `[1, 4, 2, 5, 3, 6]`). `contains v x` returns `true` / `false` based on element membership with numeric value equality (`contains [1, 2, 3] 2` → `true`, `contains [1, 2, 3] 9` → `false`). (P3-013)
- **Collection ops `length`, `first`, `last`, `reverse`, `take`, `drop` (P3-012).** Six list-manipulation functions over vectors. `length v` returns the element count (NaN elements included; matrices return total `rows×cols`). `first v` / `last v` return the first / last element of a non-empty vector; empty vectors raise `Error[empty-collection]` (exit 3). `reverse v` returns the elements in reversed order. `take n v` returns the first n elements, clamped to vector length (never over-reads). `drop n v` returns v without its first n elements, clamped (empty result when n ≥ length). Negative or fractional counts for `take`/`drop` raise `Error[domain]` (exit 3). All six ops preserve vector-level units and NaN flow-through. New error kind: `EmptyCollection`. (P3-012)
- **Construction functions `zeros`, `ones`, `identity`, `linspace` (P3-004).** `zeros n` builds a length-n zero vector (`zeros 5` → `[0, 0, 0, 0, 0]`); `ones n` builds a length-n ones vector (`ones 3` → `[1, 1, 1]`); `identity n` returns the n×n identity matrix (`identity 3` → `[1, 0, 0; 0, 1, 0; 0, 0, 1]`); `linspace a b n` produces n evenly-spaced points from a to b inclusive (`linspace 0 1 5` → `[0, 0.25, 0.5, 0.75, 1]`). Count must be a non-negative integer — fractional or negative counts raise `Error[domain]` (exit 3). Vectors over 1,000,000 elements or matrices over 1000×1000 raise `Error[overflow]` (exit 3). `linspace` endpoints re-tighten to integers when exact. (P3-004)
- **Statistics functions `sum`, `mean`, `count`, `min`, `max` (P3-014).** Five aggregate functions over vectors. `sum v` totals elements (`sum []` → `0`); `mean v` float-promotes the average (`mean []` raises `Error[empty-collection]`, exit 3); `count v` counts non-NaN elements (`count [1, NaN, 3]` → `2`); `min v` / `max v` return the smallest/largest element from a vector. Dual-arity `min a b` / `max a b` compare two scalars directly. NaN propagates through `sum` and `mean` (standard semantics); `min`/`max` propagate NaN in both argument positions. New `ErrorKind.EmptyCollection`. (P3-014)
- **Higher-order `reduce`, `zipWith`, and `sortBy` (P3-011).** `reduce (x y -> x + y) 0 [1, 2, 3, 4]` left-folds a 2-argument function over a vector starting from an initial accumulator (`reduce f init [] → init`). `zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]` combines two equal-length vectors element-by-element producing `[5, 7, 9]`; unequal lengths raise `Error[dimension-mismatch]` (exit 3). `sortBy (_ * -1) [3, 1, 4]` sorts a vector ascending by a computed key (`[4, 3, 1]`); uses LINQ `OrderBy` for stability (equal keys preserve input order). Arity-1 function to `reduce`/`zipWith` raises `Error[arity]`; non-vector argument raises `Error[type]`; NaN key raises `Error[domain]`. All three are registered as higher-order built-ins (shadowable, listed in `--help` / `:help`). New internal helpers: `EvalReduce`, `EvalZipWith`, `EvalSortBy`, `ApplyCallable2`, `SortKeyComparer`. (P3-011)
- **List comprehensions with local scope and filtering (P3-009).** `[expr for x in source]` materializes a vector from a range or vector source, with optional `if predicate` filtering and support for multiple `for` clauses (e.g. `[a + b for a in 1..3, for b in 1..a]`). Loop variables are strictly local — outer bindings are preserved after the comprehension. Multi-clause comprehensions allow inner clauses to reference outer loop variables. Non-boolean predicates raise `Error[type]` (exit 3); non-vector/non-range sources raise `Error[type]`. New AST node `Comprehension` with `ComprehensionClause` list. New keywords `for` / `in` (reserved, cannot be loop variable names). (P3-009)
- **Matrix multiply (`*`) and elementwise operators (`.* ./ .^ .+ .-`) (P3-007).** `*` on two matrices performs naive O(n³) matrix multiplication with dimensional checking (inner dimensions must agree). The five dotted operators apply elementwise to matching-shape matrices and vectors, with scalar broadcast on either side. `matrix * vector` raises `Error[dimension-mismatch]` (exit 3) — no auto-promotion. Shape mismatches on elementwise ops also raise `Error[dimension-mismatch]`. `.^` is right-associative (same precedence as `^`); `.* ./` are multiplicative; `.+ .-` are additive. Per-element semantics exactly match scalar arithmetic: NaN propagates, `./` by zero raises `Error[division-by-zero]`, integer matrices preserve exact integer type, and non-numeric elements raise `Error[type]`. (P3-007)
- **Linear algebra builtins: `det`, `inv`, `dot`, `cross`, `norm`, `solve` (P3-006).** Six O(n³) decimal Gaussian-elimination functions covering the full spec §7 linear-algebra surface. `det M` returns the determinant (float-promoted; singular matrices return `0.0`). `inv M` returns the inverse of a non-singular square matrix via Gauss-Jordan. `norm v` returns the Euclidean L2 norm (float-promoted). `dot v w` returns the dot product of two equal-length vectors. `cross v w` returns the 3-vector cross product. `solve A b` solves the linear system Ax=b by Gaussian elimination with partial pivoting (preferred over `inv(A)*b` per spec). Singular `inv`/`solve` raises `Error[singular-matrix]` (exit 3); non-square matrix raises `Error[dimension-mismatch]`; non-3-vector for `cross` raises `Error[dimension-mismatch]`. New `ErrorKind.SingularMatrix`. Parser extended with `HeadIsBuiltin` to allow bracket-as-argument in multi-argument builtin calls (`dot [v1] [v2]`). (P3-006)
- **Integer ranges `[1..5]` and step ranges `[0..2..10]` (P3-003).** The `..` operator produces inclusive integer ranges that materialize to a `VectorValue`. Two-operand form `[start..end]` defaults to step 1; three-operand form `[start..step..end]` accepts any non-zero integer step. The bare infix form `start..end` (without brackets) yields the same vector. Ascending ranges where `start > end` produce an empty `[]`; descending step ranges are supported (`[10..-2..0]` → `[10, 8, 6, 4, 2, 0]`). A zero step raises `Error[domain]` (exit 3). Ranges that would exceed 1,000,000 elements raise `Error[overflow]` (exit 3) before allocating. Float endpoints defer to `linspace` (P3-004). The REPL treats a trailing `..` as a continuation trigger. (P3-003)
- **Higher-order `map` and `filter` with lambda, underscore, and named-function arguments (P3-010).** `map f coll` applies a 1-argument callable to every element of a vector or matrix (element-wise, shape preserved for matrices); `filter pred coll` keeps only vector elements for which the predicate returns `true`. Three callable forms are supported: arrow lambda `(x -> x * 2)`, underscore shorthand `(_ * 2)`, and a named function reference `double`. Non-boolean predicate results raise `Error[type]` (exit 3); an arity-2 lambda passed to `map`/`filter` raises `Error[arity]`; a non-collection second argument raises `Error[type]`. Both built-ins are shadowable (spec §1578) and listed in `--help` / `:help`.
- **Arrow lambdas `(x -> body)` and underscore shorthand `(_ * 2)` (P3-008).** Lambda expressions can now be parsed and passed as inline-only arguments to higher-order functions (invocation deferred to P3-010). Arrow lambdas support one or more parameters: `(x -> x * 2)`, `(x y -> x + y)`. Underscore shorthand `(_ * 2)` desugars to a single-parameter lambda `(_ -> _ * 2)` where both underscores refer to the same parameter; `(_ * _)` similarly desugars as arity-1. The arrow `->` binds the entire body up to the closing `)` with standard precedence. Lambdas are **inline-only**: evaluating a standalone lambda or assigning one to a name with `let f = (x -> ...)` raises `Error[lambda-not-value]` (exit 3) with a hint to use `let f x = ...` instead; returning a lambda from a function body also raises `Error[lambda-not-value]`. New AST node: `ArrowLambda(Params, Body)`. New tokens: `Arrow` (`->`), `Underscore` (`_`). New error kind: `LambdaNotValue`. Lambda **invocation** (higher-order functions like `map`/`filter`) is deferred to P3-010.
- **Matrix literals, 2-D indexing, transpose, shape, and display (P3-005).** 2-D matrix literals `[1, 2; 3, 4]` (where `;` separates rows inside brackets) produce first-class `MatrixValue` objects stored row-major as a flat `ImmutableArray`. Matrices display as `[a, b; c, d]` (comma-space within rows, `;` between rows). 2-D postfix indexing `M[i, j]` retrieves elements (0-based, integer only). `transpose M` swaps rows and columns; `shape M` returns `[rows, cols]` as a vector; `length M` returns the total element count (`rows*cols`). Ragged matrix literals (rows of unequal length) raise `Error[dimension-mismatch]` (exit 3). Out-of-range row or column indices raise `Error[index-out-of-bounds]` (exit 3). Type mismatches (2-D index on a vector, 1-D index on a matrix, non-matrix `transpose`, non-collection `shape`/`length`) raise `Error[type]` (exit 3). `TypeName.Of` returns `"matrix"`. New `ErrorKind.DimensionMismatch`. (P3-005)
- **Vector elementwise arithmetic and scalar broadcasting (P3-002).** The `+`, `-`, `*`, and `/` operators now work on vectors: vector⊕vector is elementwise for `+` and `-` (equal-length required; mismatched lengths raise `Error[dimension-mismatch]`, exit 3); scalar⊕vector and vector⊕scalar broadcast the scalar across every element for all four operators. Division always float-promotes (`[1,2,3] / 2` → `[0.5, 1.0, 1.5]`). Non-numeric elements (boolean, string) raise `Error[type]` (exit 3). Vector⊕vector `*` and `/` are deferred (raises `Error[type]` with a hint to use `.*` / `dot`). Out-of-scope operators (`^`, `%`) on vectors raise `Error[type]` instead of crashing. (P3-002)
- **Vector literals, indexing, display, and empty-vector semantics (P3-001).** 1-D vector literals `[1, 2, 3]` and `[]` are now first-class values (`VectorValue`). Vectors display as comma-space-separated elements in square brackets. 0-based postfix indexing `v[i]` retrieves elements (`[1, 2, 3][0]` → `1`; `[1, 2, 3][2]` → `3`). An out-of-range or negative index raises `Error[index-out-of-bounds]` (exit 3). A non-integer index (e.g. `1.5`) or indexing a non-vector raises `Error[type]` (exit 3). Chained indexing `v[i][j]` parses left-associatively. Nested vector-of-vectors `[[1,2],[3,4]]` is supported. New token kinds: `LBracket`, `RBracket`, `Comma`. New AST nodes: `VectorLiteral`, `Indexing`. New `ErrorKind.IndexOutOfBounds`. New `TypeName.Of` arm returns `"vector"`. (P3-001)
- **Complex numbers with units and the `:units` REPL command (P2-012).** A `ComplexValue` can now carry a `UnitDimension`: `(3+4i) Ohm` attaches the unit to the whole number and prints parenthesized. Complex `+`/`-`/`*`/`/` combine the complex and unit channels simultaneously — addition/subtraction require compatible dimensions (`(3+4i) Ohm + (1+2i) Ohm` → `(4+6i) Ohm`; `(3+4i) Ohm + (1+2i) V` raises `Error[unit-mismatch]`), and multiplication/division combine dimensions with derived-unit normalization (`(3+4i) Ohm * (2 A)` → `(6+8i) V`). `abs` now preserves the unit (`abs((3+4i) Ohm)` → `5 Ohm`; also `abs(-5 m)` → `5 m`). The new REPL `:units` command lists built-in unit categories and any user-defined units in the `:vars` style; `:help` documents it. (P2-012)
- **`withUnit` special form for stamping a unit onto a dimensionless value (P2-011).** `withUnit UNIT VALUE` attaches the given unit to a dimensionless scalar without converting its magnitude (it asserts the value is already in that unit). Compound units normalize to their canonical derived name (`withUnit kg*m/s^2 5` → `5 N`). Applying `withUnit` to a value that already carries a unit raises `Error[already-has-unit]` (exit 3). Applying to a non-numeric value (boolean, string, complex, NaN) raises `Error[type]`. An unknown unit in the first position raises `Error[unknown-unit]`. `withUnit` is parsed as a soft keyword (special prefix form, not a builtin function): the first argument is a unit expression (same parser path as `=>`), the second is an ordinary value expression. New error kind: `AlreadyHasUnit`. (P2-011)
- **SI prefix auto-application in unit resolution (P2-007).** The unit registry now automatically splits a known SI prefix (T, G, M, k, h, da, d, c, m, µ, n, p) from unrecognized unit names and resolves the remainder as a base unit, multiplying the scale by the prefix factor (`1 kN => N` → `1000.0 N`; `10 µs => s` → `0.00001 s`; `1 nOhm => Ohm` → `0.000000001 Ohm`). Exact catalog matches always take precedence over prefix-splitting (`min` is the minute unit, not milli-`in`). The micro sign `µ` (U+00B5) is now a legal identifier character (per spec §UNIT_IDENT). Unknown prefixed names where the base is unrecognized raise `Error[unknown-unit]` (exit 3). (P2-007)
- **Custom unit definitions via the `unit` statement (P2-010).** Users can define their own units with `unit NAME = [coefficient] <unit-expr>` at the top level (e.g. `unit min2 = 60 s`, `unit myforce = kg*m/s^2`). Defined units resolve in subsequent arithmetic and `=>` conversions within the same program or REPL session. The parser registers the unit immediately so later statements in the same program can use it. Validation rejects built-in redefinitions (`Error[unit-redefinition]`, exit 3), user redefinitions (`Error[unit-redefinition]`), unknown RHS units (`Error[unknown-unit]`), and `unit` statements inside function bodies (`Error[unit-in-function-body]`, exit 3). A `unit` statement is silent (no output, does not update `ans`). Units occupy a separate namespace from value bindings. New error kinds: `UnitRedefinition` and `UnitInFunctionBody`.
- **Temperature difference units and arithmetic rules (P2-009).** `deltaC` and `deltaF` are now first-class offset-free temperature-difference units supporting multiplicative `=>` conversion (`5 deltaC => deltaF` → `9.0 deltaF`; `1 deltaC => K` → `1.0 K`). The spec §6 temperature arithmetic rules are now enforced: `absolute + difference → absolute` (`20 degC + 5 deltaC` → `25 degC`); `absolute - absolute → difference` (`25 degC - 20 degC` → `5 deltaC`; result unit is `deltaC`/`deltaF` derived from the absolute's suffix); `absolute + absolute` raises `Error[unit-mismatch]` with hint; `absolute * scalar` raises `Error[unit-mismatch]`; `difference * scalar` is allowed and returns a difference. Implemented via a new pure `TemperatureRules` static helper in `Calc.Core/Units/`. (P2-009)
- **Temperature conversion functions and offset blocking (P2-008).** Three offset-aware temperature built-ins added: `toK`, `toCelsius`, `toFahrenheit`. Each converts via the general kelvin formula `T_K = magnitude * Scale + Offset` and its inverse. Results round to 12 significant digits; whole-number results print without a decimal point (`68 degF`, not `68.0 degF`). The `=>` operator now raises `Error[unit-mismatch]` (exit 3) when the source carries a non-zero offset (absolute temperature scale: `degC`, `degF`), with a hint pointing to the three functions. `K`, `deltaC`, `deltaF` are unaffected by this block (Offset = 0). The `degC` and `degF` catalog entries now carry their true kelvin offsets (273.15 and 459.67·5/9 respectively); offset information is preserved through single-factor unit attachment.
- **Built-in unit catalog and derived-unit display normalization (P2-006).** The hand-seeded 8-entry unit registry is replaced with a complete embedded catalog covering all spec §6 categories: length (`mm`, `cm`, `m`, `km`, `inch`, `ft`, `yard`, `mile`), mass (`mg`, `g`, `kg`, `tonne`, `oz`, `lb`, `ton`), time (`ms`, `s`, `min`, `h`, `day`, `week`, `month`, `year`), temperature (`K`, `degC`, `degF`, `deltaC`, `deltaF`), volume (`mL`, `L`, `gal`, `qt`, `pt`, `cup`, `fl_oz`), speed (`mph`, `knot`), force (`N`, `lbf`, `kgf`), energy (`J`, `kJ`, `cal`, `kcal`, `Wh`, `kWh`), power (`W`, `kW`, `MW`, `hp`), pressure (`Pa`, `kPa`, `bar`, `psi`, `atm`), area (`acre`, `hectare`), data (`B`, `KB`, `MB`, `GB`, `TB`), electrical (`A`, `V`, `Ohm`, `F`, `H`), and angle (`rad`, `deg`, `grad`). The catalog lives in an embedded `units.tsv` resource (loaded via `Assembly.GetManifestResourceStream`, no filesystem I/O). A new `UnitRegistry.NormalizeDisplayName` method relabels compound results whose dimension vector and scale exactly match a registered derived unit — `1 kg * 1 m / 1 s^2` → `1.0 N`, `kg*m^2/s^2` → `J`, `kg*m^2/s^3` → `W`, `kg/(m*s^2)` → `Pa`. The explicit `=>` conversion target always takes precedence; only unnameable compound expressions are relabeled. Non-matching compounds (e.g. `kg/m^2`) keep their compound spelling. (P2-006)
- **Mixed-unit arithmetic and unit-aware comparisons (P2-005).** The `+` and `-` operators auto-convert the right operand into the left operand's unit when both share a dimension, adopting the left unit for the result (`10 m + 4 ft` → `11.2192 m`; `4 ft + 10 m` → `36.8083989501 ft`; `25 m - 4 ft` → `23.7808 m`). Conversion operators chain naturally: `(4 ft + 10 m) => inch` → `441.700787402 inch`. The ordering operators `< <= > >=` are now unit-aware: compatible unit pairs auto-convert the right operand to the left's scale before comparing (`30 cm < 0.5 m` → `true`; `1 m <= 100 cm` → `true`); incompatible dimensions (e.g. `5 m < 3 s`) raise `Error[unit-mismatch]` (exit 3); mixing a unit-bearing value with a dimensionless value in an ordering comparison also raises `Error[unit-mismatch]`. `cm` (1 cm = 0.01 m) and `inch` (1 inch = 0.0254 m = 2.54 cm exactly) are now seeded in the unit registry. **Known limitation:** `==`/`!=` on different-scale compatible units (e.g. `100 cm == 1 m`) uses bare-magnitude comparison (deferred to a follow-up slice). (P2-005)
- **Conversion operator `=>` with dimension checking (P2-004).** A new `=>` infix operator converts a unit-bearing value to a compatible target unit using the multiplicative scale ratio (`10 ft => m` → `3.048 m`, `1.8 m => ft` → `5.90551181102 ft`). Incompatible dimensions raise `Error[unit-mismatch]` with the message `cannot convert length to mass` (exit 3). An unknown target unit raises `Error[unknown-unit]` at parse time. A dimensionless source raises `Error[unit-mismatch]` (dimensionless has no convertible unit). Non-numeric sources (boolean, string, complex, NaN) raise `Error[type]`. `ft` (imperial foot, 1 ft = 0.3048 m) is now seeded in the unit registry. `UnitNaming.CategoryName` is a new public helper returning human-readable dimension names for error messages. (P2-004)
- **Variables with units and function-application-vs-unit precedence (P2-003).** Unit-bearing values bound with `let` carry their unit through evaluation (`let height = 1.8 m; height` → `1.8 m`). Variables compose in unit arithmetic (`weight / height^2` → `21.6049382716 kg/m^2`). Unit attachment is now a `minBp`-governed postfix in the Pratt loop (bp 24) so function application (bp 30) binds tighter: `f 5 m` parses as `(f 5) m`, not `f (5 m)`. `f (5 m)` still passes the unit as an argument. `sqrt 4 m` correctly yields `2 m`. `CanStartArgument` excludes known-unit identifiers so they are never consumed as function arguments. `kg` (SI mass base, Mass=1, Scale=1) seeded in `UnitRegistry`. (P2-003)
- **Unit arithmetic: dimensional checking for `+` `-` `*` `/` `^` (P2-002).** Arithmetic operators now combine `UnitDimension` vectors: `+`/`-` require equal dimensions (raising `Error[unit-mismatch]` with `[L]`/`[T]` summaries and a convert-first hint); `*`/`/` add/subtract dimension exponent vectors and produce compound display names (`m*s`, `m/s`); `^` requires a dimensionless integer exponent. Fully-cancelled dimensions collapse to a bare scalar (`10 m / 2 m → 5.0`). Scale conversion is applied automatically before `+`/`-` when same-dimension units differ in scale (`1 km + 500 m → 1.5 km`). A scalar times a unit value scales the magnitude with unit unchanged (`5 m * 3 → 15 m`). Unary negation preserves the unit (`-(5 m) → -5 m`). (P2-002)
- **Unit foundation: dimension model, registry, and unit attachment parsing (P2-001).** Number literals can now carry a postfix unit (`5 m`, `9.8 m/s^2`, `30 km/h`). The `UnitDimension` readonly record struct models SI base dimensions (Length, Mass, Time, Current, Temperature, Amount, Luminosity, Angle, Data) plus Scale, Offset, and DisplayName. `UnitRegistry` seeds four units (`m`, `km`, `s`, `h`) and provides `Resolve`, `AreDimensionsCompatible`, `ConversionFactor`, and `RegisterUnit`. The parser emits `UnitAttachment(value, UnitExpr)` AST nodes with compound unit support (`m/s^2`, `km/h`). Unit-exponent parsing (`m^2`) binds to the unit, not arithmetic power. An unknown unit name raises `Error[unknown-unit]` (exit 3) with a did-you-mean suggestion. Values display with a trailing unit suffix (`5 m`). No unit arithmetic or conversion yet (P2-002, P2-004). (P2-001)
- **REPL `:type` and `:info` inspection commands (P1-025).** `:type EXPR` evaluates an expression against the current session (without mutating bindings, `ans`, or the undo stack) and reports its runtime type (`integer`, `scalar`, `boolean`, `complex`, `string`, `NaN`, or `function (N params)`). `:info NAME` looks up a built-in function and prints its arity and description. Both commands are non-fatal on bad input: `:type` on an undefined name prints `Error[undefined]` to stderr and the REPL continues; `:info` on an unknown name prints a "not a built-in" notice. `:help` lists both commands. (P1-025)
- **Reserved-word enforcement for identifiers and bindings (P1-021).** All 13 reserved words (`let if then else for in true false ans unit load NaN`) and a bare `_` are now rejected at parse time as binding names, function names, or function parameter names, raising `Error[reserved-word]` (exit 3). Shadowing a built-in function name (e.g. `let sin x = x`) is allowed but emits `Warning[shadow]` to stderr without affecting the exit code. A new `CalcWarning` record type and `Warnings` field on `RunResult`/`SessionResult` provide a non-fatal warning channel. (P1-021)
- **String literals with equality-only semantics (P1-017).** Double-quoted string literals (`"hello"`) are now a first-class value type (`StringValue`). Strings print unquoted in text mode. Only `==` and `!=` are supported; arithmetic (`+`, `-`, `*`, `/`) and ordering comparisons (`<`, `>`, `<=`, `>=`) raise `Error[type]` (exit code 3). Strings can be bound with `let`, returned from conditionals, and held by `ans`. Cross-type equality (string vs number/bool/complex) also raises `Error[type]`. Unterminated string literals raise `Error[parse]` (exit code 2).
- **`NaN` literal with IEEE propagation and comparison semantics (P1-015).** `NaN` is a first-class keyword that evaluates to `NaNValue`. Any arithmetic involving `NaN` returns `NaN` (propagation). Equality follows IEEE rules: `NaN == NaN` is `false`, `NaN != NaN` is `true`. All ordering comparisons against `NaN` (`<`, `>`, `<=`, `>=`) return `false`. `NaN` flows through `let` bindings. Assigning `let NaN = …` raises `Error[reserved-word]`.
- **`factorial`, `nCr`, `nPr` combinatorics builtins (P1-012).** `factorial n` computes n! exactly on `decimal` (overflow at 28!); `nCr n r` and `nPr n r` use incremental binomial arithmetic to maximize the representable range. Non-integer or negative arguments raise `Error[domain]`; results exceeding the `decimal` range raise `Error[overflow]`. `nCr`/`nPr` with `r > n` return 0 per spec convention. Results fitting `long` are returned as exact integers; larger values promote to integer-origin scalars.
- **REPL `:load`/`:reload`/`:watch`/`:unwatch`/`:reset` for `.calc` scripts (P1-026).**
  Scripts can be loaded into the REPL session with `:load path/to/file.calc`, which
  merges all bindings and prints `loaded N bindings: name1, name2, ...`. `:reload`
  clears the previous load's bindings and re-executes the file. `:watch` starts a
  file-system watcher that re-runs the script on any change (press `:unwatch` to stop).
  `:reset` clears all user bindings and re-runs the loaded/watched file for a clean
  slate. Syntax or runtime errors mid-file are shown inline (`K of N bindings loaded
  (stopped at first error)`) without crashing the REPL. Missing files print
  `Error[file-not-found]`; circular loads are detected and raise `Error[circular-load]`.
  Thread safety enforced via session lock shared between REPL main thread and the
  file-watcher debounce callback. `IDisposable` correctly propagated through
  `ScriptCommands → ReplEngine`.
- **REPL commands `:quit`, `:help`, `:vars`, `:clear`, `:undo` (P1-024).**
  REPL meta-commands are now dispatched before evaluation. `:quit` exits the loop
  cleanly (exit code 0). `:help` lists available commands and the current feature
  surface. `:vars` lists user-defined bindings in `name = summary` format (functions
  show `function (N param[s])`, `ans` is excluded). `:clear` removes all bindings
  and `ans` (the operation is undoable). `:undo` reverts the last state-changing
  submission or `:clear`, restoring the prior environment via immutable reference
  snapshots at zero copy cost. Unknown `:command` lines print an error and the REPL
  continues. All seven task behaviors are covered at unit, loop, and real-binary
  integration level.
- **REPL multiline continuation for incomplete input (P1-023).** Lines ending
  with an unclosed `(`, a `let f x =` header, `if … then` without `else`, a
  trailing operator, or an explicit `\` switch the prompt to `....>` and
  accumulate further lines until the buffer is a complete program. A blank line
  at `....>` cancels expression-continuation and returns the main prompt; a blank
  line after an indented function body submits it. The whole accumulation is
  evaluated as one unit and stored as a single history entry. Implemented as a
  pure `InputCompleteness` classifier in `Calc.Core` (zero I/O, unit-testable)
  plus a `ReadUnit` loop in `ReplEngine`.
- **Numeric edge cases: division-by-zero, integer overflow promotion, float overflow, `0^0` (P1-016).**
  `1/0` and `0/0` raise `Error[division-by-zero]` at the operator span with a hint (exit 3).
  Integer arithmetic that overflows `long` silently promotes to `ScalarValue` (decimal) and
  switches to scientific notation when the magnitude exceeds 12 digits (`9223372036854775807 + 1`
  → `9.22337e18`). Float literals and arithmetic that exceed the decimal range raise
  `Error[overflow]` (exit 3); out-of-range literals (`1e308`) are lexed as a `ScalarOverflow`
  sentinel and faulted at evaluation time. `0^0` returns `1` (standard convention). Division
  always produces a float that retains its decimal point (`7/1` → `7.0`, `5/2` → `2.5`).
- **Complex number literals, complex arithmetic, and complex promotion (P1-014).**
  `3+4i` and `5i` lex as a single `Complex` token (no whitespace around `+`/`-`);
  `3 + 4i` lexes as integer + purely-imaginary and evaluates identically via
  real→complex promotion. `ComplexValue(Real, Imaginary)` is the new runtime type.
  Complex arithmetic (`+`, `-`, `*`, `/`) promotes real/integer operands to `a+0i`.
  Display collapses a zero-imaginary complex to its real part (`3+0i` prints `3`;
  `0+5i` prints `0+5i`). `abs (3+4i)` returns the magnitude `5`. `sqrt -1` and
  `(-1) ^ 0.5` return `0+1i` (complex promotion, replacing the old domain error).
  `4 ^ 0.5` now returns `2` (fixes silent truncation-to-integer latent bug in `Power`).
  The `i` suffix is only consumed when not followed by an identifier character
  (`3in` → `Integer(3)` + identifier `in`).
- **Scientific notation + hex/binary integer literals (P1-013).** `1.23e-4` → `0.000123`; `1.5e2` → `150` (whole-valued scientific produces `IntegerValue`); `0xFF`/`0xff` (case-insensitive hex) → `255`; `0b1010` → `10`. All three forms participate in arithmetic as integers/scalars. Malformed literals (`0xG1`, `0b102`, `1e`, `1e+`) raise `Error[parse]` with column span and exit 2. Introduces `TokenKind.Float` for clean kind-driven parser dispatch; replaces fragile `Lexeme.Contains('.')` sniff.
- **Multi-argument math builtins (P1-011).** `atan2 y x` — quadrant-correct
  arctangent in radians; `hypot x y` — overflow-safe √(x²+y²); `clamp x lo hi` —
  bounds x to [lo, hi] (Domain error if lo > hi); `lerp a b t` — linear
  interpolation a + t×(b−a) on decimal (exact); `gcd a b` and `lcm a b` — integer
  GCD and LCM (Domain error on non-integer args; Overflow on lcm overflow); `rem a b`
  — Euclidean remainder, always non-negative and distinct from `%` floored-modulo
  (`rem -7 3 = 2`; DivisionByZero on b = 0). Binary and Ternary adapter helpers
  added to `BuiltinFunctions` to enforce arity before dispatching.
- **Trig, inverse-trig, exp/log/ln/log10, and round (P1-010).** `sin`, `cos`, `tan`,
  `asin`, `acos`, `atan` operate in radians; `exp`, `ln` use natural base; `log` and
  `log10` are base-10. `round x` rounds to the nearest integer with round-half-even
  (banker's rounding); `round x n` rounds to `n` decimal places (0 ≤ n ≤ 28).
  Domain violations (`ln 0`, `log -1`, `asin 2`) raise `Error[domain]` (exit 3).
  `tan(pi/4)` produces `1.0` (float per spec §8); `log 1000` and `ln(exp 3)` produce
  `3` (integer). Variadic dispatch added to `BuiltinFunctions.Apply` to support
  the optional second argument of `round`.
- **Logical operators `&&`, `||`, `!` with short-circuit (P1-008).** `&&`
  (logical-and) and `||` (logical-or) are infix operators that bind looser than
  comparisons and tighter than `if/then/else`; `!` is a prefix logical-not sharing
  the unary slot with `-`. Evaluation short-circuits: `false && (1 / 0 == 0)` →
  `false` and `true || (1 / 0 == 0)` → `true` without ever evaluating the
  division. Operands must be booleans — `1 && true` and `!5` raise `Error[type]`
  (exit 3). `1 < 2 && 2 < 3` is the idiomatic replacement for the unsupported
  comparison chain `1 < 2 < 3`.
- **Stdin piping as script, exit codes 0/2/3 (P1-027).** When `calc` is invoked
  with no arguments and stdin is not a terminal (a pipe, `<file`, or heredoc), the
  whole stream is evaluated as one script in a single shared scope — equivalent to
  `-f -` semantics (spec section 3). Examples: `echo "sqrt(144)" | calc` prints `12`;
  `printf 'let x = 5\nx^2\n' | calc` prints `25`. Exit codes: 0 success,
  2 parse error, 3 runtime error. The `--repl` flag continues to force interactive
  mode even when stdin is piped. Help text documents the stdin path and exit codes.
  This closes the `cli_core` capability for Phase 1.
- **Nested local functions and call-site error reporting in bodies (P1-020).**
  Multi-line (and inline) function bodies may now contain nested `let g y = …`
  definitions alongside local `let` bindings. A nested function is scoped to the
  body — callable from the return expression and from later body statements, but
  invisible outside the enclosing function. Example:
  `calc -e $'let f x =\n    let g y = y + 1\n    g x\nf 4'` → `5`. When an error
  is raised inside a body (e.g. division by zero), the error message now includes a
  call-site line `in function 'f', called at line N` (spec §13), between the error
  description and the hint. The `ans` reserved-name guard is enforced for both
  local lets and nested function definitions inside bodies.
- **Multi-line indented function bodies (P1-019).** Function bodies may now span
  multiple indented lines. The lexer emits `INDENT`/`DEDENT` tokens on indentation
  changes (Python-style off-side rule): blank and comment-only lines are transparent
  to the indentation stack; EOF flushes all pending DEDENTs; mixed tabs and spaces
  in a leading indentation run raise `Error[parse]` (exit 2). The parser accepts a
  single level of indented body after `let name params =`: local `let` bindings may
  appear as indented lines before the return expression. Example:
  `calc -e $'let f x =\n    let y = x * 2\n    y + 1\nf 5'` → `11`.
- **Single-line user-defined functions (P1-018).** `let f x y = x + y` defines a
  function captured as an immutable closure over the defining environment. Call it
  as `f 2 3` (space-separated multi-arg) or `g(4)` (parenthesised single-arg);
  multi-argument applications accumulate left-associatively. Function bodies may
  contain local `let` bindings (`let f x = let y = x * 2; y + 1; f 5` → `11`);
  locals are scoped and do not leak. Conditionals work in bodies
  (`let myabs x = if x < 0 then -x else x; myabs -7` → `7`). A bare function
  reference (zero arguments) raises `Error[arity]` (exit 3). Recursion is
  intentionally unsupported — the closure captures the environment before the
  function's own name is bound, so a self-reference raises `Error[undefined]`.
- **Comparison and equality operators (P1-007).** `calc -e` now evaluates all
  six relational operators: `<`, `<=`, `>`, `>=`, `==`, `!=`. Results are
  `BooleanValue` (`true`/`false`). Comparison operators bind tighter than
  equality (`2 < 3 == true` → `true`). Integers and floats compare by value
  (`5 == 5.0` → `true`). Comparison chaining (`1 < 2 < 3`) is unsupported and
  raises `Error[type]` (exit 3) with a hint to use `a < b && b < c` instead.
  Comparisons compose with `if`/`then`/`else` (`if 3 < 5 then 1 else 0` → `1`).
- **Interactive REPL loop with history (P1-022).** `calc --repl` (or bare `calc`
  at a terminal) opens an interactive read-eval-print loop: evaluates expressions
  against a persistent session (so `let` bindings and `ans` survive line to line),
  prints bare-expression results, and catches errors without exiting. Prompt is
  `calc(rad, p=12)> `; EOF (Ctrl-D or piped end-of-input) exits cleanly with code 0.
  Input history is persisted to `$XDG_STATE_HOME/calc/history` (XDG fallback:
  `~/.local/state/calc/history`); only non-blank lines are saved. Piped sessions
  (`printf '2 + 3\nans * 10\n' | calc --repl`) work correctly for scripted use.
- **Constants and core unary math builtins (P1-009).** `calc -e` now evaluates
  the four mathematical constants (`pi` → `3.14159265359`, `tau` → `6.28318530718`,
  `e` → `2.71828182846`, `phi` → `1.61803398875`) and six unary functions:
  `sqrt`, `cbrt`, `abs`, `sign`, `floor`, `ceil`. Function application is
  space-separated (`sqrt 49` → `7`) or parenthesised (`sqrt(49)` → `7`);
  application binds tighter than all operators (`sqrt 49 * 2` → `14`). Negative
  arguments work without parentheses (`abs -42` → `42`). `sqrt` of a negative
  raises `Error[domain]` (exit 3); undefined names in function position raise
  `Error[undefined]` (exit 3). User `let` bindings shadow constants
  (`let pi = 3; pi` → `3`). Decimal literals (e.g. `3.7`) are now parsed.
- **`if`/`then`/`else` conditionals and `true`/`false` literals (P1-006).**
  `calc -e` now evaluates conditional expressions: `if true then 1 else 2` → `1`,
  `if false then 10 else 20` → `20`. Conditionals are expressions and chain via
  nested `else if` (`if false then 1 else if true then 2 else 3` → `2`). The
  condition must be a boolean (`if 1 then 2 else 3` → `Error[type]`, exit 3);
  both branches are mandatory (`if true then 1` → `Error[parse]`, exit 2). Only
  the taken branch is evaluated. Minimal `true`/`false` boolean literals
  (`BooleanValue`) are included so the conditional is runnable on its own;
  comparison and logical operators that also produce booleans arrive in
  P1-007/008. Arithmetic on booleans (`true + 1`, `-true`) raises `Error[type]`
  rather than crashing.
- **`ans` holds the last bare-expression result (P1-005).** `calc -e` now
  automatically tracks the most recently evaluated bare expression in the
  reserved name `ans`: `2 + 3; ans * 10` → `5` then `50`. `let` bindings do
  not update `ans`. Referencing `ans` before any bare expression prints
  `Error[undefined]` (exit 3). Attempting to rebind `ans` via `let ans = …`
  prints `Error[reserved-word]` (exit 3). `ans` carries any value type
  (`IntegerValue`, `ScalarValue`, etc.) and tracks the most recent result
  across sequential bare expressions.
- **`let` bindings with immutable environment/scope (P1-004).** `calc -e` now
  supports F#-style single-line value bindings: `let x = 5; x ^ 2` → `25`.
  Bindings are silent (no output line), later bindings shadow earlier ones
  (`let x = 1; let x = 100; x` → `100`), and the RHS sees the prior environment
  before the new binding is applied (`let x = 1; let x = x + 1; x` → `2`).
  Bindings may reference earlier bindings (`let a = 2; let b = a + 3; b` → `5`).
  Referencing an unbound name prints `Error[undefined]` on stderr and exits 3;
  close-but-wrong names get a did-you-mean suggestion (Levenshtein ≤ 2). The
  immutable `CalcEnvironment` record is snapshot-able — the substrate `:undo`,
  `ans`, and the REPL will build on.
- **Statement separators and `#` comments (P1-003).** `calc -e` now evaluates
  programs with multiple statements: separate them with `;` or a newline and
  each result prints on its own line (`1 + 1; 2 + 2; 3 + 3` → `2`, `4`, `6`).
  Trailing and redundant separators (`2+2;`, `;;2+2;;`) are tolerated. `#`
  starts a line comment to end-of-line (`5 # note` → `5`); a comment-only
  program prints nothing and exits 0. `\r\n` line endings are handled (single
  separator). This establishes the statement loop for future `let`/`if`/function
  slices.
- **Power, floored modulo, and unary minus (P1-002).** `calc -e` now evaluates
  `^` (right-associative exponentiation: `2 ^ 3 ^ 2` → `512`), `%` (floored
  modulo, result takes the sign of the divisor: `-7 % 3` → `2`), and prefix
  unary `-` (`-2^2` → `-4`, `(-2)^2` → `4`). Negative exponents yield a float
  (`5 ^ -1` → `0.2`). Modulo by zero raises `Error[division-by-zero]` on stderr
  with exit code 3. Full arithmetic precedence: power binds tightest, then unary
  minus, then `* / %` (left-assoc), then `+ -`.
- **Arithmetic via `calc -e` (P1-001).** First vertical slice: the .NET 10 /
  C# 14 solution scaffold (`Calc.Core` → `Calc.IO` → `Calc.Repl` → `Calc.Cli`,
  building the single `calc` binary) plus end-to-end additive/multiplicative
  arithmetic. `calc -e "<expr>"` evaluates `+ - * /` with correct precedence,
  parentheses, and left-associativity; integers stay exact and promote to
  decimal on overflow, while division always yields a decimal (`5 / 2` → `2.5`).
  Parse errors render as `Error[parse] at col N: …` on stderr with exit code 2;
  `--help`/`-h`/no-args print help advertising `-e`. Spec examples are locked as
  golden tests and the real binary is covered by integration tests.
- Development workflow harness: task-managed lifecycle (`/plan` → `/execute` →
  `/review` → `/improve` → `/verify`, plus `/backlog`, `/pipeline`, `/status`,
  `/spec`, `/test`, `/commit`), TDD discipline, vertical-slice philosophy, and
  the `management/` task system. Adapted for .NET 10 / C# 14.
