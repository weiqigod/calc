# Implementation Plan: P5-008

## Overview
Add language versioning to calc: a `--lang-version X.Y` CLI flag and a first-line `#!calc lang=X.Y` script pragma, both validated against a `SupportedVersions` constant (`{1.0}`). Only one version exists, so this slice delivers the flag, pragma recognition, version validation, a flag-vs-pragma conflict policy, and help text — but no behavioural feature-gating.

## Task Details
- **ID:** P5-008
- **Title:** Language versioning: --lang-version flag and #!calc lang=X.Y script pragma
- **Phase:** P5: Polish and Configuration
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P5-006 | CLI settings flags (--complex, --log-level, config integration) | done |

## Key Architectural Decisions

These decisions resolve the open questions in the task. They are documented here and locked by tests.

### Decision 1 — Add a new `ErrorKind.Unsupported` (renders to `unsupported`)
The observable demands the literal stderr token `Error[unsupported]`. `ErrorFormatter.KindToken` (`src/Calc.Core/Errors/ErrorFormatter.cs:113-129`) renders an enum name to kebab-case by inserting a `-` before each *internal* uppercase letter. `Unsupported` is a single capitalised word with no internal capitals, so it renders to exactly `unsupported` with **zero changes** to `ErrorFormatter`.
- Reusing the existing `ErrorKind.UnsupportedFormat` is **impossible**: it renders `unsupported-format`, a rendering locked by `ErrorFormatterTests.cs:48` and `DataImportErrorGoldenTests.cs`.
- Spec §13 (`calc-unified-spec.md:1729`) lists an explicitly open-ended catalogue ("…, etc.") and `ErrorKind`'s own doc-comment says "The enum grows as later slices introduce new failures." Adding `Unsupported` is consistent with that growth pattern.
- Spec §12 (`calc-unified-spec.md:1720-1723`) is the authoritative *behaviour* for versioning; the observable string is exact and authoritative.

### Decision 2 — Both error paths exit 2 (usage error)
- The **flag** path (`--lang-version 9.9`) returns its message in the `Error` slot of `ParseArgs`; `Execute` (`Program.cs:41-45`) prints it to stderr and returns **2** directly — never routed through `ExitCodeFor`.
- The **pragma** path prints the message to stderr at the script seam and returns **2** explicitly.
- An `ErrorKind.Unsupported => 2` arm is added to `ExitCodeFor` so the kind has a correct central mapping for any future routing.
- Both paths build the message via `LanguageVersion.UnsupportedMessage(...)` and render it via `ErrorFormatter.Format(...)`, guaranteeing a **byte-identical** `Error[unsupported] …` string. This mirrors the existing precedent at `Program.cs:433-440` (the `unsupported-format` file-type error).

### Decision 3 — Version validation: exact string match
A version is the literal token after `--lang-version ` / `lang=`. It is validated by exact, case-sensitive membership in `SupportedVersions = {"1.0"}`. `1.0` is supported; `9.9`, `abc`, `1`, `1.0.0`, etc. are all **unsupported** and produce the single canonical `Error[unsupported] language version '<X>' is not supported; this build supports 1.0`. No separate malformed-version kind is introduced — the observable only specifies the unsupported case, and folding malformed into unsupported keeps one canonical message (smallest surface).

### Decision 4 — Flag-vs-pragma precedence: explicit flag wins; a disagreeing pragma is a conflict error
- Flag absent, pragma declares V → V must be supported, else `Error[unsupported]`, exit 2.
- Flag present (= F), pragma declares V:
  - `F == V` → fine.
  - `F != V` → **conflict error**, exit 2: `Error[unsupported] language version conflict: --lang-version '<F>' but script declares lang=<V>`.
- The flag value F is validated at parse time, so an invalid F errors before any file is read. This satisfies behavior 5 (conflict is *reported*, not silently ignored), and is the least-surprising policy (an explicit flag the user typed is not silently overridden by a file).

