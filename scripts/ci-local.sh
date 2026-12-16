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

find_python() {
  for py in python3 python; do
    if command -v "$py" >/dev/null 2>&1 && "$py" --version >/dev/null 2>&1; then
      echo "$py"
      return 0
    fi
  done
  return 1
}

PYTHON="$(find_python || true)"

# --- state-integrity validators (always run; fast; no .NET needed) ---
echo "=== validate tasks ==="
if [ -n "$PYTHON" ]; then
  "$PYTHON" scripts/validate-tasks.py
else
  echo "python not found — skipping task validation"
fi

echo "=== reconcile backlog ==="
bash scripts/reconcile-backlog.sh

echo "=== golden corpus fresh ==="
if [ -n "$PYTHON" ]; then
  "$PYTHON" scripts/gen-golden.py --check
else
  echo "python not found — skipping golden freshness check"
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
# coverlet emits one cobertura file per test project. The integration suite runs
# the binary out-of-process (so its in-process line rate is 0) and the golden
# suite exercises only part of Calc.Core, so we report the highest root line-rate
# across the reports — the unit-test report of Calc.Core. TestResults is cleared
# first so files accumulated across runs can't skew the figure (it is gitignored
# and `find | head -1` would otherwise pick an arbitrary stale report). Threshold
# enforcement is best-effort here.
rm -rf ./TestResults
dotnet test --no-build --collect:"XPlat Code Coverage" --results-directory ./TestResults >/dev/null 2>&1 || true
rate=0
while IFS= read -r cov_file; do
  # The document-level rate is the first line-rate attribute in the file
  # (the <coverage ...> root); -m1 keeps the read off the per-class rates.
  file_rate="$(grep -o -m1 'line-rate="[0-9.]*"' "${cov_file}" | grep -o '[0-9.]*' || echo 0)"
  if awk "BEGIN { exit !(${file_rate} > ${rate}) }"; then
    rate="${file_rate}"
  fi
done < <(find ./TestResults -name 'coverage.cobertura.xml' 2>/dev/null)
if awk "BEGIN { exit !(${rate} > 0) }"; then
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
if [ -f ./smoke/run.sh ]; then
  bash ./smoke/run.sh
else
  echo "smoke/run.sh not found — skipping"
fi

echo "=== ci-local: PASS ==="
