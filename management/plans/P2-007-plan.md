# Implementation Plan: P2-007

## Overview
Add automatic SI-prefix resolution to `UnitRegistry.Resolve` so prefixed unit names
not in the catalog (`kN`, `µs`, `nOhm`, …) resolve to `prefix-factor × base` — and
extend the lexer so the micro sign `µ` (U+00B5) is a legal identifier character, which
is required for the `µs` observable to even tokenize.

## Task Details
- **ID:** P2-007
- **Title:** SI prefix auto-application
- **Phase:** P2: Units and Conversion
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-006 | Unit catalog data file | done |

## Key Findings From Exploration

These shaped the plan; they are not obvious from the task YAML alone.

1. **`Resolve` returns `null`, it does not raise `CalcError`.** The task says "raise
   `ErrorKind.UnknownUnit`", but the real architecture is: `Resolve` returns
   `UnitDimension?`, and `Parser.ParseUnitAtom` (`src/Calc.Core/Parsing/Parser.cs:745`)
   turns a `null` into the `UnknownUnit` error with a did-you-mean hint. So the entire
   feature lives inside `Resolve`: returning a *non-null scaled dimension* for a
   prefixed name is what makes it valid; `kzorp` still returns `null` and the existing
   parser path produces `UnknownUnit` unchanged. **No new error-raising code is needed.**

2. **The micro sign `µ` (U+00B5) is not lexable today.** `Lexer` (lines 186, 191)
   admits only `char.IsAsciiLetter`/`IsAsciiLetterOrDigit`/`_`. Empirically
   `-e "10 µs => s"` fails at lex time with `Error[parse] ... unexpected character 'µ'`.
   The spec grammar (calc-unified-spec.md:664) is `UNIT_IDENT ← [a-zA-Z_°µ] …`, so `µ`
   is an intended unit-name character. The micro observable cannot pass without a
   lexer change. (`nOhm`, `kN`, `mL` are pure ASCII and already tokenize.)

3. **Whole conversion results print with a trailing `.0`.** The conversion path
   (`Evaluator.cs:297`) yields `new ScalarValue(magnitude, IsFloat: true)`, and the
   float-display contract (`ValueFormatter` §10) renders whole floats as `1000.0`, not
   `1000`. Every existing P2 conversion test follows this (`1 kg => g` → `1000.0 g`,
   `1 kWh => J` → `3600000.0 J`). Therefore **`1 kN => N` produces `1000.0 N`, not the
   `1000 N` written in the task observable.** The `µs`/`nOhm`/`mL` observables are all
   sub-1 and unaffected.
   **Decision:** keep the locked formatter contract; treat the correct output as
   `1000.0 N`. Changing the formatter to drop `.0` for conversions is out of scope and
   would break the P2-004/006 golden + integration suites. Tests and golden examples in
   this plan assert `1000.0 N`. (See Risks.)

4. **`mL` already resolves as an exact catalog entry** (scale 1e-6, dimension L³), so
   `5 mL => L` → `0.005 L` works *today* without prefixes. It still belongs in the
   golden corpus per DoD, and it doubles as the exact-match-wins guard for the `m`
   prefix. No code change makes `mL` behave differently.

5. **Exact-match-first is load-bearing against many catalog collisions.** Catalog names
   that start with a prefix letter and must NOT be prefix-split: `min`, `mph`, `mm`,
   `mg`, `ms`, `mL`, `mile`, `MB`, `MW`, `cal`, `cup`, `cm`, `km`, `kg`, `kJ`, `kW`,
   `kWh`, `kPa`, `kcal`, `knot`, `KB`, `deg*`, `delta*`, `day`, `psi`, `pt`, `Pa`, `hp`,
   `hectare`, `tonne`, `ton`, `TB`, `gal`, `grad`. All are exact catalog entries, so
   "exact lookup before prefix-split" protects every one. The `min` case is the named
   regression guard in the DoD.

6. **Golden tests are generated, not hand-written.** `scripts/gen-golden.py` scans
   ` ```calc ` fences for `#=>` lines in `calc-unified-spec.md` and `docs/golden/*.md`.
   The freshness guard (`gen-golden.py --check`) runs in CI/pre-push. New golden cases
   go in `docs/golden/examples.md` (curated seed) so the authoritative spec is
   untouched; then `python3 scripts/gen-golden.py` regenerates the committed TSV.

## Implementation Steps

