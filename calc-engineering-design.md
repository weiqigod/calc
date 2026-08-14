# calc — Engineering Design Document

**Version:** 1.0-draft
**Status:** Draft
**Updated:** 2026-03-03
**Target Platform:** .NET 10 / C# 14
**Companion:** calc-unified-spec.md (product specification)

---

## 0. Relationship to the Product Specification

This document is the engineering companion to `calc-unified-spec.md`. The product spec defines *what* calc does — syntax, semantics, behaviour, examples. This document defines *how* to build it — data structures, algorithms, module boundaries, parser strategy, and the hard implementation decisions that need to be made before writing code rather than discovered mid-implementation.

Every section here references the corresponding product spec section (§N). If this document and the product spec disagree, the product spec is authoritative for behaviour; this document is authoritative for implementation strategy.

---

## 1. Architecture Overview

### High-Level Pipeline

```
Source text
    │
    ▼
┌─────────┐     ┌─────────┐     ┌───────────┐     ┌───────────┐
│  Lexer   │────▶│  Parser │────▶│ Evaluator │────▶│ Formatter │
│ (tokens) │     │  (AST)  │     │ (values)  │     │  (output) │
└─────────┘     └─────────┘     └───────────┘     └───────────┘
                                      │
                                      ▼
                                ┌───────────┐
                                │Environment│
                                │  (scope)  │
                                └───────────┘
```

Every expression flows through four stages: lexing, parsing, evaluation, and formatting. The environment (scope chain) is shared state that persists across statements within a session (REPL or script).

### Module Boundaries

```
Calc.sln
├── src/
│   ├── Calc.Core/               # Language core — no I/O dependencies
│   │   ├── Lexer/               # Tokenizer
│   │   ├── Parser/              # AST construction
│   │   ├── Ast/                 # AST node types
│   │   ├── Types/               # Value types, units, dimensions
│   │   ├── Evaluation/          # Tree-walking evaluator
│   │   ├── Units/               # Unit registry, dimensional analysis
│   │   ├── Functions/           # Built-in function registry
│   │   └── Errors/              # Error types and formatting
│   │
│   ├── Calc.IO/                 # File I/O, data import
│   │   ├── CsvPipeline.cs
│   │   ├── JsonPipeline.cs
│   │   └── ScriptLoader.cs
│   │
│   ├── Calc.Repl/               # REPL infrastructure
│   │   ├── ReplEngine.cs
│   │   ├── LineEditor.cs        # Readline-style input with history
│   │   ├── TabCompleter.cs
│   │   └── Commands.cs          # :help, :vars, :load, etc.
│   │
│   └── Calc.Cli/                # Entry point, CLI argument parsing
│       └── Program.cs
│
├── tests/
│   ├── Calc.Core.Tests/         # Unit tests for lexer, parser, evaluator
│   ├── Calc.IO.Tests/           # Data import tests
│   ├── Calc.Integration.Tests/  # End-to-end CLI and REPL tests
│   └── Calc.Golden.Tests/       # Golden file tests (spec examples)
│
└── docs/
    ├── calc-unified-spec.md
    └── calc-engineering-design.md
```

### Dependency Flow

```
Calc.Cli → Calc.Repl → Calc.IO → Calc.Core
```

`Calc.Core` has zero dependencies on I/O, console, or file system. This is critical: the evaluator must be testable in isolation, and the core must be embeddable in contexts beyond the CLI (editor plugins, WASM, etc.).

---

## 2. Type System and Internal Representations

### 2.1 CalcValue — The Universal Value Type

Every runtime value in calc is represented as a `CalcValue`. This is the central type in the system and must be designed carefully — every operator, function, and conversion bottlenecks through it.

```csharp
// CalcValue is an immutable discriminated union.
// Using C# records with a sealed base gives pattern matching + immutability.

public abstract record CalcValue
{
    // Every value optionally carries a unit dimension
    public UnitDimension? Unit { get; init; }
}

public sealed record ScalarValue(decimal Value) : CalcValue;
public sealed record IntegerValue(long Value) : CalcValue;
public sealed record BooleanValue(bool Value) : CalcValue;
public sealed record ComplexValue(decimal Real, decimal Imaginary) : CalcValue;
public sealed record VectorValue(ImmutableArray<CalcValue> Elements) : CalcValue;
public sealed record MatrixValue(ImmutableArray<ImmutableArray<CalcValue>> Rows) : CalcValue;
public sealed record NaNValue() : CalcValue;  // singleton with unit propagation
public sealed record StringValue(string Value) : CalcValue;  // display-only; see spec §12 "String Literals"
```

**Key design decisions:**

1. **`decimal` as the primary numeric type.** The spec targets engineers and scientists who expect `0.1 + 0.2 == 0.3`. `decimal` provides 28-29 significant digits and avoids binary floating-point surprises. When `--float64` is enabled, the evaluator switches to a parallel `double`-based path for performance with large matrices.

2. **`IntegerValue` is separate from `ScalarValue`.** Integers and decimals are distinct at the value level so that operations like `factorial`, `gcd`, `nCr` can enforce integer arguments without guessing. Division always promotes to `ScalarValue` (product spec §12).

