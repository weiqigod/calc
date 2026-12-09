#!/usr/bin/env bash
#
# perf-bench.sh — characterize calc's CSV-processing performance envelope.
#
# Builds the Release binary, generates synthetic CSVs at several sizes, and times
# a representative "load + statistics" workload. Reports best-of-3 warm runs:
# wall-clock seconds and peak resident set size (MB).
#
# This is CHARACTERIZATION, not a CI gate — see docs/PERFORMANCE.md. Re-run after
# changes to the evaluator, value model, or CSV import path to spot regressions.
#
# Usage:  ./scripts/perf-bench.sh [rows...]
#   e.g.  ./scripts/perf-bench.sh                  # default 1k 10k 100k 1M
#         ./scripts/perf-bench.sh 100000 5000000   # custom sizes
#
# Note: uses /usr/bin/time -l (BSD/macOS). On Linux, adjust the parser in timeit().
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

SIZES=("$@")
[ ${#SIZES[@]} -eq 0 ] && SIZES=(1000 10000 100000 1000000)

echo "### Building Release binary..."
dotnet build -c Release -v quiet src/Calc.Cli >/dev/null
DLL=$(find src/Calc.Cli/bin/Release -maxdepth 2 -name calc.dll | head -1)
[ -n "$DLL" ] || { echo "could not locate calc.dll after build" >&2; exit 1; }
echo "binary: $DLL"
RUN=(dotnet "$DLL")

WORK="$(mktemp -d "${TMPDIR:-/tmp}/calc_bench.XXXXXX")"
trap 'rm -rf "$WORK"' EXIT

# Workload: forces a full parse of all 3 columns + several O(n) passes.
cat > "$WORK/analysis.calc" <<'EOF'
mean voltage_mv
stdev current_ma
max voltage_mv
sum current_ma
median voltage_mv
EOF

gen_csv () { # $1=rows  $2=path
  awk -v n="$1" 'BEGIN{
    print "time_s,voltage_mv,current_ma";
    for (i = 0; i < n; i++)
      printf "%.3f,%.4f,%.4f\n", i*0.1, 4.9+(i%100)*0.001, 10.0+(i%50)*0.002;
  }' > "$2"
}

timeit () { # runs "$@" 3x, prints "real_s  maxrss_mb" for the fastest run
  local best=99999 rss=0 out r m
  for _ in 1 2 3; do
    out=$( { /usr/bin/time -l "$@" >/dev/null; } 2>&1 )
    r=$(awk '/ real /{print $1}' <<<"$out" | tail -1)
    m=$(awk '/maximum resident set size/{print $1}' <<<"$out" | tail -1)
    awk "BEGIN{exit !($r<$best)}" && best=$r && rss=$m
  done
  awk -v r="$best" -v m="$rss" 'BEGIN{printf "%7.3f  %7.1f", r, m/1048576}'
}

echo
echo "### Baseline (startup, no data):"
printf "  calc -e \"1\"        : "; timeit "${RUN[@]}" -e "1"; echo "   (real_s  maxrss_mb)"

echo
echo "### CSV load + 5 stats (mean/stdev/max/sum/median over 3 columns):"
printf "%10s | %9s | %9s | %10s\n" "rows" "filesize" "real_s" "maxrss_mb"
printf -- "-----------+-----------+-----------+-----------\n"
for ROWS in "${SIZES[@]}"; do
  CSV="$WORK/data_${ROWS}.csv"
  gen_csv "$ROWS" "$CSV"
  SZ=$(du -h "$CSV" | awk '{print $1}')
  printf "%10d | %9s | %s\n" "$ROWS" "$SZ" "$(timeit "${RUN[@]}" -f "$CSV" -f "$WORK/analysis.calc")"
done
echo
echo "### Done."
