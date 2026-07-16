#!/usr/bin/env bash
# Direct, machine-sensitive acceptance measurements for calc-unified-spec.md §18.
# Not part of default CI: run explicitly and record the environment with the results.
set -euo pipefail
cd "$(dirname "$0")/.."

STARTUP_TARGET_S="${CALC_SPEC_STARTUP_TARGET_S:-0.060}"
TRIVIAL_TARGET_MS="${CALC_SPEC_TRIVIAL_TARGET_MS:-1.0}"
TRIVIAL_CASES="${CALC_SPEC_TRIVIAL_CASES:-10000}"

WORK="$(mktemp -d "${TMPDIR:-/tmp}/calc_spec_perf.XXXXXX")"
trap 'rm -rf "${WORK}"' EXIT
./scripts/publish.sh "${CALC_SPEC_RID:-}" "${WORK}/publish" >/dev/null
RUN=("${WORK}/publish/calc")
awk -v n="${TRIVIAL_CASES}" 'BEGIN { for (i = 0; i < n; i++) print "1 + 1" }' \
  > "${WORK}/trivial.calc"

measure() {
  local repetitions="$1"
  shift
  local best_real=999999 peak_rss_kb=0 output real rss_kb bsd=0
  /usr/bin/time -l true >/dev/null 2>&1 && bsd=1

  for _ in $(seq 1 "${repetitions}"); do
    if [ "${bsd}" -eq 1 ]; then
      output=$( { /usr/bin/time -l "$@" >/dev/null; } 2>&1 )
      real=$(awk '/ real /{print $1}' <<<"${output}" | tail -1)
      rss_kb=$(( $(awk '/maximum resident set size/{print $1}' <<<"${output}" | tail -1) / 1024 ))
    else
      output=$( { /usr/bin/time -f '%e %M' "$@" >/dev/null; } 2>&1 )
      real=$(awk 'END{print $1}' <<<"${output}")
      rss_kb=$(awk 'END{print $2}' <<<"${output}")
    fi

    if awk "BEGIN { exit !(${real} < ${best_real}) }"; then best_real="${real}"; fi
    if [ "${rss_kb}" -gt "${peak_rss_kb}" ]; then peak_rss_kb="${rss_kb}"; fi
  done

  MEASURE_REAL="${best_real}"
  MEASURE_RSS_MB=$(awk -v kb="${peak_rss_kb}" 'BEGIN { printf "%.1f", kb / 1024 }')
}

echo "spec-performance: environment"
echo "  timestamp_utc=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
echo "  os=$(uname -sr)"
echo "  architecture=$(uname -m)"
echo "  dotnet=$(dotnet --version)"
echo "  build=Release-NativeAOT"

measure 10 "${RUN[@]}" -e "1"
startup_real="${MEASURE_REAL}"
startup_rss="${MEASURE_RSS_MB}"

measure 3 "${RUN[@]}" -f "${WORK}/trivial.calc"
trivial_total="${MEASURE_REAL}"
trivial_ms=$(awk \
  -v total="${trivial_total}" -v startup="${startup_real}" -v n="${TRIVIAL_CASES}" \
  'BEGIN { adjusted = total - startup; if (adjusted < 0) adjusted = 0; printf "%.6f", adjusted * 1000 / n }')

measure 1 "${RUN[@]}" --float64 -e "sum(flatten(transpose(identity(1000))))"
matrix_real="${MEASURE_REAL}"
matrix_rss="${MEASURE_RSS_MB}"

echo "spec-performance: results"
printf "  startup_s=%s target_s=%s peak_rss_mb=%s\n" \
  "${startup_real}" "${STARTUP_TARGET_S}" "${startup_rss}"
printf "  trivial_eval_ms=%s target_ms=%s cases=%s batch_s=%s\n" \
  "${trivial_ms}" "${TRIVIAL_TARGET_MS}" "${TRIVIAL_CASES}" "${trivial_total}"
printf "  matrix_1000_float64_s=%s peak_rss_mb=%s status=completed\n" \
  "${matrix_real}" "${matrix_rss}"

fail=0
if ! awk "BEGIN { exit !(${startup_real} < ${STARTUP_TARGET_S}) }"; then
  echo "spec-performance: FAIL startup target" >&2
  fail=1
fi
if ! awk "BEGIN { exit !(${trivial_ms} < ${TRIVIAL_TARGET_MS}) }"; then
  echo "spec-performance: FAIL trivial-evaluation target" >&2
  fail=1
fi
if [ "${fail}" -ne 0 ]; then exit 1; fi
echo "spec-performance: PASS"