3. **`NaNValue` is a distinct variant,** not `decimal.NaN` (which doesn't exist). NaN carries a unit and propagates through operations per IEEE 754 semantics (spec §12). Implementing it as a separate variant makes propagation logic explicit in every operator.

4. **Immutability everywhere.** `CalcValue` is an immutable record hierarchy. `VectorValue` uses `ImmutableArray<T>`. This eliminates aliasing bugs and makes the environment (scope) trivially safe to snapshot for `:undo`.

5. **Unit is on the base class.** Every value can carry a unit. This avoids wrapper types like `ValueWithUnit<T>` and keeps operator dispatch simple. A `null` unit means dimensionless.

### 2.2 UnitDimension — Dimensional Representation

Units are represented internally as dimension vectors over the SI base dimensions, plus a scale factor and offset:

```csharp
public readonly record struct UnitDimension(
    // SI base dimension exponents
    int Length,       // L  (meters)
    int Mass,         // M  (kilograms)
    int Time,         // T  (seconds)
    int Current,      // I  (amperes)
    int Temperature,  // Θ  (kelvin)
    int Amount,       // N  (moles — reserved for future)
    int Luminosity,   // J  (candelas — reserved for future)
    int Angle,        // pseudo-dimension for rad/deg tracking
    int Data,         // pseudo-dimension for bytes

    // Scale factor: how many base-unit-equivalents this unit represents
    // e.g., km → scale = 1000 (relative to meter)
    decimal Scale,

    // Offset (for absolute temperature scales only)
    // e.g., degC → offset = 273.15 (degC + 273.15 = K)
    decimal Offset,

    // Display name for output formatting
    string? DisplayName
);
```

**Dimension vector arithmetic:**

| Operation | Dimensions | Scale |
|-----------|-----------|-------|
| `a * b` | `dim_a + dim_b` | `scale_a * scale_b` |
| `a / b` | `dim_a - dim_b` | `scale_a / scale_b` |
| `a ^ n` | `dim_a * n` | `scale_a ^ n` |
| `a + b` | must match (`dim_a == dim_b`) | convert to common, keep left |
| `a => target` | must match dimensions | `value * (scale_src / scale_tgt)` |

**Temperature special case:** When `Offset != 0` (degC, degF), the `=>` operator is blocked. Only `toK`, `toCelsius`, `toFahrenheit` handle offset conversions. The `deltaC`/`deltaF` units have `Offset = 0` but the same scale as their absolute counterparts, enabling `=>` conversion. See §6 of the product spec.

### 2.3 Unit Registry

```csharp
public class UnitRegistry
{
    // Built-in units, keyed by name
    private readonly Dictionary<string, UnitDimension> _builtins;

    // User-defined units (from `unit N = kg*m/s^2`)
    private readonly Dictionary<string, UnitDimension> _userDefined;

    // SI prefix multipliers
    private static readonly (string prefix, decimal factor)[] SIPrefixes = [
        ("T", 1e12m), ("G", 1e9m), ("M", 1e6m), ("k", 1e3m),
        ("h", 1e2m), ("da", 1e1m), ("d", 1e-1m), ("c", 1e-2m),
        ("m", 1e-3m), ("µ", 1e-6m), ("n", 1e-9m), ("p", 1e-12m),
    ];

    // Resolve a unit name, trying: exact match → prefix + base → error
    public UnitDimension? Resolve(string name);

    // Check dimension compatibility for addition/comparison
    public bool AreDimensionsCompatible(UnitDimension a, UnitDimension b);

    // Compute conversion factor between compatible units
    public decimal ConversionFactor(UnitDimension from, UnitDimension to);

    // Register a user-defined unit
    public void RegisterUnit(string name, UnitDimension dimension);
}
```

**SI prefix resolution algorithm:**

1. Look up the full name in builtins + user-defined
2. If not found, try stripping each SI prefix from longest to shortest
3. If the remainder matches a known unit, create a new dimension with adjusted scale
4. Special case: `m` (meters) must not match `mm` as prefix `m` + unit `m` — instead resolve `mm` as prefix `m` (milli) + unit `m`. The prefix table is tried from longest prefix first to handle this correctly.
5. Cache resolved compound names for performance

**Ambiguity safeguard:** Some unit names could collide with SI-prefixed versions (e.g., `min` could be milli-inches). Resolution: built-in exact matches always win over prefix decomposition. This is documented in the unit registry setup.

### 2.4 AST Node Types

```csharp
public abstract record Expr
{
    // Source location for error reporting
    public SourceSpan Span { get; init; }
}

// Literals
public sealed record NumberLiteral(decimal Value, bool IsInteger) : Expr;
public sealed record BoolLiteral(bool Value) : Expr;
public sealed record ComplexLiteral(decimal Real, decimal Imaginary) : Expr;
public sealed record NaNLiteral() : Expr;

// Identifiers and binding
public sealed record Identifier(string Name) : Expr;
public sealed record LetBinding(string Name, ImmutableArray<string> Params, Expr Body) : Expr;

// Operators
public sealed record BinaryOp(Expr Left, BinaryOperator Op, Expr Right) : Expr;
public sealed record UnaryOp(UnaryOperator Op, Expr Operand) : Expr;

// Unit attachment and conversion
public sealed record UnitAttachment(Expr Value, UnitExpr Unit) : Expr;
public sealed record UnitConversion(Expr Value, UnitExpr TargetUnit) : Expr;

// Unit expressions (the right-hand side of `=>` or post-value unit)
public sealed record UnitExpr(ImmutableArray<UnitFactor> Factors) : Expr;
public sealed record UnitFactor(string Name, int Exponent);

// Functions and lambdas
public sealed record FunctionCall(string Name, ImmutableArray<Expr> Args) : Expr;
public sealed record ApplicationChain(Expr Function, ImmutableArray<Expr> Args) : Expr;
public sealed record ArrowLambda(ImmutableArray<string> Params, Expr Body) : Expr;
public sealed record UnderscoreLambda(Expr Body) : Expr;  // desugared to ArrowLambda in parser

// Conditionals
public sealed record IfThenElse(Expr Condition, Expr ThenBranch, Expr ElseBranch) : Expr;

// Collections
public sealed record VectorLiteral(ImmutableArray<Expr> Elements) : Expr;
public sealed record MatrixLiteral(ImmutableArray<ImmutableArray<Expr>> Rows) : Expr;
public sealed record RangeLiteral(Expr Start, Expr? Step, Expr End) : Expr;
public sealed record Indexing(Expr Collection, ImmutableArray<Expr> Indices) : Expr;

// Comprehensions
public sealed record Comprehension(
    Expr Body,
    ImmutableArray<ComprehensionClause> Clauses,
    Expr? Filter
) : Expr;
public sealed record ComprehensionClause(string Variable, Expr Iterable);

// Statements
public sealed record UnitDefinition(string Name, UnitExpr Definition) : Expr;
public sealed record LoadStatement(string Path) : Expr;
public sealed record WithUnitExpr(UnitExpr Unit, Expr Value) : Expr;  // withUnit is a special form, not a regular function call
public sealed record ReplCommand(string Command, string Arguments) : Expr;
public sealed record StatementBlock(ImmutableArray<Expr> Statements) : Expr;

// Source location tracking
public readonly record struct SourceSpan(int Line, int Column, int Length, string? FileName);

public enum BinaryOperator
{
    Add, Sub, Mul, Div, Mod, Pow,
    ElemAdd, ElemSub, ElemMul, ElemDiv, ElemPow,  // .+ .- .* ./ .^
    Eq, Neq, Lt, Lte, Gt, Gte,
    And, Or,
    Semicolon,  // statement sequencing
}

public enum UnaryOperator { Negate, Not }
```

**Key AST design decisions:**

1. **`UnitAttachment` is a separate node from `BinaryOp`.** Unit attachment (`5 m`) is not multiplication — it has different precedence, different semantics (attaching a dimension), and different error modes. Keeping it distinct avoids special-casing in the evaluator.

2. **`ApplicationChain` handles multi-argument function calls.** `f x y` parses as `ApplicationChain(Identifier("f"), [Identifier("x"), Identifier("y")])`, not as nested binary applications. This simplifies arity checking without introducing partial application.

3. **`UnderscoreLambda` is desugared to `ArrowLambda` during parsing.** The parser rewrites `(_ * 2)` into `ArrowLambda(["_arg"], BinaryOp(Identifier("_arg"), Mul, NumberLiteral(2)))`. The evaluator never sees underscore lambdas.

4. **Every node carries a `SourceSpan`.** Error messages need precise locations (spec §13). The span is set during parsing and propagated through to the evaluator.

---

## 3. Lexer Design

### 3.1 Token Types

```csharp
public enum TokenKind
{
    // Literals
    Integer,          // 123, 0xFF, 0b1010
    Float,            // 1.23, 1.23e-4
    ComplexSuffix,    // the `i` in `3+4i` — see complex literal parsing
    Boolean,          // true, false
    String,           // "path/to/file" (only in load statements)
    NaN,              // NaN

    // Identifiers and keywords
    Identifier,       // variable/function/unit names
    Let, If, Then, Else, For, In, Unit, Load,  // keywords

    // Operators
    Plus, Minus, Star, Slash, Percent, Caret,
    DotPlus, DotMinus, DotStar, DotSlash, DotCaret,
    Eq, Neq, Lt, Lte, Gt, Gte,
    And, Or, Not,
    Arrow,            // ->
    FatArrow,         // =>
    DotDot,           // ..
    Semicolon,

    // Delimiters
    LParen, RParen,
    LBracket, RBracket,
    Comma,
    Equals,           // = (assignment, not comparison)

    // Whitespace handling
    Newline,          // significant for statement separation
    Indent,           // increased indentation (multi-line bodies)
    Dedent,           // decreased indentation

    // Special
    Colon,            // REPL commands
    Hash,             // comments
    Underscore,       // _ (lambda placeholder)
    Eof,
}

public readonly record struct Token(
    TokenKind Kind,
    string Lexeme,
    SourceSpan Span,
    // For numeric tokens, pre-parsed value avoids reparsing
    object? Value  // decimal for Float, long for Integer, etc.
);
```

### 3.2 Lexer Strategy

The lexer operates in a single pass over the source text using `ReadOnlySpan<char>` for zero-allocation scanning of the common path. It produces a stream of `Token` values.

**Key lexer challenges and solutions:**

**Challenge 1: Complex literal parsing (spec §12)**

`3+4i` must lex as a single complex literal, not as `3 + 4 * i`. The lexer handles this:

1. After lexing a number, peek ahead for `+` or `-` followed by a number followed by `i`
2. If found and there is NO whitespace around the `+`/`-`, treat the entire sequence as a complex literal
3. With whitespace: `3 + 4i` → three tokens: `Integer(3)`, `Plus`, `ComplexLiteral(0, 4)` where `4i` is a purely-imaginary literal
4. Without whitespace: `3+4i` → one token: `ComplexLiteral(3, 4)`

This whitespace sensitivity is localized to the lexer and does not leak into the parser.

**Challenge 2: Indentation tracking for multi-line bodies (spec §8)**

The lexer maintains an indentation stack. At the start of each line:

1. Count leading whitespace (spaces only; tabs are a lexer error with a hint to use spaces)
2. Compare to the current indentation level
3. If greater: push new level, emit `Indent` token
4. If equal: continue (normal statement boundary via `Newline`)
5. If lesser: pop levels until matching, emit one `Dedent` per popped level
6. At EOF: emit `Dedent` for all remaining levels

This mirrors Python's indentation algorithm. The `Indent`/`Dedent` tokens allow the parser to handle multi-line function bodies without any awareness of whitespace.

**Indentation context awareness:** Indent/Dedent tracking is only active after a `let ... =` at the end of a line (function definition that expects a body). Inside brackets `[]` and parentheses `()`, indentation is ignored (continuation is implicit). This prevents false multi-line detection in expressions like:

```
let matrix = [
    1, 2, 3;
    4, 5, 6    # indentation here is cosmetic, not structural
]
```

**Challenge 3: The `_` token**

A bare `_` is the lambda placeholder. But `_` within identifiers (`my_var`) is part of the identifier. The lexer handles this:

- If `_` is followed by an alphanumeric character or another `_`: lex as part of an identifier
- If `_` is standalone (preceded and followed by non-identifier characters): lex as `Underscore` token

**Challenge 4: Differentiating `-` contexts**

The `-` character can be:
- Subtraction: `5 - 3`
- Unary negation: `-5`
- Part of scientific notation: `1.23e-4`
- Part of a complex literal: `3-4i`

The lexer resolves this by context:
- Inside a number being lexed (after `e`/`E`): part of the number
- After a complex literal start: part of complex parsing
- Otherwise: emit as `Minus` token; the parser distinguishes unary vs binary by position

### 3.3 Lexer Performance Notes

- Use `ReadOnlySpan<char>` for scanning; avoid allocating strings for single-character tokens
- Intern identifier strings (small fixed set of keywords + user identifiers)
- Pre-parse numeric values during lexing to avoid double-parsing
- The lexer should be streamable (yield tokens via `IEnumerable<Token>`) for REPL responsiveness, but also support batch mode (lex entire file into `Token[]`) for throughput

---

## 4. Parser Design

### 4.1 Strategy: Pratt Parser (Top-Down Operator Precedence)

The grammar in the product spec (§20) has 12 precedence levels, right-associative power and lambda operators, and context-sensitive constructs (unit attachment, function application). A **Pratt parser** (also called "precedence climbing") is the ideal fit:

- Each precedence level maps to a binding power integer
- Left-associative operators: left binding power = right binding power
- Right-associative operators: right binding power = left binding power - 1
- Prefix operators (unary `-`, `!`) have a dedicated null denotation
- The parser is a single recursive function with a `minBindingPower` parameter
- Before recursive parsing begins, a linear token preflight rejects delimiter nesting
  deeper than 512 levels. This keeps adversarial but line-length-valid input from
  overflowing the host stack and turns it into a modeled parse error.

This is dramatically simpler than a recursive descent parser with 12+ mutual recursion levels, and handles precedence changes (future versions) by adjusting a table rather than restructuring code.

### 4.2 Binding Power Table

Derived from the product spec §5 precedence table. Higher numbers bind tighter:

```csharp
public static class BindingPower
{
    // (Left binding power, Right binding power)
    // For left-associative: left == right
    // For right-associative: right < left

    public const int LambdaArrow    = (2, 1);   // -> (right-assoc, level 12)
    public const int Conversion     = (4, 4);   // => (left-assoc, level 11)
    public const int IfThenElse     = (6, 5);   // if/then/else (right-assoc, level 10)
    public const int Or             = (8, 8);   // || (level 9)
    public const int And            = (10, 10);  // && (level 8)
    public const int Equality       = (12, 12);  // == != (level 7)
    public const int Comparison     = (14, 14);  // < <= > >= (level 7)
    public const int Addition       = (16, 16);  // + - .+ .- (level 6)
    public const int Multiplication = (18, 18);  // * / % .* ./ (level 5)
    public const int Power          = (22, 21);  // ^ .^ (right-assoc, level 4)
    public const int UnitAttach     = (24, 24);  // postfix unit (level 3)
    public const int Indexing       = (26, 26);  // [] (level 2)
    public const int Application    = (28, 28);  // f x (level 1 — tightest)
    public const int Unary          = 20;        // prefix - ! (between mult and power)
}
```

**Note on binding powers:** The actual integer values don't matter — only their relative ordering. Using even numbers with gaps allows inserting new levels later without renumbering.

### 4.3 Core Parse Loop

```csharp
public Expr ParseExpr(int minBp = 0)
{
    // 1. Parse the left-hand side (null denotation)
    var left = ParseNud();

    // 2. While the next token has sufficient binding power, extend
    while (true)
    {
        var (lbp, rbp) = GetInfixBindingPower(Peek());
        if (lbp < minBp) break;

        var op = Advance();
        var right = ParseExpr(rbp);
        left = MakeInfix(left, op, right);
    }

    return left;
}
```

### 4.4 Null Denotation (Prefix / Atom Parsing)

The "nud" (null denotation) handles tokens that start an expression:

```
ParseNud() → match current token:
    Integer/Float    → parse number, check for unit attachment
    ComplexLiteral   → ComplexLiteral node
    Boolean          → BoolLiteral node
    NaN              → NaNLiteral node
    Identifier       → Identifier node (function application handled as infix)
    Minus            → UnaryOp(Negate, ParseExpr(UNARY_BP))
    Not              → UnaryOp(Not, ParseExpr(UNARY_BP))
    LParen           → parse grouped expr OR lambda
    LBracket         → parse vector/matrix/range/comprehension
    If               → parse if/then/else
    Let              → parse let binding
    Unit             → parse unit definition
    Load             → parse load statement
    Colon            → parse REPL command
    Underscore       → mark: we're inside an underscore lambda body
```

### 4.5 Hard Parsing Problems

**Problem 1: Function application vs. unit attachment**

`f 5 m` could mean `(f 5) m` (call f with 5, attach unit m) or `f (5 m)` (call f with 5 meters). The product spec (§12) resolves this: function application (level 1) binds tighter than unit attachment (level 3), so `f 5 m` → `(f 5) m`.

Implementation: After parsing a primary expression, if the next token is an identifier that could be a function or a unit, the parser must decide. Strategy:

1. **During application parsing:** After parsing `f`, attempt to parse arguments. An argument is any primary expression. When we encounter an identifier, check: is it known as a function? If so, treat as the start of a new application. Is it known only as a unit? Treat as unit attachment on the previous result.
2. **Fallback for unknown names:** If the identifier is not yet defined (forward reference), treat it as unit attachment if it follows a numeric value, otherwise as a function argument.
3. **Explicit parentheses always win:** `f (5 m)` is unambiguous — the parenthesized expression is parsed as a unit-attached value before being passed to `f`.

This is the single most complex parse decision in the grammar. The implementation should include thorough comments and golden tests covering all ambiguous cases.

**Problem 2: Parenthesized lambda vs. grouped expression**

`(x -> x * 2)` is a lambda, but `(x + 2)` is a grouped expression. When we see `(`, we don't know which case it is until we see `->`.

Strategy: Parse optimistically as an expression. If we encounter `->` at the right precedence level within unmatched parentheses, backtrack and reparse as a lambda. In practice, this backtracking is cheap because the look-ahead required is small.

More efficient alternative (preferred): After `(`, peek at the token sequence. If we see `IDENT ... ->` with no operators between `(` and `->` other than identifiers, it's a lambda. Otherwise, it's a grouped expression. This is a finite look-ahead decision.

```
After '(':
  If next tokens match:  IDENT { IDENT } '->'  →  parse as ArrowLambda
  If next token is '_':  →  parse as UnderscoreLambda body
  Else:  →  parse as grouped expression, expect ')'
```

**Problem 3: Vector vs. matrix vs. range vs. comprehension**

After `[`, the content could be:
- Empty vector: `[]`
- Vector: `[1, 2, 3]`
- Matrix: `[1,2; 3,4]`
- Range: `[1..5]` or `[0..2..10]`
- Comprehension: `[x^2 for x in 1..5]`

Strategy: Parse the first expression. Then decide based on what follows:

```
After '[':
  If ']':  →  empty vector []
  Parse first expression.
  If '..':  →  parse as range (check for step range)
  If 'for':  →  parse as comprehension
  If ',':  →  continue parsing; if we later see ';', it's a matrix, otherwise vector
  If ';':  →  matrix (first row was a single element)
  If ']':  →  single-element vector
```

**Problem 4: Negative numbers vs. subtraction**

`let x = -5` should parse as `LetBinding("x", [], UnaryOp(Negate, NumberLiteral(5)))`, not as subtraction. The Pratt parser handles this naturally: unary minus has binding power between multiplication and power (bp=20), and is parsed in the nud position (when no left-hand expression exists).

**Problem 5: Multi-line body detection**

When parsing a `let` binding:

1. Parse `let name {params} =`
2. Check if the next token is `Indent` (emitted by the lexer when the next line is indented)
3. If `Indent`: parse a block of statements until `Dedent`, taking the last expression as the return value
4. If no `Indent`: parse a single expression as the body

This is clean because the lexer has already resolved indentation into tokens.

**Problem 6: Parenthesized multi-argument calls vs. grouped expression / lambda forms (P1-030)**

`f(2, 3)` must call `f` with two arguments, `f(2 + 3)` must call `f` with the single value 5, and a standalone `(2 + 3)` (no preceding callee) is grouping — all three begin with the same `(`.

Strategy: the ambiguity is resolved not in the `(` null-denotation handler but at the application call site. The existing juxtaposition loop already fires for an applicable callee (an `IDENT` or an in-progress application chain) followed by `(`. When that happens, look ahead — bracket-depth-aware, without consuming tokens — for a comma at depth 1 before the matching `)`. If found, parse a comma-separated argument list and fold each argument into the same left-nested application chain the space-separated form produces: `f(a, b, c) ≡ f a b c ≡ App(App(App(f, a), b), c)`. This is pure sugar: no new AST node, no evaluator change, so arity checking (there is no partial application — spec §1) and error-span anchoring are identical to the space-separated form.

If there is no top-level comma, control falls through unchanged to the existing single-argument path: `(` is parsed as an ordinary atom — grouped expression, arrow lambda, or underscore lambda. None of the three can contain a top-level comma (there is no comma operator in the language), so this lookahead never misfires against either lambda form, and a parenthesized comma list with no preceding callee (`(2, 3)`) is never reachable through this path — it remains a parse error, since the grammar has no tuple type.

```
After an applicable callee, when Current is '(':
  Scan ahead (bracket-depth-aware, non-consuming) for a top-level ',' before the matching ')'.
  If found:  →  parse a comma-separated argument list; fold into the application chain (P1-030)
  Else:      →  unchanged: '(' is parsed as the existing grouped-expression / lambda atom
```

### 4.6 Full Grammar in PEG Notation

The following is a precise, mechanically implementable grammar. It replaces the sketch in product spec §20 with a formal PEG grammar annotated with binding powers for the Pratt parser sections.

```peg
# Top-level
Program      ← Statement ((NEWLINE / ';') Statement)* EOF
Statement    ← ReplCmd / UnitDef / LoadStmt / LetBind / Expr

# Statements
ReplCmd      ← ':' IDENT RestOfLine
UnitDef      ← 'unit' IDENT '=' Coefficient? UnitExpr
Coefficient  ← ConstantExpr
# ConstantExpr is a constant-foldable, dimensionless value expression beginning
# with NUMBER or '('; it is folded by the evaluator against built-in constants.
LoadStmt     ← 'load' STRING
LetBind      ← 'let' IDENT IDENT* '=' Body
Body         ← INDENT (Statement NEWLINE)* Expr DEDENT    # multi-line
             / Expr                                         # single-line

# Expressions (Pratt parser with binding powers)
# The Pratt parser handles all precedence levels.
# Listed here for reference; implemented via binding power table.
Expr         ← PrattParse(minBp=0)

# Atoms (null denotation)
Atom         ← NUMBER UnitExpr?       # number with optional unit
             / COMPLEX                  # complex literal
             / BOOLEAN
             / STRING
             / 'NaN'
             / WithUnit
             / IDENT
             / '(' LambdaOrGroup ')'
             / '[' CollectionInner ']'
             / IfExpr
             / '-' Atom                 # unary negate (bp=20)
             / '!' Atom                 # unary not (bp=20)

WithUnit     ← 'withUnit' UnitExpr Expr
# The first operand is parsed as a unit expression, not a value lookup.

# Lambda or grouped expression
LambdaOrGroup ← IDENT+ '->' Expr       # arrow lambda
              / '_' BodyWithUnderscore  # underscore lambda
              / Expr                    # grouped expression

# Parenthesized call-argument list (P1-030) — sugar for multi-argument application, not a
# tuple (the grammar has no tuple type). Selected only when a top-level comma is
# present (bracket-depth-aware lookahead) inside the '(' immediately following an
# applicable callee (IDENT or in-progress application chain); a comma-free '(' Expr ')'
# in the same position is the ordinary LambdaOrGroup case above (g(4), sqrt(49)
# unchanged).
CallArgs      ← '(' Expr (',' Expr)* ')'   # f(a, b, c) ≡ f a b c ≡ App(App(App(f,a),b),c)

# Collection disambiguation
CollectionInner ← ε                                    # empty vector: []
                / Expr '..' Expr                       # range: [a..b]
                / Expr '..' Expr '..' Expr             # step range: [a..s..b]
                / Expr 'for' IDENT 'in' Expr
                    (',' 'for' IDENT 'in' Expr)*
                    ('if' Expr)?                       # comprehension
                / ExprList (';' ExprList)*             # vector or matrix

ExprList     ← Expr (',' Expr)*

# If expression (bp = 6/5, right-associative)
IfExpr       ← 'if' Expr 'then' Expr 'else' Expr

# Infix operators (left denotation, handled by Pratt loop)
# Listed by binding power (highest = tightest):
#   bp 28: function application (juxtaposition, or '(' CallArgs ')' — P1-030)
#   bp 26: indexing [i]
#   bp 24: unit attachment (postfix)
#   bp 22/21: ^ .^ (right-assoc)
#   bp 18: * / % .* ./
#   bp 16: + - .+ .-
#   bp 14: < <= > >=
#   bp 12: == !=
#   bp 10: &&
#   bp 8:  ||
#   bp 6/5: if/then/else (right-assoc)
#   bp 4:  => (conversion)
#   bp 2/1: -> (lambda arrow, right-assoc)

# Unit expressions (right side of '=>' and postfix on numbers)
UnitExpr     ← UnitFactor (('*' / '/') UnitFactor)*
UnitFactor   ← UnitAtom / '(' UnitExpr ')'
UnitAtom     ← UNIT_IDENT ('^' INTEGER)?

# Tokens
NUMBER       ← INTEGER / FLOAT
INTEGER      ← [0-9]+ / '0x' [0-9a-fA-F]+ / '0b' [01]+
FLOAT        ← [0-9]+ '.' [0-9]+ ([eE] [+-]? [0-9]+)?
             / [0-9]+ [eE] [+-]? [0-9]+
COMPLEX      ← NUMBER [+-] NUMBER 'i'    # no whitespace around +/-
             / NUMBER 'i'                  # purely imaginary
BOOLEAN      ← 'true' / 'false'
STRING       ← '"' [^"]* '"'
IDENT        ← [a-zA-Z_] [a-zA-Z0-9_]*   # not a keyword
UNIT_IDENT   ← [a-zA-Z_µ] [a-zA-Z0-9_µ]* # value identifiers plus the micro sign

# Whitespace
NEWLINE      ← '\n' / '\r\n'
INDENT       ← (emitted by lexer when indentation increases)
DEDENT       ← (emitted by lexer when indentation decreases)
COMMENT      ← '#' [^\n]* (discarded by lexer)
```

### 4.7 Parser Error Recovery

In REPL mode, after a parse error:

1. Report the error with span information
2. Skip to the next `Newline` or `Eof`
3. Reset parser state and continue accepting input

In batch mode with `--continue`:

1. Report the error
2. Skip to the next statement boundary (newline at column 0, or `;`)
3. Continue parsing subsequent statements

Without `--continue`, batch mode fails fast on the first error.

---

## 5. Evaluation Model

### 5.1 Tree-Walking Evaluator

The evaluator is a straightforward recursive tree-walker over the AST. This is the right choice for calc:

- Calc scripts are typically short (tens to hundreds of lines)
- The bottleneck is numeric computation and unit checking, not interpretation overhead
- A tree-walker is simple to implement, debug, and extend
- Compilation to bytecode can be added later if profiling shows need

```csharp
public class Evaluator
{
    private readonly Environment _globalEnv;
    private readonly UnitRegistry _units;
    private readonly BuiltinRegistry _builtins;
    private readonly EvalOptions _options;  // precision, angle mode, strict, etc.

    public CalcValue Evaluate(Expr expr, Environment env)
    {
        return expr switch
        {
            NumberLiteral n => EvalNumber(n),
            BoolLiteral b => new BooleanValue(b.Value),
            ComplexLiteral c => new ComplexValue(c.Real, c.Imaginary),
            Identifier id => env.Lookup(id.Name, id.Span),
            LetBinding let_ => EvalLet(let_, env),
            BinaryOp bin => EvalBinary(bin, env),
            UnaryOp un => EvalUnary(un, env),
            UnitAttachment ua => EvalUnitAttach(ua, env),
            UnitConversion uc => EvalUnitConvert(uc, env),
            IfThenElse ite => EvalIf(ite, env),
            ApplicationChain app => EvalApplication(app, env),
            ArrowLambda _ => throw new CalcError(ErrorKind.LambdaNotValue, ...),
            VectorLiteral vec => EvalVector(vec, env),
            // ... etc.
        };
    }
}
```

### 5.2 Environment (Scope Chain)

```csharp
public class Environment
{
    private readonly Dictionary<string, CalcValue> _bindings;
    private readonly Dictionary<string, UserFunction> _functions;
    private readonly Environment? _parent;

    // For :undo support — snapshot before each top-level statement
    private readonly Stack<EnvironmentSnapshot> _history;

    public CalcValue Lookup(string name, SourceSpan span)
    {
        if (_bindings.TryGetValue(name, out var val)) return val;
        if (_parent != null) return _parent.Lookup(name, span);
        throw new CalcError(ErrorKind.Undefined, span, $"undefined variable '{name}'",
            hint: DidYouMean(name));
    }

    public void Bind(string name, CalcValue value)
    {
        // Shadowing: just overwrite in current scope
        // Warn if shadowing a built-in function name
        _bindings[name] = value;
    }

    public Environment CreateChild()
    {
        return new Environment(parent: this);
    }
}

public record UserFunction(
    string Name,
    ImmutableArray<string> Parameters,
    Expr Body,
    Environment ClosureEnv  // captured at definition time
);
```

**Scoping rules:**

1. **Top-level REPL/script scope:** Global environment. Bindings persist across statements.
2. **Function bodies:** Child scope of the definition environment. Parameters and local `let` bindings live here. They do not leak to the parent scope (spec §8).
3. **Comprehensions:** Child scope of the current environment. The loop variable is local (spec §12).
4. **Lambda bodies:** Closures over the lexical environment at the call site. Since lambdas are inline-only and cannot be stored, the closure environment is always the current evaluation scope.

**`:undo` implementation:** Before each top-level statement, snapshot the current environment (shallow copy of the binding dictionary). `:undo` pops the last snapshot. Immutable `CalcValue` types make this safe — no deep copying needed.

### 5.3 Operator Dispatch

Arithmetic operators must handle mixed types. The dispatch order:

```
Evaluate BinaryOp(left, op, right):
    1. Evaluate left and right to CalcValues
    2. If either is NaN: propagate NaN (with unit from non-NaN side)
    3. Type dispatch:
       - (Integer, Integer) for +, -, *, %, ^: integer arithmetic, check overflow → promote to Scalar
       - (Integer, Integer) for /: always promote to Scalar, decimal division
       - (Scalar, Scalar): decimal arithmetic
       - (Complex, Complex): complex arithmetic
       - (Integer, Scalar) or (Scalar, Integer): promote integer to Scalar
       - (any, Complex) or (Complex, any): promote to Complex
       - (Vector, Vector) for +, -, .*, ./, .^: elementwise
       - (Matrix, Matrix) for *: matrix multiply
       - (Matrix, Matrix) for .*, ./, .^: elementwise
       - (Vector/Matrix, Scalar) for *, /: scalar broadcast
    4. Unit checking (for +, -): dimensions must match; convert right to left's units
    5. Unit computation (for *, /): combine dimension vectors
    6. Unit checking (for ^): exponent must be dimensionless; result dimensions = base dimensions * exponent
```

### 5.4 Function Evaluation

```
Evaluate ApplicationChain(funcExpr, args):
    1. Resolve funcExpr to a function (builtin or user-defined)
    2. Check arity: args.Length must match expected parameter count
    3. For user-defined functions:
       a. Create child environment from the function's closure env
       b. Bind parameters to evaluated argument values
       c. Evaluate the function body in the child environment
       d. Return the body's result
    4. For built-in functions:
       a. Evaluate all arguments
       b. Dispatch to the built-in implementation
       c. Return the result
    5. For higher-order built-ins (map, filter, reduce, etc.):
       a. One argument must be an ArrowLambda or a function name
       b. If it's a lambda: DON'T evaluate it as a value (lambdas aren't values)
          Instead, the higher-order function receives the AST node and evaluates
          it for each element
       c. If it's a function name: look up the UserFunction/BuiltinFunction
          and call it for each element
```

**Lambda evaluation detail:** Since lambdas are not values (spec §8a), they cannot be evaluated by the normal `Evaluate` dispatch. Instead, higher-order functions like `map` receive the lambda AST node directly. The implementation:

```csharp
// In the evaluator, when evaluating map/filter/reduce:
private CalcValue EvalMap(Expr lambdaExpr, CalcValue collection, Environment env)
{
    var vector = ExpectVector(collection);
    var lambda = ExpectLambda(lambdaExpr);  // ArrowLambda or function name

    var results = new CalcValue[vector.Elements.Length];
    for (int i = 0; i < vector.Elements.Length; i++)
    {
        var childEnv = env.CreateChild();
        childEnv.Bind(lambda.Params[0], vector.Elements[i]);
        results[i] = Evaluate(lambda.Body, childEnv);
    }

    return new VectorValue(results.ToImmutableArray());
}
```

### 5.5 Unit Conversion Evaluation

```
Evaluate UnitConversion(valueExpr, targetUnitExpr):
    1. Evaluate valueExpr → CalcValue with source unit
    2. Resolve targetUnitExpr → UnitDimension
    3. Check: source has offset (absolute temperature)?
       → Error: use toK/toCelsius/toFahrenheit instead
    4. Check: source and target have same dimension vector?
       → If not: Error[unit-mismatch]
    5. Compute: result = value * (source.Scale / target.Scale)
    6. Return result with target unit's display name
```

### 5.6 Temperature Function Evaluation

```
toK(value):
    If value.Unit is degC:  return (value + 273.15) K
    If value.Unit is degF:  return ((value - 32) * 5/9 + 273.15) K
    If value.Unit is K:     return value (identity)
    Else: Error[unit-mismatch]: expected temperature unit

toCelsius(value):
    If value.Unit is K:     return (value - 273.15) degC
    If value.Unit is degF:  return ((value - 32) * 5/9) degC
    If value.Unit is degC:  return value (identity)
    Else: Error[unit-mismatch]: expected temperature unit

toFahrenheit(value):
    If value.Unit is K:     return ((value - 273.15) * 9/5 + 32) degF
    If value.Unit is degC:  return (value * 9/5 + 32) degF
    If value.Unit is degF:  return value (identity)
    Else: Error[unit-mismatch]: expected temperature unit
```

---

## 6. Unit System Internals

### 6.1 Built-in Unit Database

The unit database is initialized at startup with all units from spec §6. Each unit is defined by its dimension vector and scale factor relative to the SI base unit for that dimension.

```csharp
// Example entries (abbreviated)
registry.Register("m",    new(Length: 1, Scale: 1m));
registry.Register("km",   new(Length: 1, Scale: 1000m));
registry.Register("ft",   new(Length: 1, Scale: 0.3048m));
registry.Register("inch", new(Length: 1, Scale: 0.0254m));
registry.Register("mile", new(Length: 1, Scale: 1609.344m));

registry.Register("kg",   new(Mass: 1, Scale: 1m));
registry.Register("g",    new(Mass: 1, Scale: 0.001m));
registry.Register("lb",   new(Mass: 1, Scale: 0.45359237m));

registry.Register("s",    new(Time: 1, Scale: 1m));
registry.Register("min",  new(Time: 1, Scale: 60m));
registry.Register("h",    new(Time: 1, Scale: 3600m));

// Derived units
registry.Register("N",    new(Length: 1, Mass: 1, Time: -2, Scale: 1m));
registry.Register("J",    new(Length: 2, Mass: 1, Time: -2, Scale: 1m));
registry.Register("W",    new(Length: 2, Mass: 1, Time: -3, Scale: 1m));
registry.Register("Pa",   new(Length: -1, Mass: 1, Time: -2, Scale: 1m));

// Temperature (absolute — offset scales)
registry.Register("K",    new(Temperature: 1, Scale: 1m, Offset: 0m));
registry.Register("degC", new(Temperature: 1, Scale: 1m, Offset: 273.15m));
registry.Register("degF", new(Temperature: 1, Scale: 5m/9m, Offset: 255.3722m));

// Temperature (difference — no offset, safe for =>)
registry.Register("deltaC", new(Temperature: 1, Scale: 1m, Offset: 0m));
registry.Register("deltaF", new(Temperature: 1, Scale: 5m/9m, Offset: 0m));

// Angle (pseudo-dimension)
registry.Register("rad",  new(Angle: 1, Scale: 1m));
registry.Register("deg",  new(Angle: 1, Scale: decimal.Pi / 180m));
registry.Register("grad", new(Angle: 1, Scale: decimal.Pi / 200m));

// Data
registry.Register("B",    new(Data: 1, Scale: 1m));
registry.Register("KB",   new(Data: 1, Scale: 1024m));
registry.Register("MB",   new(Data: 1, Scale: 1048576m));
// ... etc.
```

### 6.2 Unit Normalization Algorithm

When combining units through arithmetic, the result must be normalized to a canonical form for display:

```
Normalize(UnitDimension dim):
    1. If dim matches a known named unit exactly (dimension vector + scale): use that name
       e.g., {L:2, M:1, T:-2, Scale:1} → "J" (joules)
    2. If not, construct a compound name from base dimensions:
       - Collect positive exponent dimensions → numerator
       - Collect negative exponent dimensions → denominator
       - Format as "kg*m^2/s^3" (using conventional names)
    3. Choose the most "natural" unit scale:
       - If the user started with km, prefer km over m for display
       - Track the display preference through operations
```

**Display name propagation:** When the user writes `10 km * 5 h`, the result is `50 km*h`. The display name tracks the user's original unit choices. When converting via `=>`, the target unit's display name is used.

### 6.3 Compound Unit Parsing

The parser for unit expressions (right-hand side of `=>` and postfix on numbers):

```
UnitExpr → UnitAtom (('*' | '/') UnitAtom)*
UnitAtom → IDENT ('^' INTEGER)?
```

Each `UnitAtom` is resolved through the registry. The compound dimension is computed by multiplying/dividing the dimension vectors of each atom.

Example: `kg*m/s^2` → `{Mass: 1} * {Length: 1} / {Time: 2}` → `{Mass: 1, Length: 1, Time: -2}` which matches the Newton (`N`).

### 6.4 User-Defined Unit Validation

When processing `unit N = kg*m/s^2`:

1. Parse the right-hand side as a `UnitExpr`
2. Resolve each component to its dimension vector
3. Compute the resulting dimension vector
4. Register the name `N` with this dimension
5. Error if `N` is already a built-in unit name
6. Error if `N` is already user-defined (no redefinition)

---

## 7. Error System

### 7.1 Error Types

```csharp
public enum ErrorKind
{
    Parse,
    Runtime,
    UnitMismatch,
    Undefined,
    Arity,
    UnknownUnit,
    Timeout,
    FileNotFound,
    UnsupportedFormat,
    CsvParse,
    JsonParse,
    AlreadyHasUnit,
    LambdaNotValue,
    DivisionByZero,
    Overflow,
    Domain,
    EmptyCollection,
    ReservedWord,
    SingularMatrix,
}

public class CalcError : Exception
{
    public ErrorKind Kind { get; }
    public SourceSpan Span { get; }
    public string? Hint { get; }

    // For did-you-mean suggestions
    public string? Suggestion { get; }
}
```

### 7.2 Error Formatting

Errors are rendered to match the format in spec §13:

```
Error[{kind}] at line {line}, col {col}: {message}
  {context line with caret}
  hint: {hint}
```

For REPL (single-line input), the format is:

```
Error[{kind}] at col {col}: {expression}
  {details}
  hint: {hint}
```

### 7.3 Did-You-Mean Suggestions

When an identifier is undefined (`ErrorKind.Undefined` or `ErrorKind.UnknownUnit`), compute the Levenshtein distance to all known names and suggest the closest match if the distance is ≤ 2:

```csharp
private string? DidYouMean(string name, IEnumerable<string> candidates)
{
    return candidates
        .Select(c => (name: c, dist: LevenshteinDistance(name, c)))
        .Where(x => x.dist <= 2)
        .OrderBy(x => x.dist)
        .Select(x => x.name)
        .FirstOrDefault();
}
```

---

## 8. REPL Architecture

### 8.1 Line Editor

The REPL needs readline-like functionality. Options:

1. **ReadLine library (NuGet):** `ReadLine` or `Spectre.Console` for basic line editing, history, and tab completion. Recommended for Phase 1 — don't reinvent this.
2. **Custom implementation:** Only if the above libraries don't support the continuation prompt (`....>`) cleanly.

### 8.2 REPL Loop

```csharp
public async Task RunRepl()
{
    while (true)
    {
        var input = ReadInput();  // handles continuation, multiline
        if (input is null) break;  // EOF / :quit

        try
        {
            var tokens = _lexer.Tokenize(input);
            var ast = _parser.Parse(tokens);

            // Snapshot environment before evaluation (for :undo)
            _env.Snapshot();

            var result = _evaluator.Evaluate(ast, _env);

            if (result is not null && ast is not LetBinding)
            {
                _env.Bind("ans", result);
                Console.WriteLine(_formatter.Format(result));
            }
        }
        catch (CalcError e)
        {
            Console.Error.WriteLine(_errorFormatter.Format(e));
            // Don't crash — continue accepting input
        }
    }
}
```

### 8.3 Multiline Detection

The REPL detects incomplete expressions by checking for:

1. Unmatched `(` or `[` brackets
2. Trailing `=` on a `let` binding (expects body)
3. `if` without matching `else`
4. Trailing operator (`+`, `*`, `&&`, etc.)
5. Explicit continuation: trailing `\`

When detected, switch to continuation prompt (`....>`) and accumulate lines until the expression is complete or the user sends a blank line to cancel.

### 8.4 Tab Completion

The tab completer searches, in order:

1. REPL commands (`:help`, `:vars`, etc.)
2. Built-in function names
3. User-defined function and variable names
4. Unit names
5. File paths (after `:load` or `:watch`)

### 8.5 :watch Implementation

`:watch FILE` uses `FileSystemWatcher` to monitor the file:

```csharp
private void StartWatch(string path)
{
    _watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!)
    {
        Filter = Path.GetFileName(path),
        NotifyFilter = NotifyFilters.LastWrite
    };

    _watcher.Changed += (_, _) =>
    {
        // Debounce (editors often write multiple times)
        Thread.Sleep(100);
        ReloadFile(path);
    };

    _watcher.EnableRaisingEvents = true;
}
```

---

## 9. Data Import Implementation

### 9.1 CSV Pipeline

```csharp
public class CsvPipeline
{
    public Dictionary<string, CalcValue> Process(string path)
    {
        var lines = File.ReadAllLines(path);
        var delimiter = path.EndsWith(".tsv") ? '\t' : ',';

        // 1. Parse header row
        var headers = ParseRow(lines[0], delimiter);
        var sanitized = headers.Select(SanitizeHeader).ToArray();

        // 2. Parse data rows into column-major arrays
        var columns = new List<decimal?>[headers.Length];
        for (int i = 0; i < headers.Length; i++)
            columns[i] = new List<decimal?>();

        for (int row = 1; row < lines.Length; row++)
        {
            var cells = ParseRow(lines[row], delimiter);
            if (cells.Length != headers.Length)
                throw new CalcError(ErrorKind.CsvParse, ...);

            for (int col = 0; col < cells.Length; col++)
            {
                if (string.IsNullOrWhiteSpace(cells[col]))
                    columns[col].Add(null);  // NaN
                else if (decimal.TryParse(cells[col], out var val))
                    columns[col].Add(val);
                else
                    columns[col].Add(null);  // non-numeric → mark column
            }
        }

        // 3. Build named vector bindings (skip non-numeric columns)
        var result = new Dictionary<string, CalcValue>();
        for (int col = 0; col < headers.Length; col++)
        {
            if (IsNumericColumn(columns[col]))
            {
                var elements = columns[col]
                    .Select(v => v.HasValue
                        ? (CalcValue)new ScalarValue(v.Value)
                        : new NaNValue())
                    .ToImmutableArray();
                result[sanitized[col]] = new VectorValue(elements);
            }
            else
            {
                // Warn: skipped non-numeric column
            }
        }

        return result;
    }

