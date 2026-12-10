using System.Collections.Immutable;
using Calc.Core.Plotting;

namespace Calc.Core.Types;

/// <summary>
/// Axis scaling and chart layout mode for a <see cref="PlotPanel"/>.
/// </summary>
public enum PlotScaleMode
{
    /// <summary>Linear X and Y axes.</summary>
    Linear,

    /// <summary>Logarithmic base-10 X axis and linear Y axis.</summary>
    SemilogX,

    /// <summary>Logarithmic base-10 X and Y axes.</summary>
    LogLog,

    /// <summary>Binned histogram with linear value bins on X and counts on Y.</summary>
    Histogram,

    /// <summary>Bode diagram panel (logarithmic frequency X axis with magnitude dB or phase deg Y axis).</summary>
    Bode,
}

/// <summary>
/// A single immutable 2D data series within a <see cref="PlotPanel"/>.
/// </summary>
/// <param name="Label">Human-readable series label displayed in legends.</param>
/// <param name="Xs">Sampled X coordinates (same length as <paramref name="Ys"/>).</param>
/// <param name="Ys">Sampled Y coordinates (may contain <see cref="double.NaN"/> for gaps).</param>
/// <param name="ColorHint">Optional hex/CSS color hint for SVG rendering.</param>
public sealed record PlotSeries(
    string Label,
    ImmutableArray<double> Xs,
    ImmutableArray<double> Ys,
    string? ColorHint = null)
{
    /// <inheritdoc />
    public bool Equals(PlotSeries? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null
            || !string.Equals(Label, other.Label, StringComparison.Ordinal)
            || !string.Equals(ColorHint, other.ColorHint, StringComparison.Ordinal)
            || Xs.Length != other.Xs.Length
            || Ys.Length != other.Ys.Length)
        {
            return false;
        }

        for (var i = 0; i < Xs.Length; i++)
        {
            if (BitConverter.DoubleToInt64Bits(Xs[i]) != BitConverter.DoubleToInt64Bits(other.Xs[i]))
            {
                return false;
            }
        }

        for (var i = 0; i < Ys.Length; i++)
        {
            if (BitConverter.DoubleToInt64Bits(Ys[i]) != BitConverter.DoubleToInt64Bits(other.Ys[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Label, StringComparer.Ordinal);
        hc.Add(ColorHint, StringComparer.Ordinal);
        hc.Add(Xs.Length);
        hc.Add(Ys.Length);
        return hc.ToHashCode();
    }
}

/// <summary>
/// A single subplot panel inside a <see cref="PlotValue"/>, carrying its axis metadata,
/// scaling mode, and either line series or histogram bins.
/// </summary>
/// <param name="Title">Optional panel heading (e.g. <c>"Magnitude"</c> or <c>"Phase"</c>).</param>
/// <param name="XUnit">Optional X-axis unit display name (e.g. <c>"s"</c>, <c>"Hz"</c>).</param>
/// <param name="YUnit">Optional Y-axis unit display name (e.g. <c>"m"</c>, <c>"dB"</c>, <c>"deg"</c>).</param>
/// <param name="ScaleMode">Coordinate scaling mode for the panel.</param>
/// <param name="Series">Data series plotted on this panel (empty for pure histogram panels).</param>
/// <param name="IsHistogram">Whether this panel renders histogram bars from <paramref name="Bins"/>.</param>
/// <param name="Bins">Histogram bin intervals and counts when <paramref name="IsHistogram"/> is <see langword="true"/>.</param>
public sealed record PlotPanel(
    string? Title,
    string? XUnit,
    string? YUnit,
    PlotScaleMode ScaleMode,
    ImmutableArray<PlotSeries> Series,
    bool IsHistogram = false,
    ImmutableArray<(double Left, double Right, int Count)>? Bins = null)
{
    /// <inheritdoc />
    public bool Equals(PlotPanel? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null
            || !string.Equals(Title, other.Title, StringComparison.Ordinal)
            || !string.Equals(XUnit, other.XUnit, StringComparison.Ordinal)
            || !string.Equals(YUnit, other.YUnit, StringComparison.Ordinal)
            || ScaleMode != other.ScaleMode
            || IsHistogram != other.IsHistogram
            || Series.Length != other.Series.Length)
        {
            return false;
        }

        for (var i = 0; i < Series.Length; i++)
        {
            if (!Series[i].Equals(other.Series[i]))
            {
                return false;
            }
        }

        if (Bins.HasValue != other.Bins.HasValue)
        {
            return false;
        }

        if (Bins.HasValue)
        {
            var a = Bins.Value;
            var b = other.Bins!.Value;
            if (a.Length != b.Length)
            {
                return false;
            }

            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Title, StringComparer.Ordinal);
        hc.Add(XUnit, StringComparer.Ordinal);
        hc.Add(YUnit, StringComparer.Ordinal);
        hc.Add(ScaleMode);
        hc.Add(IsHistogram);
        hc.Add(Series.Length);
        if (Bins.HasValue)
        {
            hc.Add(Bins.Value.Length);
        }

        return hc.ToHashCode();
    }
}

/// <summary>
/// Pure, immutable plot runtime value in <c>Calc.Core</c> (zero I/O). Retains full
/// sampled geometry across one or more <see cref="PlotPanel"/>s so the same value can
/// render to Unicode Braille in terminals, standalone responsive SVG for export/VS Code
/// preview, and structured JSON envelopes.
/// </summary>
/// <param name="Panels">Ordered subplot panels (1 for standard plots, 2 for Bode plots).</param>
/// <param name="Title">Optional overall plot title.</param>
public sealed record PlotValue(
    ImmutableArray<PlotPanel> Panels,
    string? Title = null) : CalcValue
{
    /// <summary>Total number of series (or histogram panels) across all panels.</summary>
    public int SeriesCount
    {
        get
        {
            var count = 0;
            foreach (var panel in Panels)
            {
                count += panel.IsHistogram ? 1 : panel.Series.Length;
            }

            return count;
        }
    }

    /// <summary>
    /// Concise one-line description suitable for REPL <c>:vars</c>, LSP inlay hints, and CSV summaries.
    /// </summary>
    public string Summary
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title))
            {
                return Title;
            }

            if (Panels.IsDefaultOrEmpty)
            {
                return "empty";
            }

            if (Panels.Length == 2 && Panels[0].ScaleMode == PlotScaleMode.Bode)
            {
                var unitSuffix = Panels[0].XUnit is { } u ? $" [{u}]" : string.Empty;
                return $"Bode (Magnitude + Phase{unitSuffix})";
            }

            var p = Panels[0];
            if (p.IsHistogram)
            {
                var binCount = p.Bins?.Length ?? 0;
                var unitSuffix = p.XUnit is { } u ? $", {u}" : string.Empty;
                return $"histogram ({binCount} bins{unitSuffix})";
            }

            var seriesCount = p.Series.Length;
            var pts = seriesCount > 0 ? p.Series[0].Xs.Length : 0;
            var modeTag = p.ScaleMode switch
            {
                PlotScaleMode.SemilogX => "semilogx, ",
                PlotScaleMode.LogLog => "loglog, ",
                _ => string.Empty,
            };
            var units = (p.XUnit, p.YUnit) switch
            {
                ({ } xu, { } yu) => $", {yu} vs {xu}",
                (null, { } yu) => $", {yu}",
                ({ } xu, null) => $", vs {xu}",
                _ => string.Empty,
            };
            return $"{modeTag}{seriesCount} series, {pts} pts{units}";
        }
    }

    /// <summary>
    /// Renders this plot as a crisp multi-line Unicode Braille string (<c>U+2800</c>–<c>U+28FF</c>).
    /// </summary>
    /// <param name="widthChars">Plot canvas width in terminal columns (default 60 = 120 subpixels).</param>
    /// <param name="heightChars">Plot canvas height per panel in terminal rows (default 10 = 40 subpixels).</param>
    /// <returns>A multi-line UTF-8 string using Unicode Braille characters.</returns>
    public string RenderBraille(int widthChars = 60, int heightChars = 10) =>
        BraillePlotRenderer.Render(this, widthChars, heightChars);

    /// <summary>
    /// Renders this plot as a standalone responsive SVG document.
    /// </summary>
    /// <param name="widthPx">SVG viewBox width in pixels (default 720).</param>
    /// <param name="heightPx">SVG viewBox height in pixels (default 420).</param>
    /// <returns>A valid standalone <c>&lt;svg&gt;</c> XML string.</returns>
    public string RenderSvg(int widthPx = 720, int heightPx = 420) =>
        SvgPlotRenderer.Render(this, widthPx, heightPx);

    /// <inheritdoc />
    public bool Equals(PlotValue? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null
            || !string.Equals(Title, other.Title, StringComparison.Ordinal)
            || Panels.Length != other.Panels.Length)
        {
            return false;
        }

        for (var i = 0; i < Panels.Length; i++)
        {
            if (!Panels[i].Equals(other.Panels[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Title, StringComparer.Ordinal);
        hc.Add(Panels.Length);
        foreach (var panel in Panels)
        {
            hc.Add(panel);
        }

        return hc.ToHashCode();
    }
}
