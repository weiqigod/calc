#!/usr/bin/env bash
# Deterministic parser acceptance fuzzing. Defaults to the normative spec §22 run.
# Usage: ./scripts/parser-fuzz.sh [cases] [seed]
set -euo pipefail
cd "$(dirname "$0")/.."

cases="${1:-1000000}"
seed="${2:-12648430}"

CALC_PARSER_FUZZ_CASES="${cases}" \
CALC_PARSER_FUZZ_SEED="${seed}" \
dotnet test tests/Calc.Core.Tests/Calc.Core.Tests.csproj \
  -m:1 \
  --filter 'FullyQualifiedName~ParserFuzzTests' \
  --logger 'console;verbosity=normal'