    private string SanitizeHeader(string raw)
    {
        // Spaces/hyphens → underscores
        // Strip non-ASCII
        // Leading digit → prepend underscore
        var sb = new StringBuilder();
        foreach (var ch in raw)
        {
            if (ch == ' ' || ch == '-') sb.Append('_');
            else if (char.IsAsciiLetterOrDigit(ch) || ch == '_') sb.Append(ch);
        }
        var result = sb.ToString();
        if (result.Length > 0 && char.IsDigit(result[0]))
            result = "_" + result;
        return result;
    }
}
```

### 9.2 JSON Pipeline

The JSON pipeline uses `System.Text.Json` and dispatches on the four shapes defined in spec §11:

```csharp
public Dictionary<string, CalcValue> Process(string path)
{
    var doc = JsonDocument.Parse(File.ReadAllText(path));
    var root = doc.RootElement;

    return root.ValueKind switch
    {
        JsonValueKind.Object when root.TryGetProperty("vars", out var vars)
            => ProcessVarsFormat(vars),      // Shape 1: { "vars": { ... } }
        JsonValueKind.Object
            => ProcessPlainObject(root),     // Shape 2: { key: value, ... }
        JsonValueKind.Array when IsTabularArray(root)
            => ProcessTabularArray(root),    // Shape 3: [{ k: v }, { k: v }, ...]
        JsonValueKind.Array
            => ProcessNumberArray(root, path), // Shape 4: [1, 2, 3, ...]
        _ => throw new CalcError(ErrorKind.JsonParse, ...)
    };
}
```

---

## 10. Output Formatting

### 10.1 Number Formatting

```csharp
public string FormatNumber(decimal value, int precision, NotationMode mode)
{
    return mode switch
    {
        NotationMode.Auto => FormatAuto(value, precision),
        NotationMode.Scientific => FormatScientific(value, precision),
        NotationMode.Engineering => FormatEngineering(value, precision),
    };
}

