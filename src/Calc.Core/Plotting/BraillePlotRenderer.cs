using System.Globalization;
using System.Text;
using Calc.Core.Types;

namespace Calc.Core.Plotting;

/// <summary>
/// Pure Unicode Braille (<c>U+2800</c>–<c>U+28FF</c>) terminal plot renderer.
/// Each terminal cell maps to a 2×4 subpixel grid, yielding 120×40 subpixel resolution
/// inside a compact 60×10 character box. Zero I/O.
/// </summary>
internal static class BraillePlotRenderer
{
    private const int BrailleBase = 0x2800;

    // Dot bit masks indexed by [subRow (0..3), subCol (0..1)]:
    //   col 0: 0x01, 0x02, 0x04, 0x40
    //   col 1: 0x08, 0x10, 0x20, 0x80
    private static readonly int[,] DotBits =
    {
        { 0x01, 0x08 },
        { 0x02, 0x10 },
        { 0x04, 0x20 },
        { 0x40, 0x80 },
    };

    /// <summary>Renders all panels of <paramref name="plot"/> to Unicode Braille text.</summary>
    public static string Render(PlotValue plot, int widthChars = 60, int heightChars = 10)
    {
        widthChars = Math.Clamp(widthChars, 20, 200);
        heightChars = Math.Clamp(heightChars, 4, 60);

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(plot.Title))
        {
            sb.Append(plot.Title).Append('\n');
        }

        for (var p = 0; p < plot.Panels.Length; p++)
        {
            if (p > 0)
            {
                sb.Append('\n');
            }

            RenderPanel(sb, plot.Panels[p], widthChars, heightChars);
        }

