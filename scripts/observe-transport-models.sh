#!/usr/bin/env bash
# Uso: bash scripts/observe-transport-models.sh [anos] [sementes por braço] [primeira seed]
set -euo pipefail
cd "$(dirname "$0")/.."
export LW_MODELS_YEARS="${1:-10}" LW_MODELS_SEEDS="${2:-8}" LW_MODELS_FIRST="${3:-1}"
if (( $# > 3 )) || ! [[ "$LW_MODELS_YEARS" =~ ^[1-9][0-9]?$ && "$LW_MODELS_SEEDS" =~ ^[1-9][0-9]?$ && "$LW_MODELS_FIRST" =~ ^[1-9][0-9]{0,3}$ ]]; then
  echo "uso: observe-transport-models.sh [1..99 anos] [1..99 sementes] [1..9999 primeira seed]" >&2
  exit 2
fi
mkdir -p artifacts
out="$(mktemp "$PWD/artifacts/transport-models.XXXXXX")"
trap 'rm -f "$out"' EXIT
export LW_MODELS_OUT="$out"
if command -v cygpath >/dev/null; then LW_MODELS_OUT="$(cygpath -m "$out")"; fi
bash scripts/test.sh --project longrunning --filter 'FullyQualifiedName~TransportModelReport.Observe'
test -s "$out"
mv "$out" artifacts/transport-models.json
echo "artifacts/transport-models.json"
