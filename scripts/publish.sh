#!/usr/bin/env bash
# Publish calc as the self-contained NativeAOT binary used for release and §18 startup checks.
# Usage: ./scripts/publish.sh [runtime-id] [output-directory]
set -euo pipefail
cd "$(dirname "$0")/.."

detect_rid() {
  local os arch
  os=$(uname -s)
  arch=$(uname -m)
  case "${os}-${arch}" in
    Darwin-arm64) echo "osx-arm64" ;;
    Darwin-x86_64) echo "osx-x64" ;;
    Linux-x86_64) echo "linux-x64" ;;
    Linux-aarch64|Linux-arm64) echo "linux-arm64" ;;
    MINGW*|MSYS*|CYGWIN*) echo "win-x64" ;;
    *)
      echo "cannot infer a .NET runtime identifier for ${os}-${arch}; pass one explicitly" >&2
      exit 2
      ;;
  esac
}

rid="${1:-$(detect_rid)}"
output="${2:-dist/${rid}}"

dotnet publish src/Calc.Cli \
  -c Release \
  -r "${rid}" \
  -p:PublishAot=true \
  -p:StripSymbols=true \
  -o "${output}"

case "${rid}" in
  win-*) binary="${output}/calc.exe" ;;
  *)     binary="${output}/calc" ;;
esac
[ -x "${binary}" ] || { echo "publish: ${binary} was not created" >&2; exit 1; }
[ "$("${binary}" -e '2 + 2' | tr -d '\r')" = "4" ] || { echo "publish: binary smoke test failed" >&2; exit 1; }
echo "publish: PASS binary=${binary} rid=${rid}"
