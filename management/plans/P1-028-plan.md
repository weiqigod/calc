# Implementation Plan: P1-028

## Overview

Fix `Parser.cs`'s `ParseApplication` so a bare-identifier argument in a multi-arg
juxtaposed call (`f a b`, `map addTax prices`, `dot v1 v2`) is parsed as a single
atom instead of opening its own greedy application chain that steals the outer
call's remaining arguments. This is a one-line parser change plus a documenting
seam method — no AST, evaluator, or `CanStartArgument` changes.

## Task Details

- **ID:** P1-028
- **Title:** Bound arity: stop bare-identifier arguments from swallowing the outer call's remaining arguments
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-018 | Single-line function definitions and application | done |

## Root Cause (verified against source, not just the task description)

`src/Calc.Core/Parsing/Parser.cs:632-657` (`ParseApplication`) greedily folds
juxtaposed arguments:

```csharp
private Expr ParseApplication()
{
    var callee = ParsePrefix();
    var calleeSpan = callee.Span;

    while ((callee is Identifier or FunctionApplication) && CanStartArgument(callee))
    {
        // Parse each argument at the Application floor: since Application (30)
        // exceeds every infix operator's left binding power (the highest is
        // Power at 22), ParseExpr(Application) is semantically equivalent to
        // ParsePrefix() for all current operators but makes the precedence
        // intent explicit and keeps BindingPower.Application as the authoritative
        // constant for this rung.
        var argument = ParseExpr(BindingPower.Application);   // line 649 — THE BUG
        callee = new FunctionApplication(callee, argument, calleeSpan)
        {
            Span = SpanOf(callee, argument),
        };
    }

    return callee;
}
```

`ParseExpr(minBp)` (line 541) begins with `var left = ParseApplication();` — so
`ParseExpr(BindingPower.Application)` immediately re-enters `ParseApplication`'s
own greedy loop. The inline comment's claim that this is "semantically
equivalent to `ParsePrefix()`" is **false**: `ParsePrefix()` never loops to
consume further juxtaposed arguments, but `ParseExpr(Application)` does, via
this same recursive re-entry. Confirmed by manual trace of `f a b`:

1. `callee = Identifier(f)`.
2. Loop iter 1: `CanStartArgument(f)` true (`a` is not a unit symbol). Argument
   parsed via `ParseExpr(Application)` → re-enters `ParseApplication` →
   `callee = Identifier(a)`; **that inner loop** sees `Current = b`,
   `CanStartArgument(a)` true → consumes `b` as an argument **to `a`**,
   producing `App(a, b)`.
3. Outer loop receives argument `App(a, b)`; `Current` is now EOF, loop ends.
   Result: `App(f, App(a, b))`.
4. Eval flattens to `head=f, args=[App(a,b)]` — **one** argument →
   `Error[arity] 'f' requires 2 arguments, got 1`. Matches the task's reported
   symptom exactly.

`dot v1 v2` traces identically to `App(dot, App(v1, v2))`; evaluating the inner
`App(v1, v2)` flattens to `head=v1`, and since `v1` is a `VectorValue` (not a
`FunctionValue`), `EvaluateApplication` raises `Error[type] 'v1' is a value,
not a function'` — matching behavior 3's current error precisely.

**Notably, the class-level comment immediately above `ParseApplication`
(lines 625-630) already documents the *intended*, correct behavior**:
"Each argument is parsed via `ParsePrefix` so it picks up its own prefix
operators." The implementation at line 649 diverges from its own documented
contract — using `ParseExpr(BindingPower.Application)` (which loops) instead of
`ParsePrefix()` (which doesn't). This is strong independent evidence that the
fix below is exactly the originally intended shape, not a new design.

**Why `f 2 b` (behavior 5) already works today:** `2` is a `NumberLiteral`;
`ParsePrefix` returns it directly, so the inner greedy loop guard
(`callee is Identifier or FunctionApplication`) is false and it cannot swallow
`b`. Only a **bare-identifier** non-final argument triggers the bug — literals,
bracket literals, and parenthesized/lambda arguments are all already
self-bounding (see the Test Impact Summary below for why every existing test
stays green).

**Why the parser can't do "arity-aware" bounding (the task's suggested
alternative):** `Parser` holds no symbol table — it is a pure token→AST
transform with zero evaluation state (`Calc.Core` design, and confirmed by
reading the full file: no `Dictionary` of bound names anywhere in `Parser.cs`).
A user function's arity (`let f x y = ...`) is only known once its
`FunctionDefinition` is evaluated and bound to a `Types.FunctionValue`, which
happens at evaluation time, not parse time — and the REPL parses each line with
a **fresh** `Parser` instance, so even a parse-time arity map would not survive
across `let f x y = ...` and a later `f a b` typed on a different REPL line.
An arity-tracking fix would need to thread mutable scope state through
`Session`/`Interpreter`/`Parser`, a much larger and more fragile change than
this task's blast radius warrants, and would make `f a b`'s *shape* depend on
what `a` happens to be bound to (context-sensitive parsing), which contradicts
`calc-engineering-design.md`'s flat `ApplicationChain(f, [x, y])` model and the
spec's fixed juxtaposition semantics (no currying/partial application — spec
§39, confirmed no `PartialApplication` type exists in `src/Calc.Core/Ast/` or
`Types/`).

