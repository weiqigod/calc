using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Calc.Core.Presentation;

/// <summary>
/// Options controlling <see cref="HtmlDocumentRenderer"/> output.
/// </summary>
/// <param name="TitleOverride">Optional title replacing <see cref="CalcDocument.Title"/>.</param>
/// <param name="IncludeToolbar">Whether to render the interactive Math/Code, Helpers, Theme, and Print toolbar.</param>
/// <param name="DefaultShowCode">When <see langword="true"/>, cells start in raw <c>.calc</c> code mode instead of MathML mode.</param>
/// <param name="DefaultShowHelpers">When <see langword="false"/>, helper binding cells start hidden.</param>
/// <param name="DefaultTheme">Initial theme attribute (<c>"auto"</c>, <c>"light"</c>, or <c>"dark"</c>).</param>
public sealed record HtmlRenderOptions(
    string? TitleOverride = null,
    bool IncludeToolbar = true,
    bool DefaultShowCode = false,
    bool DefaultShowHelpers = true,
    string DefaultTheme = "auto");

/// <summary>
/// Pure, zero-I/O renderer that turns a <see cref="CalcDocument"/> into a standalone,
/// printable, Jupyter-style interactive HTML5 notebook (with native HTML5 MathML, inline
/// SVG plots and sparklines, light/dark themes, and zero external dependencies).
/// </summary>
public static class HtmlDocumentRenderer
{
    /// <summary>
    /// Renders <paramref name="doc"/> as a complete, self-contained HTML5 document.
    /// </summary>
    /// <param name="doc">The evaluated notebook document.</param>
    /// <param name="options">Optional rendering configuration.</param>
    /// <returns>A standalone HTML5 document string starting with <c>&lt;!DOCTYPE html&gt;</c>.</returns>
    public static string Render(CalcDocument doc, HtmlRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        options ??= new HtmlRenderOptions();

        var pageTitle = options.TitleOverride ?? doc.Title ?? "Calc Notebook";
        var theme = options.DefaultTheme is "light" or "dark" ? options.DefaultTheme : "auto";

        var sb = new StringBuilder(8192);
        sb.Append("<!DOCTYPE html>\n");
        sb.Append("<html lang=\"en\" data-theme=\"").Append(theme).Append("\">\n");
        sb.Append("<head>\n");
        sb.Append("  <meta charset=\"utf-8\" />\n");
        sb.Append("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />\n");
        sb.Append("  <title>").Append(MathFormatter.EscapeHtml(pageTitle)).Append("</title>\n");
        sb.Append("  <style>\n").Append(GetNotebookStylesheet()).Append("\n  </style>\n");
        sb.Append("</head>\n");
        sb.Append("<body>\n");
        sb.Append(RenderBodyFragment(doc, options));
        sb.Append("\n  <script>\n").Append(GetNotebookScript()).Append("\n  </script>\n");
        sb.Append("</body>\n</html>\n");
        return sb.ToString();
    }

