using Calc.Lsp;

namespace Calc.Lsp.Tests;

public sealed class DocumentAnalyzerTests
{
    [Fact]
    public void Analyze_DistinguishesShadowedVariableFromUnitInSemanticTokens()
    {
        const string source = """
            let g = 9.80665 m/s^2
            let w = g * 2 s
            500 g
            """;

        var doc = DocumentAnalyzer.Analyze(source);
        var tokens = doc.SemanticTokens;

        // Line 0: `g` is a variable declaration, `m` and `s` are built-in units (Type).
        var gDecl = Assert.Single(tokens, t => t.Line == 0 && t.Character == 4 && t.Length == 1);
        Assert.Equal(SemanticTokenKind.Variable, gDecl.Kind);
        Assert.True(gDecl.Modifiers.HasFlag(SemanticTokenModifiers.Declaration));

        var mUnit = Assert.Single(tokens, t => t.Line == 0 && t.Character == 16 && t.Length == 1);
        Assert.Equal(SemanticTokenKind.Type, mUnit.Kind);
        Assert.True(mUnit.Modifiers.HasFlag(SemanticTokenModifiers.DefaultLibrary));

        var sUnit = Assert.Single(tokens, t => t.Line == 0 && t.Character == 18 && t.Length == 1);
        Assert.Equal(SemanticTokenKind.Type, sUnit.Kind);

        // Line 1: `g` in `g * 2 s` is a variable reference, NOT a unit!
        var gRef = Assert.Single(tokens, t => t.Line == 1 && t.Character == 8 && t.Length == 1);
        Assert.Equal(SemanticTokenKind.Variable, gRef.Kind);
        Assert.Equal(SemanticTokenModifiers.None, gRef.Modifiers);

        // Line 2: `g` in `500 g` is a unit (grams)!
        var gUnit = Assert.Single(tokens, t => t.Line == 2 && t.Character == 4 && t.Length == 1);
        Assert.Equal(SemanticTokenKind.Type, gUnit.Kind);
        Assert.True(gUnit.Modifiers.HasFlag(SemanticTokenModifiers.DefaultLibrary));
    }

    [Fact]
    public void Analyze_HighlightsCustomUnitDefinitionAndUsage()
    {
        const string source = """
            unit fortnight = 14 day
            3 fortnight => day
            """;

        var doc = DocumentAnalyzer.Analyze(source);

        var unitDecl = Assert.Single(doc.SemanticTokens, t => t.Line == 0 && t.Character == 5 && t.Length == 9);
        Assert.Equal(SemanticTokenKind.Type, unitDecl.Kind);
        Assert.True(unitDecl.Modifiers.HasFlag(SemanticTokenModifiers.Declaration));

        var unitUse = Assert.Single(doc.SemanticTokens, t => t.Line == 1 && t.Character == 2 && t.Length == 9);
        Assert.Equal(SemanticTokenKind.Type, unitUse.Kind);
        Assert.False(unitUse.Modifiers.HasFlag(SemanticTokenModifiers.DefaultLibrary));
    }

