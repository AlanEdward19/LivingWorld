#!/usr/bin/env bash
# FPS do cliente Godot na cena que o jogador vê, PAREADO contra a main (#457, #528). Cenários (média, p1/p5 = FPS no percentil
# 99/95 do tempo de quadro, pior quadro e draw calls de cada um, pela linha do passo `perf` da #527):
#   stress  `stress:500`, 500 NPCs sintéticos, sem vsync     house  #828: casa do sandbox por dentro, no corpo de quem mora, sem vsync
#   village Vila do menu (150, `cidade-media`), vista da cidade, sem vsync    city  Cidade do menu (400, `grande-metropole`), idem
#   praca   #564: a Cidade (400), câmera de gente (3ª pessoa) em quem tem mais gente a 20 m, sem vsync. #1320: em toda rodada o mundo é refeito e
#           para às 17:00 em ponto (8 h), a pessoa sai desse estado (`praca: tick= id= em_volta=`) e só então ele anda a 1x
# API própria (build Release deste ramo, porta LW_STRESS_PORT, banco temporário): o mundo nasce pausado = mesma cena toda rodada.
# #683: com --compare e o motor diferente da ref (`src/`, `scenarios/` ou o build), cada braço roda na API DELE (a da ref é compilada do
# worktree): o mesmo período, a mesma semente e a mesma hora, cada um no seu motor. Motor igual: uma API só, sem build a mais. A saída diz qual.
# Uso: bash scripts/client-stress.sh [--compare [ref]] [--rounds N] [--tol PCT] [--p1-tol PCT] [--only a,b] [--no-house] [cliente]
#   (--only: stress, village, house, city, praca; a ref sem a praça de cena fixa (antes da #1320) ou `casa` (antes da #828) mede só o atual e o piso)
# Rodada falha (não conta): vista da cidade fora da cidade, casa sem o corpo dentro, casa ou praça com outra cena que a da 1ª rodada, `useverb:` que não aconteceu.
#   sem --compare: mede o ramo atual (N rodadas, padrão 3), imprime as medianas e confere o piso.
#   --compare [ref]: ref padrão origin/main; worktree temporário da ref (removido ao sair); N padrão 5 pares alternados.
# Saída: 0 ok · 1 regressão ou piso furado (não pendente) · 2 sem Godot · 3 API própria não subiu · 4 menos de 3 pares válidos.
# #587: o Godot roda por scripts/godot-dev.sh; preferências, logs e cache de shaders da medida em $WORK/user (LW_USER_DIR, apagado no fim).
# Regressão (por cenário, na média E no p1): a MEDIANA do atual cai mais que a tolerância (média LW_STRESS_TOL 3%, p1
# LW_STRESS_P1_TOL 5%) E mais da metade dos pares cai acima dela; ruído da máquina dividida (um par ruim) não reprova.
# Piso AAA (FLOORS abaixo, referência RTX 3050): furou = exit 1. Um piso "pendente #N" (meta que uma issue aberta ainda vai
# cumprir) mede e imprime, mas só reprova quando a PR da #N tirar a pendência; hoje nenhum está pendente.
# Ambiente: GODOT_BIN (senão find-godot.sh), LW_STRESS_PORT (5293; a API da ref na seguinte, ou em LW_STRESS_BASE_PORT),
# LW_STRESS_API_DIR (pasta com a API do ramo já compilada), LW_STRESS_BASE_API_DIR (idem, a da ref),
# LW_GODOT_LIMIT_S (180 s por rodada), LW_STRESS_STEPS, LW_STRESS_HOUSE_STEPS, LW_STRESS_VILLAGE_STEPS, LW_STRESS_CITY_STEPS,
# LW_STRESS_PLAZA_STEPS,
# LW_STRESS_HOUSE_TPS (ticks de 50 ms por segundo na casa: 0.01 = parada na mesma hora; com `useverb:` nos passos, 20 = tempo de quem joga).
set -uo pipefail