    /// <summary>
    /// Renders only the inner <c>&lt;div class="calc-notebook"&gt;...&lt;/div&gt;</c> body fragment,
    /// designed for direct embedding inside VS Code Webviews or host HTML pages.
    /// </summary>
    /// <param name="doc">The evaluated notebook document.</param>
    /// <param name="options">Optional rendering configuration.</param>
    /// <returns>An HTML fragment string.</returns>
    public static string RenderBodyFragment(CalcDocument doc, HtmlRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        options ??= new HtmlRenderOptions();

        var title = options.TitleOverride ?? doc.Title ?? "Calc Notebook";
        var modeClass = options.DefaultShowCode ? "mode-code" : "mode-math";
        var helperClass = options.DefaultShowHelpers ? string.Empty : " hide-helpers";

        var sb = new StringBuilder(4096);
        sb.Append("<div class=\"calc-notebook ").Append(modeClass).Append(helperClass).Append("\">\n");

        // Header & toolbar
        sb.Append("  <header class=\"calc-header\">\n");
        sb.Append("    <div class=\"calc-header-main\">\n");
        sb.Append("      <h1 class=\"calc-doc-title\">").Append(MathFormatter.EscapeHtml(title)).Append("</h1>\n");
        sb.Append("      <div class=\"calc-meta-pills\">");
        if (!string.IsNullOrWhiteSpace(doc.Pragma))
        {
            sb.Append("<span class=\"calc-pill\">").Append(MathFormatter.EscapeHtml(doc.Pragma)).Append("</span>");
        }

        var engineLabel = doc.Settings.UseFloat64 ? "float64" : $"decimal ({doc.Settings.Precision} sig)";
        sb.Append("<span class=\"calc-pill\">").Append(MathFormatter.EscapeHtml(engineLabel)).Append("</span>");
        sb.Append("<span class=\"calc-pill\">angle: ").Append(MathFormatter.EscapeHtml(doc.Settings.AngleLabel)).Append("</span>");
        sb.Append("</div>\n");
        sb.Append("    </div>\n");

        if (options.IncludeToolbar)
        {
            sb.Append("    <div class=\"calc-toolbar\" role=\"toolbar\" aria-label=\"Notebook controls\">\n");
            sb.Append("      <button type=\"button\" class=\"calc-btn\" id=\"calc-toggle-mode\" aria-pressed=\"")
              .Append(options.DefaultShowCode ? "true" : "false")
              .Append("\">").Append(options.DefaultShowCode ? "Code / Math" : "Math / Code").Append("</button>\n");
            sb.Append("      <button type=\"button\" class=\"calc-btn\" id=\"calc-toggle-helpers\" aria-pressed=\"")
              .Append(options.DefaultShowHelpers ? "true" : "false")
              .Append("\">Show Helpers</button>\n");
            sb.Append("      <button type=\"button\" class=\"calc-btn\" id=\"calc-toggle-theme\">Theme: ")
              .Append(Capitalize(options.DefaultTheme)).Append("</button>\n");
            sb.Append("      <button type=\"button\" class=\"calc-btn\" id=\"calc-print-btn\">Print / PDF</button>\n");
            sb.Append("    </div>\n");
        }

        sb.Append("  </header>\n");

        sb.Append("  <main class=\"calc-stream\">\n");
        var skippedFirstTitle = false;

        foreach (var block in doc.Blocks)
        {
            switch (block)
            {
                case ProseBlock prose:
                    if (!skippedFirstTitle
                        && prose.Kind == ProseKind.Title
                        && string.Equals(prose.MarkdownText, doc.Title, StringComparison.Ordinal))
                    {
                        skippedFirstTitle = true;
                        continue;
                    }

                    RenderProseBlock(sb, prose);
                    break;

                case CellBlock cell:
                    if (cell.IsHidden)
                    {
                        continue;
                    }

                    RenderCellBlock(sb, cell);
                    break;
            }
        }

        sb.Append("  </main>\n");
        sb.Append("</div>");
        return sb.ToString();
    }

