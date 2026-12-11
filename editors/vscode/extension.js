'use strict';

const crypto = require('crypto');
const fs = require('fs');
const os = require('os');
const path = require('path');
const vscode = require('vscode');
const { LspClient } = require('./lspClient');

const SELECTOR = { language: 'calc' };

const TOKEN_TYPES = [
  'comment',
  'keyword',
  'number',
  'string',
  'operator',
  'type',
  'function',
  'variable',
  'parameter',
];

const TOKEN_MODIFIERS = [
  'declaration',
  'readonly',
  'defaultLibrary',
];

let client = null;
let outputChannel = null;
let diagnosticCollection = null;
let inlayHintsEmitter = null;
let previewPanel = null;
let previewUri = null;
let lastPreviewPayload = null;
let missingBinaryWarned = false;
const changeTimers = new Map();

function getLspOptions() {
  const cfg = vscode.workspace.getConfiguration('calc');
  return {
    executablePath: cfg.get('executablePath', 'calc') || 'calc',
    enable: cfg.get('lsp.enable', true),
    inlineResults: cfg.get('lsp.inlineResults', true),
    evalTimeoutMs: cfg.get('lsp.evalTimeoutMs', 150),
    evaluateLoads: cfg.get('lsp.evaluateLoads', 'cached'),
  };
}

function toVscodeRange(range) {
  return new vscode.Range(
    new vscode.Position(range.start.line, range.start.character),
    new vscode.Position(range.end.line, range.end.character),
  );
}

function toLspRange(range) {
  return {
    start: { line: range.start.line, character: range.start.character },
    end: { line: range.end.line, character: range.end.character },
  };
}

function toLspPosition(pos) {
  return { line: pos.line, character: pos.character };
}

function toVscodeSeverity(sev) {
  switch (sev) {
    case 1: return vscode.DiagnosticSeverity.Error;
    case 2: return vscode.DiagnosticSeverity.Warning;
    case 3: return vscode.DiagnosticSeverity.Information;
    default: return vscode.DiagnosticSeverity.Hint;
  }
}

function toVscodeSymbolKind(kind) {
  switch (kind) {
    case 12: return vscode.SymbolKind.Function;
    case 26: return vscode.SymbolKind.TypeParameter;
    default: return vscode.SymbolKind.Variable;
  }
}

function toVscodeCompletionKind(kind) {
  switch (kind) {
    case 3: return vscode.CompletionItemKind.Function;
    case 6: return vscode.CompletionItemKind.Variable;
    case 11: return vscode.CompletionItemKind.Unit;
    case 14: return vscode.CompletionItemKind.Keyword;
    case 21: return vscode.CompletionItemKind.Constant;
    default: return vscode.CompletionItemKind.Text;
  }
}

async function startServer() {
  await stopServer();
  const opts = getLspOptions();
  if (!opts.enable) {
    outputChannel.appendLine('Calc LSP disabled by setting calc.lsp.enable.');
    return;
  }

  const nextClient = new LspClient({
    command: opts.executablePath,
    args: ['--lsp'],
    onNotification: (method, params) => {
      if (method === 'textDocument/publishDiagnostics' && params && params.uri) {
        const uri = vscode.Uri.parse(params.uri);
        const list = (params.diagnostics || []).map((d) => {
          const diag = new vscode.Diagnostic(
            toVscodeRange(d.range),
            d.message,
            toVscodeSeverity(d.severity),
          );
          diag.source = d.source || 'calc';
          if (d.code) {
            diag.code = d.code;
          }
          return diag;
        });
        diagnosticCollection.set(uri, list);
        inlayHintsEmitter.fire();
        if (previewPanel && previewUri === params.uri) {
          refreshPreview(params.uri);
        }
      }
    },
    onLog: (line) => outputChannel.appendLine(line),
    onExit: (code, signal) => {
      outputChannel.appendLine(`Calc LSP exited (code=${code}, signal=${signal}).`);
      if (client === nextClient) {
        client = null;
      }
    },
  });

  try {
    const initResult = await nextClient.start({
      inlineResults: opts.inlineResults,
      evalTimeoutMs: opts.evalTimeoutMs,
      evaluateLoads: opts.evaluateLoads,
    });
    client = nextClient;
    outputChannel.appendLine(
      `Calc LSP started (${opts.executablePath} --lsp): ${JSON.stringify(initResult.serverInfo || {})}`,
    );

    // Sync all currently open .calc documents.
    for (const doc of vscode.workspace.textDocuments) {
      if (doc.languageId === 'calc') {
        sendDidOpen(doc);
      }
    }
  } catch (err) {
    outputChannel.appendLine(`Failed to start Calc LSP (${opts.executablePath} --lsp): ${err.message}`);
    if (!missingBinaryWarned && err && err.code === 'ENOENT') {
      missingBinaryWarned = true;
      vscode.window.showInformationMessage(
        `Calc binary '${opts.executablePath}' was not found on PATH. Syntax highlighting is active; set "calc.executablePath" to enable live inline results and unit diagnostics.`,
      );
    }
  }
}

