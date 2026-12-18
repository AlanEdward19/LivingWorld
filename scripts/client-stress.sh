#!/usr/bin/env bash
# FPS do cliente Godot na cena que o jogador vê, PAREADO contra a main (#457, #528). Cenários (média, p1/p5 = FPS no percentil
# 99/95 do tempo de quadro, pior quadro e draw calls de cada um, pela linha do passo `perf` da #527):
#   stress  `stress:500`, 500 NPCs sintéticos (vsync)        house  casa do sandbox aberta, `menu;sandbox;wait:3;perf:5` (vsync)
#   village Vila do menu (150, `cidade-media`), vista da cidade, sem vsync    city  Cidade do menu (400, `grande-metropole`), idem
#   praca   #564: a Cidade (400) às 17h (8 h de mundo; depois anda a 1x), câmera de gente (3ª pessoa) em quem tem mais gente a 20 m, sem vsync
# API própria (build Release deste ramo, porta LW_STRESS_PORT, banco temporário): o mundo nasce pausado = mesma cena toda rodada.
# Uso: bash scripts/client-stress.sh [--compare [ref]] [--rounds N] [--tol PCT] [--p1-tol PCT] [--only a,b] [--no-house] [cliente]
#   (--only: stress, village, house, city, praca; a ref sem o passo `praca` (antes da #564) mede só o atual e o piso da praça)
#   sem --compare: mede o ramo atual (N rodadas, padrão 3), imprime as medianas e confere o piso.
#   --compare [ref]: ref padrão origin/main; worktree temporário da ref (removido ao sair); N padrão 5 pares alternados.
# Saída: 0 ok · 1 regressão ou piso furado (não pendente) · 2 sem Godot · 3 API própria não subiu · 4 menos de 3 pares válidos.
# #587: o Godot roda por scripts/godot-dev.sh; preferências, logs e cache de shaders da medida em $WORK/user (LW_USER_DIR, apagado no fim).
# Regressão (por cenário, na média E no p1): a MEDIANA do atual cai mais que a tolerância (média LW_STRESS_TOL 3%, p1
# LW_STRESS_P1_TOL 5%) E mais da metade dos pares cai acima dela; ruído da máquina dividida (um par ruim) não reprova.
# Piso AAA (FLOORS abaixo, referência RTX 3050): furou = exit 1. Um piso "pendente #N" (meta que uma issue aberta ainda vai
# cumprir) mede e imprime, mas só reprova quando a PR da #N tirar a pendência; hoje nenhum está pendente.
# Ambiente: GODOT_BIN (senão find-godot.sh), LW_STRESS_PORT (5293), LW_STRESS_API_DIR (pasta com a API já compilada),
# LW_GODOT_LIMIT_S (180 s por rodada), LW_STRESS_STEPS, LW_STRESS_HOUSE_STEPS, LW_STRESS_VILLAGE_STEPS, LW_STRESS_CITY_STEPS,
# LW_STRESS_PLAZA_STEPS.
set -uo pipefail

# Piso por cenário, "cenário:média_mín:p1_mín:pendência" ("-" = sem piso nesse número ou sem pendência). Meta AAA da auditoria
# (#527/#528): Cidade (400) média ≥ 90 e p1 ≥ 50 sem vsync; Vila (150) média e p1 ≥ 60; casa com vsync travada em ~60; stress o
# piso do ADR-0047 (50). Antes da #527 a Cidade e a Vila davam 15 e 40 FPS (o piso as reprova: `merge:0` prova); com ela, ~100 e ~160.
# Praça (#564): média ≥ 60 e p1 ≥ 45 perto da multidão, na câmera de gente.
FLOORS="stress:50:-:- house:55:50:- village:60:60:- city:90:50:- praca:60:45:-"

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

# Piso: floor_verdict <média> <p1> "<média_mín:p1_mín:pendência>" -> "ok" | "abaixo (…)" | "pendente #N (…)". "-" = sem medida.
floor_verdict() {
  awk -v a="$1" -v p="$2" -v spec="$3" 'BEGIN {
    split(spec, f, ":"); msg = ""
    if (f[1] != "-" && (a == "-" || a + 0 < f[1] + 0)) msg = sprintf("média %s < %s", a, f[1])
    if (f[2] != "-" && (p == "-" || p + 0 < f[2] + 0)) msg = msg (msg != "" ? ", " : "") sprintf("p1 %s < %s", p, f[2])
    if (msg == "") print "ok"
    else if (f[3] != "-" && f[3] != "") print "pendente " f[3] " (" msg ")"
    else print "abaixo (" msg ")"
  }'
}