## Chosen Approach

**Parse each juxtaposition argument as a single prefix atom** (`ParsePrefix()`)
instead of a fresh application expression (`ParseExpr(BindingPower.Application)`).
This makes juxtaposition strictly left-associative, flat, multi-argument
application — `f x y` = `App(App(f, x), y)` where **every argument is an
atom** — matching `calc-engineering-design.md`'s documented `ApplicationChain`
model and every spec example that already uses bare-identifier arguments
(`map addTax prices`, `dot v w`, `cross v w`). Nested application must be
parenthesized (`f (g x)`), which is already how every existing test that needs
nesting is written.

This sidesteps the "parser doesn't know arity" constraint entirely instead of
working around it: the parser never needs to know how many arguments `f` or
`map` takes, because every argument is bounded to exactly one atom regardless
of what it's bound to. The existing eval-time `Flatten` + arity check
(`Evaluator.cs`, unchanged) does all arity enforcement, exactly as it does
today for literal arguments.

**Rejected alternative — parser-side arity symbol table:** tracks `let`-bound
arities in the parser to bound each argument's own greedy consumption. Rejected
because (a) it requires threading mutable scope state through the REPL's
per-line `Parser` construction, (b) it makes parse shape context-sensitive on
variable bindings, contradicting the spec's fixed juxtaposition grammar, and
(c) it would touch the same `CanStartArgument`/argument-boundary machinery that
the *separate* P1-032 task must also touch for a different bug (see the
P1-032 compatibility note under Risks), raising the chance the two fixes
conflict with each other.

