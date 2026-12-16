import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const { LspClient } = require('../lspClient.js');

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const EXT_DIR = path.resolve(__dirname, '..');
const REPO_ROOT = path.resolve(EXT_DIR, '..', '..');

function findCalcCommand() {
  if (process.env.CALC_BIN && fs.existsSync(process.env.CALC_BIN)) {
    const bin = process.env.CALC_BIN;
    return bin.endsWith('.dll')
      ? { command: 'dotnet', args: ['exec', bin, '--lsp'] }
      : { command: bin, args: ['--lsp'] };
  }

  const candidates = [
    path.join(REPO_ROOT, 'dist', 'osx-arm64', 'calc'),
    path.join(REPO_ROOT, 'dist', 'linux-x64', 'calc'),
    path.join(REPO_ROOT, 'dist', 'win-x64', 'calc.exe'),
  ];
  for (const bin of candidates) {
    if (fs.existsSync(bin)) {
      return { command: bin, args: ['--lsp'] };
    }
  }

  const debugDll = path.join(REPO_ROOT, 'src', 'Calc.Cli', 'bin', 'Debug', 'net11.0', 'calc.dll');
  if (fs.existsSync(debugDll)) {
    return { command: 'dotnet', args: ['exec', debugDll, '--lsp'] };
  }

  const releaseDll = path.join(REPO_ROOT, 'src', 'Calc.Cli', 'bin', 'Release', 'net11.0', 'calc.dll');
  if (fs.existsSync(releaseDll)) {
    return { command: 'dotnet', args: ['exec', releaseDll, '--lsp'] };
  }

  throw new Error('Could not find built calc binary or calc.dll. Run `dotnet build` first.');
}

test('all extension JSON files parse cleanly and declare expected contributions', () => {
  const pkg = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'package.json'), 'utf8'));
  const langCfg = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'language-configuration.json'), 'utf8'));
  const grammar = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'syntaxes', 'calc.tmLanguage.json'), 'utf8'));
  const mdInj = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'syntaxes', 'calc.markdown.injection.json'), 'utf8'));
  const snippets = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'snippets', 'calc.json'), 'utf8'));

  assert.equal(pkg.contributes.languages[0].id, 'calc');
  assert.deepEqual(pkg.contributes.languages[0].extensions, ['.calc']);
  assert.ok(pkg.contributes.commands.some((c) => c.command === 'calc.openPreview'));
  assert.ok(pkg.contributes.commands.some((c) => c.command === 'calc.openInBrowser'));
  assert.ok(pkg.contributes.commands.some((c) => c.command === 'calc.exportHtml'));
  assert.ok(pkg.contributes.commands.some((c) => c.command === 'calc.exportMarkdown'));
  assert.ok(pkg.contributes.menus['editor/title'].some((m) => m.command === 'calc.openPreview'));
  assert.equal(langCfg.comments.lineComment, '#');
  assert.equal(grammar.scopeName, 'source.calc');
  assert.equal(mdInj.scopeName, 'markdown.calc.codeblock');
  assert.ok(Object.keys(snippets).length >= 8);

  const extSrc = fs.readFileSync(path.join(EXT_DIR, 'extension.js'), 'utf8');
  assert.ok(extSrc.includes("default-src 'none'; style-src 'unsafe-inline'; script-src 'nonce-"));
  assert.ok(!extSrc.includes('onclick='));
  for (const cmd of ['calc.openPreview', 'calc.openInBrowser', 'calc.exportHtml', 'calc.exportMarkdown']) {
    assert.ok(extSrc.includes(`'${cmd}'`), `Expected extension.js to register ${cmd}`);
  }
});

test('TextMate grammar regexes match key calc constructs from showcase scripts', () => {
  const grammar = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'syntaxes', 'calc.tmLanguage.json'), 'utf8'));
  const repo = grammar.repository;

  const pragmaRe = new RegExp(repo.pragma.match);
  assert.ok(pragmaRe.test('#!calc lang=1.0'));

  const unitDeclRe = new RegExp(repo.declarations.patterns[0].match);
  assert.ok(unitDeclRe.test('unit fortnight = 14 day'));

  const fnDeclRe = new RegExp(repo.declarations.patterns[1].match);
  assert.ok(fnDeclRe.test('let fib n ='));

  const varDeclRe = new RegExp(repo.declarations.patterns[2].match);
  assert.ok(varDeclRe.test('let g = 9.80665 m/s^2'));

  const convRe = new RegExp(repo['unit-forms'].patterns[0].match);
  assert.ok(convRe.test('v => m/s'));
  assert.ok(convRe.test('250 µs => ms'));

  const numUnitRe = new RegExp(repo['numbers-with-units'].match);
  assert.ok(numUnitRe.test('9.80665 m/s^2'));
  assert.ok(numUnitRe.test('250 µs'));
  assert.ok(numUnitRe.test('20 degC'));
  assert.ok(numUnitRe.test('500 mL'));

  const complexRe = new RegExp(repo.numbers.patterns[0].match);
  assert.ok(complexRe.test('3+4i'));
  assert.ok(complexRe.test('5i'));

  const builtinsRe = new RegExp(repo.builtins.match);
  for (const fn of ['sqrt', 'linspace', 'nansum', 'solve', 'map', 'sortBy', 'toFahrenheit', 'plot', 'plotXY', 'hist', 'plotMulti', 'semilogx', 'loglog', 'bode', 'saveSvg']) {
    assert.ok(builtinsRe.test(fn), `Expected builtin regex to match ${fn}`);
  }
});

