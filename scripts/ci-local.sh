#!/usr/bin/env bash
#
# ci-local.sh — the authoritative local quality gate for calc.
#
# Mirrors what CI runs. /review (pre-audit) and /verify both call this. Run it
# yourself before pushing to avoid a CI round-trip.
#
# Steps: build (warnings as errors) -> test -> coverage -> format check -> smoke.
# Each step prints a "=== <name> ===" heading so a failing step is easy to spot.
#
# Until the .NET solution exists (harness-only bootstrap), this exits 0 with a
# notice — there is nothing to gate yet.

set -euo pipefail
cd "$(dirname "$0")/.."

COVERAGE_MIN=80

have_solution() {
  ls ./*.sln >/dev/null 2>&1 || find src -name '*.csproj' 2>/dev/null | grep -q .
}

# --- state-integrity validators (always run; fast; no .NET needed) ---
echo "=== validate tasks ==="
if command -v python3 >/dev/null 2>&1; then
  python3 scripts/validate-tasks.py
else
  echo "python3 not found — skipping task validation"
fi

echo "=== reconcile backlog ==="
bash scripts/reconcile-backlog.sh

echo "=== golden corpus fresh ==="
if command -v python3 >/dev/null 2>&1; then
  python3 scripts/gen-golden.py --check
else
  echo "python3 not found — skipping golden freshness check"
fi

if ! have_solution; then
  echo "=== ci-local: no .NET solution yet ==="
  echo "No *.sln or src/**/*.csproj found. Nothing to build."
  echo "The first task (P1-001) scaffolds the solution; this gate activates then."
  exit 0
fi

echo "=== build ==="
dotnet build -warnaserror

echo "=== test ==="
dotnet test --no-build --logger "console;verbosity=minimal"

echo "=== coverage ==="
# coverlet collector emits a cobertura file under TestResults/. We surface the
# line rate; threshold enforcement is best-effort here and authoritative in CI.
dotnet test --no-build --collect:"XPlat Code Coverage" --results-directory ./TestResults >/dev/null 2>&1 || true
cov_file="$(find ./TestResults -name 'coverage.cobertura.xml' 2>/dev/null | head -1 || true)"
if [ -n "${cov_file}" ]; then
  rate="$(grep -o 'line-rate="[0-9.]*"' "${cov_file}" | head -1 | grep -o '[0-9.]*' || echo 0)"
  pct="$(awk "BEGIN { printf \"%.1f\", ${rate} * 100 }")"
  echo "line coverage: ${pct}% (min ${COVERAGE_MIN}%)"
  if awk "BEGIN { exit !(${pct} < ${COVERAGE_MIN}) }"; then
    echo "FAIL: coverage ${pct}% is below ${COVERAGE_MIN}%"
    exit 1
  fi
else
  echo "WARN: no coverage report found (coverlet.collector not installed?)"
fi

echo "=== format ==="
dotnet format --verify-no-changes

echo "=== smoke ==="
if [ -x ./smoke/run.sh ]; then
  ./smoke/run.sh
else
  echo "smoke/run.sh not executable — skipping"
fi

echo "=== ci-local: PASS ==="