private string FormatAuto(decimal value, int precision)
{
    var abs = Math.Abs(value);
    if (abs == 0) return "0";

    var magnitude = (int)Math.Floor(Math.Log10((double)abs));

    // Switch to scientific when too large or too small
    if (magnitude >= precision || magnitude < -4)
        return FormatScientific(value, precision);

    // Fixed notation with significant digits
    var decimalPlaces = Math.Max(0, precision - magnitude - 1);
    return value.ToString($"F{decimalPlaces}");
}
```

### 10.2 JSON Output

```csharp
public JsonObject FormatResult(CalcValue value, string? expr)
{
    var obj = new JsonObject();
    if (expr != null) obj["expr"] = expr;

    switch (value)
    {
        case ScalarValue s:
            obj["value"] = s.Value;
            break;
        case IntegerValue i:
            obj["value"] = i.Value;
            break;
        case ComplexValue c:
            obj["value"] = new JsonObject { ["re"] = c.Real, ["im"] = c.Imaginary };
            break;
        case VectorValue v:
            obj["value"] = new JsonArray(v.Elements.Select(FormatElement).ToArray());
            break;
        // ... etc.
    }

    if (value.Unit is { } unit)
        obj["unit"] = unit.DisplayName;

    return obj;
}
```

---

## 11. Testing Strategy

### 11.1 Golden Tests

Every code example in the product spec becomes a golden test. A test generator script parses `calc-unified-spec.md`, extracts all code blocks with expected outputs (marked by `#` comments), and generates xUnit test cases.

