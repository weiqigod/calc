using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Presentation;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

public sealed class PresentationTests
{
    private static Expr ParseSingle(string source, UnitRegistry? units = null)
    {
        units ??= new UnitRegistry();
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens, units).ParseProgram();
        return Assert.Single(program.Statements);
    }

    // -------------------------------------------------------------------------
    // MathFormatter — MathML & LaTeX
    // -------------------------------------------------------------------------

    [Fact]
    public void MathFormatter_FractionAndPower_RendersMathMlAndLatex()
    {
        var expr = ParseSingle("(a + b) / (c ^ 2)");
        var mathml = MathFormatter.ToMathMl(expr);
        var latex = MathFormatter.ToLatex(expr);

        Assert.StartsWith("<math xmlns=\"http://www.w3.org/1998/Math/MathML\" display=\"inline\">", mathml);
        Assert.EndsWith("</math>", mathml);
        Assert.Contains("<mfrac>", mathml);
        Assert.Contains("<msup>", mathml);
        Assert.Equal(@"\frac{a + b}{c^{2}}", latex);
    }

    [Fact]
    public void MathFormatter_PrecedenceParenthesization_MatchesGrammar()
    {
        Assert.Equal("2^{3^{2}}", MathFormatter.ToLatex(ParseSingle("2 ^ 3 ^ 2")));
        Assert.Equal("(2^{3})^{2}", MathFormatter.ToLatex(ParseSingle("(2 ^ 3) ^ 2")));
        Assert.Equal("-2^{2}", MathFormatter.ToLatex(ParseSingle("-2 ^ 2")));
        Assert.Equal("(-2)^{2}", MathFormatter.ToLatex(ParseSingle("(-2) ^ 2")));
        Assert.Equal("(a + b) \\cdot c", MathFormatter.ToLatex(ParseSingle("(a + b) * c")));
    }

    [Fact]
    public void MathFormatter_RootsAndAbs_RenderSpecialForms()
    {
        var sqrtExpr = ParseSingle("sqrt (x + 1)");
        Assert.Contains("<msqrt>", MathFormatter.ToMathMl(sqrtExpr));
        Assert.Equal(@"\sqrt{x + 1}", MathFormatter.ToLatex(sqrtExpr));

        var cbrtExpr = ParseSingle("cbrt 27");
        Assert.Contains("<mroot>", MathFormatter.ToMathMl(cbrtExpr));
        Assert.Equal(@"\sqrt[3]{27}", MathFormatter.ToLatex(cbrtExpr));

        var absExpr = ParseSingle("abs (-5)");
        Assert.Contains("<mo>|</mo>", MathFormatter.ToMathMl(absExpr));
        Assert.Equal(@"\left|-5\right|", MathFormatter.ToLatex(absExpr));
    }

    [Fact]
    public void MathFormatter_CalculusForms_RenderIntegralsDerivativesAndGradients()
    {
        var intLambda = ParseSingle("integrate (x -> k_spring * x) (0 m) (0.4 m)");
        var intMathMl = MathFormatter.ToMathMl(intLambda);
        var intLatex = MathFormatter.ToLatex(intLambda);
        Assert.Contains("&#x222B;", intMathMl);
        Assert.Contains("<msubsup>", intMathMl);
        Assert.Contains("<msub>", intMathMl);
        Assert.Contains(@"\int_{0\,\mathrm{m}}^{0.4\,\mathrm{m}}", intLatex);
        Assert.Contains(@"k_{\text{spring}} \cdot x\,dx", intLatex);

        var intFn = ParseSingle("integrate f 0 1");
        Assert.Equal(@"\int_{0}^{1} f(x)\,dx", MathFormatter.ToLatex(intFn));

        var derivExpr = ParseSingle("deriv pos (3 s)");
        Assert.Contains("<mfrac>", MathFormatter.ToMathMl(derivExpr));
        Assert.Equal(@"\left.\frac{d}{dx} \mathrm{pos}\right|_{3\,\mathrm{s}}", MathFormatter.ToLatex(derivExpr));

        var adExpr = ParseSingle("autodiff poly 3");
        Assert.Equal(@"\left.\frac{d}{dx} \mathrm{poly}\right|_{3}", MathFormatter.ToLatex(adExpr));

        var deriv2Expr = ParseSingle("deriv2 pos (3 s)");
        Assert.Equal(@"\left.\frac{d^2}{dx^2} \mathrm{pos}\right|_{3\,\mathrm{s}}", MathFormatter.ToLatex(deriv2Expr));

        var gradExpr = ParseSingle("grad energy [3, 0]");
        Assert.Contains("&#x2207;", MathFormatter.ToMathMl(gradExpr));
        Assert.Equal(@"\nabla \mathrm{energy}(\left[3, 0\right])", MathFormatter.ToLatex(gradExpr));

        var adGradExpr = ParseSingle("adGrad energy [3, 0]");
        Assert.Equal(@"\nabla \mathrm{energy}(\left[3, 0\right])", MathFormatter.ToLatex(adGradExpr));
    }

    [Fact]
    public void MathFormatter_GreekSubscriptsAndPhysicalConstants_RenderProperSymbols()
    {
        Assert.Contains("&#x3C0;", MathFormatter.ToMathMl(ParseSingle("pi")));
        Assert.Equal(@"\pi", MathFormatter.ToLatex(ParseSingle("pi")));
        Assert.Equal(@"\tau", MathFormatter.ToLatex(ParseSingle("tau")));
        Assert.Equal(@"\varphi", MathFormatter.ToLatex(ParseSingle("phi")));
        Assert.Equal(@"\Delta", MathFormatter.ToLatex(ParseSingle("Delta")));
        Assert.Equal(@"\Omega", MathFormatter.ToLatex(ParseSingle("Omega")));
        Assert.Equal(@"\infty", MathFormatter.ToLatex(ParseSingle("inf")));

        Assert.Equal(@"k_{\text{spring}}", MathFormatter.ToLatex(ParseSingle("k_spring")));
        Assert.Equal(@"v_{0}", MathFormatter.ToLatex(ParseSingle("v_0")));
        Assert.Equal(@"x_{\min}", MathFormatter.ToLatex(ParseSingle("x_min")));
        Assert.Equal(@"f_{\text{res}}", MathFormatter.ToLatex(ParseSingle("f_res")));
        Assert.Equal(@"\lambda_{\text{sun}}", MathFormatter.ToLatex(ParseSingle("lambda_sun")));

        Assert.Equal(@"\hbar", MathFormatter.ToLatex(ParseSingle("phys.hbar")));
        Assert.Equal(@"k_{B}", MathFormatter.ToLatex(ParseSingle("phys.kB")));
        Assert.Equal(@"N_{A}", MathFormatter.ToLatex(ParseSingle("phys.NA")));
        Assert.Equal(@"g_{0}", MathFormatter.ToLatex(ParseSingle("phys.g0")));
        Assert.Equal(@"q_{e}", MathFormatter.ToLatex(ParseSingle("phys.qe")));
        Assert.Equal(@"m_{e}", MathFormatter.ToLatex(ParseSingle("phys.me")));
        Assert.Equal(@"m_{p}", MathFormatter.ToLatex(ParseSingle("phys.mp")));
        Assert.Equal(@"\varepsilon_{0}", MathFormatter.ToLatex(ParseSingle("phys.eps0")));
        Assert.Equal(@"\mu_{0}", MathFormatter.ToLatex(ParseSingle("phys.mu0")));
        Assert.Equal(@"\sigma", MathFormatter.ToLatex(ParseSingle("phys.sigma")));
        Assert.Equal(@"c", MathFormatter.ToLatex(ParseSingle("phys.c")));
        Assert.Equal(@"h", MathFormatter.ToLatex(ParseSingle("phys.h")));
        Assert.Equal(@"R", MathFormatter.ToLatex(ParseSingle("phys.R")));
        Assert.Equal(@"G", MathFormatter.ToLatex(ParseSingle("phys.G")));
        Assert.Equal(@"a.\mathrm{b}", MathFormatter.ToLatex(ParseSingle("a.b")));
    }

    [Fact]
    public void MathFormatter_UnitsAndConversions_RenderUprightWithRealSuperscripts()
    {
        var ua = Assert.IsType<UnitAttachment>(ParseSingle("9.80665 m/s^2"));
        var unitMl = MathFormatter.FormatUnitMathMl(ua.Unit);
        var unitLatex = MathFormatter.FormatUnitLatex(ua.Unit);
        Assert.Contains("<mtext>m</mtext>", unitMl);
        Assert.Contains("<msup><mtext>s</mtext><mn>2</mn></msup>", unitMl);
        Assert.Equal(@"\mathrm{m}/\mathrm{s}^{2}", unitLatex);

        var forceMl = MathFormatter.FormatUnitMathMl("kg*m/s^2");
        var forceLatex = MathFormatter.FormatUnitLatex("kg*m/s^2");
        Assert.Contains("&#xB7;", forceMl);
        Assert.Contains("<msup><mtext>s</mtext><mn>2</mn></msup>", forceMl);
        Assert.Equal(@"\mathrm{kg}\cdot\mathrm{m}/\mathrm{s}^{2}", forceLatex);

        var conv = ParseSingle("10 ft => m");
        Assert.Contains("&#x21D2;", MathFormatter.ToMathMl(conv));
        Assert.Equal(@"10\,\mathrm{ft} \Rightarrow \mathrm{m}", MathFormatter.ToLatex(conv));
    }

    [Fact]
    public void MathFormatter_OperatorsCollectionsAndStatements_AllHandled()
    {
        // Uncertainty +- / ±
        var unc = ParseSingle("(10 +- 0.1) m");
        Assert.Contains("&#xB1;", MathFormatter.ToMathMl(unc));
        Assert.Equal(@"(10 \pm 0.1)\,\mathrm{m}", MathFormatter.ToLatex(unc));

        // Relational, logical, unary !, elementwise
        Assert.Contains(@"\le", MathFormatter.ToLatex(ParseSingle("a <= b")));
        Assert.Contains(@"\ge", MathFormatter.ToLatex(ParseSingle("a >= b")));
        Assert.Contains(@"\neq", MathFormatter.ToLatex(ParseSingle("a != b")));
        Assert.Contains(@"\land", MathFormatter.ToLatex(ParseSingle("a && b")));
        Assert.Contains(@"\lor", MathFormatter.ToLatex(ParseSingle("a || b")));
        Assert.Contains(@"\neg", MathFormatter.ToLatex(ParseSingle("!flag")));
        Assert.Contains(".*", MathFormatter.ToLatex(ParseSingle("A .* B")));

        // Standard trig upright
        var trigMl = MathFormatter.ToMathMl(ParseSingle("sin(x) + cos(x)"));
        Assert.Contains("<mi mathvariant=\"normal\">sin</mi>", trigMl);
        Assert.Contains(@"\sin(x) + \cos(x)", MathFormatter.ToLatex(ParseSingle("sin(x) + cos(x)")));

        // Matrix, record, indexing, range, conditional, lambda, comprehension, pipeline
        var mat = ParseSingle("[1, 2; 3, 4]");
        Assert.Contains("<mtable>", MathFormatter.ToMathMl(mat));
        Assert.Contains(@"\begin{bmatrix}", MathFormatter.ToLatex(mat));

        var rec = ParseSingle("{ x: 1, y: 2 }");
        Assert.Contains("x", MathFormatter.ToLatex(rec));

        var idx = ParseSingle("M[1, 0]");
        Assert.Equal(@"M[1, 0]", MathFormatter.ToLatex(idx));

        var range = ParseSingle("0..2..10");
        Assert.Contains("..", MathFormatter.ToLatex(range));

        var cond = ParseSingle("if x > 0 then x else -x");
        Assert.Contains(@"\text{if }", MathFormatter.ToLatex(cond));

        var pipe = ParseSingle("xs |> sort");
        Assert.Contains(@"\triangleright", MathFormatter.ToLatex(pipe));

        var comp = ParseSingle("[x^2 for x in 1..5 if x > 2]");
        Assert.Contains(@"\in", MathFormatter.ToLatex(comp));

        var letStmt = ParseSingle("let v_0 = 5 m/s");
        Assert.Equal(@"v_{0} = 5\,\mathrm{m}/\mathrm{s}", MathFormatter.ToLatex(letStmt));

        var fnDef = ParseSingle("let f x y = x + y");
        Assert.Equal(@"f(x, y) = x + y", MathFormatter.ToLatex(fnDef));

        var multiFn = ParseSingle("let g x =\n    let y = x + 1\n    y * 2");
        Assert.Contains("<mtable", MathFormatter.ToMathMl(multiFn));
        Assert.Contains(@"\begin{aligned}", MathFormatter.ToLatex(multiFn));

        var unitDef = ParseSingle("unit fortnight = 14 day");
        Assert.Contains("fortnight", MathFormatter.ToLatex(unitDef));

        var loadStmt = ParseSingle("load \"data.csv\"");
        Assert.Equal(@"\text{load ""data.csv""}", MathFormatter.ToLatex(loadStmt));

        var withUnit = ParseSingle("withUnit m/s 10");
        Assert.Contains("withUnit", MathFormatter.ToMathMl(withUnit));
        Assert.Equal(@"\mathrm{withUnit}(\mathrm{m}/\mathrm{s}, 10)", MathFormatter.ToLatex(withUnit));

        var lam1 = ParseSingle("map (x -> x + 1) [1, 2]");
        Assert.Contains("&#x21A6;", MathFormatter.ToMathMl(lam1));
        Assert.Contains(@"\mapsto", MathFormatter.ToLatex(lam1));

        var lam2 = ParseSingle("reduce (a b -> a + b) 0 [1, 2]");
        Assert.Contains(@"(a, b) \mapsto a + b", MathFormatter.ToLatex(lam2));
    }

    [Fact]
    public void MathFormatter_HtmlEscapesSpecialCharacters_NoXss()
    {
        var expr = ParseSingle("\"<script>alert('x')</script>\"");
        var mathml = MathFormatter.ToMathMl(expr);
        Assert.DoesNotContain("<script>", mathml);
        Assert.Contains("&lt;script&gt;", mathml);
    }

    // -------------------------------------------------------------------------
    // DocumentBuilder — Prose, Directives, Outputs, Error Recovery
    // -------------------------------------------------------------------------

    [Fact]
    public void DocumentBuilder_PragmaDirectivesAndMarkdownProse_ParsedCleanly()
    {
        var src = """
            #!calc lang=1.0
            # @title Beam Deflection Analysis
            # @note Uses **Euler-Bernoulli** theory with *exact* `decimal` math.
            # @warn Assumes small deflections (< 5%).
            # ## Parameters
            # - Span length `L`
            # - Elastic modulus `E`
            # ---
            # @hide
            let hidden_helper = 42
            # @collapse
            let L = 4 m # beam span
            L * 2
            """;

        var doc = DocumentBuilder.Build(src);

        Assert.Equal("#!calc lang=1.0", doc.Pragma);
        Assert.Equal("Beam Deflection Analysis", doc.Title);

        // Pragma must not become a prose block.
        Assert.DoesNotContain(doc.Blocks.OfType<ProseBlock>(), p => p.RawMarkdown.Contains("#!calc"));

        var note = Assert.Single(doc.Blocks.OfType<ProseBlock>(), p => p.Kind == ProseKind.NoteCallout);
        Assert.Contains("<strong>Euler-Bernoulli</strong>", note.Html);
        Assert.Contains("<em>exact</em>", note.Html);
        Assert.Contains("<code>decimal</code>", note.Html);

        var warn = Assert.Single(doc.Blocks.OfType<ProseBlock>(), p => p.Kind == ProseKind.WarnCallout);
        Assert.Contains("&lt; 5%", warn.Html);

        var heading = Assert.Single(doc.Blocks.OfType<ProseBlock>(), p => p.Kind == ProseKind.Heading);
        Assert.Equal(2, heading.HeadingLevel);
        Assert.Equal("Parameters", heading.MarkdownText);

        var listPara = Assert.Single(doc.Blocks.OfType<ProseBlock>(), p => p.Kind == ProseKind.Paragraph);
        Assert.Contains("<ul>", listPara.Html);
        Assert.Contains("<li>", listPara.Html);

        Assert.Contains(doc.Blocks.OfType<ProseBlock>(), p => p.Kind == ProseKind.Divider);

        var cells = doc.Blocks.OfType<CellBlock>().ToList();
        Assert.Equal(3, cells.Count);

        Assert.True(cells[0].IsHidden);
        Assert.True(cells[0].IsHelperBinding);
        Assert.Equal("hidden_helper", cells[0].BindingName);

        Assert.True(cells[1].IsCollapsed);
        Assert.False(cells[1].IsHidden);
        Assert.Equal("beam span", cells[1].InlineComment);
        Assert.Equal("L", cells[1].BindingName);
        Assert.Equal("4 m", cells[1].Output?.FormattedText);
        Assert.Equal("m", cells[1].Output?.SiDimension);

        Assert.False(cells[2].IsHelperBinding);
        Assert.Equal("8 m", cells[2].Output?.FormattedText);
    }

    [Fact]
    public void DocumentBuilder_RichValueOutputs_PopulateAllPresentationMetadata()
    {
        var src = """
            # Title Promoted Automatically

            # Section Heading Before Code
            let force = 10 N
            let speed = (10 +- 0.1) m / (2 +- 0.05) s
            let z = 3+4i
            let short_v = [1, 2, 3, 4]
            let long_v = linspace 0 10 200
            let small_m = [1, 2; 3, 4]
            let big_m = identity 10
            let rec_plain = { a: 1 m, b: "ok" }
            let ode_sol = rk4Trace (t y -> -y) 0 1 1 20
            plot (x -> sin(x)) 0 6
            1 / 0
            2 + 2
            """;

        var doc = DocumentBuilder.Build(src);

        Assert.Equal("Title Promoted Automatically", doc.Title);
        Assert.Contains(doc.Blocks.OfType<ProseBlock>(), p => p.Kind == ProseKind.Title);
        Assert.Contains(doc.Blocks.OfType<ProseBlock>(), p => p.Kind == ProseKind.Heading && p.HeadingLevel == 3);

        var cells = doc.Blocks.OfType<CellBlock>().ToList();

        // Scalar with SI dimension (N = kg·m/s²)
        var forceOut = cells[0].Output!;
        Assert.Equal("scalar", forceOut.Kind);
        Assert.Equal("N", forceOut.Unit);
        Assert.Equal("kg·m/s²", forceOut.SiDimension);

        // Uncertain with relative error ±2.69%
        var speedOut = cells[1].Output!;
        Assert.Equal("uncertain", speedOut.Kind);
        Assert.Equal("±2.69%", speedOut.RelativeErrorText);

        // Complex with polar form 5 ∠ 53.13°
        var complexOut = cells[2].Output!;
        Assert.Equal("complex", complexOut.Kind);
        Assert.Equal("5 ∠ 53.13°", complexOut.PolarText);

        // Short vector (<= 10)
        var shortVecOut = cells[3].Output!;
        Assert.Equal("vector", shortVecOut.Kind);
        Assert.NotNull(shortVecOut.ShortVectorItems);
        Assert.Equal(4, shortVecOut.ShortVectorItems.Value.Length);
        Assert.Null(shortVecOut.VectorStats);

        // Long vector (> 10) with sparkline <= 48 points in [0, 1]
        var longVecOut = cells[4].Output!;
        Assert.Equal("vector", longVecOut.Kind);
        Assert.NotNull(longVecOut.VectorStats);
        Assert.Equal(200, longVecOut.VectorStats.Count);
        Assert.InRange(longVecOut.VectorStats.SparklinePoints.Length, 2, 48);
        Assert.All(longVecOut.VectorStats.SparklinePoints, pt => Assert.InRange(pt, 0.0, 1.0));
        Assert.Equal(6, longVecOut.VectorStats.PreviewItems.Length);

        // Small matrix (<= 8x8)
        var smallMatOut = cells[5].Output!;
        Assert.Equal("matrix", smallMatOut.Kind);
        Assert.NotNull(smallMatOut.Matrix);
        Assert.True(smallMatOut.Matrix.IsSmallMathMatrix);
        Assert.False(smallMatOut.Matrix.Truncated);

        // Larger matrix (10x10)
        var bigMatOut = cells[6].Output!;
        Assert.Equal("matrix", bigMatOut.Kind);
        Assert.NotNull(bigMatOut.Matrix);
        Assert.False(bigMatOut.Matrix.IsSmallMathMatrix);
        Assert.Equal(10, bigMatOut.Matrix.Rows);

        // Plain record
        var plainRecOut = cells[7].Output!;
        Assert.Equal("record", plainRecOut.Kind);
        Assert.NotNull(plainRecOut.Record);
        Assert.Equal(2, plainRecOut.Record.Fields.Length);
        Assert.Null(plainRecOut.Record.ColumnarTable);

        // Columnar record (ODE trace { t, y })
        var odeRecOut = cells[8].Output!;
        Assert.Equal("record", odeRecOut.Kind);
        Assert.NotNull(odeRecOut.Record?.ColumnarTable);
        Assert.Equal(21, odeRecOut.Record.ColumnarTable.TotalRows);
        Assert.Equal(["t", "y"], odeRecOut.Record.ColumnarTable.Headers.ToArray());

        // Plot
        var plotOut = cells[9].Output!;
        Assert.Equal("plot", plotOut.Kind);
        Assert.NotNull(plotOut.Svg);
        Assert.Contains("<svg", plotOut.Svg);
        Assert.NotNull(plotOut.PlotSummary);

        // Error recovery: division by zero produces CellDiagnostic, next cell still evaluates!
        var errCell = cells[10];
        Assert.NotNull(errCell.Error);
        Assert.Equal("division-by-zero", errCell.Error.Code);
        Assert.Null(errCell.Output);

        var afterErrCell = cells[11];
        Assert.Null(afterErrCell.Error);
        Assert.Equal("4", afterErrCell.Output?.FormattedText);
    }

    [Fact]
    public void DocumentBuilder_AllTenShowcaseScripts_BuildWithZeroErrors()
    {
        var repoRoot = FindRepoRoot();
        var showcaseDir = Path.Combine(repoRoot, "sample", "showcase");
        var scripts = Directory.GetFiles(showcaseDir, "*.calc")
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(10, scripts.Length);

        // Pure in-memory resolver for 06_data_pipeline.calc (keeps Calc.Core.Tests independent of Calc.IO).
        ImportResult ShowcaseImportResolver(string path) => Path.GetFileName(path) switch
        {
            "telemetry.csv" => new ImportResult(
                "/showcase/telemetry.csv",
                [
                    ("time_s", new VectorValue([new ScalarValue(0.0m, true), new ScalarValue(1.0m, true), new ScalarValue(2.0m, true), new ScalarValue(3.0m, true), new ScalarValue(4.0m, true)])),
                    ("voltage_mv", new VectorValue([new IntegerValue(4980), new IntegerValue(5020), new NaNValue(), new IntegerValue(4990), new IntegerValue(5010)])),
                    ("current_ma", new VectorValue([new IntegerValue(996), new IntegerValue(1004), new IntegerValue(1002), new IntegerValue(998), new IntegerValue(1000)])),
                    ("temp_c", new VectorValue([new ScalarValue(21.5m, true), new ScalarValue(21.8m, true), new ScalarValue(22.1m, true), new NaNValue(), new ScalarValue(22.4m, true)])),
                ]),
            "calibration.tsv" => new ImportResult(
                "/showcase/calibration.tsv",
                [
                    ("channel", new VectorValue([new IntegerValue(1), new IntegerValue(2), new IntegerValue(3)])),
                    ("gain", new VectorValue([new ScalarValue(1.002m, true), new ScalarValue(0.998m, true), new ScalarValue(1.000m, true)])),
                    ("offset_mv", new VectorValue([new ScalarValue(-1.5m, true), new ScalarValue(0.8m, true), new ScalarValue(0.0m, true)])),
                ]),
            "lab_config.json" => new ImportResult(
                "/showcase/lab_config.json",
                [
                    ("shunt_ohm", new ScalarValue(5.0m, true)),
                    ("max_voltage_v", new ScalarValue(5.1m, true)),
                    ("ref_impedance", new ComplexValue(50m, 12m)),
                ]),
            "samples.json" => new ImportResult(
                "/showcase/samples.json",
                [
                    ("samples", new VectorValue([new ScalarValue(10.2m, true), new ScalarValue(10.5m, true), new ScalarValue(9.8m, true), new ScalarValue(10.1m, true), new ScalarValue(10.4m, true)])),
                ]),
            _ => throw new InvalidOperationException($"Unexpected showcase load: {path}"),
        };

        foreach (var scriptPath in scripts)
        {
            var source = File.ReadAllText(scriptPath);
            var doc = DocumentBuilder.Build(source, importResolver: ShowcaseImportResolver);

            Assert.False(string.IsNullOrWhiteSpace(doc.Title), $"Expected promoted title in {Path.GetFileName(scriptPath)}");
            var cells = doc.Blocks.OfType<CellBlock>().ToList();
            Assert.NotEmpty(cells);

            var errors = cells.Where(c => c.Error is not null).ToList();
            Assert.True(
                errors.Count == 0,
                $"Errors in {Path.GetFileName(scriptPath)}: {string.Join("; ", errors.Select(e => $"L{e.StartLine + 1}: {e.Error!.Code}: {e.Error.Message}"))}");

            // Render both HTML and Markdown cleanly for every showcase script.
            var html = HtmlDocumentRenderer.Render(doc);
            Assert.StartsWith("<!DOCTYPE html>", html);
            Assert.Contains("<math", html);

            var md = MarkdownDocumentRenderer.Render(doc);
            Assert.Contains("# ", md);
            Assert.Contains("$$", md);
        }
    }

    // -------------------------------------------------------------------------
    // HtmlDocumentRenderer
    // -------------------------------------------------------------------------

    [Fact]
    public void HtmlDocumentRenderer_ProducesStandaloneInteractivePrintableNotebook()
    {
        var src = """
            #!calc lang=1.0
            # @title Lab Report <script>alert(1)</script>
            # @note Check **safety** limits.
            # @hide
            let secret = 99
            # @collapse
            let m = [1, 2; 3, 4]
            let long_v = linspace 0 1 50
            let trace = rk4Trace (t y -> -y) 0 1 1 10
            plot (x -> x^2) 0 3
            "<script>xss()</script>"
            1 / 0
            """;

        var doc = DocumentBuilder.Build(src);
        var html = HtmlDocumentRenderer.Render(doc);

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("@media print", html);
        Assert.Contains("<math xmlns=\"http://www.w3.org/1998/Math/MathML\"", html);
        Assert.Contains("<mtable>", html);          // small matrix rendered as bracketed MathML
        Assert.Contains("<svg", html);               // sparkline and plot SVGs
        Assert.Contains("Download SVG", html);       // plot download button
        Assert.Contains("Copy LaTeX", html);         // per-cell copy button
        Assert.Contains("Show Helpers", html);       // toolbar toggle
        Assert.Contains("data-line=", html);         // VS Code click-to-jump line mapping
        Assert.Contains("division-by-zero", html);   // error callout block
        Assert.Contains("<table", html);             // columnar record table

        // Hidden cell must not appear in rendered HTML.
        Assert.DoesNotContain("let secret = 99", html);

        // User-supplied <script> tags must be HTML-escaped (no injection).
        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.DoesNotContain("<script>xss()</script>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);

        // Body fragment helper works for VS Code Webview reuse.
        var fragment = HtmlDocumentRenderer.RenderBodyFragment(doc);
        Assert.DoesNotContain("<!DOCTYPE html>", fragment);
        Assert.Contains("calc-notebook", fragment);
    }

    // -------------------------------------------------------------------------
    // MarkdownDocumentRenderer
    // -------------------------------------------------------------------------

    [Fact]
    public void MarkdownDocumentRenderer_RendersGfmLatexTablesCalloutsAndFiltersHidden()
    {
        var src = """
            #!calc lang=1.0
            # @title Physics Summary
            # @note Energy is conserved.
            # @warn Neglects air drag.
            # @hide
            let internal_const = 123
            # ## Matrices and ODEs
            let M = [1, 2; 3, 4]
            let v = linspace 0 10 30
            let sol = rk4Trace (t y -> -y) 0 1 1 4
            plot (x -> sin(x)) 0 3
            """;

        var doc = DocumentBuilder.Build(src);
        var md = MarkdownDocumentRenderer.Render(doc);

        Assert.Contains("# Physics Summary", md);
        Assert.Contains("> [!NOTE]", md);
        Assert.Contains("> [!WARNING]", md);
        Assert.Contains("## Matrices and ODEs", md);
        Assert.Contains("$$", md);
        Assert.Contains("| 1 | 2 |", md);           // GFM matrix table
        Assert.Contains("| t | y |", md);           // GFM columnar record table
        Assert.Contains("30", md);                  // long vector summary stats
        Assert.DoesNotContain("internal_const", md); // @hide filtered out
    }

    [Fact]
    public void DocumentBuilder_SettingsDirectivesExistingSessionAndTruncations_WorkCorrectly()
    {
        // --float64 propagation
        var floatDoc = DocumentBuilder.Build("0.1 + 0.2", settings: CalcSettings.Default with { UseFloat64 = true });
        var floatCell = Assert.Single(floatDoc.Blocks.OfType<CellBlock>());
        Assert.Equal("0.30000000000000004", floatCell.Output?.FormattedText);

        // Batch directives (:angle, :precision, :base) and ordered Markdown list
        var dirSrc = """
            # 1. Configure angle mode
            # 2. Evaluate trig and radix
            :angle deg
            sin 90
            :precision 4
            1 / 3
            :base 16
            255
            """;
        var dirDoc = DocumentBuilder.Build(dirSrc);
        var listBlock = Assert.Single(dirDoc.Blocks.OfType<ProseBlock>());
        Assert.Contains("<ol>", listBlock.Html);
        Assert.Contains("<li>Configure angle mode</li>", listBlock.Html);

        var dirCells = dirDoc.Blocks.OfType<CellBlock>().ToList();
        Assert.Equal("1", dirCells[0].Output?.FormattedText);
        Assert.Equal("0.3333", dirCells[1].Output?.FormattedText);
        Assert.Equal("0xff", dirCells[2].Output?.FormattedText);

        // Existing session reuse
        var session = new Session();
        session.Evaluate("let base_val = 21");
        var reusedDoc = DocumentBuilder.Build("base_val * 2", existingSession: session);
        Assert.Equal("42", Assert.Single(reusedDoc.Blocks.OfType<CellBlock>()).Output?.FormattedText);

        // Large matrix truncation (>20x20) & coupled ODE columnar record truncation (>50 rows)
        var truncSrc = """
            identity 25
            rk4Trace (t y -> [y[1], -y[0]]) 0 [1, 0] 2 60
            """;
        var truncDoc = DocumentBuilder.Build(truncSrc);
        var truncCells = truncDoc.Blocks.OfType<CellBlock>().ToList();

        var bigMat = truncCells[0].Output!.Matrix!;
        Assert.Equal(25, bigMat.Rows);
        Assert.Equal(25, bigMat.Cols);
        Assert.Equal(20, bigMat.Cells.Length);
        Assert.True(bigMat.Truncated);
        Assert.False(bigMat.IsSmallMathMatrix);

        var odeTable = truncCells[1].Output!.Record!.ColumnarTable!;
        Assert.Equal(61, odeTable.TotalRows);
        Assert.Equal(50, odeTable.Rows.Length);
        Assert.True(odeTable.Truncated);
        Assert.Equal(["t", "y_0", "y_1"], odeTable.Headers.ToArray());

        // Custom HtmlRenderOptions
        var customHtml = HtmlDocumentRenderer.Render(
            truncDoc,
            new HtmlRenderOptions(
                TitleOverride: "Custom Title",
                IncludeToolbar: false,
                DefaultShowCode: true,
                DefaultShowHelpers: false,
                DefaultTheme: "dark"));
        Assert.Contains("data-theme=\"dark\"", customHtml);
        Assert.Contains("mode-code hide-helpers", customHtml);
        Assert.Contains("Custom Title", customHtml);
        Assert.DoesNotContain("class=\"calc-toolbar\"", customHtml);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "sample", "showcase")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root containing sample/showcase.");
    }
}