# O piso do cenário em FLOORS, sem o nome ("50:-:-"); "-:-:-" se não tem.
floor_spec() {
  local entry
  for entry in $FLOORS; do [ "${entry%%:*}" = "$1" ] && { printf '%s' "${entry#*:}"; return; }; done
  printf -- '-:-:-'
}

# Mediana de uma lista com "-" (rodadas falhas); "-" se não sobra nada.
median_of() { local r; r="$(stress_verdict "$1" "$1" 0)"; case "$r" in *insuficiente) echo - ;; *) echo "${r%% *}" ;; esac; }

# A linha de medida de uma rodada -> "fps p1 p5 pior_ms draws" ("-" no que falta; "- - - - -" = rodada falha). Lê o `perf` (#527:
# avg_fps, p1_fps, p5_fps, worst_ms, draws e scope), o `stress` e o `fps` de antes. A vista da cidade (village, city) que não
# entrou na cidade (scope diferente de City) é rodada falha: mediria o mapa do mundo.
parse_measure() {
  local line=" $2" fps
  field() { local v; v="$(printf '%s\n' "$line" | sed -n "s/.* $1=\([0-9.]*\).*/\1/p")"; printf '%s' "$v"; }
  fps="$(field avg_fps)"; [ -n "$fps" ] || fps="$(field fps)"
  [ -n "$fps" ] || fps="$(printf '%s\n' "$line" | sed -n 's/^ fps: \([0-9.]*\).*/\1/p')"
  case "$1" in village | city | praca) case "$line" in *" scope="*) [[ "$line" == *" scope=City "* || "$line" == *" scope=City" ]] || fps="" ;; esac ;; esac
  [ -n "$fps" ] || { echo "- - - - -"; return; }
  local p1 p5 worst draws
  p1="$(field p1_fps)"; p5="$(field p5_fps)"; worst="$(field worst_ms)"; [ -n "$worst" ] || worst="$(field pior_quadro_ms)"; draws="$(field draws)"
  echo "$fps ${p1:--} ${p5:--} ${worst:--} ${draws:--}"
}

# O p1 reprova só nos cenários de cena real: o `stress` sintético move os 500 NPCs em lote a cada 30 quadros e o p1 dele pula de
# 30 a 58 FPS entre rodadas iguais (medido na #528).
P1_GATED="house village city praca"
p1_gated() { case " $P1_GATED " in *" $1 "*) return 0 ;; *) return 1 ;; esac; }
# A saída do stress_verdict reprova? ("... regressao" sim; "... sem regressao" e "... insuficiente" não)
is_regression() { case "$1" in *"sem regressao") return 1 ;; *" regressao") return 0 ;; *) return 1 ;; esac; }

[ "${BASH_SOURCE[0]}" != "$0" ] && return 0   # `source` só carrega as funções (testes)

cd "$(dirname "$0")/.."
. scripts/find-godot.sh
COMPARE=0; REF=origin/main; ROUNDS=""; TOL="${LW_STRESS_TOL:-3}"; P1TOL="${LW_STRESS_P1_TOL:-5}"; ONLY="stress,village,house,city,praca"
PROJECT=client/godot
while [ $# -gt 0 ]; do
  case "$1" in
    --compare) COMPARE=1; if [ $# -gt 1 ] && [ "${2#-}" = "$2" ] && git rev-parse -q --verify "$2^{commit}" >/dev/null 2>&1; then REF="$2"; shift; fi ;;
    --rounds) ROUNDS="$2"; shift ;;
    --tol) TOL="$2"; shift ;;
    --p1-tol) P1TOL="$2"; shift ;;
    --only) ONLY="$2"; shift ;;
    --no-house) ONLY="$(printf '%s' "$ONLY" | tr ',' '\n' | grep -vx house | paste -sd, -)" ;;
    -h | --help) sed -n 2,20p "$0"; exit 0 ;;
    *) PROJECT="$1" ;;
  esac
  shift