```csharp
[Theory]
[MemberData(nameof(SpecExamples))]
public void SpecExample(string input, string expectedOutput)
{
    var result = Evaluate(input);
    Assert.Equal(expectedOutput, Format(result));
}
```

This ensures the implementation never drifts from the spec.

### 11.2 Property Tests

Use a property-testing library (FsCheck or Hedgehog) for:

- **Arithmetic identities:** `a + b == b + a`, `a * 1 == a`, `a - a == 0`
- **Unit algebra:** `(5 m * 3 s) / (1 s) == 5 m * 3`
- **Conversion round-trips:** `(x m => ft) => m ≈ x m` (within precision)
- **NaN propagation:** `f(NaN, x) == NaN` for all arithmetic `f`
- **Empty collection handling:** `sum [] == 0`, `length [] == 0`

### 11.3 Parser Fuzzing

Use AFL or a custom fuzzer to generate random token sequences and ensure the parser never crashes (panics, infinite loops, stack overflows). The parser should always produce either a valid AST or a clean error.

Target: 1M random inputs with no crashes (per the Definition of Done in spec §22).

### 11.4 Integration Tests

- CLI flag combinations (all flags from spec §3)
- Exit codes (0, 2, 3, 4, 5, 130)
- Pipe input (`echo "..." | calc`)
- Multi-file loading (`calc -f a.csv -f b.calc`)
- JSON output schema validation
- REPL command sequences

