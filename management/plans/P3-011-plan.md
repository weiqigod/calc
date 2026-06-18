# Implementation Plan: P3-011

## Overview

Add three higher-order built-ins — `reduce FUNCTION INITIAL COLLECTION` (left fold), `zipWith FUNCTION VECTOR VECTOR` (length-checked element-wise combine), and `sortBy KEYFN VECTOR` (stable sort by computed key) — to the evaluator, reusing the lambda-as-AST dispatch machinery built for `map`/`filter` in P3-010.

## Task Details
- **ID:** P3-011
- **Title:** Higher-order: reduce, zipWith, sortBy
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-010 | Higher-order: map, filter (lambda dispatch) | done |

## Key Architectural Decisions

1. **Single source of truth for the name set.** Higher-order built-ins are recognised via `HigherOrderFunctions.IsHigherOrder`, which both the parser (`HeadIsHigherOrder` → accepts `[...]` as an argument) and the evaluator (`EvaluateApplication` intercept) key off. Adding the three names to `HigherOrderFunctions.All` is the *only* wiring needed — **the parser requires no changes**.
2. **Reuse the existing apply helpers; add one new 2-arg variant.** `sortBy`'s key function is 1-arg, so it reuses the existing `ApplyCallable`. `reduce`/`zipWith` need a binary callable, so a new `ApplyCallable2` mirrors `ApplyCallable` exactly (lambda / named-`FunctionValue` / undefined / type paths) but requires arity 2.
3. **Ternary vs binary arity split inside `EvaluateHigherOrder`.** The existing method hard-codes `args.Length != 2` and pre-evaluates `args[1]` as the collection. `reduce`/`zipWith` take 3 args, so the method is restructured to branch on `name is "reduce" or "zipWith"` (ternary, evaluate args[1] and args[2]) before the existing binary path used by `map`/`filter`/`sortBy`.
4. **Stable sort, computed-key-once.** `sortBy` uses LINQ `OrderBy` (documented stable). `Array.Sort`/`List.Sort` are NOT stable and must not be used. Keys are precomputed once per element (Schwartzian transform) so the key lambda is invoked exactly `n` times, not `O(n log n)` times.
5. **Ascending key order.** `sortBy KEYFN` orders ascending by `KEYFN(element)`. `sortBy (_ * -1) [3,1,4]`: keys `[-3,-1,-4]` ascending → `[-4,-3,-1]` → originals `[4,3,1]`. Verified against the observable.
6. **Unit-aware key comparison, reusing `ReconcileForComparison`.** The sort comparer reuses the evaluator's unit-aware `ReconcileForComparison` (same numeric/unit semantics as `<`). Non-numeric keys (boolean/complex/string) raise `ErrorKind.Type` exactly as `<` would.
7. **Defensive NaN-key guard (decision).** `ReconcileForComparison` is normally reached only after `EvaluateRelational`'s NaN short-circuit (line 1882). The sort comparer calls it directly, bypassing that guard, so a `NaNValue` key would hit `ToComparable`'s default arm and throw a bare `InvalidOperationException` (a programmer-bug exception reaching a user). **Decision:** add a cheap `NaNValue` guard at the top of the comparer that raises `CalcError(ErrorKind.Domain, …)`. No P3-011 behavior requires NaN keys, but this keeps the failure modelled rather than leaking an exception.
8. **`Calc.Core` boundary preserved.** All production changes are private members inside `Evaluator.cs` plus three strings in `HigherOrderFunctions.cs` and help text in `Calc.Repl`/`Calc.Cli`. Zero new I/O dependency in `Calc.Core`.

## Implementation Steps

### Step 1: Register the three names as higher-order built-ins
**Rationale:** Smallest possible change; additive and inert until the evaluator handles the names, and it automatically unblocks the parser's bracket-argument acceptance.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/HigherOrderFunctions.cs` | modify | Add `reduce`, `zipWith`, `sortBy` to the `All` set; update XML doc |
| `tests/Calc.Core.Tests/HigherOrderFunctionsTests.cs` | modify | Move `reduce` from the false theory to the true theory; add `zipWith`, `sortBy` to true |

