#!/usr/bin/env bash
# PreToolUse(Bash) hook: stop Claude from committing on main before the call runs.
# Mirrors the .githooks/pre-commit backstop, but gives Claude immediate, in-loop
# feedback. Receives the tool call as JSON on stdin; exit 2 blocks the call.
input="$(cat)"

if command -v jq >/dev/null 2>&1; then
  cmd="$(printf '%s' "$input" | jq -r '.tool_input.command // ""')"
else
  cmd="$input"
fi

# Only care about git commit invocations.
if printf '%s' "$cmd" | grep -qE '\bgit\b[^|&;]*\bcommit\b'; then
  branch="$(git rev-parse --abbrev-ref HEAD 2>/dev/null || echo "")"
  if [ "$branch" = "main" ] || [ "$branch" = "master" ]; then
    echo "Refusing to commit on '$branch'. Development must happen on a feature branch." >&2
    echo "Create one first: git checkout -b feature/<TASK-ID>-description" >&2
    exit 2
  fi
fi
exit 0
