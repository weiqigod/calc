#!/usr/bin/env bash
# PostToolUse(Write|Edit) hook: validate a task YAML the instant it's written, so
# a malformed or invalid-status task can't sit in the tree. Receives the tool
# call as JSON on stdin; exit 2 surfaces the validation error back to Claude.
input="$(cat)"
root="${CLAUDE_PROJECT_DIR:-$(git rev-parse --show-toplevel 2>/dev/null)}"

if command -v jq >/dev/null 2>&1; then
  file="$(printf '%s' "$input" | jq -r '.tool_input.file_path // ""')"
else
  file="$(printf '%s' "$input" | grep -oE '"file_path"[^,}]*' | head -1)"
fi

case "$file" in
  *management/tasks/*.yaml)
    command -v python3 >/dev/null 2>&1 || exit 0
    if ! out="$(python3 "$root/scripts/validate-tasks.py" "$file" 2>&1)"; then
      echo "Task validation failed for $file:" >&2
      echo "$out" >&2
      exit 2
    fi
    ;;
esac
exit 0