# Piso por cenário, "cenário:média_mín:p1_mín:pendência" ("-" = sem piso nesse número ou sem pendência). Meta AAA da auditoria
# (#527/#528): Cidade (400) média ≥ 90 e p1 ≥ 50 sem vsync; Vila (150) média e p1 ≥ 60; casa com vsync travada em ~60; stress o
# piso do ADR-0047 (50). Antes da #527 a Cidade e a Vila davam 15 e 40 FPS (o piso as reprova: `merge:0` prova); com ela, ~100 e ~160.
# Casa (#828): medida por dentro na RTX 3050 em 2026-12-26, 8 rodadas: mediana 284 FPS e p1 201 (rodadas de 279 a 291; p1 de 167 a 209).
# O piso guarda 10% de folga na média e 15% no p1.
# Praça (#564): média ≥ 60 e p1 ≥ 45 perto da multidão, na câmera de gente.
FLOORS="stress:50:-:- house:255:170:- village:60:60:- city:90:50:- praca:60:45:-"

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
  if [ "$1" = city ] && [ -n "${LW_CITY_PROFILE:-}" ]; then printf '%s' '-:-:-'; return; fi
  local entry
  for entry in $FLOORS; do [ "${entry%%:*}" = "$1" ] && { printf '%s' "${entry#*:}"; return; }; done
  printf -- '-:-:-'
}

# Mediana de uma lista com "-" (rodadas falhas); "-" se não sobra nada.
median_of() { local r; r="$(stress_verdict "$1" "$1" 0)"; case "$r" in *insuficiente) echo - ;; *) echo "${r%% *}" ;; esac; }

# A linha de medida de uma rodada -> "fps p1 p5 pior_ms draws" ("-" no que falta; "- - - - -" = rodada falha). Lê o `perf` (#527:
# avg_fps, p1_fps, p5_fps, worst_ms, draws e scope), o `stress` e o `fps` de antes. A vista da cidade (village, city) que não
# entrou na cidade (scope diferente de City) é rodada falha: mediria o mapa do mundo. #828: a casa pede também o corpo dentro (`dentro=<prédio>`).
parse_measure() {
  local line=" $2" fps
  field() { local v; v="$(printf '%s\n' "$line" | sed -n "s/.* $1=\([0-9.]*\).*/\1/p")"; printf '%s' "$v"; }
  fps="$(field avg_fps)"; [ -n "$fps" ] || fps="$(field fps)"
  [ -n "$fps" ] || fps="$(printf '%s\n' "$line" | sed -n 's/^ fps: \([0-9.]*\).*/\1/p')"
  case "$1" in village | city | praca) case "$line" in *" scope="*) [[ "$line" == *" scope=City "* || "$line" == *" scope=City" ]] || fps="" ;; esac ;; esac
  [ "$(field npcs)" != 0 ] || fps="" # cena sem ninguém não é a cena: o retrato da cidade não chegou
  [ "$1" != house ] || [[ "$line" == *" scope=City "* && "$line" == *" dentro="[0-9]* ]] || fps=""
  [ -n "$fps" ] || { echo "- - - - -"; return; }
  local p1 p5 worst draws
  p1="$(field p1_fps)"; p5="$(field p5_fps)"; worst="$(field worst_ms)"; [ -n "$worst" ] || worst="$(field pior_quadro_ms)"; draws="$(field draws)"
  echo "$fps ${p1:--} ${p5:--} ${worst:--} ${draws:--}"
}

# #828: por que a rodada não vale, lido na saída do cliente ("" = vale). O `useverb:` que não aconteceu conta em qualquer cenário.
round_problem() { # round_problem <cenário> <saída> <cena da 1ª rodada, "" = livre>
  local bad scene
  bad="$(printf '%s\n' "$2" | tr -d '\r' | grep -m1 -E '^(useverb|casa|praca): FALHOU')"
  [ -n "$bad" ] && { echo "$bad"; return; }
  scene="$(scene_of "$2")"
  if [ "$1" = praca ]; then
    if [ -z "$scene" ]; then echo "a praça não disse a cena (falta o passo \`praca\`)"
    elif [ -n "$3" ] && [ "$scene" != "$3" ]; then echo "outra cena: [$scene], a 1ª rodada foi [$3]"; fi
    return
  fi
  [ "$1" = house ] || return 0
  if [ -z "$scene" ]; then echo "a casa não disse a cena (falta o passo \`casa\`)"
  elif [[ "$scene" != *" gente="[0-9]* ]]; then echo "ninguém na cena: [$scene]"
  elif [ -n "$3" ] && [ "$scene" != "$3" ]; then echo "outra cena: [$scene], a 1ª rodada foi [$3]"; fi
}
scene_of() { printf '%s\n' "$1" | tr -d '\r' | grep -m1 -E '^(casa: corpo|praca: tick)='; }

# O p1 reprova só nos cenários de cena real: o `stress` sintético move os 500 NPCs em lote a cada 30 quadros e o p1 dele pula de
# 30 a 58 FPS entre rodadas iguais (medido na #528).
P1_GATED="house village city praca"
p1_gated() { case " $P1_GATED " in *" $1 "*) return 0 ;; *) return 1 ;; esac; }
# A saída do stress_verdict reprova? ("... regressao" sim; "... sem regressao" e "... insuficiente" não)
is_regression() { case "$1" in *"sem regressao") return 1 ;; *" regressao") return 0 ;; *) return 1 ;; esac; }

