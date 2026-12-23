#!/usr/bin/env bash
# #60: testa scripts/llm-benchmark.sh contra um servidor falso local (scripts/fake-anthropic.py), sem rede e sem credencial: os 20
# turnos do roteiro chegam ao servidor, a resposta fora do schema e a ação proibida contam como rejeitadas, o erro 500 como reserva,
# e o relatório (texto e JSON) diz as taxas certas. Entra no verify.sh, depois do build.sh. Uso: bash scripts/test-llm-benchmark.sh [--build]
set -uo pipefail
cd "$(dirname "$0")/.."
PY="$(command -v python3 || command -v python || true)"
[ -n "$PY" ] || { echo "test-llm-benchmark: python3 não encontrado" >&2; exit 1; }
TMP="$(mktemp -d)"
SERVER=""
cleanup() { [ -n "$SERVER" ] && kill "$SERVER" 2>/dev/null; rm -rf "$TMP"; }
trap cleanup EXIT
"$PY" scripts/fake-anthropic.py "$TMP/port" "$TMP/count" &
SERVER=$!
for _ in $(seq 1 100); do [ -s "$TMP/port" ] && break; sleep 0.1; done
[ -s "$TMP/port" ] || { echo "test-llm-benchmark: o servidor falso não subiu" >&2; exit 1; }
BUILD=--no-build; [ "${1:-}" = --build ] && BUILD=""
# O guarda de rede do gate (LW_BLOCK_EGRESS) barraria até o localhost: o benchmark aqui fala só com o servidor falso.
OUT="$(env -u LW_BLOCK_EGRESS bash scripts/llm-benchmark.sh $BUILD --base-url "http://127.0.0.1:$(cat "$TMP/port")" --json "$TMP/report.json" 2>&1)"
CODE=$?
fails=0
# #1062: sem cano: com pipefail, o grep -q que acha cedo mata o printf por SIGPIPE e a asserção certa reprova.
expect() { if grep -qF -- "$2" <<< "$OUT"; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$2]"; fails=$((fails + 1)); fi; }
[ "$CODE" = 0 ] || { echo "FAIL - o benchmark saiu com $CODE"; fails=$((fails + 1)); }
expect "20 turnos, 17 pelo Claude" "turnos 20 · pelo Claude 17"
expect "taxa de reserva" "reserva 3 (15.0 %)"
expect "taxa de rejeitadas" "rejeitadas 2 (10.0 %)"
expect "motivos" "reservas: error 1, invalid 2"
expect "tokens das 19 respostas cobradas (o 500 não cobra)" "tokens: entrada 5700 · saída 760 · cache 19000"
[ "$(cat "$TMP/count" 2>/dev/null)" = 20 ] || { echo "FAIL - o servidor recebeu $(cat "$TMP/count" 2>/dev/null) pedidos, esperado 20"; fails=$((fails + 1)); }
grep -q '"rejectedRate": 0.1' "$TMP/report.json" 2>/dev/null || { echo "FAIL - relatório JSON sem rejectedRate 0.1"; fails=$((fails + 1)); }
if [ "$fails" = 0 ]; then echo "test-llm-benchmark: OK"; else printf '%s\n' "$OUT" >&2; echo "test-llm-benchmark: $fails falha(s)" >&2; fi
exit "$fails"