test('LspClient speaks JSON-RPC 2.0 to real calc --lsp binary end-to-end', async () => {
  const { command, args } = findCalcCommand();
  const notifications = [];

  const client = new LspClient({
    command,
    args,
    onNotification: (method, params) => notifications.push({ method, params }),
  });

  try {
    const initResult = await client.start({
      inlineResults: true,
      evalTimeoutMs: 500,
      evaluateLoads: 'cached',
    });

    assert.equal(initResult.serverInfo.name, 'calc-lsp');
    assert.equal(initResult.capabilities.hoverProvider, true);
    assert.equal(initResult.capabilities.inlayHintProvider, true);

    // Open real showcase chapter 2 (units & physics)
    const physicsPath = path.join(REPO_ROOT, 'sample', 'showcase', '02_units_and_physics.calc');
    const physicsUri = pathToFileURL(physicsPath).toString();
    const physicsText = fs.readFileSync(physicsPath, 'utf8');

    client.notify('textDocument/didOpen', {
      textDocument: {
        uri: physicsUri,
        languageId: 'calc',
        version: 1,
        text: physicsText,
      },
    });

    const tokens = await client.request('textDocument/semanticTokens/full', {
      textDocument: { uri: physicsUri },
    });
    assert.ok(Array.isArray(tokens.data) && tokens.data.length > 50);

    const symbols = await client.request('textDocument/documentSymbol', {
      textDocument: { uri: physicsUri },
    });
    assert.ok(symbols.some((s) => s.name === 'g'));
    assert.ok(symbols.some((s) => s.name === 'fortnight'));

    const hints = await client.request('textDocument/inlayHint', {
      textDocument: { uri: physicsUri },
      range: { start: { line: 0, character: 0 }, end: { line: 60, character: 0 } },
    });
    assert.ok(hints.some((h) => h.label.includes('468.75 kJ')));

    // Verify zero errors on the clean showcase script
    const physicsDiag = notifications.find(
      (n) => n.method === 'textDocument/publishDiagnostics' && n.params.uri === physicsUri,
    );
    assert.ok(physicsDiag);
    assert.equal(physicsDiag.params.diagnostics.length, 0);

    // Verify hover on `ke` (`round (ke => kJ) 2` on line 20, 0-based)
    const hover = await client.request('textDocument/hover', {
      textDocument: { uri: physicsUri },
      position: { line: 20, character: 8 },
    });
    assert.ok(hover && hover.contents.value.includes('kg*km^2/h^2'));

    // Verify didChange with typo produces Quick Fix code action
    const scratchUri = 'file:///tmp/vscode_lsp_scratch.calc';
    client.notify('textDocument/didOpen', {
      textDocument: {
        uri: scratchUri,
        languageId: 'calc',
        version: 1,
        text: 'sqtr 9\n',
      },
    });

    const actions = await client.request('textDocument/codeAction', {
      textDocument: { uri: scratchUri },
      range: { start: { line: 0, character: 0 }, end: { line: 0, character: 4 } },
      context: { diagnostics: [] },
    });
    assert.equal(actions.length, 1);
    assert.ok(actions[0].title.includes('sqrt'));

    // Verify calc/preview JSON-RPC returns rich notebook HTML/Markdown/CSS alongside items
    const previewUri = 'file:///tmp/vscode_lsp_preview.calc';
    client.notify('textDocument/didOpen', {
      textDocument: {
        uri: previewUri,
        languageId: 'calc',
        version: 1,
        text: '# @title Live Preview Demo\n# ## Wave & Matrix\nlet M = [1, 2; 3, 4]\nplot (x -> sin x) 0 tau\n',
      },
    });

    const preview = await client.request('calc/preview', {
      textDocument: { uri: previewUri },
    });
    assert.equal(preview.uri, previewUri);
    assert.equal(preview.title, 'Live Preview Demo');
    assert.equal(preview.cellCount, 2);
    assert.ok(typeof preview.bodyHtml === 'string' && preview.bodyHtml.includes('<math'));
    assert.ok(preview.bodyHtml.includes('<h2>Wave &amp; Matrix</h2>'));
    assert.ok(preview.bodyHtml.includes('<svg'));
    assert.ok(typeof preview.stylesheet === 'string' && preview.stylesheet.includes('.calc-notebook'));
    assert.ok(typeof preview.standaloneHtml === 'string' && preview.standaloneHtml.startsWith('<!DOCTYPE html>'));
    assert.ok(typeof preview.markdown === 'string' && preview.markdown.includes('$$'));
    assert.equal(preview.items.length, 2);
    assert.equal(preview.items[0].kind, 'matrix');
    assert.equal(preview.items[0].matrixRows.length, 2);
    assert.equal(preview.items[1].kind, 'plot');
    assert.ok(preview.items[1].svg.includes('<svg'));
  } finally {
    await client.stop();
  }
});