Ordered by blast radius: lexer first (smallest, self-contained, unblocks the `µ`
tokenization that everything else depends on), then the registry (the core feature),
then golden + integration (exercise the assembled binary).

---

### Step 1: Allow the micro sign `µ` (U+00B5) in identifiers (lexer)

**Rationale:** Smallest, most isolated change, and a hard prerequisite — without it the
`µs` observable fails at lex time before the registry is ever consulted. Done first so
the registry tests for `µs` have a tokenizable input.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/Lexer.cs` | modify | accept `µ` as identifier start + continuation |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | tokenize `µs` as one Identifier |

#### Current Code
```csharp
// Lexer.cs ~line 186 (identifier start)
if (char.IsAsciiLetter(c) || c == '_')
{
    var start = i;
    var startColumn = column;
    while (i < _source.Length &&
           (char.IsAsciiLetterOrDigit(_source[i]) || _source[i] == '_'))
    {
        i++;
        column++;
    }
    ...
}
```

#### New Code
```csharp
// Add a small helper near the other static char predicates (e.g. by
// IsIdentifierContinuation ~line 535). MicroSign is U+00B5 (the spec's unit
// charset, calc-unified-spec.md §UNIT_IDENT). Greek mu U+03BC is intentionally
// NOT accepted (single canonical spelling; see plan non-goals).
private const char MicroSign = 'µ';

private static bool IsIdentifierStart(char ch) =>
    char.IsAsciiLetter(ch) || ch == '_' || ch == MicroSign;

private static bool IsIdentifierPart(char ch) =>
    char.IsAsciiLetterOrDigit(ch) || ch == '_' || ch == MicroSign;
```
```csharp
// Lexer.cs ~line 186 — use the predicates:
if (IsIdentifierStart(c))
{
    var start = i;
    var startColumn = column;
    while (i < _source.Length && IsIdentifierPart(_source[i]))
    {
        i++;
        column++;
    }
    ...
}
```
Also update the lookahead at `IsIdentifierContinuation` (line 535) is used only by the
complex-literal `i`-suffix guard; leave it ASCII-only (a `µ` after `3i` is not a complex
suffix concern). The two new predicates are local to the identifier-scan path.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("µs")]      // micro + second
[InlineData("µm")]      // micro + metre
[InlineData("µOhm")]    // micro + multi-char base
public void Lex_MicroPrefixedName_IsSingleIdentifier(string src)
{
    var tokens = new Lexer(src).Tokenize();   // project's entry point (LexerTests style)
    Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
    Assert.Equal(src, tokens[0].Lexeme);
}
```

#### Impact on Existing Tests
- No existing test feeds `µ`; all current identifier tests are ASCII and keep passing.
- Reserved-word / identifier-charset property tests (if any random-string generator
  excludes non-ASCII) are unaffected because `µ` is now *accepted*, never rejected.

---

### Step 2: SI prefix auto-application in `UnitRegistry.Resolve`

**Rationale:** The core of the slice. Depends on nothing but the catalog (already
present) and is consumed identically by parser and evaluator through the existing
`Resolve` contract — so the blast radius is one method body plus a static table.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitRegistry.cs` | modify | add SI prefix table + prefix-split fallback in `Resolve` |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modify | prefix-resolution `[Theory]` + collision/unknown cases |

#### Current Code
```csharp
public UnitDimension? Resolve(string name) =>
    _userDefined.TryGetValue(name, out var u) ? u
    : _builtins.TryGetValue(name, out var b) ? b
    : null;
```

#### New Code
```csharp
// SI prefix multipliers (engineering §2.3). Ordered longest-name-first so the
// two-char "da" (deca) is tried before single-char "d" (deci) — important because
// "da" + base must win over "d" + "a<base>". Factors are exact decimals.
private static readonly (string Prefix, decimal Factor)[] SiPrefixes =
[
    ("da", 10m),
    ("T", 1_000_000_000_000m), ("G", 1_000_000_000m), ("M", 1_000_000m),
    ("k", 1_000m), ("h", 100m),
    ("d", 0.1m), ("c", 0.01m), ("m", 0.001m),
    ("µ", 0.000001m), ("n", 0.000000001m), ("p", 0.000000000001m),
];

