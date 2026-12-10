using System.Collections.Immutable;
using System.Text.Json;
using System.Xml.Linq;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Types;

namespace Calc.Core.Tests;

/// <summary>
/// Phase 10 tests: pure immutable <see cref="PlotValue"/>, Braille &amp; SVG renderers,
/// <c>plot</c>, <c>plotXY</c>, <c>hist</c>, <c>plotMulti</c>, <c>semilogx</c>,
/// <c>loglog</c>, <c>bode</c>, <c>saveSvg</c> callback hook, and <see cref="CsvOutputFormatter"/>.
/// </summary>
public sealed class Phase10PlottingTests
{
    private static CalcValue EvalValue(string source, bool useFloat64 = false)
    {
        var session = new Session();
        if (useFloat64)
        {
            session.ApplySettings(CalcSettings.Default with { UseFloat64 = true });
        }

        var jr = session.EvaluateJson(source);
        Assert.Null(jr.Error);
        Assert.NotEmpty(jr.SafeResults);
        return jr.SafeResults[^1].Value;
    }

    private static CalcError EvalError(string source, bool useFloat64 = false)
    {
        var session = new Session();
        if (useFloat64)
        {
            session.ApplySettings(CalcSettings.Default with { UseFloat64 = true });
        }

        var res = session.Evaluate(source);
        Assert.NotNull(res.Error);
        return res.Error!;
    }

    private static bool ContainsBraille(string text) =>
        text.Any(ch => ch >= '\u2800' && ch <= '\u28FF');

    // ── P10-001: plot, plotXY, hist ──────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plot_SinOnZeroToTau_ProducesBrailleAndValidSvg(bool useFloat64)
    {
        var value = EvalValue("plot (x -> sin x) 0 tau", useFloat64);
        var plot = Assert.IsType<PlotValue>(value);

        Assert.Single(plot.Panels);
        Assert.Equal(PlotScaleMode.Linear, plot.Panels[0].ScaleMode);
        Assert.Single(plot.Panels[0].Series);
        Assert.True(plot.Panels[0].Series[0].Xs.Length >= 100);

        var braille = plot.RenderBraille();
        Assert.True(ContainsBraille(braille), "Expected Unicode Braille characters in plot output.");
        Assert.Contains('\n', braille);

        var svg = plot.RenderSvg();
        var doc = XDocument.Parse(svg);
        Assert.Equal("svg", doc.Root?.Name.LocalName);
        Assert.Contains("<polyline", svg);
    }

    [Fact]
    public void Plot_UnitBearingBoundsAndOutput_PreservesBothAxisUnits()
    {
        var value = EvalValue("plot (t -> 0.5 * 9.8 m/s^2 * t^2) (0 s) (2000 ms)");
        var plot = Assert.IsType<PlotValue>(value);

        var panel = Assert.Single(plot.Panels);
        Assert.Equal("s", panel.XUnit);
        Assert.Equal("m", panel.YUnit);
        Assert.Equal(0.0, panel.Series[0].Xs[0], precision: 6);
        Assert.Equal(2.0, panel.Series[0].Xs[^1], precision: 6);
        Assert.Equal(19.6, panel.Series[0].Ys[^1], precision: 3);

        var braille = plot.RenderBraille();
        Assert.Contains("s", braille);
        Assert.Contains("m", braille);

        var svg = plot.RenderSvg();
        Assert.Contains("[s]", svg);
        Assert.Contains("[m]", svg);
        XDocument.Parse(svg);
    }

    [Fact]
    public void Plot_SkipsIsolatedSingularity_StillPlotsValidSamples()
    {
        var value = EvalValue("plot (x -> 1 / x) -1 1");
        var plot = Assert.IsType<PlotValue>(value);
        Assert.True(ContainsBraille(plot.RenderBraille()));
        XDocument.Parse(plot.RenderSvg());
    }

    [Fact]
    public void Plot_InvalidBoundsOrUnits_RaisesModeledError()
    {
        Assert.Equal(ErrorKind.Domain, EvalError("plot (x -> x) 5 1").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("plot (x -> x) 2 2").Kind);
        Assert.Equal(ErrorKind.UnitMismatch, EvalError("plot (x -> x) (0 m) (5 s)").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("plot 42 0 1").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("plot (x -> \"hi\") 0 1").Kind);
        Assert.Equal(ErrorKind.Arity, EvalError("plot (x -> x) 0").Kind);
    }

