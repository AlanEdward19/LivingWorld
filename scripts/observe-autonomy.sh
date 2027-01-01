#!/usr/bin/env bash
# Uso: bash scripts/observe-autonomy.sh [anos] [seeds]. Mesmo conjunto de seeds na vila e no mapa regional.
set -euo pipefail
cd "$(dirname "$0")/.."
export LW_AUTONOMY_YEARS="${1:-13}" LW_AUTONOMY_COUNT="${2:-4}"
if (( $# > 2 )) || ! [[ "$LW_AUTONOMY_YEARS" =~ ^[1-9][0-9]{0,2}$ && "$LW_AUTONOMY_COUNT" =~ ^[1-9][0-9]?$ ]]; then
  echo "uso: observe-autonomy.sh [1..999 anos] [1..99 seeds]" >&2
  exit 2
fi
mkdir -p artifacts
out="$(mktemp "$PWD/artifacts/autonomy.XXXXXX")"
trap 'rm -f "$out"' EXIT
export LW_AUTONOMY_OUT="$out"
if command -v cygpath >/dev/null; then LW_AUTONOMY_OUT="$(cygpath -m "$out")"; fi
bash scripts/test.sh --project longrunning --filter FullyQualifiedName~AutonomyReport
test -s "$out"
mv "$out" artifacts/autonomy.json
echo "artifacts/autonomy.json"
