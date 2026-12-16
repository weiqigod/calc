#!/usr/bin/env bash
#
# smoke/run.sh — fast end-to-end sanity check of the real calc binary.
#
# This is the "can a human use it in under a minute?" test from
# docs/DEVELOPMENT_PHILOSOPHY.md. It grows with the tool: each slice that adds a
# user-facing capability adds a smoke assertion here.
#
# Until the CLI project exists (harness-only bootstrap), this exits 0 with a
# notice.

set -euo pipefail
cd "$(dirname "$0")/.."

CLI_PROJECT="src/Calc.Cli"

if [ ! -d "${CLI_PROJECT}" ]; then
  echo "smoke: ${CLI_PROJECT} does not exist yet — skipping (harness-only bootstrap)."
  exit 0
fi

run() { dotnet run --project "${CLI_PROJECT}" --no-build -- "$@"; }

fail=0
check() {
  local desc="$1" expected="$2" actual="$3"
  if [ "${actual}" = "${expected}" ]; then
    echo "ok   - ${desc}"
  else
    echo "FAIL - ${desc}: expected [${expected}], got [${actual}]"
    fail=1
  fi
}

# Build once so --no-build runs are fast.
dotnet build "${CLI_PROJECT}" >/dev/null

# --- assertions (extend as slices land) ---
check "arithmetic: 2 + 2"        "4"   "$(run -e '2 + 2' | tr -d '[:space:]')"
check "precedence: 2 * 3 + 1"    "7"   "$(run -e '2 * 3 + 1' | tr -d '[:space:]')"
check "separators: 1+1; 2+2; 3+3" "2 4 6" "$(run -e '1 + 1; 2 + 2; 3 + 3' | tr -d '\r' | tr '\n' ' ' | sed 's/ *$//')"
check "ans: 2 + 3; ans * 10"     "5 50" "$(run -e '2 + 3; ans * 10' | tr -d '\r' | tr '\n' ' ' | sed 's/ *$//')"

# P1-018: user-defined functions
check "function: let f x y = x + y; f 2 3" "5" "$(run -e 'let f x y = x + y; f 2 3' | tr -d '[:space:]')"
check "function: let area r = pi * r^2; area 5" "78.5398163397" "$(run -e 'let area r = pi * r^2; area 5' | tr -d '[:space:]')"

# P1-022: --repl piped sessions
check "repl: piped 2+3 then ans*10 contains 50" "true" \
  "$(printf '2 + 3\nans * 10\n' | dotnet run --project "${CLI_PROJECT}" --no-build -- --repl | grep -q '50' && echo 'true' || echo 'false')"
check "repl: let binding persists across lines" "true" \
  "$(printf 'let x = 5\nx ^ 2\n' | dotnet run --project "${CLI_PROJECT}" --no-build -- --repl | grep -q '25' && echo 'true' || echo 'false')"

# P1-027: piped stdin as a script
check "stdin: echo sqrt(144) | calc" "12" \
  "$(echo 'sqrt(144)' | dotnet run --project "${CLI_PROJECT}" --no-build | tr -d '[:space:]')"
check "stdin: multi-line let then x^2" "25" \
  "$(printf 'let x = 5\nx^2\n' | dotnet run --project "${CLI_PROJECT}" --no-build | tr -d '[:space:]')"

# P1-008: logical operators with short-circuit
check "logical: true && false"   "false" "$(run -e 'true && false' | tr -d '[:space:]')"
check "logical: !(3 > 5)"        "true"  "$(run -e '!(3 > 5)' | tr -d '[:space:]')"
check "logical: short-circuit avoids 1/0" "false" \
  "$(run -e 'false && (1 / 0 == 0)' | tr -d '[:space:]')"

# P1-023: REPL multiline continuation
check "repl: multiline let f x = body; f 5 prints 10" "true" \
  "$(printf 'let f x =\n    x * 2\n\nf 5\n' | dotnet run --project "${CLI_PROJECT}" --no-build -- --repl | grep -q '10' && echo 'true' || echo 'false')"
check "repl: unclosed paren (1 +\\n2) prints 3" "true" \
  "$(printf '(1 +\n2)\n' | dotnet run --project "${CLI_PROJECT}" --no-build -- --repl | grep -q '3' && echo 'true' || echo 'false')"

# P1-031: multiline body immediately followed by a call, no blank line
check "repl: multiline body immediately followed by call (no blank line) prints 7" "true" \
  "$(printf 'let f x =\n    let y = x*2\n    y+1\nf 3\n' | dotnet run --project "${CLI_PROJECT}" --no-build -- --repl | grep -q '7' && echo 'true' || echo 'false')"

# P1-014: complex numbers
check "complex: 3+4i"             "3+4i"  "$(run -e '3+4i' | tr -d '[:space:]')"
check "complex: abs (3+4i)"       "5"     "$(run -e 'abs (3+4i)' | tr -d '[:space:]')"
check "complex: (-1) ^ 0.5"       "0+1i"  "$(run -e '(-1) ^ 0.5' | tr -d '[:space:]')"
check "complex: sqrt -1"          "0+1i"  "$(run -e 'sqrt -1' | tr -d '[:space:]')"
check "complex: 4 ^ 0.5 fixed"    "2"     "$(run -e '4 ^ 0.5' | tr -d '[:space:]')"

# P1-026: :load in the REPL
check "repl: :load testdata/physics.calc then h 2 prints 19.6133" "true" \
  "$(printf ':load testdata/physics.calc\nh 2\n:quit\n' | dotnet run --project "${CLI_PROJECT}" --no-build -- --repl | grep -q '19.6133' && echo 'true' || echo 'false')"

find_python() {
  for py in python3 python; do
    if command -v "$py" >/dev/null 2>&1 && "$py" --version >/dev/null 2>&1; then
      echo "$py"
      return 0
    fi
  done
  return 1
}

# VS Code TextMate grammar freshness check
if [ -f ./scripts/gen-vscode-grammar.py ] && PYTHON="$(find_python)"; then
  if grammar_summary="$("$PYTHON" ./scripts/gen-vscode-grammar.py --check 2>&1)"; then
    echo "ok   - vscode grammar: ${grammar_summary}"
  else
    echo "FAIL - vscode grammar: ${grammar_summary}"
    fail=1
  fi
fi

# Full Phases 1-5 dogfood showcase (units, complex, collections, linalg, data, REPL, config, diagnostics)
if [ -f ./scripts/demo.sh ]; then
  if demo_summary="$(bash ./scripts/demo.sh --no-build --check 2>&1 | tail -n 1)"; then
    echo "ok   - showcase: ${demo_summary}"
  else
    echo "FAIL - showcase: ${demo_summary}"
    fail=1
  fi
fi

if [ "${fail}" -ne 0 ]; then
  echo "smoke: FAIL"
  exit 1
fi
echo "smoke: PASS"
