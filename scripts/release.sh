#!/usr/bin/env bash
#
# scripts/release.sh — Cross-platform NativeAOT release builder & archiver for calc.
#
# Targets: osx-arm64, linux-x64, linux-arm64, win-x64
# Produces:
#   dist/release/calc-<version>-<rid>.tar.gz   (macOS / Linux)
#   dist/release/calc-<version>-win-x64.zip    (Windows)
#   dist/release/SHA256SUMS.txt
#
# Usage:
#   ./scripts/release.sh                          Build & archive for host RID (v2.0.0)
#   ./scripts/release.sh --rid linux-x64          Build & archive for a specific RID
#   ./scripts/release.sh --all                    Build & archive all 4 release RIDs
#   ./scripts/release.sh --version 2.0.0 --all    Set explicit release version
#   ./scripts/release.sh --dry-run --all          Print planned commands & artifacts without building

set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

SUPPORTED_RIDS=(osx-arm64 linux-x64 linux-arm64 win-x64)
VERSION="2.0.0"
DRY_RUN=0
BUILD_ALL=0
SELECTED_RIDS=()
OUT_DIR="dist/release"

usage() {
  cat <<'EOF'
Usage: ./scripts/release.sh [OPTIONS]

Build self-contained NativeAOT release archives and SHA256SUMS.txt for calc.

Options:
  --rid <rid>       Target runtime identifier (repeatable). Supported:
                    osx-arm64, linux-x64, linux-arm64, win-x64
                    (defaults to current host RID)
  --all             Build and package all 4 supported RIDs
  --version <ver>   Release version string (default: 2.0.0)
  --out <dir>       Output directory for archives (default: dist/release)
  --dry-run         Print planned commands and artifacts without invoking dotnet
  -h, --help        Show this help
EOF
}

detect_host_rid() {
  local os arch
  os="$(uname -s)"
  arch="$(uname -m)"
  case "${os}-${arch}" in
    Darwin-arm64)            echo "osx-arm64" ;;
    Linux-x86_64)            echo "linux-x64" ;;
    Linux-aarch64|Linux-arm64) echo "linux-arm64" ;;
    MINGW*|MSYS*|CYGWIN*)    echo "win-x64" ;;
    *)
      echo "Error: cannot infer a supported release RID for ${os}-${arch}; pass --rid explicitly." >&2
      exit 2
      ;;
  esac
}

validate_rid() {
  local candidate="$1"
  for r in "${SUPPORTED_RIDS[@]}"; do
    if [ "$r" = "$candidate" ]; then
      return 0
    fi
  done
  echo "Error: unsupported RID '${candidate}'. Supported RIDs: ${SUPPORTED_RIDS[*]}" >&2
  exit 2
}

while [ $# -gt 0 ]; do
  case "$1" in
    --rid)
      if [ $# -lt 2 ]; then
        echo "Error: --rid requires a value" >&2
        exit 2
      fi
      validate_rid "$2"
      SELECTED_RIDS+=("$2")
      shift 2
      ;;
    --all)
      BUILD_ALL=1
      shift
      ;;
    --version)
      if [ $# -lt 2 ]; then
        echo "Error: --version requires a value" >&2
        exit 2
      fi
      VERSION="$2"
      shift 2
      ;;
    --out)
      if [ $# -lt 2 ]; then
        echo "Error: --out requires a value" >&2
        exit 2
      fi
      OUT_DIR="$2"
      shift 2
      ;;
    --dry-run)
      DRY_RUN=1
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "Error: unknown option '$1'" >&2
      usage >&2
      exit 2
      ;;
  esac
done

if [ "$BUILD_ALL" -eq 1 ]; then
  SELECTED_RIDS=("${SUPPORTED_RIDS[@]}")
elif [ "${#SELECTED_RIDS[@]}" -eq 0 ]; then
  SELECTED_RIDS=("$(detect_host_rid)")
fi

find_python() {
  for py in python3 python; do
    if command -v "$py" >/dev/null 2>&1 && "$py" --version >/dev/null 2>&1; then
      echo "$py"
      return 0
    fi
  done
  echo "Error: python3/python not found on PATH." >&2
  return 1
}

sha256_file() {
  local file="$1"
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$file"
  elif command -v shasum >/dev/null 2>&1; then
    shasum -a 256 "$file"
  else
    local py
    py="$(find_python)"
    "$py" -c '
import hashlib, sys
p = sys.argv[1]
h = hashlib.sha256()
with open(p, "rb") as f:
    for chunk in iter(lambda: f.read(65536), b""):
        h.update(chunk)
print(f"{h.hexdigest()}  {p}")
' "$file"
  fi
}