# #683: o motor (o que muda o mundo que a API entrega) da ref é outro? Compara a ref com a árvore de trabalho: vale o que ainda não foi
# commitado e o arquivo novo sem `git add`. Erro do git conta como diferente: na dúvida, cada braço na sua API.
ENGINE_PATHS="src scenarios Directory.Build.props NuGet.config"
engine_changed() {
  # shellcheck disable=SC2086
  git diff --quiet "$1" -- $ENGINE_PATHS 2>/dev/null || return 0
  # shellcheck disable=SC2086
  [ -n "$(git ls-files --others --exclude-standard -- $ENGINE_PATHS)" ]
}

# #794: até ali o cliente somava o delta do motor, que o Godot corta em 133 ms: abaixo de 7,5 FPS ele diz 7,5, e o p1 e o pior quadro param
# em 133 ms. Com um lado de cada jeito, a cena lenta não se compara (falsa queda, ou queda escondida): a saída avisa. Vazio = os dois iguais.
by_clock() { [ -f "$1/Scenes/dev/frame_clock.gd" ]; }
measure_note() { # measure_note <cliente da base> <cliente atual>
  local side
  if by_clock "$1"; then by_clock "$2" && return; side="o ramo ainda mede"; else by_clock "$2" || return; side="a ref ainda mede"; fi
  echo "ATENÇÃO: $side pelo delta do motor (antes da #794), o outro lado pelo relógio: média abaixo de 7,5 FPS, quadro acima de 133 ms e o \`stress\` inteiro (contava a montagem da multidão) não se comparam"
}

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
# A casa por último: ela cria e apaga mundos e deixa o laço do motor quase parado.
for sc in stress village city praca house; do case ",$ONLY," in *",$sc,"*) scenarios+=("$sc") ;; esac; done
[ "${#scenarios[@]}" -gt 0 ] || { echo "--only sem cenário conhecido (stress, village, house, city, praca): $ONLY" >&2; exit 2; }
LIMIT="${LW_GODOT_LIMIT_S:-180}"
# Com `useverb:`, o `perf` só começa com o corpo já no uso (`usestart`), não na caminhada até o móvel.
HOUSE_STEPS="${LW_STRESS_HOUSE_STEPS:-wait:5;casa:90;novsync;wait:1;perf:8,casa;quit}"
case "$HOUSE_STEPS" in *usestart*) ;; *) HOUSE_STEPS="$(printf '%s' "$HOUSE_STEPS" | sed 's/useverb:[^;]*/&;usestart:60/g')" ;; esac
case "$HOUSE_STEPS" in *useverb:*) HOUSE_TPS="${LW_STRESS_HOUSE_TPS:-20}" ;; *) HOUSE_TPS="${LW_STRESS_HOUSE_TPS:-0.01}" ;; esac
CITY_VIEW="wait:5;city;wait:4;novsync;wait:1;perf:8,cidade;quit"
steps_of() {
  case "$1" in
    stress) printf '%s' "${LW_STRESS_STEPS:-wait:2;novsync;wait:1;stress:500;quit}" ;;
    house) printf '%s' "$HOUSE_STEPS" ;;
    village) printf '%s' "${LW_STRESS_VILLAGE_STEPS:-$CITY_VIEW}" ;;
    city) printf '%s' "${LW_STRESS_CITY_STEPS:-$CITY_VIEW}" ;;
    praca) printf '%s' "${LW_STRESS_PLAZA_STEPS:-wait:5;city;wait:5;praca:20,30;novsync;anda:30;wait:4;perf:8,praca;quit}" ;;
  esac
}
label_of() {
  case "$1" in
    stress) printf 'stress:500' ;; house) printf 'casa do sandbox por dentro (#828)' ;;
    village) printf 'Vila (150) vista da cidade' ;; city) printf 'Cidade (400) vista da cidade' ;;
    praca) printf 'Praça da Cidade (400) às 17h, câmera de gente' ;;
  esac
}
GODOT="$(find_godot)"; rc=$?
if [ "$rc" -ne 0 ]; then echo "$(lw_godot_missing_message)" >&2; exit 2; fi

