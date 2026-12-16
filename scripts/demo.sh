#!/usr/bin/env bash
#
# scripts/demo.sh — Full-capabilities showcase & live dogfooding harness for calc.
#
# Runs the real compiled calc binary across every major feature area:
#   1. core         Exact decimal vs --float64, literals, precedence, combinatorics
#   2. formats      Notation, precision, base, angle, --show-expr, -o, JSON envelope
#   3. units        Dimensional algebra, SI prefixes, custom units, roots, temperatures
#   4. complex      Complex arithmetic and unit-bearing AC circuit phasors
#   5. collections  Multi-line functions, lambdas, map/filter/reduce, comprehensions
#   6. linalg       Matrices, solve, det/inv, dot/cross/norm, --float64 parity
#   7. data         CSV/TSV/JSON import, NaN-aware stats, pipelines, --continue
#   8. repl         Interactive REPL commands, multiline input, init.calc startup
#   9. config       XDG config.toml loading, CLI override precedence, bad-config warning
#  10. diagnostics  Rich errors, did-you-mean, --strict, warnings, exit codes 0/2/3/4/5
#  11. calculus     Unit-preserving deriv/deriv2/integrate/trapz, root, minimize, fsolve, ode
#  12. spectral     QR/Cholesky/SVD/pinv/eig, complex AC nodal analysis, polyfit/roots, FFT
#  13. autodiff     28-digit forward-mode autodiff, +- / ± uncertainty, CODATA 2022 phys.*
#  14. plotting     Seeded Monte Carlo, Braille plots & Bode, saveSvg, --format csv/html/markdown
#
# Usage:
#   ./scripts/demo.sh                    Run the full showcase
#   ./scripts/demo.sh --list             List all chapters
#   ./scripts/demo.sh units repl         Run selected chapter(s)
#   ./scripts/demo.sh --check            Run in strict dogfooding assertion mode
#   ./scripts/demo.sh --pause            Interactive presenter mode (pause per chapter)
#   ./scripts/demo.sh --no-build         Skip dotnet build (use existing binary)
#   ./scripts/demo.sh --binary ./calc    Run against a specific binary (e.g. NativeAOT)

set -uo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

SHOWCASE_DIR="sample/showcase"
CHECK_MODE=0
PAUSE_MODE=0
NO_BUILD=0
CUSTOM_BINARY=""
SELECTED_CHAPTERS=()

ALL_CHAPTERS=(core formats units complex collections linalg data repl config diagnostics calculus spectral autodiff plotting)

# Terminal colors (disabled automatically when stdout is not a TTY)
if [ -t 1 ]; then
  C_BOLD="$(printf '\033[1m')"
  C_DIM="$(printf '\033[2m')"
  C_CYAN="$(printf '\033[36m')"
  C_GREEN="$(printf '\033[32m')"
  C_YELLOW="$(printf '\033[33m')"
  C_RED="$(printf '\033[31m')"
  C_RESET="$(printf '\033[0m')"
else
  C_BOLD="" C_DIM="" C_CYAN="" C_GREEN="" C_YELLOW="" C_RED="" C_RESET=""
fi

usage() {
  cat <<'EOF'
Usage: ./scripts/demo.sh [OPTIONS] [CHAPTER...]

Options:
  --list           List available showcase chapters
  --check          Assert expected outputs, diagnostics, and exit codes (dogfood gate)
  --pause          Pause for Enter between chapters (presenter mode)
  --no-build       Skip 'dotnet build src/Calc.Cli' before running
  --binary PATH    Use a specific calc binary (e.g. NativeAOT ./calc)
  -h, --help       Show this help

Chapters:
  core         Exact decimal vs --float64, literals, operators, combinatorics
  formats      --precision, --notation, --base, --angle, --show-expr, -o, --format json
  units        Dimensional algebra, SI prefixes, custom units, roots, temperatures
  complex      Complex arithmetic and unit-bearing AC circuit phasors
  collections  Multi-line functions, lambdas, HOFs, ranges, comprehensions, collections
  linalg       Matrices, solve, det/inv/transpose, dot/cross/norm, --float64 parity
  data         CSV/TSV/JSON import, NaN-aware stats, multi-file, stdin, --continue
  repl         REPL commands (:load/:vars/:type/:info/:units/:undo/...), init.calc
  config       XDG config.toml loading, CLI override precedence, Warning[config]
  diagnostics  Errors, caret spans, did-you-mean, --strict, warnings, exit codes 0/2/3/4/5
  calculus     Unit-preserving deriv/deriv2/integrate/trapz, root, minimize, fsolve, ode/rk4Trace
  spectral     QR/Cholesky/SVD/pinv/eig, complex nodal solve, polyfit/polyroots, hann + fft/fftfreq
  autodiff     Exact forward-mode autodiff/adGrad/adJacobian, ± uncertainty, CODATA 2022 phys.*
  plotting     Seeded Monte Carlo, Unicode Braille plot/plotMulti/semilogx/bode, saveSvg, --format csv/html/markdown
EOF
}

while [ $# -gt 0 ]; do
  case "$1" in
    --list)
      usage | sed -n '/^Chapters:/,$p'
      exit 0
      ;;
    --check)
      CHECK_MODE=1
      shift
      ;;
    --pause)
      PAUSE_MODE=1
      shift
      ;;
    --no-build)
      NO_BUILD=1
      shift
      ;;
    --binary)
      if [ $# -lt 2 ]; then
        echo "Error: --binary requires a path" >&2
        exit 2
      fi
      CUSTOM_BINARY="$2"
      NO_BUILD=1
      shift 2
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    -*)
      echo "Error: unknown option '$1'" >&2
      usage >&2
      exit 2
      ;;
    *)
      SELECTED_CHAPTERS+=("$1")
      shift
      ;;
  esac
done

if [ "${#SELECTED_CHAPTERS[@]}" -eq 0 ]; then
  SELECTED_CHAPTERS=("${ALL_CHAPTERS[@]}")
fi

