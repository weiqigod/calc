using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.IO;
using Calc.TestSupport;

namespace Calc.IO.Tests;

/// <summary>
/// Unit tests for <see cref="PlotExporter"/> and <see cref="IFileSystem.WriteAllText"/>.
/// </summary>
public sealed class PlotExporterTests
{
    [Fact]
    public void SaveSvg_RelativePathWithBaseDir_WritesSvgToResolvedLocation()
    {
        var fs = new InMemoryFiles();
        var exporter = new PlotExporter(fs);

        var written = exporter.SaveSvg("charts/wave.svg", "<svg></svg>", baseDirectory: "/work/project");

        Assert.Equal(fs.GetFullPath(Path.Combine("/work/project", "charts/wave.svg")), written);
        Assert.True(fs.Exists(written));
        Assert.Equal("<svg></svg>", fs.ReadAllText(written));
    }

    [Fact]
    public void SaveSvg_EmptyPath_ThrowsIoCalcError()
    {
        var fs = new InMemoryFiles();
        var exporter = new PlotExporter(fs);

        var err = Assert.Throws<CalcError>(() => exporter.SaveSvg("   ", "<svg></svg>"));
        Assert.Equal(ErrorKind.Io, err.Kind);
    }

    [Fact]
    public void SaveSvg_WiredIntoSession_WritesValidSvgFromCalcExpression()
    {
        var fs = new InMemoryFiles();
        var exporter = new PlotExporter(fs);
        var session = new Session();
        session.SetSvgWriter((path, svg) => exporter.SaveSvg(path, svg, baseDirectory: "/out"));

        var res = session.Evaluate("saveSvg \"sine.svg\" (plot (x -> sin x) 0 tau)");
        Assert.Null(res.Error);
        Assert.Equal("sine.svg", res.Output);

        var full = fs.GetFullPath(Path.Combine("/out", "sine.svg"));
        Assert.True(fs.Exists(full));
        Assert.Contains("<svg", fs.ReadAllText(full));
    }
}
