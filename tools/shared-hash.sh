#!/usr/bin/env bash
# Writes shared/SHA256SUMS (the SHA-256 of every file under shared/, sorted by path), or with --check verifies it.
# It checks this repository's shared/ only: wpf-nt-designer's shared/ is a separate client.
set -euo pipefail
cd "$(dirname "$0")/../shared"

sums() {
  # Build output and installed packages are not part of the shared sources.
  find . -type f ! -name SHA256SUMS ! -path '*/node_modules/*' ! -path './web-client/dist/*' -print0 | LC_ALL=C sort -z |
    while IFS= read -r -d '' f; do
      # Only the hash is taken from the tool: sha256sum on Windows marks paths with '*' (binary mode).
      if command -v sha256sum >/dev/null; then h=$(sha256sum "$f"); else h=$(shasum -a 256 "$f"); fi
      printf '%s  %s\n' "${h%% *}" "$f"
    done
}

if [ "${1:-}" = "--check" ]; then
  if ! diff <(sums) SHA256SUMS; then
    echo "shared/SHA256SUMS is out of date: run tools/shared-hash.sh." >&2
    exit 1
  fi
  echo "shared/ matches SHA256SUMS."
else
  sums > SHA256SUMS
  echo "shared/SHA256SUMS updated."
fi