/// <summary>
/// Resolves a unit name to its dimension. Resolution order (engineering §2.3):
/// (1) user-defined exact, (2) built-in exact, (3) SI prefix + base. Exact matches
/// always win over prefix-splitting, so catalog names that look prefixable — e.g.
/// <c>min</c> (not milli-<c>in</c>), <c>mph</c>, <c>cal</c> — are never mis-split.
/// Returns <see langword="null"/> when no path resolves (e.g. <c>kzorp</c>); callers
/// surface that as <see cref="Errors.ErrorKind.UnknownUnit"/>.
/// </summary>
/// <param name="name">The unit name to resolve (case-sensitive).</param>
/// <returns>The dimension for the unit, or <see langword="null"/> if not found.</returns>
public UnitDimension? Resolve(string name)
{
    if (_userDefined.TryGetValue(name, out var u)) { return u; }
    if (_builtins.TryGetValue(name, out var b)) { return b; }
    return ResolvePrefixed(name);
}

// Try to split a known SI prefix off the front and resolve the remainder as a base
// unit, scaling the base by the prefix factor. The prefix table is fixed and tiny,
// so a linear scan is fine. The base is resolved against EXACT catalog/user maps
// only (no recursion) — there is no such thing as a doubly-prefixed unit (kkN).
private UnitDimension? ResolvePrefixed(string name)
{
    foreach (var (prefix, factor) in SiPrefixes)
    {
        if (name.Length <= prefix.Length || !name.StartsWith(prefix, StringComparison.Ordinal))
        {
            continue;
        }

        var baseName = name[prefix.Length..];
        UnitDimension baseDim;
        if (_userDefined.TryGetValue(baseName, out var ub)) { baseDim = ub; }
        else if (_builtins.TryGetValue(baseName, out var bb)) { baseDim = bb; }
        else { continue; }   // this prefix split to an unknown base — try the next prefix

        // Scale the base; preserve the prefixed spelling for echo/round-trip output.
        return baseDim with
        {
            Scale = baseDim.Scale * factor,
            Offset = 0m,                 // offset units (degC/degF) are never prefixed
            DisplayName = name,
        };
    }

    return null;
}
```

**Design decisions baked in (resolving open questions):**
- *Why scan to the next prefix instead of returning null on the first base miss?*
  Two prefixes could both be a valid split point of the same name — but in practice the
  loop simply keeps looking until one split yields a known base. `mm` never reaches here
  (exact match wins), so the only reachable splits are genuinely-prefixed names.
- *`Offset` is forced to 0.* Prefixing is multiplicative; an offset (degC/degF) on a
  prefixed unit is meaningless. Base offset units are not prefixed in any observable.
- *`DisplayName = name`* (the full prefixed spelling). Mirrors how exact resolution sets
  `DisplayName` to the unit's own name, so `5 kN` (no conversion) echoes `5 kN`. The
  conversion *target* display still comes from the RHS unit, so `=> N` prints ` N`.
- *Greek mu U+03BC not in the table.* Single canonical micro spelling (U+00B5), matching
  the spec grammar and lexer change. Documented non-goal.
- *Caching (engineering §2.3 step 5) is omitted.* Resolution is O(#prefixes) over a
  12-entry table; premature for this slice. Noted as a future optimisation, not a DoD item.

#### Tests to Write FIRST (RED phase)
```csharp
// ─── P2-007: SI prefix auto-application ──────────────────────────────────

[Theory]
// name,  expected Scale,           a non-zero exponent to confirm base carried through
[InlineData("kN", 1000)]            // k(1e3) × N(scale 1)
[InlineData("mL", 0.000001)]        // EXACT catalog entry, NOT m+L — scale stays 1e-6
[InlineData("nOhm", 0.000000001)]   // n(1e-9) × Ohm(scale 1)
[InlineData("µs", 0.000001)]        // µ(1e-6) × s(scale 1)
[InlineData("kg", 1)]               // EXACT base unit, NOT k+g
[InlineData("km", 1000)]            // EXACT catalog entry (scale 1000), not k+m(=1000) — same value, exact wins
[InlineData("daN", 10)]            // da(deca) two-char prefix × N
public void Resolve_PrefixedOrExact_HasExpectedScale(string name, decimal expectedScale)
{
    var dim = new UnitRegistry().Resolve(name);
    Assert.NotNull(dim);
    Assert.Equal(expectedScale, dim!.Value.Scale);
    Assert.Equal(name, dim!.Value.DisplayName);
}

