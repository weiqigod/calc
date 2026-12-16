#!/usr/bin/env node
// PreToolUse(Bash) hook: stop the agent from committing on main/master.
// Cross-platform (macOS, Linux, Windows) replacement for git-guard.sh.
// Receives the tool call payload as JSON on stdin; exits 2 to block the call.
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';

const raw = fs.readFileSync(0, 'utf8');
let cmd = raw;
try {
  const data = JSON.parse(raw);
  if (data && typeof data.tool_input?.command === 'string') {
    cmd = data.tool_input.command;
  }
} catch {
  // Fall back to raw stdin text.
}

if (/\bgit\b[^|&;]*\bcommit\b/.test(cmd)) {
  let branch = '';
  try {
    branch = execFileSync('git', ['rev-parse', '--abbrev-ref', 'HEAD'], {
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore'],
    }).trim();
  } catch {
    branch = '';
  }

  if (branch === 'main' || branch === 'master') {
    process.stderr.write(
      `Refusing to commit on '${branch}'. Development must happen on a feature branch.\n` +
        'Create one first: git checkout -b feature/<TASK-ID>-description\n',
    );
    process.exit(2);
  }
}

process.exit(0);
