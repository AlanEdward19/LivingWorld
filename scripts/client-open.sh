#!/usr/bin/env bash
# #546: quanto o jogo leva da partida do processo até o título desenhado, N aberturas, cada tempo impresso.
# Uso: bash scripts/client-open.sh [--runs N] [--loaded] [--client <pasta do cliente>] [--max MS]   (teste: test-client-open.sh)
#   --loaded  com `bash scripts/test.sh` em paralelo (a máquina ocupada; o que este script ligou, ele desliga)
#   --client  outro cliente (um worktree da main), para comparar; precisa do passo `opened`
#   --max     outro alvo para a parte do jogo (0 = só mede)
# Ao lado de cada abertura sai a de um projeto Godot VAZIO na mesma hora: é o piso, o que o motor gasta sozinho.
# Alvo: a parte do JOGO, isto é, a mediana até o título menos a do projeto vazio da mesma rodada: ≤ 1000 ms ociosa, ≤ 1500 ms carregada.
# Acima dele sai 1. O total é impresso, mas não reprova: quase todo ele é do motor e muda com o sistema. Medido: client/godot/docs/desempenho-por-pr-4.md.
# Precisa de janela (headless não desenha). Sem servidor: LW_API_URL aponta para uma porta fechada.
set -uo pipefail
median() { printf '%s\n' "$@" | grep -v '^-$' | sort -n | awk '{a[NR]=$1} END {if (NR) print (NR%2 ? a[(NR+1)/2] : int((a[NR/2]+a[NR/2+1])/2)); else print "-"}'; }
open_target() { if [ "$1" = 1 ]; then echo 1500; else echo 1000; fi; } # open_target <carregada 0|1>: ms que podem ser do jogo
# open_verdict <mediana do título> <mediana do vazio> <alvo>: imprime a parte do jogo; 1 se ela passa do alvo ou se falta medida (alvo 0 = só mede)
open_verdict() {
  [ "$1" != "-" ] || { echo "client-open: nenhuma abertura chegou ao título" >&2; return 1; }
  [ "$2" != "-" ] || { echo "client-open: o projeto vazio não abriu: sem ele não há como saber a parte do jogo" >&2; return 1; }
  local game=$(($1 - $2))
  echo "parte do jogo: $game ms (alvo $([ "$3" = 0 ] && echo "nenhum" || echo "$3 ms"))"
  [ "$3" = 0 ] || [ "$game" -le "$3" ] || { echo "client-open: a parte do jogo, $game ms, passa do alvo de $3 ms" >&2; return 1; }
}
# O relógio em ms. Nunca `%3N`: o `date` do Ubuntu 26.04 (uutils 0.10) come os zeros à esquerda (0,016 s vira 163 ms), 1 leitura em 10, e a
# abertura saía com tempo negativo ou até 0,9 s a menos (#1329). O `%N` inteiro sai certo; os 6 últimos algarismos saem aqui.
now() { local ns; ns="$(date +%s%N)"; echo "${ns%??????}"; }
[ "${BASH_SOURCE[0]}" = "$0" ] || return 0 # carregado pelo teste: só as funções

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
RUNS=10 LOADED=0 CLIENT="$ROOT/client/godot" MAX=""
while [ $# -gt 0 ]; do case "$1" in
  --runs) RUNS="${2:?--runs exige um número}"; shift ;;
  --loaded) LOADED=1 ;;
  --client) CLIENT="${2:?--client exige uma pasta}"; shift ;;
  --max) MAX="${2:?--max exige ms}"; shift ;;
  *) echo "uso: bash scripts/client-open.sh [--runs N] [--loaded] [--client <pasta>] [--max MS]" >&2; exit 2 ;;
esac; shift; done
WORK="$(mktemp -d "${TMPDIR:-/tmp}/lw-open.XXXXXX")"
LOAD_PID=""
stop_load() { [ -z "$LOAD_PID" ] || { kill -TERM -- "-$LOAD_PID" 2>/dev/null; wait "$LOAD_PID" 2>/dev/null; LOAD_PID=""; }; }
trap 'stop_load; rm -rf "$WORK"' EXIT
export LW_API_URL="${LW_OPEN_API_URL:-http://localhost:59999}" LW_USER_DIR="$WORK/user"

mkdir -p "$WORK/empty"
printf 'config_version=5\n[application]\nrun/main_scene="res://m.tscn"\n[rendering]\nrenderer/rendering_method="forward_plus"\n' > "$WORK/empty/project.godot"
printf '[gd_scene load_steps=2 format=3]\n[ext_resource type="Script" path="res://m.gd" id="1"]\n[node name="M" type="Node"]\nscript = ExtResource("1")\n' > "$WORK/empty/m.tscn"
printf 'extends Node\nfunc _ready():\n\tawait RenderingServer.frame_post_draw\n\tprint("abertura: quadro=0 ms")\n\tget_tree().quit()\n' > "$WORK/empty/m.gd"

# open_once <projeto> [args]: "<ms até o título>", ou "-", pelo relógio de parede desde a partida do processo.
open_once() {
  local start title="-" line
  start="$(now)"
  while IFS= read -r line; do case "$line" in
    "abertura: "*quadro=*) title=$(( $(now) - start )) ;;
  esac; done < <(timeout 120 bash "$ROOT/scripts/godot-dev.sh" --path "$1" --resolution 1600x900 --audio-driver Dummy "${@:2}" 2>/dev/null)
  echo "$title"
}

open_once "$CLIENT" -- --steps "menu;opened;quit" > /dev/null # a 1ª enche os caches de disco e de shader: não conta
if [ "$LOADED" = 1 ]; then
  set -m; bash "$ROOT/scripts/test.sh" > "$WORK/load.log" 2>&1 & LOAD_PID=$!; set +m
  sleep "${LW_OPEN_WARM_S:-15}"
fi
TITLES=() EMPTY=()
for i in $(seq "$RUNS"); do
  if [ "$LOADED" = 1 ] && ! kill -0 "$LOAD_PID" 2>/dev/null; then # os testes acabaram: recomeça, para a máquina seguir ocupada
    set -m; bash "$ROOT/scripts/test.sh" > "$WORK/load.log" 2>&1 & LOAD_PID=$!; set +m
  fi
  empty="$(open_once "$WORK/empty")"
  title="$(open_once "$CLIENT" -- --steps "menu;opened;quit")"
  EMPTY+=("$empty"); TITLES+=("$title")
  echo "abertura $i: título ${title} ms · projeto vazio ${empty} ms · carga $(cut -d' ' -f1 /proc/loadavg 2>/dev/null || echo '?')"
done
T="$(median "${TITLES[@]}")" E="$(median "${EMPTY[@]}")"
echo "mediana ($RUNS, $([ "$LOADED" = 1 ] && echo carregada || echo ociosa)): título $T ms · projeto vazio $E ms"
open_verdict "$T" "$E" "${MAX:-$(open_target "$LOADED")}"