### Decision 5 — Pragma recognition lives in `Calc.Core` (zero I/O preserved)
The lexer already discards any `#`-leading first line as a comment (`Lexer.cs:71-82`), so a `#!calc lang=…` pragma and a generic `#!/usr/bin/env calc` shebang are **already** stripped before tokenisation — behaviors 3 and 6 are satisfied for free at the token level. The only new work is *recognising and extracting the declared version*. This is a pure `string → result` inspection placed in `Calc.Core.Lexing.LanguagePragma` — no file/stdin reading enters Core; the CLI/`Calc.IO` keeps ownership of reading and hands an in-memory string to `Detect`.

### Decision 6 — Pragma scope: `-f .calc` files and piped stdin scripts only
Not `-e` (a single expression, not a script), not the REPL (interactive, line-by-line; a typed `#!calc` line is just a comment). Spec §12 (`calc-unified-spec.md:1723`) says *scripts* may declare the pragma. This matches the observable (pragma tested via stdin and file).

## Implementation Steps

Ordered smallest blast radius first.

---

### Step 1: Add `ErrorKind.Unsupported`
**Rationale:** A one-member enum addition with no behavioural coupling; every later step references the kind, so it must exist first.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add the `Unsupported` member after `Timeout`. |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Add a `[Theory]` case asserting it renders `unsupported`. |

#### Current Code (`ErrorKind.cs`, after the `Timeout` member, line 108)
```csharp
    Timeout,
}
```

#### New Code
```csharp
    Timeout,

    /// <summary>
    /// A requested language version (via <c>--lang-version</c> or a
    /// <c>#!calc lang=</c> pragma) is not supported by this build (spec §12,
    /// Language Versioning). Renders as <c>unsupported</c>; the CLI maps it to
    /// exit code 2 (usage error).
    /// </summary>
    Unsupported,
}
```

#### Tests to Write FIRST (RED phase)
In `tests/Calc.Core.Tests/ErrorFormatterTests.cs`, add alongside the existing KindToken theories:
```csharp
[Theory]
[InlineData(ErrorKind.Unsupported, "unsupported")]
public void KindToken_Unsupported_RendersUnsupported(ErrorKind kind, string expected) =>
    Assert.Equal(expected, ErrorFormatter.KindToken(kind));
```

#### Impact on Existing Tests
- None. Adding an enum member does not change any existing kebab rendering. The locked `unsupported-format` rendering (`ErrorFormatterTests.cs:48`) is untouched.

---

### Step 2: Add `LanguageVersion` policy helper
**Rationale:** Pure, dependency-free version policy that both the flag and the pragma share; it has no I/O and can be unit-tested in isolation before any wiring.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/LanguageVersion.cs` | create | `SupportedVersions`, `Latest`, `IsSupported`, `SupportedList`, `UnsupportedMessage`. |
| `tests/Calc.Core.Tests/LanguageVersionTests.cs` | create | Unit tests for the policy. |

#### New Code (`src/Calc.Core/Evaluation/LanguageVersion.cs`)
```csharp
using System.Collections.Immutable;

namespace Calc.Core.Evaluation;

/// <summary>
/// The set of language versions this build supports, and the policy for validating
/// a requested version (spec §12, Language Versioning). Pure; no I/O. Shared by the
/// <c>--lang-version</c> flag and the <c>#!calc lang=</c> script pragma.
/// </summary>
public static class LanguageVersion
{
    /// <summary>The versions this build accepts, in display order.</summary>
    public static readonly ImmutableArray<string> Supported = ImmutableArray.Create("1.0");

    /// <summary>The latest (default) version, used when none is pinned.</summary>
    public static string Latest => Supported[^1];

    /// <summary>True when <paramref name="version"/> is exactly one of the supported versions.</summary>
    public static bool IsSupported(string version) => Supported.Contains(version);

    /// <summary>The supported-versions list rendered for messages (e.g. <c>1.0</c>).</summary>
    public static string SupportedList => string.Join(", ", Supported);

    /// <summary>The canonical unsupported-version message body (no <c>Error[...]</c> prefix).</summary>
    public static string UnsupportedMessage(string version) =>
        $"language version '{version}' is not supported; this build supports {SupportedList}";
}
```

#### Tests to Write FIRST (RED phase) — `tests/Calc.Core.Tests/LanguageVersionTests.cs`
```csharp
using Calc.Core.Evaluation;
using Xunit;

