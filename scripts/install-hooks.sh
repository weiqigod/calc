#!/usr/bin/env bash
# Point git at the version-controlled hooks in .githooks/.
# Run once per clone (git config is per-repo and not committed).
set -euo pipefail
cd "$(dirname "$0")/.."
chmod +x .githooks/* scripts/*.sh scripts/*.py 2>/dev/null || true
git config core.hooksPath .githooks
echo "✓ git hooks installed (core.hooksPath = .githooks)"
echo "  pre-commit  → blocks commits to main"
echo "  commit-msg  → enforces conventional commit subjects"
echo "  pre-push    → runs task/backlog/golden validators"
