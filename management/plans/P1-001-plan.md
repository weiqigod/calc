# Implementation Plan: P1-001

## Overview

Scaffold the entire .NET 10 / C# 14 solution (four projects + test projects, one-way
dependency flow) **and** deliver the first vertical slice: additive/multiplicative
arithmetic with precedence and grouping via `calc -e "..."`, including the sad path
(parse error → `Error[parse]` on stderr, exit 2).

## Task Details

- **ID:** P1-001
- **Title:** Solution scaffold + additive/multiplicative arithmetic via `calc -e`
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** high
- **Estimated effort:** 6–12 hours

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| — | (none) | — |

This is the first implementation task. There is no `src/`, no `.sln`, no application
code — the repo is "harness-only bootstrap."

## Authoritative Facts (verified against spec/design)

These pin the design; deviating from them breaks behavior-locked tests.

- **Module flow** (`calc-engineering-design.md` §1; CLAUDE.md): one-way
  `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core`. `Calc.Core` has **zero** I/O/console/FS
  deps; the formatter returns *strings*, the CLI does all `Console.Write`.
- **Value model** (`calc-engineering-design.md` §2.1; CLAUDE.md): `CalcValue` is an
  `abstract record`; this slice needs `ScalarValue(decimal Value)` and
  `IntegerValue(long Value)`, kept distinct. `decimal` is primary (never `double`).
  `+ - *` on two integers → `IntegerValue`, on `OverflowException` (checked) fall back
  to `ScalarValue`. Any scalar operand promotes both to `decimal`. **`/` always yields
  `ScalarValue`** (spec §12: "no integer division").
- **Error model** (spec §13; `calc-engineering-design.md` §7; CLAUDE.md): user-facing
  failures are signalled with **`CalcError` thrown and caught at the boundary** — *not*
  a returned sentinel. `CalcError` carries `ErrorKind Kind`, `SourceSpan Span`,
  `string? Hint`, `string? Suggestion`. This slice produces **`Parse` only**.
- **Exit codes** (spec §3, line 119 — verified): `0` ok, `2` parse error, `3` runtime,
  `4` IO, `5` timeout, `130` SIGINT.
- **Error rendering** (spec lines 362, 1053, 1748 — verified): single-line/`-e`/REPL form
  is `Error[{kind}] at col {col}: {message}`; file form is
  `Error[{kind}] at line {line}, col {col}: {message}`; `{kind}` is **kebab-case**
  (`parse`, `division-by-zero`, `unit-mismatch`).
- **Number formatting** (`calc-engineering-design.md` §10.1; spec §10): default precision
  12, notation auto. **The §10.1 sketch omits trailing-zero trimming** — the real
  formatter must `TrimEnd('0').TrimEnd('.')` so `5/2 → 2.5` (not `2.50000000000`) and
  `20/5/2 → 2` (not `2.0`). Integers print bare.
- **Golden oracle** (verified): `scripts/gen-golden.py` scans `calc-unified-spec.md`
  **and** `docs/golden/*.md` for ` ```calc ` fences with `#=>` lines. The spec currently
  has **zero** ` ```calc ` fences (0 rows), so only `docs/golden/examples.md` matters.
  The committed `golden-examples.tsv` currently has **14 rows, 10 of them out of scope**
  for P1-001 (`^`, `%`, `abs`, `sqrt`, comparisons, booleans).
- **Sanctioned deps** (`calc-engineering-design.md` §15): `xunit` +
  `xunit.runner.visualstudio`, `FsCheck.Xunit`, `coverlet.collector`,
  `System.Collections.Immutable`. **Nothing for CLI arg parsing → hand-roll** `-e`/`--help`.

## Key Decisions (D1–D9)

- **D1 — Golden corpus reconciliation.** Edit `docs/golden/examples.md` so only
  P1-001-evaluable assertions remain inside ` ```calc ` fences; move the 10 out-of-scope
  examples into a plain (untagged) fence annotated with the slice that lands them; then
  **regenerate** `golden-examples.tsv` via `python3 scripts/gen-golden.py`. The active
  ` ```calc ` fence becomes these 10 rows (4 kept + 5 from the behaviors, plus
  `7 / 1 #=> 7.0` added during `/improve` — see the Spec note below):
  ```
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
  ```
  *Rationale:* the corpus must contain only what the build evaluates (philosophy:
  invisible-until-built); regenerating in the same commit keeps `gen-golden.py --check`
  green; the added rows turn the task's own behaviors into locked oracles.