namespace Calc.Core.Tests;

public class LanguageVersionTests
{
    [Theory]
    [InlineData("1.0", true)]
    [InlineData("9.9", false)]
    [InlineData("abc", false)]
    [InlineData("1", false)]
    [InlineData("1.0.0", false)]
    [InlineData("", false)]
    public void IsSupported_MatchesExactly(string version, bool expected) =>
        Assert.Equal(expected, LanguageVersion.IsSupported(version));

    [Fact]
    public void Latest_IsOneZero() => Assert.Equal("1.0", LanguageVersion.Latest);

    [Fact]
    public void SupportedList_IsOneZero() => Assert.Equal("1.0", LanguageVersion.SupportedList);

    [Fact]
    public void UnsupportedMessage_FormatsExactly() =>
        Assert.Equal(
            "language version '9.9' is not supported; this build supports 1.0",
            LanguageVersion.UnsupportedMessage("9.9"));
}
```

#### Impact on Existing Tests
- None (new file, new public type).

---

### Step 3: Add `LanguagePragma.Detect`
**Rationale:** Pure first-line pragma recognition; testable in isolation before any CLI wiring; isolates all the tricky edge cases (BOM, CRLF, second-line, empty version) in one unit-tested function.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/LanguagePragma.cs` | create | `PragmaResult` record + `LanguagePragma.Detect`. |
| `tests/Calc.Core.Tests/LanguagePragmaTests.cs` | create | Theory covering all edge cases. |

#### New Code (`src/Calc.Core/Lexing/LanguagePragma.cs`)
```csharp
using System;

namespace Calc.Core.Lexing;

/// <summary>The outcome of inspecting a script's first line for a calc language pragma.</summary>
/// <param name="DeclaredVersion">The version from a <c>#!calc lang=X.Y</c> pragma, or
/// <c>null</c> when the first line is not a calc pragma (absent, a generic shebang, an
/// ordinary comment, or ordinary source).</param>
public readonly record struct PragmaResult(string? DeclaredVersion);

/// <summary>
/// Recognises an optional first-line <c>#!calc lang=X.Y</c> pragma (spec §12). Pure
/// (string in, result out): the lexer already discards any <c>#</c>-leading line as a
/// comment, so this only *extracts the declared version*; a generic shebang
/// (<c>#!/usr/bin/env calc</c>) or any non-pragma first line yields a null version.
/// </summary>
public static class LanguagePragma
{
    private const string Prefix = "#!calc";
    private const string LangKey = "lang=";

    /// <summary>Inspects the first physical line of <paramref name="source"/> for a calc pragma.</summary>
    public static PragmaResult Detect(string source)
    {
        if (string.IsNullOrEmpty(source))
        {
            return new PragmaResult(null);
        }

        // Tolerate a leading UTF-8 BOM; inspect only the first physical line.
        var start = source[0] == '﻿' ? 1 : 0;
        var newline = source.IndexOf('\n', start);
        var firstLine = (newline < 0 ? source[start..] : source[start..newline])
            .TrimEnd('\r')
            .TrimEnd();

        if (!firstLine.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return new PragmaResult(null);
        }

        // A generic "#!/usr/bin/env calc" starts with "#!/", not "#!calc", so never reaches here.
        var rest = firstLine[Prefix.Length..].Trim();
        if (!rest.StartsWith(LangKey, StringComparison.Ordinal))
        {
            return new PragmaResult(null);
        }

        var version = rest[LangKey.Length..].Trim();
        return new PragmaResult(version.Length == 0 ? null : version);
    }
}
```

Edge handling baked in: BOM skip, CRLF/trailing-whitespace trim, empty `lang=` → null, missing `lang=` → null, case-sensitive (`LANG=` → null), first physical line only (line-2 pragma → null).