[Theory]
[InlineData("kN", 1, 1, -2)]   // force dimension of N preserved
[InlineData("nOhm", 2, 1, -3)] // Ohm dimension (L²M T⁻³ I⁻²) — L,M,T carried through
[InlineData("µs", 0, 0, 1)]   // time dimension of s preserved
public void Resolve_PrefixedUnit_PreservesBaseDimension(string name, int l, int m, int t)
{
    var dim = new UnitRegistry().Resolve(name)!.Value;
    Assert.Equal(l, dim.Length);
    Assert.Equal(m, dim.Mass);
    Assert.Equal(t, dim.Time);
}

[Fact]
public void Resolve_Min_ExactMatchWins_NotMilliInch()
{
    // "min" must resolve to the time unit (scale 60), NOT m(illi) + "in".
    var dim = new UnitRegistry().Resolve("min")!.Value;
    Assert.Equal(60m, dim.Scale);
    Assert.Equal(1, dim.Time);
    Assert.Equal(0, dim.Length);   // would be 1 if mis-split as milli-inch
}

[Theory]
[InlineData("kzorp")]   // prefix k splits but base "zorp" unknown
[InlineData("nblah")]   // prefix n splits but base unknown
[InlineData("zorp")]    // no prefix, unknown
[InlineData("x")]       // single char, no base after any prefix
public void Resolve_UnparseablePrefixedOrUnknown_ReturnsNull(string name) =>
    Assert.Null(new UnitRegistry().Resolve(name));

[Fact]
public void Resolve_PrefixedDerivedUnit_ScalesNotOffsets()
{
    var dim = new UnitRegistry().Resolve("nOhm")!.Value;
    Assert.Equal(0m, dim.Offset);   // prefixing never introduces an offset
}

[Fact]
public void ConversionFactor_KnToN_Is1000()
{
    var r = new UnitRegistry();
    Assert.Equal(1000m, r.ConversionFactor(r.Resolve("kN")!.Value, r.Resolve("N")!.Value));
}
```

#### Impact on Existing Tests
- `Resolve_UnknownUnit_ReturnsNull` (`zorp`) — still passes (`zorp` has no prefix split
  to a known base).
- `Resolve_AllCatalogUnits_ArePresent` / `Resolve_CatalogUnit_*` — unchanged: exact
  match is checked first, so every catalog name resolves exactly as before.
- `IsBuiltin("zorp")` / `IsUserDefined` — untouched (those query the maps directly, not
  `Resolve`).
- No existing test breaks: the change only adds a fallback for names that previously
  returned `null`.

---

### Step 3: Golden corpus + integration coverage

**Rationale:** Last, because it exercises the fully-assembled binary (lexer + registry +
evaluator + formatter). DoD explicitly requires golden cases for `kN`, `mL`, `µs`,
`nOhm`, `min`, plus a real-binary integration test.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | add a ` ```calc ` fence with the five P2-007 `#=>` cases |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | `[Theory]` driving the real binary on prefixed conversions |

#### Golden examples to add (`docs/golden/examples.md`)
```calc
## SI prefix auto-application (spec §6) — P2-007

1 kN => N        #=> 1000.0 N
5 mL => L        #=> 0.005 L
10 µs => s       #=> 0.00001 s
1 nOhm => Ohm    #=> 0.000000001 Ohm
1 min => s       #=> 60.0 s
```
- `1 kN => N` asserts `1000.0 N` (float-display contract — see Finding 3, NOT `1000 N`).
- `1 min => s` is the exact-match-wins regression in golden form (milli-inch would give a
  length error, not `60.0 s`).
- After editing, run `python3 scripts/gen-golden.py` and commit the regenerated
  `golden-examples.tsv`; `gen-golden.py --check` (pre-push/CI) must pass.

#### Integration test to add (`tests/Calc.Integration.Tests/CliTests.cs`)
```csharp
// ─── P2-007: SI prefix auto-application (integration) ─────────────────────

/// <summary>
/// Exercises the real binary for prefixed-unit conversions: a prefix on a base
/// unit (kN, µs), a prefix on a derived unit (nOhm), and the exact-match-wins
/// guard (min is the time unit, not milli-inch).
/// </summary>
[Theory]
[InlineData("1 kN => N", "1000.0 N")]
[InlineData("10 µs => s", "0.00001 s")]
[InlineData("1 nOhm => Ohm", "0.000000001 Ohm")]
[InlineData("5 mL => L", "0.005 L")]
[InlineData("1 min => s", "60.0 s")]
public void Cli_SiPrefixConversion_PrintsResultExit0(string expression, string expected)
{
    var result = RunCli("-e", expression);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

/// <summary>An unparseable prefixed name (prefix splits, base unknown) still exits 3
/// with the UnknownUnit error — the prefix path adds capability, never hides errors.</summary>
[Fact]
public void Cli_UnknownPrefixedUnit_WritesStderrExit3()
{
    var result = RunCli("-e", "5 kzorp => N");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unknown-unit]", result.Stderr);
}
```

