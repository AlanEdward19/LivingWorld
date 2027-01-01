#!/usr/bin/env bash
# Monta o zip do jogo para uma plataforma (#432, ADR-0066): o cliente Godot exportado em release (sem editor), a API
# self-contained por RID em server/<rid>/ (com scenarios/), a LICENSE e um LEIA-ME. Quem baixa extrai e abre com dois cliques,
# sem .NET, Git nem Godot. Os mundos ficam na pasta de dados do usuário (%APPDATA%\LivingWorld no Windows).
# Uso: bash scripts/package.sh <windows|macos|linux> [--version vX.Y.Z]
# Saída: artifacts/package/LivingWorld-<versão>-<plataforma>.zip (versão padrão: git describe). Precisa do Godot
# (GODOT_BIN ou scripts/find-godot.sh) com os export templates da MESMA versão instalados, e do SDK .NET 10.
# LW_PACKAGE_RUNTIME=<binário do Godot>: teste local sem export templates. Exporta só o .pck e usa esse binário como
# executável (é o editor, não o template de release): NUNCA para distribuir.
set -euo pipefail

# Pastas do servidor de cada plataforma (RIDs do .NET). O macOS leva os dois processadores; o jogo escolhe pelo dele.
pkg_rids() {
  case "$1" in
    windows) echo win-x64 ;;
    macos) echo "osx-arm64 osx-x64" ;;
    linux) echo linux-x64 ;;
    *) return 1 ;;
  esac
}
# Nome do preset em client/godot/export_presets.cfg.
pkg_preset() { case "$1" in windows) echo "Windows Desktop" ;; macos) echo macOS ;; linux) echo Linux ;; *) return 1 ;; esac; }
# Executável do jogo, relativo à pasta LivingWorld/ do zip.
pkg_exe() { case "$1" in windows) echo LivingWorld.exe ;; macos) echo LivingWorld.app ;; linux) echo LivingWorld.x86_64 ;; *) return 1 ;; esac; }
# Onde fica server/ (relativo à pasta do zip): ao lado do executável; no macOS, dentro do .app, que o macOS pode abrir de
# outro lugar (App Translocation: nada ao lado do .app seria visto), em Contents/Resources (o codesign só aceita código em MacOS).
pkg_server_dir() { case "$1" in macos) echo LivingWorld.app/Contents/Resources/server ;; *) echo server ;; esac; }

[ "${BASH_SOURCE[0]}" != "$0" ] && return 0 # `source` só carrega as funções (scripts/test-package.sh)

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
PLATFORM="${1:-}"; shift || true
VERSION=""
while [ $# -gt 0 ]; do
  case "$1" in
    --version) VERSION="${2:?--version exige um valor}"; shift ;;
    *) echo "arg desconhecido: $1" >&2; exit 2 ;;
  esac
  shift
done
pkg_rids "$PLATFORM" >/dev/null 2>&1 || { echo "uso: bash scripts/package.sh <windows|macos|linux> [--version vX.Y.Z]" >&2; exit 2; }
[ -n "$VERSION" ] || VERSION="$(git describe --tags --always 2>/dev/null || echo dev)"

# shellcheck source=find-godot.sh
. scripts/find-godot.sh
GODOT="$(find_godot)" || { echo "$(lw_godot_missing_message)" >&2; exit 2; }
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }

OUT="$ROOT/artifacts/package"
WORK="$OUT/$PLATFORM"
STAGE="$WORK/LivingWorld"
ZIP="$OUT/LivingWorld-$VERSION-$PLATFORM.zip"
rm -rf "$WORK" "$ZIP"
mkdir -p "$STAGE"
EXE="$(pkg_exe "$PLATFORM")"
PRESET="$(pkg_preset "$PLATFORM")"

echo "== cliente ($PRESET, release)"
"$GODOT" --headless --path client/godot --editor --import --quit >/dev/null 2>&1 || true
if [ -n "${LW_PACKAGE_RUNTIME:-}" ]; then
  echo "AVISO: LW_PACKAGE_RUNTIME (teste local): .pck + $LW_PACKAGE_RUNTIME como executável. Não distribua este zip." >&2
  [ "$PLATFORM" != macos ] || { echo "LW_PACKAGE_RUNTIME não serve para o macOS (.app)" >&2; exit 2; }
  "$GODOT" --headless --path client/godot --export-pack "$PRESET" "$(native "$STAGE/${EXE%.*}.pck")" && cp "$LW_PACKAGE_RUNTIME" "$STAGE/$EXE" || true
else
  "$GODOT" --headless --path client/godot --export-release "$PRESET" "$(native "$STAGE/$EXE")" || true
fi
[ -e "$STAGE/$EXE" ] || { echo "a exportação não gerou $EXE: veja o erro do Godot acima (sem os export templates do Godot $("$GODOT" --version | tail -n 1)? Editor > Gerenciar modelos de exportação; o CI os instala sozinho)" >&2; exit 1; }

