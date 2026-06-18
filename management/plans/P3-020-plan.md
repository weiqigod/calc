# Implementation Plan: P3-020

## Overview

Land the JSON output path end-to-end (`--format json`) and the `-f FILE` batch-script
path, then add two living-documentation sample scripts (`sample/linear-algebra.calc`,
`sample/collections.calc`). Vectors serialise as JSON arrays, matrices as nested arrays,
with a single `"unit"` key for homogeneous-unit collections (spec §10).

## Task Details

- **ID:** P3-020
- **Title:** JSON output for vectors and matrices, and sample scripts
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 4
- **Complexity:** medium

## Dependencies

| Task   | Title                                   | Status |
|--------|-----------------------------------------|--------|
| P3-006 | Linear algebra (det/inv/dot/cross/solve)| done   |
| P3-017 | Vector display units                    | done   |

Both dependencies verified `done` in `management/backlog.yaml`.

## Critical Finding: the task premise is partly false — this is a *build*, not an *extend*

The task wording ("Extend the JSON serialiser ... wherever `--format json` is produced")
assumes a JSON serialiser, a `--format` flag, and a `-f` script path already exist. **None
do.** Verified directly:

- `src/Calc.Cli/Program.cs` (239 lines) handles only `--help`/`-h`, `-e`, `--repl`, and
  bare/piped-stdin. No `--format`, no `-f`, no `--precision`, no `-o`. Unknown options print
  `unknown option '...'; try --help` and exit 2.
- Repo-wide grep for `--format|OutputFormat|JsonWriter|JsonSerializer|ToJson` in `src/`
  returns nothing.
- No `sample/`, `samples/`, or `examples/` directory exists.
- `docs/DEVELOPMENT_PHILOSOPHY.md:73` makes the absence deliberate: *"If `--format json`
  isn't ready, the flag shouldn't exist."*

So P3-020 is the slice that **builds** the JSON output path + the `-f` path + the samples,
under the completeness contract (input→output, sad path ships with happy path, help text
updated, real-binary integration test). Effort should be estimated against "build."

**Decision (documented per pipeline mode):** implement the minimal, correct slice — the
`--format json` success path for the named observables, `-f FILE` for a single `.calc`
file (repeatable, shared scope), exit code 4 for file-IO errors (spec line 119), and the
two samples. Out of scope (Phase 4): CSV/JSON data *import*, `--continue` multi-error
collection (envelope still emits an `errors` array, fail-fast → at most one), `-o FILE`,
`--float64`, `--timeout`.

## Verified facts (read directly, not from memory)

- **Spec §10 JSON shape** (`calc-unified-spec.md:1129`, `1135–1166`): envelope is
  `{ "results": [...], "precision": 12, "angle": "rad", "errors": [] }`. Per-result:
  bare expr → `{ "expr": "<src>", "value": <json> }` (+ `"unit"`); `let` →
  `{ "name": "x", "value": 42 }`. Vector → `[1, 2]`; matrix → `[[1, 2], [3, 4]]`;
  homogeneous-unit vector/matrix → single `"unit"` key; complex → `{ "re": 3, "im": 4 }`;
  bool → `true`; string → `"B"`.
- **`CalcValue`** (`src/Calc.Core/Types/CalcValue.cs`): every variant carries
  `UnitDimension? Unit` (null = dimensionless). `VectorValue(ImmutableArray<CalcValue>
  Elements)`, `MatrixValue(int Rows, int Cols, ImmutableArray<CalcValue> Elements)` with
  `At(r,c)`. Post-P3-017 a homogeneous-unit vector/matrix carries **one** shared `Unit`
  and **dimensionless elements**; mixed-unit collections are impossible (normalised at
  construction). So in JSON there is exactly one `unit` key or none — never a mixed case.
- **`ValueFormatter`** (`src/Calc.Core/Evaluation/ValueFormatter.cs`): `Format` appends
  the unit once via `value.Unit.DisplayName`; `FormatMagnitude(value, precision)` is
  **private** and is the single source of number-string truth (handles `.0` for floats,
  bare integers, scientific `auto` switch, complex). `FormatVector` already implements the
  "shared unit ⇒ render elements bare" rule. The JSON path must **reuse** this, not use
  `System.Text.Json`'s default decimal serialisation (which would diverge: `-2.0`, `.0`
  rules, scientific switch, precision).
- **`Interpreter.TryRun`** (`src/Calc.Core/Interpreter.cs`): returns a flat
  `string.Join('\n', values.Select(Format))` `RunResult` — discards per-statement
  structure (expr text, name-vs-expr) that JSON needs.
- **`Evaluator.EvaluateProgramWithWarnings(program, env)`** returns
  `(ImmutableArray<CalcValue> Values, Environment, ImmutableArray<CalcWarning>)` — one
  value per **non-binding** statement (lets produce no value). `program.Statements` is the
  AST in source order.