#### Impact on Existing Tests
- None. New golden rows append to the corpus; new integration `[Theory]` is additive.
- The `gen-golden --check` guard will fail until the TSV is regenerated — that is the
  intended RED→GREEN signal for the golden step, resolved by running the generator.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | `Lex_MicroPrefixedName_IsSingleIdentifier` | new | add |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | `Resolve_PrefixedOrExact_HasExpectedScale` | new | add |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | `Resolve_PrefixedUnit_PreservesBaseDimension` | new | add |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | `Resolve_Min_ExactMatchWins_NotMilliInch` | new | add |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | `Resolve_UnparseablePrefixedOrUnknown_ReturnsNull` | new | add |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | `Resolve_PrefixedDerivedUnit_ScalesNotOffsets` | new | add |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | `ConversionFactor_KnToN_Is1000` | new | add |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_SiPrefixConversion_PrintsResultExit0` | new | add |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_UnknownPrefixedUnit_WritesStderrExit3` | new | add |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | regenerate | run gen-golden.py |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | `Resolve_UnknownUnit_ReturnsNull` | none | verify still green |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | `Resolve_AllCatalogUnits_ArePresent` | none | verify still green |

## Risks and Edge Cases
- **Risk: task observable says `1000 N` but the binary prints `1000.0 N`.**
  → **Mitigation:** The float-display contract (whole floats keep `.0`) is locked by
  P1 golden tests and every P2 conversion test. Changing it is out of scope and would
  break the suite. Plan asserts `1000.0 N` everywhere; this divergence from the YAML
  observable is deliberate and documented here (Finding 3). `/verify` should note the
  task YAML observable text as cosmetically optimistic, not a defect.
- **Risk: `µ` lexer change leaks into non-unit identifiers** (e.g. a variable named `µx`).
  → **Mitigation:** Acceptable and harmless — `µ` simply becomes a legal identifier char
  everywhere, matching the spec's broad `UNIT_IDENT` charset. No reserved word starts
  with `µ`; no collision.
- **Edge case: `da` (two-char deca prefix) vs `d` (deci).**
  → **Handling:** `da` is listed before `d` in the table and the loop returns on the
  first valid split, so `daN` → deca-newton, never deci-`aN`. Covered by a `[Theory]`
  row (`daN` → scale 10).
- **Edge case: doubly-prefixed (`kkN`) or prefix-only (`k`).**
  → **Handling:** `ResolvePrefixed` resolves the remainder against *exact* maps only (no
  recursion): `kkN` → base `kN` is not an exact entry → null; `k` → `name.Length <=
  prefix.Length` guard skips it → null. Both surface as `UnknownUnit`.
- **Edge case: prefix splits to a known base of the wrong intent** (e.g. `cd` = candela?
  not in catalog; `dm`? `d`+`m` = decimetre, legitimately desired).
  → **Handling:** Any `prefix + known-base` is a valid SI unit by design; `dm`, `cm`
  (exact), `µm`, etc. all resolve sensibly. No special-casing needed.
- **Edge case: offset base unit prefixed (`mdegC`).**
  → **Handling:** `degC`/`degF` are exact entries; a prefixed form drops `Offset` to 0
  (the `with` clause), which is the correct multiplicative-only behaviour. Not in any
  observable; no test required, but the code is safe.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (note `1 kN` prints `1000.0 N`, see Finding 3):
```bash
dotnet run --project src/Calc.Cli -- -e "1 kN => N"      # 1000.0 N
dotnet run --project src/Calc.Cli -- -e "5 mL => L"      # 0.005 L
dotnet run --project src/Calc.Cli -- -e "10 µs => s"     # 0.00001 s
dotnet run --project src/Calc.Cli -- -e "1 nOhm => Ohm"  # 0.000000001 Ohm
dotnet run --project src/Calc.Cli -- -e "1 min => s"     # 60.0 s   (exact-match-wins)
```