    /// <summary>
    /// Returns the embedded notebook CSS stylesheet (light/dark CSS custom properties,
    /// Jupyter cell layout, MathML typography, responsive plots, and <c>@media print</c> rules).
    /// </summary>
    public static string GetNotebookStylesheet() => """
        :root {
          --bg: #f8fafc;
          --surface: #ffffff;
          --surface-alt: #f1f5f9;
          --border: #e2e8f0;
          --border-strong: #cbd5e1;
          --text: #0f172a;
          --text-muted: #475569;
          --accent: #2563eb;
          --accent-soft: #eff6ff;
          --out-accent: #0f766e;
          --warn-bg: #fffbeb;
          --warn-border: #f59e0b;
          --err-bg: #fef2f2;
          --err-border: #dc2626;
          --err-text: #991b1b;
          --code-bg: #f8fafc;
          --mono: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
          --sans: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, Helvetica, Arial, sans-serif;
          --math: "Cambria Math", "STIX Two Math", "Latin Modern Math", serif;
        }
        @media (prefers-color-scheme: dark) {
          :root[data-theme="auto"] {
            --bg: #0b1120;
            --surface: #111827;
            --surface-alt: #1e293b;
            --border: #1f2937;
            --border-strong: #334155;
            --text: #f1f5f9;
            --text-muted: #94a3b8;
            --accent: #60a5fa;
            --accent-soft: #172554;
            --out-accent: #2dd4bf;
            --warn-bg: #451a03;
            --warn-border: #d97706;
            --err-bg: #450a0a;
            --err-border: #ef4444;
            --err-text: #fecaca;
            --code-bg: #0f172a;
          }
        }
        :root[data-theme="dark"] {
          --bg: #0b1120;
          --surface: #111827;
          --surface-alt: #1e293b;
          --border: #1f2937;
          --border-strong: #334155;
          --text: #f1f5f9;
          --text-muted: #94a3b8;
          --accent: #60a5fa;
          --accent-soft: #172554;
          --out-accent: #2dd4bf;
          --warn-bg: #451a03;
          --warn-border: #d97706;
          --err-bg: #450a0a;
          --err-border: #ef4444;
          --err-text: #fecaca;
          --code-bg: #0f172a;
        }
        * { box-sizing: border-box; }
        body {
          margin: 0;
          padding: 24px 16px 64px;
          background: var(--bg);
          color: var(--text);
          font-family: var(--sans);
          line-height: 1.55;
        }
        .calc-notebook { max-width: 960px; margin: 0 auto; }
        .calc-header {
          display: flex;
          flex-wrap: wrap;
          justify-content: space-between;
          align-items: flex-end;
          gap: 12px;
          padding-bottom: 16px;
          margin-bottom: 20px;
          border-bottom: 2px solid var(--border);
        }
        .calc-doc-title { margin: 0 0 6px; font-size: 1.65rem; font-weight: 700; letter-spacing: -0.02em; }
        .calc-meta-pills { display: flex; flex-wrap: wrap; gap: 6px; }
        .calc-pill {
          display: inline-block;
          padding: 2px 8px;
          border-radius: 999px;
          background: var(--surface-alt);
          border: 1px solid var(--border);
          color: var(--text-muted);
          font-family: var(--mono);
          font-size: 0.75rem;
        }
        .calc-toolbar { display: flex; flex-wrap: wrap; gap: 6px; }
        .calc-btn, .calc-btn-sm {
          cursor: pointer;
          border: 1px solid var(--border-strong);
          background: var(--surface);
          color: var(--text);
          border-radius: 6px;
          font-family: var(--sans);
          font-size: 0.8rem;
          font-weight: 500;
          padding: 5px 10px;
          transition: background 0.15s, border-color 0.15s;
        }
        .calc-btn:hover, .calc-btn-sm:hover { background: var(--surface-alt); border-color: var(--accent); }
        .calc-btn-sm { font-size: 0.72rem; padding: 2px 7px; }
        .calc-prose { margin: 14px 0 8px; }
        .calc-prose h2 { margin: 22px 0 8px; font-size: 1.25rem; border-bottom: 1px solid var(--border); padding-bottom: 4px; }
        .calc-prose h3 { margin: 18px 0 6px; font-size: 1.02rem; color: var(--text); }
        .calc-prose p { margin: 6px 0; color: var(--text); }
        .calc-prose code {
          font-family: var(--mono);
          font-size: 0.88em;
          padding: 1px 5px;
          border-radius: 4px;
          background: var(--surface-alt);
        }
        .calc-prose hr { border: 0; border-top: 1px solid var(--border-strong); margin: 18px 0; }
        .calc-callout {
          margin: 12px 0;
          padding: 10px 14px;
          border-radius: 8px;
          border-left: 4px solid var(--accent);
          background: var(--accent-soft);
        }
        .calc-callout-warn { border-left-color: var(--warn-border); background: var(--warn-bg); }
        .calc-callout-label { font-size: 0.75rem; font-weight: 700; text-transform: uppercase; letter-spacing: 0.04em; margin-bottom: 4px; }
        .calc-cell {
          background: var(--surface);
          border: 1px solid var(--border);
          border-radius: 10px;
          margin: 10px 0;
          overflow: hidden;
          box-shadow: 0 1px 2px rgba(15, 23, 42, 0.04);
          break-inside: avoid;
        }
        .calc-notebook.hide-helpers .calc-cell-helper { display: none; }
        .calc-row { display: grid; grid-template-columns: 84px 1fr; }
        .calc-row-out { border-top: 1px solid var(--border); background: var(--code-bg); }
        .calc-gutter {
          padding: 10px 8px;
          font-family: var(--mono);
          font-size: 0.74rem;
          color: var(--text-muted);
          text-align: right;
          border-right: 1px solid var(--border);
          user-select: none;
          display: flex;
          flex-direction: column;
          align-items: flex-end;
          gap: 3px;
        }
        .calc-in-label { color: var(--accent); font-weight: 600; }
        .calc-out-label { color: var(--out-accent); font-weight: 600; }
        .calc-line-badge {
          font-size: 0.68rem;
          padding: 0 5px;
          border-radius: 4px;
          background: var(--surface-alt);
          color: var(--text-muted);
          cursor: pointer;
        }
        .calc-body { padding: 10px 14px; min-width: 0; position: relative; }
        .calc-input-header { display: flex; justify-content: space-between; align-items: flex-start; gap: 8px; }
        .calc-math-view { font-family: var(--math); font-size: 1.08rem; overflow-x: auto; padding: 2px 0; }
        .calc-code-view {
          margin: 0;
          font-family: var(--mono);
          font-size: 0.88rem;
          white-space: pre-wrap;
          word-break: break-word;
          overflow-x: auto;
        }
        .calc-notebook.mode-math .calc-code-view { display: none; }
        .calc-notebook.mode-code .calc-math-view { display: none; }
        .calc-cell-actions { opacity: 0.35; transition: opacity 0.15s; flex-shrink: 0; }
        .calc-cell:hover .calc-cell-actions { opacity: 1; }
        .calc-inline-note { margin-top: 4px; font-size: 0.8rem; color: var(--text-muted); font-style: italic; }
        .calc-val-line { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; font-family: var(--mono); font-size: 0.96rem; }
        .calc-val-text { font-weight: 600; }
        .calc-unit-pill {
          display: inline-block;
          padding: 1px 7px;
          border-radius: 5px;
          background: var(--accent-soft);
          color: var(--accent);
          font-family: var(--mono);
          font-size: 0.8rem;
          font-weight: 600;
          cursor: help;
        }
        .calc-badge {
          display: inline-block;
          padding: 1px 7px;
          border-radius: 999px;
          background: var(--surface-alt);
          border: 1px solid var(--border-strong);
          color: var(--text-muted);
          font-family: var(--mono);
          font-size: 0.76rem;
        }
        .calc-chips { display: flex; flex-wrap: wrap; align-items: center; gap: 5px; }
        .calc-chip {
          padding: 2px 7px;
          border-radius: 5px;
          background: var(--surface);
          border: 1px solid var(--border-strong);
          font-family: var(--mono);
          font-size: 0.84rem;
        }
        .calc-vec-card { display: flex; flex-direction: column; gap: 6px; }
        .calc-vec-top { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; font-family: var(--mono); font-size: 0.82rem; }
        .calc-sparkline { width: 180px; height: 32px; display: block; }
        .calc-math-matrix { overflow-x: auto; padding: 4px 0; font-family: var(--math); }
        .calc-table-wrap { overflow-x: auto; max-height: 320px; border: 1px solid var(--border); border-radius: 6px; margin-top: 6px; }
        .calc-table { border-collapse: collapse; width: 100%; font-family: var(--mono); font-size: 0.8rem; }
        .calc-table th, .calc-table td { padding: 5px 10px; border-bottom: 1px solid var(--border); text-align: right; white-space: nowrap; }
        .calc-table th { background: var(--surface-alt); font-weight: 600; position: sticky; top: 0; }
        .calc-record-dl { display: grid; grid-template-columns: auto 1fr; gap: 4px 14px; margin: 0; font-family: var(--mono); font-size: 0.86rem; }
        .calc-record-dl dt { color: var(--text-muted); font-weight: 600; }
        .calc-record-dl dd { margin: 0; display: flex; align-items: center; gap: 6px; }
        .calc-plot-wrap { display: flex; flex-direction: column; gap: 6px; }
        .calc-plot-svg svg { max-width: 100%; height: auto; display: block; border-radius: 6px; border: 1px solid var(--border); }
        .calc-plot-bar { display: flex; justify-content: space-between; align-items: center; gap: 8px; font-size: 0.78rem; color: var(--text-muted); }
        .calc-error-box {
          padding: 8px 12px;
          border-radius: 6px;
          border-left: 4px solid var(--err-border);
          background: var(--err-bg);
          color: var(--err-text);
          font-size: 0.88rem;
        }
        .calc-error-code { font-family: var(--mono); font-weight: 700; margin-right: 6px; }
        .calc-error-hint { margin-top: 4px; font-size: 0.82rem; opacity: 0.9; }
        .calc-warn-list { margin-top: 6px; padding: 6px 10px; border-radius: 6px; background: var(--warn-bg); border-left: 3px solid var(--warn-border); font-size: 0.8rem; }
        .calc-collapse > summary {
          cursor: pointer;
          padding: 8px 12px;
          font-family: var(--mono);
          font-size: 0.82rem;
          color: var(--text-muted);
          background: var(--surface-alt);
          list-style: disclosure-closed;
        }
        .calc-collapse[open] > summary { list-style: disclosure-open; border-bottom: 1px solid var(--border); }
        @media print {
          body { background: #ffffff; color: #000000; padding: 0; }
          .calc-toolbar, .calc-cell-actions, .calc-dl-svg { display: none !important; }
          .calc-cell { box-shadow: none; break-inside: avoid; page-break-inside: avoid; }
          .calc-table-wrap { max-height: none; overflow: visible; }
        }
        """;

