#!/usr/bin/env node
// PostToolUse(Write|Edit) hook: validate a task YAML immediately after edit.
// Cross-platform (macOS, Linux, Windows) replacement for validate-task-edit.sh.
// Receives the tool call payload as JSON on stdin; exits 2 on validation failure.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const raw = fs.readFileSync(0, 'utf8');
let filePath = '';
try {
  const data = JSON.parse(raw);
  const ti = data && data.tool_input;
  if (ti && typeof ti === 'object') {
    if (typeof ti.file_path === 'string' && ti.file_path) {
      filePath = ti.file_path;
    } else if (typeof ti.path === 'string' && ti.path) {
      filePath = ti.path;
    }
  }
} catch {
  // Ignore malformed payload.
}

if (!filePath) {
  process.exit(0);
}

const normalized = filePath.replace(/\\/g, '/');
if (!`/${normalized}`.includes('/management/tasks/') || !normalized.endsWith('.yaml')) {
  process.exit(0);
}

const here = path.dirname(fileURLToPath(import.meta.url));
const root = process.env.CLAUDE_PROJECT_DIR || path.resolve(here, '..', '..');
const validator = path.join(root, 'scripts', 'validate-tasks.py');
if (!fs.existsSync(validator)) {
  process.exit(0);
}

function findPython() {
  const candidates =
    process.platform === 'win32'
      ? [
          ['python', []],
          ['py', ['-3']],
          ['python3', []],
        ]
      : [
          ['python3', []],
          ['python', []],
        ];
  for (const [exe, prefix] of candidates) {
    const probe = spawnSync(exe, [...prefix, '--version'], { stdio: 'ignore' });
    if (!probe.error && probe.status === 0) {
      return [exe, prefix];
    }
  }
  return null;
}

const py = findPython();
if (!py) {
  process.exit(0);
}

const [pyExe, pyPrefix] = py;
const res = spawnSync(pyExe, [...pyPrefix, validator, filePath], {
  encoding: 'utf8',
});

if (res.status !== 0) {
  process.stderr.write(`Task validation failed for ${filePath}:\n`);
  if (res.stdout) process.stderr.write(res.stdout);
  if (res.stderr) process.stderr.write(res.stderr);
  process.exit(2);
}

process.exit(0);