    [Fact]
    public void PlotXY_SampledVectorsWithUnits_PreservesUnitsAndRenders()
    {
        var value = EvalValue("plotXY ([0, 1, 2, 3] s) ([0, 4.9, 19.6, 44.1] m)");
        var plot = Assert.IsType<PlotValue>(value);

        var panel = Assert.Single(plot.Panels);
        Assert.Equal("s", panel.XUnit);
        Assert.Equal("m", panel.YUnit);
        Assert.Equal(4, panel.Series[0].Xs.Length);
        Assert.True(ContainsBraille(plot.RenderBraille()));
        XDocument.Parse(plot.RenderSvg());
    }

    [Fact]
    public void PlotXY_SadPaths_RaisesModeledError()
    {
        Assert.Equal(ErrorKind.DimensionMismatch, EvalError("plotXY [0, 1] [0, 1, 2]").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("plotXY [1] [2]").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("plotXY 1 [1, 2]").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("plotXY [1, 2] [\"a\", \"b\"]").Kind);
    }

    [Fact]
    public void Hist_ValidVectorAndBins_BuildsHistogramWithUnits()
    {
        var value = EvalValue("hist ([1, 2, 2, 3, 3, 3, 4, 5] mm) 4");
        var plot = Assert.IsType<PlotValue>(value);

        var panel = Assert.Single(plot.Panels);
        Assert.True(panel.IsHistogram);
        Assert.Equal(PlotScaleMode.Histogram, panel.ScaleMode);
        Assert.Equal("mm", panel.XUnit);
        Assert.NotNull(panel.Bins);
        Assert.Equal(4, panel.Bins!.Value.Length);
        Assert.Equal(8, panel.Bins.Value.Sum(b => b.Count));

        Assert.True(ContainsBraille(plot.RenderBraille()));
        var svg = plot.RenderSvg();
        Assert.Contains("<rect", svg);
        XDocument.Parse(svg);
    }

    [Fact]
    public void Hist_ConstantVector_HandlesZeroSpanCleanly()
    {
        var value = EvalValue("hist [5, 5, 5, 5] 5");
        var plot = Assert.IsType<PlotValue>(value);

        var panel = Assert.Single(plot.Panels);
        Assert.Equal(4, panel.Bins!.Value.Sum(b => b.Count));
        Assert.True(ContainsBraille(plot.RenderBraille()));
        XDocument.Parse(plot.RenderSvg());
    }

    [Fact]
    public void Hist_SadPaths_RaisesModeledError()
    {
        Assert.Equal(ErrorKind.EmptyCollection, EvalError("hist [] 5").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("hist [1, 2, 3] 0").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("hist [1, 2, 3] 201").Kind);
        Assert.Equal(ErrorKind.UnitMismatch, EvalError("hist [1, 2, 3] (5 m)").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("hist [1, 2, 3] 2.5").Kind);
    }

    // ── P10-002: plotMulti, semilogx, loglog, bode ───────────────────────────

    [Fact]
    public void PlotMulti_VectorOfVectors_OverlaysSeriesWithLegend()
    {
        var value = EvalValue("plotMulti ([0, 1, 2, 3] s) [[0, 1, 4, 9] m, [0, 200, 400, 600] cm]");
        var plot = Assert.IsType<PlotValue>(value);

        var panel = Assert.Single(plot.Panels);
        Assert.Equal("s", panel.XUnit);
        Assert.Equal("m", panel.YUnit);
        Assert.Equal(2, panel.Series.Length);
        Assert.Equal("S1", panel.Series[0].Label);
        Assert.Equal("S2", panel.Series[1].Label);
        // 600 cm reconciled to 6 m
        Assert.Equal(6.0, panel.Series[1].Ys[3], precision: 6);

        var braille = plot.RenderBraille();
        Assert.Contains("S1", braille);
        Assert.Contains("S2", braille);

        var svg = plot.RenderSvg();
        Assert.Contains("S1", svg);
        Assert.Contains("S2", svg);
        XDocument.Parse(svg);
    }

    [Fact]
    public void PlotMulti_RecordOfVectors_UsesNamedLegends()
    {
        var value = EvalValue("plotMulti ([0, 1, 2] s) { exact: [0, 1, 4] m, approx: [0, 1.1, 3.9] m }");
        var plot = Assert.IsType<PlotValue>(value);

        var panel = Assert.Single(plot.Panels);
        Assert.Equal(2, panel.Series.Length);
        Assert.Equal("exact", panel.Series[0].Label);
        Assert.Equal("approx", panel.Series[1].Label);

        var braille = plot.RenderBraille();
        Assert.Contains("exact", braille);
        Assert.Contains("approx", braille);

        var svg = plot.RenderSvg();
        Assert.Contains("exact", svg);
        Assert.Contains("approx", svg);
        XDocument.Parse(svg);
    }

