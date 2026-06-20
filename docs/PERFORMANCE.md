# Performance Characterization

This document records calc's measured performance envelope so questions like
"how long does it take to process a 100k-row CSV?" have a concrete answer rather
than a guess. It is **characterization**, not a CI gate — the numbers describe
behaviour at a point in time and are meant to be re-run, not enforced per-commit.

The headline finding: **time scales linearly and is comfortably sub-second up to
~100k rows; memory is the real ceiling** (≈30× the input file size), which makes
the practical limit low-single-digit-million rows on a typical machine, bound by
RAM rather than CPU.

## Method

Reproducible via [`scripts/perf-bench.sh`](../scripts/perf-bench.sh):

1. Build the optimized binary: `dotnet build -c Release src/Calc.Cli` (so we
   measure the program, not `dotnet run`'s restore/JIT overhead).
2. Generate synthetic CSVs at 1k / 10k / 100k / 1M rows, 3 numeric columns each
   (`time_s, voltage_mv, current_ma`).
3. Run a representative workload that forces a full parse of every column plus
   several O(n) passes:
   ```calc
   mean voltage_mv
   stdev current_ma
   max voltage_mv
   sum current_ma
   median voltage_mv
   ```
4. Time each invocation with `/usr/bin/time -l`, reporting **best of 3** warm
   runs (wall-clock `real` and peak resident set size).

A baseline `calc -e "1"` isolates fixed process-startup cost so the per-size
processing time can be read as `wall_time − startup`.

## Environment

| | |
|---|---|
| Machine | Apple Silicon (arm64) |
| OS | macOS (Darwin 25.5.0) |
| Runtime | .NET 10.0.100 |
| Build | Release (`osx-arm64`) |
| Engine | default `decimal` (28-digit exact) — **not** `--float64` |

Absolute numbers are machine-specific; the **scaling shape** and the
**memory-to-file ratio** are the portable takeaways.

## Results

Fixed startup baseline (`calc -e "1"`): **0.050 s**, **43 MB** peak RSS.

CSV load + 5 statistics over 3 columns:

| rows | file size | wall time | peak RAM | processing time¹ |
|---:|---:|---:|---:|---:|
| 1,000 | 24 KB | 0.060 s | 48 MB | ~10 ms |
| 10,000 | 224 KB | 0.080 s | 60 MB | ~30 ms |
| 100,000 | 2.3 MB | 0.180 s | 121 MB | ~130 ms |
| 1,000,000 | 24 MB | 1.230 s | 734 MB | ~1.18 s |

¹ wall time minus the 50 ms fixed startup.

## Interpretation

- **Time scales linearly (O(n)).** 100k → 1M is 10× the rows and ~9× the
  processing time. No quadratic surprise in the CSV path. End-to-end throughput
  is ~800k rows/s (~20 MB/s).
- **Interactive under ~100k rows.** Everything up to 100k rows finishes in under
  200 ms including startup.
- **Memory is the binding constraint, not speed.** 1M rows (24 MB on disk) peaks
  at ~734 MB — roughly **30× the file size**, ≈230 bytes per cell. This is the
  cost of the immutable value model (each cell is a boxed `ScalarValue` record,
  not a packed array). Extrapolated, a 10M-row file would want ~7 GB and would
  hit memory limits before it ever felt slow.

### Known limit

The practical ceiling for in-memory CSV/data work is **memory-bound at roughly a
few million rows** on a machine with typical RAM. If much larger datasets become
a requirement, the highest-leverage change is columnar/packed storage for
imported vectors (a `decimal[]` per column instead of an array of boxed
`ScalarValue` records), which would cut the ~30× overhead substantially. Streaming
file I/O for large datasets is listed as a post-MVP enhancement in the spec (§24).

### Note on the perf-warning threshold

The advisory performance warning (spec §17, P5-011) fires at 10,000 collection
elements, where the actual processing time is only ~30 ms — i.e. the warning is
deliberately conservative and triggers well before anything is slow.

## Reproducing

```bash
./scripts/perf-bench.sh
```

The script builds Release, generates the CSVs under a temp directory, and prints
the baseline + results table. Re-run after changes to the evaluator, the value
model, or the CSV import path to spot regressions.

## Regression tripwire

[`smoke/perf.sh`](../smoke/perf.sh) is a pass/fail **tripwire** built on the same
workload: it runs the 1M-row case once and fails (non-zero exit) if startup time,
wall time, or peak memory exceed deliberately generous budgets (≈4× measured wall
time, ≈2× measured RSS). It targets the ~3–10× regression class — an accidental
O(n²) in the CSV path, or the value model ballooning — not tight numbers.

```bash
./smoke/perf.sh                          # defaults: 1M rows, 5.0s, 1500MB, 1.0s startup
CALC_PERF_ROWS=5000000 ./smoke/perf.sh   # override size/budgets via env
```

It is intentionally **not** wired into the default CI gate (`scripts/ci-local.sh`
/ `smoke/run.sh`) so it can never become a flaky blocker — run it by hand after
touching the hot paths above. If a budget is breached and the new cost is
justified, update the budgets in `smoke/perf.sh` and the numbers here together.