**Rejected alternative — keep the greedy parse, re-associate at eval time:**
once the parser has produced `App(f, App(a, b))`, the intent ("`f` applied to
two args" vs. "`f` applied to the one value `a(b)`") is unrecoverable without
reintroducing arity knowledge into the evaluator at the same cost as approach A.
Unsound.

This plan does **not** touch `CanStartArgument` (line 677) — it only changes
*how much* an already-accepted argument consumes, not *whether* a token is
accepted as an argument start. That keeps this fix orthogonal to the
`_units.Resolve(...)` unit-symbol check at line 693, which is the mechanism
behind the separate P1-032 bug (see Risks).

## Implementation Steps

### Step 1: Parser argument-boundary fix (RED → GREEN)
**Rationale:** Smallest, fastest, most isolated layer — pins the exact AST
shape the evaluator, golden tests, and CLI all depend on, before touching
anything downstream.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Change the argument-parse call in `ParseApplication` from `ParseExpr(BindingPower.Application)` to a new `ParseArgument()` seam that calls `ParsePrefix()`; replace the stale inline comment. |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add AST-shape tests locking bare-identifier argument boundaries. |

#### Current Code

```csharp
// src/Calc.Core/Parsing/Parser.cs:641-657
        while ((callee is Identifier or FunctionApplication) && CanStartArgument(callee))
        {
            // Parse each argument at the Application floor: since Application (30)
            // exceeds every infix operator's left binding power (the highest is
            // Power at 22), ParseExpr(Application) is semantically equivalent to
            // ParsePrefix() for all current operators but makes the precedence
            // intent explicit and keeps BindingPower.Application as the authoritative
            // constant for this rung.
            var argument = ParseExpr(BindingPower.Application);
            callee = new FunctionApplication(callee, argument, calleeSpan)
            {
                Span = SpanOf(callee, argument),
            };
        }

        return callee;
    }
```

#### New Code

```csharp
// src/Calc.Core/Parsing/Parser.cs:641-661
        while ((callee is Identifier or FunctionApplication) && CanStartArgument(callee))
        {
            var argument = ParseArgument();
            callee = new FunctionApplication(callee, argument, calleeSpan)
            {
                Span = SpanOf(callee, argument),
            };
        }

        return callee;
    }

    // Parse a single juxtaposition argument as a prefix ATOM (literal,
    // identifier, parenthesised expression, lambda, vector/matrix literal,
    // unary-prefixed value, if-expression, ...). An argument is deliberately
    // NOT a fresh greedy application chain: that is what makes `f a b` mean
    // f(a, b) — App(App(f, a), b) — rather than f(a(b)). Without this, a
    // bare-identifier argument would open its own ParseApplication loop and
    // swallow the enclosing call's remaining arguments (P1-028). Nested
    // application must be parenthesised: `f (g x)`. This is equivalent to the
    // former `ParseExpr(BindingPower.Application)` for every construct EXCEPT
    // that greedy sub-application: at floor 30, postfix indexing (26) and unit
    // attachment (24) were already suppressed, and no infix operator reaches
    // that floor (the highest, Power, is 22) — the only behavioral difference
    // is that this no longer re-enters ParseApplication's argument loop.
    private Expr ParseArgument() => ParsePrefix();
```

#### Tests to Write FIRST (RED phase)

Add to `tests/Calc.Core.Tests/ParserTests.cs`, near the existing multi-arg
block (`Parse_MultiArgCall_NestsLeftAssociative`, ~line 510). Use the existing
`Parse(string)` helper (returns a single-statement `Expr`).

```csharp
[Fact] // P1-028: bare-identifier args nest left-assoc instead of being swallowed
public void Parse_BareIdentifierArgs_NestLeftAssociative()
{
    var outer = Assert.IsType<FunctionApplication>(Parse("f a b"));
    Assert.Equal("b", Assert.IsType<Identifier>(outer.Argument).Name);
    var inner = Assert.IsType<FunctionApplication>(outer.Callee);
    Assert.Equal("f", Assert.IsType<Identifier>(inner.Callee).Name);
    Assert.Equal("a", Assert.IsType<Identifier>(inner.Argument).Name);
}

[Theory] // higher-order + linear-algebra bare-identifier collection args
[InlineData("map addTax prices")]
[InlineData("dot v1 v2")]
[InlineData("cross v1 v2")]
public void Parse_TwoBareIdentifierArgs_ProducesTwoArgApplication(string src)
{
    var outer = Assert.IsType<FunctionApplication>(Parse(src));
    Assert.IsType<Identifier>(outer.Argument);                 // arg2: bare identifier
    var inner = Assert.IsType<FunctionApplication>(outer.Callee);
    Assert.IsType<Identifier>(inner.Argument);                 // arg1: bare identifier
    Assert.IsType<Identifier>(inner.Callee);                   // head
}

[Fact] // nested application still requires parentheses
public void Parse_NestedApplication_RequiresParens()
{
    var outer = Assert.IsType<FunctionApplication>(Parse("f (g a) b"));
    Assert.Equal("b", Assert.IsType<Identifier>(outer.Argument).Name);
    var inner = Assert.IsType<FunctionApplication>(outer.Callee); // App(f, App(g,a))
    Assert.IsType<FunctionApplication>(inner.Argument);           // arg1 = (g a)
}

[Fact] // behavior 5 shape: mixed literal + identifier args unchanged
public void Parse_MixedLiteralIdentifierArgs_NestLeftAssociative()
{
    var outer = Assert.IsType<FunctionApplication>(Parse("f 2 b"));
    Assert.Equal("b", Assert.IsType<Identifier>(outer.Argument).Name);
    var inner = Assert.IsType<FunctionApplication>(outer.Callee);
    var literal = Assert.IsType<NumberLiteral>(inner.Argument);
    Assert.Equal(2L, literal.Value);
}
```

(`NumberLiteral`'s exact constructor/property shape must be confirmed against
`src/Calc.Core/Ast/NumberLiteral.cs` at execute time — use whatever accessor
the existing `Parse_MultiArgCall_NestsLeftAssociative` test already uses for
consistency, since that test asserts on a literal argument today.)

#### Impact on Existing Tests

None break. Every existing application test uses literal, bracket-literal,
lambda, or parenthesized arguments — all already self-bounding under
`ParsePrefix()` exactly as they were under `ParseExpr(Application)` (see the
Test Impact Summary table below for the full, traced list). No test currently
encodes the buggy "`f g x` = `f(g(x))`" reading — grep confirms no test or
golden example relies on unparenthesized nested application.

---

### Step 2: Evaluator behavior tests (all 6 task behaviors + edge cases)
**Rationale:** Prove the fix end-to-end through the real evaluation pipeline
(parse → flatten → apply), independent of CLI process overhead. These tests
are RED against `main` (arity/type errors) and GREEN once Step 1 lands — no
further production change is needed here, since the bug is entirely in the
parser.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add value-level tests for all 6 behaviors plus 2 edge cases. |

#### Tests to Write FIRST (RED phase)

Add near the existing higher-order block (~line 1940). Use the existing
`EvaluateLast(string)` and `ValueFormatter.Format(CalcValue)` helpers exactly
as used by neighboring tests (e.g. `Evaluate_MapNamedFunction` at line 1883).

```csharp
[Fact] // behavior 1 — the task's observable
public void Evaluate_MultiArgBareIdentifierArgs_ReturnsSum() =>
    Assert.Equal(5L, Assert.IsType<IntegerValue>(
        EvaluateLast("let f x y = x + y; let a = 2; let b = 3; f a b")).Value);

[Fact] // behavior 2 — bare-identifier map arg matches the literal-arg form
public void Evaluate_MapNamedFunctionIdentifierCollection_MatchesLiteralForm()
{
    const string viaVars = "let addTax price = price*1.08; let prices = [10,20,30]; map addTax prices";
    const string viaLiteral = "let addTax price = price*1.08; map addTax [10,20,30]";
    Assert.Equal("[10.8, 21.6, 32.4]", ValueFormatter.Format(EvaluateLast(viaVars)));
    Assert.Equal(ValueFormatter.Format(EvaluateLast(viaLiteral)), ValueFormatter.Format(EvaluateLast(viaVars)));
}

[Fact] // behavior 3
public void Evaluate_DotBareIdentifierArgs_ReturnsScalar() =>
    Assert.Equal("0", ValueFormatter.Format(
        EvaluateLast("let v1 = [1,0,0]; let v2 = [0,1,0]; dot v1 v2")));

[Fact] // behavior 4
public void Evaluate_CrossBareIdentifierArgs_ReturnsVector() =>
    Assert.Equal("[0, 0, 1]", ValueFormatter.Format(
        EvaluateLast("let v1 = [1,0,0]; let v2 = [0,1,0]; cross v1 v2")));

[Fact] // behavior 5 — mixed literal + variable argument, unchanged
public void Evaluate_MixedLiteralIdentifierArg_Unchanged() =>
    Assert.Equal(5L, Assert.IsType<IntegerValue>(
        EvaluateLast("let f x y = x + y; let b = 3; f 2 b")).Value);

[Fact] // behavior 6 — parenthesized-argument regression guard (already worked pre-fix)
public void Evaluate_ReduceParenthesizedArgs_ReturnsMax() =>
    Assert.Equal(30L, Assert.IsType<IntegerValue>(EvaluateLast(
        "let payments = [10,20,30]; reduce (a b -> if a>b then a else b) (first payments) (drop 1 payments)")).Value);

[Fact] // edge case: parenthesized nested call as a non-final argument
public void Evaluate_NestedParenApplication_Composes() =>
    Assert.Equal(10L, Assert.IsType<IntegerValue>(
        EvaluateLast("let inc x = x + 1; let f x y = x * y; let n = 4; f (inc n) 2")).Value);

[Fact] // edge case: three bare-identifier args nest correctly (not just two)
public void Evaluate_ThreeBareIdentifierArgs_ReturnsExpected() =>
    Assert.Equal(9L, Assert.IsType<IntegerValue>(EvaluateLast(
        "let sum3 x y z = x + y + z; let a = 2; let b = 3; let c = 4; sum3 a b c")).Value);
```

Identifier choice note: `inc`/`sum3`/`n`/`a`/`b`/`c` are deliberately
non-unit-symbol names (see Risks §"Unit-symbol collision" below) so these new
tests stay entirely within P1-028's scope and don't incidentally touch the
separate P1-032 bug surface.

#### Impact on Existing Tests

None break — see Test Impact Summary. `Evaluate_MapNamedFunction` (bracket
arg), map/filter/reduce/zipWith/sortBy arity and type guards, and all
`EvaluateProgram_UserFunction` literal-argument cases are unaffected (traced
below).

---

### Step 3: Golden corpus (locks the fix in the "unfakeable" oracle)
**Rationale:** Per DoD, a golden test must lock `f a b`-shaped bare-identifier
calls. The golden layer is generated from `docs/golden/examples.md` /
`calc-unified-spec.md` via `scripts/gen-golden.py`, and CI enforces the
generated TSV is not stale (`gen-golden.py --check`), so the doc edit and the
regeneration must land together.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add bare-identifier-argument `#=>` cases to the existing "User-defined functions", "Linear algebra", and "Higher-order: map and filter" fences. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` after the doc edit; commit the regenerated file (generated artifact, not hand-edited). |

#### Current Code

```markdown
<!-- docs/golden/examples.md:120-130, "User-defined functions" fence -->
## User-defined functions (spec §8, §12) — P1-018

```calc
let f x y = x + y; f 2 3                                              #=> 5
let g x = x^2; g(4)                                                   #=> 16
let g x = x^2; g 4                                                    #=> 16
let area r = pi * r^2; area 5                                         #=> 78.5398163397
let quadratic a b c x = a*x^2 + b*x + c; quadratic 1 -2 1 3          #=> 4
let myabs x = if x < 0 then -x else x; myabs (-7)                     #=> 7
let f x = let y = x * 2; y + 1; f 5                                   #=> 11
```
```

```markdown
<!-- docs/golden/examples.md:449-459, "Linear algebra" fence -->
```calc
det [1, 2; 3, 4]            #=> -2.0
inv [1, 2; 3, 4]            #=> [-2, 1; 1.5, -0.5]
dot [1, 2, 3] [4, 5, 6]     #=> 32
norm [3, 4]                 #=> 5.0
cross [1, 2, 3] [4, 5, 6]   #=> [-3, 6, -3]
solve [2, 1; 5, 3] [4, 7]   #=> [5, -6]
```
```

```markdown
<!-- docs/golden/examples.md:478-486, "Higher-order: map and filter" fence -->
```calc
map (x -> x * 2) [1, 2, 3]                   #=> [2, 4, 6]
map (_ * 2) [1, 2, 3]                         #=> [2, 4, 6]
let double x = x * 2; map double [1, 2, 3]   #=> [2, 4, 6]
filter (_ > 0) [-2, -1, 0, 1, 2]             #=> [1, 2]
filter (_ > 100) [1, 2, 3]                   #=> []
map (_ * 2) [1, 2; 3, 4]                     #=> [2, 4; 6, 8]
```
```

#### New Code

```markdown
## User-defined functions (spec §8, §12) — P1-018

```calc
let f x y = x + y; f 2 3                                              #=> 5
let g x = x^2; g(4)                                                   #=> 16
let g x = x^2; g 4                                                    #=> 16
let area r = pi * r^2; area 5                                         #=> 78.5398163397
let quadratic a b c x = a*x^2 + b*x + c; quadratic 1 -2 1 3          #=> 4
let myabs x = if x < 0 then -x else x; myabs (-7)                     #=> 7
let f x = let y = x * 2; y + 1; f 5                                   #=> 11
let f x y = x + y; let a = 2; let b = 3; f a b                        #=> 5
```
```

```markdown
```calc
det [1, 2; 3, 4]            #=> -2.0
inv [1, 2; 3, 4]            #=> [-2, 1; 1.5, -0.5]
dot [1, 2, 3] [4, 5, 6]     #=> 32
norm [3, 4]                 #=> 5.0
cross [1, 2, 3] [4, 5, 6]   #=> [-3, 6, -3]
solve [2, 1; 5, 3] [4, 7]   #=> [5, -6]
let v1 = [1,0,0]; let v2 = [0,1,0]; dot v1 v2     #=> 0
let v1 = [1,0,0]; let v2 = [0,1,0]; cross v1 v2   #=> [0, 0, 1]
```
```

```markdown
```calc
map (x -> x * 2) [1, 2, 3]                   #=> [2, 4, 6]
map (_ * 2) [1, 2, 3]                         #=> [2, 4, 6]
let double x = x * 2; map double [1, 2, 3]   #=> [2, 4, 6]
filter (_ > 0) [-2, -1, 0, 1, 2]             #=> [1, 2]
filter (_ > 100) [1, 2, 3]                   #=> []
map (_ * 2) [1, 2; 3, 4]                     #=> [2, 4; 6, 8]
let addTax price = price*1.08; let prices = [10,20,30]; map addTax prices   #=> [10.8, 21.6, 32.4]
```
```

#### Tests to Write FIRST (RED phase)

Not applicable in the usual sense — `gen-golden.py` mechanically converts
these doc lines into `[MemberData]`-driven cases consumed by
`tests/Calc.Golden.Tests/SpecGoldenTests.cs`; there is no hand-written test
code to add. The RED state is: add the `#=>` lines, run
`python3 scripts/gen-golden.py --check` (fails, stale), then run
`python3 scripts/gen-golden.py` (regenerates) and `dotnet test
tests/Calc.Golden.Tests` (RED until Step 1's parser fix lands, then GREEN).

#### Impact on Existing Tests

None. All other golden lines are unchanged; regeneration only appends new
rows to `golden-examples.tsv`.

---

### Step 4: Integration tests (real binary — DoD requirement)
**Rationale:** DoD explicitly requires "Integration test exercises the real
binary for the map/dot/cross regression cases," and this is also the task's
literal `observable` command. This is the outermost, slowest layer, so it
comes after the faster unit/golden layers have already isolated any failures.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a `[Theory]` exercising the real `calc` binary via `-e` for all 4 non-lambda behaviors (1-4). |

#### Current Code

```csharp
// tests/Calc.Integration.Tests/CliTests.cs:430-446
    // --- P1-018: user-defined function integration tests ---

    [Theory]
    [InlineData("let f x y = x + y; f 2 3", "5")]
    [InlineData("let g x = x^2; g(4)", "16")]
    [InlineData("let g x = x^2; g 4", "16")]
    [InlineData("let area r = pi * r^2; area 5", "78.5398163397")]
    [InlineData("let quadratic a b c x = a*x^2 + b*x + c; quadratic 1 -2 1 3", "4")]
    [InlineData("let myabs x = if x < 0 then -x else x; myabs (-7)", "7")]
    [InlineData("let f x = let y = x * 2; y + 1; f 5", "11")]
    public void Cli_UserFunction_PrintsResultExit0(string expr, string expected)
    {
        var result = RunCli("-e", expr);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, result.Stdout.Trim());
        Assert.Equal(string.Empty, result.Stderr.Trim());
    }
```

#### New Code

```csharp
    // --- P1-018: user-defined function integration tests ---

    [Theory]
    [InlineData("let f x y = x + y; f 2 3", "5")]
    [InlineData("let g x = x^2; g(4)", "16")]
    [InlineData("let g x = x^2; g 4", "16")]
    [InlineData("let area r = pi * r^2; area 5", "78.5398163397")]
    [InlineData("let quadratic a b c x = a*x^2 + b*x + c; quadratic 1 -2 1 3", "4")]
    [InlineData("let myabs x = if x < 0 then -x else x; myabs (-7)", "7")]
    [InlineData("let f x = let y = x * 2; y + 1; f 5", "11")]
    public void Cli_UserFunction_PrintsResultExit0(string expr, string expected)
    {
        var result = RunCli("-e", expr);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, result.Stdout.Trim());
        Assert.Equal(string.Empty, result.Stderr.Trim());
    }

    // --- P1-028: bound-arity bare-identifier argument integration tests ---

    [Theory]
    [InlineData("let f x y = x + y; let a = 2; let b = 3; f a b", "5")] // task observable
    [InlineData("let addTax price = price*1.08; let prices = [10,20,30]; map addTax prices", "[10.8, 21.6, 32.4]")]
    [InlineData("let v1 = [1,0,0]; let v2 = [0,1,0]; dot v1 v2", "0")]
    [InlineData("let v1 = [1,0,0]; let v2 = [0,1,0]; cross v1 v2", "[0, 0, 1]")]
    public void Cli_BareIdentifierArgs_PrintsResultExit0(string expr, string expected)
    {
        var result = RunCli("-e", expr);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, result.Stdout.Trim());
        Assert.Equal(string.Empty, result.Stderr.Trim());
    }
```

#### Tests to Write FIRST (RED phase)

The `Cli_BareIdentifierArgs_PrintsResultExit0` theory above — RED against
`main` (first case fails with `Error[arity]`, third with `Error[type]`), GREEN
once Step 1 lands.

#### Impact on Existing Tests

None — purely additive; `Cli_UserFunction_PrintsResultExit0`'s existing cases
are untouched.

---

### Step 5: Full regression pass (HIGH BLAST RADIUS — required by DoD)
**Rationale:** The task explicitly flags this as high blast radius since
`ParseApplication`/`CanStartArgument` sit under every application, unit, and
indexing expression in the language. Run last, after the targeted layers have
already given fast, isolated signal.

#### Files to Modify

None — verification only.

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Run the full suite, not a filtered subset:
`ParserTests`, `EvaluatorTests`, `BuiltinFunctionsTests`,
`HigherOrderFunctionsTests`, `SessionTests`, `CliTests`, `Calc.Golden.Tests`.

#### Tests to Write FIRST

None new — this step is the regression gate over Steps 1-4's tests plus the
full pre-existing suite.

#### Impact on Existing Tests

See the Test Impact Summary table below for the complete traced list; expect
zero regressions.

## Deviations From Plan (execute phase)

**Medium correction — one existing test relied on the old nested-application
reading, missed by the plan's grep audit.**
`BuiltinFunctionsTests.cs`'s `Transpose_Twice_IsIdentity` property test built
its input via string interpolation: `$"transpose transpose {literal}"`. This
is exactly the `f g x` bare-identifier-composition shape the fix changes the
meaning of (old: `f(g(x))`; new: `f(g, x)`), but the plan's "grep across
`tests/` and `docs/golden/*.md`" search (see Test Impact Summary and the
"Semantic change with previously zero test coverage" note) did not catch it
because the callee names are constructed via interpolation, not present as a
literal `"transpose transpose"` source string in the file. Running the full
suite after Step 1's implementation surfaced this as a real (not flaky)
failure: `Error[undefined] undefined name 'transpose'; did you mean
'transpose'?`, matching the new grammar's behavior exactly (a bare builtin
name used as an argument is looked up as a value, not treated as a nested
callee).