- **`SourceSpan`** (`src/Calc.Core/Ast/SourceSpan.cs`) is `(int Line, int Column, int
  Length, string? FileName)` — 1-based line/col + char length, **no absolute offset**.
  Recovering `expr` text needs a line/col→offset computation (see Step 2 decision).
- **Golden mechanism**: `scripts/gen-golden.py` scans only ` ```calc ` fences for
  `<input> #=> <expected>` and emits `tests/Calc.Golden.Tests/golden-examples.tsv`,
  evaluated text-only via `CalcRunner.Evaluate` → `Interpreter.Run`. The §10 JSON examples
  live in ` ```json ` fences (ignored) and the corpus is text-only, so JSON goldens
  **cannot** use `#=>`. Precedent for non-`#=>` goldens:
  `tests/Calc.Golden.Tests/LambdaGoldenTests.cs` — a hand-written class, "No .tsv change
  ... keeping gen-golden.py --check green." JSON golden follows this exactly.
- **Integration tests**: `tests/Calc.Integration.Tests/CliTests.cs` uses
  `RunCli(params string[] args)` (and `RunCliWithStdin`) launching `dotnet calc.dll`.
  `CliDllPath()` walks up to the repo root (dir holding `Calc.sln`). Reuse that walk for
  `SamplePath(name)` → `<root>/sample/<name>`.
- **Both sample scripts verified to run with exit 0** against the current binary (via
  piped stdin, the `-f -` equivalent). Outputs locked below.
- **Spec-vs-impl divergence**: spec §10 shows `det M → -2` and `10 m => ft → 32.8084`
  (precision 8). The real impl prints `-2.0` (det is float-promoted, P3-006) and
  `32.8083989501` (default precision 12). **Decision:** JSON mirrors the real value
  formatting; the JSON golden uses only the integer-valued, precision-independent
  vector/matrix examples the task names (`[1,2,3]`, `[60,85,120] km/h`, `[1,2;3,4]`,
  `[1,2;3,4] m`, `[]`). Never golden `det`/conversion in JSON.

## Canonical decisions (resolved per pipeline mode — no user confirmation)

1. **Array spacing:** emit **compact** JSON (`[1,2,3]`, `{"re":3,"im":4}`, no spaces). The
   spec's `[1, 2, 3]` spacing is illustrative. Compact output is deterministic and trivial
   to assert. Pinned in every test.
2. **Number formatting:** reuse `ValueFormatter.FormatMagnitude` (widened to `internal`) so
   JSON numbers are byte-identical to text output at the same precision. Calc's float
   tokens (`2.5`, `-2.0`, `1.5e13`) are valid JSON numbers.