    private static string GetNotebookScript() => """
        (function () {
          const nb = document.querySelector('.calc-notebook');
          if (!nb) return;
          const modeBtn = document.getElementById('calc-toggle-mode');
          if (modeBtn) {
            modeBtn.addEventListener('click', () => {
              const isCode = nb.classList.toggle('mode-code');
              nb.classList.toggle('mode-math', !isCode);
              modeBtn.setAttribute('aria-pressed', String(isCode));
              modeBtn.textContent = isCode ? 'Code / Math' : 'Math / Code';
            });
          }
          const helpersBtn = document.getElementById('calc-toggle-helpers');
          if (helpersBtn) {
            helpersBtn.addEventListener('click', () => {
              const hidden = nb.classList.toggle('hide-helpers');
              helpersBtn.setAttribute('aria-pressed', String(!hidden));
            });
          }
          const themeBtn = document.getElementById('calc-toggle-theme');
          if (themeBtn) {
            const themes = ['auto', 'light', 'dark'];
            themeBtn.addEventListener('click', () => {
              const cur = document.documentElement.getAttribute('data-theme') || 'auto';
              const next = themes[(themes.indexOf(cur) + 1) % themes.length];
              document.documentElement.setAttribute('data-theme', next);
              themeBtn.textContent = 'Theme: ' + next.charAt(0).toUpperCase() + next.slice(1);
            });
          }
          const printBtn = document.getElementById('calc-print-btn');
          if (printBtn) {
            printBtn.addEventListener('click', () => window.print());
          }
          nb.addEventListener('click', (e) => {
            const copyBtn = e.target.closest('.calc-copy-latex');
            if (copyBtn) {
              const tex = copyBtn.getAttribute('data-latex') || '';
              if (navigator.clipboard && navigator.clipboard.writeText) {
                navigator.clipboard.writeText(tex).then(() => {
                  const orig = copyBtn.textContent;
                  copyBtn.textContent = 'Copied!';
                  setTimeout(() => { copyBtn.textContent = orig; }, 1200);
                });
              }
              return;
            }
            const dlBtn = e.target.closest('.calc-dl-svg');
            if (dlBtn) {
              const wrap = dlBtn.closest('.calc-plot-wrap');
              const svg = wrap && wrap.querySelector('svg');
              if (!svg) return;
              const blob = new Blob([svg.outerHTML], { type: 'image/svg+xml;charset=utf-8' });
              const url = URL.createObjectURL(blob);
              const a = document.createElement('a');
              a.href = url;
              a.download = 'calc-plot-' + (dlBtn.getAttribute('data-cell') || '1') + '.svg';
              a.click();
              setTimeout(() => URL.revokeObjectURL(url), 1000);
            }
          });
        })();
        """;