**Fix:** parenthesize the inner call to match the new, correct grammar:
`transpose (transpose {literal})`. This is the same fix pattern the plan
already prescribes for all other nested-application cases (`f (g x)`). No
production-code or scope change was needed — this is a test-only correction,
committed separately from the implementation commit for traceability.

## Test Impact Summary

Every existing multi-argument-call test was traced by hand against
`ParseArgument() = ParsePrefix()` (replacing `ParseExpr(BindingPower.Application)`).
None rely on a bare-identifier non-final argument or on the old nested
`f g x = f(g(x))` reading, so none break.

| Test File | Test Method | Impact | Why |
|-----------|-------------|--------|-----|
| `ParserTests.cs` | `Parse_MultiArgCall_NestsLeftAssociative` (`f 2 3`) | none | literal args, already atomic under either parse |
| `ParserTests.cs` | `Parse_NegativeArgumentInChain` (`quadratic 1 -2 1 3`) | none | `-2` handled by `ParsePrefix`'s `Minus` case directly |
| `ParserTests.cs` | `Parse_AbsNegativeArgument` (`abs -42`) | none | same as above |
| `ParserTests.cs` | `Parse_Application_BindsTighterThanMul` (`sqrt 49 * 2`) | none | arg `49` is a literal; `* 2` folds in the outer `ParseExpr` loop, unaffected |
| `ParserTests.cs` | `Parse_MapNamedFunctionVector`/`Filter…`/`Reduce…`/`ZipWith…`/`SortBy…` (map/filter/reduce family) | none | 2nd arg is a lambda or `[...]` literal — both already self-bounding; a lambda is never a bare `Identifier`/`FunctionApplication` callee so it never entered the old greedy loop either |
| `ParserTests.cs` | `Parse_ApplicationThenIndex` (`f v[0]` → `(f v)[0]`) | none | arg `v` returns bare under `ParsePrefix` (indexing floor 26 < Application floor 30 either way); `[0]` attaches to `(f v)` in the outer `ParseExpr`, unchanged |
| `ParserTests.cs` | `Parse_FunctionAppThenUnit`/`BuiltinAppThenUnit`/`MultiArgAppThenUnit`/`FunctionAppParenUnit` (`f 5 m`, `sqrt 4 m`, `f 2 3 m`, `f (5 m)`) | none | `CanStartArgument` (untouched) still rejects unit symbol `m` as an argument starter; unit attaches postfix in the outer `ParseExpr`, unchanged |
| `ParserTests.cs` | `Parse_TransposeBracketArg` (`transpose [1,2;3,4]`) | none | `[` accepted via `HeadIsBuiltin`/direct builtin check (untouched); `ParsePrefix` parses the matrix literal the same way `ParseExpr(Application)` did |
| `EvaluatorTests.cs` | `EvaluateProgram_UserFunction` (`f 2 3`, `quadratic 1 -2 1 3`, `g 4`, ...) | none | literal args |
| `EvaluatorTests.cs` | `Evaluate_MapNamedFunction` (`map double [1,2,3]`) | none | bracket arg, protected by `CanStartArgument`'s `LBracket` arm |
| `EvaluatorTests.cs` | `Evaluate_MapNamedFunctionArityTwo_RaisesArity` and other map/filter arity/type guards | none | unaffected paths — arity checking happens in `ApplyCallable`/`ApplyUserFunction`, not the parser |
| `BuiltinFunctionsTests.cs` | `Dot_*`/`Cross_*` (bracket-literal args) | none | `HeadIsBuiltin` still lets `[` in as a 2nd argument; unchanged |
| `CliTests.cs` | `Cli_UserFunction_PrintsResultExit0` (`f 2 3`, `g(4)`, ...) | none | literal/parenthesized args |
| `SessionTests.cs` | `TypeOf_Function_ReportsArity` (`let f x y = x + y`) | none | function *definition* parsing untouched — only application-argument parsing changed |
| `docs/golden/examples.md` (existing dot/cross/map rows, bracket args) | golden | none | bracket-literal args, unchanged parse |

