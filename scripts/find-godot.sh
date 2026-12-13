#!/usr/bin/env bash
# Acha o executável do Godot 4. Usado por play.sh (via `source`) e testado por scripts/test-find-godot.sh.
# Uso: source scripts/find-godot.sh; find_godot   -> imprime o caminho e sai 0; sem Godot, sai 1 (e 2 se GODOT_BIN está errado).
# Ordem: GODOT_BIN, instalações padrão da plataforma, PATH, pastas de download. LW_OS força a plataforma (testes):
# windows, macos ou linux; sem ela vale o `uname`.

lw_os() {
  if [ -n "${LW_OS:-}" ]; then printf '%s' "$LW_OS"; return; fi
  case "$(uname)" in
    Darwin) printf macos ;;
    MINGW* | MSYS* | CYGWIN*) printf windows ;;
    *) printf linux ;;
  esac
}

# Nome do lançador de cada plataforma, para todas as mensagens ao jogador.
lw_launcher() {
  case "$(lw_os)" in
    windows) printf 'Jogar.cmd' ;;
    macos) printf 'Jogar.command' ;;
    *) printf 'bash scripts/play.sh' ;;
  esac
}

# Variável de ambiente do Windows ("C:\Users\x") como caminho do bash; vazio se não existe.
lw_winpath() {
  [ -n "${1:-}" ] || return 0
  if command -v cygpath >/dev/null 2>&1; then cygpath -u "$1" 2>/dev/null || printf '%s' "$1"; else printf '%s' "$1"; fi
}

# Diz o que fazer quando o Godot não foi achado, na linguagem da plataforma.
lw_godot_missing_message() {
  local base="Falta o Godot 4. Baixe em https://godotengine.org/download"
  case "$(lw_os)" in
    windows) printf '%s, descompacte e deixe o .exe em Downloads (ou em %%LOCALAPPDATA%%\\Programs, ou C:\\Godot). Se estiver em outro lugar, defina GODOT_BIN com o caminho do .exe (set GODOT_BIN=C:\\caminho\\Godot_v4.7-stable_win64.exe) e abra o %s de novo.' "$base" "$(lw_launcher)" ;;
    macos) printf '%s, arraste para Aplicativos e abra o %s de novo (ou defina GODOT_BIN com o caminho do executável).' "$base" "$(lw_launcher)" ;;
    *) printf '%s, deixe o executável no PATH (godot ou godot4) ou em ~/Downloads, ou defina GODOT_BIN com o caminho e rode %s de novo.' "$base" "$(lw_launcher)" ;;
  esac
}

# Primeiro executável que casa com os padrões; prefere o que não é "_console" e a versão mais nova.
lw_first_match() {
  local pattern found=() console=() f
  shopt -s nullglob
  for pattern in "$@"; do
    # shellcheck disable=SC2206
    for f in $pattern; do
      [ -f "$f" ] || continue
      case "$f" in *.zip | *.tpz | *.sha512 | *.txt) continue ;; esac
      case "$f" in *_console*) console+=("$f") ;; *) found+=("$f") ;; esac
    done
  done
  shopt -u nullglob
  if [ "${#found[@]}" -gt 0 ]; then printf '%s\n' "${found[@]}" | sort -r | head -n 1; return 0; fi
  if [ "${#console[@]}" -gt 0 ]; then printf '%s\n' "${console[@]}" | sort -r | head -n 1; return 0; fi
  return 1
}

find_godot() {
  local os dir d hit
  os="$(lw_os)"
  if [ -n "${GODOT_BIN:-}" ]; then
    local given="$GODOT_BIN"
    [ "$os" = windows ] && given="$(lw_winpath "$GODOT_BIN")"
    if [ -f "$given" ]; then printf '%s\n' "$given"; return 0; fi
    return 2
  fi
  local dirs=()
  case "$os" in
    macos)
      for hit in /Applications/Godot_mono.app/Contents/MacOS/Godot /Applications/Godot.app/Contents/MacOS/Godot \
          "$HOME/Applications/Godot_mono.app/Contents/MacOS/Godot" "$HOME/Applications/Godot.app/Contents/MacOS/Godot"; do
        [ -x "$hit" ] && { printf '%s\n' "$hit"; return 0; }
      done
      ;;
    windows)
      dirs=("$(lw_winpath "${LOCALAPPDATA:-}")/Programs" "$(lw_winpath "${USERPROFILE:-}")/Downloads" "$(lw_winpath "${USERPROFILE:-}")/Desktop"
        "$(lw_winpath "${ProgramFiles:-}")" "$HOME/Downloads" /c /d)
      ;;
    *) dirs=("$HOME/Downloads" "$HOME/Applications" "$HOME/.local/bin" /opt) ;;
  esac
  # PATH: godot / godot4 e, no Windows, o nome do download (Godot_v4.x-stable_win64.exe), que ninguém põe no PATH de propósito.
  for hit in godot godot4; do
    d="$(command -v "$hit" 2>/dev/null || true)"
    [ -n "$d" ] && [ -f "$d" ] && { printf '%s\n' "$d"; return 0; }
  done
  local path_dirs=()
  IFS=':' read -r -a path_dirs <<<"$PATH"
  for dir in "${path_dirs[@]}"; do
    [ -d "$dir" ] || continue
    if [ "$os" = windows ]; then hit="$(lw_first_match "$dir/Godot_v4*_win64*.exe" "$dir/Godot*.exe")" && { printf '%s\n' "$hit"; return 0; }; fi
  done
  for dir in "${dirs[@]}"; do
    [ -d "$dir" ] || continue
    case "$os" in
      windows) hit="$(lw_first_match "$dir/Godot_v4*_win64*.exe" "$dir/*/Godot_v4*_win64*.exe" "$dir/Godot*/Godot*.exe" "$dir/Godot*/*/Godot_v4*_win64*.exe")" ;;
      *) hit="$(lw_first_match "$dir/Godot_v4*linux*" "$dir/*/Godot_v4*linux*" "$dir/godot*/Godot_v4*linux*" "$dir/godot" "$dir/Godot")" ;;
    esac && { printf '%s\n' "$hit"; return 0; }
  done
  return 1
}
