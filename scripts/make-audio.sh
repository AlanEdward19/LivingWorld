#!/usr/bin/env bash
# #540: refaz os sons de ambiente e as músicas do cliente (síntese própria, `client/godot/tools/make_audio.gd`) em client/godot/audio/.
# Uso: bash scripts/make-audio.sh [nome...]   (sem nome: todos). LW_WAV_DIR=<pasta existente> grava também .wav para ouvir.
set -euo pipefail
cd "$(dirname "$0")/.."
exec bash scripts/godot-dev.sh --headless --path client/godot --script res://tools/make_audio.gd -- "$@"