- **D2 — ci.yml dotnet version.** Bump `gate` job `setup-dotnet` from `9.0.x` → `10.0.x`
  (project targets `net10.0`; `9.0.x` cannot restore it).
- **D3 — Project/test-project layout.** Create all 4 src projects; `Calc.IO`/`Calc.Repl`
  are empty placeholder libraries (chain only). Create **3** test projects:
  `Calc.Core.Tests`, `Calc.Integration.Tests`, and wire the existing `Calc.Golden.Tests`.
  Do **not** create `Calc.IO.Tests`/`Calc.Repl.Tests` (nothing to test → coverage
  dilution); defer to the slices that add real code there. Behavior 1's "plus their test
  projects" is satisfied in spirit by full unit+integration+golden coverage of every line
  this slice ships — noted explicitly so the executor doesn't add empty test projects.
- **D4 — Eval+format facade.** One implementation in `Calc.Core`, `Calc.Core.Interpreter`
  (static), used by **both** the CLI and the golden seam so output is byte-identical:
  `string Run(string source)` and `RunResult TryRun(string source)`.
- **D5 — Error return type.** **No `Result<T>` DU.** Lexer/parser/evaluator **throw
  `CalcError`**; the boundary catch lives in `Interpreter.TryRun` and `Program.Main`
  (per the authoritative design and CLAUDE.md).
- **D6 — IntegerValue vs ScalarValue.** `IntegerValue(long)`, `ScalarValue(decimal)`;
  promotion + checked-overflow fallback as above; `/` always scalar; formatter renders
  integers bare and scalars via auto-notation + trailing-zero trim.
- **D7 — Number-literal scope.** Lexer accepts **integer literals only** (`[0-9]+`);
  decimals arise only from division. **No unary minus** (no behavior needs it) — but the
  Pratt table reserves a `Unary` rung for P1-002.
- **D8 — Division-by-zero / crash safety.** Keep evaluator `ErrorKind` to `Parse` only
  (scope). Add a top-level `try/catch (Exception)` in `Program.Main` mapping any uncaught
  exception to a clean `Error[runtime]` + exit 3, so the binary never dumps a stack trace.
  `1 / 0` is not a P1-001 behavior; the full `Error[division-by-zero]` UX lands in P1-002.
- **D9 — No-args / `--help`.** REPL is not built (P1-022), so no-args must **not** start a
  REPL. `calc` (no args), `calc --help`, `calc -h` → print help (advertising `-e` only) to
  stdout, exit 0. `calc -e ""` → no output, exit 0. Help must NOT list unbuilt flags.

## Implementation Steps

### Step 0: Solution & config scaffold
**Rationale:** Nothing can be built or test-driven until the solution exists; config files
are pure scaffolding with no behavior to drive via TDD.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `global.json` | create | Pin SDK: `{ "sdk": { "version": "10.0.100", "rollForward": "latestFeature" } }` |
| `Directory.Build.props` | create | Shared: `net10.0`, `LangVersion`, `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors=true`, `EnforceCodeStyleInBuild=true` |
| `Calc.sln` | create | References 4 src + 3 test projects |
| `src/Calc.Core/Calc.Core.csproj` | create | Library, no project refs |
| `src/Calc.IO/Calc.IO.csproj` | create | Library → Calc.Core (placeholder) |
| `src/Calc.Repl/Calc.Repl.csproj` | create | Library → Calc.IO (placeholder) |
| `src/Calc.Cli/Calc.Cli.csproj` | create | `<OutputType>Exe</OutputType>`, `<AssemblyName>calc</AssemblyName>` → Calc.Repl |
| `.github/workflows/ci.yml` | modify | `dotnet-version: "9.0.x"` → `"10.0.x"` (D2) |