async function stopServer() {
  for (const timer of changeTimers.values()) {
    clearTimeout(timer);
  }
  changeTimers.clear();

  if (client) {
    const active = client;
    client = null;
    await active.stop();
  }
  if (diagnosticCollection) {
    diagnosticCollection.clear();
  }
}

function sendDidOpen(doc) {
  if (!client || !client.isRunning) {
    return;
  }
  client.notify('textDocument/didOpen', {
    textDocument: {
      uri: doc.uri.toString(),
      languageId: doc.languageId,
      version: doc.version,
      text: doc.getText(),
    },
  });
}

function sendDidChangeDebounced(doc) {
  const key = doc.uri.toString();
  const prev = changeTimers.get(key);
  if (prev) {
    clearTimeout(prev);
  }
  const timer = setTimeout(() => {
    changeTimers.delete(key);
    if (!client || !client.isRunning) {
      return;
    }
    client.notify('textDocument/didChange', {
      textDocument: { uri: key, version: doc.version },
      contentChanges: [{ text: doc.getText() }],
    });
  }, 120);
  changeTimers.set(key, timer);
}

function sendDidClose(doc) {
  const key = doc.uri.toString();
  const prev = changeTimers.get(key);
  if (prev) {
    clearTimeout(prev);
    changeTimers.delete(key);
  }
  if (!client || !client.isRunning) {
    return;
  }
  client.notify('textDocument/didClose', {
    textDocument: { uri: key },
  });
}

function runInTerminal(watch) {
  const editor = vscode.window.activeTextEditor;
  if (!editor || editor.document.languageId !== 'calc') {
    vscode.window.showWarningMessage('Open a .calc file to run it with calc.');
    return;
  }
  const doc = editor.document;
  if (doc.isUntitled) {
    vscode.window.showWarningMessage('Save the .calc file before running it in the terminal.');
    return;
  }

  const exe = getLspOptions().executablePath;
  const filePath = doc.uri.fsPath;
  const quotedExe = /\s/.test(exe) ? `"${exe}"` : exe;
  const quotedPath = `"${filePath.replace(/"/g, '\\"')}"`;

  const term = vscode.window.createTerminal({ name: watch ? 'Calc Watch' : 'Calc Run' });
  term.show(true);
  if (watch) {
    term.sendText(`${quotedExe} --repl`);
    setTimeout(() => term.sendText(`:watch ${quotedPath}`), 300);
  } else {
    term.sendText(`${quotedExe} --show-expr -f ${quotedPath}`);
  }
}