#### Tests to Write FIRST (RED phase) — `tests/Calc.Core.Tests/LanguagePragmaTests.cs`
```csharp
using Calc.Core.Lexing;
using Xunit;

namespace Calc.Core.Tests;

public class LanguagePragmaTests
{
    [Theory]
    [InlineData("#!calc lang=1.0\n2+2", "1.0")]
    [InlineData("#!calc lang=9.9\n", "9.9")]
    [InlineData("#!calc lang=1.0\r\n2+2", "1.0")]          // CRLF
    [InlineData("#!calc lang=1.0   \n", "1.0")]            // trailing whitespace
    [InlineData("﻿#!calc lang=1.0\n", "1.0")]         // BOM
    [InlineData("#!calc lang=1.0", "1.0")]                 // only pragma, no newline
    public void Detect_CalcPragma_ReturnsVersion(string source, string expected) =>
        Assert.Equal(expected, LanguagePragma.Detect(source).DeclaredVersion);

    [Theory]
    [InlineData("#!/usr/bin/env calc\n2+2")]               // generic shebang
    [InlineData("# just a comment\n2+2")]                  // plain comment
    [InlineData("2+2")]                                    // no pragma
    [InlineData("#!calc\n")]                               // no lang= key
    [InlineData("#!calc lang=\n")]                         // empty version
    [InlineData("#!calc LANG=1.0\n")]                      // wrong case
    [InlineData("2+2\n#!calc lang=9.9")]                   // pragma on line 2
    [InlineData("")]                                       // empty source
    public void Detect_NotACalcPragma_ReturnsNull(string source) =>
        Assert.Null(LanguagePragma.Detect(source).DeclaredVersion);
}
```

#### Impact on Existing Tests
- None. The lexer is **not** modified; existing comment tests (`LexerTests.cs:143-162`) are unaffected.

---

### Step 4: Wire `--lang-version` into `ParseArgs` + add `CliRequest.LangVersion`
**Rationale:** Delivers observables 1 and 2 (flag supported/unsupported) without touching any script path; the flag is self-contained in the parser.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | New `--lang-version` case; `langVersionOpt` local; `LangVersion` field on `CliRequest`; `ExitCodeFor` arm. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Integration tests for the flag. |

#### New Code — `ParseArgs` local (add near `Program.cs:106`)
```csharp
    var logLevel = LogLevel.Info;
    string? langVersionOpt = null;   // --lang-version; null = not explicitly pinned (→ latest)
```

#### New Code — switch case (add before the `default` arm at `Program.cs:319`)
```csharp
            case "--lang-version":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --lang-version; try --help", Array.Empty<CalcWarning>());
                }

                var langArg = args[++i];
                if (!LanguageVersion.IsSupported(langArg))
                {
                    // Usage error (exit 2). Render through ErrorFormatter so the prefix is
                    // byte-identical to the pragma path: "Error[unsupported] <message>".
                    var langErr = new CalcError(
                        ErrorKind.Unsupported,
                        Calc.Core.Ast.SourceSpan.None,
                        LanguageVersion.UnsupportedMessage(langArg));
                    return (default, ErrorFormatter.Format(langErr), Array.Empty<CalcWarning>());
                }

                langVersionOpt = langArg;
                break;
```
(`LanguageVersion` resolves via the existing `using Calc.Core.Evaluation;` at `Program.cs:7`; `ErrorFormatter`/`CalcError`/`ErrorKind` via `using Calc.Core.Errors;` at `Program.cs:6`.)

#### New Code — `CliRequest` construction (`Program.cs:340`)
Current:
```csharp
    return (new CliRequest(expr, files, format, precision, notation, showExpr, cont, output, timeoutMs, settings, logLevel),
        null, config.Warnings);
```
New:
```csharp
    return (new CliRequest(expr, files, format, precision, notation, showExpr, cont, output, timeoutMs, settings, logLevel, langVersionOpt),
        null, config.Warnings);
```

#### New Code — `CliRequest` record (`Program.cs:927`)
Current:
```csharp
    LogLevel LogLevel);      // --log-level; parsed + validated (routing is P5-011)
```
New:
```csharp
    LogLevel LogLevel,       // --log-level; parsed + validated (routing is P5-011)
    string? LangVersion);    // --lang-version; null = not explicitly pinned (→ latest)
```

