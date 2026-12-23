#!/usr/bin/env bash
# #546: quanto o jogo leva da partida do processo até o título desenhado (e até a vila do fundo), N aberturas, cada tempo impresso.
# Uso: bash scripts/client-open.sh [--runs N] [--loaded] [--client <pasta do cliente>] [--max MS]
#   --loaded  com `bash scripts/test.sh` em paralelo (a máquina ocupada; o que este script ligou, ele desliga)
#   --client  outro cliente (um worktree da main), para comparar; precisa do passo `opened`
#   --max     sai 1 se a mediana até o título passar disto
# Ao lado de cada abertura sai a de um projeto Godot VAZIO na mesma hora: é o piso, o que o motor gasta sozinho.
# Alvo (mediana de 10, até o título): ociosa ≤ 2500 ms (a #546 partiu de 4500), carregada ≤ 4000 ms. Medido: client/godot/docs/desempenho-por-pr-3.md.
# Precisa de janela (headless não desenha). Sem servidor: LW_API_URL aponta para uma porta fechada.
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
RUNS=10 LOADED=0 CLIENT="$ROOT/client/godot" MAX=0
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

now() { date +%s%3N; }
# open_once <projeto> [args]: "<ms até o título> <ms até a vila ou ->", pelo relógio de parede desde a partida do processo.
open_once() {
  local start title="-" village="-" line
  start="$(now)"
  while IFS= read -r line; do case "$line" in
    "abertura: "*quadro=*) title=$(( $(now) - start )) ;;
    "abertura: vila="*) village=$(( $(now) - start )) ;;
  esac; done < <(timeout 120 bash "$ROOT/scripts/godot-dev.sh" --path "$1" --resolution 1600x900 --audio-driver Dummy "${@:2}" 2>/dev/null)
  echo "$title $village"
}
median() { printf '%s\n' "$@" | grep -v '^-$' | sort -n | awk '{a[NR]=$1} END {if (NR) print (NR%2 ? a[(NR+1)/2] : int((a[NR/2]+a[NR/2+1])/2)); else print "-"}'; }

open_once "$CLIENT" -- --steps "menu;opened;quit" > /dev/null # a 1ª enche os caches de disco e de shader: não conta
if [ "$LOADED" = 1 ]; then
  set -m; bash "$ROOT/scripts/test.sh" > "$WORK/load.log" 2>&1 & LOAD_PID=$!; set +m
  sleep "${LW_OPEN_WARM_S:-15}"
fi
TITLES=() VILLAGES=() EMPTY=()
for i in $(seq "$RUNS"); do
  if [ "$LOADED" = 1 ] && ! kill -0 "$LOAD_PID" 2>/dev/null; then # os testes acabaram: recomeça, para a máquina seguir ocupada
    set -m; bash "$ROOT/scripts/test.sh" > "$WORK/load.log" 2>&1 & LOAD_PID=$!; set +m
  fi
  read -r empty _ <<< "$(open_once "$WORK/empty")"
  read -r title village <<< "$(open_once "$CLIENT" -- --steps "menu;opened;quit")"
  EMPTY+=("$empty"); TITLES+=("$title"); VILLAGES+=("$village")
  echo "abertura $i: título ${title} ms · vila ${village} ms · projeto vazio ${empty} ms · carga $(cut -d' ' -f1 /proc/loadavg 2>/dev/null || echo '?')"
done
T="$(median "${TITLES[@]}")"
echo "mediana ($RUNS, $([ "$LOADED" = 1 ] && echo carregada || echo ociosa)): título $T ms · vila $(median "${VILLAGES[@]}") ms · projeto vazio $(median "${EMPTY[@]}") ms"
[ "$T" != "-" ] || { echo "client-open: nenhuma abertura chegou ao título" >&2; exit 1; }
[ "$MAX" = 0 ] || [ "$T" -le "$MAX" ] || { echo "client-open: $T ms > alvo $MAX ms" >&2; exit 1; }