> **Warning-as-error note:** if `GenerateDocumentationFile` is enabled, CS1591
> (missing XML doc) under `-warnaserror` will fail on the empty IO/Repl stubs — either add
> `<NoWarn>$(NoWarn);CS1591</NoWarn>` on the stub projects or leave doc generation off and
> keep `///` on Core's public API by convention. Pick whatever keeps `-warnaserror` green.

#### Tests to Write FIRST
None (build config). **Verify:** `dotnet build` succeeds on the empty solution.

#### Impact on Existing Tests
- `ci-local.sh`/`ci.yml` `have_solution` gate **activates** once a `*.csproj` exists under
  `src/` — from here on the build/test/format/coverage steps run.

---

### Step 1: Lexer + SourceSpan + Errors
**Rationale:** Tokens are the root dependency of the parser; smallest self-contained unit.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/SourceSpan.cs` | create | `readonly record struct SourceSpan(int Line, int Column, int Length, string? FileName = null)` |
| `src/Calc.Core/Errors/ErrorKind.cs` | create | `enum ErrorKind { Parse, Runtime, … }` (canonical list; only `Parse` produced this slice) |
| `src/Calc.Core/Errors/CalcError.cs` | create | `sealed class CalcError : Exception` with `Kind`, `Span`, `Hint?`, `Suggestion?` |
| `src/Calc.Core/Errors/ErrorFormatter.cs` | create | `Format(CalcError, …)`, `KindToken` (PascalCase → kebab) |
| `src/Calc.Core/Lexer/TokenKind.cs` | create | `enum { Integer, Plus, Minus, Star, Slash, LParen, RParen, Eof }` |
| `src/Calc.Core/Lexer/Token.cs` | create | `readonly record struct Token(TokenKind Kind, string Lexeme, SourceSpan Span, object? Value)` |
| `src/Calc.Core/Lexer/Lexer.cs` | create | `Lexer(string source)`, `IReadOnlyList<Token> Tokenize()`; throws `CalcError(Parse)` on unexpected char |
| `tests/Calc.Core.Tests/Calc.Core.Tests.csproj` | create | xunit, runner, Test.Sdk, coverlet.collector; → Calc.Core |
| `tests/Calc.Core.Tests/LexerTests.cs` | create | RED tests below |

#### New Code (sketch)
```csharp
public readonly record struct Token(TokenKind Kind, string Lexeme, SourceSpan Span, object? Value);