# #510: o ícone do jogo entrou no executável (o Godot exporta com o padrão, sem erro, se o caminho do preset estiver errado).
# Windows: os PNGs do icon.ico nos tamanhos que o template do Godot tem (16, 32, 48, 64, 128, 256: o Godot só troca esses;
# o de 24 px fica para a janela, pelo config/windows_native_icon) estão dentro do .exe (RT_ICON); macOS: o .app traz o
# icon.icns igual. O teste local com LW_PACKAGE_RUNTIME usa o editor como executável e não tem o ícone.
if [ -z "${LW_PACKAGE_RUNTIME:-}" ]; then
  case "$PLATFORM" in
    windows)
      PY="$(command -v python3 || command -v python)"
      PYTHONIOENCODING=utf-8 "$PY" - "$(native client/godot/icon/icon.ico)" "$(native "$STAGE/$EXE")" <<'PYEOF'
import struct, sys
ico, exe = open(sys.argv[1], "rb").read(), open(sys.argv[2], "rb").read()
pngs = {}
for i in range(struct.unpack_from("<H", ico, 4)[0]):
    side, _, _, _, _, _, size, offset = struct.unpack_from("<BBBBHHII", ico, 6 + 16 * i)
    pngs[side or 256] = ico[offset:offset + size]
for side in (16, 32, 48, 64, 128, 256):
    if side not in pngs or pngs[side] not in exe:
        sys.exit("ícone: o PNG de %d px do icon.ico não está no .exe (application/modify_resources?)" % side)
print("== ícone no .exe: %s px" % " ".join(str(s) for s in pngs if pngs[s] in exe))
PYEOF
      ;;
    macos)
      found=""
      for f in "$STAGE/$EXE"/Contents/Resources/*.icns; do cmp -s "$f" client/godot/icon/icon.icns && found="$f"; done
      [ -n "$found" ] || { echo "ícone: o .app não traz o client/godot/icon/icon.icns" >&2; ls "$STAGE/$EXE/Contents/Resources" >&2; exit 1; }
      echo "== ícone no .app: ${found#"$STAGE/"}"
      ;;
  esac
fi

for rid in $(pkg_rids "$PLATFORM"); do
  echo "== servidor ($rid, self-contained)"
  dest="$STAGE/$(pkg_server_dir "$PLATFORM")/$rid"
  dotnet publish src/LivingWorld.Api -c Release -r "$rid" --self-contained true -o "$dest" -nologo -v q \
    -p:DebugType=None -p:DebugSymbols=false -p:SatelliteResourceLanguages=en
  rm -f "$dest"/appsettings.Development.json "$dest"/*.pdb
  cp -R scenarios "$dest/scenarios"
done

cp LICENSE "$STAGE/LICENSE"
case "$PLATFORM" in
  windows) how="Dois cliques em LivingWorld.exe. Se o Windows avisar (SmartScreen), clique em \"Mais informações\" e \"Executar assim mesmo\"." ;
           data='%APPDATA%\LivingWorld' ;;
  macos) how="Arraste LivingWorld.app para Aplicativos e abra. Na primeira vez o macOS bloqueia (app sem assinatura): clique com o botão direito em LivingWorld.app, Abrir, e confirme." ;
         data="~/Library/Application Support/LivingWorld" ;;
  linux) how="Dois cliques em LivingWorld.x86_64 (ou ./LivingWorld.x86_64 no terminal)." ; data="~/.local/share/LivingWorld" ;;
esac
bom=""; [ "$PLATFORM" = windows ] && bom='\357\273\277' # BOM: o Bloco de Notas antigo lê UTF-8 sem BOM como ANSI
printf "$bom"'Living World %s (%s)\r\n\r\nComo abrir: %s\r\nNão precisa instalar .NET, Git nem Godot: o servidor do mundo vem na pasta server e liga sozinho.\r\nSeus mundos ficam em %s e continuam lá ao atualizar o jogo.\r\n\r\nLicença: veja LICENSE (todos os direitos reservados).\r\n' \
  "$VERSION" "$PLATFORM" "$how" "$data" >"$STAGE/LEIA-ME.txt"

if [ "$PLATFORM" = macos ] && command -v codesign >/dev/null 2>&1; then
  echo "== assinatura ad-hoc do .app (com o servidor dentro)"
  codesign --force --deep --sign - "$STAGE/LivingWorld.app"
fi

echo "== zip"
if [ "$PLATFORM" = macos ] && command -v ditto >/dev/null 2>&1; then
  (cd "$WORK" && ditto -c -k --sequesterRsrc --keepParent LivingWorld "$ZIP")
elif command -v zip >/dev/null 2>&1; then
  (cd "$WORK" && zip -9qry "$ZIP" LivingWorld)
else
  PY="$(command -v python3 || command -v python)"
  "$PY" -c '
import pathlib, sys, zipfile
root = pathlib.Path(sys.argv[2])
with zipfile.ZipFile(sys.argv[1], "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
    for path in sorted((root / "LivingWorld").rglob("*")):
        archive.write(path, path.relative_to(root))
' "$(native "$ZIP")" "$(native "$WORK")"
fi
echo "pronto: $ZIP ($(du -h "$ZIP" | cut -f1))"