    [Fact]
    public void PlotMulti_SadPaths_RaisesModeledError()
    {
        Assert.Equal(ErrorKind.UnitMismatch, EvalError("plotMulti [0, 1] [[1, 2] m, [3, 4] s]").Kind);
        Assert.Equal(ErrorKind.DimensionMismatch, EvalError("plotMulti [0, 1] [[1, 2, 3]]").Kind);
        Assert.Equal(ErrorKind.EmptyCollection, EvalError("plotMulti [0, 1] []").Kind);
        Assert.Equal(ErrorKind.EmptyCollection, EvalError("plotMulti [0, 1] {}").Kind);
    }

    [Fact]
    public void SemilogX_LogSpacedDomain_RendersDecadeLabels()
    {
        var value = EvalValue("semilogx (f -> 1 / sqrt (1 + (f / 100 Hz)^2)) (1 Hz) (10 kHz)");
        var plot = Assert.IsType<PlotValue>(value);

        var panel = Assert.Single(plot.Panels);
        Assert.Equal(PlotScaleMode.SemilogX, panel.ScaleMode);
        Assert.Equal("Hz", panel.XUnit);
        Assert.Equal(1.0, panel.Series[0].Xs[0], precision: 6);
        Assert.Equal(10000.0, panel.Series[0].Xs[^1], precision: 3);

        var braille = plot.RenderBraille();
        Assert.Contains("10^", braille);
        XDocument.Parse(plot.RenderSvg());
    }

    [Fact]
    public void SemilogX_NonPositiveLowerBound_RaisesDomainError()
    {
        Assert.Equal(ErrorKind.Domain, EvalError("semilogx (x -> x) 0 10").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("semilogx (x -> x) -1 10").Kind);
    }