function getPreviewHtml(nonce) {
  return `<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'nonce-${nonce}';" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>Calc Live Preview</title>
  <style id="notebook-styles"></style>
  <style id="vscode-overrides">
    :root,
    :root[data-theme="auto"],
    :root[data-theme="dark"],
    :root[data-theme="light"] {
      color-scheme: light dark;
      --bg: var(--vscode-editor-background);
      --surface: var(--vscode-sideBar-background, var(--vscode-editorWidget-background, var(--vscode-editor-background)));
      --surface-alt: var(--vscode-editorWidget-background, var(--vscode-list-hoverBackground, rgba(128, 128, 128, 0.1)));
      --border: var(--vscode-panel-border, var(--vscode-widget-border, rgba(128, 128, 128, 0.25)));
      --border-strong: var(--vscode-panel-border, var(--vscode-contrastBorder, rgba(128, 128, 128, 0.45)));
      --text: var(--vscode-editor-foreground);
      --text-muted: var(--vscode-descriptionForeground, var(--vscode-editorLineNumber-foreground));
      --accent: var(--vscode-textLink-foreground, #3794ff);
      --accent-soft: var(--vscode-textBlockQuote-background, rgba(55, 148, 255, 0.14));
      --out-accent: var(--vscode-charts-green, var(--vscode-terminal-ansiCyan, #2dd4bf));
      --warn-bg: var(--vscode-inputValidation-warningBackground, rgba(245, 158, 11, 0.15));
      --warn-border: var(--vscode-inputValidation-warningBorder, var(--vscode-editorWarning-foreground, #f59e0b));
      --err-bg: var(--vscode-inputValidation-errorBackground, rgba(220, 38, 38, 0.15));
      --err-border: var(--vscode-inputValidation-errorBorder, var(--vscode-editorError-foreground, #ef4444));
      --err-text: var(--vscode-errorForeground, #f48771);
      --code-bg: var(--vscode-textCodeBlock-background, var(--vscode-editor-background));
      --mono: var(--vscode-editor-font-family, ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace);
      --sans: var(--vscode-font-family, -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif);
    }
    body {
      margin: 0;
      padding: 0 16px 48px;
      background: var(--bg);
      color: var(--text);
      font-family: var(--sans);
      font-size: var(--vscode-font-size, 13px);
    }
    .vscode-toolbar {
      position: sticky;
      top: 0;
      z-index: 20;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 6px;
      padding: 10px 0;
      margin: 0 0 12px;
      background: var(--bg);
      border-bottom: 1px solid var(--border);
    }
    .vscode-toolbar-group {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 6px;
    }
    .vscode-toolbar-spacer {
      flex: 1 1 auto;
    }
    .vscode-tb-btn {
      cursor: pointer;
      border: 1px solid var(--border-strong);
      background: var(--vscode-button-secondaryBackground, var(--surface-alt));
      color: var(--vscode-button-secondaryForeground, var(--text));
      border-radius: 5px;
      font-family: var(--sans);
      font-size: 12px;
      font-weight: 500;
      padding: 4px 10px;
      line-height: 1.4;
      transition: background 0.12s, border-color 0.12s;
    }
    .vscode-tb-btn:hover {
      background: var(--vscode-button-secondaryHoverBackground, var(--surface));
      border-color: var(--accent);
    }
    .vscode-tb-btn[aria-pressed="true"] {
      border-color: var(--accent);
      background: var(--accent-soft);
      color: var(--text);
    }
    .vscode-tb-btn.primary {
      background: var(--vscode-button-background, #0e639c);
      color: var(--vscode-button-foreground, #ffffff);
      border-color: transparent;
    }
    .vscode-tb-btn.primary:hover {
      background: var(--vscode-button-hoverBackground, #1177bb);
    }
    .calc-notebook {
      max-width: 960px;
      margin: 0 auto;
    }
    .calc-cell {
      transition: border-color 0.15s, box-shadow 0.15s;
    }
    .calc-cell.calc-cell-active {
      border-color: var(--vscode-focusBorder, var(--accent));
      box-shadow: 0 0 0 1px var(--vscode-focusBorder, var(--accent));
    }
    .calc-prose.calc-cell-active,
    .calc-callout.calc-cell-active {
      outline: 1px solid var(--vscode-focusBorder, var(--accent));
      outline-offset: 4px;
      border-radius: 6px;
    }
    .calc-gutter {
      cursor: pointer;
    }
    .calc-gutter:hover .calc-line-badge {
      color: var(--accent);
    }
    .empty {
      opacity: 0.72;
      font-style: italic;
      padding: 28px 0;
      text-align: center;
    }
  </style>
</head>
<body>
  <div class="vscode-toolbar" role="toolbar" aria-label="Calc Notebook Controls">
    <div class="vscode-toolbar-group">
      <button type="button" class="vscode-tb-btn" id="btn-toggle-mode" aria-pressed="false" title="Toggle input cells between typeset MathML and raw .calc code">Math / Code</button>
      <button type="button" class="vscode-tb-btn" id="btn-toggle-helpers" aria-pressed="true" title="Show or hide let, function, and unit helper definitions">Show Helpers</button>
    </div>
    <div class="vscode-toolbar-spacer"></div>
    <div class="vscode-toolbar-group">
      <button type="button" class="vscode-tb-btn primary" id="btn-open-browser" title="Open standalone HTML notebook in your default browser">Open in Browser</button>
      <button type="button" class="vscode-tb-btn" id="btn-export-html" title="Save standalone HTML notebook to disk">Export HTML</button>
      <button type="button" class="vscode-tb-btn" id="btn-export-md" title="Save GitHub-Flavored Markdown with LaTeX to disk">Export Markdown</button>
    </div>
  </div>
  <div id="root"><div class="empty">Waiting for evaluation results…</div></div>
  <script nonce="${nonce}">
    const vscode = acquireVsCodeApi();
    const root = document.getElementById('root');
    const styleEl = document.getElementById('notebook-styles');
    const modeBtn = document.getElementById('btn-toggle-mode');
    const helpersBtn = document.getElementById('btn-toggle-helpers');
    const openBrowserBtn = document.getElementById('btn-open-browser');
    const exportHtmlBtn = document.getElementById('btn-export-html');
    const exportMdBtn = document.getElementById('btn-export-md');

    let isCodeMode = false;
    let hideHelpers = false;
    let lastStylesheet = '';
    let currentActiveLine = -1;

    function applyViewClasses() {
      const nb = root.querySelector('.calc-notebook');
      if (!nb) {
        return;
      }
      nb.classList.toggle('mode-code', isCodeMode);
      nb.classList.toggle('mode-math', !isCodeMode);
      nb.classList.toggle('hide-helpers', hideHelpers);
    }

    function syncToolbarButtons() {
      modeBtn.setAttribute('aria-pressed', String(isCodeMode));
      modeBtn.textContent = isCodeMode ? 'Code / Math' : 'Math / Code';
      helpersBtn.setAttribute('aria-pressed', String(!hideHelpers));
    }

    function highlightActiveLine(line, shouldScroll) {
      if (typeof line !== 'number' || Number.isNaN(line) || line < 0) {
        return;
      }
      currentActiveLine = line;
      root.querySelectorAll('.calc-cell-active').forEach((el) => {
        el.classList.remove('calc-cell-active');
      });

      let target = null;
      const cells = root.querySelectorAll('.calc-cell[data-line]');
      for (const cell of cells) {
        const start = Number(cell.getAttribute('data-line'));
        const endAttr = cell.getAttribute('data-end-line');
        const end = endAttr !== null ? Number(endAttr) : start;
        if (line >= start && line <= end) {
          target = cell;
          break;
        }
      }

      if (!target) {
        const blocks = root.querySelectorAll('[data-line]');
        for (const blk of blocks) {
          if (blk.classList.contains('calc-line-badge')) {
            continue;
          }
          if (Number(blk.getAttribute('data-line')) === line) {
            target = blk;
            break;
          }
        }
      }

      if (!target) {
        return;
      }

      target.classList.add('calc-cell-active');
      if (shouldScroll) {
        const rect = target.getBoundingClientRect();
        const toolbar = document.querySelector('.vscode-toolbar');
        const topMargin = toolbar ? toolbar.getBoundingClientRect().height + 8 : 48;
        if (rect.top < topMargin || rect.bottom > window.innerHeight - 8) {
          target.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
        }
      }
    }

    modeBtn.addEventListener('click', () => {
      isCodeMode = !isCodeMode;
      applyViewClasses();
      syncToolbarButtons();
    });

    helpersBtn.addEventListener('click', () => {
      hideHelpers = !hideHelpers;
      applyViewClasses();
      syncToolbarButtons();
    });

    openBrowserBtn.addEventListener('click', () => {
      vscode.postMessage({ type: 'openInBrowser' });
    });

    exportHtmlBtn.addEventListener('click', () => {
      vscode.postMessage({ type: 'exportHtml' });
    });

    exportMdBtn.addEventListener('click', () => {
      vscode.postMessage({ type: 'exportMarkdown' });
    });

    root.addEventListener('click', (e) => {
      const target = e.target;
      if (!(target instanceof Element)) {
        return;
      }

      const copyBtn = target.closest('.calc-copy-latex');
      if (copyBtn) {
        const latex = copyBtn.getAttribute('data-latex') || '';
        vscode.postMessage({ type: 'copyLatex', latex });
        const orig = copyBtn.textContent;
        copyBtn.textContent = 'Copied!';
        setTimeout(() => {
          copyBtn.textContent = orig;
        }, 1200);
        return;
      }

      const dlBtn = target.closest('.calc-dl-svg');
      if (dlBtn) {
        const wrap = dlBtn.closest('.calc-plot-wrap');
        const svg = wrap && wrap.querySelector('svg');
        if (svg) {
          const cellNum = dlBtn.getAttribute('data-cell') || '1';
          vscode.postMessage({
            type: 'saveSvg',
            svg: svg.outerHTML,
            defaultName: 'calc-plot-' + cellNum + '.svg',
          });
        }
        return;
      }

      const lineBadge = target.closest('.calc-line-badge, .calc-gutter');
      if (lineBadge) {
        const lineHost = lineBadge.hasAttribute('data-line')
          ? lineBadge
          : lineBadge.closest('[data-line]');
        if (lineHost) {
          const line = Number(lineHost.getAttribute('data-line'));
          if (!Number.isNaN(line)) {
            vscode.postMessage({ type: 'revealLine', line });
          }
        }
      }
    });

    window.addEventListener('message', (event) => {
      const msg = event.data;
      if (!msg) {
        return;
      }

      if (msg.type === 'update') {
        if (typeof msg.stylesheet === 'string' && msg.stylesheet !== lastStylesheet) {
          lastStylesheet = msg.stylesheet;
          styleEl.textContent = msg.stylesheet;
        }

        const prevScrollY = window.scrollY;
        if (typeof msg.bodyHtml === 'string' && msg.bodyHtml.trim().length > 0) {
          root.innerHTML = msg.bodyHtml;
          root.querySelectorAll('.calc-dl-svg').forEach((btn) => {
            btn.textContent = 'Save SVG';
          });
          applyViewClasses();
        } else {
          root.innerHTML = '<div class="empty">No evaluated expressions yet.</div>';
        }

        const lineToHighlight = typeof msg.activeLine === 'number' ? msg.activeLine : currentActiveLine;
        highlightActiveLine(lineToHighlight, false);
        window.scrollTo(0, prevScrollY);
      } else if (msg.type === 'activeLine') {
        highlightActiveLine(msg.line, true);
      }
    });

    syncToolbarButtons();
  </script>
</body>
</html>`;
}