# Resolve binary
if [ -n "$CUSTOM_BINARY" ]; then
  CALC_BIN="$CUSTOM_BINARY"
  if [ ! -x "$CALC_BIN" ]; then
    echo "Error: binary '$CALC_BIN' does not exist or is not executable." >&2
    exit 1
  fi
else
  if [ "$NO_BUILD" -eq 0 ]; then
    echo "${C_DIM}Building calc (src/Calc.Cli)...${C_RESET}"
    dotnet build src/Calc.Cli --nologo -v quiet || exit 1
  fi
  CALC_BIN="$(find src/Calc.Cli/bin/Debug -maxdepth 2 -type f \( -name calc -o -name calc.exe \) 2>/dev/null | head -n 1)"
  if [ -z "$CALC_BIN" ] || [ ! -x "$CALC_BIN" ]; then
    echo "Error: built calc binary not found under src/Calc.Cli/bin/Debug; run without --no-build." >&2
    exit 1
  fi
fi

# Isolated temp workspace so demo runs never touch user config/history/cwd files
TMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/calc-demo.XXXXXX")"
trap 'rm -rf "$TMP_DIR"' EXIT
EMPTY_XDG="$TMP_DIR/empty_xdg"
mkdir -p "$EMPTY_XDG"

PASS_COUNT=0
FAIL_COUNT=0
CHAPTER_INDEX=0

chapter_banner() {
  local title="$1"
  local subtitle="$2"
  CHAPTER_INDEX=$((CHAPTER_INDEX + 1))
  if [ "$PAUSE_MODE" -eq 1 ] && [ "$CHAPTER_INDEX" -gt 1 ]; then
    printf '\n%sPress Enter for next chapter...%s' "$C_DIM" "$C_RESET"
    read -r _
  fi
  printf '\n%s========================================================================%s\n' "$C_CYAN" "$C_RESET"
  printf '%s%s  [%d] %s%s\n' "$C_BOLD" "$C_CYAN" "$CHAPTER_INDEX" "$title" "$C_RESET"
  printf '%s      %s%s\n' "$C_DIM" "$subtitle" "$C_RESET"
  printf '%s========================================================================%s\n' "$C_CYAN" "$C_RESET"
}

step_label() {
  printf '\n%s▸ %s%s\n' "$C_YELLOW" "$1" "$C_RESET"
}

# Run calc with clean XDG env unless overridden via RUN_XDG_CONFIG / RUN_XDG_STATE.
# Captures stdout into LAST_OUT, stderr into LAST_ERR, exit code into LAST_EXIT.
LAST_OUT=""
LAST_ERR=""
LAST_EXIT=0
RUN_XDG_CONFIG=""
RUN_XDG_STATE=""
RUN_STDIN=""

run_calc() {
  local xdg_cfg="${RUN_XDG_CONFIG:-$EMPTY_XDG}"
  local xdg_state="${RUN_XDG_STATE:-$TMP_DIR/state}"
  mkdir -p "$xdg_state"

  local out_file="$TMP_DIR/stdout.txt"
  local err_file="$TMP_DIR/stderr.txt"

  printf '  %s$ calc' "$C_DIM"
  for arg in "$@"; do
    printf ' %q' "$arg"
  done
  printf '%s\n' "$C_RESET"

  if [ -n "$RUN_STDIN" ]; then
    printf '%b' "$RUN_STDIN" | XDG_CONFIG_HOME="$xdg_cfg" XDG_STATE_HOME="$xdg_state" "$CALC_BIN" "$@" >"$out_file" 2>"$err_file"
    LAST_EXIT=$?
  else
    XDG_CONFIG_HOME="$xdg_cfg" XDG_STATE_HOME="$xdg_state" "$CALC_BIN" "$@" </dev/null >"$out_file" 2>"$err_file"
    LAST_EXIT=$?
  fi

  LAST_OUT="$(tr -d '\r' < "$out_file")"
  LAST_ERR="$(tr -d '\r' < "$err_file")"

  if [ -n "$LAST_OUT" ]; then
    printf '%s\n' "$LAST_OUT" | sed 's/^/    /'
  fi
  if [ -n "$LAST_ERR" ]; then
    printf '%s\n' "$LAST_ERR" | sed "s/^/    ${C_DIM}[stderr] /; s/\$/${C_RESET}/"
  fi
  if [ "$LAST_EXIT" -ne 0 ]; then
    printf '    %s[exit %d]%s\n' "$C_DIM" "$LAST_EXIT" "$C_RESET"
  fi

  # Reset per-call overrides
  RUN_XDG_CONFIG=""
  RUN_XDG_STATE=""
  RUN_STDIN=""
}

assert_exit() {
  local expected="$1"
  local label="$2"
  if [ "$LAST_EXIT" -eq "$expected" ]; then
    PASS_COUNT=$((PASS_COUNT + 1))
  else
    FAIL_COUNT=$((FAIL_COUNT + 1))
    printf '  %sFAIL [exit]%s %s: expected %d, got %d\n' "$C_RED" "$C_RESET" "$label" "$expected" "$LAST_EXIT" >&2
  fi
}

assert_out_contains() {
  local needle="$1"
  local label="$2"
  if printf '%s\n' "$LAST_OUT" | grep -Fq -- "$needle"; then
    PASS_COUNT=$((PASS_COUNT + 1))
  else
    FAIL_COUNT=$((FAIL_COUNT + 1))
    printf '  %sFAIL [stdout]%s %s: missing %q\n' "$C_RED" "$C_RESET" "$label" "$needle" >&2
  fi
}

assert_err_contains() {
  local needle="$1"
  local label="$2"
  if printf '%s\n' "$LAST_ERR" | grep -Fq -- "$needle"; then
    PASS_COUNT=$((PASS_COUNT + 1))
  else
    FAIL_COUNT=$((FAIL_COUNT + 1))
    printf '  %sFAIL [stderr]%s %s: missing %q\n' "$C_RED" "$C_RESET" "$label" "$needle" >&2
  fi
}