---

## 12. Phase-by-Phase Engineering Notes

These notes supplement the phased implementation plan in spec §21 with engineering-specific guidance.

### Phase 1: Core Calculator

**Start with:** Lexer → Parser → Evaluator → REPL loop → CLI entry point.

**Critical path decisions:**

1. **Get the Pratt parser right first.** Build the binding power table, implement the core `ParseExpr` loop, and write tests for all 12 precedence levels before adding any features. This is the foundation everything else depends on.

2. **Implement `decimal` arithmetic from day one.** Don't prototype with `double` and convert later — the precision behaviour is different enough that tests written for `double` won't transfer.

3. **Build the environment/scope system for `let` bindings early.** Functions, `:undo`, and `:load` all depend on this.

4. **Multiline body parsing is Phase 1.** The indentation tracking in the lexer is the trickiest part of Phase 1. Get it working and tested before moving to units.

**Suggested Phase 1 build order:**

```
1. Lexer (tokens only, no INDENT/DEDENT)
2. Parser (expressions, no let/if)
3. Evaluator (arithmetic + constants)
4. Add let bindings + environment
5. Add if/then/else
6. Add function definitions (single-line)
7. Add INDENT/DEDENT to lexer
8. Add multi-line function bodies to parser
9. Add all built-in math functions
10. Add booleans, comparisons, logical operators
11. Add complex numbers
12. REPL with basic line editing
13. REPL commands (:help, :vars, :quit, :clear, :undo)
14. CLI flags (-e, --repl)
15. Stdin piping
```

