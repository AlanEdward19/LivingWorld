#!/usr/bin/env bash
# Testes do cliente Godot (headless). Uso: bash scripts/client-test.sh [--filter arquivo::teste | --files a,b | --part k/N]
#   --part k/N  só os arquivos da parte k, dividida por duração (tests/weights/client.tsv, #1329); LW_CLIENT_LOG guarda a saída
# Fora do verify.sh (ADR-0022): o gate .NET não depende do Godot. Godot em GODOT_BIN ou /Applications/Godot_mono.app.
# #587: roda por scripts/godot-dev.sh, com `user://` isolado numa pasta temporária apagada no fim (LW_USER_DIR troca e mantém):
# os arquivos de teste e os logs nunca vão para a pasta do jogador. Sem --filter, roda também scripts/test-isolated-user.sh.
set -euo pipefail
cd "$(dirname "$0")/.."
GODOT="${GODOT_BIN:-/Applications/Godot_mono.app/Contents/MacOS/Godot}"
[ -x "$GODOT" ] || { echo "Godot não encontrado: defina GODOT_BIN" >&2; exit 2; }
FILTER=(); PART=""
while [ $# -gt 0 ]; do case "$1" in
  --filter) FILTER=(--filter "${2:?--filter exige arquivo::teste}"); shift;;
  --files) FILTER=(--files "${2:?--files exige arquivo,arquivo}"); shift;;
  --part) PART="${2:?--part exige k/N}"; shift;;
  *) echo "arg desconhecido: $1" >&2; exit 2;;
esac; shift; done
OUT="$(mktemp)"; trap 'rm -f "$OUT"' EXIT
if [ -n "$PART" ]; then
  (cd client/godot/tests && ls test_*.gd) | grep -vx test_base.gd | sed 's/\.gd$//' > "$OUT"
  MINE="$(python3 scripts/test-parts.py plan "$OUT" tests/weights/client.tsv "$PART" | tr -d '\r' | paste -sd, -)"
  [ -n "$MINE" ] || exit 1
  FILTER=(--files "$MINE")
fi
set +e
GODOT_BIN="$GODOT" bash scripts/godot-dev.sh --headless --path client/godot --script res://tests/run.gd -- ${FILTER[@]+"${FILTER[@]}"} 2>&1 | tee "$OUT"
CODE=${PIPESTATUS[0]}
set -e
[ -z "${LW_CLIENT_LOG:-}" ] || cp "$OUT" "$LW_CLIENT_LOG"
# Erro de script/parse da engine não derruba o teste sozinho: trate como falha do gate.
if grep -qE "SCRIPT ERROR|Parse Error" "$OUT"; then echo "client-test: erro de script da engine" >&2; exit 1; fi
[ "$CODE" = 0 ] || exit "$CODE"
case "$PART" in ""|1/*) ;; *) exit 0;; esac # a prova da pasta do jogador roda uma vez, na parte 1
[ -z "$PART" ] && [ "${#FILTER[@]}" -gt 0 ] || GODOT_BIN="$GODOT" bash scripts/test-isolated-user.sh