assert_err_empty() {
  local label="$1"
  if [ -z "$LAST_ERR" ]; then
    PASS_COUNT=$((PASS_COUNT + 1))
  else
    FAIL_COUNT=$((FAIL_COUNT + 1))
    printf '  %sFAIL [stderr]%s %s: expected empty stderr, got %q\n' "$C_RED" "$C_RESET" "$label" "$LAST_ERR" >&2
  fi
}

# ---------------------------------------------------------------------------
# Chapter 1: Core arithmetic, exact decimal vs --float64, language basics
# ---------------------------------------------------------------------------
chapter_core() {
  chapter_banner "Exact Decimal Precision & Core Language" \
    "28-digit decimal engine vs --float64, literals, precedence, % vs rem, combinatorics"

  step_label "Full core showcase script (with #!calc lang=1.0 pragma & --show-expr)"
  run_calc --show-expr -f "$SHOWCASE_DIR/01_precision_and_core.calc"
  assert_exit 0 "01_precision_and_core exit"
  assert_out_contains "0.1 + 0.2 = 0.3" "exact decimal 0.1 + 0.2"
  assert_out_contains "0xFF = 255" "hex literal"
  assert_out_contains "0b101010 = 42" "binary literal"
  assert_out_contains "2 ^ 3 ^ 2 = 512" "right-associative power"
  assert_out_contains "-7 % 3 = 2" "floored modulo"
  assert_out_contains "nCr 52 5 = 2598960" "nCr combinatorics"
  assert_out_contains "ans + 8 = 50" "ans chaining"

  step_label "Decimal vs --float64 comparison on 0.1 + 0.2"
  run_calc -e "0.1 + 0.2"
  assert_exit 0 "decimal 0.1+0.2"
  assert_out_contains "0.3" "decimal result"

  run_calc --float64 -e "0.1 + 0.2"
  assert_exit 0 "float64 0.1+0.2"
  assert_out_contains "0.30000000000000004" "float64 IEEE-754 result"
}

# ---------------------------------------------------------------------------
# Chapter 2: Output formats, display modes, JSON envelope, file output (-o)
# ---------------------------------------------------------------------------
chapter_formats() {
  chapter_banner "Display Modes, Flags, JSON Envelope & File Output" \
    "--precision, --notation, --base, --angle, --units off, --complex off, --format json, -o"

  step_label "Notation modes: auto, scientific, engineering"
  run_calc --notation scientific -e "12345.6"
  assert_exit 0 "scientific notation"
  assert_out_contains "1.23456e4" "scientific output"

  run_calc --notation engineering -e "12345.6"
  assert_exit 0 "engineering notation"
  assert_out_contains "12.3456e3" "engineering output"

  step_label "Precision, integer bases (2/8/16), and angle modes (rad/deg/grad)"
  run_calc --precision 5 -e "pi"
  assert_exit 0 "precision 5"
  assert_out_contains "3.1416" "pi precision 5"

  run_calc --base 16 -e "255"
  assert_exit 0 "base 16"
  assert_out_contains "0xff" "hex output"

  run_calc --base 2 -e "42"
  assert_exit 0 "base 2"
  assert_out_contains "0b101010" "binary output"

  run_calc --angle deg -e "sin 90"
  assert_exit 0 "angle deg"
  assert_out_contains "1" "sin 90 deg"

  run_calc --angle grad -e "sin 100"
  assert_exit 0 "angle grad"
  assert_out_contains "1" "sin 100 grad"

  step_label "Feature toggles: --units off, --complex off, --lang-version 1.0"
  run_calc --units off -e "10 m + 5 s"
  assert_exit 0 "units off"
  assert_out_contains "15" "units off treats expressions as dimensionless"

  run_calc --complex off -e "sqrt -1"
  assert_exit 3 "complex off rejects sqrt -1"
  assert_err_contains "Error[domain]" "complex off domain error"

  run_calc --lang-version 1.0 -e "2 + 2"
  assert_exit 0 "lang-version 1.0"
  assert_out_contains "4" "lang-version result"

  step_label "Structured JSON output (--format json) with units, complex, matrices, lossless repr, --show-expr"
  run_calc --format json --show-expr -e "let rate = 42; 3+4i; [60, 85, 120] km/h; [1,2; 3,4]; 1.234567890123456789"
  assert_exit 0 "json envelope"
  assert_out_contains '"name":"rate","value":42' "json let binding with --show-expr"
  assert_out_contains '"re":3,"im":4' "json complex object"
  assert_out_contains '"unit":"km/h"' "json unit field"
  assert_out_contains '[[1,2],[3,4]]' "json matrix"
  assert_out_contains '"repr":"1.234567890123456789"' "json lossless repr"

  step_label "Writing output directly to a file (-o)"
  local out_target="$TMP_DIR/result.json"
  run_calc --format json -e "9.8 m/s^2 * 3 s" -o "$out_target"
  assert_exit 0 "-o file write"
  if [ -s "$out_target" ] && grep -Fq '"value":29.4' "$out_target"; then
    PASS_COUNT=$((PASS_COUNT + 1))
    printf '    %s[wrote %s]%s %s\n' "$C_DIM" "$out_target" "$C_RESET" "$(cat "$out_target")"
  else
    FAIL_COUNT=$((FAIL_COUNT + 1))
    printf '  %sFAIL [-o]%s output file missing expected JSON payload\n' "$C_RED" "$C_RESET" >&2
  fi
}

