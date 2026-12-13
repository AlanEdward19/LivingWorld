#!/usr/bin/env bash
# Testa scripts/find-godot.sh com pastas falsas (#433): Windows acha o .exe só em Downloads, prefere o não-console,
# GODOT_BIN errado dá erro próprio, e a mensagem de cada plataforma cita o lançador certo. Uso: bash scripts/test-find-godot.sh
set -uo pipefail
cd "$(dirname "$0")/.."
. scripts/find-godot.sh
T="$(mktemp -d)"; trap 'rm -rf "$T"' EXIT
fails=0
ok() { if [ "$2" = "$3" ]; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1)); fi; }
has() { case "$2" in *"$3"*) echo "ok   - $1" ;; *) echo "FAIL - $1: [$2] não tem [$3]"; fails=$((fails + 1)) ;; esac; }
hasnt() { case "$2" in *"$3"*) echo "FAIL - $1: [$2] tem [$3]"; fails=$((fails + 1)) ;; *) echo "ok   - $1" ;; esac; }
unset GODOT_BIN

# Windows: só em Downloads (dentro de subpasta), sem GODOT_BIN, com PATH sem Godot.
mkdir -p "$T/win/Downloads/Godot_v4.7-stable_win64" "$T/win/Local/Programs" "$T/home"
: >"$T/win/Downloads/Godot_v4.7-stable_win64/Godot_v4.7-stable_win64.exe"
: >"$T/win/Downloads/Godot_v4.7-stable_win64/Godot_v4.7-stable_win64_console.exe"
: >"$T/win/Downloads/Godot_v4.7-stable_win64.zip"
export LW_OS=windows USERPROFILE="$T/win" LOCALAPPDATA="$T/win/Local" HOME="$T/home" PATH="/usr/bin:/bin"
got="$(find_godot)"; rc=$?
ok "windows: acha o .exe em Downloads" "$got" "$(lw_winpath "$T/win")/Downloads/Godot_v4.7-stable_win64/Godot_v4.7-stable_win64.exe"
ok "windows: sai 0" "$rc" 0
rm "$T/win/Downloads/Godot_v4.7-stable_win64/Godot_v4.7-stable_win64.exe"
has "windows: sem o normal, cai no _console" "$(find_godot)" "_console.exe"
rm -r "$T/win/Downloads/Godot_v4.7-stable_win64"
find_godot >/dev/null; ok "windows: sem Godot sai 1" "$?" 1
mkdir -p "$T/win/Local/Programs/Godot"; : >"$T/win/Local/Programs/Godot/Godot_v4.6-stable_win64.exe"
has "windows: acha em LOCALAPPDATA/Programs" "$(find_godot)" "Programs/Godot/Godot_v4.6-stable_win64.exe"
rm -r "$T/win/Local/Programs/Godot"
mkdir -p "$T/pathdir"; : >"$T/pathdir/Godot_v4.7-stable_win64.exe"; PATH="$PATH:$T/pathdir"
has "windows: acha Godot_v4*_win64*.exe no PATH" "$(find_godot)" "pathdir/Godot_v4.7-stable_win64.exe"
PATH="/usr/bin:/bin"
: >"$T/mine.exe"; export GODOT_BIN="$T/mine.exe"
ok "GODOT_BIN existente vale" "$(find_godot)" "$(lw_winpath "$T/mine.exe")"
export GODOT_BIN="$T/nao-existe.exe"; find_godot >/dev/null; ok "GODOT_BIN errado sai 2" "$?" 2
unset GODOT_BIN

# Mensagens e lançadores por plataforma.
LW_OS=windows; msg="$(lw_godot_missing_message)"
has "windows: mensagem cita Jogar.cmd" "$msg" "Jogar.cmd"
has "windows: mensagem cita GODOT_BIN e .exe" "$msg" "GODOT_BIN com o caminho do .exe"
hasnt "windows: sem Aplicativos" "$msg" "Aplicativos"
LW_OS=macos; msg="$(lw_godot_missing_message)"
has "macos: Aplicativos" "$msg" "Aplicativos"; has "macos: lançador" "$msg" "Jogar.command"
LW_OS=linux; msg="$(lw_godot_missing_message)"
has "linux: lançador" "$msg" "bash scripts/play.sh"; hasnt "linux: sem Aplicativos" "$msg" "Aplicativos"

# Linux: ~/Downloads.
mkdir -p "$T/home/Downloads"; : >"$T/home/Downloads/Godot_v4.7-stable_linux.x86_64"
has "linux: acha em ~/Downloads" "$(find_godot)" "Downloads/Godot_v4.7-stable_linux.x86_64"
if [ "$fails" = 0 ]; then echo "test-find-godot: OK"; else echo "test-find-godot: $fails falha(s)" >&2; fi
exit "$fails"