done
[ -n "$ROUNDS" ] || { [ "$COMPARE" = 1 ] && ROUNDS=5 || ROUNDS=3; }
scenarios=()
for sc in stress village house city praca; do case ",$ONLY," in *",$sc,"*) scenarios+=("$sc") ;; esac; done
[ "${#scenarios[@]}" -gt 0 ] || { echo "--only sem cenário conhecido (stress, village, house, city, praca): $ONLY" >&2; exit 2; }
LIMIT="${LW_GODOT_LIMIT_S:-180}"
CITY_VIEW="wait:5;city;wait:4;novsync;wait:1;perf:8,cidade;quit"
steps_of() {
  case "$1" in
    stress) printf '%s' "${LW_STRESS_STEPS:-wait:2;stress:500;quit}" ;;
    house) printf '%s' "${LW_STRESS_HOUSE_STEPS:-menu;sandbox;wait:3;perf:5,casa;quit}" ;;
    village) printf '%s' "${LW_STRESS_VILLAGE_STEPS:-$CITY_VIEW}" ;;
    city) printf '%s' "${LW_STRESS_CITY_STEPS:-$CITY_VIEW}" ;;
    praca) printf '%s' "${LW_STRESS_PLAZA_STEPS:-wait:5;city;wait:5;praca:20,30;wait:3;novsync;wait:1;perf:8,praca;quit}" ;;
  esac
}
label_of() {
  case "$1" in
    stress) printf 'stress:500' ;; house) printf 'casa aberta `perf:5`' ;;
    village) printf 'Vila (150) vista da cidade' ;; city) printf 'Cidade (400) vista da cidade' ;;
    praca) printf 'Praça da Cidade (400) às 17h, câmera de gente' ;;
  esac
}
GODOT="$(find_godot)"; rc=$?
if [ "$rc" -ne 0 ]; then echo "$(lw_godot_missing_message)" >&2; exit 2; fi

# Caminho que o Godot e o dotnet do Windows entendem (C:/...); no resto, o próprio.
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }
WORK="$(mktemp -d)"; BASE_WT=""; API_PID=""
cleanup() {
  if [ -n "$API_PID" ]; then # espera a API soltar o banco antes de apagar a pasta
    kill "$API_PID" >/dev/null 2>&1
    for _ in $(seq 1 20); do kill -0 "$API_PID" >/dev/null 2>&1 || break; sleep 0.5; done
  fi
  [ -n "$BASE_WT" ] && git worktree remove --force "$BASE_WT" >/dev/null 2>&1
  rm -rf "$WORK"
}
trap cleanup EXIT

# API própria: a cidade e a casa criam mundos, e a API do jogador (api.state, LW_API_URL) nunca é tocada.
PORT="${LW_STRESS_PORT:-5293}"; API="http://localhost:$PORT"
curl -fs "$API/simulation/status" >/dev/null 2>&1 && { echo "porta $PORT já tem uma API: escolha outra em LW_STRESS_PORT" >&2; exit 3; }
API_DIR="${LW_STRESS_API_DIR:-}"
if [ -z "$API_DIR" ]; then
  API_DIR="$WORK/api"
  dotnet build src/LivingWorld.Api -c Release -o "$API_DIR" -v q -nologo >"$WORK/build.log" 2>&1 || { cat "$WORK/build.log" >&2; echo "build da API falhou" >&2; exit 3; }
fi
# A chave de admin é só desta API (local, banco temporário): a praça avança o mundo em horas inteiras (passo do admin) e o põe para andar.
STRESS_ADMIN="stress-$$-$RANDOM"
ADMIN_TOKEN="$STRESS_ADMIN" ConnectionStrings__World="Data Source=$(native "$WORK/stress.db")" TICK_LOOP_ENABLED=true \
  dotnet "$API_DIR/LivingWorld.Api.dll" --urls "$API" >"$WORK/api.log" 2>&1 &
API_PID=$!
for _ in $(seq 1 90); do curl -fs "$API/simulation/status" >/dev/null 2>&1 && break; sleep 1; done
curl -fs "$API/simulation/status" >/dev/null 2>&1 || { tail -n 20 "$WORK/api.log" >&2; echo "API própria fora do ar em $API" >&2; exit 3; }
export LW_API_URL="$API" LW_USER_DIR="$(native "$WORK/user")" GODOT_BIN="$GODOT" # #587: nunca o user:// do jogador
unset LW_ADMIN_TOKEN # mundo pausado: a mesma cena em toda rodada