public sealed class Lexer(string source)
{
    public IReadOnlyList<Token> Tokenize() { /* single pass; skip ws; track 1-based line/col;
        digits → Integer with pre-parsed long; +-*/() → punctuation; else throw CalcError(Parse) */ }
}
```

#### Tests to Write FIRST (RED)
```csharp
[Fact]      public void Tokenize_SingleInteger_ProducesIntegerThenEof();          // "42" → [Integer(42)@col1len2, Eof]
[Theory]    // [InlineData("+",Plus)] ("-",Minus) ("*",Star) ("/",Slash) ("(",LParen) (")",RParen)
public void Tokenize_Operator_ProducesExpectedKind(string src, TokenKind kind);
[Fact]      public void Tokenize_Expression_SkipsWhitespaceAndTracksColumns();     // "2 + 3": '+' at col 3
[Fact]      public void Tokenize_PreParsesIntegerValue();                          // token.Value is long 42
[Fact]      public void Tokenize_UnexpectedChar_ThrowsCalcErrorParse();           // "2 @ 3" → CalcError(Parse) span @ '@'
```

#### Impact on Existing Tests
- None (new code).

---

### Step 2: Error formatting
**Rationale:** Needed before the parser's error tests can assert the rendered string; tiny
and pure.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | create | RED tests below |

#### Tests to Write FIRST (RED)
```csharp
[Theory]    // [InlineData(ErrorKind.Parse,"parse")] (ErrorKind.DivisionByZero,"division-by-zero") (ErrorKind.UnitMismatch,"unit-mismatch")
public void KindToken_MapsToKebab(ErrorKind kind, string token);
[Fact]      public void Format_SingleLine_RendersErrorBracketKindAtCol();
// CalcError(Parse, span(line:1,col:4), "unexpected end of input")
//   → "Error[parse] at col 4: unexpected end of input"   (line omitted when line==1)
```

#### Impact on Existing Tests
- None.

---

### Step 3: AST + Pratt parser
**Rationale:** "Get the Pratt parser right first" (`calc-engineering-design.md` §12);
depends only on the lexer. This step carries the slice's highest correctness risk
(associativity).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/Expr.cs` | create | `abstract record Expr { SourceSpan Span { get; init; } }` |
| `src/Calc.Core/Ast/NumberLiteral.cs` | create | `sealed record NumberLiteral(decimal Value, bool IsInteger) : Expr` |
| `src/Calc.Core/Ast/BinaryOp.cs` | create | `sealed record BinaryOp(Expr Left, BinaryOperator Op, Expr Right) : Expr` |
| `src/Calc.Core/Ast/BinaryOperator.cs` | create | `enum { Add, Sub, Mul, Div }` |
| `src/Calc.Core/Parser/BindingPower.cs` | create | Precedence table (below) |
| `src/Calc.Core/Parser/Parser.cs` | create | `Parser(IReadOnlyList<Token>)`, `Expr ParseProgram()` (require EOF) |
| `tests/Calc.Core.Tests/ParserTests.cs` | create | RED tests below |

#### Binding-power table (left-associative, unambiguous form)
Store powers as `(L, R)` and **recurse on `R`**, with the loop break `if (L < minBp) break;`.
Left-associative ⇒ **`R = L + 1`** (this is the arithmetically correct labeling for a
`<` break; see hand-trace). Reserve a `Unary` rung above multiplication for P1-002.
```csharp
public static class BindingPower
{
    public static readonly (int L, int R) Additive       = (16, 17); // + -   (left-assoc: R = L+1)
    public static readonly (int L, int R) Multiplicative = (18, 19); // * /   (left-assoc: R = L+1)
    public const int Unary = 22;                                     // reserved (prefix -, !) — unused this slice
    // Power(24,23) right-assoc, etc. — reserved for later slices.
}
```

#### Parser core (sketch)
```csharp
private Expr ParseExpr(int minBp)
{
    var left = ParseNud();                       // Integer literal | '(' Expr ')'
    while (true)
    {
        var (op, l, r) = PeekInfix();            // null if not an infix op
        if (op is null || l < minBp) break;
        Advance();
        var right = ParseExpr(r);                // R = L+1 ⇒ left-associative
        left = new BinaryOp(left, op.Value, right) { Span = /* span(left..right) */ };
    }
    return left;
}
```
**Hand-trace `10 - 2 - 3` (must yield `((10-2)-3) = 5`):** `ParseExpr(0)`: nud `10`; `-`
has L=16 ≥ 0 → advance, `right = ParseExpr(17)` → nud `2`, peek `-` L=16, `16 < 17` →
break → returns `2`; `left = (10-2)`; loop: `-` L=16 ≥ 0 → advance, `ParseExpr(17)` → `3`;
`left = ((10-2)-3)`. ✓ Same shape gives `20/5/2 → ((20/5)/2) = 2`. ✓