**Semantic change with previously zero test coverage:** unparenthesized
`f g x` (all bare identifiers, 2+ args, none literal/bracket/lambda) now means
`f(g, x)` instead of the old buggy-and-unintentional `f(g(x))`. A grep across
`tests/` and `docs/golden/*.md` found no test or golden example relying on the
old nested reading; this is exactly the fix's intended effect and is what
Steps 1 and 2's new tests lock in.

## Risks and Edge Cases

- **Risk: high blast radius** (`ParseApplication`/`CanStartArgument` underlie
  every application, indexing, and unit-attachment expression) → **Mitigation:**
  the actual code change is a single call-site swap
  (`ParseExpr(BindingPower.Application)` → `ParseArgument()`, itself just
  `ParsePrefix()`) plus a comment; `CanStartArgument` is untouched; Step 5 runs
  the complete existing suite plus all new tests before this is considered
  done.

- **Edge case: zero-arity (plain scalar) arguments must not try to consume
  further tokens** (`f a b` where `a`, `b` are scalars) → **Handling:** under
  `ParsePrefix`, a bare identifier returns immediately without entering any
  application loop, so it structurally cannot consume `b`. This is the direct
  fix; covered by behavior 1 and the Step 1 AST-shape test.

- **Edge case: passing a function by name as a value** (`map addTax prices`)
  → **Handling:** unaffected. `ApplyCallable`/`ApplyCallable2` in the evaluator
  already resolve an `Identifier` argument to a `FunctionValue`; after the fix,
  `map addTax prices` parses to the flat `map(addTax, prices)` the evaluator
  expects. (Bare *builtin* names as first-class values, e.g. `map sqrt xs`,
  remain unsupported by existing design and are out of scope here.)