3. **NaN in JSON:** JSON has no NaN literal; spec is silent. Emit the quoted string
   `"NaN"`. One defensive test. (Named behaviors don't exercise this.)
4. **`expr` text recovery:** compute an absolute offset from the statement's
   `Span.Line`/`Column` against the original source's line table, then slice `Span.Length`
   chars. Helper `SourceSlice(source, span)`. Fallback if a span is `None`/zero-length:
   emit the trimmed whole-source line. (Robust for the single-line `-e` observables and for
   multi-line files.)
5. **`-f` path:** read the file; `.calc` only this slice. A non-`.calc` extension →
   `Error[unsupported]` (CSV/JSON import is Phase 4). File-not-found → exit **4** (spec line
   119). `-f` is repeatable; sources concatenate in order into one program, one shared
   scope (spec line 1820). Route through `Interpreter` (NOT `ScriptLoader`, which merges
   bindings for the REPL and prints nothing).
6. **`let` emission in JSON:** silent by default (spec line 1105/1649); emitted as
   `{"name":...,"value":...}` only with `--show-expr`. Named observables are all bare
   expressions, so default behaviour suffices, but implement correctly for the
   sample-to-JSON path.

## Implementation Steps

### Step 1: JSON value serialiser (Core, pure)

**Rationale:** the value→JSON mapping is the riskiest, most-tested piece and has zero
dependencies — land it first behind unit tests. Lives in Core (string-only, no I/O), so the
`Calc.Core` zero-I/O boundary is respected.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | widen `FormatMagnitude` from `private` to `internal` (single number-string source) |
| `src/Calc.Core/Evaluation/JsonValueFormatter.cs` | create | recursive value→JSON string, reusing `FormatMagnitude` |
| `tests/Calc.Core.Tests/Evaluation/JsonValueFormatterTests.cs` | create | unit tests (RED first) |

#### Current Code (`ValueFormatter.cs`)
```csharp
    // The existing per-type magnitude renderer, unchanged...
    private static string FormatMagnitude(CalcValue value, int precision) => value switch
```

#### New Code (`ValueFormatter.cs`)
```csharp
    // Internal so JsonValueFormatter reuses the exact same number strings (single source
    // of truth for the .0 rule, bare integers, scientific auto-switch, complex).
    internal static string FormatMagnitude(CalcValue value, int precision) => value switch
```

#### New Code (`JsonValueFormatter.cs`)
```csharp
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// Serialises a <see cref="CalcValue"/> magnitude to a JSON value string, reusing
/// <see cref="ValueFormatter"/>'s number rules so JSON numbers match text output exactly.
/// The shared unit (if any) is emitted separately by <see cref="JsonOutputFormatter"/>;
/// vectors/matrices render their elements bare here (mirrors ValueFormatter.FormatVector).
/// Pure string production — no I/O — so the Calc.Core boundary holds.
/// </summary>
public static class JsonValueFormatter
{
    /// <summary>The JSON encoding of the value's magnitude (no unit). Compact (no spaces).</summary>
    public static string FormatValue(CalcValue value, int precision = ValueFormatter.DefaultPrecision) =>
        value switch
        {
            VectorValue v => "[" + string.Join(
                ",", v.Elements.Select(e => FormatValue(e, precision))) + "]",
            MatrixValue m => FormatMatrix(m, precision),
            ComplexValue c =>
                $"{{\"re\":{ValueFormatter.FormatMagnitude(ComponentReal(c), precision)}," +
                $"\"im\":{ValueFormatter.FormatMagnitude(ComponentImag(c), precision)}}}",
            NaNValue => "\"NaN\"",
            StringValue s => JsonString(s.Value),
            BooleanValue b => b.Value ? "true" : "false",
            FunctionValue => throw new InvalidOperationException(
                "a FunctionValue is not JSON-serialisable; a bare function reference must "
                + "raise an arity error before reaching the formatter"),
            // Integer / scalar (and any unit-bearing scalar): bare magnitude is valid JSON.
            _ => ValueFormatter.FormatMagnitude(value, precision),
        };

    /// <summary>The DisplayName of the value's shared unit, or null when dimensionless.</summary>
    public static string? UnitOf(CalcValue value) => value.Unit?.DisplayName;

    private static string FormatMatrix(MatrixValue m, int precision)
    {
        var rows = new string[m.Rows];
        for (var r = 0; r < m.Rows; r++)
        {
            var cells = new string[m.Cols];
            for (var c = 0; c < m.Cols; c++)
            {
                cells[c] = FormatValue(m.At(r, c), precision);
            }

            rows[r] = "[" + string.Join(",", cells) + "]";
        }

        return "[" + string.Join(",", rows) + "]";
    }

    // ComponentReal/ComponentImag wrap the decimal in an integer- vs float-origin scalar
    // so FormatMagnitude renders 3 (not 3.0) for integral components and keeps a decimal
    // point for fractional ones — matching FormatComplex's FormatRealComponent behaviour.
    private static CalcValue ComponentReal(ComplexValue c) => RealComponentValue(c.Real);
    private static CalcValue ComponentImag(ComplexValue c) => RealComponentValue(c.Imaginary);

    private static CalcValue RealComponentValue(decimal d) =>
        d == Math.Truncate(d)
            ? new ScalarValue(d, IsFloat: false)
            : new ScalarValue(d, IsFloat: true);

    private static string JsonString(string s)
    {
        var sb = new StringBuilder(s.Length + 2);
        sb.Append('"');
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (ch < 0x20)
                    {
                        sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(ch);
                    }

                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }
}
```
*(Confirm `ScalarValue`'s ctor parameter name during implementation; the complex-component
helper exists only to reuse the integral-vs-fractional rendering rule — if a simpler reuse
of `FormatRealComponent` is exposed, prefer that.)*

#### Tests to Write FIRST (RED)
```csharp
public class JsonValueFormatterTests
{
    [Theory]
    [InlineData("[1, 2, 3]", "[1,2,3]")]
    [InlineData("[]", "[]")]
    [InlineData("[42]", "[42]")]
    [InlineData("[1,2; 3,4]", "[[1,2],[3,4]]")]
    [InlineData("[1.5, 2.5]", "[1.5,2.5]")]
    [InlineData("5 / 2", "2.5")]
    [InlineData("42", "42")]
    [InlineData("true", "true")]
    [InlineData("3+4i", "{\"re\":3,\"im\":4}")]
    [InlineData("[60, 85, 120] km/h", "[60,85,120]")]   // elements bare; unit via UnitOf
    [InlineData("[1,2; 3,4] m", "[[1,2],[3,4]]")]
    public void FormatValue_MatchesSpec(string expr, string expectedJson)
        => Assert.Equal(expectedJson, JsonValueFormatter.FormatValue(EvaluateLast(expr)));

    [Theory]
    [InlineData("[60, 85, 120] km/h", "km/h")]
    [InlineData("[1,2; 3,4] m", "m")]
    [InlineData("[1, 2, 3]", null)]
    [InlineData("42", null)]
    public void UnitOf_ReturnsSharedUnitOrNull(string expr, string? expected)
        => Assert.Equal(expected, JsonValueFormatter.UnitOf(EvaluateLast(expr)));

    // EvaluateLast: lex -> parse -> evaluate, return the final value (mirror the existing
    // evaluation helper in Calc.Core.Tests).
}
```

#### Impact on Existing Tests
- None. `FormatMagnitude` is private today; no test references it. Widening to `internal`
  needs `Calc.Core.Tests` to be able to see it only if a test calls it directly — the new
  tests call `JsonValueFormatter` (public), so no `InternalsVisibleTo` change is required.
  Confirm `Calc.Core.csproj` for an existing `InternalsVisibleTo("Calc.Core.Tests")`; if a
  test ever needs `FormatMagnitude` directly and the attribute is absent, prefer routing
  through `JsonValueFormatter` rather than widening visibility further.

---

### Step 2: Structured run result + JSON envelope (Core/Interpreter seam)

**Rationale:** the `results`/`precision`/`angle`/`errors` envelope needs per-statement
`expr` text and the name-vs-expr distinction, which the flat-string `TryRun` discards.
Introduce an additive structured result + envelope formatter that the CLI and golden seam
both consume. Additive — the existing `Run`/`TryRun` text contract is untouched.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Interpreter.cs` | modify | add `TryRunJson` + `JsonRunResult`/`JsonResultItem` records |
| `src/Calc.Core/Evaluation/JsonOutputFormatter.cs` | create | build the envelope string from a `JsonRunResult` |
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | create | unit tests (RED first) |

#### Design — recovering `expr`/name and value per statement

The current `EvaluateProgramWithWarnings` returns only **non-binding** values (lets are
dropped), so it cannot be used directly to pair every statement with a result. `TryRunJson`
re-walks `program.Statements` and classifies each:
- `LetBinding`/function-def statement → a binding (silent unless `--show-expr`; when shown,
  `name` from the binding, value from the bound value).
- any other expression → a bare expr → `expr` text via `SourceSlice(source, stmt.Span)`,
  value from evaluating it.

To keep evaluation single-pass and ordering correct, `TryRunJson` will run the program once
through the evaluator capturing both the per-statement value AND its statement node. The
lowest-risk implementation: parse, then iterate `program.Statements`, evaluating each with
a stepped environment (mirroring `EvaluateProgramWithWarnings`' loop) and recording
`(node, value)`. If an `internal`/per-statement evaluation entry already exists on
`Evaluator` (`EvaluateStatement`), prefer exposing a thin `internal` stepping API; otherwise
re-run via the public `EvaluateProgram(program, env)` per-statement. **Decision:** add an
`internal` evaluator method that yields `(Expr Statement, CalcValue? Value)` pairs in order,
reusing the existing `EvaluateStatement(statement, ref env)` already present in the
evaluator loop — this avoids duplicating evaluation logic. Guard with
`InternalsVisibleTo("Calc.Repl")` already? Interpreter is in `Calc.Core`, same assembly as
Evaluator, so no visibility change is needed.

#### New Code (`Interpreter.cs`, additive)
```csharp
/// <summary>One JSON result row: a let binding (Name) or a bare expression (Expr).</summary>
public readonly record struct JsonResultItem(string? Name, string? Expr, CalcValue Value);

/// <summary>The structured outcome consumed by <see cref="JsonOutputFormatter"/>.</summary>
public readonly record struct JsonRunResult(
    ImmutableArray<JsonResultItem> Results,
    CalcError? Error,
    int Precision,
    string Angle,
    ImmutableArray<CalcWarning> Warnings = default)
{
    public ImmutableArray<CalcWarning> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : Warnings;

    public ImmutableArray<JsonResultItem> SafeResults =>
        Results.IsDefault ? ImmutableArray<JsonResultItem>.Empty : Results;
}

/// <summary>
/// Evaluates <paramref name="source"/> and returns a structured result for JSON output:
/// one item per bare expression (and per let when <paramref name="showExpr"/> is set),
/// preserving source text and units. Errors are captured, not thrown.
/// </summary>
public static JsonRunResult TryRunJson(
    string source,
    int precision = ValueFormatter.DefaultPrecision,
    string angle = "rad",
    bool showExpr = false)
{
    if (string.IsNullOrWhiteSpace(source))
    {
        return new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, null, precision, angle);
    }

    try
    {
        var units = new UnitRegistry();
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens, units).ParseProgram();
        var evaluator = new Evaluator(units);
        var items = ImmutableArray.CreateBuilder<JsonResultItem>();
        // Step per statement, classifying let vs bare expression.
        foreach (var (node, value, name) in evaluator.EvaluateProgramItems(program))
        {
            if (name is not null)            // a binding
            {
                if (showExpr && value is not null)
                {
                    items.Add(new JsonResultItem(name, null, value));
                }
            }
            else if (value is not null)      // a bare expression
            {
                items.Add(new JsonResultItem(null, SourceSlice(source, node.Span), value));
            }
        }

        return new JsonRunResult(items.ToImmutable(), null, precision, angle, evaluator.Warnings);
    }
    catch (CalcError error)
    {
        return new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, error, precision, angle);
    }
}