# ---------------------------------------------------------------------------
# Chapter 3: Units, dimensional analysis, physics, temperatures
# ---------------------------------------------------------------------------
chapter_units() {
  chapter_banner "Units, Dimensional Analysis, Physics & Temperatures" \
    "Unit algebra, SI prefixes, custom units, dimensional roots, unit-aware built-ins, temperatures"

  run_calc --show-expr -f "$SHOWCASE_DIR/02_units_and_physics.calc"
  assert_exit 0 "02_units_and_physics exit"
  assert_out_contains "1 km + 500 m = 1.5 km" "auto-conversion to left unit"
  assert_out_contains "1 km == 1000 m = true" "unit-aware equality"
  assert_out_contains "round (ke => kJ) 2 = 468.75 kJ" "kinetic energy conversion"
  assert_out_contains "3 fortnight => day = 42.0 day" "custom unit"
  assert_out_contains "withUnit kg*m/s^2 5 = 5 N" "withUnit derived normalization"
  assert_out_contains "sqrt (100 m^2) = 10 m" "dimensional sqrt"
  assert_out_contains "cbrt (27 m^3) = 3 m" "dimensional cbrt"
  assert_out_contains "hypot (3 m) (400 cm) = 5 m" "unit-reconciling hypot"
  assert_out_contains "linspace (0 m) (1 km) 5 = [0, 250, 500, 750, 1000] m" "unit-bearing linspace"
  assert_out_contains "20 degC == 68 degF = true" "offset temperature equality"
  assert_out_contains "5 deltaC => deltaF = 9.0 deltaF" "delta temperature conversion"
}

# ---------------------------------------------------------------------------
# Chapter 4: Complex numbers and AC circuit phasors
# ---------------------------------------------------------------------------
chapter_complex() {
  chapter_banner "Complex Numbers & AC Circuit Phasors" \
    "Complex arithmetic, automatic promotion, unit-bearing impedance and voltage phasors"

  run_calc --show-expr -f "$SHOWCASE_DIR/03_complex_and_ac_circuits.calc"
  assert_exit 0 "03_complex_and_ac_circuits exit"
  assert_out_contains "sqrt -1 = 0+1i" "complex promotion"
  assert_out_contains "(3+4i) * (1-2i) = 11-2i" "complex multiply"
  assert_out_contains "v_rms = (60+80i) V" "Ohm * A => V phasor"
  assert_out_contains "abs v_rms = 100 V" "phasor magnitude with unit"
  assert_out_contains "round ((phase_rad rad) => deg) 2 = 53.13 deg" "phase angle conversion"
}

# ---------------------------------------------------------------------------
# Chapter 5: Functions, lambdas, comprehensions, collections
# ---------------------------------------------------------------------------
chapter_collections() {
  chapter_banner "Functions, Lambdas, Comprehensions & Collections" \
    "Multi-line functions with local scope, arrow & _ lambdas, HOFs, ranges, unit vectors"

  run_calc --show-expr -f "$SHOWCASE_DIR/04_functions_and_collections.calc"
  assert_exit 0 "04_functions_and_collections exit"
  assert_out_contains "compound_amount 1000 0.05 10 = 1628.89" "multiline function with nested helper"
  assert_out_contains "[10..-2..0] = [10, 8, 6, 4, 2, 0]" "descending range"
  assert_out_contains "map (_ * 2) [1, 2; 3, 4] = [2, 4; 6, 8]" "map over matrix"
  assert_out_contains "[a * b for a in 1..3, for b in 1..3 if a <= b] = [1, 2, 3, 4, 6, 9]" "multi-clause comprehension"
  assert_out_contains "contains [1 km, 2 km] (1000 m) = true" "unit-aware contains"
  assert_out_contains "mean heights = 179 cm" "unit-bearing collection mean"
  assert_out_contains "sort [5 m, 300 cm, 1 km] = [3, 5, 1000] m" "mixed-unit sort"
}

# ---------------------------------------------------------------------------
# Chapter 6: Vectors, matrices, linear algebra, --float64 parity
# ---------------------------------------------------------------------------
chapter_linalg() {
  chapter_banner "Vectors, Matrices, Linear Algebra & --float64 Engine" \
    "Matrix multiply vs elementwise, det/transpose/inv, 3x3 solve, dot/cross/norm"

  step_label "Exact decimal linear algebra showcase"
  run_calc --show-expr -f "$SHOWCASE_DIR/05_linear_algebra.calc"
  assert_exit 0 "05_linear_algebra decimal exit"
  assert_out_contains "m1 * m2 = [19, 22; 43, 50]" "matrix multiplication"
  assert_out_contains "m1 .* m2 = [5, 12; 21, 32]" "elementwise multiply"
  assert_out_contains "sol = [2, 3, -1]" "3x3 solve"
  assert_out_contains "A * [sol[0]; sol[1]; sol[2]] = [8; -11; -3]" "linear system verification"
  assert_out_contains "norm [3, 4, 12] = 13.0" "Euclidean norm"

  step_label "Same linear algebra workload on --float64 (compare IEEE-754 ULP rounding vs exact decimal)"
  run_calc --float64 -f "$SHOWCASE_DIR/05_linear_algebra.calc"
  assert_exit 0 "05_linear_algebra float64 exit"
  assert_out_contains "[4.0, 9.0, 16.0]" "float64 elementwise .^"
  assert_out_contains "3.0000000000000004" "float64 solve binary64 output"
  assert_out_contains "13.0" "float64 norm parity"
}