    private static void RenderProseBlock(StringBuilder sb, ProseBlock prose)
    {
        switch (prose.Kind)
        {
            case ProseKind.NoteCallout:
                sb.Append("    <aside class=\"calc-callout calc-callout-note\" data-line=\"")
                  .Append(prose.StartLine).Append("\">\n")
                  .Append("      <div class=\"calc-callout-label\">Note</div>\n")
                  .Append("      ").Append(prose.Html).Append('\n')
                  .Append("    </aside>\n");
                break;

            case ProseKind.WarnCallout:
                sb.Append("    <aside class=\"calc-callout calc-callout-warn\" data-line=\"")
                  .Append(prose.StartLine).Append("\">\n")
                  .Append("      <div class=\"calc-callout-label\">Warning</div>\n")
                  .Append("      ").Append(prose.Html).Append('\n')
                  .Append("    </aside>\n");
                break;

            default:
                sb.Append("    <section class=\"calc-prose\" data-line=\"")
                  .Append(prose.StartLine).Append("\">")
                  .Append(prose.Html)
                  .Append("</section>\n");
                break;
        }
    }

    private static void RenderCellBlock(StringBuilder sb, CellBlock cell)
    {
        var helperCls = cell.IsHelperBinding ? " calc-cell-helper" : string.Empty;
        sb.Append("    <article class=\"calc-cell").Append(helperCls)
          .Append("\" data-line=\"").Append(cell.StartLine)
          .Append("\" data-end-line=\"").Append(cell.EndLine).Append("\">\n");

        if (cell.IsCollapsed)
        {
            var summaryLabel = cell.BindingName is not null
                ? $"In [{cell.CellIndex}]: {cell.BindingName} (collapsed)"
                : $"In [{cell.CellIndex}]: {TruncateSingleLine(cell.Source, 48)}";
            sb.Append("      <details class=\"calc-collapse\"><summary>")
              .Append(MathFormatter.EscapeHtml(summaryLabel))
              .Append("</summary>\n");
        }

        // Input row
        sb.Append("      <div class=\"calc-row calc-row-in\">\n");
        sb.Append("        <div class=\"calc-gutter\">")
          .Append("<span class=\"calc-in-label\">In [").Append(cell.CellIndex).Append("]:</span>")
          .Append("<span class=\"calc-line-badge\" data-line=\"").Append(cell.StartLine)
          .Append("\" title=\"Jump to line ").Append(cell.StartLine + 1).Append("\">L")
          .Append(cell.StartLine + 1).Append("</span></div>\n");

        sb.Append("        <div class=\"calc-body\">\n");
        sb.Append("          <div class=\"calc-input-header\">\n");
        sb.Append("            <div class=\"calc-input-content\">\n");
        if (!string.IsNullOrEmpty(cell.MathMl))
        {
            sb.Append("              <div class=\"calc-math-view\">").Append(cell.MathMl).Append("</div>\n");
        }

        sb.Append("              <pre class=\"calc-code-view\"><code>")
          .Append(MathFormatter.EscapeHtml(cell.Source))
          .Append("</code></pre>\n");
        sb.Append("            </div>\n");

        if (!string.IsNullOrEmpty(cell.Latex))
        {
            sb.Append("            <div class=\"calc-cell-actions\"><button type=\"button\" class=\"calc-btn-sm calc-copy-latex\" data-latex=\"")
              .Append(MathFormatter.EscapeHtml(cell.Latex))
              .Append("\">Copy LaTeX</button></div>\n");
        }

        sb.Append("          </div>\n");

        if (!string.IsNullOrWhiteSpace(cell.InlineComment))
        {
            sb.Append("          <div class=\"calc-inline-note\">")
              .Append(DocumentBuilder.RenderMarkdownInline(cell.InlineComment))
              .Append("</div>\n");
        }

        sb.Append("        </div>\n");
        sb.Append("      </div>\n");

        // Output / Error row
        if (cell.Error is not null || cell.Output is not null || !cell.Warnings.IsDefaultOrEmpty)
        {
            sb.Append("      <div class=\"calc-row calc-row-out\">\n");
            sb.Append("        <div class=\"calc-gutter\"><span class=\"calc-out-label\">Out [")
              .Append(cell.CellIndex).Append("]:</span></div>\n");
            sb.Append("        <div class=\"calc-body\">\n");

            if (cell.Error is not null)
            {
                RenderError(sb, cell.Error);
            }
            else if (cell.Output is not null)
            {
                RenderOutput(sb, cell.CellIndex, cell.Output);
            }

            if (!cell.Warnings.IsDefaultOrEmpty)
            {
                sb.Append("          <div class=\"calc-warn-list\">");
                for (var w = 0; w < cell.Warnings.Length; w++)
                {
                    if (w > 0) sb.Append("<br />");
                    sb.Append("⚠ ").Append(MathFormatter.EscapeHtml(cell.Warnings[w]));
                }

                sb.Append("</div>\n");
            }

            sb.Append("        </div>\n");
            sb.Append("      </div>\n");
        }

        if (cell.IsCollapsed)
        {
            sb.Append("      </details>\n");
        }

        sb.Append("    </article>\n");
    }