### Phase 2: Units and Conversion

**Critical path decisions:**

1. **Unit attachment parsing is the hardest part.** The function-application-vs-unit ambiguity (§4.5, Problem 1) needs careful implementation and extensive tests.

2. **Build the unit registry as a data file** (JSON or embedded resource), not hard-coded constructors. This makes it maintainable and testable.

3. **Temperature is special.** Implement the offset-blocking logic in `=>` evaluation and the three conversion functions as a cohesive unit. Test the temperature arithmetic rules (`degC + deltaC`, `degC - degC`, etc.) thoroughly.

4. **Complex-with-units is straightforward** if the base types are right. Both real and imaginary parts share the same unit dimension, and all operations combine dimensions identically.

### Phase 3: Functions, Collections, and Linear Algebra

**Critical path decisions:**

1. **Higher-order functions (map, filter, reduce) need the lambda-as-AST-node approach** described in §5.4. Don't try to make lambdas into values — the spec explicitly forbids this, and it avoids a class of complexity (closures as first-class values, higher-order types).

2. **Matrix multiply performance:** For matrices up to ~100×100, a naive O(n³) implementation is fine. For larger matrices (up to the 1000×1000 limit), consider using a numerics library (Math.NET Numerics) for the `--float64` path. `decimal` matrix multiply will be slower but correct.

3. **Comprehension scoping** must create a child environment for the loop variable. This is easy to forget and causes subtle bugs if the loop variable leaks to the outer scope.

### Phase 4: I/O, Batch, and Data Import

**Critical path decisions:**

