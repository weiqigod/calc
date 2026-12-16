#!/usr/bin/env bash
#
# scripts/package-vscode.sh — Package editors/vscode/ into a VS Code .vsix archive.
#
# Uses `vsce package` when installed on PATH, or falls back to a zero-dependency
# Python 3 OPC (Open Packaging Conventions) .vsix packager producing a standards-
# compliant archive installable via `code --install-extension`.
#
# Usage:
#   ./scripts/package-vscode.sh                    Package using editors/vscode/package.json version
#   ./scripts/package-vscode.sh --version 2.0.0    Override output .vsix version
#   ./scripts/package-vscode.sh --out dist/release Override output directory

set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

EXT_DIR="editors/vscode"
OUT_DIR="dist/release"
VERSION_OVERRIDE=""

usage() {
  cat <<'EOF'
Usage: ./scripts/package-vscode.sh [OPTIONS]

Package the zero-dependency Calc VS Code extension into a .vsix file.

Options:
  --version <ver>   Override version in the packaged .vsix (default: package.json version)
  --out <dir>       Output directory (default: dist/release)
  -h, --help        Show this help
EOF
}

while [ $# -gt 0 ]; do
  case "$1" in
    --version)
      if [ $# -lt 2 ]; then
        echo "Error: --version requires a value" >&2
        exit 2
      fi
      VERSION_OVERRIDE="$2"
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

if [ ! -f "${EXT_DIR}/package.json" ]; then
  echo "Error: ${EXT_DIR}/package.json not found." >&2
  exit 1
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

PYTHON="$(find_python)"
PKG_NAME="$("$PYTHON" -c 'import json; print(json.load(open("editors/vscode/package.json"))["name"])')"
PKG_VER="$("$PYTHON" -c 'import json; print(json.load(open("editors/vscode/package.json"))["version"])')"
VERSION="${VERSION_OVERRIDE:-$PKG_VER}"

mkdir -p "${OUT_DIR}"
OUT_FILE="${OUT_DIR}/${PKG_NAME}-${VERSION}.vsix"

if command -v vsce >/dev/null 2>&1 && [ -z "${VERSION_OVERRIDE}" ]; then
  echo "Packaging ${EXT_DIR} via vsce -> ${OUT_FILE}"
  (
    cd "${EXT_DIR}"
    vsce package --no-dependencies --out "${ROOT}/${OUT_FILE}"
  )
else
  echo "Packaging ${EXT_DIR} via zero-dependency Python 3 OPC packager -> ${OUT_FILE}"
  "$PYTHON" - "${ROOT}/${EXT_DIR}" "${ROOT}/LICENSE" "${ROOT}/${OUT_FILE}" "${VERSION}" <<'PY'
import json
import os
import sys
import zipfile
from xml.sax.saxutils import escape

ext_dir, license_path, out_file, version = sys.argv[1:5]

with open(os.path.join(ext_dir, "package.json"), "r", encoding="utf-8") as f:
    pkg = json.load(f)

pkg_for_zip = dict(pkg)
pkg_for_zip["version"] = version

name = pkg["name"]
display_name = pkg.get("displayName", name)
description = pkg.get("description", "")
publisher = pkg.get("publisher", "calc")
engine = pkg.get("engines", {}).get("vscode", "^1.85.0")
categories = ",".join(pkg.get("categories", []))
tags = ",".join(pkg.get("keywords", []))

excluded_dirs = {"test", "node_modules", ".git", "__pycache__"}
excluded_files = {".DS_Store", "Thumbs.db"}

extension_files = []
seen_exts = {".json", ".js", ".md", ".txt", ".vsixmanifest", ".xml"}

for dirpath, dirnames, filenames in os.walk(ext_dir):
    dirnames[:] = sorted(d for d in dirnames if d not in excluded_dirs)
    for fname in sorted(filenames):
        if fname in excluded_files or fname.endswith(".vsix"):
            continue
        full = os.path.join(dirpath, fname)
        rel = os.path.relpath(full, ext_dir).replace(os.sep, "/")
        _, ext = os.path.splitext(fname)
        if ext:
            seen_exts.add(ext.lower())
        extension_files.append((full, f"extension/{rel}"))

has_license = any(arc == "extension/LICENSE" for _, arc in extension_files)
include_root_license = (not has_license) and os.path.isfile(license_path)

content_type_map = {
    ".json": "application/json",
    ".js": "application/javascript",
    ".md": "text/markdown",
    ".txt": "text/plain",
    ".vsixmanifest": "text/xml",
    ".xml": "text/xml",
    ".png": "image/png",
    ".svg": "image/svg+xml",
    ".css": "text/css",
    ".html": "text/html",
}

ct_lines = [
    '<?xml version="1.0" encoding="utf-8"?>',
    '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">',
]
for ext in sorted(seen_exts):
    ct = content_type_map.get(ext, "application/octet-stream")
    ct_lines.append(f'  <Default Extension="{escape(ext)}" ContentType="{ct}"/>')
if has_license or include_root_license:
    ct_lines.append('  <Override PartName="/extension/LICENSE" ContentType="text/plain"/>')
ct_lines.append("</Types>")
content_types_xml = "\n".join(ct_lines) + "\n"

assets = [
    '    <Asset Type="Microsoft.VisualStudio.Code.Manifest" Path="extension/package.json" Addressable="true" />',
]
if any(arc == "extension/README.md" for _, arc in extension_files):
    assets.append(
        '    <Asset Type="Microsoft.VisualStudio.Services.Content.Details" Path="extension/README.md" Addressable="true" />'
    )
if has_license or include_root_license:
    assets.append(
        '    <Asset Type="Microsoft.VisualStudio.Services.Content.License" Path="extension/LICENSE" Addressable="true" />'
    )

license_elem = "    <License>extension/LICENSE</License>\n" if (has_license or include_root_license) else ""

manifest_xml = f"""<?xml version="1.0" encoding="utf-8"?>
<PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011" xmlns:d="http://schemas.microsoft.com/developer/vsx-schema-design/2011">
  <Metadata>
    <Identity Language="en-US" Id="{escape(name)}" Version="{escape(version)}" Publisher="{escape(publisher)}" />
    <DisplayName>{escape(display_name)}</DisplayName>
    <Description xml:space="preserve">{escape(description)}</Description>
    <Tags>{escape(tags)}</Tags>
    <Categories>{escape(categories)}</Categories>
    <GalleryFlags>Public</GalleryFlags>
    <Properties>
      <Property Id="Microsoft.VisualStudio.Code.Engine" Value="{escape(engine)}" />
      <Property Id="Microsoft.VisualStudio.Code.ExtensionDependencies" Value="" />
      <Property Id="Microsoft.VisualStudio.Code.ExtensionPack" Value="" />
      <Property Id="Microsoft.VisualStudio.Code.ExtensionKind" Value="workspace" />
    </Properties>
{license_elem}  </Metadata>
  <Installation>
    <InstallationTarget Id="Microsoft.VisualStudio.Code" />
  </Installation>
  <Dependencies />
  <Assets>
{chr(10).join(assets)}
  </Assets>
</PackageManifest>
"""

with zipfile.ZipFile(out_file, "w", compression=zipfile.ZIP_DEFLATED) as zf:
    zf.writestr("[Content_Types].xml", content_types_xml.encode("utf-8"))
    zf.writestr("extension.vsixmanifest", manifest_xml.encode("utf-8"))
    for full, arc in extension_files:
        if arc == "extension/package.json":
            zf.writestr(arc, (json.dumps(pkg_for_zip, indent=2) + "\n").encode("utf-8"))
        else:
            zf.write(full, arc)
    if include_root_license:
        zf.write(license_path, "extension/LICENSE")

print(f"vsix: PASS wrote {out_file} ({os.path.getsize(out_file)} bytes)")
PY
fi
