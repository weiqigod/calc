'use strict';

const { spawn } = require('child_process');

/**
 * Minimal, zero-dependency JSON-RPC 2.0 / LSP 3.17 client over stdio.
 * Decoupled from the `vscode` module so it can be tested directly with Node.js.
 */
class LspClient {
  /**
   * @param {object} options
   * @param {string} options.command Executable path (e.g. "calc" or "dotnet")
   * @param {string[]} [options.args] Command arguments (default: ["--lsp"])
   * @param {string} [options.cwd] Working directory
   * @param {(method: string, params: any) => void} [options.onNotification]
   * @param {(line: string) => void} [options.onLog]
   * @param {(code: number | null, signal: string | null) => void} [options.onExit]
   */
  constructor(options) {
    this.command = options.command;
    this.args = options.args || ['--lsp'];
    this.cwd = options.cwd;
    this.onNotification = options.onNotification || (() => {});
    this.onLog = options.onLog || (() => {});
    this.onExit = options.onExit || (() => {});

    this.proc = null;
    this.nextId = 1;
    this.pending = new Map();
    this.buffer = Buffer.alloc(0);
    this.capabilities = null;
    this.isRunning = false;
  }

  /**
   * Spawns the server process and performs the LSP `initialize` / `initialized` handshake.
   * @param {object} [initOptions]
   * @returns {Promise<any>} The `initialize` result payload.
   */
  async start(initOptions = {}) {
    if (this.proc) {
      throw new Error('LSP client is already running');
    }

    this.proc = spawn(this.command, this.args, {
      cwd: this.cwd,
      stdio: ['pipe', 'pipe', 'pipe'],
    });

    const spawnError = new Promise((_, reject) => {
      this.proc.once('error', (err) => {
        this.isRunning = false;
        this.proc = null;
        reject(err);
      });
    });

    this.proc.stdout.on('data', (chunk) => this._onData(chunk));
    this.proc.stderr.on('data', (chunk) => {
      const text = chunk.toString('utf8').trim();
      if (text) {
        this.onLog(`[stderr] ${text}`);
      }
    });

    this.proc.on('exit', (code, signal) => {
      this.isRunning = false;
      this.proc = null;
      for (const [, entry] of this.pending) {
        entry.reject(new Error(`LSP server exited (code=${code}, signal=${signal})`));
      }
      this.pending.clear();
      this.onExit(code, signal);
    });

    this.isRunning = true;

    const initPromise = this.request('initialize', {
      processId: process.pid,
      rootUri: null,
      capabilities: {
        textDocument: {
          hover: { contentFormat: ['markdown', 'plaintext'] },
          completion: { completionItem: { documentationFormat: ['markdown', 'plaintext'] } },
          semanticTokens: { requests: { full: true } },
          inlayHint: {},
          codeAction: {},
        },
      },
      initializationOptions: initOptions,
    });

    const result = await Promise.race([initPromise, spawnError]);
    this.capabilities = result && result.capabilities ? result.capabilities : {};
    this.notify('initialized', {});
    return result;
  }

  /**
   * Sends a JSON-RPC request and resolves with its `result`.
   * @param {string} method
   * @param {any} params
   * @returns {Promise<any>}
   */
  request(method, params) {
    if (!this.proc || !this.proc.stdin || !this.isRunning) {
      return Promise.reject(new Error('LSP server is not running'));
    }

    const id = this.nextId++;
    const message = { jsonrpc: '2.0', id, method, params };
    return new Promise((resolve, reject) => {
      this.pending.set(id, { resolve, reject });
      this._send(message);
    });
  }

  /**
   * Sends a JSON-RPC notification (no response expected).
   * @param {string} method
   * @param {any} params
   */
  notify(method, params) {
    if (!this.proc || !this.proc.stdin || !this.isRunning) {
      return;
    }
    this._send({ jsonrpc: '2.0', method, params });
  }

  /**
   * Cleanly shuts down the server via LSP `shutdown` + `exit`.
   */
  async stop() {
    if (!this.proc) {
      return;
    }

    const proc = this.proc;
    try {
      await Promise.race([
        this.request('shutdown', null),
        new Promise((resolve) => setTimeout(resolve, 1000)),
      ]);
      this.notify('exit', null);
    } catch {
      // Ignore errors during teardown.
    }

    await new Promise((resolve) => {
      const timer = setTimeout(() => {
        try {
          proc.kill();
        } catch {
          // Already exited.
        }
        resolve();
      }, 500);
      proc.once('exit', () => {
        clearTimeout(timer);
        resolve();
      });
    });
  }

  _send(message) {
    const body = Buffer.from(JSON.stringify(message), 'utf8');
    const header = Buffer.from(`Content-Length: ${body.length}\r\n\r\n`, 'ascii');
    this.proc.stdin.write(Buffer.concat([header, body]));
  }

  _onData(chunk) {
    this.buffer = Buffer.concat([this.buffer, chunk]);

    while (true) {
      const headerEnd = this.buffer.indexOf('\r\n\r\n');
      if (headerEnd < 0) {
        return;
      }

      const headerText = this.buffer.slice(0, headerEnd).toString('ascii');
      let contentLength = -1;
      for (const line of headerText.split('\r\n')) {
        const match = /^Content-Length:\s*(\d+)$/i.exec(line.trim());
        if (match) {
          contentLength = parseInt(match[1], 10);
        }
      }

      if (contentLength < 0) {
        // Skip malformed header framing.
        this.buffer = this.buffer.slice(headerEnd + 4);
        continue;
      }

      const bodyStart = headerEnd + 4;
      const messageEnd = bodyStart + contentLength;
      if (this.buffer.length < messageEnd) {
        return;
      }

      const bodyText = this.buffer.slice(bodyStart, messageEnd).toString('utf8');
      this.buffer = this.buffer.slice(messageEnd);

      let parsed;
      try {
        parsed = JSON.parse(bodyText);
      } catch (err) {
        this.onLog(`Failed to parse LSP JSON: ${err.message}`);
        continue;
      }

      if (Object.prototype.hasOwnProperty.call(parsed, 'id') && !parsed.method) {
        const pending = this.pending.get(parsed.id);
        if (pending) {
          this.pending.delete(parsed.id);
          if (parsed.error) {
            pending.reject(new Error(`${parsed.error.message} (${parsed.error.code})`));
          } else {
            pending.resolve(parsed.result);
          }
        }
      } else if (parsed.method) {
        this.onNotification(parsed.method, parsed.params);
      }
    }
  }
}

module.exports = { LspClient };
