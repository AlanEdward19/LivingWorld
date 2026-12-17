#!/usr/bin/env bash
# Gera o ícone do jogo (#510): client/godot/icon/icon.ico (Windows, 16 a 256 px) e icon.icns (macOS, 16 a 1024 px) a partir
# de icon.svg (48 px para cima) e icon_small.svg (16 a 32 px), pelo próprio Godot (client/godot/tools/make_icon.gd), sem
# ferramenta externa. Rode depois de mudar um SVG e versione os gerados; tests/test_app_icon.gd falha se ficarem velhos.
# Uso: bash scripts/make-icon.sh [--preview <pasta>]  (--preview grava também um PNG por tamanho, para olhar)
set -euo pipefail
cd "$(dirname "$0")/.."
ARGS=()
while [ $# -gt 0 ]; do
  case "$1" in
    --preview) ARGS=(--preview "${2:?--preview exige uma pasta}"); shift ;;
    *) echo "uso: bash scripts/make-icon.sh [--preview <pasta>]" >&2; exit 2 ;;
  esac
  shift
done
# shellcheck source=find-godot.sh
. scripts/find-godot.sh
GODOT="$(find_godot)" || { echo "$(lw_godot_missing_message)" >&2; exit 2; }
"$GODOT" --headless --path client/godot --script res://tools/make_icon.gd -- ${ARGS[@]+"${ARGS[@]}"}