- **Edge case: nested calls** (`f (g a) b`) → **Handling:** parenthesized
  sub-expressions are parsed by `ParsePrefix`'s `LParen` arm (which internally
  calls `ParseExpr(0)`, its own fully-bounded sub-parse), so nesting still
  works exactly as today — only *unparenthesized* nesting changes meaning.
  Covered by the Step 1 `Parse_NestedApplication_RequiresParens` test and the
  Step 2 `Evaluate_NestedParenApplication_Composes` test.

- **Edge case: unit-symbol / bound-identifier collisions** (e.g. `s`, `g`, `m`,
  `N`, `K`, `L`, `T`, `A`, `B`, `F`, `V`, `W`, `H` and their SI-prefixed forms
  are registered unit symbols in `src/Calc.Core/Units/units.tsv`, matched
  case-sensitively via `StringComparer.Ordinal`) → **Handling:** none of the
  task's own behavior examples (`f`, `a`, `b`, `v1`, `v2`, `prices`, `addTax`,
  `payments`) collide with a unit symbol. All new tests added in this plan use
  non-colliding identifiers (`inc`, `sum3`, `n`, `c`, etc.) so this plan's test
  additions never depend on — or risk masking — the separate unit-collision
  bug. This is deliberate: it keeps P1-028's regression surface clean of
  P1-032's bug (next item).