function getSafeFileStem(uriStr) {
  try {
    const parsed = vscode.Uri.parse(uriStr);
    const base = path.basename(parsed.fsPath || uriStr, path.extname(parsed.fsPath || uriStr));
    const cleaned = base.replace(/[^A-Za-z0-9._-]/g, '_');
    return cleaned || 'calc-notebook';
  } catch {
    return 'calc-notebook';
  }
}

function getDefaultBaseDir(uriStr) {
  if (!uriStr) {
    return undefined;
  }
  try {
    const parsed = vscode.Uri.parse(uriStr);
    if (parsed.scheme === 'file' && parsed.fsPath) {
      return path.dirname(parsed.fsPath);
    }
  } catch {
    return undefined;
  }
  return undefined;
}

function findActiveCalcDocument(preferredUriStr) {
  const active = vscode.window.activeTextEditor;
  if (active && active.document.languageId === 'calc') {
    return active.document;
  }
  if (preferredUriStr) {
    const match = vscode.workspace.textDocuments.find(
      (d) => d.languageId === 'calc' && d.uri.toString() === preferredUriStr,
    );
    if (match) {
      return match;
    }
  }
  return null;
}

async function fetchPreviewPayload(preferredUriStr) {
  const doc = findActiveCalcDocument(preferredUriStr || previewUri);
  const uriStr = doc ? doc.uri.toString() : preferredUriStr || previewUri;
  if (!uriStr) {
    vscode.window.showWarningMessage('Open a .calc file to render or export a Calc Notebook.');
    return null;
  }

  if (!client || !client.isRunning) {
    await startServer();
  }
  if (!client || !client.isRunning) {
    vscode.window.showWarningMessage(
      'Calc Language Server is not running. Check "calc.executablePath" and "calc.lsp.enable".',
    );
    return null;
  }

  if (doc) {
    const pendingTimer = changeTimers.get(uriStr);
    if (pendingTimer) {
      clearTimeout(pendingTimer);
      changeTimers.delete(uriStr);
    }
    sendDidOpen(doc);
  }

  const res = await client.request('calc/preview', {
    textDocument: { uri: uriStr },
  });
  return { uriStr, res };
}