# Caminho que o Godot e o dotnet do Windows entendem (C:/...); no resto, o próprio.
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }
WORK="$(mktemp -d)"; BASE_WT=""; API_PIDS=""
cleanup() {
  local pid
  for pid in $API_PIDS; do kill "$pid" >/dev/null 2>&1; done
  for pid in $API_PIDS; do # espera a API soltar o banco antes de apagar a pasta
    for _ in $(seq 1 20); do kill -0 "$pid" >/dev/null 2>&1 || break; sleep 0.5; done
  done
  [ -n "$BASE_WT" ] && git worktree remove --force "$BASE_WT" >/dev/null 2>&1
  rm -rf "$WORK"
}
trap cleanup EXIT

# A ref num worktree temporário: o cliente da base e, com o motor diferente (#683), a API dela.
ARMS=cur
if [ "$COMPARE" = 1 ]; then
  BASE_WT="$WORK/base"
  git worktree add --detach "$BASE_WT" "$REF" >/dev/null 2>&1 || { echo "não consegui criar o worktree de $REF" >&2; BASE_WT=""; exit 2; }
  if [ -n "${LW_CITY_PROFILE:-}" ]; then
    # O medidor é idêntico nos dois lados. Nenhum código de jogo da referência é substituído.
    cp "$PROJECT/Scenes/frame_meter.gd" "$BASE_WT/client/godot/Scenes/frame_meter.gd"
  fi
  REFSHA="$(git rev-parse --short "$REF")"
  if engine_changed "$REF" || [ -n "${LW_CITY_PROFILE:-}" ]; then ARMS="cur base"; fi
fi

# API própria: a cidade e a casa criam mundos, e a API do jogador (api.state, LW_API_URL) nunca é tocada.
PORT_cur="${LW_STRESS_PORT:-5293}"; PORT_base="${LW_STRESS_BASE_PORT:-$((PORT_cur + 1))}"
API_DIR_cur="${LW_STRESS_API_DIR:-}"; API_DIR_base="${LW_STRESS_BASE_API_DIR:-}"
of() { eval "printf '%s' \"\${$1_$2:-}\""; } # of <VAR> <braço>
# A chave de admin é só destas APIs (locais, banco temporário): a praça avança o mundo em horas inteiras (passo do admin) e o põe para andar.
STRESS_ADMIN="stress-$$-$RANDOM"
for arm in $ARMS; do
  url="http://localhost:$(of PORT "$arm")"
  curl -fs "$url/simulation/status" >/dev/null 2>&1 && { echo "porta $(of PORT "$arm") já tem uma API: escolha outra em LW_STRESS_PORT (a da ref: LW_STRESS_BASE_PORT)" >&2; exit 3; }
  dir="$(of API_DIR "$arm")"
  if [ -z "$dir" ]; then
    dir="$WORK/api-$arm"; tree="$PWD"; [ "$arm" = base ] && tree="$BASE_WT"
    (cd "$tree" && dotnet build src/LivingWorld.Api -c Release -o "$dir" -v q -nologo) >"$WORK/build-$arm.log" 2>&1 ||
      { cat "$WORK/build-$arm.log" >&2; echo "build da API falhou ($arm)" >&2; exit 3; }
  fi
  mkdir -p "$WORK/data-$arm" # uma pasta por API: os mundos criados ficam ao lado do banco, e a mesma semente dá o mesmo id de mundo nos dois braços
  ADMIN_TOKEN="$STRESS_ADMIN" ConnectionStrings__World="Data Source=$(native "$WORK/data-$arm/stress.db")" TICK_LOOP_ENABLED=true \
    dotnet "$dir/LivingWorld.Api.dll" --urls "$url" >"$WORK/api-$arm.log" 2>&1 &
  API_PIDS="$API_PIDS $!"
  eval "API_PID_$arm=\$!"
  eval "API_$arm=\$url"
done
for arm in $ARMS; do
  url="$(of API "$arm")"
  for _ in $(seq 1 90); do curl -fs "$url/simulation/status" >/dev/null 2>&1 && break; sleep 1; done
  curl -fs "$url/simulation/status" >/dev/null 2>&1 || { tail -n 20 "$WORK/api-$arm.log" >&2; echo "API própria fora do ar em $url" >&2; exit 3; }
done
if [ "$ARMS" = "cur base" ]; then API_NOTE="motor diferente, uma API por braço"
  echo "API: o motor mudou desde $REFSHA; base = API da ref ($API_base), atual = API do ramo ($API_cur)"
else API_base="$API_cur"; API_NOTE="motor igual, a mesma API"
  [ "$COMPARE" = 1 ] && echo "API: o motor é o mesmo da ref $REFSHA; base e atual = API do ramo ($API_cur)"