echo "calc release packager v${VERSION}"
echo "Output directory: ${OUT_DIR}"
echo "Target RIDs: ${SELECTED_RIDS[*]}"
if [ "$DRY_RUN" -eq 1 ]; then
  echo "Mode: DRY RUN (no builds or archives will be written)"
fi
echo ""

ARTIFACTS=()

if [ "$DRY_RUN" -eq 0 ]; then
  mkdir -p "$OUT_DIR"
  STAGE_ROOT="$(mktemp -d "${TMPDIR:-/tmp}/calc-release.XXXXXX")"
  trap 'rm -rf "$STAGE_ROOT"' EXIT
fi

for rid in "${SELECTED_RIDS[@]}"; do
  pkg_name="calc-${VERSION}-${rid}"
  if [ "$rid" = "win-x64" ]; then
    bin_name="calc.exe"
    archive_name="${pkg_name}.zip"
  else
    bin_name="calc"
    archive_name="${pkg_name}.tar.gz"
  fi

  publish_dir="dist/publish/${rid}"
  archive_path="${OUT_DIR}/${archive_name}"
  ARTIFACTS+=("${archive_name}")

  echo "==> [${rid}] ${archive_path}"
  if [ "$DRY_RUN" -eq 1 ]; then
    echo "    dotnet publish src/Calc.Cli -c Release -r ${rid} -p:PublishAot=true -p:StripSymbols=true -p:Version=${VERSION} -o ${publish_dir}"
    echo "    stage: ${pkg_name}/${bin_name}, ${pkg_name}/LICENSE, ${pkg_name}/README.md"
    if [ "$rid" = "win-x64" ]; then
      echo "    archive: zip -> ${archive_path}"
    else
      echo "    archive: tar -czf ${archive_path} -C <stage> ${pkg_name}"
    fi
    continue
  fi

  dotnet publish src/Calc.Cli \
    -c Release \
    -r "${rid}" \
    -p:PublishAot=true \
    -p:StripSymbols=true \
    -p:Version="${VERSION}" \
    -o "${publish_dir}"

  built_bin="${publish_dir}/${bin_name}"
  if [ ! -f "${built_bin}" ]; then
    echo "Error: expected published binary '${built_bin}' was not produced." >&2
    exit 1
  fi

  stage_dir="${STAGE_ROOT}/${pkg_name}"
  mkdir -p "${stage_dir}"
  cp "${built_bin}" "${stage_dir}/${bin_name}"
  if [ "$rid" != "win-x64" ]; then
    chmod +x "${stage_dir}/${bin_name}"
  fi
  cp LICENSE "${stage_dir}/LICENSE"
  cp README.md "${stage_dir}/README.md"

  if [ "$rid" = "win-x64" ]; then
    py="$(find_python)"
    "$py" -c '
import os, sys, zipfile
stage_root, pkg_name, out_zip = sys.argv[1], sys.argv[2], sys.argv[3]
src_dir = os.path.join(stage_root, pkg_name)
with zipfile.ZipFile(out_zip, "w", compression=zipfile.ZIP_DEFLATED) as zf:
    for root, _, files in os.walk(src_dir):
        for name in sorted(files):
            full = os.path.join(root, name)
            rel = os.path.relpath(full, stage_root)
            zf.write(full, rel)
' "${STAGE_ROOT}" "${pkg_name}" "${archive_path}"
  else
    tar -czf "${archive_path}" -C "${STAGE_ROOT}" "${pkg_name}"
  fi

  echo "    created ${archive_path}"
done

checksum_file="${OUT_DIR}/SHA256SUMS.txt"
echo ""
echo "==> Checksums: ${checksum_file}"
if [ "$DRY_RUN" -eq 1 ]; then
  echo "    sha256sum ${ARTIFACTS[*]} > ${checksum_file}"
  echo ""
  echo "release: DRY RUN COMPLETE (${#ARTIFACTS[@]} planned archive(s) + SHA256SUMS.txt)"
  exit 0
fi

(
  cd "${OUT_DIR}"
  : > SHA256SUMS.txt
  for art in "${ARTIFACTS[@]}"; do
    sha256_file "${art}" >> SHA256SUMS.txt
  done
)
cat "${checksum_file}"
echo ""
echo "release: PASS (${#ARTIFACTS[@]} archive(s) packaged in ${OUT_DIR})"