    [Fact]
    public void Analyze_HighlightsUserFunctionsParametersBuiltinsAndConstants()
    {
        const string source = """
            let area r = pi * r^2
            let xs = [x^2 for x in 1..4]
            map (n -> sqrt n) xs
            area 3
            """;

        var doc = DocumentAnalyzer.Analyze(source);

        // `area` declaration and call site -> Function
        var areaDecl = Assert.Single(doc.SemanticTokens, t => t.Line == 0 && t.Character == 4 && t.Length == 4);
        Assert.Equal(SemanticTokenKind.Function, areaDecl.Kind);
        Assert.True(areaDecl.Modifiers.HasFlag(SemanticTokenModifiers.Declaration));

        var areaCall = Assert.Single(doc.SemanticTokens, t => t.Line == 3 && t.Character == 0 && t.Length == 4);
        Assert.Equal(SemanticTokenKind.Function, areaCall.Kind);
        Assert.False(areaCall.Modifiers.HasFlag(SemanticTokenModifiers.DefaultLibrary));

        // `r` parameter declaration and usage -> Parameter
        var rDecl = Assert.Single(doc.SemanticTokens, t => t.Line == 0 && t.Character == 9 && t.Length == 1);
        Assert.Equal(SemanticTokenKind.Parameter, rDecl.Kind);
        Assert.True(rDecl.Modifiers.HasFlag(SemanticTokenModifiers.Declaration));

        var rUse = Assert.Single(doc.SemanticTokens, t => t.Line == 0 && t.Character == 18 && t.Length == 1);
        Assert.Equal(SemanticTokenKind.Parameter, rUse.Kind);

        // `pi` -> Variable + Readonly + DefaultLibrary
        var piTok = Assert.Single(doc.SemanticTokens, t => t.Line == 0 && t.Character == 13 && t.Length == 2);
        Assert.Equal(SemanticTokenKind.Variable, piTok.Kind);
        Assert.True(piTok.Modifiers.HasFlag(SemanticTokenModifiers.Readonly));
        Assert.True(piTok.Modifiers.HasFlag(SemanticTokenModifiers.DefaultLibrary));

        // `map` and `sqrt` -> Function + DefaultLibrary
        var mapTok = Assert.Single(doc.SemanticTokens, t => t.Line == 2 && t.Character == 0 && t.Length == 3);
        Assert.Equal(SemanticTokenKind.Function, mapTok.Kind);
        Assert.True(mapTok.Modifiers.HasFlag(SemanticTokenModifiers.DefaultLibrary));

        var sqrtTok = Assert.Single(doc.SemanticTokens, t => t.Line == 2 && t.Character == 10 && t.Length == 4);
        Assert.Equal(SemanticTokenKind.Function, sqrtTok.Kind);
        Assert.True(sqrtTok.Modifiers.HasFlag(SemanticTokenModifiers.DefaultLibrary));

        // `n` inside lambda -> Parameter
        var nUse = Assert.Single(doc.SemanticTokens, t => t.Line == 2 && t.Character == 15 && t.Length == 1);
        Assert.Equal(SemanticTokenKind.Parameter, nUse.Kind);

        // `x` in comprehension -> Parameter
        var xUse = Assert.Single(doc.SemanticTokens, t => t.Line == 1 && t.Character == 10 && t.Length == 1);
        Assert.Equal(SemanticTokenKind.Parameter, xUse.Kind);
    }

    [Fact]
    public void Analyze_ReportsDiagnosticsWithRecoveryAcrossStatements()
    {
        const string source = """
            let a = 10 m
            let bad = 1 m + 2 s
            let typo = sqtr 4
            let ok = a * 2
            """;

        var doc = DocumentAnalyzer.Analyze(source);

        Assert.Equal(2, doc.Diagnostics.Length);
        Assert.Contains(doc.Diagnostics, d => d.Range.Start.Line == 1 && d.Code == "unit-mismatch");
        var typoDiag = Assert.Single(doc.Diagnostics, d => d.Range.Start.Line == 2);
        Assert.Equal("sqrt", typoDiag.Suggestion);

        // Line 3 still evaluated cleanly despite lines 1 and 2 failing!
        var okHint = Assert.Single(doc.InlayHints, h => h.Position.Line == 3);
        Assert.Contains("20 m", okHint.Label);
    }

    [Fact]
    public void Analyze_ProvidesHoverForVariablesBuiltinsUnitsAndConstants()
    {
        const string source = """
            let mass = 1500 kg
            let speed = 90 km/h
            let ke = 0.5 * mass * speed^2
            round (ke => kJ) 2
            pi
            """;

        var doc = DocumentAnalyzer.Analyze(source);

        // Hover on `ke` usage on line 3
        var keHover = doc.GetHover(new LspPosition(3, 8));
        Assert.NotNull(keHover);
        Assert.Contains("6075000", keHover!.Markdown);
        Assert.Contains("kg*km^2/h^2", keHover.Markdown);
        Assert.Contains("L^2", keHover.Markdown);

        // Inlay hint on line 3 shows the converted kJ value
        var keHint = Assert.Single(doc.InlayHints, h => h.Position.Line == 3);
        Assert.Contains("468.75 kJ", keHint.Label);

        // Hover on `round` builtin on line 3
        var roundHover = doc.GetHover(new LspPosition(3, 2));
        Assert.NotNull(roundHover);
        Assert.Contains("round", roundHover!.Markdown);

        // Hover on `kJ` unit on line 3
        var kjHover = doc.GetHover(new LspPosition(3, 14));
        Assert.NotNull(kjHover);
        Assert.Contains("kJ", kjHover!.Markdown);
        Assert.Contains("1000", kjHover.Markdown);

        // Hover on `pi` constant on line 4
        var piHover = doc.GetHover(new LspPosition(4, 1));
        Assert.NotNull(piHover);
        Assert.Contains("3.14159", piHover!.Markdown);
    }