fi
export LW_USER_DIR="$(native "$WORK/user")" GODOT_BIN="$GODOT" # #587: nunca o user:// do jogador
unset LW_ADMIN_TOKEN # mundo pausado: a mesma cena em toda rodada

# Mundo do menu (o período do cartão com a semente dele), pausado. WORLD guarda qual está aberto (a casa cria o seu).
# Com duas APIs, as duas abrem o mesmo período.
WORLD=""
open_world() {
  local arm
  [ "$WORLD" = "$1" ] && return 0
  for arm in $ARMS; do create_world "$1" "$(of API "$arm")"; done
  WORLD="$1"
}
create_world() { # create_world <período> <api>
  curl -fs "$2/periods/$1" | python3 -c '
import json, os, sys
body = json.loads(sys.stdin.buffer.read().decode("utf-8")) # UTF-8 também no Windows (cp1252 por padrão)
scenario = body["periodDefinition"]
if isinstance(scenario, str): scenario = json.loads(scenario)
if sys.argv[1] == "cidade-media" and os.environ.get("LW_CITY_PROFILE") == "free":
    scenario["Width"] = max(scenario["Width"], 180)
    scenario["Height"] = max(scenario["Height"], 180)
    stops = [
        {"Name": "Povoado Norte", "X": 130, "Y": 30},
        {"Name": "Povoado Sul", "X": 130, "Y": 130},
    ]
    scenario.setdefault("Settlements", []).extend(stops)
    scenario.setdefault("Cities", []).extend(
        dict(stop, FoundedAtTick=0, AggregatePool={"Count": 0, "WealthSum": 0, "HealthSum": 0})
        for stop in stops
    )
print(json.dumps({"scenarioJson": json.dumps(scenario), "name": "stress " + sys.argv[1], "periodId": sys.argv[1]}))' "$1" |
    curl -fs -X POST -H 'Content-Type: application/json' --data-binary @- "$2/worlds/create" >/dev/null ||
    { echo "não consegui criar o mundo $1 na API própria ($2)" >&2; exit 3; }
}
admin_post() { # admin_post <braço> <rota> [corpo]
  curl -fs -X POST -H "X-Admin-Token: $STRESS_ADMIN" -H "X-Admin-Actor: client-stress" -H 'Content-Type: application/json' \
    ${3:+--data "$3"} "$(of API "$1")/$2" >/dev/null
}
# A praça mede a multidão andando: pausado (`NpcActor.frozen`) ninguém caminha e a pose parada sai barata. O mundo anda no tempo de
# quem joga (Δ 50 ms, 20 ticks/s), como na #552. #1320: ele andava sem parar entre as rodadas, e cada uma via outra gente em outro canto. Agora
# é refeito em toda rodada (mesma semente, 8 passos de uma hora) e só anda depois que o cliente escolheu quem seguir; no fim, para.
fresh_plaza() { # fresh_plaza <braço>
  fresh_world "$1" grande-metropole || return 1
  for _ in 1 2 3 4 5 6 7 8; do admin_post "$1" simulation/step || { echo "não consegui levar a praça às 17h ($1)" >&2; return 1; }; done
  admin_post "$1" simulation/tick-delta '{"deltaMs":50}' && admin_post "$1" simulation/speed '{"ticksPerSecond":20}'
}
release_plaza() { # release_plaza <braço> <saída do cliente>: solta o mundo quando a linha da cena sai
  local _
  for _ in $(seq 1 $((LIMIT * 5))); do
    grep -q '^praca: tick=' "$2" 2>/dev/null && { admin_post "$1" simulation/resume; return; }
    sleep 0.2
  done
}
pause_world() { local arm; for arm in $ARMS; do admin_post "$arm" simulation/pause; done; }