    private static void RenderError(StringBuilder sb, CellDiagnostic err)
    {
        sb.Append("          <div class=\"calc-error-box\">")
          .Append("<span class=\"calc-error-code\">[").Append(MathFormatter.EscapeHtml(err.Code)).Append("]</span>")
          .Append(MathFormatter.EscapeHtml(err.Message));

        if (!string.IsNullOrWhiteSpace(err.Hint))
        {
            sb.Append("<div class=\"calc-error-hint\">Hint: ").Append(MathFormatter.EscapeHtml(err.Hint)).Append("</div>");
        }

        if (!string.IsNullOrWhiteSpace(err.Suggestion))
        {
            sb.Append("<div class=\"calc-error-hint\">Did you mean: <code>")
              .Append(MathFormatter.EscapeHtml(err.Suggestion)).Append("</code>?</div>");
        }

        sb.Append("</div>\n");
    }

    private static void RenderOutput(StringBuilder sb, int cellIndex, CellOutput output)
    {
        switch (output.Kind)
        {
            case "plot" when !string.IsNullOrEmpty(output.Svg):
                sb.Append("          <div class=\"calc-plot-wrap\">\n")
                  .Append("            <div class=\"calc-plot-svg\">").Append(output.Svg).Append("</div>\n")
                  .Append("            <div class=\"calc-plot-bar\"><span>")
                  .Append(MathFormatter.EscapeHtml(output.PlotSummary ?? "Plot"))
                  .Append("</span><button type=\"button\" class=\"calc-btn-sm calc-dl-svg\" data-cell=\"")
                  .Append(cellIndex).Append("\">Download SVG</button></div>\n")
                  .Append("          </div>\n");
                return;

            case "vector" when output.ShortVectorItems is { } shortItems:
                sb.Append("          <div class=\"calc-chips\">");
                foreach (var item in shortItems)
                {
                    sb.Append("<span class=\"calc-chip\">").Append(MathFormatter.EscapeHtml(item)).Append("</span>");
                }

                RenderUnitPill(sb, output.Unit, output.SiDimension);
                sb.Append("</div>\n");
                return;

            case "vector" when output.VectorStats is { } stats:
                sb.Append("          <div class=\"calc-vec-card\">\n");
                sb.Append("            <div class=\"calc-vec-top\">")
                  .Append("<span class=\"calc-badge\">").Append(stats.Count).Append(" items</span>")
                  .Append("<span>min <strong>").Append(MathFormatter.EscapeHtml(stats.Min)).Append("</strong></span>")
                  .Append("<span>max <strong>").Append(MathFormatter.EscapeHtml(stats.Max)).Append("</strong></span>")
                  .Append("<span>mean <strong>").Append(MathFormatter.EscapeHtml(stats.Mean)).Append("</strong></span>");
                RenderUnitPill(sb, output.Unit, output.SiDimension);
                sb.Append("</div>\n");

                if (!stats.SparklinePoints.IsDefaultOrEmpty && stats.SparklinePoints.Length >= 2)
                {
                    sb.Append("            ").Append(RenderSparklineSvg(stats.SparklinePoints)).Append('\n');
                }

                if (!stats.PreviewItems.IsDefaultOrEmpty)
                {
                    sb.Append("            <details><summary>Preview first ").Append(stats.PreviewItems.Length)
                      .Append(" items</summary><div class=\"calc-chips\" style=\"margin-top:6px;\">");
                    foreach (var item in stats.PreviewItems)
                    {
                        sb.Append("<span class=\"calc-chip\">").Append(MathFormatter.EscapeHtml(item)).Append("</span>");
                    }

                    sb.Append("<span class=\"calc-badge\">…</span></div></details>\n");
                }

                sb.Append("          </div>\n");
                return;

            case "matrix" when output.Matrix is { } mat:
                sb.Append("          <div><span class=\"calc-badge\">")
                  .Append(mat.Rows).Append(" × ").Append(mat.Cols).Append("</span>");
                if (mat.Truncated)
                {
                    sb.Append(" <span class=\"calc-badge\">truncated preview</span>");
                }

                if (mat.IsSmallMathMatrix)
                {
                    sb.Append("<div class=\"calc-math-matrix\">")
                      .Append(MathFormatter.FormatMatrixMathMl(mat.Cells, output.Unit))
                      .Append("</div>");
                }
                else
                {
                    RenderUnitPill(sb, output.Unit, output.SiDimension);
                    sb.Append("<div class=\"calc-table-wrap\"><table class=\"calc-table\"><tbody>");
                    foreach (var row in mat.Cells)
                    {
                        sb.Append("<tr>");
                        foreach (var c in row)
                        {
                            sb.Append("<td>").Append(MathFormatter.EscapeHtml(c)).Append("</td>");
                        }

                        sb.Append("</tr>");
                    }

                    sb.Append("</tbody></table></div>");
                }

                sb.Append("</div>\n");
                return;

            case "record" when output.Record is { } rec:
                if (rec.ColumnarTable is { } table)
                {
                    sb.Append("          <div><span class=\"calc-badge\">").Append(table.TotalRows).Append(" rows</span>");
                    if (table.Truncated)
                    {
                        sb.Append(" <span class=\"calc-badge\">showing first ").Append(table.Rows.Length).Append("</span>");
                    }

                    sb.Append("<div class=\"calc-table-wrap\"><table class=\"calc-table\"><thead><tr>");
                    foreach (var h in table.Headers)
                    {
                        sb.Append("<th>").Append(MathFormatter.EscapeHtml(h)).Append("</th>");
                    }

                    sb.Append("</tr></thead><tbody>");
                    foreach (var row in table.Rows)
                    {
                        sb.Append("<tr>");
                        foreach (var c in row)
                        {
                            sb.Append("<td>").Append(MathFormatter.EscapeHtml(c)).Append("</td>");
                        }

                        sb.Append("</tr>");
                    }

                    sb.Append("</tbody></table></div></div>\n");
                    return;
                }

                sb.Append("          <dl class=\"calc-record-dl\">");
                foreach (var (key, val, fUnit) in rec.Fields)
                {
                    sb.Append("<dt>").Append(MathFormatter.EscapeHtml(key)).Append("</dt><dd><span>")
                      .Append(MathFormatter.EscapeHtml(val)).Append("</span>");
                    RenderUnitPill(sb, fUnit, null);
                    sb.Append("</dd>");
                }

                sb.Append("</dl>\n");
                return;

            default:
                sb.Append("          <div class=\"calc-val-line\"><span class=\"calc-val-text\">")
                  .Append(MathFormatter.EscapeHtml(StripTrailingUnit(output.FormattedText, output.Unit)))
                  .Append("</span>");
                RenderUnitPill(sb, output.Unit, output.SiDimension);

                if (!string.IsNullOrWhiteSpace(output.RelativeErrorText))
                {
                    sb.Append("<span class=\"calc-badge calc-badge-unc\">")
                      .Append(MathFormatter.EscapeHtml(output.RelativeErrorText)).Append("</span>");
                }

                if (!string.IsNullOrWhiteSpace(output.PolarText))
                {
                    sb.Append("<span class=\"calc-badge calc-badge-polar\">")
                      .Append(MathFormatter.EscapeHtml(output.PolarText)).Append("</span>");
                }

                sb.Append("</div>\n");
                return;
        }
    }