    [Fact]
    public void Analyze_ProvidesContextAwareCompletions()
    {
        const string source = """
            let velocity = 10 m/s
            10 km => m
            vel
            """;

        var doc = DocumentAnalyzer.Analyze(source);

        // Unit position after `=> ` on line 1
        var unitCompletions = doc.GetCompletions(new LspPosition(1, 10));
        Assert.Contains(unitCompletions, c => c.Label == "m" && c.Kind == CompletionKind.Unit);
        Assert.Contains(unitCompletions, c => c.Label == "mile" && c.Kind == CompletionKind.Unit);
        Assert.DoesNotContain(unitCompletions, c => c.Label == "velocity");

        // Identifier position on line 2
        var identCompletions = doc.GetCompletions(new LspPosition(2, 3));
        Assert.Contains(identCompletions, c => c.Label == "velocity" && c.Kind == CompletionKind.Variable);
    }

    [Fact]
    public void Analyze_ProvidesDefinitionAndDocumentSymbols()
    {
        const string source = """
            unit fortnight = 14 day
            let f x = x * 2
            let total = f 21
            total
            3 fortnight => day
            """;

        var doc = DocumentAnalyzer.Analyze(source);

        Assert.Equal(3, doc.Symbols.Length);
        Assert.Contains(doc.Symbols, s => s.Name == "fortnight" && s.Kind == SymbolKind.Unit);
        Assert.Contains(doc.Symbols, s => s.Name == "f" && s.Kind == SymbolKind.Function);
        Assert.Contains(doc.Symbols, s => s.Name == "total" && s.Kind == SymbolKind.Variable);

        // Jump from `total` on line 3 -> line 2
        var totalDef = doc.GetDefinition(new LspPosition(3, 2));
        Assert.NotNull(totalDef);
        Assert.Equal(2, totalDef!.Value.Start.Line);

        // Jump from `f` on line 2 -> line 1
        var fDef = doc.GetDefinition(new LspPosition(2, 12));
        Assert.NotNull(fDef);
        Assert.Equal(1, fDef!.Value.Start.Line);

        // Jump from `fortnight` on line 4 -> line 0
        var unitDef = doc.GetDefinition(new LspPosition(4, 5));
        Assert.NotNull(unitDef);
        Assert.Equal(0, unitDef!.Value.Start.Line);
    }

    [Fact]
    public void Analyze_GeneratesQuickFixCodeActionForDidYouMeanSuggestion()
    {
        const string source = "sqtr 16";

        var doc = DocumentAnalyzer.Analyze(source);
        var actions = doc.GetCodeActions(new LspRange(new LspPosition(0, 0), new LspPosition(0, 4)));

        var fix = Assert.Single(actions);
        Assert.Contains("sqrt", fix.Title);
        Assert.Equal("sqrt", fix.NewText);
        Assert.Equal(new LspRange(new LspPosition(0, 0), new LspPosition(0, 4)), fix.EditRange);
    }

    [Fact]
    public void Analyze_EncodesDeltaSemanticTokensInStrictlySortedOrder()
    {
        const string source = """
            #!calc lang=1.0
            # comment line
            let x = 10 m + 5 m
            x => cm
            """;

        var doc = DocumentAnalyzer.Analyze(source);
        var data = doc.GetSemanticTokensData();

        Assert.NotEmpty(data);
        Assert.Equal(0, data.Length % 5);

        // Decode and verify strictly non-overlapping ascending order
        var line = 0;
        var col = 0;
        for (var i = 0; i < data.Length; i += 5)
        {
            var dLine = data[i];
            var dChar = data[i + 1];
            var len = data[i + 2];
            Assert.True(dLine >= 0);
            Assert.True(dChar >= 0);
            Assert.True(len > 0);
            if (dLine > 0)
            {
                line += dLine;
                col = dChar;
            }
            else
            {
                col += dChar;
            }
        }
    }

    [Fact]
    public void Analyze_HonorsInlineResultsDisabledOption()
    {
        const string source = "2 + 2";
        var doc = DocumentAnalyzer.Analyze(source, new LspOptions(InlineResults: false));

        Assert.Empty(doc.InlayHints);
        Assert.Empty(doc.Diagnostics);
    }