# #828: a casa. Pausado, o motor recusa a posse (e a medida era do mapa). O mundo é novo em toda rodada (mesma semente, 07:00) e fica solto a
# HOUSE_TPS: a 0.01 o motor aceita o corpo e o relógio quase não anda (um tick de 50 ms a cada 100 s reais), então a cena é a mesma.
# A semente repetida é recusada (409): abre um mundo que não é a casa (a API sempre nasce com um), apaga a casa da rodada passada e cria outra.
world_ids() { # world_ids <braço> <período> -> "<id do mundo desse período ou -> <id de um de outro período>"
  curl -fs "$(of API "$1")/worlds" | python3 -c '
import json, sys
worlds = json.loads(sys.stdin.buffer.read().decode("utf-8"))
pick = lambda same: next((str(w["worldId"]) for w in worlds if (w.get("periodId") == sys.argv[1]) == same), "-")
print(pick(True), pick(False))' "$2" | tr -d '\r'
}
fresh_world() { # fresh_world <braço> <período>: o mundo desse período, novo
  local arm="$1" api old other
  api="$(of API "$arm")"; read -r old other < <(world_ids "$arm" "$2")
  if [ "$old" != - ]; then
    curl -fs -X POST "$api/worlds/$other/load" >/dev/null && curl -fs -X DELETE "$api/worlds/$old" >/dev/null ||
      { echo "não consegui apagar o mundo $2 da rodada anterior ($api)" >&2; return 1; }
  fi
  (create_world "$2" "$api")
}
fresh_house() { # fresh_house <braço>
  local arm="$1" api; api="$(of API "$1")"
  fresh_world "$arm" sandbox-casal || return 1
  admin_post "$arm" simulation/speed "{\"ticksPerSecond\":$HOUSE_TPS}" && admin_post "$arm" simulation/tick-delta '{"deltaMs":50}' &&
    admin_post "$arm" simulation/resume || { echo "não consegui soltar o mundo da casa ($api)" >&2; return 1; }
}

CUR="$(native "$(cd "$PROJECT" && pwd)")"
BASE=""
if [ "$COMPARE" = 1 ]; then
  case "$PROJECT" in /* | ?:*) BASE="$(native "$BASE_WT/client/godot")" ;; *) BASE="$(native "$BASE_WT/$PROJECT")" ;; esac # cópia fora do repo: a base é o cliente da ref
fi

NOTE=""; [ -n "$BASE" ] && NOTE="$(measure_note "$BASE" "$CUR")"
[ -n "$NOTE" ] && echo "$NOTE"

# Limite de tempo por rodada: timeout (GNU/Git Bash), gtimeout (macOS com coreutils) ou perl alarm.
limited() {
  if command -v timeout >/dev/null 2>&1; then timeout "$LIMIT" "$@"
  elif command -v gtimeout >/dev/null 2>&1; then gtimeout "$LIMIT" "$@"
  else perl -e 'alarm shift; exec @ARGV' "$LIMIT" "$@"; fi
}
for p in "$CUR" ${BASE:+"$BASE"}; do bash scripts/godot-dev.sh --headless --path "$p" --editor --import --quit >/dev/null 2>&1 || true; done

# Diagnóstico de viagens com banco privado. A cena parada do comparador continua sendo o padrão.
city_profile_steps() {
  local arm="$1" api period
  if [ "$LW_CITY_PROFILE" = hero ]; then period=campina-do-poente; else period=cidade-media; fi
  fresh_world "$arm" "$period" || return 1
  api="$(of API "$arm")"
  admin_post "$arm" simulation/tick-delta '{"deltaMs":50}' || return 1
  admin_post "$arm" simulation/speed '{"ticksPerSecond":20}' || return 1
  admin_post "$arm" simulation/resume || return 1
  curl -fs "$api/visual/subscribe?scope=World&refId=&mode=Spectator&map=rows" | python3 scripts/city-travel-steps.py
}

city_profile_trace() {
  local arm="$1" trace="$2" pid ws
  cp "$WORK/out" "$trace"
  pid="$(of API_PID "$arm")"
  if command -v cygpath >/dev/null; then
    pid="$(ps -p "$pid" | awk 'NR == 2 {print $4}')"
    if [ -n "$pid" ]; then
      ws="$(powershell.exe -NoProfile -Command "(Get-Process -Id $pid).WorkingSet64" 2>/dev/null | tr -d '\r')"
      printf 'api-memory: working_set_bytes=%s\n' "${ws:--}" >>"$trace"
    fi
  else
    ws="$(ps -o rss= -p "$pid" 2>/dev/null)"
    printf 'api-memory: rss_kib=%s\n' "${ws:--}" >>"$trace"
  fi
}


# run_one <projeto> <cenário> <braço> <rodada> -> "fps p1 p5 pior_ms draws" ("-" no que falta). Cliente sem o passo `perf` (#527; ex.: uma
# main antiga) mede com o `fps` de antes: só média e pior quadro.
run_one() {
  local steps out code arm="$3" scene="" problem mount freer="" travel=0
  steps="$(steps_of "$2")"
  grep -q '"perf":' "$1/Scenes/dev_steps.gd" 2>/dev/null || steps="$(printf '%s' "$steps" | sed 's/perf:\([0-9.]*\)[^;]*/fps:\1/g')"
  [ "$ARMS" = cur ] && arm=cur
  if [ "$2" = city ] && [ -n "${LW_CITY_PROFILE:-}" ]; then
    travel=1
    steps="$(city_profile_steps "$arm")" || { echo "não consegui preparar os percursos" >&2; echo "- - - - -"; return; }
  fi
  [ "$2" = house ] && { fresh_house "$arm" || { echo "- - - - -"; return; }; }
  : >"$WORK/out"
  if [ "$2" = praca ]; then
    fresh_plaza "$arm" || { echo "- - - - -"; return; }
    release_plaza "$arm" "$WORK/out" >/dev/null & freer=$!
  fi
  LW_API_URL="$(of API "$3")" limited bash scripts/godot-dev.sh --path "$1" -- --steps "$steps" >"$WORK/out" 2>&1; code=$?
  out="$(cat "$WORK/out")"
  if [ "$travel" = 1 ]; then
    city_profile_trace "$arm" "$LW_CITY_TRACE_DIR/city-$3-$4.log"
    admin_post "$arm" simulation/pause
  fi
  [ -n "$freer" ] && { kill "$freer" 2>/dev/null; wait "$freer" 2>/dev/null; admin_post "$arm" simulation/pause; }
  # a cena da casa e a da praça é a da 1ª rodada de cada motor; com a casa andando (HOUSE_TPS de quem joga) ela muda sozinha e só é impressa
  if [ "$2" = house ] || [ "$2" = praca ]; then
    { [ "$2" = praca ] || [ "$HOUSE_TPS" = 0.01 ]; } && scene="$(cat "$WORK/scene-$2-$arm" 2>/dev/null)"
    [ -n "$scene" ] || scene_of "$out" >"$WORK/scene-$2-$arm"
    scene_of "$out" >&2
  fi
  if [ "$2" = stress ]; then # a montagem da multidão, fora da média: a medida de cada rodada e a mediana no fim
    mount="$(printf '%s\n' "$out" | sed -n 's/^stress: .* montagem_ms=\([0-9.]*\).*/\1/p' | tail -n 1)"
    echo "${mount:--}" >>"$WORK/mount-$3"; echo "stress: montagem_ms=${mount:--}" >&2
  fi
  problem="$(round_problem "$2" "$out" "$scene")"
  out="$(parse_measure "$2" "$(printf '%s\n' "$out" | grep -E '^(stress|fps|perf\[[^]]*\]): ' | tail -n 1)")"
  if [ -n "$problem" ]; then out="- - - - -"; elif [ "$2" = house ] && [ "$out" = "- - - - -" ]; then problem="o corpo não estava dentro da casa"; fi
  [ "$out" = "- - - - -" ] && echo "rodada FALHOU (código $code, limite ${LIMIT}s)${problem:+: $problem}" >&2
  echo "$out"
}

