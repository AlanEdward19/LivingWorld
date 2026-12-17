#!/usr/bin/env bash
# Testa o layout do zip de scripts/package.sh (#432) sem Godot nem dotnet: RIDs, preset, executável e onde fica server/, que
# precisa casar com o que client/godot/Contract/local_server.gd procura (<pasta do executável>/server/<rid>/). Entra no verify.sh.
set -uo pipefail
cd "$(dirname "$0")/.."
# shellcheck source=package.sh
. scripts/package.sh
fail=0
expect() { if [ "$2" != "$3" ]; then echo "test-package: $1: esperado '$3', veio '$2'" >&2; fail=1; fi; }

expect "RID do Windows" "$(pkg_rids windows)" "win-x64"
expect "RIDs do macOS (os dois processadores)" "$(pkg_rids macos)" "osx-arm64 osx-x64"
expect "RID do Linux" "$(pkg_rids linux)" "linux-x64"
pkg_rids beos >/dev/null 2>&1 && { echo "test-package: plataforma desconhecida aceita" >&2; fail=1; }

# O preset existe em export_presets.cfg com esse nome.
for p in windows macos linux; do
  grep -q "^name=\"$(pkg_preset "$p")\"$" client/godot/export_presets.cfg || { echo "test-package: preset de $p ausente" >&2; fail=1; }
done

# server/ ao lado do executável (no macOS, Contents/Resources do .app, ao lado de Contents/MacOS), como o local_server.gd procura.
expect "server do Windows" "$(pkg_server_dir windows)" "server"
expect "server do Linux" "$(pkg_server_dir linux)" "server"
expect "server do macOS dentro do .app" "$(pkg_server_dir macos)" "$(pkg_exe macos)/Contents/Resources/server"
# O RID que o cliente pede (server_rid) está entre os que o zip traz.
for pair in "windows:win-x64" "macos:osx-arm64" "macos:osx-x64" "linux:linux-x64"; do
  case " $(pkg_rids "${pair%%:*}") " in *" ${pair#*:} "*) ;; *) echo "test-package: ${pair#*:} fora do zip de ${pair%%:*}" >&2; fail=1 ;; esac
  grep -q "\"${pair#*:}\"" client/godot/Contract/local_server.gd || { echo "test-package: local_server.gd não conhece ${pair#*:}" >&2; fail=1; }
done

# #510: o ícone de cada preset (e o da janela no project.godot) aponta para um arquivo que existe; senão o Godot exporta
# com o ícone padrão sem reclamar. res://x é client/godot/x.
icon_of() { # icon_of <arquivo> <chave> [nome do preset]: valor res:// da chave (no preset dado, se houver)
  awk -v key="$2" -v preset="${3:-}" '
    /^\[preset\.[0-9]+\]$/ { inpreset = 0 } /^name=/ { inpreset = ($0 == "name=\"" preset "\"") }
    index($0, key "=") == 1 && (preset == "" || inpreset) { v = substr($0, length(key) + 2); gsub(/"/, "", v); print v; exit }
  ' "client/godot/$1"
}
expect_icon() { # expect_icon <o que> <valor res://> <extensão>
  case "$2" in res://*."$3") ;; *) echo "test-package: $1: esperado res://….$3, veio '$2'" >&2; fail=1; return ;; esac
  [ -s "client/godot/${2#res://}" ] || { echo "test-package: $1: $2 não existe (bash scripts/make-icon.sh)" >&2; fail=1; }
}
expect_icon "ícone do Windows" "$(icon_of export_presets.cfg application/icon "$(pkg_preset windows)")" ico
expect_icon "ícone do macOS" "$(icon_of export_presets.cfg application/icon "$(pkg_preset macos)")" icns
expect_icon "ícone da janela" "$(icon_of project.godot config/icon)" svg
expect_icon "ícone nativo da janela no Windows" "$(icon_of project.godot config/windows_native_icon)" ico
expect "ícone gravado no .exe" "$(icon_of export_presets.cfg application/modify_resources "$(pkg_preset windows)")" "true"

[ "$fail" = 0 ] && echo "test-package: ok"
exit "$fail"