- **P1-032 compatibility (required cross-check per task scope note):** P1-032
  is a separate, not-yet-planned backlog task about `CanStartArgument`'s
  `TokenKind.Identifier => _units.Resolve(Current.Lexeme) is null` arm (line
  693) wrongly refusing a bound variable that shares a name with a unit symbol
  (e.g. `det A` with `A` bound) as a valid argument. This plan **does not
  modify `CanStartArgument` at all** — the fix here changes only *how much* an
  already-accepted argument consumes (`ParseArgument`), never *whether* a
  token is accepted as an argument start. Consequences: (a) P1-032's bug is
  neither fixed nor worsened by this change; (b) choosing the "argument = atom"
  approach over a parser-side arity/scope table is itself P1-032-friendly,
  since a scope-tracking approach would have put new scope-awareness in the
  same argument-boundary code that P1-032's eventual fix must also touch,
  risking two conflicting notions of "does the parser know about this binding
  yet." Keeping this fix orthogonal (argument granularity vs. argument
  admissibility) means P1-032 can later change line 693's predicate
  independently with no interaction effects. No P1-032 behavior tests are
  added by this plan.

- **Known limitation, explicitly out of scope (do not fix here):** two other
  call sites still parse a sub-expression through the greedy
  `ParseExpr(BindingPower.Application)`/`ParseApplication` path and could in
  principle over-consume on contrived input, but neither has any
  behavior/task/test coverage and touching them would widen this task's blast
  radius beyond its stated scope: (1) the unary-minus operand in `ParsePrefix`
  (`ParseExpr(BindingPower.UnaryPrefix)`, e.g. `abs -a b`), and (2)
  `withUnit`'s value argument (`ParseExpr(BindingPower.Application)` at line
  204, e.g. `withUnit K f x`). If either turns out to matter, it should be
  filed as its own follow-up task rather than folded into this fix.

- **Risk: golden corpus drift** → **Mitigation:** CI runs
  `gen-golden.py --check`; Step 3 requires running
  `python3 scripts/gen-golden.py` after editing `docs/golden/examples.md` and
  committing the regenerated `golden-examples.tsv`, with expected strings
  matched byte-for-byte against `ValueFormatter` output conventions (verified
  against existing rows, e.g. `[-3, 6, -3]`, `[2, 4, 6]`).

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification (from the task YAML):

```bash
dotnet run --project src/Calc.Cli -- -e "let f x y = x + y; let a = 2; let b = 3; f a b"
# expected: 5
```

Additional behavior spot-checks:

```bash
dotnet run --project src/Calc.Cli -- -e "let addTax price = price*1.08; let prices = [10,20,30]; map addTax prices"
# expected: [10.8, 21.6, 32.4]
dotnet run --project src/Calc.Cli -- -e "let v1 = [1,0,0]; let v2 = [0,1,0]; dot v1 v2"
# expected: 0
dotnet run --project src/Calc.Cli -- -e "let v1 = [1,0,0]; let v2 = [0,1,0]; cross v1 v2"
# expected: [0, 0, 1]
```
