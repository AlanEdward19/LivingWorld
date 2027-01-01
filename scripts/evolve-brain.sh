#!/usr/bin/env bash
# Uso: bash scripts/evolve-brain.sh [dias] [gerações]. Saída em artifacts/brain-evolution.json.
set -euo pipefail
cd "$(dirname "$0")/.."
export LW_EVOLVE_DAYS="${1:-30}" LW_EVOLVE_GENERATIONS="${2:-2}"
for n in "$LW_EVOLVE_DAYS" "$LW_EVOLVE_GENERATIONS"; do
  [[ "$n" =~ ^[1-9][0-9]{0,3}$ ]] || { echo "esperado inteiro de 1 a 9999" >&2; exit 2; }
done
mkdir -p artifacts
out="$(mktemp "$PWD/artifacts/brain-evolution.XXXXXX")"
trap 'rm -f "$out"' EXIT
export LW_EVOLVE_OUT="$out"
if command -v cygpath >/dev/null; then LW_EVOLVE_OUT="$(cygpath -m "$LW_EVOLVE_OUT")"; fi
bash scripts/test.sh --project longrunning --filter 'FullyQualifiedName~BrainEvolutionReport|FullyQualifiedName~FamilyObservationTests'
test -s "$out"
mv "$out" artifacts/brain-evolution.json
cat artifacts/brain-evolution.json
