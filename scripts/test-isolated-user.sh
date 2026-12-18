#!/usr/bin/env bash
# #587 (AD-397): uma execução de desenvolvimento nunca grava na pasta `user://` do jogador. Roda um `--steps` que muda uma
# opção (volume) e entra num mundo (Continuar: `has_played`), (1) com o Godot puro e (2) por scripts/godot-dev.sh, e confere,
# por hash e data de modificação, que nenhum arquivo da pasta do jogador mudou nem nasceu. A "pasta do jogador" do teste é uma
# cópia falsa (APPDATA/HOME/XDG_DATA_HOME apontados para ela): sem a correção o teste reprova sem tocar a do jogador de verdade,
# da qual só se confere que settings.cfg e player.cfg não mudaram (nunca lidos nem escritos). Chamado pelo client-test.sh.
# Uso: bash scripts/test-isolated-user.sh (Godot: GODOT_BIN ou find-godot.sh). Saída: 0 ok · 1 falha · 2 sem Godot.
set -uo pipefail
cd "$(dirname "$0")/.."
. scripts/find-godot.sh
GODOT="$(find_godot)" || { echo "test-isolated-user: $(lw_godot_missing_message)" >&2; exit 2; }
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }
hash_of() { if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1" | cut -c1-64; else shasum -a 256 "$1" | cut -c1-64; fi; }
mtime_of() { stat -c %Y "$1" 2>/dev/null || stat -f %m "$1"; }
# Retrato da pasta: "hash mtime caminho" de cada arquivo (vazio se a pasta não existe).
snap() { [ -d "$1" ] || return 0; (cd "$1" && find . -type f | LC_ALL=C sort | while IFS= read -r f; do echo "$(hash_of "$f") $(mtime_of "$f") $f"; done); }
limited() { if command -v timeout >/dev/null 2>&1; then timeout 120 "$@"; else "$@"; fi; }

T="$(mktemp -d)"; trap 'rm -rf "$T"' EXIT
fails=0
ok() { if [ "$2" = "$3" ]; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1)); fi; }

# A pasta de dados do sistema (falsa) e o `user://` do jogo dentro dela, como o Godot a monta em cada plataforma.
SYS="$T/sistema"
case "$(lw_os)" in
  windows) VAR=APPDATA; PLAYER="$SYS/Godot/app_userdata/Living World"; REAL="$(lw_winpath "${APPDATA:-}")/Godot/app_userdata/Living World" ;;
  macos) VAR=HOME; PLAYER="$SYS/Library/Application Support/Godot/app_userdata/Living World"; REAL="$HOME/Library/Application Support/Godot/app_userdata/Living World" ;;
  *) VAR=XDG_DATA_HOME; PLAYER="$SYS/godot/app_userdata/Living World"; REAL="${XDG_DATA_HOME:-$HOME/.local/share}/godot/app_userdata/Living World" ;;
esac
mkdir -p "$PLAYER/logs" "$T/tmp"
printf '[sound]\n\nvolume=0.9\n' >"$PLAYER/settings.cfg"
printf '[player]\n\nid="p-jogador"\n' >"$PLAYER/player.cfg"
printf 'log do jogador\n' >"$PLAYER/logs/godot.log"
touch -t 202001010000 "$PLAYER/settings.cfg" "$PLAYER/player.cfg" "$PLAYER/logs/godot.log"
BEFORE="$(snap "$PLAYER")"
real_prefs() { for f in settings.cfg player.cfg; do [ -f "$REAL/$f" ] && echo "$(hash_of "$REAL/$f") $(mtime_of "$REAL/$f") $f"; done; }
REAL_BEFORE="$(real_prefs)"

STEPS="menu;wait:0.5;options;volume:40;continue;wait:1;prefs;quit"
# API numa porta morta e dados da API no temporário: o teste não fala com a API do jogador.
run() { limited env -u LW_USER_DIR "$VAR=$(native "$SYS")" LW_API_URL=http://127.0.0.1:9 LW_DATA_DIR="$(native "$T/api")" TMPDIR="$T/tmp" "$@" 2>&1; }

# (1) Godot puro com --steps: o jogo mesmo põe as preferências numa pasta da execução, apagada ao sair (o log do motor vai
# para --log-file: só a pasta isolada pelo godot-dev.sh tira também logs e cache de shaders do `user://`).
OUT="$(run "$GODOT" --headless --log-file "$(native "$T/raw.log")" --path client/godot -- --steps "$STEPS")"
ok "Godot puro: a opção e a entrada foram gravadas" "$(printf '%s\n' "$OUT" | grep -c '^prefs: .* existe=true volume=0.4 has_played=true$')" "1"
DIR="$(printf '%s\n' "$OUT" | sed -n 's/^user-dir: //p' | tr -d '\r')"
case "$DIR" in "" | user://*) ok "Godot puro: --steps usa pasta própria" "${DIR:-nenhuma}" "pasta temporária" ;; *) ok "Godot puro: --steps usa pasta própria" "temporária" "temporária" ;; esac
ok "Godot puro: a pasta da execução é apagada ao sair" "$([ -n "$DIR" ] && [ -d "$DIR" ] && echo sobrou || echo apagada)" "apagada"
ok "Godot puro: nenhum arquivo do jogador mudou" "$(snap "$PLAYER")" "$BEFORE"

# (2) godot-dev.sh (capturas, client-test.sh, client-stress.sh): todo o `user://` do motor é isolado, logs incluídos.
OUT="$(run bash scripts/godot-dev.sh --headless --path client/godot -- --steps "$STEPS")"
ok "godot-dev.sh: a opção e a entrada foram gravadas" "$(printf '%s\n' "$OUT" | grep -c '^prefs: .* existe=true volume=0.4 has_played=true$')" "1"
ok "godot-dev.sh: nenhum arquivo do jogador mudou" "$(snap "$PLAYER")" "$BEFORE"
ok "godot-dev.sh: a pasta temporária é apagada no fim" "$(ls -A "$T/tmp")" ""

# (3) LW_USER_DIR escolhe e mantém a pasta: as preferências da execução ficam ali (várias rodadas no mesmo estado).
OUT="$(run env LW_USER_DIR="$(native "$T/keep")" bash scripts/godot-dev.sh --headless --path client/godot -- --steps "$STEPS")"
ok "LW_USER_DIR: settings.cfg da execução fica na pasta escolhida" "$(grep -c '^volume=0.4$' "$T/keep/settings.cfg" 2>/dev/null)" "1"
ok "LW_USER_DIR: o log do motor também" "$([ -f "$T/keep/$(printf '%s' "${PLAYER#"$SYS"/}")/logs/godot.log" ] && echo sim || echo não)" "sim"
ok "LW_USER_DIR: nenhum arquivo do jogador mudou" "$(snap "$PLAYER")" "$BEFORE"

ok "pasta real do jogador: settings.cfg e player.cfg intactos" "$(real_prefs)" "$REAL_BEFORE"
[ "$fails" = 0 ] && echo "test-isolated-user: OK" || echo "test-isolated-user: $fails falha(s)"
[ "$fails" = 0 ]