# Mundo do menu (o período do cartão com a semente dele), pausado. WORLD guarda qual está aberto (a casa cria o seu).
# `open_world <período> [horas]`: o mundo anda até N horas inteiras (o passo do admin, determinístico) e segue pausado. O mesmo
# período já aberto com menos horas só avança o que falta (a API recusa outro mundo com a mesma seed: a praça vem depois da cidade).
WORLD=""
open_world() {
  local want="${2:-0}" from=0
  [ "$WORLD" = "$1@$want" ] && return 0
  if [ "${WORLD%@*}" = "$1" ] && [ "${WORLD#*@}" -le "$want" ]; then from="${WORLD#*@}"; else create_world "$1"; fi
  for _ in $(seq $((from + 1)) "$want"); do
    admin_post simulation/step || { echo "não consegui avançar o mundo $1 na API própria" >&2; exit 3; }
  done
  WORLD="$1@$want"
}
create_world() {
  curl -fs "$API/periods/$1" | python3 -c '
import json, sys
body = json.loads(sys.stdin.buffer.read().decode("utf-8")) # UTF-8 também no Windows (cp1252 por padrão)
scenario = body["periodDefinition"]
if isinstance(scenario, str): scenario = json.loads(scenario)
print(json.dumps({"scenarioJson": json.dumps(scenario), "name": "stress " + sys.argv[1], "periodId": sys.argv[1]}))' "$1" |
    curl -fs -X POST -H 'Content-Type: application/json' --data-binary @- "$API/worlds/create" >/dev/null ||
    { echo "não consegui criar o mundo $1 na API própria" >&2; exit 3; }
}
admin_post() { curl -fs -X POST -H "X-Admin-Token: $STRESS_ADMIN" -H "X-Admin-Actor: client-stress" -H 'Content-Type: application/json' \
  ${2:+--data "$2"} "$API/$1" >/dev/null; }
# A praça mede a multidão andando: pausado (`NpcActor.frozen`) ninguém caminha e a pose parada sai barata. O mundo anda no tempo de
# quem joga (Δ 50 ms, 20 ticks/s), como na #552; cada rodada vê a praça um pouco depois, e os pares alternados dividem a deriva.
run_world() {
  admin_post simulation/tick-delta '{"deltaMs":50}' && admin_post simulation/speed '{"ticksPerSecond":20}' && admin_post simulation/resume ||
    { echo "não consegui pôr o mundo $WORLD para andar na API própria" >&2; exit 3; }
}

CUR="$(native "$(cd "$PROJECT" && pwd)")"
BASE=""
if [ "$COMPARE" = 1 ]; then
  BASE_WT="$WORK/base"
  git worktree add --detach "$BASE_WT" "$REF" >/dev/null 2>&1 || { echo "não consegui criar o worktree de $REF" >&2; BASE_WT=""; exit 2; }
  case "$PROJECT" in /* | ?:*) BASE="$(native "$BASE_WT/client/godot")" ;; *) BASE="$(native "$BASE_WT/$PROJECT")" ;; esac # cópia fora do repo: a base é o cliente da ref
  REFSHA="$(git rev-parse --short "$REF")"
fi

# Limite de tempo por rodada: timeout (GNU/Git Bash), gtimeout (macOS com coreutils) ou perl alarm.
limited() {
  if command -v timeout >/dev/null 2>&1; then timeout "$LIMIT" "$@"
  elif command -v gtimeout >/dev/null 2>&1; then gtimeout "$LIMIT" "$@"
  else perl -e 'alarm shift; exec @ARGV' "$LIMIT" "$@"; fi
}
for p in "$CUR" ${BASE:+"$BASE"}; do bash scripts/godot-dev.sh --headless --path "$p" --editor --import --quit >/dev/null 2>&1 || true; done

# run_one <projeto> <cenário> -> "fps p1 p5 pior_ms draws" ("-" no que falta). Cliente sem o passo `perf` (#527; ex.: uma
# main antiga) mede com o `fps` de antes: só média e pior quadro.
run_one() {
  local steps out code
  steps="$(steps_of "$2")"
  grep -q '"perf":' "$1/Scenes/dev_steps.gd" 2>/dev/null || steps="$(printf '%s' "$steps" | sed 's/perf:\([0-9.]*\)[^;]*/fps:\1/g')"
  out="$(limited bash scripts/godot-dev.sh --path "$1" -- --steps "$steps" 2>&1)"; code=$?
  out="$(parse_measure "$2" "$(printf '%s\n' "$out" | grep -E '^(stress|fps|perf\[[^]]*\]): ' | tail -n 1)")"
  [ "$out" = "- - - - -" ] && echo "rodada FALHOU (código $code, limite ${LIMIT}s)" >&2
  echo "$out"
}