#### Current Code
```csharp
private static readonly IReadOnlySet<string> All =
    new HashSet<string>(StringComparer.Ordinal) { "map", "filter" };
```

#### New Code
```csharp
private static readonly IReadOnlySet<string> All =
    new HashSet<string>(StringComparer.Ordinal) { "map", "filter", "reduce", "zipWith", "sortBy" };
```
(Also update the XML summary's parenthetical to read `(map, filter, reduce, zipWith, sortBy, …)`.)

#### Tests to Write FIRST (RED phase)
In `HigherOrderFunctionsTests.cs`, add to the existing `IsHigherOrder_KnownNames_ReturnsTrue` theory (lines 9–10 currently `map`/`filter`):
```csharp
[InlineData("reduce")]
[InlineData("zipWith")]
[InlineData("sortBy")]
```

#### Impact on Existing Tests
- `IsHigherOrder_UnknownName_ReturnsFalse` — **WILL BREAK**. Line 16 currently has `[InlineData("reduce")]` asserting `reduce` is NOT higher-order. Remove that line (keep `sqrt`, `Map` — case-sensitive — as false cases).

---

### Step 2: Lock parser AST shape (tests only, no production change)
**Rationale:** Cheap insurance that the 3-arg chain (`reduce`), the two-vector chain (`zipWith`), and the underscore-lambda desugar (`sortBy`) flatten correctly with zero parser changes. Confirms decision #1 before touching the evaluator.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add 3 AST-shape facts after the P3-010 lambda block |

#### Tests to Write FIRST (RED→GREEN immediately, since parser already supports this)
```csharp
[Fact]
public void Parse_ReduceLambdaInitVector_ProducesThreeArgApplication()
{
    var program = ParseProgram("reduce (x y -> x + y) 0 [1, 2, 3, 4]");
    var app = Assert.IsType<FunctionApplication>(program.Statements[0]);   // arg3 = [v]
    Assert.IsType<VectorLiteral>(app.Argument);
    var l2 = Assert.IsType<FunctionApplication>(app.Callee);               // arg2 = 0
    var l1 = Assert.IsType<FunctionApplication>(l2.Callee);                // arg1 = λ
    Assert.IsType<ArrowLambda>(l1.Argument);
    Assert.Equal("reduce", Assert.IsType<Identifier>(l1.Callee).Name);
}

[Fact]
public void Parse_ZipWithLambdaTwoVectors_ProducesThreeArgApplication()
{
    var program = ParseProgram("zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]");
    var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
    Assert.IsType<VectorLiteral>(app.Argument);                           // arg3 = [4,5,6]
    var l2 = Assert.IsType<FunctionApplication>(app.Callee);
    Assert.IsType<VectorLiteral>(l2.Argument);                            // arg2 = [1,2,3]
}

[Fact]
public void Parse_SortByUnderscoreVector_DesugarsToOneArgLambda()
{
    var program = ParseProgram("sortBy (_ * -1) [3, 1, 4]");
    var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
    var inner = Assert.IsType<FunctionApplication>(app.Callee);
    var lambda = Assert.IsType<ArrowLambda>(inner.Argument);
    Assert.Single(lambda.Params);
    Assert.IsType<VectorLiteral>(app.Argument);
}
```
(Note: confirm the exact AST type names — `FunctionApplication`/`VectorLiteral`/`ArrowLambda`/`Identifier` — and `.Argument`/`.Callee`/`.Params` member names against the actual P3-010 parser tests during execution; adjust if they differ.)

#### Impact on Existing Tests
- None. New facts only.

---

### Step 3: Implement the three built-ins in the evaluator
**Rationale:** The core behavior. All private additions inside `Evaluator.cs`; the dispatch fires only for the three new names, so blast radius is contained.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Restructure `EvaluateHigherOrder`; add `EvalReduce`, `EvalZipWith`, `EvalSortBy`, `ApplyCallable2`, nested `SortKeyComparer`; add `using System.Linq;` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add the P3-011 unit-test block |

#### Current Code (`EvaluateHigherOrder`, lines 603–622)
```csharp
    private CalcValue EvaluateHigherOrder(
        string name, ImmutableArray<Expr> args, SourceSpan span, Environment env)
    {
        if (args.Length != 2)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'{name}' requires 2 arguments (a function and a collection), got {args.Length}");
        }

        var fnArg = args[0];
        var collection = Evaluate(args[1], env);

        return name switch
        {
            "map" => EvalMap(fnArg, collection, span, env),
            "filter" => EvalFilter(fnArg, collection, span, env),
            _ => throw new InvalidOperationException($"'{name}' is not a higher-order built-in"),
        };
    }
```

#### New Code (`EvaluateHigherOrder`)
```csharp
    private CalcValue EvaluateHigherOrder(
        string name, ImmutableArray<Expr> args, SourceSpan span, Environment env)
    {
        // reduce/zipWith are ternary: (function, X, Y). Handle them before the binary
        // path so their arity guard and argument evaluation differ from map/filter/sortBy.
        if (name is "reduce" or "zipWith")
        {
            if (args.Length != 3)
            {
                throw new CalcError(
                    ErrorKind.Arity, span,
                    $"'{name}' requires 3 arguments (a function and two operands), got {args.Length}");
            }

            return name switch
            {
                "reduce" => EvalReduce(args[0], Evaluate(args[1], env), Evaluate(args[2], env), span, env),
                "zipWith" => EvalZipWith(args[0], Evaluate(args[1], env), Evaluate(args[2], env), span, env),
                _ => throw new InvalidOperationException($"'{name}' is not a ternary higher-order built-in"),
            };
        }

        // map/filter/sortBy are binary: (function, collection).
        if (args.Length != 2)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'{name}' requires 2 arguments (a function and a collection), got {args.Length}");
        }

        var fnArg = args[0];
        var collection = Evaluate(args[1], env);

        return name switch
        {
            "map" => EvalMap(fnArg, collection, span, env),
            "filter" => EvalFilter(fnArg, collection, span, env),
            "sortBy" => EvalSortBy(fnArg, collection, span, env),
            _ => throw new InvalidOperationException($"'{name}' is not a higher-order built-in"),
        };
    }
```

#### New Methods (add after `EvalFilter`, ~line 693)
```csharp
    // reduce f init coll: left fold. acc starts at init; for each element e,
    // acc = f(acc, e). reduce f init [] → init unchanged (engineering §14.4).
    private CalcValue EvalReduce(
        Expr fnArg, CalcValue init, CalcValue collection, SourceSpan span, Environment env)
    {
        if (collection is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"reduce requires a vector, not a {TypeName.Of(collection)}",
                hint: "reduce folds a 2-argument function over a vector, e.g. reduce (x y -> x + y) 0 [1, 2, 3]");
        }

        var acc = init;
        foreach (var element in v.Elements)
        {
            acc = ApplyCallable2(fnArg, acc, element, span, env);
        }

        return acc;
    }

    // zipWith f a b: result[i] = f(a[i], b[i]). Unequal lengths → DimensionMismatch.
    private CalcValue EvalZipWith(
        Expr fnArg, CalcValue first, CalcValue second, SourceSpan span, Environment env)
    {
        if (first is not VectorValue a)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"zipWith requires two vectors; the first argument is a {TypeName.Of(first)}",
                hint: "zipWith combines two vectors element-by-element, e.g. zipWith (x y -> x + y) [1, 2] [3, 4]");
        }

        if (second is not VectorValue b)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"zipWith requires two vectors; the second argument is a {TypeName.Of(second)}",
                hint: "zipWith combines two vectors element-by-element, e.g. zipWith (x y -> x + y) [1, 2] [3, 4]");
        }

        if (a.Elements.Length != b.Elements.Length)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"zipWith requires equal-length vectors, but got lengths {a.Elements.Length} and {b.Elements.Length}",
                hint: "both vectors must have the same number of elements");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(a.Elements.Length);
        for (var i = 0; i < a.Elements.Length; i++)
        {
            builder.Add(ApplyCallable2(fnArg, a.Elements[i], b.Elements[i], span, env));
        }

        return new VectorValue(builder.MoveToImmutable());
    }

    // sortBy keyFn coll: stable ascending sort by the computed key keyFn(element).
    // Keys are compared with the same unit-aware ordering as `<`. LINQ OrderBy is stable.
    private CalcValue EvalSortBy(Expr fnArg, CalcValue collection, SourceSpan span, Environment env)
    {
        if (collection is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"sortBy requires a vector, not a {TypeName.Of(collection)}",
                hint: "sortBy orders a vector by a computed key, e.g. sortBy (_ * -1) [3, 1, 4]");
        }

        // Schwartzian transform: compute each key exactly once, then stable-sort.
        var keyed = new (CalcValue Element, CalcValue Key)[v.Elements.Length];
        for (var i = 0; i < v.Elements.Length; i++)
        {
            keyed[i] = (v.Elements[i], ApplyCallable(fnArg, v.Elements[i], span, env));
        }

        var sorted = keyed
            .OrderBy(pair => pair.Key, new SortKeyComparer(this, span))
            .Select(pair => pair.Element)
            .ToImmutableArray();

        return new VectorValue(sorted);
    }
```

#### New `ApplyCallable2` (add after `ApplyCallable`, ~line 757 — mirror of `ApplyCallable`, arity 2)
```csharp
    // Apply a 2-argument callable to two element values in a child environment.
    // Mirror of ApplyCallable for the binary callables used by reduce and zipWith.
    private CalcValue ApplyCallable2(
        Expr fnArg, CalcValue first, CalcValue second, SourceSpan span, Environment env)
    {
        switch (fnArg)
        {
            case ArrowLambda lambda:
                if (lambda.Params.Length != 2)
                {
                    throw new CalcError(
                        ErrorKind.Arity, span,
                        $"this lambda takes {lambda.Params.Length} arguments, but a 2-argument function is required here",
                        hint: "reduce and zipWith pass two values; use a two-parameter lambda, e.g. (x y -> x + y)");
                }

                var lambdaScope = env.Bind(lambda.Params[0], first).Bind(lambda.Params[1], second);
                return Evaluate(lambda.Body, lambdaScope);

            case Identifier id when env.TryLookup(id.Name, out var bound) && bound is Types.FunctionValue calledFn:
                if (calledFn.Parameters.Length != 2)
                {
                    throw new CalcError(
                        ErrorKind.Arity, span,
                        $"'{calledFn.Name}' requires {calledFn.Parameters.Length} arguments, but a 2-argument function is required here");
                }

                var scope = calledFn.Closure
                    .Bind(calledFn.Parameters[0], first)
                    .Bind(calledFn.Parameters[1], second);
                try
                {
                    foreach (var statement in calledFn.Body.Statements)
                    {
                        scope = EvaluateBodyStatement(statement, scope);
                    }

                    return Evaluate(calledFn.Body.Return, scope);
                }
                catch (CalcError error)
                {
                    throw error.WithCallSite(new CallFrame(calledFn.Name, span.Line));
                }

            case Identifier id when !env.TryLookup(id.Name, out _):
                throw BuildUndefinedError(id.Name, span, env);

            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    "the first argument to reduce/zipWith must be a 2-argument function or lambda",
                    hint: "pass a lambda (x y -> ...) or a named 2-parameter function");
        }
    }
```
(Confirm the exact shapes of the named-`FunctionValue` path against `ApplyCallable` lines 717–757 during execution — `calledFn.Body.Statements`, `calledFn.Body.Return`, `EvaluateBodyStatement`, `error.WithCallSite`, `CallFrame` — and copy them verbatim with the second binding added.)

#### New nested comparer (add at the end of the `Evaluator` class)
```csharp
    // Orders sortBy keys with the same unit-aware numeric semantics as `<`. A NaN key is
    // a Domain error here (ReconcileForComparison is reached directly, so it bypasses the
    // NaN short-circuit in EvaluateRelational). Non-numeric keys raise Type via ToComparable.
    private sealed class SortKeyComparer(Evaluator owner, SourceSpan span) : IComparer<CalcValue>
    {
        public int Compare(CalcValue? x, CalcValue? y)
        {
            if (x is NaNValue || y is NaNValue)
            {
                throw new CalcError(
                    ErrorKind.Domain, span,
                    "sortBy cannot order a NaN key",
                    hint: "the key function produced NaN for an element; filter NaNs out first");
            }

            var (a, b) = owner.ReconcileForComparison(x!, y!, BinaryOperator.Lt, span);
            return a.CompareTo(b);
        }
    }
```

#### Add to usings (line 1 region of `Evaluator.cs`)
```csharp
using System.Linq;
```

#### Tests to Write FIRST (RED phase) — `tests/Calc.Core.Tests/EvaluatorTests.cs`
```csharp
// P3-011: higher-order reduce/zipWith/sortBy

[Theory]
[InlineData("reduce (x y -> x + y) 0 [1, 2, 3, 4]", "10")]      // behavior 1: left-fold sum
[InlineData("reduce (x y -> x * y) 1 [1, 2, 3, 4]", "24")]      // behavior 2: product
[InlineData("reduce (acc x -> acc + x^2) 0 [1, 2, 3]", "14")]   // behavior 3: sum of squares
[InlineData("reduce (x y -> x + y) 0 []", "0")]                 // behavior 4: empty → init
[InlineData("reduce (x y -> x + y) 5 []", "5")]                 // empty → non-zero init
[InlineData("zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]", "[5, 7, 9]")]  // behavior 5
[InlineData("zipWith (x y -> x * y) [1, 2, 3] [4, 5, 6]", "[4, 10, 18]")]
[InlineData("zipWith (x y -> x + y) [] []", "[]")]              // edge: two empties → empty
[InlineData("sortBy (_ * -1) [3, 1, 4]", "[4, 3, 1]")]          // behavior 6: descending via key
[InlineData("sortBy (x -> x) [3, 1, 4]", "[1, 3, 4]")]          // ascending identity key
[InlineData("sortBy (_ * -1) []", "[]")]                        // edge: empty → empty
[InlineData("sortBy (_ * -1) [7]", "[7]")]                      // edge: single element
public void Evaluate_HigherOrderReduceZipSort_ProducesExpected(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Fact] // behavior 7: unequal-length zipWith → DimensionMismatch
public void Evaluate_ZipWithUnequalLengths_RaisesDimensionMismatch() =>
    Assert.Equal(ErrorKind.DimensionMismatch,
        Assert.Throws<CalcError>(() => Evaluate("zipWith (x y -> x + y) [1, 2] [4, 5, 6]")).Kind);

[Fact] // behavior 8: arity-1 function to reduce → Arity
public void Evaluate_ReduceArityOneLambda_RaisesArity() =>
    Assert.Equal(ErrorKind.Arity,
        Assert.Throws<CalcError>(() => Evaluate("reduce (x -> x) 0 [1, 2, 3]")).Kind);

[Fact] // named 2-arg function works with reduce
public void Evaluate_ReduceNamedFunction_ProducesExpected() =>
    Assert.Equal("10",
        ValueFormatter.Format(EvaluateLast("let add x y = x + y; reduce add 0 [1, 2, 3, 4]")));

[Fact] // named 1-arg function to zipWith → Arity
public void Evaluate_ZipWithNamedFunctionArityOne_RaisesArity() =>
    Assert.Equal(ErrorKind.Arity,
        Assert.Throws<CalcError>(() => EvaluateLast("let neg x = -x; zipWith neg [1, 2] [3, 4]")).Kind);

[Fact] // reduce on a non-vector → Type
public void Evaluate_ReduceOnScalar_RaisesType() =>
    Assert.Equal(ErrorKind.Type,
        Assert.Throws<CalcError>(() => Evaluate("reduce (x y -> x + y) 0 5")).Kind);

[Fact] // zipWith first arg not a vector → Type
public void Evaluate_ZipWithScalarOperand_RaisesType() =>
    Assert.Equal(ErrorKind.Type,
        Assert.Throws<CalcError>(() => Evaluate("zipWith (x y -> x + y) 5 [1, 2]")).Kind);

[Fact] // sortBy on a non-vector → Type
public void Evaluate_SortByOnScalar_RaisesType() =>
    Assert.Equal(ErrorKind.Type,
        Assert.Throws<CalcError>(() => Evaluate("sortBy (_ * -1) 5")).Kind);

[Fact] // sortBy with arity-2 key lambda → Arity (reuses 1-arg ApplyCallable guard)
public void Evaluate_SortByArityTwoKey_RaisesArity() =>
    Assert.Equal(ErrorKind.Arity,
        Assert.Throws<CalcError>(() => Evaluate("sortBy (x y -> x + y) [3, 1, 4]")).Kind);

[Fact] // reduce missing the collection (2 args) → Arity
public void Evaluate_ReduceMissingCollection_RaisesArity() =>
    Assert.Equal(ErrorKind.Arity,
        Assert.Throws<CalcError>(() => Evaluate("reduce (x y -> x + y) 0")).Kind);

[Fact] // unknown identifier as reduce function → Undefined (not Type)
public void Evaluate_ReduceUnknownIdentifier_RaisesUndefined() =>
    Assert.Equal(ErrorKind.Undefined,
        Assert.Throws<CalcError>(() => Evaluate("reduce nope 0 [1, 2, 3]")).Kind);

[Fact] // sortBy is a STABLE sort: equal keys preserve input order
public void Evaluate_SortByStable_PreservesInputOrderForEqualKeys() =>
    Assert.Equal("[3, 1, 4]",
        ValueFormatter.Format(Evaluate("sortBy (_ * 0) [3, 1, 4]")));

[Fact] // sortBy with mixed integer/float elements compares by value
public void Evaluate_SortByMixedNumeric_OrdersByValue() =>
    Assert.Equal("[1, 2.5, 4]",
        ValueFormatter.Format(Evaluate("sortBy (x -> x) [2.5, 4, 1]")));

[Fact] // property-style: reduce + over a range equals the closed-form sum
public void Evaluate_ReduceSumOverRange_EqualsClosedForm() =>
    Assert.Equal("55",
        ValueFormatter.Format(Evaluate("reduce (x y -> x + y) 0 [1..10]")));
```
(Confirm the test-helper names `Evaluate(string)` / `EvaluateLast(string)` and `ValueFormatter.Format` against the existing P3-010 evaluator-test block during execution; the range literal `[1..10]` test should be kept only if range literals are already supported — drop it otherwise.)

#### Impact on Existing Tests
- None beyond Step 1. The intercept fires only for the three new names; `BuiltinFunctions.IsBuiltin` stays false for them; `map`/`filter` paths unchanged.
- `WarnIfShadowsBuiltin` already includes `HigherOrderFunctions.IsHigherOrder`, so `let sortBy x = …` now emits a shadow warning automatically — consistent, no extra work, but check no existing shadow test asserts the *absence* of a warning for these names.

---

### Step 4: Update help text
**Rationale:** Doc-only, isolated; a DoD requirement (`:help` lists the three names) and required for the integration `--help` test.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | modify | Extend the higher-order paragraph in `HelpText()` (~lines 159–160) |
| `src/Calc.Cli/Program.cs` | modify | Extend the higher-order block in `HelpText()` (~lines 205–209) |

#### New Code (append to the higher-order section in both — wording adapted to each file's existing style)
```
reduce folds a 2-argument function over a vector with an initial accumulator
  (reduce (x y -> x + y) 0 [1, 2, 3, 4] is 10; reduce f init [] is init).
zipWith combines two equal-length vectors element-by-element
  (zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6] is [5, 7, 9]); unequal lengths are an error.
sortBy orders a vector ascending by a computed key
  (sortBy (_ * -1) [3, 1, 4] is [4, 3, 1]).
```

#### Impact on Existing Tests
- If any test asserts the help text by *exact* string match (not substring), it breaks — update the expected string. P3-010 used substring `Assert.Contains`, so a break is unlikely; verify during execution.

---

### Step 5: Golden examples
**Rationale:** DoD requires a golden test for the spec §7/§16 reduce/zipWith/sortBy examples. The golden mechanism is success-only (`#=>`); error forms are locked by a hand-written test.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `## Higher-order: reduce, zipWith, sortBy (P3-011)` section with `#=>` examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` (writes the TSV; CI runs `--check`) |
| `tests/Calc.Golden.Tests/ReduceZipWithGoldenTests.cs` | create | Hand-written error-form golden (DimensionMismatch, Arity) |

#### Golden examples to add (`docs/golden/examples.md`, inside a ```calc fence)
```
reduce (x y -> x + y) 0 [1, 2, 3, 4]          #=> 10
reduce (x y -> x * y) 1 [1, 2, 3, 4]          #=> 24
reduce (acc x -> acc + x^2) 0 [1, 2, 3]       #=> 14
reduce (x y -> x + y) 0 []                    #=> 0
zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]    #=> [5, 7, 9]
sortBy (_ * -1) [3, 1, 4]                      #=> [4, 3, 1]
```
Do NOT add the §16 compound-interest example (`# ≈ 12440.9` — `≈` is non-deterministic / not a `#=>` oracle) nor the multi-statement `let payments = …; reduce …` example (outside the single-line golden mechanism — cover via integration if desired).

