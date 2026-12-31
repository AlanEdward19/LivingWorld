#!/usr/bin/env bash
# Perfil por sistema do tick (#158): onde vão o tempo e os bytes, e os contadores de despertar.
# Uso: bash scripts/profile.sh [--pop N] [--ticks N] [--village ANOS] [--world ID]   (padrão: 1000 NPCs, 720 ticks, fixture de escala, seed 42)
# --village ANOS: a vila padrão (ScenarioRunner.Create(42)) depois de ANOS anos, o mundo dos testes de cenário (AD-167).
# --world ID: um mundo do menu, com tudo ligado (vila-pequena, cidade-media, grande-metropole; #1466).
# No fim, as maiores linhas da tabela "ação antes → depois" (#152); LW_PROFILE_TRANSITIONS=N mostra N de cada lado (padrão 8).
# LW_PROFILE_POWERS=1 liga os poderes do cenário de referência (AD-156).
# As parcelas fecham com o total; o que o relógio gasta sem sistema aparece como "fora dos sistemas". Não é gate: o teto por sistema é o
# SystemCostTests (docs/domain/system-costs.md). Para comparar antes/depois com mediana use scripts/compare-simulation-cost.sh.
# Mede em regime (JIT sem atraso de contagem, #158) e imprime o modo.
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_TC_CallCountingDelayMs="${DOTNET_TC_CallCountingDelayMs-0}"
POP=1000; TICKS=720; VILLAGE=0
while [ $# -gt 0 ]; do case "$1" in
  --pop) POP="${2:?--pop exige um número}"; shift;;
  --ticks) TICKS="${2:?--ticks exige um número}"; shift;;
  --village) VILLAGE="${2:?--village exige anos}"; shift;;
  --world) export LW_PROFILE_PERIOD="${2:?--world exige o id do período}"; shift;;
  *) echo "arg desconhecido: $1" >&2; exit 2;;
esac; shift; done
OUT="$(mktemp)"
trap 'rm -f "$OUT" "$OUT.log"' EXIT
if ! LW_PROFILE_OUT="$OUT" LW_PROFILE_POP="$POP" LW_PROFILE_TICKS="$TICKS" LW_PROFILE_VILLAGE_YEARS="$VILLAGE" \
    bash scripts/test.sh --project longrunning --heavy --filter "FullyQualifiedName~SystemProfileHarness" >"$OUT.log" 2>&1; then
  tail -30 "$OUT.log" >&2
  exit 1
fi
cat "$OUT"
