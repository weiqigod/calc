#!/usr/bin/env bash
#
# smoke/perf.sh — performance regression tripwire.
#
# Unlike smoke/run.sh (functional smoke, wired into ci-local.sh), this is an
# on-demand TRIPWIRE: it runs the real binary against a large CSV and FAILS if
# wall-time or peak memory blow past deliberately generous budgets. It is meant
# to catch the ~3-10x regression class (e.g. an accidental O(n^2) in the CSV
# path, or the value model ballooning), NOT to enforce tight numbers.
#
# It is intentionally NOT in the default CI gate (ci-local.sh) so it can never
# become a flaky blocker. Run it by hand after touching the evaluator, the value
# model, or the CSV import path. See docs/PERFORMANCE.md for the measured
# envelope these budgets are derived from.
#
# Budgets are generous (≈4x measured wall time, ≈2x measured RSS) to absorb
# machine variance and cold caches. Override via env if your machine differs:
#   CALC_PERF_ROWS            (default 1000000)
#   CALC_PERF_TIME_BUDGET_S   (default 1.5)
#   CALC_PERF_RSS_BUDGET_MB   (default 400)
#   CALC_PERF_STARTUP_BUDGET_S(default 1.0)
#
set -euo pipefail
cd "$(dirname "$0")/.."

ROWS="${CALC_PERF_ROWS:-1000000}"
TIME_BUDGET_S="${CALC_PERF_TIME_BUDGET_S:-1.5}"
RSS_BUDGET_MB="${CALC_PERF_RSS_BUDGET_MB:-400}"
STARTUP_BUDGET_S="${CALC_PERF_STARTUP_BUDGET_S:-1.0}"

CLI_PROJECT="src/Calc.Cli"
if [ ! -d "${CLI_PROJECT}" ]; then
  echo "perf: ${CLI_PROJECT} does not exist yet — skipping."
  exit 0
fi

echo "perf: building Release binary..."
dotnet build -c Release -v quiet "${CLI_PROJECT}" >/dev/null
DLL=$(find "${CLI_PROJECT}/bin/Release" -maxdepth 2 -name calc.dll | head -1)
[ -n "${DLL}" ] || { echo "perf: could not locate calc.dll after build" >&2; exit 1; }
RUN=(dotnet "${DLL}")

WORK="$(mktemp -d "${TMPDIR:-/tmp}/calc_perf.XXXXXX")"
trap 'rm -rf "${WORK}"' EXIT

cat > "${WORK}/analysis.calc" <<'EOF'
mean voltage_mv
stdev current_ma
max voltage_mv
sum current_ma
median voltage_mv
EOF

echo "perf: generating ${ROWS}-row CSV..."
awk -v n="${ROWS}" 'BEGIN{
  print "time_s,voltage_mv,current_ma";
  for (i = 0; i < n; i++)
    printf "%.3f,%.4f,%.4f\n", i*0.1, 4.9+(i%100)*0.001, 10.0+(i%50)*0.002;
}' > "${WORK}/data.csv"

# measure: runs "$@", sets globals MEAS_REAL (seconds, float) and MEAS_RSS_MB.
# Portable across BSD/macOS (/usr/bin/time -l, RSS in bytes) and GNU time
# (-f '%e %M', RSS in KB). Best of 2 (memory is stable; time picks the faster).
measure() {
  local best_real=999999 best_rss=0 out real rss_kb bsd=0
  /usr/bin/time -l true >/dev/null 2>&1 && bsd=1
  for _ in 1 2; do
    if [ "${bsd}" -eq 1 ]; then
      out=$( { /usr/bin/time -l "$@" >/dev/null; } 2>&1 )
      real=$(awk '/ real /{print $1}' <<<"${out}" | tail -1)
      rss_kb=$(( $(awk '/maximum resident set size/{print $1}' <<<"${out}" | tail -1) / 1024 ))
    else
      out=$( { /usr/bin/time -f '%e %M' "$@" >/dev/null; } 2>&1 )
      real=$(awk 'END{print $1}' <<<"${out}")
      rss_kb=$(awk 'END{print $2}' <<<"${out}")
    fi
    if awk "BEGIN{exit !(${real} < ${best_real})}"; then best_real="${real}"; fi
    if [ "${rss_kb}" -gt "${best_rss}" ]; then best_rss="${rss_kb}"; fi
  done
  MEAS_REAL="${best_real}"
  MEAS_RSS_MB=$(awk -v k="${best_rss}" 'BEGIN{printf "%.1f", k/1024}')
}

fail=0
report() { # desc  actual  budget  unit
  if awk "BEGIN{exit !($2 <= $3)}"; then
    printf "ok   - %-34s %8.2f %s (budget %s)\n" "$1" "$2" "$4" "$3"
  else
    printf "FAIL - %-34s %8.2f %s (budget %s)\n" "$1" "$2" "$4" "$3"
    fail=1
  fi
}

echo
echo "perf: measuring (rows=${ROWS})..."
measure "${RUN[@]}" -e "1"
STARTUP_REAL="${MEAS_REAL}"
measure "${RUN[@]}" -f "${WORK}/data.csv" -f "${WORK}/analysis.calc"

echo
report "startup time (calc -e 1)"      "${STARTUP_REAL}" "${STARTUP_BUDGET_S}" "s"
report "csv load+stats wall time"      "${MEAS_REAL}"    "${TIME_BUDGET_S}"    "s"
report "csv load+stats peak memory"    "${MEAS_RSS_MB}"  "${RSS_BUDGET_MB}"    "MB"

echo
if [ "${fail}" -ne 0 ]; then
  echo "perf: FAIL — a budget was exceeded. Investigate regression or, if the new"
  echo "      cost is justified, update budgets here and docs/PERFORMANCE.md."
  exit 1
fi
echo "perf: PASS"