# ---------------------------------------------------------------------------
# Chapter 7: Data import (CSV/TSV/JSON), pipelines, stdin, --continue
# ---------------------------------------------------------------------------
chapter_data() {
  chapter_banner "Data Import (CSV / TSV / JSON) & Unix Pipelines" \
    "Multi-format load, NaN-skipping stats, multi-file -f, piped stdin, --continue JSON"

  step_label "Multi-format script loading CSV (with NaNs & string col), TSV, JSON object & bare array"
  run_calc --show-expr -f "$SHOWCASE_DIR/06_data_pipeline.calc"
  assert_exit 0 "06_data_pipeline exit"
  assert_err_contains "Warning[import] skipped 1 non-numeric column: sensor_id" "CSV non-numeric skip warning"
  assert_out_contains "length voltage_mv = 5" "length counts NaN"
  assert_out_contains "count voltage_mv = 4" "count excludes NaN"
  assert_out_contains "sum voltage_mv = NaN" "sum propagates NaN"
  assert_out_contains "nansum voltage_mv = 20000" "nansum skips NaN"
  assert_out_contains "round ((mean_v / mean_i) => Ohm) 4 = 5.0 Ohm" "Ohm's law from CSV"
  assert_out_contains "ref_impedance = 50+12i" "JSON complex object import"
  assert_out_contains "mean samples = 10.2" "JSON bare-array stem import"

  step_label "Chaining -f data files with a follow-up -e expression in one shared scope"
  run_calc -f "$SHOWCASE_DIR/lab_config.json" -f "$SHOWCASE_DIR/samples.json" -e "round (mean samples / shunt_ohm) 3"
  assert_exit 0 "multi-file -f + -e"
  assert_out_contains "2.04" "multi-file shared scope result"

  step_label "Piped stdin evaluated as one shared script"
  RUN_STDIN='let r = 6371 km\nround (2 * pi * r) 1\n'
  run_calc
  assert_exit 0 "piped stdin script"
  assert_out_contains "40030.2 km" "Earth circumference via stdin"

  step_label "Batch --continue with --format json (collects results AND errors)"
  RUN_STDIN='1 + 1\nsqrt -1\n3 m + 2 s\n10 km => m\n'
  run_calc --format json --continue
  assert_exit 3 "--continue exits with first error code"
  assert_out_contains '"value":2' "--continue kept valid result 1"
  assert_out_contains '"value":{"re":0,"im":1}' "--continue kept valid result 2"
  assert_out_contains '"value":10000.0,"unit":"m"' "--continue evaluated after error"
  assert_out_contains '"kind":"unit-mismatch"' "--continue captured error in JSON"
}

# ---------------------------------------------------------------------------
# Chapter 8: Interactive REPL tour + init.calc startup
# ---------------------------------------------------------------------------
chapter_repl() {
  chapter_banner "Interactive REPL Tour & init.calc Startup" \
    "init.calc startup, multiline functions, :load, :vars, :type, :info, :units, :undo, mode toggles"

  step_label "Driven --repl session exercising init.calc and every major :command"
  RUN_XDG_CONFIG="$ROOT/$SHOWCASE_DIR/xdg"
  RUN_STDIN='golden_ratio\nc_to_k 20\nlet scale = 10\nlet dbl x =\n    let y = x * 2\n    y + scale\ndbl 5\nans * 3\n:vars\n:type 3+4i\n:type [1, 2; 3, 4]\n:info hypot\n:units\n:precision 5\npi\n:angle deg\nsin 30\n:base 16\n255\n:base 10\n:complex off\nsqrt -1\n:complex on\n:strict on\nsin (2 m)\n:strict off\n:undo\nscale\n:load sample/readings.csv\nmean voltage_mv\n:clear\n:help\n:quit\n'
  run_calc --repl --notation auto
  assert_exit 0 "repl session exit"
  assert_out_contains "1.61803" "init.calc golden_ratio loaded"
  assert_out_contains "293.15 K" "init.calc c_to_k function loaded"
  assert_out_contains "20" "multiline function dbl 5"
  assert_out_contains "60" "REPL ans * 3"
  assert_out_contains "3+4i : complex" ":type complex"
  assert_out_contains "hypot" ":info hypot"
  assert_out_contains "length" ":units catalog"
  assert_out_contains "3.1416" ":precision 5"
  assert_out_contains "0.5" ":angle deg sin 30"
  assert_out_contains "0xff" ":base 16"
  assert_out_contains "loaded 3 columns" ":load CSV summary"
  assert_out_contains "5.006" "mean after :load CSV"
}

# ---------------------------------------------------------------------------
# Chapter 9: XDG Configuration & Precedence
# ---------------------------------------------------------------------------
chapter_config() {
  chapter_banner "Configuration (config.toml) & Precedence" \
    "defaults < config.toml < CLI flags, plus non-fatal Warning[config] on bad keys"

  step_label "Loading XDG_CONFIG_HOME/calc/config.toml (precision=6, notation=engineering, angle=deg)"
  RUN_XDG_CONFIG="$ROOT/$SHOWCASE_DIR/xdg"
  run_calc -e "12345.6789; sin 90"
  assert_exit 0 "config.toml applied"
  assert_out_contains "12.3457e3" "config.toml engineering + precision 6"
  assert_out_contains "1" "config.toml angle=deg"

  step_label "CLI flags override config.toml"
  RUN_XDG_CONFIG="$ROOT/$SHOWCASE_DIR/xdg"
  run_calc --notation auto --precision 4 --angle rad -e "12345.6789; pi"
  assert_exit 0 "CLI overrides config"
  assert_out_contains "12346.0" "CLI auto + precision 4"
  assert_out_contains "3.142" "CLI precision 4 on pi"

  step_label "Unknown / malformed config key emits non-fatal Warning[config] and still succeeds"
  local bad_xdg="$TMP_DIR/bad_xdg"
  mkdir -p "$bad_xdg/calc"
  printf '[display]\nunknown_option = 999\nprecision = 4\n' >"$bad_xdg/calc/config.toml"
  RUN_XDG_CONFIG="$bad_xdg"
  run_calc -e "pi"
  assert_exit 0 "bad config is non-fatal"
  assert_err_contains "Warning[config]" "bad config warning emitted"
  assert_out_contains "3.142" "valid config keys still applied"
}