# bash 3.2 (macOS) não tem array associativo: uma variável por cenário, braço e número (B_city, CP_city, BD_house...).
add() { eval "$1=\"\${$1:-}\$2 \""; }
val() { eval "printf '%s' \"\${$1:-}\""; }
record() { # record <B|C> <cenário> <fps p1 p5 pior draws>
  add "$1_$2" "$3"; add "$1P_$2" "$4"; add "$1F_$2" "$5"; add "$1W_$2" "$6"; add "$1D_$2" "$7"
}
# A ref tem o cenário? A praça precisa do passo `praca` (#564); sem ele a base mediria outra cena: mede só o atual e o piso.
base_has() { [ "$1" != praca ] || grep -q '"praca":' "$BASE/Scenes/dev_steps.gd" 2>/dev/null; }
# run_pairs <cenário> <de> <até>: as rodadas (ou pares alternados) de <de> a <até>; cada par inverte quem vai primeiro.
run_pairs() {
  local sc="$1" r first arm proj f p p5 w d
  for r in $(seq "$2" "$3"); do
    if [ "$COMPARE" = 1 ] && base_has "$sc"; then
      if [ $((r % 2)) -eq 1 ]; then first=base; else first=cur; fi
      for arm in "$first" $([ "$first" = base ] && echo cur || echo base); do
        proj="$CUR"; [ "$arm" = base ] && proj="$BASE"
        read -r f p p5 w d < <(run_one "$proj" "$sc")
        if [ "$arm" = base ]; then record B "$sc" "$f" "$p" "$p5" "$w" "$d"; else record C "$sc" "$f" "$p" "$p5" "$w" "$d"; fi
        echo "$sc par $r/$3 $arm: fps=$f p1=$p p5=$p5 pior_quadro_ms=$w draws=$d"
      done
    else
      read -r f p p5 w d < <(run_one "$CUR" "$sc")
      record C "$sc" "$f" "$p" "$p5" "$w" "$d"
      echo "$sc rodada $r/$3: fps=$f p1=$p p5=$p5 pior_quadro_ms=$w draws=$d"
    fi
  done
}
# A queda na média ou no p1 do cenário (o p1 do stress é só informativo: P1_GATED).
regressed() {
  is_regression "$(stress_verdict "$(val "B_$1")" "$(val "C_$1")" "$TOL")" && return 0
  p1_gated "$1" && is_regression "$(stress_verdict "$(val "BP_$1")" "$(val "CP_$1")" "$P1TOL")"
}
for sc in "${scenarios[@]}"; do
  case "$sc" in stress | village) open_world cidade-media ;; city) open_world grande-metropole ;; praca) open_world grande-metropole 8 && run_world ;; house) WORLD="" ;; esac
  run_pairs "$sc" 1 "$ROUNDS"
  # Máquina dividida: um processo alheio derruba 3 de 5 pares de um lado só. Queda vista é confirmada com outros N pares e o
  # veredito sai dos 2N; a queda real fica, o ruído se dilui.
  if [ "$COMPARE" = 1 ] && regressed "$sc"; then
    echo "$sc: queda nos $ROUNDS pares; confirmando com mais $ROUNDS"
    run_pairs "$sc" $((ROUNDS + 1)) $((ROUNDS * 2))
  fi
  if [ "$sc" = praca ]; then admin_post simulation/pause; fi # o mundo andando não vaza para outro cenário
done