#### New Code — `ExitCodeFor` (`Program.cs:347-354`)
Current:
```csharp
static int ExitCodeFor(ErrorKind kind) => kind switch
{
    ErrorKind.Parse => 2,
    ErrorKind.FileNotFound or ErrorKind.UnsupportedFormat
        or ErrorKind.CsvParse or ErrorKind.JsonParse or ErrorKind.CircularLoad => 4,
    ErrorKind.Timeout => 5,
    _ => 3,
};
```
New:
```csharp
static int ExitCodeFor(ErrorKind kind) => kind switch
{
    ErrorKind.Parse or ErrorKind.Unsupported => 2,
    ErrorKind.FileNotFound or ErrorKind.UnsupportedFormat
        or ErrorKind.CsvParse or ErrorKind.JsonParse or ErrorKind.CircularLoad => 4,
    ErrorKind.Timeout => 5,
    _ => 3,
};
```

#### Tests to Write FIRST (RED phase) — `tests/Calc.Integration.Tests/CliTests.cs` (new P5-008 region)
```csharp
[Fact]
public void Cli_LangVersion_Supported_Evaluates_Exit0()
{
    var result = RunCli("--lang-version", "1.0", "-e", "2 + 2");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("4", result.Stdout.Trim());
}

[Fact]
public void Cli_LangVersion_Unsupported_ErrorExit2()
{
    var result = RunCli("--lang-version", "9.9", "-e", "2 + 2");
    Assert.Equal(2, result.ExitCode);
    Assert.Equal(
        "Error[unsupported] language version '9.9' is not supported; this build supports 1.0",
        result.Stderr.Trim());
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_LangVersion_MissingArg_Exit2()
{
    var result = RunCli("--lang-version");
    Assert.Equal(2, result.ExitCode);
    Assert.Contains("missing argument for --lang-version", result.Stderr);
}

[Fact]
public void Cli_LangVersion_Garbage_Exit2()
{
    var result = RunCli("--lang-version", "abc", "-e", "2+2");
    Assert.Equal(2, result.ExitCode);
    Assert.Contains("Error[unsupported]", result.Stderr);
}
```

#### Impact on Existing Tests
- None. `CliRequest` is `internal` and has no external call sites; the only constructor call (`Program.cs:340`) and the record declaration are updated together. The new field is trailing and nullable, so positional readers elsewhere are unaffected.

---

### Step 5: Wire pragma detection + reconciliation into the script paths
**Rationale:** Delivers observable 3 and behaviors 4-5; depends on the version policy (Step 2), the detector (Step 3), and the request field (Step 4) all being in place.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `ReconcilePragma` helper; call it in the `.calc`-file branch, the bare-stdin path, and the trailing-stdin path. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Integration tests for pragma + conflict + scoping. |

#### New Code — shared helper (add near the other execution helpers, e.g. after `ExitCodeFor` at `Program.cs:354`)
```csharp
// Reconcile a script's declared #!calc lang= pragma with the (possibly flag-pinned)
// request version (spec §12). Returns a fully-formatted "Error[unsupported] ..." stderr
// message (a usage error, exit 2) or null when there is nothing to report.
// Precedence: an explicit --lang-version flag wins; a pragma that disagrees is a conflict.
static string? ReconcilePragma(string source, string? flagVersion)
{
    var declared = Calc.Core.Lexing.LanguagePragma.Detect(source).DeclaredVersion;
    if (declared is null)
    {
        return null;                                   // no pragma → nothing to do
    }

    if (!LanguageVersion.IsSupported(declared))
    {
        var err = new CalcError(
            ErrorKind.Unsupported,
            Calc.Core.Ast.SourceSpan.None,
            LanguageVersion.UnsupportedMessage(declared));
        return ErrorFormatter.Format(err);
    }

    if (flagVersion is not null && declared != flagVersion)
    {
        var err = new CalcError(
            ErrorKind.Unsupported,
            Calc.Core.Ast.SourceSpan.None,
            $"language version conflict: --lang-version '{flagVersion}' but script declares lang={declared}");
        return ErrorFormatter.Format(err);
    }

    return null;
}
```