# bash 3.2 (macOS) não tem array associativo: uma variável por cenário, braço e número (B_city, CP_city, BD_house...).
add() { eval "$1=\"\${$1:-}\$2 \""; }
val() { eval "printf '%s' \"\${$1:-}\""; }
record() { # record <B|C> <cenário> <fps p1 p5 pior draws>
  add "$1_$2" "$3"; add "$1P_$2" "$4"; add "$1F_$2" "$5"; add "$1W_$2" "$6"; add "$1D_$2" "$7"
}
# A ref tem o cenário? A praça precisa da cena fixa (passo `anda`, #1320) e a casa do `casa` (#828); sem ele a base mediria outra cena: mede só o atual e o piso.
base_has() {
  case "$1" in praca | house) ;; *) return 0 ;; esac
  local step=anda; [ "$1" = house ] && step=casa
  grep -q "\"$step\":" "$BASE/Scenes/dev_steps.gd" 2>/dev/null
}
# run_pairs <cenário> <de> <até>: as rodadas (ou pares alternados) de <de> a <até>; cada par inverte quem vai primeiro.
run_pairs() {
  local sc="$1" r first arm proj f p p5 w d
  for r in $(seq "$2" "$3"); do
    if [ "$COMPARE" = 1 ] && base_has "$sc"; then
      if [ $((r % 2)) -eq 1 ]; then first=base; else first=cur; fi
      for arm in "$first" $([ "$first" = base ] && echo cur || echo base); do
        proj="$CUR"; [ "$arm" = base ] && proj="$BASE"
        read -r f p p5 w d < <(run_one "$proj" "$sc" "$arm" "$r")
        if [ "$arm" = base ]; then record B "$sc" "$f" "$p" "$p5" "$w" "$d"; else record C "$sc" "$f" "$p" "$p5" "$w" "$d"; fi
        echo "$sc par $r/$3 $arm: fps=$f p1=$p p5=$p5 pior_quadro_ms=$w draws=$d"
      done
    else
      read -r f p p5 w d < <(run_one "$CUR" "$sc" cur "$r")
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
  case "$sc" in stress | village) open_world cidade-media ;; city) [ -n "${LW_CITY_PROFILE:-}" ] || open_world grande-metropole ;; praca | house) WORLD="" ;; esac # a praça e a casa criam o mundo delas a cada rodada
  run_pairs "$sc" 1 "$ROUNDS"
  # Máquina dividida: um processo alheio derruba 3 de 5 pares de um lado só. Queda vista é confirmada com outros N pares e o
  # veredito sai dos 2N; a queda real fica, o ruído se dilui.
  if [ "$COMPARE" = 1 ] && regressed "$sc"; then
    echo "$sc: queda nos $ROUNDS pares; confirmando com mais $ROUNDS"
    run_pairs "$sc" $((ROUNDS + 1)) $((ROUNDS * 2))
  fi
  if [ "$sc" = praca ] || [ "$sc" = house ]; then pause_world; fi # o mundo andando não vaza para outro cenário
