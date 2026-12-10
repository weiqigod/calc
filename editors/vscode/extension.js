'use strict';

const crypto = require('crypto');
const fs = require('fs');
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
  <title>Calc Preview</title>
  <style>
    :root {
      color-scheme: light dark;
    }
    body {
      margin: 0;
      padding: 16px;
      font-family: var(--vscode-font-family, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif);
      font-size: var(--vscode-font-size, 13px);
      color: var(--vscode-editor-foreground);
      background: var(--vscode-editor-background);
    }
    header {
      display: flex;
      justify-content: space-between;
      align-items: baseline;
      border-bottom: 1px solid var(--vscode-panel-border);
      padding-bottom: 8px;
      margin-bottom: 14px;
    }
    header h1 {
      font-size: 15px;
      margin: 0;
      font-weight: 600;
    }
    .doc-label {
      font-size: 12px;
      opacity: 0.75;
      font-family: var(--vscode-editor-font-family, monospace);
    }
    .empty {
      opacity: 0.7;
      font-style: italic;
      padding: 24px 0;
    }
    .card {
      border: 1px solid var(--vscode-panel-border);
      border-radius: 6px;
      padding: 10px 12px;
      margin-bottom: 12px;
      background: var(--vscode-sideBar-background, transparent);
    }
    .card.error {
      border-color: var(--vscode-inputValidation-errorBorder, #f14c4c);
    }
    .card-head {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 8px;
      margin-bottom: 6px;
    }
    .expr-btn {
      background: none;
      border: none;
      padding: 0;
      color: var(--vscode-textLink-foreground, #3794ff);
      cursor: pointer;
      font-family: var(--vscode-editor-font-family, monospace);
      font-size: 12px;
      text-align: left;
      word-break: break-word;
    }
    .expr-btn:hover {
      text-decoration: underline;
    }
    .badge {
      font-size: 11px;
      padding: 1px 6px;
      border-radius: 10px;
      border: 1px solid var(--vscode-panel-border);
      opacity: 0.85;
      white-space: nowrap;
    }
    .value {
      font-family: var(--vscode-editor-font-family, monospace);
      font-size: 13px;
      white-space: pre-wrap;
      word-break: break-word;
    }
    .error-text {
      color: var(--vscode-errorForeground, #f48771);
      font-family: var(--vscode-editor-font-family, monospace);
      white-space: pre-wrap;
    }
    table.matrix {
      border-collapse: collapse;
      font-family: var(--vscode-editor-font-family, monospace);
      font-size: 12px;
      margin-top: 4px;
    }
    table.matrix td {
      border: 1px solid var(--vscode-panel-border);
      padding: 3px 8px;
      text-align: right;
    }
    .plot-wrap svg {
      width: 100%;
      height: auto;
      display: block;
      border-radius: 4px;
    }
    .plot-actions {
      display: flex;
      justify-content: flex-end;
      margin-top: 8px;
    }
    .save-btn {
      background: var(--vscode-button-background, #0e639c);
      color: var(--vscode-button-foreground, #ffffff);
      border: none;
      border-radius: 4px;
      padding: 4px 10px;
      font-size: 12px;
      cursor: pointer;
    }
    .save-btn:hover {
      background: var(--vscode-button-hoverBackground, #1177bb);
    }
  </style>
</head>
<body>
  <header>
    <h1>Calc Live Preview</h1>
    <span class="doc-label" id="docLabel"></span>
  </header>
  <main id="root"><div class="empty">Waiting for evaluation results…</div></main>
  <script nonce="${nonce}">
    const vscode = acquireVsCodeApi();
    const root = document.getElementById('root');
    const docLabel = document.getElementById('docLabel');

    function escapeHtml(str) {
      return String(str)
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
    }

    function renderItems(items, title) {
      docLabel.textContent = title || '';
      if (!Array.isArray(items) || items.length === 0) {
        root.innerHTML = '<div class="empty">No evaluated expressions yet.</div>';
        return;
      }

      const fragments = items.map((item, idx) => {
        const lineNum = Number(item.line || 0);
        const label = 'L' + (lineNum + 1) + ': ' + (item.expression || '');
        const badgeText = item.unit ? item.kind + ' · ' + item.unit : item.kind;
        let bodyHtml = '';

        if (item.kind === 'plot' && item.svg) {
          bodyHtml =
            '<div class="plot-wrap">' + item.svg + '</div>' +
            '<div class="plot-actions"><button class="save-btn" data-save-idx="' + idx + '">Save SVG</button></div>';
        } else if (item.kind === 'matrix' && Array.isArray(item.matrixRows)) {
          const rowsHtml = item.matrixRows
            .map((row) => '<tr>' + row.map((cell) => '<td>' + escapeHtml(cell) + '</td>').join('') + '</tr>')
            .join('');
          bodyHtml = '<table class="matrix"><tbody>' + rowsHtml + '</tbody></table>';
        } else if (item.kind === 'error') {
          bodyHtml = '<div class="error-text">' + escapeHtml(item.text || '') + '</div>';
        } else {
          const prefix = item.bindingName ? escapeHtml(item.bindingName) + ' = ' : '';
          bodyHtml = '<div class="value">' + prefix + escapeHtml(item.text || '') + '</div>';
        }

        const cardCls = item.kind === 'error' ? 'card error' : 'card';
        return (
          '<section class="' + cardCls + '">' +
            '<div class="card-head">' +
              '<button class="expr-btn" data-reveal-line="' + lineNum + '">' + escapeHtml(label) + '</button>' +
              '<span class="badge">' + escapeHtml(badgeText) + '</span>' +
            '</div>' +
            bodyHtml +
          '</section>'
        );
      });

      root.innerHTML = fragments.join('');

      root.querySelectorAll('[data-reveal-line]').forEach((btn) => {
        btn.addEventListener('click', () => {
          vscode.postMessage({ type: 'revealLine', line: Number(btn.getAttribute('data-reveal-line')) });
        });
      });

      root.querySelectorAll('[data-save-idx]').forEach((btn) => {
        btn.addEventListener('click', () => {
          const item = items[Number(btn.getAttribute('data-save-idx'))];
          if (item && item.svg) {
            const base = (item.bindingName || 'plot').replace(/[^A-Za-z0-9_-]/g, '_');
            vscode.postMessage({ type: 'saveSvg', svg: item.svg, defaultName: base + '.svg' });
          }
        });
      });
    }

    window.addEventListener('message', (event) => {
      const msg = event.data;
      if (msg && msg.type === 'update') {
        renderItems(msg.items, msg.title);
      }
    });
  </script>
</body>
</html>`;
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
    const parsedUri = vscode.Uri.parse(uriStr);
    const title = path.basename(parsedUri.fsPath || uriStr);
    previewPanel.title = `Calc Preview: ${title}`;
    previewPanel.webview.postMessage({
      type: 'update',
      title,
      items: res && Array.isArray(res.items) ? res.items : [],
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
    });
    previewPanel.webview.onDidReceiveMessage(async (msg) => {
      if (!msg) {
        return;
      }
      if (msg.type === 'revealLine' && previewUri) {
        try {
          const targetUri = vscode.Uri.parse(previewUri);
          const doc = await vscode.workspace.openTextDocument(targetUri);
          const shown = await vscode.window.showTextDocument(doc, vscode.ViewColumn.One, false);
          const line = Math.max(0, Math.min(Number(msg.line || 0), Math.max(0, doc.lineCount - 1)));
          const pos = new vscode.Position(line, 0);
          shown.selection = new vscode.Selection(pos, pos);
          shown.revealRange(new vscode.Range(pos, pos), vscode.TextEditorRevealType.InCenter);
        } catch (err) {
          outputChannel.appendLine(`Failed to reveal line: ${err.message}`);
        }
      } else if (msg.type === 'saveSvg' && typeof msg.svg === 'string') {
        try {
          const baseDir = previewUri ? path.dirname(vscode.Uri.parse(previewUri).fsPath) : undefined;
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
  }
  return stopServer();
}

module.exports = { activate, deactivate };