#### New Code — `.calc`-file branch (in `RunBatchTo`, immediately after the successful `File.ReadAllText` at `Program.cs:448`, before the resolver wiring at line 472)
```csharp
            // Spec §12: a #!calc lang= pragma in the file must agree with the build and any
            // --lang-version flag, else a usage error before evaluation.
            if (ReconcilePragma(text, req.LangVersion) is { } pragmaError)
            {
                Console.Error.WriteLine(pragmaError);
                return 2;
            }
```

#### New Code — bare-stdin path
`RunStdinScript`/`RunSource` (`Program.cs:668, 677`) currently take no request. The bare-stdin dispatch at `Program.cs:64` has no `--lang-version` context available except through `request.LangVersion`. Thread the flag version in:

Change the dispatch at `Program.cs:64`:
```csharp
            return Console.IsInputRedirected ? RunStdinScript() : RunReplWithSettings(request.Settings);
```
to:
```csharp
            return Console.IsInputRedirected ? RunStdinScript(request.LangVersion) : RunReplWithSettings(request.Settings);
```
Change `RunStdinScript`/`RunSource` (`Program.cs:668, 677`):
```csharp
static int RunStdinScript(string? langVersion) => RunSource(Console.In.ReadToEnd(), langVersion);

static int RunSource(string source, string? langVersion)
{
    if (ReconcilePragma(source, langVersion) is { } pragmaError)
    {
        Console.Error.WriteLine(pragmaError);
        return 2;
    }

    var result = Interpreter.TryRun(source);
    // ... unchanged ...
}
```

#### New Code — trailing-stdin path (`--continue`/`--timeout`/`-f` with piped stdin)
`TrailingSource` (`Program.cs:605`) returns either `req.Expr` (an `-e` expression — must NOT be pragma-checked, decision 6) or piped stdin. In `RunBatchTo`, where `trailing` is evaluated, guard the reconcile so it only runs when the trailing program came from stdin (i.e. `req.Expr is null`):
```csharp
            // Only stdin scripts carry a pragma; an -e expression is not a script (decision 6).
            if (req.Expr is null && ReconcilePragma(trailing, req.LangVersion) is { } pragmaError)
            {
                Console.Error.WriteLine(pragmaError);
                return 2;
            }
```
(Place this immediately before the trailing source is evaluated. The exact line is in the trailing block of `RunBatchTo` after `TrailingSource` is read; the executing agent must locate the `var trailing = TrailingSource(req);` site and insert the guard before the evaluation call, applying to both text and JSON modes.)

#### Tests to Write FIRST (RED phase) — `tests/Calc.Integration.Tests/CliTests.cs`
```csharp
[Fact]
public void Cli_Pragma_Supported_Stdin_Evaluates_Exit0()
{
    var result = RunCliWithStdin("#!calc lang=1.0\n2 + 2\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("4", result.Stdout.Trim());
}

[Fact]
public void Cli_Pragma_Unsupported_Stdin_Exit2()
{
    var result = RunCliWithStdin("#!calc lang=9.9\n2 + 2\n");
    Assert.Equal(2, result.ExitCode);
    Assert.Contains(
        "Error[unsupported] language version '9.9' is not supported; this build supports 1.0",
        result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());   // raised before evaluation
}

[Fact]
public void Cli_GenericShebang_Stdin_Ignored_Exit0()
{
    var result = RunCliWithStdin("#!/usr/bin/env calc\n2 + 2\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("4", result.Stdout.Trim());
}

[Fact]
public void Cli_Pragma_Supported_File_Evaluates_Exit0()
{
    var path = WriteTemp("#!calc lang=1.0\n2 + 2\n", ".calc");
    var result = RunCli("-f", path);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("4", result.Stdout.Trim());
}

[Fact]
public void Cli_FlagAndPragma_Agree_Exit0()
{
    var result = RunCliWithStdin("#!calc lang=1.0\n2 + 2\n", "--lang-version", "1.0");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("4", result.Stdout.Trim());
}

[Fact]
public void Cli_FlagAndPragma_Conflict_Reports_Exit2()
{
    // Flag pins 1.0; pragma declares 9.9 → reported (not silently ignored), exit 2.
    var result = RunCliWithStdin("#!calc lang=9.9\n2 + 2\n", "--lang-version", "1.0");
    Assert.Equal(2, result.ExitCode);
    Assert.Contains("Error[unsupported]", result.Stderr);
}

[Fact]
public void Cli_PragmaOnSecondLine_NotTreatedAsPragma_Exit0()
{
    var result = RunCliWithStdin("2 + 2\n#!calc lang=9.9\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("4", result.Stdout.Trim());
}

[Fact]
public void Cli_OnlyPragma_Stdin_Exit0()
{
    var result = RunCliWithStdin("#!calc lang=1.0\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_Expr_WithPragmaText_NotVersionChecked_Exit0()
{
    // -e is not a script: a "#!calc lang=9.9" expression is just a comment (decision 6).
    var result = RunCli("-e", "#!calc lang=9.9");
    Assert.Equal(0, result.ExitCode);
}
```

