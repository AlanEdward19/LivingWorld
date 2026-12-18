#!/usr/bin/env bash
# Roda o Godot do projeto com um `user://` ISOLADO e descartável (#587, AD-397): capturas, demos `--steps`, testes e medidas
# nunca gravam na pasta do jogador (%APPDATA%/Godot/app_userdata/Living World no Windows, ~/Library/Application Support/Godot/…
# no macOS, ~/.local/share/godot/… no Linux): nem settings.cfg/player.cfg, nem logs, nem cache de shaders, nem arquivo de teste.
# Uso: bash scripts/godot-dev.sh [argumentos do Godot]   ex.: bash scripts/godot-dev.sh --path client/godot -- --steps "menu;…;quit"
# Onde ficam as preferências da execução: em LW_USER_DIR (settings.cfg, player.cfg) e o `user://` do motor em
# $LW_USER_DIR/Godot/app_userdata/Living World (macOS: $LW_USER_DIR/Library/Application Support/Godot/…). Sem LW_USER_DIR, uma
# pasta temporária apagada ao sair; com ela, a pasta é mantida (várias rodadas no mesmo estado, como o client-stress.sh faz).
# A API não muda: LW_API_URL/LW_DATA_DIR valem como antes (o api.state do jogo continua sendo achado). Godot: GODOT_BIN ou find-godot.sh.
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
# shellcheck source=find-godot.sh
. "$ROOT/scripts/find-godot.sh"
GODOT="$(find_godot)" || { echo "$(lw_godot_missing_message)" >&2; exit 2; }
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }

KEEP=1
if [ -z "${LW_USER_DIR:-}" ]; then
  KEEP=0
  LW_USER_DIR="$(mktemp -d "${TMPDIR:-/tmp}/lw-user.XXXXXX")"
fi
mkdir -p "$LW_USER_DIR"
LW_USER_DIR="$(native "$LW_USER_DIR")"
[ "$KEEP" = 1 ] || trap 'rm -rf "$LW_USER_DIR"' EXIT

# A pasta de dados da API como antes (o motor troca a dele pela isolada; a API e o api.state do jogo, não).
case "$(lw_os)" in
  windows) DATA_DEFAULT="$(native "${APPDATA:-$HOME/AppData/Roaming}")/LivingWorld" ;;
  macos) DATA_DEFAULT="$HOME/Library/Application Support/LivingWorld" ;;
  *) DATA_DEFAULT="${XDG_DATA_HOME:-$HOME/.local/share}/LivingWorld" ;;
esac
export LW_DATA_DIR="${LW_DATA_DIR:-$DATA_DEFAULT}" LW_USER_DIR
# O `user://` do motor vem da pasta de dados do sistema: APPDATA (Windows), HOME (macOS), XDG_DATA_HOME (Linux).
case "$(lw_os)" in
  windows) export APPDATA="$LW_USER_DIR" ;;
  macos) export HOME="$LW_USER_DIR" ;;
  *) export XDG_DATA_HOME="$LW_USER_DIR" ;;
esac
[ "$KEEP" = 1 ] && exec "$GODOT" "$@" # pasta mantida: nada a limpar, o `timeout` de quem chama mata o próprio Godot
# Pasta temporária: o Godot em segundo plano para apagá-la no fim; INT/TERM (Ctrl+C, timeout) passam a ele.
"$GODOT" "$@" &
GPID=$!
trap 'kill "$GPID" 2>/dev/null' INT TERM HUP
while :; do wait "$GPID"; CODE=$?; kill -0 "$GPID" 2>/dev/null || break; done
exit "$CODE"