async function openInBrowser(cachedPayload, preferredUriStr) {
  try {
    let uriStr = preferredUriStr || previewUri;
    let payload = cachedPayload;
    if (!payload || !payload.standaloneHtml) {
      const fetched = await fetchPreviewPayload(uriStr);
      if (!fetched) {
        return;
      }
      uriStr = fetched.uriStr;
      payload = fetched.res;
    }

    if (!payload || !payload.standaloneHtml) {
      vscode.window.showWarningMessage('No rendered notebook HTML available to open.');
      return;
    }

    const stem = getSafeFileStem(uriStr);
    const hash = crypto.createHash('sha1').update(uriStr || stem).digest('hex').slice(0, 8);
    const tmpPath = path.join(os.tmpdir(), `calc-notebook-${stem}-${hash}.html`);
    fs.writeFileSync(tmpPath, payload.standaloneHtml, 'utf8');
    await vscode.env.openExternal(vscode.Uri.file(tmpPath));
  } catch (err) {
    vscode.window.showErrorMessage(`Failed to open notebook in browser: ${err.message}`);
  }
}

async function exportHtml(cachedPayload, preferredUriStr) {
  try {
    let uriStr = preferredUriStr || previewUri;
    let payload = cachedPayload;
    if (!payload || !payload.standaloneHtml) {
      const fetched = await fetchPreviewPayload(uriStr);
      if (!fetched) {
        return;
      }
      uriStr = fetched.uriStr;
      payload = fetched.res;
    }

    if (!payload || !payload.standaloneHtml) {
      vscode.window.showWarningMessage('No rendered notebook HTML available to export.');
      return;
    }

    const stem = getSafeFileStem(uriStr);
    const baseDir = getDefaultBaseDir(uriStr);
    const defaultUri = baseDir
      ? vscode.Uri.file(path.join(baseDir, `${stem}.html`))
      : undefined;
    const saveUri = await vscode.window.showSaveDialog({
      defaultUri,
      filters: { 'HTML Notebook': ['html', 'htm'] },
      saveLabel: 'Export HTML',
    });
    if (saveUri) {
      fs.writeFileSync(saveUri.fsPath, payload.standaloneHtml, 'utf8');
      vscode.window.showInformationMessage(`Exported HTML notebook to ${path.basename(saveUri.fsPath)}.`);
    }
  } catch (err) {
    vscode.window.showErrorMessage(`Failed to export HTML notebook: ${err.message}`);
  }
}