// Slice the original source for a statement's span (line/col are 1-based; Length is chars).
// Falls back to the trimmed source when the span is the None sentinel.
private static string SourceSlice(string source, Ast.SourceSpan span)
{
    if (span.Line <= 0 || span.Length <= 0)
    {
        return source.Trim();
    }

    var offset = LineColumnToOffset(source, span.Line, span.Column);
    var length = Math.Min(span.Length, source.Length - offset);
    return source.Substring(offset, length);
}
```
*(`EvaluateProgramItems` is the new `internal` evaluator stepping method returning
`IEnumerable<(Expr Node, CalcValue? Value, string? BindingName)>`. `Warnings` is exposed
read-only on the evaluator after the walk, or returned from the method. `LineColumnToOffset`
is a small private helper building a per-line start table. Confirm the `LetBinding` AST
node exposes its name during implementation.)*

#### New Code (`JsonOutputFormatter.cs`)
```csharp
namespace Calc.Core.Evaluation;

/// <summary>Builds the spec §10 JSON envelope from a <see cref="JsonRunResult"/>.</summary>
public static class JsonOutputFormatter
{
    public static string Format(in JsonRunResult result)
    {
        var sb = new StringBuilder();
        sb.Append("{\"results\":[");
        var first = true;
        foreach (var item in result.SafeResults)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append('{');
            if (item.Name is { } name)
            {
                sb.Append("\"name\":").Append(JsonValueFormatter.FormatValue(new StringValue(name)));
            }
            else
            {
                sb.Append("\"expr\":").Append(JsonValueFormatter.FormatValue(new StringValue(item.Expr ?? string.Empty)));
            }

            sb.Append(",\"value\":").Append(JsonValueFormatter.FormatValue(item.Value, result.Precision));
            if (JsonValueFormatter.UnitOf(item.Value) is { } unit)
            {
                sb.Append(",\"unit\":").Append(JsonValueFormatter.FormatValue(new StringValue(unit)));
            }

            sb.Append('}');
        }