        return sb.ToString();
    }

    private static void RenderPanel(StringBuilder sb, PlotPanel panel, int widthChars, int heightChars)
    {
        var pixelW = widthChars * 2;
        var pixelH = heightChars * 4;
        var cells = new int[heightChars, widthChars];

        var logX = panel.ScaleMode is PlotScaleMode.SemilogX or PlotScaleMode.LogLog or PlotScaleMode.Bode;
        var logY = panel.ScaleMode is PlotScaleMode.LogLog;

        var (xMin, xMax, yMin, yMax) = ComputeBounds(panel, logX, logY);

        // Draw subtle dotted zero crosshairs on linear axes when 0 lies strictly inside the range.
        if (!logY && yMin < 0 && yMax > 0)
        {
            var py0 = MapY(0, yMin, yMax, pixelH);
            for (var px = 0; px < pixelW; px += 3)
            {
                SetPixel(cells, px, py0, pixelW, pixelH);
            }
        }

        if (!logX && xMin < 0 && xMax > 0)
        {
            var px0 = MapX(0, xMin, xMax, pixelW);
            for (var py = 0; py < pixelH; py += 2)
            {
                SetPixel(cells, px0, py, pixelW, pixelH);
            }
        }

        if (panel.IsHistogram && panel.Bins is { Length: > 0 } bins)
        {
            RenderHistogramBars(cells, bins, xMin, xMax, yMin, yMax, pixelW, pixelH);
        }
        else
        {
            for (var sIdx = 0; sIdx < panel.Series.Length; sIdx++)
            {
                var series = panel.Series[sIdx];
                RenderSeries(cells, series, logX, logY, xMin, xMax, yMin, yMax, pixelW, pixelH, dashed: sIdx > 0);
            }
        }

        // Format axis labels.
        var yTopLabel = FormatAxisTick(yMax, logY);
        var yMidLabel = FormatAxisTick(0.5 * (yMin + yMax), logY);
        var yBotLabel = FormatAxisTick(yMin, logY);
        var yLabelWidth = Math.Max(yTopLabel.Length, Math.Max(yMidLabel.Length, yBotLabel.Length));

        // Optional panel header line (with Y unit annotation).
        var headerParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(panel.Title))
        {
            headerParts.Add(panel.Title);
        }

        if (!string.IsNullOrWhiteSpace(panel.YUnit))
        {
            headerParts.Add($"[{panel.YUnit}]");
        }

        if (headerParts.Count > 0)
        {
            sb.Append(' ', yLabelWidth + 1)
              .Append(string.Join(" ", headerParts))
              .Append('\n');
        }

        // Top border
        sb.Append(' ', yLabelWidth + 1)
          .Append('┌')
          .Append('─', widthChars)
          .Append('┐')
          .Append('\n');

        // Braille rows with Y-axis tick labels at top, middle, and bottom.
        var midRow = heightChars / 2;
        for (var row = 0; row < heightChars; row++)
        {
            var yLabel = row == 0
                ? yTopLabel
                : row == heightChars - 1
                    ? yBotLabel
                    : row == midRow
                        ? yMidLabel
                        : string.Empty;

            sb.Append(yLabel.PadLeft(yLabelWidth))
              .Append(" │");

            for (var col = 0; col < widthChars; col++)
            {
                sb.Append((char)(BrailleBase | cells[row, col]));
            }

            sb.Append("│\n");
        }

        // Bottom border
        sb.Append(' ', yLabelWidth + 1)
          .Append('└')
          .Append('─', widthChars)
          .Append('┘')
          .Append('\n');

        // X-axis tick labels (left, middle, right) + X unit.
        var xLeft = FormatAxisTick(xMin, logX);
        var xMid = FormatAxisTick(0.5 * (xMin + xMax), logX);
        var xRight = FormatAxisTick(xMax, logX);
        if (!string.IsNullOrWhiteSpace(panel.XUnit))
        {
            xRight = $"{xRight} [{panel.XUnit}]";
        }

        sb.Append(' ', yLabelWidth + 2);
        sb.Append(ComposeXAxisRow(xLeft, xMid, xRight, widthChars));

        // Multi-series legend line.
        if (!panel.IsHistogram && panel.Series.Length > 1)
        {
            sb.Append('\n').Append(' ', yLabelWidth + 2);
            for (var i = 0; i < panel.Series.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append("   ");
                }

                var marker = i == 0 ? "━━" : "╌╌";
                sb.Append(marker).Append(' ').Append(panel.Series[i].Label);
            }
        }
    }

    private static string ComposeXAxisRow(string left, string mid, string right, int width)
    {
        var totalWidth = Math.Max(width, left.Length + right.Length + 2);
        var buf = new char[totalWidth];
        Array.Fill(buf, ' ');

        left.CopyTo(0, buf, 0, Math.Min(left.Length, totalWidth));

        var rightStart = Math.Max(left.Length + 1, totalWidth - right.Length);
        if (rightStart + right.Length <= totalWidth)
        {
            right.CopyTo(0, buf, rightStart, right.Length);
        }

        var midStart = (totalWidth - mid.Length) / 2;
        if (midStart > left.Length + 1 && midStart + mid.Length < rightStart - 1)
        {
            mid.CopyTo(0, buf, midStart, mid.Length);
        }

        return new string(buf).TrimEnd();
    }

    private static void RenderHistogramBars(
        int[,] cells,
        System.Collections.Immutable.ImmutableArray<(double Left, double Right, int Count)> bins,
        double xMin,
        double xMax,
        double yMin,
        double yMax,
        int pixelW,
        int pixelH)
    {
        var pyBottom = pixelH - 1;
        foreach (var (left, right, count) in bins)
        {
            if (count <= 0)
            {
                continue;
            }

            var px0 = MapX(left, xMin, xMax, pixelW);
            var px1 = MapX(right, xMin, xMax, pixelW);
            if (px1 - px0 >= 3)
            {
                px1 -= 1; // Leave a crisp 1-subpixel gap between bars.
            }

            var pyTop = MapY(count, yMin, yMax, pixelH);
            for (var px = px0; px <= px1; px++)
            {
                for (var py = pyTop; py <= pyBottom; py++)
                {
                    SetPixel(cells, px, py, pixelW, pixelH);
                }
            }
        }
    }

    private static void RenderSeries(
        int[,] cells,
        PlotSeries series,
        bool logX,
        bool logY,
        double xMin,
        double xMax,
        double yMin,
        double yMax,
        int pixelW,
        int pixelH,
        bool dashed)
    {
        var hasPrev = false;
        var prevPx = 0;
        var prevPy = 0;
        var stepCounter = 0;

        for (var i = 0; i < series.Xs.Length && i < series.Ys.Length; i++)
        {
            var rawX = series.Xs[i];
            var rawY = series.Ys[i];
            if (!TryTransformPoint(rawX, rawY, logX, logY, out var tx, out var ty))
            {
                hasPrev = false;
                continue;
            }

            var px = MapX(tx, xMin, xMax, pixelW);
            var py = MapY(ty, yMin, yMax, pixelH);

            if (hasPrev)
            {
                DrawLine(cells, prevPx, prevPy, px, py, pixelW, pixelH, dashed, ref stepCounter);
            }
            else
            {
                SetPixel(cells, px, py, pixelW, pixelH);
            }

            prevPx = px;
            prevPy = py;
            hasPrev = true;
        }
    }

    private static void DrawLine(
        int[,] cells,
        int x0,
        int y0,
        int x1,
        int y1,
        int pixelW,
        int pixelH,
        bool dashed,
        ref int stepCounter)
    {
        var dx = Math.Abs(x1 - x0);
        var dy = Math.Abs(y1 - y0);
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var err = dx - dy;

        while (true)
        {
            if (!dashed || (stepCounter % 4) < 2)
            {
                SetPixel(cells, x0, y0, pixelW, pixelH);
            }

            stepCounter++;
            if (x0 == x1 && y0 == y1)
            {
                break;
            }

            var e2 = err * 2;
            if (e2 > -dy)
            {
                err -= dy;
                x0 += sx;
            }

            if (e2 < dx)
            {
                err += dx;
                y0 += sy;
            }
        }
    }

    private static void SetPixel(int[,] cells, int px, int py, int pixelW, int pixelH)
    {
        if (px < 0 || px >= pixelW || py < 0 || py >= pixelH)
        {
            return;
        }

        var col = px / 2;
        var row = py / 4;
        cells[row, col] |= DotBits[py % 4, px % 2];
    }

    private static int MapX(double x, double xMin, double xMax, int pixelW)
    {
        var t = (x - xMin) / (xMax - xMin);
        return Math.Clamp((int)Math.Round(t * (pixelW - 1)), 0, pixelW - 1);
    }

    private static int MapY(double y, double yMin, double yMax, int pixelH)
    {
        var t = (y - yMin) / (yMax - yMin);
        return Math.Clamp((int)Math.Round((1.0 - t) * (pixelH - 1)), 0, pixelH - 1);
    }

    internal static (double XMin, double XMax, double YMin, double YMax) ComputeBounds(
        PlotPanel panel, bool logX, bool logY)
    {
        var xMin = double.PositiveInfinity;
        var xMax = double.NegativeInfinity;
        var yMin = double.PositiveInfinity;
        var yMax = double.NegativeInfinity;

        if (panel.IsHistogram && panel.Bins is { Length: > 0 } bins)
        {
            xMin = bins[0].Left;
            xMax = bins[^1].Right;
            yMin = 0.0;
            yMax = bins.Max(b => (double)b.Count);
        }
        else
        {
            foreach (var series in panel.Series)
            {
                var n = Math.Min(series.Xs.Length, series.Ys.Length);
                for (var i = 0; i < n; i++)
                {
                    if (!TryTransformPoint(series.Xs[i], series.Ys[i], logX, logY, out var tx, out var ty))
                    {
                        continue;
                    }

                    if (tx < xMin) xMin = tx;
                    if (tx > xMax) xMax = tx;
                    if (ty < yMin) yMin = ty;
                    if (ty > yMax) yMax = ty;
                }
            }
        }

        if (!double.IsFinite(xMin) || !double.IsFinite(xMax))
        {
            xMin = 0.0;
            xMax = 1.0;
        }

        if (!double.IsFinite(yMin) || !double.IsFinite(yMax))
        {
            yMin = 0.0;
            yMax = 1.0;
        }

        if (xMax <= xMin)
        {
            var pad = xMin == 0.0 ? 1.0 : Math.Abs(xMin) * 0.1;
            xMin -= pad;
            xMax += pad;
        }

        if (yMax <= yMin)
        {
            var pad = yMin == 0.0 ? 1.0 : Math.Abs(yMin) * 0.1;
            yMin -= pad;
            yMax += pad;
        }

        return (xMin, xMax, yMin, yMax);
    }

    internal static bool TryTransformPoint(
        double rawX, double rawY, bool logX, bool logY, out double tx, out double ty)
    {
        if (!double.IsFinite(rawX) || !double.IsFinite(rawY))
        {
            tx = 0;
            ty = 0;
            return false;
        }

        if (logX)
        {
            if (rawX <= 0.0)
            {
                tx = 0;
                ty = 0;
                return false;
            }

            tx = Math.Log10(rawX);
        }
        else
        {
            tx = rawX;
        }

        if (logY)
        {
            if (rawY <= 0.0)
            {
                ty = 0;
                return false;
            }

            ty = Math.Log10(rawY);
        }
        else
        {
            ty = rawY;
        }

        return double.IsFinite(tx) && double.IsFinite(ty);
    }

    internal static string FormatAxisTick(double value, bool isLog)
    {
        if (isLog)
        {
            var rounded = Math.Round(value, 2);
            if (Math.Abs(rounded - Math.Round(rounded)) < 1e-6)
            {
                return $"10^{((int)Math.Round(rounded)).ToString(CultureInfo.InvariantCulture)}";
            }

            return $"10^{rounded.ToString("G3", CultureInfo.InvariantCulture)}";
        }

        if (Math.Abs(value) < 1e-12)
        {
            return "0";
        }

        var abs = Math.Abs(value);
        if (abs >= 1e5 || abs < 1e-3)
        {
            return value.ToString("G4", CultureInfo.InvariantCulture);
        }

        return value.ToString("G5", CultureInfo.InvariantCulture);
    }
}
