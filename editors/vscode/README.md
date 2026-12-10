# Calc for Visual Studio Code

Syntax highlighting, live inline evaluation, unit-aware diagnostics, hover, context-aware completions, and navigation for `.calc` files and Markdown ` ```calc ` code blocks.

## Features

- **TextMate Grammar (`syntaxes/calc.tmLanguage.json`)**: Zero-dependency instant highlighting for `.calc` scripts and ` ```calc ` fenced blocks in Markdown — generated directly from `Calc.Core` so built-ins, constants, and units never drift.
- **Semantic Highlighting (`calc --lsp`)**: Powered by the real `Calc.Core` parser and `UnitRegistry`, accurately distinguishing physical units (`500 g`, `9.8 m/s^2`, custom `unit fortnight`) from shadowed variables (`let g = 9.80665 m/s^2`) and user functions from variables.
- **Live Inline Results (Inlay Hints)**: Soulver-style `# => 468.75 kJ` results displayed at the end of expressions and `let` bindings, guarded by a configurable timeout (`calc.lsp.evalTimeoutMs`).
- **Diagnostics & Quick Fixes**: Real-time parse, undefined-name, arity, and dimensional/unit-mismatch squigglies, plus one-click Quick Fixes for Levenshtein did-you-mean suggestions.
- **Hover, Completions, Definition, Outline**:
  - Hover variables to inspect live values and SI dimensions (`[L^2 · M · T^-2]`), hover built-ins for signatures & docs, hover units for scale factors & dimensions.
  - Context-aware unit completions after numbers, `=>`, and `withUnit`.
  - Go to Definition (`F12`) and Document Symbols (`Cmd+Shift+O`) for `let` bindings, functions, and `unit` definitions.
- **Terminal Actions**: Editor title buttons to run the active file (`calc --show-expr -f ...`) or watch it live in the REPL (`:watch`).

## Local Installation (Zero Dependencies)

No `npm install` or build step is required.

1. Build `calc` (or publish the fast NativeAOT binary):
   ```bash
   ./scripts/publish.sh
   # Binary at dist/<rid>/calc (e.g. dist/osx-arm64/calc)
   ```
2. Symlink this extension into your VS Code extensions folder:
   ```bash
   ln -s "$(pwd)/editors/vscode" "$HOME/.vscode/extensions/calc-language"
   ```
3. Reload VS Code (`Developer: Reload Window`).
4. If `calc` is not on your `PATH`, set `"calc.executablePath"` in VS Code settings to the full path of the `calc` binary (e.g. `"/path/to/calc/dist/osx-arm64/calc"`).

If `calc` is not installed yet, the extension degrades gracefully to Layer 1 (TextMate syntax highlighting, Markdown fence highlighting, snippets, and language configuration).

## Using `calc --lsp` in Other Editors

Because `calc --lsp` speaks standard LSP 3.17 over stdin/stdout, it also works in Neovim (`vim.lsp.start({ cmd = { 'calc', '--lsp' } })`), Helix, and Zed.

## Keeping the Grammar Synced & Running Tests

```bash
python3 scripts/gen-vscode-grammar.py --check
node --test editors/vscode/test/extension.test.mjs
```
