#!/usr/bin/env bash
#
# smoke/perf.sh — performance regression tripwire & Phase 12 scientific benchmark suite.
#
# Unlike smoke/run.sh (functional smoke, wired into ci-local.sh), this is an
# on-demand TRIPWIRE: it runs the real binary against a large CSV and the Phase 12
# scientific workloads (FFT, SVD, Eig, 500x500 solve, 10k-step RK4/ODE, adaptive
# quadrature) and FAILS if wall-time or peak memory blow past deliberately generous
# budgets. It is meant to catch the ~3-10x regression class (e.g. accidental
# per-cell boxing or O(n^2) CSV parsing), NOT to enforce tight numbers.
#
# It is intentionally NOT in the default CI gate (ci-local.sh) so it can never
# become a flaky blocker. Run it by hand after touching the evaluator, the value
# model, linear algebra, or the CSV import path. See docs/PERFORMANCE.md for the
# measured envelope these budgets are derived from.
#
# Override via env if your machine or binary differs:
#   CALC_PERF_BIN              (optional prebuilt binary, e.g. ./dist/osx-arm64/calc)
#   CALC_PERF_ROWS             (default 1000000)
#   CALC_PERF_TIME_BUDGET_S    (default 1.5)
#   CALC_PERF_RSS_BUDGET_MB    (default 400)
#   CALC_PERF_STARTUP_BUDGET_S (default 1.0)
#   CALC_PERF_SCI_BUDGET_S     (default 2.0)
#
set -euo pipefail
cd "$(dirname "$0")/.."

ROWS="${CALC_PERF_ROWS:-1000000}"
TIME_BUDGET_S="${CALC_PERF_TIME_BUDGET_S:-1.5}"
RSS_BUDGET_MB="${CALC_PERF_RSS_BUDGET_MB:-400}"
STARTUP_BUDGET_S="${CALC_PERF_STARTUP_BUDGET_S:-1.0}"
SCI_BUDGET_S="${CALC_PERF_SCI_BUDGET_S:-2.0}"

CLI_PROJECT="src/Calc.Cli"
if [ ! -d "${CLI_PROJECT}" ]; then
  echo "perf: ${CLI_PROJECT} does not exist yet — skipping."
  exit 0
fi

if [ -n "${CALC_PERF_BIN:-}" ]; then
  [ -x "${CALC_PERF_BIN}" ] || { echo "perf: CALC_PERF_BIN=${CALC_PERF_BIN} is not executable" >&2; exit 1; }
  echo "perf: using prebuilt binary ${CALC_PERF_BIN}..."
  RUN=("${CALC_PERF_BIN}")
else
  echo "perf: building Release binary..."
  dotnet build -c Release -v quiet "${CLI_PROJECT}" >/dev/null
  DLL=$(find "${CLI_PROJECT}/bin/Release" -maxdepth 2 -name calc.dll | head -1)
  [ -n "${DLL}" ] || { echo "perf: could not locate calc.dll after build" >&2; exit 1; }
  RUN=(dotnet "${DLL}")
fi

WORK="$(mktemp -d "${TMPDIR:-/tmp}/calc_perf.XXXXXX")"
trap 'rm -rf "${WORK}"' EXIT

cat > "${WORK}/analysis.calc" <<'EOF'
mean voltage_mv
stdev current_ma
max voltage_mv
sum current_ma
median voltage_mv
EOF

echo "perf: generating ${ROWS}-row CSV and dense 100x100 benchmark matrix..."
awk -v n="${ROWS}" 'BEGIN{
  print "time_s,voltage_mv,current_ma";
  for (i = 0; i < n; i++)
    printf "%.3f,%.4f,%.4f\n", i*0.1, 4.9+(i%100)*0.001, 10.0+(i%50)*0.002;
}' > "${WORK}/data.csv"