#### Hand-written error golden (`tests/Calc.Golden.Tests/ReduceZipWithGoldenTests.cs`, mirror `LambdaGoldenTests.cs`)
```csharp
using Calc.Core;
using Calc.Core.Errors;
using Xunit;

namespace Calc.Golden.Tests;

public class ReduceZipWithGoldenTests
{
    [Theory]
    [InlineData("zipWith (x y -> x + y) [1, 2] [4, 5, 6]", "dimension-mismatch")]
    [InlineData("reduce (x -> x) 0 [1, 2, 3]", "arity")]
    public void SpecHigherOrderError_RaisesDocumentedKind(string input, string expectedKind)
    {
        var result = Interpreter.TryRun(input);
        Assert.NotNull(result.Error);
        Assert.Equal(expectedKind, ErrorFormatter.KindToken(result.Error!.Kind));
    }
}
```
(Confirm the exact `Interpreter.TryRun` / `ErrorFormatter.KindToken` API against the existing `LambdaGoldenTests.cs` during execution and copy its shape.)

#### Impact on Existing Tests
- Golden TSV `--check` will be stale until regenerated — regenerate and commit the TSV.

---

### Step 6: Integration tests (real binary)
**Rationale:** DoD requires an integration test exercising the real binary for reduce + zipWith + reduce-empty.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add the P3-011 CLI block using `RunCli` |

