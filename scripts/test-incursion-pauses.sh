#!/usr/bin/env bash
# #691: o medidor da parada na colisão (incursion-pauses.py) não perde a última parada nem a esconde num erro do status. Sem API nem .NET. Entra no verify.sh. Uso: bash scripts/test-incursion-pauses.sh
set -euo pipefail
cd "$(dirname "$0")"
PY="$(command -v python3 || command -v python || true)"; "$PY" -c "" 2>/dev/null || PY=python
"$PY" incursion-pauses.py selftest