# Deterministic dense 100x100 general + symmetric matrices (JSON) for SVD and Eig.
awk 'BEGIN{
  n = 100;
  printf "{\"A\":[";
  for (i = 0; i < n; i++) {
    if (i > 0) printf ",";
    printf "[";
    for (j = 0; j < n; j++) {
      if (j > 0) printf ",";
      v = sin((i + 1) * 1.13 + (j + 1) * 0.71) + 0.5 * cos((i + 1) * (j + 1) * 0.03);
      if (i == j) v += 2.0;
      printf "%.6f", v;
    }
    printf "]";
  }
  printf "],\"S\":[";
  for (i = 0; i < n; i++) {
    if (i > 0) printf ",";
    printf "[";
    for (j = 0; j < n; j++) {
      if (j > 0) printf ",";
      a = (i < j ? i : j) + 1;
      b = (i < j ? j : i) + 1;
      v = sin(a * 1.13 + b * 0.71) + 0.5 * cos(a * b * 0.03);
      if (i == j) v += 4.0;
      printf "%.6f", v;
    }
    printf "]";
  }
  printf "]}\n";
}' > "${WORK}/mat100.json"

# measure: runs "$@", sets globals MEAS_REAL (seconds, float) and MEAS_RSS_MB.
# Fails immediately if the command exits non-zero. Portable across BSD/macOS
# (/usr/bin/time -l, RSS in bytes) and GNU time (-f '%e %M', RSS in KB).
# Best of 2 (memory takes max; time takes the faster warm run).
measure() {
  local best_real=999999 best_rss=0 out real rss_kb bsd=0 rc=0
  /usr/bin/time -l true >/dev/null 2>&1 && bsd=1
  for _ in 1 2; do
    if [ "${bsd}" -eq 1 ]; then
      set +e
      out=$( { /usr/bin/time -l "$@" >/dev/null; } 2>&1 )
      rc=$?
      set -e
      if [ "${rc}" -ne 0 ]; then
        echo "perf: command failed (exit ${rc}): $*" >&2
        echo "${out}" >&2
        exit "${rc}"
      fi
      real=$(awk '/ real /{print $1}' <<<"${out}" | tail -1)
      rss_kb=$(( $(awk '/maximum resident set size/{print $1}' <<<"${out}" | tail -1) / 1024 ))
    else
      set +e
      out=$( { /usr/bin/time -f '%e %M' "$@" >/dev/null; } 2>&1 )
      rc=$?
      set -e
      if [ "${rc}" -ne 0 ]; then
        echo "perf: command failed (exit ${rc}): $*" >&2
        echo "${out}" >&2
        exit "${rc}"
      fi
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
    printf "ok   - %-36s %8.2f %s (budget %s)\n" "$1" "$2" "$4" "$3"
  else
    printf "FAIL - %-36s %8.2f %s (budget %s)\n" "$1" "$2" "$4" "$3"
    fail=1
  fi
}

echo
echo "perf: measuring baseline & ${ROWS}-row CSV..."
measure "${RUN[@]}" -e "1"
STARTUP_REAL="${MEAS_REAL}"
STARTUP_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" -f "${WORK}/data.csv" -e "length voltage_mv"
CSV_DEC_LOAD_REAL="${MEAS_REAL}"
CSV_DEC_LOAD_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" --float64 -f "${WORK}/data.csv" -e "length voltage_mv"
CSV_F64_LOAD_REAL="${MEAS_REAL}"
CSV_F64_LOAD_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" -f "${WORK}/data.csv" -f "${WORK}/analysis.calc"
CSV_DEC_STATS_REAL="${MEAS_REAL}"
CSV_DEC_STATS_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" --float64 -f "${WORK}/data.csv" -f "${WORK}/analysis.calc"
CSV_F64_STATS_REAL="${MEAS_REAL}"
CSV_F64_STATS_RSS="${MEAS_RSS_MB}"

