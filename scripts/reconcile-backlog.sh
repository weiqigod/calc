#!/usr/bin/env bash
#
# reconcile-backlog.sh — verify management/ state matches git reality.
#
# Catches the drift that plagued the source project (tasks marked done with no
# link to git; index out of sync with task files). Run in CI, by /status, and in
# the pre-push hook.
#
# Checks:
#   1. Every task file's id appears in backlog.yaml, and vice versa.
#   2. status: done        -> at least one commit references it (Refs: <id>).
#   3. status: in_progress
#      | planned           -> a feature/<id>-* branch exists, or the file names one.
#   4. status value is a known enum.
#
# Exit 0 = consistent (warnings allowed), 1 = drift detected.

set -uo pipefail
cd "$(dirname "$0")/.."

TASK_DIR="management/tasks"
BACKLOG="management/backlog.yaml"
errors=0
warns=0

err()  { echo "ERROR $*" >&2; errors=$((errors + 1)); }
warn() { echo "WARN  $*"; warns=$((warns + 1)); }

shopt -s nullglob
task_files=("$TASK_DIR"/P[1-5]-[0-9][0-9][0-9].yaml)

if [ ${#task_files[@]} -eq 0 ]; then
  echo "reconcile-backlog: no task files yet — nothing to reconcile."
  exit 0
fi

# Ids known to the backlog index (capabilities + completed).
backlog_ids="$(grep -oE 'P[1-5]-[0-9]{3}' "$BACKLOG" 2>/dev/null | sort -u)"

# All branch names (local + remote), once.
all_branches="$(git branch --all --format='%(refname:short)' 2>/dev/null)"

checked=0
for f in "${task_files[@]}"; do
  checked=$((checked + 1))
  id="$(basename "$f" .yaml)"
  status="$(grep -E '^status:' "$f" | head -1 | sed -E 's/^status:[[:space:]]*//; s/[[:space:]]*$//; s/^"//; s/"$//')"

  # 1. index membership
  if ! grep -q "$id" <<<"$backlog_ids"; then
    err "$id: task file exists but id is not in $BACKLOG"
  fi

  # 4. enum
  case "$status" in
    backlog|planned|in_progress|review|done|blocked) ;;
    *) err "$id: unknown status '$status'"; continue ;;
  esac

  # 2 / 3. git evidence for the claimed status
  case "$status" in
    done)
      # Capture to a variable to avoid a SIGPIPE-under-pipefail false negative:
      # piping git log into grep -q causes SIGPIPE on the git subprocess once
      # grep exits early, and pipefail misreports that as a pipeline failure
      # even when a match was found.
      _refs="$(git log --all --grep="Refs: $id" --oneline 2>/dev/null)"
      if [ -z "$_refs" ]; then
        err "$id: status=done but no commit references 'Refs: $id'"
      fi
      ;;
    in_progress|planned)
      file_branch="$(grep -E '^branch:' "$f" | head -1 | sed -E 's/^branch:[[:space:]]*//; s/[[:space:]]*$//')"
      if ! grep -qE "(^|/)feature/$id(-|$)" <<<"$all_branches" && [ -z "$file_branch" ]; then
        warn "$id: status=$status but no feature/$id-* branch and no branch: field"
      fi
      ;;
  esac
done

# 1 (reverse). Every backlog id should have a task file.
while read -r bid; do
  [ -z "$bid" ] && continue
  if [ ! -f "$TASK_DIR/$bid.yaml" ]; then
    err "$bid: referenced in $BACKLOG but no $TASK_DIR/$bid.yaml file"
  fi
done <<<"$backlog_ids"

echo ""
if [ "$errors" -ne 0 ]; then
  echo "reconcile-backlog: FAIL — $errors error(s), $warns warning(s) across $checked task(s)." >&2
  exit 1
fi
echo "reconcile-backlog: OK — $checked task(s) consistent with git, $warns warning(s)."
exit 0