#### Tests to Write FIRST (RED) — assert AST *shape* (left-leaning tree)
```csharp
[Fact] public void Parse_Addition_LeftLeaning();                 // "2 + 3" → BinaryOp(2,Add,3)
[Fact] public void Parse_PrecedenceMulOverAdd();                 // "2 + 3 * 4" → 2 Add (3 Mul 4)
[Fact] public void Parse_Parens_OverridePrecedence();           // "(2 + 3) * 4" → (2 Add 3) Mul 4
[Fact] public void Parse_SubtractionLeftAssociative();          // "10 - 2 - 3" → (10 Sub 2) Sub 3
[Fact] public void Parse_DivisionLeftAssociative();             // "20 / 5 / 2" → (20 Div 5) Div 2
[Fact] public void Parse_UnterminatedExpression_ThrowsParse();  // "2 +" → CalcError(Parse), span col 4
[Fact] public void Parse_UnbalancedParen_ThrowsParse();         // "(2 + 3" → CalcError(Parse)
[Fact] public void Parse_TrailingTokens_ThrowsParse();          // "2 3" → CalcError(Parse)
```

#### Impact on Existing Tests
- None.

---

### Step 4: Values + Evaluator
**Rationale:** Turns AST into values; depends on the AST; the arithmetic/promotion core.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Types/CalcValue.cs` | create | `abstract record CalcValue` (omit `Unit` until P2 — no P1-001 code reads it) |
| `src/Calc.Core/Types/ScalarValue.cs` | create | `sealed record ScalarValue(decimal Value) : CalcValue` |
| `src/Calc.Core/Types/IntegerValue.cs` | create | `sealed record IntegerValue(long Value) : CalcValue` |
| `src/Calc.Core/Evaluation/Evaluator.cs` | create | `CalcValue Evaluate(Expr)`; switch over `Expr`; promotion + checked overflow |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | create | RED tests below |

#### Evaluator core (sketch)
```csharp
public CalcValue Evaluate(Expr expr) => expr switch
{
    NumberLiteral n => n.IsInteger ? new IntegerValue((long)n.Value) : new ScalarValue(n.Value),
    BinaryOp b      => EvalBinary(b),
    _               => throw new InvalidOperationException($"unhandled Expr {expr.GetType().Name}") // programmer bug
};

private CalcValue EvalBinary(BinaryOp b)
{
    var l = Evaluate(b.Left); var r = Evaluate(b.Right);
    if (b.Op == BinaryOperator.Div)                               // always scalar
        return new ScalarValue(ToDecimal(l) / ToDecimal(r));
    if (l is IntegerValue li && r is IntegerValue ri)
        try { return new IntegerValue(checked(li.Value Op ri.Value)); }
        catch (OverflowException) { return new ScalarValue((decimal)li.Value Op (decimal)ri.Value); }
    return new ScalarValue(ToDecimal(l) Op ToDecimal(r));         // mixed → scalar
}
```

#### Tests to Write FIRST (RED)
```csharp
[Theory] // [InlineData("2 + 3",5L)] ("2 + 3 * 4",14L) ("(2 + 3) * 4",20L) ("10 - 2 - 3",5L)
public void Eval_IntegerArithmetic_ReturnsIntegerValue(string src, long expected);
[Theory] // [InlineData("5 / 2","2.5")] ("20 / 5 / 2","2")
public void Eval_Division_ReturnsScalarValue(string src, string expectedDecimal);
[Fact]   public void Eval_IntegerOverflow_PromotesToScalar();   // long.MaxValue + 1 → ScalarValue
```

#### Impact on Existing Tests
- None.

---

### Step 5: Formatter
**Rationale:** Renders values to the exact CLI text; depends on values. The trailing-zero
trim (omitted by the §10.1 sketch) is load-bearing here.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | create | `string Format(CalcValue, int precision = 12)`; integers bare; scalars via auto + trim |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | create | RED tests below |

#### New Code (the missing trim)
```csharp
internal static string FormatAuto(decimal value, int precision)
{
    if (value == 0m) return "0";
    var abs = Math.Abs(value);
    var magnitude = (int)Math.Floor(Math.Log10((double)abs));
    var places = Math.Max(0, precision - magnitude - 1);
    var s = value.ToString("F" + places, CultureInfo.InvariantCulture);
    if (s.Contains('.')) s = s.TrimEnd('0').TrimEnd('.');   // <-- the trim §10.1 omits
    return s;
}
```
(Scientific-notation branch is unreachable for all P1-001 inputs; keep minimal — no
P1-001 test exercises it, and the auto/fixed branch carries the live coverage.)

#### Tests to Write FIRST (RED)
```csharp
[Theory] // [InlineData(5L,"5")] (14L,"14") (20L,"20")
public void Format_Integer_Bare(long v, string expected);
[Theory] // [InlineData("2.5","2.5")] ("2","2")  (ScalarValue 2.5m→"2.5", 2m→"2")
public void Format_Scalar_TrimsTrailingZeros(string input, string expected);
```

#### Impact on Existing Tests
- None.

---

### Step 6: Interpreter facade + Golden wiring
**Rationale:** Single pipeline both the CLI and golden seam call (byte-identical output);
flips `SpecGoldenTests` from inert to live.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Interpreter.cs` | create | `string Run(string)`; `record struct RunResult(string Output, CalcError? Error)`; `RunResult TryRun(string)` |
| `tests/Calc.Golden.Tests/Calc.Golden.Tests.csproj` | create | → Calc.Core; xunit+runner+Test.Sdk+coverlet; `<None Include="golden-examples.tsv" CopyToOutputDirectory="PreserveNewest" />` |
| `tests/Calc.Golden.Tests/CalcRunner.cs` | create | `static string Evaluate(string input) => Interpreter.Run(input);` |
| `docs/golden/examples.md` | modify | D1: 4 kept + 5 added in ` ```calc ` fence; 10 moved to a plain fence with a "lands in P1-00X" note |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` (9 rows) — never hand-edit |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | create | RED tests below |