    [Fact]
    public void LogLog_PowerLaw_PreservesLogLogModeAndRejectsNonPositiveY()
    {
        var value = EvalValue("loglog (x -> x^2) 1 100");
        var plot = Assert.IsType<PlotValue>(value);

        var panel = Assert.Single(plot.Panels);
        Assert.Equal(PlotScaleMode.LogLog, panel.ScaleMode);
        Assert.Contains("10^", plot.RenderBraille());
        XDocument.Parse(plot.RenderSvg());

        Assert.Equal(ErrorKind.Domain, EvalError("loglog (x -> -x) 1 10").Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bode_FirstOrderLowPassFilter_ProducesMagnitudeDbAndPhaseDegPanels(bool useFloat64)
    {
        // H(f) = 1 / (1 + i * f / 1000 Hz)
        var source = "let H f = 1 / (1 + 1i * (f / (1000 Hz))); bode H (10 Hz) (100 kHz)";
        var value = EvalValue(source, useFloat64);
        var plot = Assert.IsType<PlotValue>(value);

        Assert.Equal(2, plot.Panels.Length);
        var magPanel = plot.Panels[0];
        var phasePanel = plot.Panels[1];

        Assert.Equal(PlotScaleMode.Bode, magPanel.ScaleMode);
        Assert.Equal(PlotScaleMode.Bode, phasePanel.ScaleMode);
        Assert.Equal("Hz", magPanel.XUnit);
        Assert.Equal("dB", magPanel.YUnit);
        Assert.Equal("Hz", phasePanel.XUnit);
        Assert.Equal("deg", phasePanel.YUnit);

        // At f = 10 Hz (2 decades below fc=1kHz): |H| ≈ 0 dB, phase ≈ 0 deg
        Assert.InRange(magPanel.Series[0].Ys[0], -0.1, 0.1);
        Assert.InRange(phasePanel.Series[0].Ys[0], -2.0, 0.1);

        // At f = 100 kHz (2 decades above fc=1kHz): |H| ≈ -40 dB, phase ≈ -90 deg
        Assert.InRange(magPanel.Series[0].Ys[^1], -40.5, -39.5);
        Assert.InRange(phasePanel.Series[0].Ys[^1], -90.5, -88.5);

        var braille = plot.RenderBraille();
        Assert.Contains("dB", braille);
        Assert.Contains("deg", braille);

        var svg = plot.RenderSvg();
        Assert.Contains("dB", svg);
        Assert.Contains("deg", svg);
        XDocument.Parse(svg);
    }

    [Fact]
    public void Bode_InvalidBounds_RaisesModeledError()
    {
        Assert.Equal(ErrorKind.Domain, EvalError("bode (f -> 1 / (1 + 1i * f)) 0 100").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("bode (f -> 1 / (1 + 1i * f)) 100 10").Kind);
    }

    // ── PlotValue integration across Core (TypeName, Session, Json, Guards) ──

    [Fact]
    public void PlotValue_TypeNameVarsShowExprJsonAndGuards_WorkCleanly()
    {
        var session = new Session();

        var typeRes = session.TypeOf("plotXY [0, 1] [0, 1]");
        Assert.Null(typeRes.Error);
        Assert.Equal("plot", typeRes.Name);

        var evalRes = session.Evaluate("let p = plotXY ([0, 1] s) ([0, 2] m)", showExpr: true);
        Assert.Null(evalRes.Error);
        Assert.StartsWith("p =\n", evalRes.Output);
        Assert.NotNull(session.LastPlot);

        // :vars summary stays single-line
        var binding = Assert.Single(session.Bindings);
        Assert.Equal("p", binding.Name);
        Assert.DoesNotContain('\n', binding.Summary);
        Assert.StartsWith("<plot:", binding.Summary);

        // JSON formatting produces valid JSON with kind/braille/svg
        var jr = session.EvaluateJson("p");
        var jsonText = JsonOutputFormatter.Format(jr);
        using var jsonDoc = JsonDocument.Parse(jsonText);
        var valObj = jsonDoc.RootElement.GetProperty("results")[0].GetProperty("value");
        Assert.Equal("plot", valObj.GetProperty("kind").GetString());
        Assert.True(valObj.GetProperty("seriesCount").GetInt32() == 1);
        Assert.True(ContainsBraille(valObj.GetProperty("braille").GetString()!));
        Assert.Contains("<svg", valObj.GetProperty("svg").GetString()!);

        // Arithmetic / unit / comparison guards on PlotValue
        Assert.Equal(ErrorKind.Type, session.Evaluate("p + 1").Error?.Kind);
        Assert.Equal(ErrorKind.Type, session.Evaluate("-p").Error?.Kind);
        Assert.Equal(ErrorKind.Type, session.Evaluate("p => m").Error?.Kind);
        Assert.Equal(ErrorKind.Type, session.Evaluate("p < p").Error?.Kind);
    }

    // ── P10-003 Core seams: saveSvg callback & CsvOutputFormatter ────────────

    [Fact]
    public void SaveSvg_WithWriterHook_WritesValidSvgAndReturnsPath()
    {
        string? writtenPath = null;
        string? writtenSvg = null;

        var session = new Session();
        session.SetSvgWriter((path, svg) =>
        {
            writtenPath = path;
            writtenSvg = svg;
        });

        var res = session.Evaluate("saveSvg \"out.svg\" (plotXY [0, 1, 2] [0, 1, 4])");
        Assert.Null(res.Error);
        Assert.Equal("out.svg", res.Output);
        Assert.Equal("out.svg", writtenPath);
        Assert.NotNull(writtenSvg);
        XDocument.Parse(writtenSvg!);
    }

    [Fact]
    public void SaveSvg_WithoutWriterHook_RaisesRuntimeError()
    {
        var err = EvalError("saveSvg \"out.svg\" (plotXY [0, 1] [0, 1])");
        Assert.Equal(ErrorKind.Runtime, err.Kind);
    }

    [Fact]
    public void CsvOutputFormatter_FormatsMatrixVectorRecordAndScalars()
    {
        var session = new Session();

        // Single matrix -> rows x cols numeric CSV
        var matCsv = CsvOutputFormatter.Format(session.EvaluateJson("[1, 2; 3, 4]"));
        Assert.Equal("1,2\n3,4", matCsv);

        // Single vector with unit -> header + 1 column
        var vecCsv = CsvOutputFormatter.Format(session.EvaluateJson("[10, 20, 30] m"));
        Assert.Equal("value (m)\n10\n20\n30", vecCsv);

        // Single record of equal-length vectors (like ODE trace)
        var recCsv = CsvOutputFormatter.Format(
            session.EvaluateJson("{ t: [0, 1, 2] s, y: [1, 2, 4] m }"));
        Assert.Equal("t (s),y (m)\n0,1\n1,2\n2,4", recCsv);

        // Single record with vector-of-vectors column (coupled ODE)
        var coupledCsv = CsvOutputFormatter.Format(
            session.EvaluateJson("{ t: [0, 1], y: [[1, 0], [0, 1]] }"));
        Assert.Equal("t,y_0,y_1\n0,1,0\n1,0,1", coupledCsv);

        // Multiple scalar results -> expr,value,unit
        var multiCsv = CsvOutputFormatter.Format(
            session.EvaluateJson("2 + 2; 10 m"));
        Assert.Equal("expr,value,unit\n2 + 2,4,\n10 m,10,m", multiCsv);
    }
}