async function exportMarkdown(cachedPayload, preferredUriStr) {
  try {
    let uriStr = preferredUriStr || previewUri;
    let payload = cachedPayload;
    if (!payload || typeof payload.markdown !== 'string') {
      const fetched = await fetchPreviewPayload(uriStr);
      if (!fetched) {
        return;
      }
      uriStr = fetched.uriStr;
      payload = fetched.res;
    }

    if (!payload || typeof payload.markdown !== 'string') {
      vscode.window.showWarningMessage('No rendered Markdown available to export.');
      return;
    }

    const stem = getSafeFileStem(uriStr);
    const baseDir = getDefaultBaseDir(uriStr);
    const defaultUri = baseDir
      ? vscode.Uri.file(path.join(baseDir, `${stem}.md`))
      : undefined;
    const saveUri = await vscode.window.showSaveDialog({
      defaultUri,
      filters: { Markdown: ['md', 'markdown'] },
      saveLabel: 'Export Markdown',
    });
    if (saveUri) {
      fs.writeFileSync(saveUri.fsPath, payload.markdown, 'utf8');
      vscode.window.showInformationMessage(`Exported Markdown notebook to ${path.basename(saveUri.fsPath)}.`);
    }
  } catch (err) {
    vscode.window.showErrorMessage(`Failed to export Markdown notebook: ${err.message}`);
  }
}

async function refreshPreview(uriStr) {
  if (!previewPanel || !uriStr) {
    return;
  }
  previewUri = uriStr;
  if (!client || !client.isRunning) {
    return;
  }
  try {
    const res = await client.request('calc/preview', {
      textDocument: { uri: uriStr },
    });
    lastPreviewPayload = res || null;
    const parsedUri = vscode.Uri.parse(uriStr);
    const fileLabel = path.basename(parsedUri.fsPath || uriStr);
    const displayTitle = (res && res.title) || fileLabel;
    previewPanel.title = `Calc Preview: ${displayTitle}`;

    const matchingEditor = vscode.window.visibleTextEditors.find(
      (ed) => ed.document.uri.toString() === uriStr,
    );
    const activeLine = matchingEditor && matchingEditor.selection
      ? matchingEditor.selection.active.line
      : undefined;

    previewPanel.webview.postMessage({
      type: 'update',
      title: displayTitle,
      bodyHtml: res && typeof res.bodyHtml === 'string' ? res.bodyHtml : '',
      stylesheet: res && typeof res.stylesheet === 'string' ? res.stylesheet : '',
      cellCount: res && typeof res.cellCount === 'number' ? res.cellCount : 0,
      items: res && Array.isArray(res.items) ? res.items : [],
      activeLine,
    });
  } catch (err) {
    outputChannel.appendLine(`Failed to refresh Calc Preview: ${err.message}`);
  }
}

async function openPreview() {
  const editor = vscode.window.activeTextEditor;
  if (!editor || editor.document.languageId !== 'calc') {
    vscode.window.showWarningMessage('Open a .calc file to view the Calc Live Preview.');
    return;
  }

  const uriStr = editor.document.uri.toString();
  if (!previewPanel) {
    const nonce = crypto.randomBytes(16).toString('hex');
    previewPanel = vscode.window.createWebviewPanel(
      'calcPreview',
      'Calc Preview',
      vscode.ViewColumn.Beside,
      {
        enableScripts: true,
        retainContextWhenHidden: true,
      },
    );
    previewPanel.webview.html = getPreviewHtml(nonce);
    previewPanel.onDidDispose(() => {
      previewPanel = null;
      previewUri = null;
      lastPreviewPayload = null;
    });
    previewPanel.webview.onDidReceiveMessage(async (msg) => {
      if (!msg) {
        return;
      }
      if (msg.type === 'revealLine' && previewUri) {
        try {
          const targetUri = vscode.Uri.parse(previewUri);
          const existingEditor = vscode.window.visibleTextEditors.find(
            (ed) => ed.document.uri.toString() === previewUri,
          );
          const doc = existingEditor
            ? existingEditor.document
            : await vscode.workspace.openTextDocument(targetUri);
          const targetCol = existingEditor ? existingEditor.viewColumn : vscode.ViewColumn.One;
          const shown = await vscode.window.showTextDocument(doc, targetCol, false);
          const line = Math.max(0, Math.min(Number(msg.line || 0), Math.max(0, doc.lineCount - 1)));
          const pos = new vscode.Position(line, 0);
          shown.selection = new vscode.Selection(pos, pos);
          shown.revealRange(new vscode.Range(pos, pos), vscode.TextEditorRevealType.InCenter);
        } catch (err) {
          outputChannel.appendLine(`Failed to reveal line: ${err.message}`);
        }
      } else if (msg.type === 'copyLatex' && typeof msg.latex === 'string') {
        try {
          await vscode.env.clipboard.writeText(msg.latex);
        } catch (err) {
          outputChannel.appendLine(`Failed to copy LaTeX: ${err.message}`);
        }
      } else if (msg.type === 'saveSvg' && typeof msg.svg === 'string') {
        try {
          const baseDir = getDefaultBaseDir(previewUri);
          const defaultUri = baseDir
            ? vscode.Uri.file(path.join(baseDir, msg.defaultName || 'plot.svg'))
            : undefined;
          const saveUri = await vscode.window.showSaveDialog({
            defaultUri,
            filters: { 'SVG Image': ['svg'] },
            saveLabel: 'Save SVG',
          });
          if (saveUri) {
            fs.writeFileSync(saveUri.fsPath, msg.svg, 'utf8');
            vscode.window.showInformationMessage(`Saved SVG plot to ${path.basename(saveUri.fsPath)}.`);
          }
        } catch (err) {
          vscode.window.showErrorMessage(`Failed to save SVG: ${err.message}`);
        }
      } else if (msg.type === 'openInBrowser') {
        await openInBrowser(lastPreviewPayload, previewUri);
      } else if (msg.type === 'exportHtml') {
        await exportHtml(lastPreviewPayload, previewUri);
      } else if (msg.type === 'exportMarkdown') {
        await exportMarkdown(lastPreviewPayload, previewUri);
      }
    });
  } else {
    previewPanel.reveal(vscode.ViewColumn.Beside, true);
  }

  sendDidOpen(editor.document);
  await refreshPreview(uriStr);
}