#### Interpreter (sketch)
```csharp
public static string Run(string source)
{
    if (string.IsNullOrWhiteSpace(source)) return "";    // empty → no output (behavior 7)
    var tokens = new Lexer(source).Tokenize();
    var ast = new Parser(tokens).ParseProgram();
    var value = new Evaluator().Evaluate(ast);
    return ValueFormatter.Format(value);
}
public static RunResult TryRun(string source)
{
    try { return new RunResult(Run(source), null); }
    catch (CalcError e) { return new RunResult("", e); }
}
```

#### Tests to Write FIRST (RED)
```csharp
[Fact]   public void Run_Empty_ReturnsEmptyString();                 // "" and "   " → ""
[Theory] // [InlineData("2 + 3 * 4","14")] ("(2 + 3) * 4","20") ("10 - 2 - 3","5") ("5 / 2","2.5") ("20 / 5 / 2","2")
public void Run_Expression_ProducesFormattedOutput(string src, string expected);
```
Plus the pre-existing `SpecGoldenTests.SpecExample_ProducesDocumentedOutput` now runs
against the regenerated 9-row TSV — all rows must pass.

#### Impact on Existing Tests
- `tests/Calc.Golden.Tests/SpecGoldenTests.cs` — **goes live** (was inert; the new csproj
  compiles it and `CalcRunner.Evaluate` now exists).
- `golden-examples.tsv` — **regenerated** (14 → 9 rows). Must round-trip `gen-golden.py --check`.

---

### Step 7: CLI Program + integration tests
**Rationale:** The user-facing boundary; last because it wires everything; exercised by the
real binary (completeness contract).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | create | Arg dispatch (`-e`, `--help`/`-h`, no-args), exit-code mapping, top-level safety net (D8) |
| `tests/Calc.Integration.Tests/Calc.Integration.Tests.csproj` | create | → Calc.Cli; xunit+runner+Test.Sdk+coverlet |
| `tests/Calc.Integration.Tests/CliTests.cs` | create | RED tests below (launch real binary) |