#### Impact on Existing Tests
- `RunStdinScript`/`RunSource` gain a parameter; the only call site is the dispatch at `Program.cs:64`, updated in this step. No tests call these private statics directly.
- No existing integration tests use a leading `#!calc` line, so none break.

---

### Step 6: Update `--help`
**Rationale:** Pure text; a DoD item and behavior 7; no logic risk so it lands last.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add a `--lang-version` Options entry and a pragma/shebang note in `HelpText()`. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Assert help documents the flag and pragma. |

#### New Code — `HelpText()` Options section (add after the `--log-level` entry)
```
  --lang-version X.Y      Pin the language version for reproducibility (default: latest,
                          1.0; supported: 1.0). A script may instead declare a first-line
                          pragma '#!calc lang=X.Y'; an explicit --lang-version flag wins and
                          a conflicting pragma is an error.
```
(The executing agent should also extend the existing comment note in `HelpText()` to mention that a generic `#!...` first line is treated as a comment.)

#### Tests to Write FIRST (RED phase) — `tests/Calc.Integration.Tests/CliTests.cs`
```csharp
[Fact]
public void Cli_Help_DocumentsLangVersionAndPragma()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("--lang-version", result.Stdout);
    Assert.Contains("#!calc lang=", result.Stdout);
}
```

#### Impact on Existing Tests
- None. Existing help-text assertions check for specific substrings (e.g. temperature functions at `CliTests.cs:1457`); adding lines does not remove them.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | KindToken theories | none | add new `[Theory]` case |
| `tests/Calc.Core.Tests/LanguageVersionTests.cs` | — | new | create file |
| `tests/Calc.Core.Tests/LanguagePragmaTests.cs` | — | new | create file |
| `tests/Calc.Integration.Tests/CliTests.cs` | all existing | none | add new P5-008 region |
| `tests/Calc.Golden.Tests/LanguageVersionGoldenTests.cs` | — | new | create file |
| `tests/Calc.Core.Tests/LexerTests.cs` | comment tests | none | lexer not modified |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | generated corpus | none | not modified (`gen-golden.py --check` stays green) |

## Golden Test Plan

The generated golden corpus (`golden-examples.tsv` via `gen-golden.py`) only expresses single-line `input #=> output` pairs run through `Interpreter.Run`; it cannot encode stderr, exit codes, or multi-line scripts. So **no spec `#=>` examples are added** and the corpus is untouched.

