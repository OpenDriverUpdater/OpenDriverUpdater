#!/usr/bin/env bash
# Verify exactly the standalone executable that will be published, with no
# neighboring DLLs/native files. Bundle extraction is confined to a temp directory.
set -euo pipefail
if [[ "$#" -ne 1 || ! -f "$1" ]]; then
  echo "Usage: $0 /path/to/published/odu" >&2
  exit 2
fi
temp="$(mktemp -d)"
trap 'rm -rf "$temp"' EXIT
cp -- "$1" "$temp/odu"
chmod u+x "$temp/odu"
cd "$temp"
output="$(DOTNET_BUNDLE_EXTRACT_BASE_DIR="$temp/extract" ./odu discover-updates --providers)"
printf '%s\n' "$output"
grep -Fq '[SystemPackage]' <<<"$output"
# Microsoft.Data.Sqlite is a project dependency. A prior single-file publish
# put this native library alongside odu, but the release uploaded only odu.
# Check extraction from the isolated bundle, never initialize or write a DB.
if [[ ! -d "$temp/extract" ]] ||
   [[ -z "$(find "$temp/extract" -type f -name libe_sqlite3.so -print -quit)" ]]; then
  echo "Standalone artifact did not extract its bundled SQLite native library" >&2
  exit 1
fi
