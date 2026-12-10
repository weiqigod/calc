using System.Globalization;
using System.Text;
using Calc.Core.Types;

namespace Calc.Core.Plotting;

/// <summary>
/// Pure standalone SVG plot renderer (zero I/O). Produces responsive, accessible,
/// XML-valid <c>&lt;svg&gt;</c> markup with axes, gridlines, ticks, unit labels,
/// histogram bars, multi-series color palette, and legends.
/// </summary>
internal static class SvgPlotRenderer
{
    private static readonly string[] Palette =
    [
        "#2563eb", // blue
        "#dc2626", // red
        "#059669", // emerald
        "#d97706", // amber
        "#7c3aed", // violet
        "#0891b2", // cyan
        "#db2777", // pink
        "#4b5563", // slate
    ];

    /// <summary>Renders <paramref name="plot"/> to a standalone SVG string.</summary>
    public static string Render(PlotValue plot, int widthPx = 720, int heightPx = 420)
    {
        widthPx = Math.Clamp(widthPx, 240, 4096);
        heightPx = Math.Clamp(heightPx, 160, 4096);

        var panelCount = Math.Max(1, plot.Panels.Length);
        var topTitleOffset = !string.IsNullOrWhiteSpace(plot.Title) ? 28.0 : 0.0;
        var panelGap = panelCount > 1 ? 14.0 : 0.0;
        var availableHeight = heightPx - topTitleOffset - panelGap * (panelCount - 1);
        var panelHeight = availableHeight / panelCount;

        var sb = new StringBuilder(2048);
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 ")
          .Append(Fmt(widthPx)).Append(' ').Append(Fmt(heightPx))
          .Append("\" width=\"").Append(Fmt(widthPx))
          .Append("\" height=\"").Append(Fmt(heightPx))
          .Append("\" role=\"img\" aria-label=\"").Append(EscapeXml(plot.Summary)).Append("\">\n");

        sb.Append("  <style>\n");
        sb.Append("    .calc-bg { fill: #ffffff; }\n");
        sb.Append("    .calc-frame { fill: #fafbfc; stroke: #cbd5e1; stroke-width: 1; }\n");
        sb.Append("    .calc-grid { stroke: #e2e8f0; stroke-width: 1; stroke-dasharray: 3,3; }\n");
        sb.Append("    .calc-zero { stroke: #94a3b8; stroke-width: 1.2; }\n");
        sb.Append("    .calc-tick { fill: #475569; font-family: ui-monospace, SFMono-Regular, Menlo, monospace; font-size: 11px; }\n");
        sb.Append("    .calc-label { fill: #1e293b; font-family: -apple-system, BlinkMacSystemFont, Segoe UI, sans-serif; font-size: 12px; font-weight: 600; }\n");
        sb.Append("    .calc-title { fill: #0f172a; font-family: -apple-system, BlinkMacSystemFont, Segoe UI, sans-serif; font-size: 14px; font-weight: 700; }\n");
        sb.Append("    .calc-legend { fill: #334155; font-family: -apple-system, BlinkMacSystemFont, Segoe UI, sans-serif; font-size: 11px; }\n");
        sb.Append("  </style>\n");

        sb.Append("  <rect class=\"calc-bg\" x=\"0\" y=\"0\" width=\"")
          .Append(Fmt(widthPx)).Append("\" height=\"").Append(Fmt(heightPx)).Append("\" rx=\"6\" />\n");

        if (!string.IsNullOrWhiteSpace(plot.Title))
        {
            sb.Append("  <text class=\"calc-title\" x=\"").Append(Fmt(widthPx / 2.0))
              .Append("\" y=\"21\" text-anchor=\"middle\">")
              .Append(EscapeXml(plot.Title)).Append("</text>\n");
        }

        for (var i = 0; i < plot.Panels.Length; i++)
        {
            var topY = topTitleOffset + i * (panelHeight + panelGap);
            RenderPanel(sb, plot.Panels[i], widthPx, topY, panelHeight);
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static void RenderPanel(
        StringBuilder sb,
        PlotPanel panel,
        double widthPx,
        double topY,
        double panelHeight)
    {
        var padLeft = 72.0;
        var padRight = 24.0;
        var padTop = !string.IsNullOrWhiteSpace(panel.Title) ? 26.0 : 16.0;
        var padBottom = 40.0;

        var plotX = padLeft;
        var plotY = topY + padTop;
        var plotW = Math.Max(60.0, widthPx - padLeft - padRight);
        var plotH = Math.Max(40.0, panelHeight - padTop - padBottom);

        var logX = panel.ScaleMode is PlotScaleMode.SemilogX or PlotScaleMode.LogLog or PlotScaleMode.Bode;
        var logY = panel.ScaleMode is PlotScaleMode.LogLog;

        var (xMin, xMax, yMin, yMax) = BraillePlotRenderer.ComputeBounds(panel, logX, logY);

        if (!string.IsNullOrWhiteSpace(panel.Title))
        {
            sb.Append("  <text class=\"calc-label\" x=\"").Append(Fmt(plotX))
              .Append("\" y=\"").Append(Fmt(topY + 17))
              .Append("\">").Append(EscapeXml(panel.Title)).Append("</text>\n");
        }

        // Plot frame
        sb.Append("  <rect class=\"calc-frame\" x=\"").Append(Fmt(plotX))
          .Append("\" y=\"").Append(Fmt(plotY))
          .Append("\" width=\"").Append(Fmt(plotW))
          .Append("\" height=\"").Append(Fmt(plotH)).Append("\" />\n");

        // Horizontal gridlines + Y ticks (5 ticks)
        const int yTicks = 4;
        for (var i = 0; i <= yTicks; i++)
        {
            var frac = (double)i / yTicks;
            var val = yMin + frac * (yMax - yMin);
            var sy = plotY + (1.0 - frac) * plotH;

            if (i > 0 && i < yTicks)
            {
                sb.Append("  <line class=\"calc-grid\" x1=\"").Append(Fmt(plotX))
                  .Append("\" y1=\"").Append(Fmt(sy))
                  .Append("\" x2=\"").Append(Fmt(plotX + plotW))
                  .Append("\" y2=\"").Append(Fmt(sy)).Append("\" />\n");
            }

            var tickText = BraillePlotRenderer.FormatAxisTick(val, logY);
            sb.Append("  <text class=\"calc-tick\" x=\"").Append(Fmt(plotX - 8))
              .Append("\" y=\"").Append(Fmt(sy + 4))
              .Append("\" text-anchor=\"end\">").Append(EscapeXml(tickText)).Append("</text>\n");
        }

        // Vertical gridlines + X ticks (5 ticks)
        const int xTicks = 4;
        for (var i = 0; i <= xTicks; i++)
        {
            var frac = (double)i / xTicks;
            var val = xMin + frac * (xMax - xMin);
            var sx = plotX + frac * plotW;

            if (i > 0 && i < xTicks)
            {
                sb.Append("  <line class=\"calc-grid\" x1=\"").Append(Fmt(sx))
                  .Append("\" y1=\"").Append(Fmt(plotY))
                  .Append("\" x2=\"").Append(Fmt(sx))
                  .Append("\" y2=\"").Append(Fmt(plotY + plotH)).Append("\" />\n");
            }

            var tickText = BraillePlotRenderer.FormatAxisTick(val, logX);
            sb.Append("  <text class=\"calc-tick\" x=\"").Append(Fmt(sx))
              .Append("\" y=\"").Append(Fmt(plotY + plotH + 16))
              .Append("\" text-anchor=\"middle\">").Append(EscapeXml(tickText)).Append("</text>\n");
        }

        // Zero reference axes
        if (!logY && yMin < 0 && yMax > 0)
        {
            var sy0 = MapY(0, yMin, yMax, plotY, plotH);
            sb.Append("  <line class=\"calc-zero\" x1=\"").Append(Fmt(plotX))
              .Append("\" y1=\"").Append(Fmt(sy0))
              .Append("\" x2=\"").Append(Fmt(plotX + plotW))
              .Append("\" y2=\"").Append(Fmt(sy0)).Append("\" />\n");
        }

        if (!logX && xMin < 0 && xMax > 0)
        {
            var sx0 = MapX(0, xMin, xMax, plotX, plotW);
            sb.Append("  <line class=\"calc-zero\" x1=\"").Append(Fmt(sx0))
              .Append("\" y1=\"").Append(Fmt(plotY))
              .Append("\" x2=\"").Append(Fmt(sx0))
              .Append("\" y2=\"").Append(Fmt(plotY + plotH)).Append("\" />\n");
        }

        // Axis unit annotations
        if (!string.IsNullOrWhiteSpace(panel.XUnit))
        {
            sb.Append("  <text class=\"calc-label\" x=\"").Append(Fmt(plotX + plotW / 2.0))
              .Append("\" y=\"").Append(Fmt(plotY + plotH + 33))
              .Append("\" text-anchor=\"middle\">[").Append(EscapeXml(panel.XUnit)).Append("]</text>\n");
        }

        if (!string.IsNullOrWhiteSpace(panel.YUnit))
        {
            var yLabelX = 16.0;
            var yLabelY = plotY + plotH / 2.0;
            sb.Append("  <text class=\"calc-label\" x=\"").Append(Fmt(yLabelX))
              .Append("\" y=\"").Append(Fmt(yLabelY))
              .Append("\" text-anchor=\"middle\" transform=\"rotate(-90 ")
              .Append(Fmt(yLabelX)).Append(' ').Append(Fmt(yLabelY))
              .Append(")\">[").Append(EscapeXml(panel.YUnit)).Append("]</text>\n");
        }

        // Data geometry: histogram bars or smooth polylines
        if (panel.IsHistogram && panel.Bins is { Length: > 0 } bins)
        {
            var barColor = Palette[0];
            foreach (var (left, right, count) in bins)
            {
                if (count <= 0)
                {
                    continue;
                }

                var bx0 = MapX(left, xMin, xMax, plotX, plotW);
                var bx1 = MapX(right, xMin, xMax, plotX, plotW);
                var barW = Math.Max(1.0, bx1 - bx0 - 1.5);
                var byTop = MapY(count, yMin, yMax, plotY, plotH);
                var barH = Math.Max(0.5, (plotY + plotH) - byTop);

                sb.Append("  <rect x=\"").Append(Fmt(bx0 + 0.75))
                  .Append("\" y=\"").Append(Fmt(byTop))
                  .Append("\" width=\"").Append(Fmt(barW))
                  .Append("\" height=\"").Append(Fmt(barH))
                  .Append("\" fill=\"").Append(barColor)
                  .Append("\" fill-opacity=\"0.78\" stroke=\"").Append(barColor)
                  .Append("\" stroke-width=\"1\" />\n");
            }
        }
        else
        {
            for (var sIdx = 0; sIdx < panel.Series.Length; sIdx++)
            {
                var series = panel.Series[sIdx];
                var color = series.ColorHint ?? Palette[sIdx % Palette.Length];
                EmitSeriesPolylines(sb, series, color, logX, logY, xMin, xMax, yMin, yMax, plotX, plotY, plotW, plotH);
            }

            if (panel.Series.Length > 1)
            {
                EmitLegend(sb, panel, plotX, plotY, plotW);
            }
        }
    }

    private static void EmitSeriesPolylines(
        StringBuilder sb,
        PlotSeries series,
        string color,
        bool logX,
        bool logY,
        double xMin,
        double xMax,
        double yMin,
        double yMax,
        double plotX,
        double plotY,
        double plotW,
        double plotH)
    {
        var points = new StringBuilder();
        var count = 0;
        var n = Math.Min(series.Xs.Length, series.Ys.Length);

        void Flush()
        {
            if (count >= 2)
            {
                sb.Append("  <polyline fill=\"none\" stroke=\"").Append(EscapeXml(color))
                  .Append("\" stroke-width=\"2\" stroke-linejoin=\"round\" stroke-linecap=\"round\" points=\"")
                  .Append(points).Append("\" />\n");
            }
            else if (count == 1)
            {
                var coords = points.ToString().Split(',');
                if (coords.Length == 2)
                {
                    sb.Append("  <circle cx=\"").Append(coords[0]).Append("\" cy=\"").Append(coords[1])
                      .Append("\" r=\"3\" fill=\"").Append(EscapeXml(color)).Append("\" />\n");
                }
            }

            points.Clear();
            count = 0;
        }

        for (var i = 0; i < n; i++)
        {
            if (!BraillePlotRenderer.TryTransformPoint(series.Xs[i], series.Ys[i], logX, logY, out var tx, out var ty))
            {
                Flush();
                continue;
            }

            var sx = MapX(tx, xMin, xMax, plotX, plotW);
            var sy = MapY(ty, yMin, yMax, plotY, plotH);
            if (count > 0)
            {
                points.Append(' ');
            }

            points.Append(Fmt(sx)).Append(',').Append(Fmt(sy));
            count++;
        }

        Flush();
    }

    private static void EmitLegend(StringBuilder sb, PlotPanel panel, double plotX, double plotY, double plotW)
    {
        var maxLabelLen = panel.Series.Max(s => s.Label.Length);
        var boxW = Math.Clamp(36 + maxLabelLen * 7.2, 80, Math.Max(80, plotW * 0.45));
        var rowH = 18.0;
        var boxH = 10.0 + panel.Series.Length * rowH;
        var boxX = plotX + plotW - boxW - 8;
        var boxY = plotY + 8;

        sb.Append("  <rect x=\"").Append(Fmt(boxX))
          .Append("\" y=\"").Append(Fmt(boxY))
          .Append("\" width=\"").Append(Fmt(boxW))
          .Append("\" height=\"").Append(Fmt(boxH))
          .Append("\" fill=\"#ffffff\" fill-opacity=\"0.9\" stroke=\"#cbd5e1\" rx=\"4\" />\n");

        for (var i = 0; i < panel.Series.Length; i++)
        {
            var s = panel.Series[i];
            var color = s.ColorHint ?? Palette[i % Palette.Length];
            var ry = boxY + 14 + i * rowH;

            sb.Append("  <line x1=\"").Append(Fmt(boxX + 8))
              .Append("\" y1=\"").Append(Fmt(ry - 3))
              .Append("\" x2=\"").Append(Fmt(boxX + 24))
              .Append("\" y2=\"").Append(Fmt(ry - 3))
              .Append("\" stroke=\"").Append(EscapeXml(color))
              .Append("\" stroke-width=\"2.5\" />\n");

            sb.Append("  <text class=\"calc-legend\" x=\"").Append(Fmt(boxX + 30))
              .Append("\" y=\"").Append(Fmt(ry))
              .Append("\">").Append(EscapeXml(s.Label)).Append("</text>\n");
        }
    }

    private static double MapX(double x, double xMin, double xMax, double plotX, double plotW) =>
        plotX + (x - xMin) / (xMax - xMin) * plotW;

    private static double MapY(double y, double yMin, double yMax, double plotY, double plotH) =>
        plotY + (1.0 - (y - yMin) / (yMax - yMin)) * plotH;

    private static string Fmt(double value) =>
        Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

    private static string EscapeXml(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&apos;"); break;
                default: sb.Append(ch); break;
            }
        }

        return sb.ToString();
    }
}