#### Tests to Write FIRST
```csharp
[Theory]
[InlineData("reduce (x y -> x + y) 0 [1, 2, 3, 4]", "10")]
[InlineData("reduce (x y -> x * y) 1 [1, 2, 3, 4]", "24")]
[InlineData("reduce (x y -> x + y) 0 []", "0")]               // reduce-empty via the real binary
[InlineData("zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]", "[5, 7, 9]")]
[InlineData("sortBy (_ * -1) [3, 1, 4]", "[4, 3, 1]")]
public void Cli_ReduceZipSort_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_ZipWithUnequalLengths_WritesDimensionMismatchExit3()
{
    var result = RunCli("-e", "zipWith (x y -> x + y) [1, 2] [4, 5, 6]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[dimension-mismatch]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_ReduceArityOneFunction_WritesArityErrorExit3()
{
    var result = RunCli("-e", "reduce (x -> x) 0 [1, 2, 3]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[arity]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_Help_AdvertisesReduceZipSort()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("reduce", result.Stdout);
    Assert.Contains("zipWith", result.Stdout);
    Assert.Contains("sortBy", result.Stdout);
}
```
(Confirm `RunCli` signature and the runtime-error exit code — the plan assumes `3` — against existing P3-010 integration tests during execution.)

#### Impact on Existing Tests
- None. New tests only.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/HigherOrderFunctionsTests.cs` | `IsHigherOrder_UnknownName_ReturnsFalse` | breaks | Remove `[InlineData("reduce")]` (line 16) |
| `tests/Calc.Core.Tests/HigherOrderFunctionsTests.cs` | `IsHigherOrder_KnownNames_ReturnsTrue` | extend | Add `reduce`/`zipWith`/`sortBy` true cases |
| `tests/Calc.Core.Tests/ParserTests.cs` | new facts | add | 3 AST-shape facts |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new P3-011 block | add | ~18 unit assertions |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | stale | Regenerate + commit |
| `tests/Calc.Golden.Tests/ReduceZipWithGoldenTests.cs` | new | add | Error-form golden |
| `tests/Calc.Integration.Tests/CliTests.cs` | new P3-011 block | add | CLI/exit-code tests |
| Help-text exact-match assertions (if any) | — | possibly breaks | Update expected strings (likely substring → none) |
| All other tests | — | none | — |

## Risks and Edge Cases

- **Risk:** `EvaluateHigherOrder` hard-codes binary arity → **Mitigation:** restructure to branch ternary (reduce/zipWith) before binary (map/filter/sortBy).
- **Risk:** Non-stable sort reorders equal keys → **Mitigation:** LINQ `OrderBy` (stable); explicit stability test; never `Array.Sort`/`List.Sort`.
- **Risk:** Key lambda invoked `O(n log n)` times / side-effects → **Mitigation:** Schwartzian transform — compute each key once.
- **Edge case:** NaN sort key bypasses the relational NaN short-circuit and would throw a bare `InvalidOperationException` → **Handling:** `SortKeyComparer` guards `NaNValue` and raises `CalcError(ErrorKind.Domain, …)` (decision #7).
- **Edge case:** `reduce f init []` → `foreach` over 0 elements leaves `acc = init` (tested zero + non-zero init).
- **Edge case:** `zipWith [] []` → loop runs 0 times → empty vector (tested).
- **Edge case:** unequal-length zipWith → `DimensionMismatch` (behavior 6, tested).
- **Edge case:** arity-1/3 function to reduce/zipWith → `Arity` via `ApplyCallable2`; arity-2 key to sortBy → `Arity` via `ApplyCallable` (tested).
- **Edge case:** non-vector arg → `Type`; unknown identifier as function → `Undefined` (tested).
- **Edge case:** mixed `IntegerValue`/`ScalarValue` keys → `ToComparable` coerces both to `decimal`, compares by value (tested).
- **Deferred (per task scope):** unit-aware `sortBy` specifics → works via element compare through `ReconcileForComparison`; dedicated unit-sorting is `sort` (P3-019). Do NOT add unit-sorting tests or the §16 unit example.
- **Risk:** AST type/member names or test-helper names assumed from P3-010 differ → **Mitigation:** all assumed names flagged inline to verify against the actual P3-010 test/parser files during execution.

## Deviations

### Medium Correction: Named-function parsing ambiguity with scalar init

The plan's test `Evaluate_ReduceNamedFunction_ProducesExpected` assumed `reduce add 0 [1,2,3,4]` would work with a named function. During execution, a parsing ambiguity was discovered: when a bare Identifier (like `add`) appears in the function position for `reduce`, the `ParseApplication` inner loop greedily consumes the next scalar token (`0`) as an argument to `add` (since integers always start arguments). This produces `App(reduce, App(add, 0))` — 2 args — rather than `App(App(App(reduce, add), 0), [1,2,3,4])` — 3 args.

This does NOT affect lambda syntax (`reduce (x y -> ...) 0 [...]` works correctly, as lambdas are in parens). Named functions followed immediately by VECTOR arguments also work correctly (`zipWith add [v1] [v2]` parses as 3 args). The issue is specifically the scalar-in-the-middle pattern.

**Resolution:** Changed the test to cover the named-function code path in `ApplyCallable2` via `zipWith add [1,2,3] [4,5,6]` (renamed from `Evaluate_ReduceNamedFunction` to `Evaluate_ZipWithNamedFunction`). The Undefined test was updated to reference an undefined name inside a lambda body. This is a user-visible behavior: `reduce namedFn scalarInit [vec]` has a parsing ambiguity; users should use `reduce (x y -> namedFn x y) scalarInit [vec]` or a lambda form when the init is a scalar.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification (exact commands from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "reduce (x y -> x + y) 0 [1, 2, 3, 4]"      # 10
dotnet run --project src/Calc.Cli -- -e "reduce (x y -> x * y) 1 [1, 2, 3, 4]"      # 24
dotnet run --project src/Calc.Cli -- -e "zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]" # [5, 7, 9]
dotnet run --project src/Calc.Cli -- -e "sortBy (_ * -1) [3, 1, 4]"                  # [4, 3, 1]
dotnet run --project src/Calc.Cli -- -e "reduce (x y -> x + y) 0 []"                 # 0
```
