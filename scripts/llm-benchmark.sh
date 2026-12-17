#!/usr/bin/env bash
# #60: benchmark da conversa com os NPCs pela conta Claude DO JOGADOR. Fora do gate: quem roda é o jogador, no computador dele,
# com o login dele (`ant auth login`, ou ANTHROPIC_API_KEY); o projeto não tem conta nem chave. Roda conversas sintéticas fixas
# (saudação, NPC cansado, injeção, texto longo, pedido fora do que o motor deixa) pelo mesmo funil do jogo e reporta latência por
# turno (p50/p95/máx), taxa de reserva (resposta pelas regras), taxa de resposta rejeitada pelo motor e tokens gastos.
# Uso: bash scripts/llm-benchmark.sh [--base-url URL] [--model ID] [--rounds N] [--json saida.json] [--no-build]
#   --base-url  outro servidor (localhost = servidor de teste: nenhuma credencial é usada). Padrão: a API da Anthropic.
#   --rounds    quantas vezes repetir o roteiro (1 a 20; 20 turnos por rodada)
# Gasta tokens da conta de quem roda (~20 chamadas curtas por rodada no claude-haiku-5-5). Testado com servidor falso em
# scripts/test-llm-benchmark.sh (entra no verify.sh).
set -euo pipefail
cd "$(dirname "$0")/.."
NOBUILD=0; ARGS=()
for a in "$@"; do if [ "$a" = --no-build ]; then NOBUILD=1; else ARGS+=("$a"); fi; done
[ "${LW_BLOCK_EGRESS:-}" = 1 ] && echo "llm-benchmark: LW_BLOCK_EGRESS=1: a rede está bloqueada, toda conversa vai cair nas regras (offline)" >&2
[ "$NOBUILD" = 1 ] || dotnet build src/LivingWorld.Workers -c Release --nologo -warnaserror -v quiet
dotnet src/LivingWorld.Workers/bin/Release/net10.0/LivingWorld.Workers.dll llm-benchmark ${ARGS[@]+"${ARGS[@]}"}