    private static void RenderUnitPill(StringBuilder sb, string? unit, string? siDimension)
    {
        if (string.IsNullOrWhiteSpace(unit))
        {
            return;
        }

        sb.Append("<span class=\"calc-unit-pill\"");
        if (!string.IsNullOrWhiteSpace(siDimension))
        {
            sb.Append(" title=\"SI: ").Append(MathFormatter.EscapeHtml(siDimension)).Append('"');
        }

        sb.Append('>').Append(MathFormatter.EscapeHtml(unit)).Append("</span>");
    }

    private static string RenderSparklineSvg(ImmutableArray<double> points)
    {
        const double width = 180.0;
        const double height = 32.0;
        const double pad = 3.0;
        var innerW = width - 2 * pad;
        var innerH = height - 2 * pad;
        var step = points.Length > 1 ? innerW / (points.Length - 1) : 0.0;

        var poly = new StringBuilder(points.Length * 12);
        for (var i = 0; i < points.Length; i++)
        {
            if (i > 0) poly.Append(' ');
            var x = pad + i * step;
            var y = pad + (1.0 - Math.Clamp(points[i], 0.0, 1.0)) * innerH;
            poly.Append(x.ToString("0.##", CultureInfo.InvariantCulture))
                .Append(',')
                .Append(y.ToString("0.##", CultureInfo.InvariantCulture));
        }

        return $"<svg class=\"calc-sparkline\" xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 180 32\" role=\"img\" aria-label=\"Vector sparkline\">"
            + $"<polyline fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.6\" stroke-linecap=\"round\" stroke-linejoin=\"round\" points=\"{poly}\" style=\"color: var(--accent);\" />"
            + "</svg>";
    }

    private static string StripTrailingUnit(string formattedText, string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit))
        {
            return formattedText;
        }

        var suffix = " " + unit;
        return formattedText.EndsWith(suffix, StringComparison.Ordinal)
            ? formattedText[..^suffix.Length]
            : formattedText;
    }

    private static string TruncateSingleLine(string text, int maxLen)
    {
        var single = text.Replace("\r\n", " ").Replace('\n', ' ').Trim();
        return single.Length <= maxLen ? single : single[..(maxLen - 1)] + "…";
    }

    private static string Capitalize(string s) =>
        string.IsNullOrEmpty(s) ? "Auto" : char.ToUpperInvariant(s[0]) + s[1..];
}