done

for sc in praca house; do
  a="$WORK/scene-$sc-base"; b="$WORK/scene-$sc-cur"; name=casa; [ "$sc" = praca ] && name=praça
  if [ -s "$a" ] && [ -s "$b" ] && ! cmp -s "$a" "$b"; then echo "ATENÇÃO: o motor mudou a cena da $name: base [$(cat "$a")], atual [$(cat "$b")]"; fi
done

mount_of() { median_of "$(tr '\n' ' ' <"$WORK/mount-$1" 2>/dev/null)"; }
mount_note() { # mount_note <cenário>: ", montagem …" só no stress
  [ "$1" = stress ] || return 0
  if [ "$COMPARE" = 1 ]; then echo "; montagem $(mount_of base) -> $(mount_of cur) ms"; else echo "; montagem $(mount_of cur) ms"; fi
}
worst_of() { printf '%s\n' $1 | grep -v '^-$' | sort -g | tail -n 1; }
int_of() { [ "$1" = - ] && echo - || printf '%.0f' "$1"; }
comma() { printf '%s' "${1//./,}"; }
status=0
floor_of() { floor_verdict "$(median_of "$(val "C_$1")")" "$(median_of "$(val "CP_$1")")" "$(floor_spec "$1")"; }
if [ "$COMPARE" = 0 ]; then
  for sc in "${scenarios[@]}"; do
    fl="$(floor_of "$sc")"; case "$fl" in abaixo*) status=1 ;; esac
    echo "$(label_of "$sc"): mediana $(median_of "$(val "C_$sc")") FPS, p1 $(median_of "$(val "CP_$sc")"), p5 $(median_of "$(val "CF_$sc")"), pior quadro $(worst_of "$(val "CW_$sc")") ms, draws $(int_of "$(median_of "$(val "CD_$sc")")") (${ROUNDS} rodadas$(mount_note "$sc"); piso: $fl)"
  done
  case "$status" in 0) echo "PISO: ok (pendências não bloqueiam; regressão: use --compare)" ;; *) echo "PISO: FURADO" ;; esac
  exit "$status"
fi
line="$(date +%F) ($(lw_os), pareado, $ROUNDS pares alternados (+$ROUNDS de confirmação no cenário com queda), tolerância ${TOL}% na média e ${P1TOL}% no p1) contra \`$REFSHA\` ($REF; $API_NOTE):"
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
  echo "== $(label_of "$sc"): média $mb -> $mc FPS (Δ ${d}%, $below/$n pares abaixo: $verdict); $p1; p5 $(median_of "$(val "CF_$sc")"); pior quadro ${wb:--} -> ${wc:--} ms; draws $db -> $dc$(mount_note "$sc"); piso: $fl"
  line="$line $(label_of "$sc") média $(comma "$mb") → $(comma "$mc") FPS ($(comma "$d")%; $verdict), $(comma "$p1"), draws $db → $dc, pior quadro $(comma "${wb:--}") → $(comma "${wc:--}") ms$(mount_note "$sc"), piso $fl;"
done
echo
echo "Linha para client/godot/docs/desempenho-por-pr.md:"
echo "${line%;}.${NOTE:+ $NOTE.}"
case "$status" in 0) echo "VEREDITO: sem regressão (piso pendente não bloqueia)" ;; 1) echo "VEREDITO: REGRESSÃO OU PISO FURADO" ;; *) echo "VEREDITO: inconclusivo (menos de 3 pares válidos)" ;; esac
exit "$status"