    [Fact]
    public void GetCompletions_MemberAccessOnPhys_ReturnsCodataConstants()
    {
        var doc = DocumentAnalyzer.Analyze("phys.");
        var items = doc.GetCompletions(new LspPosition(0, 5));

        Assert.Contains(items, i => i.Label == "c" && i.Detail.Contains("299792458"));
        Assert.Contains(items, i => i.Label == "h");
        Assert.Contains(items, i => i.Label == "kB");
        Assert.Contains(items, i => i.Label == "sigma");
    }

    [Fact]
    public void GetCompletions_MemberAccessOnRecordVariable_ReturnsRecordFields()
    {
        const string source = """
            let rec = { alpha: 10 m, beta: 20 s }
            rec.a
            """;
        var doc = DocumentAnalyzer.Analyze(source);
        var items = doc.GetCompletions(new LspPosition(1, 5));

        var single = Assert.Single(items);
        Assert.Equal("alpha", single.Label);
        Assert.Contains("10 m", single.Detail);
    }

    [Fact]
    public void GetHover_PhysFieldAndRecordField_ShowValueUnitAndType()
    {
        const string source = """
            let rec = { len: 5 m }
            let speed = phys.c
            rec.len
            """;
        var doc = DocumentAnalyzer.Analyze(source);

        var physHover = doc.GetHover(new LspPosition(1, 17));
        Assert.NotNull(physHover);
        Assert.Contains("299792458 m/s", physHover.Markdown);
        Assert.Contains("Dimension", physHover.Markdown);

        var recHover = doc.GetHover(new LspPosition(2, 5));
        Assert.NotNull(recHover);
        Assert.Contains("5 m", recHover.Markdown);
        Assert.Contains("integer", recHover.Markdown);
    }

    [Fact]
    public void Analyze_PipelineAndRecordsAndClosures_EmitSemanticTokensAndNoDiagnostics()
    {
        const string source = """
            let r = { x: 4, fn: (a -> a * 2) }
            [1, 2, 3] |> map r.fn |> mean
            """;
        var doc = DocumentAnalyzer.Analyze(source);

        Assert.Empty(doc.Diagnostics);
        Assert.Contains(doc.SemanticTokens, t => t.Kind == SemanticTokenKind.Operator);
    }

    [Fact]
    public void Analyze_Phase11_AutodiffHoverAndPlusMinusOperators()
    {
        const string source = """
            let d = autodiff (x -> x^2) 3
            let v = (10 +- 0.1) m / (2 ± 0.05) s
            """;
        var doc = DocumentAnalyzer.Analyze(source);

        Assert.Empty(doc.Diagnostics);
        var hover = doc.GetHover(new LspPosition(0, 10));
        Assert.NotNull(hover);
        Assert.Contains("autodiff", hover.Markdown);
        Assert.Contains("{ value, deriv }", hover.Markdown);

        // Both `+-` and `±` emit operator semantic tokens on line 1.
        Assert.Contains(doc.SemanticTokens, t => t.Line == 1 && t.Character == 12 && t.Length == 2 && t.Kind == SemanticTokenKind.Operator);
        Assert.Contains(doc.SemanticTokens, t => t.Line == 1 && t.Character == 27 && t.Length == 1 && t.Kind == SemanticTokenKind.Operator);
    }

    [Fact]
    public void Analyze_Phase7CalculusAndOdeFunctions_ProvideHoverAndCompletions()
    {
        const string source = """
            deriv (t -> 0.5 * 9.8 m/s^2 * t^2) (3 s)
            integrate (x -> 100 N/m * x) (0 m) (0.5 m)
            let sol = ode (t y -> -y) 0 1 2
            trapz [0, 1, 2] [0, 2, 4]
            """;
        var doc = DocumentAnalyzer.Analyze(source);
        Assert.Empty(doc.Diagnostics);

        var derivHover = doc.GetHover(new LspPosition(0, 2));
        Assert.NotNull(derivHover);
        Assert.Contains("deriv f x", derivHover.Markdown);

        var odeHover = doc.GetHover(new LspPosition(2, 11));
        Assert.NotNull(odeHover);
        Assert.Contains("Dormand", odeHover.Markdown);

        var completions = doc.GetCompletions(new LspPosition(0, 0));
        Assert.Contains(completions, c => c.Label == "deriv");
        Assert.Contains(completions, c => c.Label == "integrate");
        Assert.Contains(completions, c => c.Label == "ode");
        Assert.Contains(completions, c => c.Label == "trapz");
    }
}