1. **CSV parsing edge cases:** Handle quoted fields, escaped commas, BOM markers, mixed line endings. Consider using CsvHelper (NuGet) rather than rolling your own parser. The spec's CSV pipeline is straightforward, but real-world CSV files are messy.

2. **JSON pipeline dispatching** based on the four shapes (§9.2) should be tested with a comprehensive fixture set. Shape detection needs to handle edge cases like empty arrays, mixed-type arrays, and deeply nested objects.

3. **`:load` circular detection:** Maintain a set of currently-loading file paths. If a file attempts to load itself (directly or transitively), report an error immediately.

### Phase 5: Polish and Configuration

**Critical path decisions:**

1. **Tab completion** is surprisingly important for usability. Complete function names, variables, units, and file paths. Use a trie or prefix tree for fast completion.

2. **Config file parsing:** Use a TOML library (Tomlet or Tommy on NuGet). The config schema is small — don't over-engineer it.

3. **`--strict` mode** changes several evaluation rules. Implement it as a flag checked at each decision point (e.g., `sqrt(-1)` → complex or error), not as a separate evaluator. Keep the branching localized with clear comments.

---

## 13. Performance Considerations

### 13.1 Decimal vs. Double

`decimal` is ~20-40× slower than `double` for arithmetic. For most calc usage (interactive, small datasets), this is imperceptible. For large matrices and long vectors, the `--float64` flag switches to `double`:

```csharp
// The evaluator maintains a flag and dispatches accordingly
if (_options.UseFloat64)
    return EvalBinaryFloat64(left, op, right);
else
    return EvalBinaryDecimal(left, op, right);
```

This means two code paths for arithmetic, but the rest of the system (parser, AST, units, error handling) is shared.

### 13.2 Large Collection Performance

Spec §17 allows vectors up to 1,000,000 elements and matrices up to 1000×1000. For these sizes:

- Use `ImmutableArray<T>` (backed by a single array allocation) rather than `ImmutableList<T>` (tree-based, cache-unfriendly)
- For `map`/`filter` on large vectors, pre-allocate the output array
- For matrix operations in `--float64` mode, consider Math.NET Numerics
- Emit performance warnings at the thresholds defined in spec §17

### 13.3 Startup Time

Target: <60ms (spec §18). To achieve this:

- Avoid reflection-heavy DI containers at startup
- Load the unit database eagerly but from a pre-computed source (not by parsing unit definitions)
- Defer tab-completion trie building until first tab press
- Publish the shipping executable with NativeAOT (`scripts/publish.sh`). Framework-dependent
  builds remain the development path; §18 startup acceptance measures the NativeAOT binary.
- Run the CLI lifecycle on one 32 MB managed thread. Platform main-thread stack defaults
  are not consistently large enough to reach the language's modeled 1,000-call guard;
  the explicit stack makes that limit portable without creating a thread per expression.

---

## 14. Known Hard Problems and Resolutions

### 14.1 What happens when you `sort` a vector with units?

`sort [5 m, 3 m, 8 m]` should sort by numeric value within compatible units. `sort [5 m, 3 kg]` should error (incompatible units for comparison). `sort [5 m, 300 cm]` should work by converting to a common unit before comparison.

**Resolution:** `sort` converts all elements to a common unit (the first element's unit) before comparison. If any element is incompatible, error.

### 14.2 Does `map` over a matrix work row-wise or element-wise?

The spec doesn't explicitly state this for matrices.

**Resolution:** `map` on a matrix is element-wise (consistent with `.*`, `./`, `.^`). To operate row-wise, use comprehensions or manual indexing. This is the least surprising default.

### 14.3 What is the scope of `for` variables in nested comprehensions?

```
[a + b for a in 1..3, for b in 1..3 if a != b]
```

**Resolution:** Each `for` clause creates a nested scope. Inner clauses can reference outer variables. The `if` clause can reference all loop variables. This follows the standard comprehension scoping model (Python, Haskell).

### 14.4 How does `reduce` handle empty collections?

`reduce f init []` should return `init` (the initial accumulator). This is standard fold-left semantics.

### 14.5 String return values from functions

The spec shows `select_material` returning string values like `"stainless steel"` (§16). But calc "has no string type" (§11 says non-numeric columns are skipped).

**Resolution:** Strings exist as return values for display purposes but are not a general-purpose type. They can be returned from `if/then/else` branches, printed to output, and compared for equality, but cannot participate in arithmetic, carry units, or be stored in vectors. They are display-only values. The `CalcValue` hierarchy needs a `StringValue` variant:

```csharp
public sealed record StringValue(string Value) : CalcValue;
```

**Spec alignment:** The product spec (§12, "String Literals" subsection) now defines string semantics: equality, Error[type] for arithmetic/ordering/units, no vectors, bindable via `let`, output rules, and `ans` support. The grammar (§20) adds `STRING` to the `primary` production.

### 14.6 `rem` vs `%` semantics

`%` is floored modulo (spec §5): result has the sign of the divisor. `rem` is Euclidean remainder (spec §8): result is always non-negative.

```
 7 % 3  →  1      rem  7  3 →  1
-7 % 3  →  2      rem -7  3 →  2
 7 % -3 → -2      rem  7 -3 →  1
-7 % -3 → -1      rem -7 -3 →  2
```

**Implementation:** `%` uses `a - floor(a/b) * b`. `rem` uses `a - truncate(a/b) * b` then adjusts to non-negative.

Note: C#'s built-in `%` operator is truncated remainder (C-style), which matches neither. Both `%` and `rem` need custom implementations.

### 14.7 Integer overflow promotion

When `long` arithmetic overflows, promote to `decimal` silently (spec §12):

```csharp
try
{
    return new IntegerValue(checked(a + b));
}
catch (OverflowException)
{
    return new ScalarValue((decimal)a + (decimal)b);
}
```

Use `checked` arithmetic for all `long` operations so overflow is detected.

---

## 15. Dependency Recommendations

| Package | Purpose | Phase |
|---------|---------|-------|
| `System.Collections.Immutable` | `ImmutableArray<T>` for AST and values | 1 |
| `ReadLine` or `Spectre.Console` | REPL line editing, history, completion | 1 |
| `xunit` + `xunit.runner.visualstudio` | Test framework | 1 |
| `FsCheck.Xunit` | Property-based testing | 1 |
| `System.Text.Json` | JSON data import and output | 4 |
| `CsvHelper` | Robust CSV parsing | 4 |
| `Tomlet` or `Tommy` | TOML config file parsing | 5 |
| `MathNet.Numerics` | Float64 matrix operations (optional) | 3 |
| `BenchmarkDotNet` | Performance measurement | 5 |

---

## 16. Open Questions for Implementation

These are questions that will need to be resolved during implementation. They are flagged here so that the implementer is aware of them and can make deliberate decisions rather than stumbling into them.

1. **Should the parser produce a concrete syntax tree (CST) or an abstract syntax tree (AST)?** A CST preserves whitespace and comments, which is useful for formatting tools and error messages. An AST is simpler. **Recommendation:** Start with AST; add CST later if tooling demand arises.

2. **Should `let rec` be supported in v1?** The spec lists it as future (§24), but recursive functions are useful even in a calculator. Without `let rec`, recursive algorithms (e.g., Newton's method) can't be expressed. **Recommendation:** Defer to post-v1 per spec.

3. **How should `decimal` precision interact with `--precision`?** `decimal` has 28-29 digits internally, but `--precision` controls display digits (default 12). Should intermediate computations maintain full precision? **Recommendation:** Yes — full internal precision, format only on output. This avoids accumulation of rounding errors.

4. **Should vector literals with units require all elements to have the same unit?** `[5 m, 3 m, 8 m]` is clear, but what about `[5 m, 300 cm]`? **Recommendation:** Allow mixed compatible units; normalize to the first element's unit on construction. Error on incompatible units.

5. ~~**What is the `reduce` argument order?**~~ **RESOLVED.** Both §7 and §16 in the spec use `reduce f init collection` consistently. The perceived contradiction was a misreading — the compound interest example `reduce (bal r -> bal * (1 + r)) principal rates` has `principal` as the initial accumulator and `rates` as the collection, matching the canonical order. No spec change needed.

---

*This document should be updated as implementation proceeds. Decisions made during implementation that contradict or extend this document should be noted in the Design Decisions Log (spec §25) with rationale.*