        sb.Append("],\"precision\":").Append(result.Precision.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"angle\":").Append(JsonValueFormatter.FormatValue(new StringValue(result.Angle)));
        sb.Append(",\"errors\":[");
        if (result.Error is { } err)
        {
            // Minimal error object (fail-fast → at most one). Kind token + message.
            sb.Append("{\"kind\":")
              .Append(JsonValueFormatter.FormatValue(new StringValue(ErrorFormatter.KindToken(err.Kind))))
              .Append(",\"message\":")
              .Append(JsonValueFormatter.FormatValue(new StringValue(err.Message)))
              .Append('}');
        }

        sb.Append("]}");
        return sb.ToString();
    }
}
```
*(Reuses `JsonValueFormatter.FormatValue(StringValue)` for correct JSON-string escaping of
expr/name/unit/angle/kind/message. Confirm `ErrorFormatter.KindToken` signature — it is used
by `LambdaGoldenTests`.)*

#### Tests to Write FIRST (RED)
```csharp
public class JsonOutputFormatterTests
{
    [Theory]
    [InlineData("[1, 2, 3]",
        "{\"results\":[{\"expr\":\"[1, 2, 3]\",\"value\":[1,2,3]}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
    [InlineData("[60, 85, 120] km/h",
        "{\"results\":[{\"expr\":\"[60, 85, 120] km/h\",\"value\":[60,85,120],\"unit\":\"km/h\"}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
    [InlineData("[1,2; 3,4]",
        "{\"results\":[{\"expr\":\"[1,2; 3,4]\",\"value\":[[1,2],[3,4]]}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
    [InlineData("[1,2; 3,4] m",
        "{\"results\":[{\"expr\":\"[1,2; 3,4] m\",\"value\":[[1,2],[3,4]],\"unit\":\"m\"}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
    [InlineData("[]",
        "{\"results\":[{\"expr\":\"[]\",\"value\":[]}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
    public void Format_EnvelopeMatchesSpec(string source, string expected)
        => Assert.Equal(expected, JsonOutputFormatter.Format(Interpreter.TryRunJson(source)));

    [Fact]
    public void Format_Error_PopulatesErrorsArray()
    {
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("1 +"));
        Assert.Contains("\"errors\":[{", json);
        Assert.Contains("\"results\":[]", json);
    }

    [Fact]
    public void Format_LetSilentByDefault_EmittedWithShowExpr()
    {
        Assert.DoesNotContain("\"name\"", JsonOutputFormatter.Format(Interpreter.TryRunJson("let x = 5")));
        var shown = JsonOutputFormatter.Format(Interpreter.TryRunJson("let x = 5", showExpr: true));
        Assert.Contains("\"name\":\"x\"", shown);
    }
}
```
*(The `expr` text equals the source slice; for single-statement `-e` inputs that is the
whole trimmed input — assert exactly as above. If `SourceSlice` returns a sub-slice that
differs from the whole input for these single-statement cases, adjust the fallback so a
single-statement program echoes the trimmed source. Verify during GREEN with the live
strings already captured.)*

---

### Step 3: JSON golden test (hand-written, like LambdaGoldenTests)

**Rationale:** lock the spec §10 JSON vector/matrix shapes (DoD item) before wiring the CLI,
keeping `gen-golden.py --check` green (no `.tsv` change).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/CalcRunner.cs` | modify | add `EvaluateJson(input)` seam |
| `tests/Calc.Golden.Tests/JsonOutputGoldenTests.cs` | create | lock §10 JSON examples |

#### New Code (`CalcRunner.cs`, additive)
```csharp
    /// <summary>Evaluates an expression and returns its JSON envelope (the CLI's --format json path).</summary>
    public static string EvaluateJson(string input) =>
        Calc.Core.Evaluation.JsonOutputFormatter.Format(Interpreter.TryRunJson(input));
```

#### New Code (`JsonOutputGoldenTests.cs`)
```csharp
// P3-020: Golden tests for the spec §10 JSON vector/matrix output examples.
// Hand-written (the #=> corpus is text-only and ignores ```json fences), mirroring
// LambdaGoldenTests. No .tsv change is made here, keeping gen-golden.py --check green.

using Xunit;

namespace Calc.Golden.Tests;

public class JsonOutputGoldenTests
{
    [Theory]
    [InlineData("[1, 2, 3]", "\"expr\":\"[1, 2, 3]\",\"value\":[1,2,3]")]
    [InlineData("[60, 85, 120] km/h", "\"value\":[60,85,120],\"unit\":\"km/h\"")]
    [InlineData("[1,2; 3,4]", "\"value\":[[1,2],[3,4]]")]
    [InlineData("[1,2; 3,4] m", "\"value\":[[1,2],[3,4]],\"unit\":\"m\"")]
    [InlineData("[]", "\"value\":[]")]
    public void SpecJsonExample_SerialisesAsDocumented(string input, string expectedFragment)
        => Assert.Contains(expectedFragment, CalcRunner.EvaluateJson(input));
}
```

#### Impact on Existing Tests
- `gen-golden.py --check` stays green (no `.tsv` rows added — LambdaGoldenTests precedent).

---

### Step 4: CLI argument handling (`--format`, `-f`, `--precision`, `--show-expr`)

**Rationale:** the user-facing wiring; depends on Steps 1–2. Replaces the positional `if`
chain with a small option parser. Must preserve every existing branch and exit code.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | option parser; `--format json` → envelope; `-f FILE`; help text |

#### Current Code (`Program.cs`, `Execute`)
```csharp
        if (args[0] == "-e")
        {
            return EvaluateExpression(args.Length > 1 ? args[1] : string.Empty);
        }

        if (args[0] == "--repl")
        {
            return RunRepl();
        }

        Console.Error.WriteLine($"unknown option '{args[0]}'; try --help");
        return 2;
```

#### New Code (`Program.cs`, sketch)
```csharp
        // Parse options into a small request, then dispatch. --help/--repl short-circuit.
        if (args[0] is "--help" or "-h") return PrintHelp();
        if (args[0] == "--repl") return RunRepl();

        var (request, parseError) = ParseArgs(args);
        if (parseError is { } msg) { Console.Error.WriteLine(msg); return 2; }

        // No -e and no -f → fall back to existing no-args/stdin behaviour.
        if (request.Expr is null && request.Files.Count == 0)
        {
            return Console.IsInputRedirected ? RunStdinScript() : RunRepl();
        }

        // Concatenate -f file sources in order, then append -e (spec: -f repeatable, shared
        // scope). File-not-found / non-.calc → exit 4 / clean Error[unsupported].
        if (TryLoadSources(request, out var source, out var ioExit) is false) return ioExit;

        return request.Format == OutputFormat.Json
            ? RunJson(source, request.Precision, request.ShowExpr)
            : RunSource(source);
```
New helpers:
```csharp
enum OutputFormat { Text, Json }

readonly record struct CliRequest(
    string? Expr, List<string> Files, OutputFormat Format, int Precision, bool ShowExpr);

static int RunJson(string source, int precision, bool showExpr)
{
    var jr = Interpreter.TryRunJson(source, precision, showExpr: showExpr);
    Console.Out.WriteLine(JsonOutputFormatter.Format(jr));
    if (jr.Error is { } e) return e.Kind == ErrorKind.Parse ? 2 : 3;
    return 0;
}

// Read each -f file (.calc only), concatenate with "\n"; append -e last. Missing file → 4.
static bool TryLoadSources(in CliRequest req, out string source, out int ioExit) { ... }
```
Exit-code contract extended: 0 ok, 2 parse/bad-usage, 3 runtime, **4 IO** (file-not-found,
spec line 119). The `--format json` error path still prints a JSON envelope with a populated
`errors` array, then returns the non-zero code.

#### Impact on Existing Tests
- The `Execute` rewrite must not regress existing integration behaviours. Verified set that
  must still pass: `--frobnicate` → stderr + exit 2; no-args non-tty → stdin script; `-e ""`
  → empty output exit 0; `-e "2 +"` → parse error exit 2; `--help`/`-h` exit 0; piped-stdin
  → script; `-e` multi-statement; trailing `;`; comments. **Mitigation:** keep the
  unknown-option→exit-2 branch (any token not matching a known flag), keep the
  no-`-e`/no-`-f` dispatch to stdin/REPL, keep `RunSource` unchanged for the text path. Run
  the full `Calc.Integration.Tests` suite before and after.

---

### Step 5: Sample scripts (verified to run, exit 0)

**Rationale:** living documentation + regression fixtures (philosophy §"The Sample
Project"); they only need the `-f` path from Step 4.

#### Files to Create

| File | Action | Description |
|------|--------|-------------|
| `sample/linear-algebra.calc` | create | det/transpose/inv/solve/dot/cross/norm demo |
| `sample/collections.calc` | create | map/filter/reduce/comprehension/stats demo |

#### `sample/linear-algebra.calc` (exact content; binding names avoid unit collisions; two-arg builtins use a bracket-literal trailing arg)
```
# Linear algebra demo — calc sample (P3-020)
# Run: calc -f sample/linear-algebra.calc

let mat = [1, 2; 3, 4]
det mat                       # -2.0
transpose mat                 # [1, 3; 2, 4]
inv mat                       # [-2, 1; 1.5, -0.5]

let coef = [2, 1; 5, 3]
solve coef [4, 7]             # [5, -6]  (solves coef x = b)

dot [1, 2, 3] [4, 5, 6]       # 32
cross [1, 2, 3] [4, 5, 6]     # [-3, 6, -3]
norm [3, 4]                   # 5.0
```
Verified output (in order, exit 0): `-2.0`, `[1, 3; 2, 4]`, `[-2, 1; 1.5, -0.5]`,
`[5, -6]`, `32`, `[-3, 6, -3]`, `5.0`.

#### `sample/collections.calc` (exact content)
```
# Collections demo — calc sample (P3-020)
# Run: calc -f sample/collections.calc

let nums = [1, 2, 3, 4, 5]
map (_ * 2) nums                      # [2, 4, 6, 8, 10]
filter (_ % 2 == 0) nums              # [2, 4]
reduce (x y -> x + y) 0 nums          # 15
[x^2 for x in 1..5]                   # [1, 4, 9, 16, 25]
[x^2 for x in 1..10 if x % 2 == 0]    # [4, 16, 36, 64, 100]
sum nums                              # 15
mean nums                             # 3.0
sort [3, 1, 4, 1, 5]                  # [1, 1, 3, 4, 5]
```
Verified output (in order, exit 0): `[2, 4, 6, 8, 10]`, `[2, 4]`, `15`,
`[1, 4, 9, 16, 25]`, `[4, 16, 36, 64, 100]`, `15`, `3.0`, `[1, 1, 3, 4, 5]`.

*(Parser constraints baked in and verified: two consecutive bare-identifier args fail and
unit-named bindings — `A`, `m`, `s`, etc. — break application, so trailing args use bracket
literals and binding names avoid unit names. In the `.calc` file `%` is a single character —
the modulo operator.)*

---

### Step 6: Integration tests against the real binary + help text

**Rationale:** the completeness contract requires a binary-level test and accurate help.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | `--format json` + `-f` sample tests; `SamplePath` helper |
| `src/Calc.Cli/Program.cs` | modify | document `-f`, `--format`, `--precision` in `HelpText()` |

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void Cli_JsonFormat_UnitVector_EmitsSingleUnitKey()
{
    var r = RunCli("-e", "[60, 85, 120] km/h", "--format", "json");
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("\"value\":[60,85,120]", r.Stdout);
    Assert.Contains("\"unit\":\"km/h\"", r.Stdout);
    Assert.Single(System.Text.RegularExpressions.Regex.Matches(r.Stdout, "\"unit\""));
}

[Fact]
public void Cli_JsonFormat_Vector_EmitsJsonArray()
{
    var r = RunCli("-e", "[1, 2, 3]", "--format", "json");
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("\"value\":[1,2,3]", r.Stdout);
}

[Fact]
public void Cli_JsonFormat_Matrix_EmitsNestedArray()
{
    var r = RunCli("-e", "[1,2; 3,4]", "--format", "json");
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("\"value\":[[1,2],[3,4]]", r.Stdout);
}

[Fact]
public void Cli_JsonFormat_EmptyVector_EmitsEmptyArray()
    => Assert.Contains("\"value\":[]", RunCli("-e", "[]", "--format", "json").Stdout);

[Fact]
public void Cli_RunFile_LinearAlgebraSample_Exit0()
{
    var r = RunCli("-f", SamplePath("linear-algebra.calc"));
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("-2.0", r.Stdout);     // det
    Assert.Contains("[5, -6]", r.Stdout);  // solve
}

[Fact]
public void Cli_RunFile_CollectionsSample_Exit0()
{
    var r = RunCli("-f", SamplePath("collections.calc"));
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("[2, 4, 6, 8, 10]", r.Stdout);
}

[Fact]
public void Cli_RunFile_Missing_Exit4()
    => Assert.Equal(4, RunCli("-f", SamplePath("does-not-exist.calc")).ExitCode);

// SamplePath(name): reuse the Calc.sln-root walk (as CliDllPath) -> <root>/sample/<name>.
```
Update `HelpText()` to document `-f FILE` (repeatable; `.calc` scripts), `--format
text|json`, `--precision N`, and add exit code 4 to the "Exit codes" line.

#### Impact on Existing Tests
- New tests only; existing `CliTests` must remain green after the `Execute` rewrite (the
  safety net for Step 4). `SamplePath` resolves the on-disk `sample/` via the repo-root walk
  — no copy-to-output coupling.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/Evaluation/JsonValueFormatterTests.cs` | (new) | new | add |
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | (new) | new | add |
| `tests/Calc.Golden.Tests/JsonOutputGoldenTests.cs` | (new) | new | add |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_JsonFormat_*`, `Cli_RunFile_*` | new | add |
| `tests/Calc.Integration.Tests/CliTests.cs` | existing CLI behaviours | risk (Step 4 rewrite) | keep all branches/exit codes; rerun suite |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | — | none | no change (gen-golden --check stays green) |
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | — | none | `private`→`internal` widening only |

## Risks and Edge Cases

- **Risk:** task premise (serialiser/`--format`/`-f` exist) is false. → **Mitigation:** plan
  builds the full slice; flagged at top; effort is "build," not "extend."
- **Risk:** using `System.Text.Json` would diverge from text output. → **Mitigation:** reuse
  `ValueFormatter.FormatMagnitude`; assert exact strings.
- **Edge case:** empty vector `[]` → `[]`; single-element `[42]` → `[42]`; nested empty
  handled by recursion. → covered by Step 1 tests.
- **Edge case:** NaN element (no JSON literal). → **Handling:** emit `"NaN"` (quoted);
  defensive test.
- **Edge case:** integer vs float element (`1` vs `1.0`). → **Handling:** `FormatMagnitude`
  already distinguishes `IntegerValue`/`ScalarValue{IsFloat}`; `[1,2,3]`→`[1,2,3]`,
  `[1.5,2.5]`→`[1.5,2.5]`.
- **Edge case:** `det`/conversion JSON differs from spec's illustrative numbers
  (`-2.0` vs `-2`, `32.8083989501` vs `32.8084`). → **Handling:** golden only the
  integer-valued vector/matrix examples; document divergence; never golden det/conversion.
- **Risk:** `SourceSpan` has no absolute offset → `expr` text recovery. → **Mitigation:**
  `LineColumnToOffset` line table + `Span.Length` slice; fallback to trimmed source for the
  `None` sentinel / single-statement `-e`. Verify against the captured live strings in GREEN.
- **Risk:** `Execute` rewrite regresses existing CLI behaviours. → **Mitigation:** preserve
  every branch and exit code; full integration suite is the safety net; rerun before/after.
- **Risk:** sample scripts break under parser quirks (two bare-id args; unit-named
  bindings). → **Mitigation:** both samples verified exit 0 against the live binary; bracket
  literals + non-unit binding names; integration tests guard regressions.
- **Edge case:** `-f` IO error. → **Handling:** exit code **4** (spec line 119); clean
  `Error[...]` to stderr, no stack trace.
- **Boundary:** all new serialisation is string-only in `Calc.Core` (no file/stream I/O);
  file reading is in `Calc.Cli`. `Calc.Core` zero-I/O boundary respected.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "[1, 2, 3]" --format json
#   contains {"expr":"[1, 2, 3]","value":[1,2,3]}

dotnet run --project src/Calc.Cli -- -e "[60, 85, 120] km/h" --format json
#   contains "value":[60,85,120],"unit":"km/h"   (single unit key)

dotnet run --project src/Calc.Cli -- -f sample/linear-algebra.calc
#   prints documented results, exit 0

dotnet run --project src/Calc.Cli -- -f sample/collections.calc
#   prints documented results, exit 0
```