# ---------------------------------------------------------------------------
# Chapter 10: Diagnostics, strict mode, warnings, and exit codes (0/2/3/4/5)
# ---------------------------------------------------------------------------
chapter_diagnostics() {
  chapter_banner "Error Diagnostics, Strict Mode, Warnings & Exit Codes (0/2/3/4/5)" \
    "Caret spans, Levenshtein did-you-mean, hints, --strict, performance warnings, --timeout"

  step_label "Exit 2 — Parse error with caret span"
  run_calc -e "2 +"
  assert_exit 2 "parse error exit 2"
  assert_err_contains "Error[parse]" "parse error kind"

  step_label "Exit 2 — Conflicting --lang-version flag vs script pragma"
  run_calc --lang-version 2.0 -f "$SHOWCASE_DIR/01_precision_and_core.calc"
  assert_exit 2 "unsupported lang-version exit 2"

  step_label "Exit 3 — Undefined function with Levenshtein 'did you mean' suggestion"
  run_calc -e "sqartt 9"
  assert_exit 3 "undefined function exit 3"
  assert_err_contains "did you mean 'sqrt'" "did-you-mean suggestion"

  step_label "Exit 3 — Unit mismatch with helpful hint"
  run_calc -e "10 m => kg"
  assert_exit 3 "unit mismatch exit 3"
  assert_err_contains "Error[unit-mismatch]" "unit-mismatch kind"
  assert_err_contains "hint:" "unit-mismatch hint"

  step_label "Exit 3 — Division by zero with hint"
  run_calc -e "1 / 0"
  assert_exit 3 "division by zero exit 3"
  assert_err_contains "Error[division-by-zero]" "division-by-zero kind"

  step_label "Exit 3 — Strict mode rejects unit-bearing trig & implicit complex promotion"
  run_calc --strict -e "sin (2 m)"
  assert_exit 3 "strict trig unit rejection"
  assert_err_contains "Error[unit-mismatch]" "strict unit-mismatch"

  step_label "Exit 0 — Strict mode underflow warning (still prints 0)"
  run_calc --strict -e "1e-20 * 1e-20"
  assert_exit 0 "strict underflow exit 0"
  assert_out_contains "0" "strict underflow output"
  assert_err_contains "Warning[underflow]" "strict underflow warning"

  step_label "Exit 0 — Performance warning (>10,000 elements) & suppression via --log-level error"
  run_calc -e "sum (zeros 20000)"
  assert_exit 0 "perf warning exit 0"
  assert_out_contains "0" "sum zeros 20000"
  assert_err_contains "Warning[performance]" "performance warning emitted"

  run_calc --log-level error -e "sum (zeros 20000)"
  assert_exit 0 "perf warning suppressed exit 0"
  assert_out_contains "0" "suppressed sum zeros 20000"
  assert_err_empty "perf warning suppressed by --log-level error"

  step_label "Exit 4 — I/O error on missing file"
  run_calc -f "$SHOWCASE_DIR/does_not_exist.calc"
  assert_exit 4 "missing file exit 4"
  assert_err_contains "Error[file-not-found]" "file-not-found error kind"

  step_label "Exit 5 — Timeout exceeded (--timeout 1)"
  run_calc --timeout 1 -e "sum (map (_ * 2) [1..500000])"
  assert_exit 5 "timeout exit 5"
  assert_err_contains "Error[timeout]" "timeout error kind"
}

# ---------------------------------------------------------------------------
# Chapter 11: Numerical calculus, root finding, optimization & ODEs
# ---------------------------------------------------------------------------
chapter_calculus() {
  chapter_banner "Numerical Calculus, Root Finding, Optimization & ODEs" \
    "Unit-preserving deriv/deriv2/integrate/trapz, Brent root/minimize, fsolve, RK45 ode & rk4Trace"

  step_label "Full calculus & ODE showcase script (07_calculus_and_odes.calc)"
  run_calc --show-expr -f "$SHOWCASE_DIR/07_calculus_and_odes.calc"
  assert_exit 0 "07_calculus_and_odes exit"
  assert_err_empty "07_calculus_and_odes clean stderr"
  assert_out_contains "round vel3 5 = 34.41995 m/s" "unit-preserving deriv"
  assert_out_contains "round acc3 5 = 9.80665 m/s^2" "unit-preserving deriv2"
  assert_out_contains "round (work => J) 4 = 20.0 J" "spring work integrate in Joules"
  assert_out_contains "trapz ts vs = 22 m" "sampled trapz quadrature in meters"
  assert_out_contains "round (f_res => Hz) 2 = 503.29 Hz" "Brent root RLC resonance"
  assert_out_contains "round x_min 6 = 3.0" "Brent 1D minimization"
  assert_out_contains "map (v -> round v 6) inter = [3.0, 4.0]" "2D nonlinear fsolve"
  assert_out_contains "round (sho_end[0]) 6 = -1.0" "adaptive RK45 harmonic oscillator cos(pi)"
  assert_out_contains "length trace_p.t = 81" "damped pendulum rk4Trace trajectory length"
  assert_out_contains "round (min angles) 4 = -0.846" "damped pendulum |> pipeline min angle"
}

