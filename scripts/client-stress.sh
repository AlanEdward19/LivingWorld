#!/usr/bin/env bash
# FPS do cliente Godot, PAREADO contra a main (#457). Mede `stress:500` e a casa aberta (`fps:5`) do ramo atual e de <ref>
# em rodadas alternadas (cada rodada inverte quem vai primeiro) na mesma máquina e na mesma API, e dá o veredito.
# Uso: bash scripts/client-stress.sh [--compare [ref]] [--rounds N] [--tol PCT] [--no-house] [caminho-do-cliente]
#   sem --compare: só mede o ramo atual (N rodadas, padrão 3) e imprime a mediana, sem veredito.
#   --compare [ref]: ref padrão origin/main; cria um worktree temporário da ref e o remove ao sair; N padrão 5 pares.
# Saída: 0 sem regressão · 1 regressão · 2 sem Godot · 3 sem API · 4 amostras insuficientes (menos de 3 pares válidos).
# Veredito (cenário a cenário): regressão só se a MEDIANA do atual cair mais que a tolerância (LW_STRESS_TOL, padrão 3%) E mais da
# metade dos pares cair acima dela. Ruído da máquina dividida (um par ruim, uma ponta isolada) não reprova; queda real e constante sim.
# Ambiente: GODOT_BIN (senão scripts/find-godot.sh), LW_API_URL (padrão http://localhost:5000), LW_GODOT_LIMIT_S (limite por rodada,
# padrão 180 s; estourou = rodada falha, par descartado), LW_STRESS_STEPS e LW_STRESS_HOUSE_STEPS (passos de cada cenário).
set -uo pipefail

# Veredito: stress_verdict "<amostras base>" "<amostras atual>" <tol%> -> "medBase medAtual delta% paresAbaixo pares veredito".
# As listas são pareadas pela posição; entradas "-" (rodada falha) descartam o par.
stress_verdict() {
  awk -v base="$1" -v cur="$2" -v tol="$3" '
    function median(a, n,   i, j, t, s) {
      for (i = 1; i <= n; i++) s[i] = a[i]
      for (i = 2; i <= n; i++) { t = s[i]; for (j = i - 1; j >= 1 && s[j] > t; j--) s[j + 1] = s[j]; s[j + 1] = t }
      return (n % 2) ? s[(n + 1) / 2] : (s[n / 2] + s[n / 2 + 1]) / 2
    }
    BEGIN {
      nb = split(base, b, " "); nc = split(cur, c, " "); n = 0; below = 0
      for (i = 1; i <= nb && i <= nc; i++) {
        if (b[i] == "-" || c[i] == "-") continue
        n++; B[n] = b[i] + 0; C[n] = c[i] + 0
        if (C[n] < B[n] * (1 - tol / 100)) below++
      }
      if (n == 0) { print "0 0 0 0 0 insuficiente"; exit }
      mb = median(B, n); mc = median(C, n); d = (mc - mb) / mb * 100
      v = (mc < mb * (1 - tol / 100) && below * 2 > n) ? "regressao" : "sem regressao"
      printf "%.1f %.1f %.1f %d %d %s\n", mb, mc, d, below, n, v
    }'
}

[ "${BASH_SOURCE[0]}" != "$0" ] && return 0   # `source` só carrega as funções (testes)

cd "$(dirname "$0")/.."
. scripts/find-godot.sh
COMPARE=0; REF=origin/main; ROUNDS=""; TOL="${LW_STRESS_TOL:-3}"; HOUSE=1; PROJECT=client/godot
while [ $# -gt 0 ]; do
  case "$1" in
    --compare) COMPARE=1; if [ $# -gt 1 ] && [ "${2#-}" = "$2" ] && git rev-parse -q --verify "$2^{commit}" >/dev/null 2>&1; then REF="$2"; shift; fi ;;
    --rounds) ROUNDS="$2"; shift ;;
    --tol) TOL="$2"; shift ;;
    --no-house) HOUSE=0 ;;
    -h | --help) sed -n 2,11p "$0"; exit 0 ;;
    *) PROJECT="$1" ;;
  esac
  shift
done
[ -n "$ROUNDS" ] || { [ "$COMPARE" = 1 ] && ROUNDS=5 || ROUNDS=3; }
API="${LW_API_URL:-http://localhost:5000}"
LIMIT="${LW_GODOT_LIMIT_S:-180}"
STRESS_STEPS="${LW_STRESS_STEPS:-wait:2;stress:500;quit}"
HOUSE_STEPS="${LW_STRESS_HOUSE_STEPS:-menu;sandbox;wait:3;fps:5;quit}"
GODOT="$(find_godot)"; rc=$?
if [ "$rc" -ne 0 ]; then echo "$(lw_godot_missing_message)" >&2; exit 2; fi
curl -fs "$API/simulation/status" >/dev/null 2>&1 || { echo "API fora do ar em $API (suba uma e exporte LW_API_URL)" >&2; exit 3; }

# Caminho que o Godot do Windows entende (C:/...); no resto, o próprio.
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }
WORK=""; BASE_WT=""
cleanup() {
  [ -n "$BASE_WT" ] && git worktree remove --force "$BASE_WT" >/dev/null 2>&1
  [ -n "$WORK" ] && rm -rf "$WORK"
}
trap cleanup EXIT
CUR="$(native "$(cd "$PROJECT" && pwd)")"
BASE=""
if [ "$COMPARE" = 1 ]; then
  WORK="$(mktemp -d)"; BASE_WT="$WORK/base"
  git worktree add --detach "$BASE_WT" "$REF" >/dev/null 2>&1 || { echo "não consegui criar o worktree de $REF" >&2; BASE_WT=""; exit 2; }
  BASE="$(native "$BASE_WT/$PROJECT")"
  REFSHA="$(git rev-parse --short "$REF")"