worst_of() { printf '%s\n' $1 | grep -v '^-$' | sort -g | tail -n 1; }
int_of() { [ "$1" = - ] && echo - || printf '%.0f' "$1"; }
comma() { printf '%s' "${1//./,}"; }
status=0
floor_of() { floor_verdict "$(median_of "$(val "C_$1")")" "$(median_of "$(val "CP_$1")")" "$(floor_spec "$1")"; }
if [ "$COMPARE" = 0 ]; then
  for sc in "${scenarios[@]}"; do
    fl="$(floor_of "$sc")"; case "$fl" in abaixo*) status=1 ;; esac
    echo "$(label_of "$sc"): mediana $(median_of "$(val "C_$sc")") FPS, p1 $(median_of "$(val "CP_$sc")"), p5 $(median_of "$(val "CF_$sc")"), pior quadro $(worst_of "$(val "CW_$sc")") ms, draws $(int_of "$(median_of "$(val "CD_$sc")")") (${ROUNDS} rodadas; piso: $fl)"
  done
  case "$status" in 0) echo "PISO: ok (pendências não bloqueiam; regressão: use --compare)" ;; *) echo "PISO: FURADO" ;; esac
  exit "$status"
fi
line="$(date +%F) ($(lw_os), pareado, $ROUNDS pares alternados (+$ROUNDS de confirmação no cenário com queda), tolerância ${TOL}% na média e ${P1TOL}% no p1) contra \`$REFSHA\` ($REF):"
for sc in "${scenarios[@]}"; do
  if ! base_has "$sc"; then
    fl="$(floor_of "$sc")"; case "$fl" in abaixo*) status=1 ;; esac
    echo "== $(label_of "$sc"): a ref não tem o cenário; atual $(median_of "$(val "C_$sc")") FPS, p1 $(median_of "$(val "CP_$sc")"); piso: $fl"
    line="$line $(label_of "$sc") (ref sem o cenário) $(comma "$(median_of "$(val "C_$sc")")") FPS, p1 $(comma "$(median_of "$(val "CP_$sc")")"), piso $fl;"
    continue
  fi
  read -r mb mc d below n verdict < <(stress_verdict "$(val "B_$sc")" "$(val "C_$sc")" "$TOL")
  if [ "$verdict" = insuficiente ] || [ "$n" -lt 3 ]; then verdict=insuficiente; [ "$status" = 0 ] && status=4; fi
  [ "$verdict" = regressao ] && status=1
  p1="sem p1 na base"
  if ! p1_gated "$sc"; then
    p1="p1 $(median_of "$(val "BP_$sc")") -> $(median_of "$(val "CP_$sc")") (informativo)"
  elif [ "$(median_of "$(val "BP_$sc")")" != - ]; then
    read -r pb pc pd pbelow pn pverdict < <(stress_verdict "$(val "BP_$sc")" "$(val "CP_$sc")" "$P1TOL")
    if [ "$pverdict" = insuficiente ] || [ "$pn" -lt 3 ]; then pverdict=insuficiente; [ "$status" = 0 ] && status=4; fi
    [ "$pverdict" = regressao ] && status=1
    p1="p1 $pb -> $pc ($pd%, $pbelow/$pn pares abaixo: $pverdict)"
  else
    p1="$p1, atual $(median_of "$(val "CP_$sc")")"
  fi
  wb="$(worst_of "$(val "BW_$sc")")"; wc="$(worst_of "$(val "CW_$sc")")"
  db="$(int_of "$(median_of "$(val "BD_$sc")")")"; dc="$(int_of "$(median_of "$(val "CD_$sc")")")"
  fl="$(floor_of "$sc")"; case "$fl" in abaixo*) status=1 ;; esac
  echo "== $(label_of "$sc"): média $mb -> $mc FPS (Δ ${d}%, $below/$n pares abaixo: $verdict); $p1; p5 $(median_of "$(val "CF_$sc")"); pior quadro ${wb:--} -> ${wc:--} ms; draws $db -> $dc; piso: $fl"
  line="$line $(label_of "$sc") média $(comma "$mb") → $(comma "$mc") FPS ($(comma "$d")%; $verdict), $(comma "$p1"), draws $db → $dc, pior quadro $(comma "${wb:--}") → $(comma "${wc:--}") ms, piso $fl;"
done
echo
echo "Linha para client/godot/docs/desempenho-por-pr.md:"
echo "${line%;}."
case "$status" in 0) echo "VEREDITO: sem regressão (piso pendente não bloqueia)" ;; 1) echo "VEREDITO: REGRESSÃO OU PISO FURADO" ;; *) echo "VEREDITO: inconclusivo (menos de 3 pares válidos)" ;; esac
exit "$status"