# ---------------------------------------------------------------------------
# Chapter 12: Advanced linear algebra, complex nodal analysis, polynomials & FFT
# ---------------------------------------------------------------------------
chapter_spectral() {
  chapter_banner "Advanced Linear Algebra, Complex Nodal Analysis, Polynomials & FFT" \
    "QR/Cholesky/lstsq/SVD/pinv/eig, complex AC solve/conjTranspose/polar, polyfit/polyroots, FFT"

  step_label "Full advanced linear algebra & FFT showcase script (08_linalg_and_fft.calc)"
  run_calc --show-expr -f "$SHOWCASE_DIR/08_linalg_and_fft.calc"
  assert_exit 0 "08_linalg_and_fft exit"
  assert_err_empty "08_linalg_and_fft clean stderr"
  assert_out_contains "trace M = 15" "matrix trace"
  assert_out_contains "diag M = [4, 5, 6]" "matrix diag extraction"
  assert_out_contains "outer [1, 2] [3, 4, 5] = [3, 4, 5; 6, 8, 10]" "vector outer product"
  assert_out_contains "submatrix M 0 2 1 3 = [2, 1; 5, 3]" "matrix submatrix slice"
  assert_out_contains "round (norm (qr_res.q * qr_res.r .- M)) 10 = 0" "Householder QR reconstruction"
  assert_out_contains "round (norm (L_chol * transpose L_chol .- M)) 10 = 0" "Cholesky reconstruction"
  assert_out_contains "map (v -> round v 4) x_ls = [0.05, 2.0]" "QR least squares lstsq"
  assert_out_contains "round (norm (svd_res.u * diag svd_res.s * svd_res.vt .- M)) 10 = 0" "SVD reconstruction"
  assert_out_contains "round (norm (M * pinv M .- identity 3)) 10 = 0" "Moore-Penrose pinv"
  assert_out_contains "rank [1, 2, 3; 2, 4, 6; 0, 1, 1] = 2" "numerical rank"
  assert_out_contains "round (cond M) 4 = 4.8656" "2-norm condition number"
  assert_out_contains "map (v -> round v 6) eig_res.values = [3.0, 1.0]" "symmetric eig values"
  assert_out_contains "eigvals [0, -1; 1, 0] = [0+1i, 0-1i]" "complex rotation eigvals"
  assert_out_contains "round (abs (V_nodes[0])) 4 = 5.5486" "complex AC nodal voltage magnitude"
  assert_out_contains "round ((arg (V_nodes[0]) rad) => deg) 2 = 38.59 deg" "complex nodal phase arg"
  assert_out_contains "conjTranspose [1 + 2i, 3 - 1i; 0 + 4i, 2 + 0i] = [1-2i, 0-4i; 3+1i, 2]" "Hermitian conjTranspose"
  assert_out_contains "map (c -> round c 6) coeffs = [1.0, 2.0, 1.0]" "polyfit quadratic coefficients"
  assert_out_contains "round (polyval coeffs 5) 6 = 36.0" "polyval Horner evaluation"
  assert_out_contains "map (r -> round (re r) 6) roots |> sort = [-2.0, -1.0, 1.0, 2.0]" "polyroots Aberth-Ehrlich"
  assert_out_contains "freqs[8] = 8 Hz" "fftfreq exact 8 Hz bin unit"
  assert_out_contains "round (mags[8] / mags[20]) 2 = 2.0" "Hann-windowed FFT amplitude ratio"
}

# ---------------------------------------------------------------------------
# Chapter 13: Forward-mode autodiff, ± uncertainty & CODATA 2022 constants
# ---------------------------------------------------------------------------
chapter_autodiff() {
  chapter_banner "Forward-Mode Autodiff, ± Uncertainty Propagation & CODATA 2022 phys.*" \
    "28-digit dual-number autodiff/adGrad/adJacobian, Gaussian +- / ± propagation, SI phys.* constants"

  step_label "Full autodiff, uncertainty & CODATA 2022 showcase script (09_autodiff_and_uncertainty.calc)"
  run_calc --show-expr -f "$SHOWCASE_DIR/09_autodiff_and_uncertainty.calc"
  assert_exit 0 "09_autodiff_and_uncertainty exit"
  assert_err_empty "09_autodiff_and_uncertainty clean stderr"
  assert_out_contains "ad_poly.value = 4" "autodiff polynomial value"
  assert_out_contains "ad_poly.deriv = 5" "autodiff exact polynomial deriv"
  assert_out_contains "(autodiff soft_clamp 2).deriv = 7" "autodiff piecewise branch > 0"
  assert_out_contains "(autodiff soft_clamp -2).deriv = 0.5" "autodiff piecewise branch <= 0"
  assert_out_contains "round ad_fall.deriv 4 = 39.2266 m/s" "unit-preserving autodiff m/s"
  assert_out_contains "adGrad energy [3, 0] = [0, 10]" "exact adGrad"
  assert_out_contains "adJacobian polar_to_cart [2, 0] = [1, 0; 0, 2]" "exact adJacobian"
  assert_out_contains "speed = 5 ± 0.134629120178 m/s" "Gaussian uncertainty propagation"
  assert_out_contains "speed => km/h = 18 ± 0.484664832642 km/h" "uncertain unit conversion"
  assert_out_contains "rod = 10 ± 0.05 m" "Unicode ± mixed-unit reconciliation"
  assert_out_contains "toK temp_c = 293.15 ± 0.5 K" "uncertain temperature toK"
  assert_out_contains "toFahrenheit temp_c = 68 ± 0.9 degF" "uncertain temperature toFahrenheit"
  assert_out_contains "round (lambda_sun => nm) 1 = 2490.1 nm" "CODATA 2022 blackbody wavelength"
  assert_out_contains "round (v_esc => km/s) 3 = 11.186 km/s" "CODATA 2022 Earth escape velocity"
  assert_out_contains "round (lambda_c => pm) 4 = 0.3862 pm" "CODATA 2022 reduced Compton wavelength"

  step_label "Structured JSON output for uncertain measurement with unit"
  run_calc --format json -e "(10 +- 0.1) m / (2 +- 0.05) s"
  assert_exit 0 "json uncertain exit"
  assert_out_contains '"value":{"value":5,"error":0.134629120178},"unit":"m/s"' "json uncertain payload"
}