#### Program (sketch)
```csharp
static int Main(string[] args)
{
    try
    {
        if (args.Length == 0 || args[0] is "--help" or "-h") { Console.Out.Write(HelpText); return 0; }
        if (args[0] == "-e")
        {
            var r = Interpreter.TryRun(args.Length > 1 ? args[1] : "");
            if (r.Error is { } err)
            {
                Console.Error.WriteLine(ErrorFormatter.Format(err));
                return err.Kind == ErrorKind.Parse ? 2 : 3;
            }
            if (r.Output.Length > 0) Console.Out.WriteLine(r.Output);
            return 0;
        }
        Console.Error.WriteLine("unknown option; try --help");
        return 2;
    }
    catch (Exception ex)                                  // D8 — never dump a stack trace
    {
        Console.Error.WriteLine($"Error[runtime] {ex.Message}");
        return 3;
    }
}
```
Help text advertises **only** `-e` and `--help` (no unbuilt flags).

#### Tests to Write FIRST (RED) — launch the real binary, assert stdout/stderr/exit
```csharp
[Theory] // ("2 + 3 * 4","14") ("(2 + 3) * 4","20") ("10 - 2 - 3","5") ("2 + 3","5") ("5 / 2","2.5") ("20 / 5 / 2","2")
public void Cli_EvalExpression_PrintsResultExit0(string expr, string expected);
[Fact]   public void Cli_EmptyExpression_PrintsNothingExit0();      // -e "" → stdout empty, exit 0
[Fact]   public void Cli_ParseError_WritesStderrExit2();            // -e "2 +" → stderr starts "Error[parse]" w/ col, exit 2
[Fact]   public void Cli_Help_AdvertisesEFlag();                    // --help & -h → stdout contains "-e", exit 0
[Fact]   public void Cli_NoArgs_PrintsHelpExit0();                  // calc → stdout contains "-e", exit 0, no hang
```
Invocation: build once, then run the built `calc` assembly (or `dotnet run --project
src/Calc.Cli --no-build -- …`), mirroring `smoke/run.sh`.

#### Impact on Existing Tests
- `smoke/run.sh` — its assertions (`2 + 2 → 4`, `2 * 3 + 1 → 7`) now pass against the real
  binary.

---

### Step 8: CHANGELOG + final gate
**Rationale:** DoD/quality gate requires CHANGELOG; final pass proves the whole slice green.

| File | Action | Description |
|------|--------|-------------|
| `CHANGELOG.md` | modify | Add the P1-001 slice entry |