/**
 * @param {vscode.ExtensionContext} context
 */
function activate(context) {
  outputChannel = vscode.window.createOutputChannel('Calc');
  diagnosticCollection = vscode.languages.createDiagnosticCollection('calc');
  inlayHintsEmitter = new vscode.EventEmitter();

  const legend = new vscode.SemanticTokensLegend(TOKEN_TYPES, TOKEN_MODIFIERS);

  context.subscriptions.push(
    outputChannel,
    diagnosticCollection,
    inlayHintsEmitter,

    vscode.workspace.onDidOpenTextDocument((doc) => {
      if (doc.languageId === 'calc') {
        sendDidOpen(doc);
      }
    }),
    vscode.workspace.onDidChangeTextDocument((e) => {
      if (e.document.languageId === 'calc') {
        sendDidChangeDebounced(e.document);
      }
    }),
    vscode.workspace.onDidSaveTextDocument((doc) => {
      if (doc.languageId === 'calc' && client && client.isRunning) {
        client.notify('textDocument/didSave', {
          textDocument: { uri: doc.uri.toString() },
          text: doc.getText(),
        });
      }
    }),
    vscode.workspace.onDidCloseTextDocument((doc) => {
      if (doc.languageId === 'calc') {
        sendDidClose(doc);
      }
    }),
    vscode.window.onDidChangeActiveTextEditor((editor) => {
      if (previewPanel && editor && editor.document.languageId === 'calc') {
        refreshPreview(editor.document.uri.toString());
      }
    }),
    vscode.window.onDidChangeTextEditorSelection((e) => {
      if (
        previewPanel
        && e.textEditor
        && e.textEditor.document.languageId === 'calc'
        && previewUri === e.textEditor.document.uri.toString()
      ) {
        const line = e.selections[0] ? e.selections[0].active.line : 0;
        previewPanel.webview.postMessage({ type: 'activeLine', line });
      }
    }),
    vscode.workspace.onDidChangeConfiguration(async (e) => {
      if (e.affectsConfiguration('calc.executablePath') || e.affectsConfiguration('calc.lsp.enable')) {
        missingBinaryWarned = false;
        await startServer();
      } else if (e.affectsConfiguration('calc.lsp') && client && client.isRunning) {
        const opts = getLspOptions();
        client.notify('workspace/didChangeConfiguration', {
          settings: {
            calc: {
              lsp: {
                inlineResults: opts.inlineResults,
                evalTimeoutMs: opts.evalTimeoutMs,
                evaluateLoads: opts.evaluateLoads,
              },
            },
          },
        });
        inlayHintsEmitter.fire();
      }
    }),

    vscode.languages.registerDocumentSemanticTokensProvider(
      SELECTOR,
      {
        async provideDocumentSemanticTokens(doc) {
          if (!client || !client.isRunning) {
            return null;
          }
          try {
            const res = await client.request('textDocument/semanticTokens/full', {
              textDocument: { uri: doc.uri.toString() },
            });
            if (!res || !Array.isArray(res.data)) {
              return null;
            }
            return new vscode.SemanticTokens(new Uint32Array(res.data));
          } catch {
            return null;
          }
        },
      },
      legend,
    ),

    vscode.languages.registerHoverProvider(SELECTOR, {
      async provideHover(doc, position) {
        if (!client || !client.isRunning) {
          return null;
        }
        try {
          const res = await client.request('textDocument/hover', {
            textDocument: { uri: doc.uri.toString() },
            position: toLspPosition(position),
          });
          if (!res || !res.contents) {
            return null;
          }
          const md = new vscode.MarkdownString(res.contents.value || String(res.contents));
          return new vscode.Hover(md, res.range ? toVscodeRange(res.range) : undefined);
        } catch {
          return null;
        }
      },
    }),

    vscode.languages.registerCompletionItemProvider(
      SELECTOR,
      {
        async provideCompletionItems(doc, position) {
          if (!client || !client.isRunning) {
            return [];
          }
          try {
            const items = await client.request('textDocument/completion', {
              textDocument: { uri: doc.uri.toString() },
              position: toLspPosition(position),
            });
            if (!Array.isArray(items)) {
              return [];
            }
            return items.map((entry) => {
              const item = new vscode.CompletionItem(entry.label, toVscodeCompletionKind(entry.kind));
              if (entry.detail) {
                item.detail = entry.detail;
              }
              if (entry.documentation) {
                item.documentation = new vscode.MarkdownString(
                  entry.documentation.value || String(entry.documentation),
                );
              }
              return item;
            });
          } catch {
            return [];
          }
        },
      },
      ' ', '>', ':', '/', '*',
    ),

    vscode.languages.registerDefinitionProvider(SELECTOR, {
      async provideDefinition(doc, position) {
        if (!client || !client.isRunning) {
          return null;
        }
        try {
          const res = await client.request('textDocument/definition', {
            textDocument: { uri: doc.uri.toString() },
            position: toLspPosition(position),
          });
          if (!res || !res.uri || !res.range) {
            return null;
          }
          return new vscode.Location(vscode.Uri.parse(res.uri), toVscodeRange(res.range));
        } catch {
          return null;
        }
      },
    }),

    vscode.languages.registerDocumentSymbolProvider(SELECTOR, {
      async provideDocumentSymbols(doc) {
        if (!client || !client.isRunning) {
          return [];
        }
        try {
          const syms = await client.request('textDocument/documentSymbol', {
            textDocument: { uri: doc.uri.toString() },
          });
          if (!Array.isArray(syms)) {
            return [];
          }
          return syms.map(
            (s) =>
              new vscode.DocumentSymbol(
                s.name,
                s.detail || '',
                toVscodeSymbolKind(s.kind),
                toVscodeRange(s.range),
                toVscodeRange(s.selectionRange),
              ),
          );
        } catch {
          return [];
        }
      },
    }),

    vscode.languages.registerInlayHintsProvider(SELECTOR, {
      onDidChangeInlayHints: inlayHintsEmitter.event,
      async provideInlayHints(doc, range) {
        if (!client || !client.isRunning || !getLspOptions().inlineResults) {
          return [];
        }
        try {
          const hints = await client.request('textDocument/inlayHint', {
            textDocument: { uri: doc.uri.toString() },
            range: toLspRange(range),
          });
          if (!Array.isArray(hints)) {
            return [];
          }
          return hints.map((h) => {
            const hint = new vscode.InlayHint(
              new vscode.Position(h.position.line, h.position.character),
              h.label,
            );
            hint.paddingLeft = true;
            if (h.tooltip) {
              hint.tooltip = h.tooltip;
            }
            return hint;
          });
        } catch {
          return [];
        }
      },
    }),

    vscode.languages.registerCodeActionsProvider(
      SELECTOR,
      {
        async provideCodeActions(doc, range) {
          if (!client || !client.isRunning) {
            return [];
          }
          try {
            const actions = await client.request('textDocument/codeAction', {
              textDocument: { uri: doc.uri.toString() },
              range: toLspRange(range),
              context: { diagnostics: [] },
            });
            if (!Array.isArray(actions)) {
              return [];
            }
            return actions.map((act) => {
              const codeAction = new vscode.CodeAction(act.title, vscode.CodeActionKind.QuickFix);
              codeAction.isPreferred = Boolean(act.isPreferred);
              if (act.edit && act.edit.changes) {
                const edit = new vscode.WorkspaceEdit();
                for (const [uriStr, edits] of Object.entries(act.edit.changes)) {
                  const targetUri = vscode.Uri.parse(uriStr);
                  for (const te of edits) {
                    edit.replace(targetUri, toVscodeRange(te.range), te.newText);
                  }
                }
                codeAction.edit = edit;
              }
              return codeAction;
            });
          } catch {
            return [];
          }
        },
      },
      { providedCodeActionKinds: [vscode.CodeActionKind.QuickFix] },
    ),

    vscode.commands.registerCommand('calc.openPreview', () => openPreview()),
    vscode.commands.registerCommand('calc.openInBrowser', () => openInBrowser(null, null)),
    vscode.commands.registerCommand('calc.exportHtml', () => exportHtml(null, null)),
    vscode.commands.registerCommand('calc.exportMarkdown', () => exportMarkdown(null, null)),
    vscode.commands.registerCommand('calc.runFile', () => runInTerminal(false)),
    vscode.commands.registerCommand('calc.watchFile', () => runInTerminal(true)),
    vscode.commands.registerCommand('calc.restartServer', () => startServer()),
  );

  startServer();
}

function deactivate() {
  if (previewPanel) {
    previewPanel.dispose();
    previewPanel = null;
    previewUri = null;
    lastPreviewPayload = null;
  }
  return stopServer();
}

module.exports = { activate, deactivate };