Instead add a hand-written golden class **`tests/Calc.Golden.Tests/LanguageVersionGoldenTests.cs`** (the `StrictComplexGoldenTests` / `ConfigGoldenTests` pattern, exercising the Core seam directly — no process launch), locking the unfakeable observable string at the formatting layer:
```csharp
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Xunit;

namespace Calc.Golden.Tests;

public class LanguageVersionGoldenTests
{
    [Fact]
    public void Unsupported_RendersExactObservableString()
    {
        var err = new CalcError(
            ErrorKind.Unsupported,
            SourceSpan.None,
            LanguageVersion.UnsupportedMessage("9.9"));
        Assert.Equal(
            "Error[unsupported] language version '9.9' is not supported; this build supports 1.0",
            ErrorFormatter.Format(err));
    }

    [Theory]
    [InlineData("1.0", true)]
    [InlineData("9.9", false)]
    public void LanguageVersion_SupportPolicy(string v, bool expected) =>
        Assert.Equal(expected, LanguageVersion.IsSupported(v));

    [Fact]
    public void Pragma_StripsAndReturnsVersion() =>
        Assert.Equal("1.0", LanguagePragma.Detect("#!calc lang=1.0\n2+2").DeclaredVersion);

    [Fact]
    public void Pragma_GenericShebang_NotDetected() =>
        Assert.Null(LanguagePragma.Detect("#!/usr/bin/env calc\n2+2").DeclaredVersion);
}
```
(If `ErrorFormatter.Format(err)` includes a trailing location/colon for `SourceSpan.None`, the golden assertion must match the actual None-span rendering — `Program.cs:513` notes "ErrorFormatter now renders None-span errors without the colon (spec §11)", so the no-colon form above is correct.)

### Property test (optional, FsCheck)
`LanguagePragma.Detect` must be total (never throw) over arbitrary strings — add `Detect_NeverThrows` mirroring the parser-fuzzing discipline in CLAUDE.md §Testing.

## Risks and Edge Cases

| Risk / edge case | Mitigation / handling |
|------------------|------------------------|
| **Byte-identical message from flag vs pragma** | Both build via `LanguageVersion.UnsupportedMessage` and render via `ErrorFormatter.Format` → identical `Error[unsupported] …`. Locked by the golden test and two integration tests. |
| **Flag error exit code drift** | Flag error returns via the `ParseArgs` `Error` slot → `Execute` always exits 2 (never `ExitCodeFor`). Pragma error returns 2 explicitly at each seam. Verified by integration tests. |
| Trailing whitespace / CRLF after pragma | `Detect` does `.TrimEnd('\r').TrimEnd()`. Covered by theory cases. |
| Pragma on line 2 | Only the first physical line inspected → treated as an ordinary comment. Covered by `Cli_PragmaOnSecondLine`. |
| `#!calc lang=` (empty) / `#!calc` (no key) / `LANG=` (case) | All → null (treated as comment, non-fatal). Covered by `Detect_NotACalcPragma` theory. |
| Generic `#!/usr/bin/env calc` | Starts `#!/`, not `#!calc` → null → comment. `Cli_GenericShebang`. |
| BOM at start of file | `Detect` skips a leading `﻿`. Covered by theory. |
| Empty script that is only a pragma | Pragma recognised + supported, lexer yields no statements → empty stdout, exit 0. `Cli_OnlyPragma_Stdin_Exit0`. |
| `-e "#!calc lang=9.9"` | Pragma intentionally NOT wired to `-e` (decision 6); `#!…` is a comment → exit 0. `Cli_Expr_WithPragmaText_NotVersionChecked_Exit0`. |
| `abc` / `1` / `1.0.0` version | Folded into the single unsupported error (decision 3), exit 2. `Cli_LangVersion_Garbage`. |
| **Calc.Core boundary** | `LanguageVersion` and `LanguagePragma` are pure string logic in `Calc.Core` with no I/O; all file/stdin reading stays in `Calc.Cli`. Boundary respected. |
| `ErrorFormatter.Format` None-span rendering | Verified at `Program.cs:513` to render without a colon for None spans; the golden test asserts the exact no-colon string. |

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- --lang-version 1.0 -e "2 + 2"        # prints 4, exit 0
dotnet run --project src/Calc.Cli -- --lang-version 9.9 -e "2 + 2"        # Error[unsupported] ... to stderr, exit 2
printf '#!calc lang=1.0\n2 + 2\n' | dotnet run --project src/Calc.Cli     # prints 4
```