# ---------------------------------------------------------------------------
# Chapter 14: Seeded Monte Carlo, terminal Braille/Bode plots, saveSvg & --format csv
# ---------------------------------------------------------------------------
chapter_plotting() {
  chapter_banner "Seeded Monte Carlo, Terminal Plotting (Braille/Bode), saveSvg & --format csv" \
    "Deterministic Xoshiro256**, |> stats, hist/plot/plotMulti/semilogx/bode, SVG & CSV export"

  step_label "Full Monte Carlo & terminal plotting showcase script (10_plotting_and_monte_carlo.calc)"
  run_calc -f "$SHOWCASE_DIR/10_plotting_and_monte_carlo.calc"
  assert_exit 0 "10_plotting_and_monte_carlo exit"
  assert_err_empty "10_plotting_and_monte_carlo clean stderr"
  assert_out_contains "50.0 mm" "Monte Carlo assembly mean"
  assert_out_contains "0.0729 mm" "Monte Carlo assembly stdev"
  assert_out_contains "50.121 mm" "Monte Carlo 95th percentile"
  assert_out_contains "0.1034 mm" "Monte Carlo IQR"
  assert_out_contains "[mm]" "Braille histogram unit label"
  assert_out_contains "exact" "plotMulti exact series legend"
  assert_out_contains "rk4" "plotMulti rk4 series legend"
  assert_out_contains "Magnitude [dB]" "Bode plot magnitude panel"
  assert_out_contains "Phase [deg]" "Bode plot phase panel"
  assert_out_contains "[Hz]" "Bode plot Hz axis unit"

  step_label "Export standalone SVG Bode plot via saveSvg"
  local svg_target="$TMP_DIR/bode_rc.svg"
  local svg_calc_path="$svg_target"
  if command -v cygpath >/dev/null 2>&1; then
    svg_calc_path="$(cygpath -m "$svg_target")"
  fi
  run_calc -e "saveSvg \"$svg_calc_path\" (bode (f -> 1 / (1 + (0+1i) * 2 * pi * f * (1 kOhm) * (1 µF))) (10 Hz) (10000 Hz))"
  assert_exit 0 "saveSvg exit"
  if [ -s "$svg_target" ] && grep -Fq '<svg xmlns="http://www.w3.org/2000/svg"' "$svg_target" && grep -Fq 'Bode Plot' "$svg_target"; then
    PASS_COUNT=$((PASS_COUNT + 1))
    printf '    %s[wrote %s (%d bytes)]%s\n' "$C_DIM" "$svg_target" "$(wc -c < "$svg_target" | tr -d ' ')" "$C_RESET"
  else
    FAIL_COUNT=$((FAIL_COUNT + 1))
    printf '  %sFAIL [saveSvg]%s SVG file missing or malformed\n' "$C_RED" "$C_RESET" >&2
  fi

  step_label "Structured CSV export (--format csv) for tables and records"
  run_calc --format csv -e "{ t: [0, 1, 2], v: [0, 9.8, 19.6] }"
  assert_exit 0 "csv record export exit"
  assert_out_contains "t,v" "csv header row"
  assert_out_contains "1,9.8" "csv data row 1"
  assert_out_contains "2,19.6" "csv data row 2"

  step_label "Standalone HTML5 notebook export (--format html -o) with MathML & inline SVG plots"
  local html_target="$TMP_DIR/plotting_notebook.html"
  run_calc --format html -f "$SHOWCASE_DIR/10_plotting_and_monte_carlo.calc" -o "$html_target"
  assert_exit 0 "html notebook export exit"
  assert_err_empty "html notebook clean stderr"
  if [ -s "$html_target" ] \
    && grep -Fq '<!DOCTYPE html>' "$html_target" \
    && grep -Fq '<math' "$html_target" \
    && grep -Fq '<svg' "$html_target"; then
    PASS_COUNT=$((PASS_COUNT + 1))
    printf '    %s[wrote %s (%d bytes)]%s\n' "$C_DIM" "$html_target" "$(wc -c < "$html_target" | tr -d ' ')" "$C_RESET"
  else
    FAIL_COUNT=$((FAIL_COUNT + 1))
    printf '  %sFAIL [--format html]%s HTML notebook missing <!DOCTYPE html>, <math, or <svg\n' "$C_RED" "$C_RESET" >&2
  fi

  step_label "GitHub-Flavored Markdown + LaTeX export (--format markdown -o)"
  local md_target="$TMP_DIR/autodiff_report.md"
  run_calc --format markdown -f "$SHOWCASE_DIR/09_autodiff_and_uncertainty.calc" -o "$md_target"
  assert_exit 0 "markdown notebook export exit"
  assert_err_empty "markdown notebook clean stderr"
  if [ -s "$md_target" ] \
    && grep -Fq '$$' "$md_target" \
    && grep -Fq '| --- |' "$md_target"; then
    PASS_COUNT=$((PASS_COUNT + 1))
    printf '    %s[wrote %s (%d bytes)]%s\n' "$C_DIM" "$md_target" "$(wc -c < "$md_target" | tr -d ' ')" "$C_RESET"
  else
    FAIL_COUNT=$((FAIL_COUNT + 1))
    printf '  %sFAIL [--format markdown]%s Markdown export missing $$ LaTeX or GFM table\n' "$C_RED" "$C_RESET" >&2
  fi
}

# ---------------------------------------------------------------------------
# Main dispatch
# ---------------------------------------------------------------------------
printf '%s%s=== calc Full-Capabilities Showcase & Dogfood Suite ===%s\n' "$C_BOLD" "$C_CYAN" "$C_RESET"
printf '%sBinary: %s%s\n' "$C_DIM" "$CALC_BIN" "$C_RESET"

for ch in "${SELECTED_CHAPTERS[@]}"; do
  case "$ch" in
    core)        chapter_core ;;
    formats)     chapter_formats ;;
    units)       chapter_units ;;
    complex)     chapter_complex ;;
    collections) chapter_collections ;;
    linalg)      chapter_linalg ;;
    data)        chapter_data ;;
    repl)        chapter_repl ;;
    config)      chapter_config ;;
    diagnostics) chapter_diagnostics ;;
    calculus)    chapter_calculus ;;
    spectral)    chapter_spectral ;;
    autodiff)    chapter_autodiff ;;
    plotting)    chapter_plotting ;;
    *)
      echo "Error: unknown chapter '$ch'. Run './scripts/demo.sh --list' to see valid chapters." >&2
      exit 2
      ;;
  esac
done

printf '\n%s========================================================================%s\n' "$C_CYAN" "$C_RESET"
if [ "$FAIL_COUNT" -eq 0 ]; then
  printf '%s%sDONE: %d/%d dogfood checks passed across %d chapter(s).%s\n' \
    "$C_BOLD" "$C_GREEN" "$PASS_COUNT" "$PASS_COUNT" "$CHAPTER_INDEX" "$C_RESET"
  exit 0
else
  printf '%s%sFAILED: %d passed, %d failed across %d chapter(s).%s\n' \
    "$C_BOLD" "$C_RED" "$PASS_COUNT" "$FAIL_COUNT" "$CHAPTER_INDEX" "$C_RESET" >&2
  if [ "$CHECK_MODE" -eq 1 ]; then
    exit 1
  fi
  exit 1
fi