echo "perf: measuring Phase 12 scientific suite..."
measure "${RUN[@]}" --float64 -e "randSeed 42; let sig = randNorm 65536 0 1; length (fft sig)"
FFT_REAL="${MEAS_REAL}"
FFT_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" --float64 -f "${WORK}/mat100.json" -e "let r = svd A; length r.s"
SVD_REAL="${MEAS_REAL}"
SVD_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" --float64 -f "${WORK}/mat100.json" -e "let r = eig S; length r.values"
EIG_SYM_REAL="${MEAS_REAL}"
EIG_SYM_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" --float64 -f "${WORK}/mat100.json" -e "let r = eig A; length r.values"
EIG_GEN_REAL="${MEAS_REAL}"
EIG_GEN_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" --float64 -e "randSeed 42; let A = outer (randNorm 500 0 0.05) (randNorm 500 0 0.05) .+ (identity 500 * 10.0); let b = randNorm 500 0 1; length (solve A b)"
SOLVE_REAL="${MEAS_REAL}"
SOLVE_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" --float64 -e "rk4 (t y -> [y[1], -y[0] - 0.1 * y[1]]) 0 [1, 0] 20 10000"
RK4_REAL="${MEAS_REAL}"
RK4_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" --float64 -e "let r = ode (t y -> [y[1], -y[0] - 0.1 * y[1]]) 0 [1, 0] 50; length r.t"
ODE_REAL="${MEAS_REAL}"
ODE_RSS="${MEAS_RSS_MB}"

measure "${RUN[@]}" -e "integrate (x -> exp (-x^2) * cos (20 * x)) 0 10"
INT_REAL="${MEAS_REAL}"
INT_RSS="${MEAS_RSS_MB}"

echo
report "startup time (calc -e 1)"        "${STARTUP_REAL}"       "${STARTUP_BUDGET_S}" "s"
report "csv load (decimal) wall time"    "${CSV_DEC_LOAD_REAL}"  "${TIME_BUDGET_S}"    "s"
report "csv load (decimal) peak memory"  "${CSV_DEC_LOAD_RSS}"   "${RSS_BUDGET_MB}"    "MB"
report "csv load (--float64) wall time"  "${CSV_F64_LOAD_REAL}"  "${TIME_BUDGET_S}"    "s"
report "csv load (--float64) peak mem"   "${CSV_F64_LOAD_RSS}"   "${RSS_BUDGET_MB}"    "MB"
report "csv load+stats wall time"        "${CSV_DEC_STATS_REAL}" "${TIME_BUDGET_S}"    "s"
report "csv load+stats peak memory"      "${CSV_DEC_STATS_RSS}"  "${RSS_BUDGET_MB}"    "MB"
report "csv load+stats (--float64) time" "${CSV_F64_STATS_REAL}" "${TIME_BUDGET_S}"    "s"
report "csv load+stats (--float64) mem"  "${CSV_F64_STATS_RSS}"  "${RSS_BUDGET_MB}"    "MB"
report "fft N=65536 (--float64)"         "${FFT_REAL}"           "${SCI_BUDGET_S}"     "s"
report "svd 100x100 dense (--float64)"   "${SVD_REAL}"           "${SCI_BUDGET_S}"     "s"
report "eig 100x100 sym (--float64)"     "${EIG_SYM_REAL}"       "${SCI_BUDGET_S}"     "s"
report "eig 100x100 gen (--float64)"     "${EIG_GEN_REAL}"       "${SCI_BUDGET_S}"     "s"
report "solve 500x500 (--float64)"       "${SOLVE_REAL}"         "${SCI_BUDGET_S}"     "s"
report "rk4 10k coupled (--float64)"     "${RK4_REAL}"           "${SCI_BUDGET_S}"     "s"
report "ode adaptive RK45 (--float64)"   "${ODE_REAL}"           "${SCI_BUDGET_S}"     "s"
report "integrate osc (decimal)"         "${INT_REAL}"           "${SCI_BUDGET_S}"     "s"

echo
printf "info - peak RSS summary (MB): startup=%s fft=%s svd=%s eig_sym=%s eig_gen=%s solve500=%s rk4=%s ode=%s integrate=%s\n" \
  "${STARTUP_RSS}" "${FFT_RSS}" "${SVD_RSS}" "${EIG_SYM_RSS}" "${EIG_GEN_RSS}" "${SOLVE_RSS}" "${RK4_RSS}" "${ODE_RSS}" "${INT_RSS}"

echo
if [ "${fail}" -ne 0 ]; then
  echo "perf: FAIL — a budget was exceeded. Investigate regression or, if the new"
  echo "      cost is justified, update budgets here and docs/PERFORMANCE.md."
  exit 1
fi
echo "perf: PASS"