Run `dotnet format` then `./scripts/ci-local.sh` end-to-end.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/*` | Lexer/ErrorFormatter/Parser/Evaluator/ValueFormatter/Interpreter | new | write RED first |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_*` | new | write RED first |
| `tests/Calc.Golden.Tests/SpecGoldenTests.cs` | `SpecExample_ProducesDocumentedOutput` | goes live | new csproj + `CalcRunner` seam |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (corpus) | regenerated 14→9 | edit `examples.md`, run `gen-golden.py`, commit both |
| `docs/golden/examples.md` | (golden source) | edited | D1 |
| `.github/workflows/ci.yml` | (CI) | edited | D2: 9.0.x → 10.0.x |

## Risks and Edge Cases

- **Risk: Pratt left-associativity inverted.** With break `if (L < minBp) break;`,
  left-assoc needs `R = L + 1`. → **Mitigation:** store `Additive=(16,17)`,
  `Multiplicative=(18,19)`, recurse on `R`; write the `10-2-3` / `20/5/2` AST-shape tests
  first (they fail loudly if the tree leans right); hand-trace documented in Step 3.
- **Risk: formatter prints `2.50000000000`.** §10.1 sketch omits trimming. →
  **Mitigation:** explicit `TrimEnd('0').TrimEnd('.')`; locked by formatter tests and the
  `5/2` / `20/5/2` golden rows.
- **Risk: `golden-examples.tsv` drift** (edit `examples.md`, forget to regenerate). →
  **Mitigation:** Step 6 mandates `python3 scripts/gen-golden.py` + commit the TSV in the
  same change; `ci-local.sh` runs `--check` before build.
- **Risk: `-warnaserror` + CS1591 on empty stubs.** → **Mitigation:** `NoWarn CS1591` on
  stub projects or leave doc-gen off (Step 0 note).
- **Edge case: empty / whitespace `-e`.** → **Handling:** `Interpreter.Run` returns `""`;
  CLI prints nothing, exit 0.
- **Edge case: division by zero / any uncaught exception.** Out of scope for modeled
  errors, but must not crash. → **Handling:** D8 top-level `catch (Exception)` → clean
  `Error[runtime]` + exit 3.
- **Edge case: integer overflow on `+ - *`.** → **Handling:** `checked` + catch
  `OverflowException` → promote to `ScalarValue` (§14.7).
- **Spec note (`7 / 1 → 7.0`) — RECONCILED in `/improve`.** The original plan deferred this:
  it had `20/5/2 → 2` print as a bare integer and said "do not add a `7 / 1` golden here."
  The code review (`management/reviews/P1-001-review.md`, Finding 1) overturned that deferral:
  the spec is authoritative for behaviour and states all division yields a float that keeps
  its decimal point (`5 / 2 # 2.5 (not 2)`, `7 / 1 # 7.0`, `tan(pi/4) # 1.0`). The formatter
  now retains a `.0` on whole-number scalars (`20/5/2 → 2.0`, `7/1 → 7.0`), the task behavior
  was updated, and `7 / 1 #=> 7.0` was added as a golden row. Integer-typed results
  (`IntegerValue`) still print bare; oversized literals (magnitude ≥ precision, `F0`) are
  unaffected because they carry no decimal point to retain.

## Deviations (applied during /execute)

All small; architecture and behaviour unchanged.

1. **Gerund namespaces for two modules.** `Lexer/` → `Lexing/` (namespace
   `Calc.Core.Lexing`) and `Parser/` → `Parsing/` (`Calc.Core.Parsing`). A type
   named `Lexer`/`Parser` inside a namespace of the same name forces ugly
   fully-qualified references at the call site (the type/namespace collision
   surfaces as CS0118). Gerund namespaces keep folder = namespace, avoid the
   collision, and honour CLAUDE.md's no-stuttering rule. Non-colliding modules
   (`Ast`, `Errors`, `Types`, `Evaluation`) keep folder = namespace as planned.
2. **`BindingPower.Unary` not shipped.** The reserved rungs are documented in a
   comment on `BindingPower` instead of an unused `public const` (no test
   exercises it; P1-002 adds it when unary minus lands). Values still leave gaps
   (16/17, 18/19) so the unary/power rungs slot in without renumbering.
3. **`ErrorFormatter.cs` created in Step 2, not Step 1.** The lexer only needs
   `CalcError`, so the formatter is written alongside its own RED tests for a
   clean RED→GREEN cycle.
4. **`ErrorKind` scoped to what this slice references** — `Parse`, `Runtime`,
   `UnitMismatch`, `DivisionByZero` (the latter two are covered by the kebab
   test). The enum grows as later slices add failure modes.
5. **Extra tests beyond the plan minimum** for coverage: error file-form
   rendering, `TryRun` success/error paths, formatter zero cases, and a 0
   integer case. Final line coverage 92.5%.

## Verification

```bash
dotnet build                                                   # no warnings
dotnet test                                                    # Core + Integration + Golden green
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check                          # "fresh — 9 golden example(s)."
./smoke/run.sh                                                 # smoke: PASS
./scripts/ci-local.sh                                          # authoritative gate → PASS
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "2 + 3 * 4"           # 14
dotnet run --project src/Calc.Cli -- -e "(2 + 3) * 4"         # 20
dotnet run --project src/Calc.Cli -- -e "10 - 2 - 3"          # 5
dotnet run --project src/Calc.Cli -- -e "5 / 2"              # 2.5
dotnet run --project src/Calc.Cli -- -e ""                   # (no output), exit 0
dotnet run --project src/Calc.Cli -- -e "2 +"; echo $?        # Error[parse] ... (stderr), exit 2
dotnet run --project src/Calc.Cli -- --help                   # help mentioning -e, exit 0
```
