#!/usr/bin/env bash
# #1466: anos por segundo do motor nos mundos do menu, e quanto custam a projeção e a gravação ao lado dele.
# Uso: bash scripts/long-span.sh [--api] [--worlds a,b] [--days N] [--seconds N] [--warm N]
#   sem --api, o motor sozinho e o custo de cada parte (60 dias depois de 10 de aquecimento); com --api, o laço de verdade com a API no ar
#   e o disco (4 s cada caso, ~2 min): o de antes e o «Máximo», sem cliente e com o mundo e uma cidade abertos. Padrão: vila, cidade média e metrópole
# Meça com a máquina quieta. Não é gate.
set -euo pipefail
cd "$(dirname "$0")/.."
WHAT=LongSpanReport.Report; EXT=""
while [ $# -gt 0 ]; do case "$1" in
  --api) WHAT=LongSpanReport.Api_report; EXT=".api";;
  --seconds) export LW_SPAN_SECONDS="${2:?--seconds exige um número}"; shift;;
  --worlds) export LW_SPAN_WORLDS="${2:?--worlds exige uma lista}"; shift;;
  --days) export LW_SPAN_DAYS="${2:?--days exige um número}"; shift;;
  --warm) export LW_SPAN_WARM="${2:?--warm exige um número}"; shift;;
  *) echo "arg desconhecido: $1" >&2; exit 2;;
esac; shift; done
OUT="$(mktemp)"; trap 'rm -f "$OUT" "$OUT.log" "$OUT.api"' EXIT
if ! LW_SPAN_OUT="$OUT" bash scripts/test.sh --project longrunning --heavy --filter "FullyQualifiedName~$WHAT" >"$OUT.log" 2>&1; then
  tail -30 "$OUT.log" >&2; exit 1
fi
cat "$OUT$EXT"