fi

# Limite de tempo por rodada: timeout (GNU/Git Bash), gtimeout (macOS com coreutils) ou perl alarm.
limited() {
  if command -v timeout >/dev/null 2>&1; then timeout "$LIMIT" "$@"
  elif command -v gtimeout >/dev/null 2>&1; then gtimeout "$LIMIT" "$@"
  else perl -e 'alarm shift; exec @ARGV' "$LIMIT" "$@"; fi
}
for p in "$CUR" ${BASE:+"$BASE"}; do "$GODOT" --headless --path "$p" --editor --import --quit >/dev/null 2>&1 || true; done

# run_one <projeto> <passos> <regex do número> -> imprime "fps pior_ms" ("-" nas falhas)
run_one() {
  local out
  out="$(limited "$GODOT" --path "$1" -- --steps "$2" 2>&1)"; local code=$?
  local fps worst
  fps="$(printf '%s\n' "$out" | sed -n "s/^$3.*fps=\\([0-9.]*\\).*/\\1/p;s/^fps: \\([0-9.]*\\).*/\\1/p" | tail -n 1)"
  worst="$(printf '%s\n' "$out" | sed -n 's/.*pior_quadro_ms=\([0-9.]*\).*/\1/p' | tail -n 1)"
  if [ -z "$fps" ]; then echo "rodada FALHOU (código $code, limite ${LIMIT}s)" >&2; echo "- -"; else echo "$fps ${worst:--}"; fi
}

# bash 3.2 (macOS) não tem array associativo: uma variável por cenário e braço (B_stress, CW_house...).
add() { eval "$1=\"\${$1:-}\$2 \""; }
val() { eval "printf '%s' \"\${$1:-}\""; }
scenarios=(stress); [ "$HOUSE" = 1 ] && scenarios+=(house)
for sc in "${scenarios[@]}"; do
  steps="$STRESS_STEPS"; rx="stress:"; [ "$sc" = house ] && { steps="$HOUSE_STEPS"; rx="fps:"; }
  for r in $(seq 1 "$ROUNDS"); do
    if [ "$COMPARE" = 1 ]; then
      if [ $((r % 2)) -eq 1 ]; then first=base; else first=cur; fi
      for arm in "$first" $([ "$first" = base ] && echo cur || echo base); do
        proj="$CUR"; [ "$arm" = base ] && proj="$BASE"
        read -r f w < <(run_one "$proj" "$steps" "$rx")
        if [ "$arm" = base ]; then add "B_$sc" "$f"; add "BW_$sc" "$w"; else add "C_$sc" "$f"; add "CW_$sc" "$w"; fi
        echo "$sc par $r/$ROUNDS $arm: fps=$f pior_quadro_ms=$w"
      done
    else
      read -r f w < <(run_one "$CUR" "$steps" "$rx")
      add "C_$sc" "$f"; add "CW_$sc" "$w"
      echo "$sc rodada $r/$ROUNDS: fps=$f pior_quadro_ms=$w"
    fi
  done
done

median_of() { stress_verdict "$1" "$1" 0 | awk '{print $1}'; }
worst_of() { printf '%s\n' $1 | grep -v '^-$' | sort -g | tail -n 1; }
status=0; line="$(date +%F) ($(lw_os), pareado"
if [ "$COMPARE" = 0 ]; then
  for sc in "${scenarios[@]}"; do echo "$sc: mediana $(median_of "$(val "C_$sc")") FPS (${ROUNDS} rodadas, sem veredito: use --compare)"; done
  exit 0
fi
line="$line, $ROUNDS pares alternados, tolerância ${TOL}%) contra \`$REFSHA\` ($REF):"
for sc in "${scenarios[@]}"; do
  read -r mb mc d below n verdict < <(stress_verdict "$(val "B_$sc")" "$(val "C_$sc")" "$TOL")
  label="stress:500"; [ "$sc" = house ] && label='casa aberta `fps:5`'
  if [ "$verdict" = insuficiente ] || [ "$n" -lt 3 ]; then verdict=insuficiente; [ "$status" = 0 ] && status=4; fi
  [ "$verdict" = regressao ] && status=1
  wb="$(worst_of "$(val "BW_$sc")")"; wc="$(worst_of "$(val "CW_$sc")")"
  echo "== $label: mediana $mb -> $mc FPS (Δ ${d}%), pares abaixo da tolerância $below/$n, pior quadro ${wb:--} -> ${wc:--} ms: $verdict"
  line="$line $label ${mb//./,} → ${mc//./,} FPS (${d//./,}%, pior quadro ${wb:--} → ${wc:--} ms; $verdict);"
done
echo
echo "Linha para client/godot/docs/desempenho-por-pr.md:"
echo "${line%;}."
case "$status" in 0) echo "VEREDITO: sem regressão" ;; 1) echo "VEREDITO: REGRESSÃO" ;; *) echo "VEREDITO: inconclusivo (menos de 3 pares válidos)" ;; esac
exit "$status"
