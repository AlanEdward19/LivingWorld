#!/usr/bin/env bash
# #591 (AD-400): grava, do jogo real (janela e GPU, não headless), o vídeo de gameplay e as fotos para avaliação. Sobe a própria API
# (build Release deste ramo, porta própria, banco e dados num temporário) e roda o Godot por scripts/godot-dev.sh (`user://` isolado,
# #587) com `--write-movie` (AVI MJPEG nativo, sem dependência nova) em 1600x900 a 30 qps fixos e o roteiro `--steps` de cada rodada.
# Os passos `rec:`/`cut` (Scenes/dev/reel_steps.gd) marcam no vídeo onde cada cena começa e acaba: menu, criação do mundo e de quem
# joga, carregamentos e o preparo da câmera ficam fora; scripts/reel_avi.py corta um AVI por cena e junta todas num só.
# O mundo anda no tempo do vídeo (`pace`): o quadro gravado leva um tempo real fixo e o motor anda o mesmo k do tempo real.
# Uso: bash scripts/gameplay-reel.sh [--out DIR] [--only cena,cena] [--list]
#   --out   pasta da saída (padrão artifacts/gameplay-reel): NN-cena.avi, reel.avi (tudo junto), fotos/*.png, index.md (uma linha
#           por arquivo) e relatorio.md (defeitos que a gravação viu: relógio que pula, gente que teleporta, câmera que salta)
#   --only  só as cenas pedidas; a rodada para depois da última delas (#617)   --list  as cenas e as rodadas, sem gravar
# #613/#617: duas gravações juntas não dividem nada: o sistema dá a porta à API (LW_REEL_PORT=N pede uma fixa; ocupada, vai para uma livre) e o
# endereço é o que o log DESTE processo diz; pasta de saída em uso por outra gravação é recusada. API de outro ou token recusado = saída 3.
# Mesma semente e mesmo roteiro: o mesmo mundo e as mesmas cenas. Saída: 0 ok · 1 cena sem vídeo ou `reel-erro` · 2 sem Godot, uso ou pasta
# em uso · 3 API fora ou token de admin recusado.
set -uo pipefail

# As cenas na ordem do vídeo, "cena:rodada". A rodada é um processo do Godot (um mundo): `vila` cria a Vila pelo menu e joga nela;
# `cidade` abre a Cidade (400) às 17 h, como a praça do client-stress.sh (#564).
REEL_SCENES="menu:vila criacao:vila chegada:vila casa:vila conversa:vila andar:vila pular:vila trabalho:vila vila-dia:vila vila-noite:vila paineis:vila praca:cidade"
REEL_SEED=4242 # a semente da Vila do menu (a Cidade usa a do período)
REEL_PLAZA_HOUR="${LW_REEL_PLAZA_HOUR:-12}" # #641: a hora do largo na gravação: de dia (no inverno o sol se põe às 15:48; às 18 h a cena era noite num quintal)

# O roteiro de cada rodada (`;` separa os passos; `snap:arquivo|descrição` vira uma linha do index.md).
reel_steps_of() {
  case "$1" in
    vila) printf '%s' "menu;rec:menu,1.5;snap:menu-titulo|Tela de título;wait:3;new;wait:2;period:cidade-media;wait:2;snap:menu-periodo|Novo mundo: a escolha do lugar e da época;step:1;worldseed:$REEL_SEED,Vale do Reel;wait:2;snap:menu-semente|Novo mundo: nome e semente;step:2;wait:2;snap:menu-gente|Novo mundo: a gente que vai morar lá;step:3;wait:3;snap:menu-planta|Novo mundo: a planta antes de criar;step:4;wait:2.5;snap:menu-resumo|Novo mundo: o resumo;cut;createplay;wait:2;pace:1;creator;rec:criacao,1.5;creatorset:name=Helena,sex=1,age=27,role=relative,family=0,outfit=2,look.hairCurl=100;wait:2;snap:criacao-origem|Criador: de onde você vem (agregada a uma família);creatorstep:2;wait:2.5;snap:criacao-identidade|Criador: identidade;creatorstep:3;creatorlook:$REEL_SEED;wait:3;snap:criacao-aparencia|Criador: aparência com a prévia do motor;creatorstep:4;wait:2;creatorstep:5;wait:1.5;creatorstep:6;wait:2.5;snap:criacao-revisar|Criador: revisar antes de entrar;cut;creatorcreate;rec:chegada,1;snap:chegada-guia|Chegada: o guia dos primeiros passos;wait:3;guide:close;wait:1;orbit:70,5;snap:chegada-rua|Chegada: a rua em volta da casa;cut;use:Entrar;inside:2;rec:casa,1.5;inside;snap:casa-dentro|Dentro de casa: o telhado some e a família está lá;orbit:90,6;cam:first;wait:1;snap:casa-primeira-porta|Logo depois de entrar: 1ª pessoa (C) sem girar o olhar;orbit:-120,5;snap:casa-primeira|Dentro de casa em 1ª pessoa;orbit:30,2;cam:third;wait:1;cut;pace:off;talkhome;rec:conversa,1;inside;snap:conversa-abre|Conversa com quem mora junto;wait:2;pick:1;wait:4;inside;snap:conversa-fala|Conversa: a resposta;wait:2;cut;key:Escape;wait:1;pace:1;use:Sair;wait:3;rec:andar,1;gobuilding:far,6;snap:andar-terceira|Clique num prédio: o corpo segue a rota pela rua (3ª pessoa);orbit:60,3;cam:first;wait:4;snap:andar-primeira|A mesma caminhada em 1ª pessoa;cam:third;orbit:-60,3;snap:andar-volta|A rua de outro ângulo;cut;pace:off;closemenu;rec:pular,0.5;key:F7;wait:3;snap:pular|Pular: o tempo corre com o corpo parado;wait:2;key:F2;wait:1.5;snap:pular-volta|De volta ao 1×;cut;unplayer;wait:2;pace:1;workfollow:0,cidade-media;cam:third;rec:trabalho,1.5;snap:trabalho|Um morador trabalhando agora (quem o motor diz);orbit:90,8;snap:trabalho-orbita|O trabalho de outro ângulo;cut;closeall;cam:iso;pace:60;tohour:3;rec:vila-dia,0.5;dolly:0.8,4;snap:vila-dia|A Vila de dia a 60×, vista de cima: a virada da hora põe a gente a andar;orbit:120,12;snap:vila-dia-orbita|A Vila de dia a 60×, de outro ângulo;cut;pace:60;tohour:20h3;rec:vila-noite,1;snap:vila-noite|A Vila às 20 h a 60×: lampiões e janelas;orbit:120,10;snap:vila-noite-orbita|A Vila à noite de outro ângulo;cut;economy;rec:paineis,1;wait:3;snap:paineis-tesouro|Observador: o Tesouro da cidade;closeall;audit;wait:3;snap:paineis-auditoria|Observador: a auditoria do admin;closeall;wait:1;cut;quit" ;;
    cidade) printf '%s' "wait:3;city;wait:3;pace:60;tohour:${REEL_PLAZA_HOUR}h3;praca:20,30,largo;wait:2;rec:praca,1;snap:praca|Largo da Cidade perto das $REEL_PLAZA_HOUR h a 60×, câmera de gente;orbit:120,10;snap:praca-orbita|Praça da Cidade: a multidão de outro ângulo;cut;skin:praca-orbita;praca:20,30,largo;wait:1;skin:praca-gente-1;orbit:120,1;skin:praca-gente-2;orbit:120,1;skin:praca-gente-3;quit" ;;
  esac
}

reel_runs() { local e r out=""; for e in $REEL_SCENES; do r="${e#*:}"; case " $out " in *" $r "*) ;; *) out="$out $r" ;; esac; done; echo $out; }
reel_scenes_of() { local e out=""; for e in $REEL_SCENES; do [ "${e#*:}" = "$1" ] && out="$out ${e%%:*}"; done; echo $out; }

# #617: `reel_steps_until <rodada> <cena,cena>`: o roteiro até o `cut` da última cena pedida, e `quit`. As cenas de antes ficam (levam o mundo até
# ela). Sem cenas, ou se a última pedida fecha a rodada, o roteiro inteiro.
reel_steps_until() {
  local all s last="" end="" step open="" out="" parts
  all="$(reel_steps_of "$1")"
  for s in $(reel_scenes_of "$1"); do end="$s"; case ",$2," in *",$s,"*) last="$s" ;; esac; done
  if [ -z "$2" ] || [ "$last" = "$end" ]; then printf '%s' "$all"; return; fi
  IFS=';' read -r -a parts <<<"$all"
  for step in "${parts[@]}"; do
    out="$out$step;"
    case "$step" in
      rec:*) open="${step#rec:}"; open="${open%%,*}" ;;
      cut) if [ "$open" = "$last" ]; then printf '%squit' "$out"; return; fi ;;
    esac
  done
}

# As marcas do log de uma rodada -> "rodada cena início fim" (quadros do vídeo, fim exclusivo), com 1 quadro de folga em cada ponta.
reel_marks() { awk -v run="$1" '/^reel-mark: start /{s[$3]=$4} /^reel-mark: end /{if ($3 in s) print run, $3, s[$3] + 1, $4 - 1}' "$2"; }

[ "${BASH_SOURCE[0]}" != "$0" ] && return 0 # `source` só carrega o roteiro (test-gameplay-reel.sh)

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
. scripts/find-godot.sh
OUT="artifacts/gameplay-reel"; ONLY=""
while [ $# -gt 0 ]; do
  case "$1" in
    --out) OUT="${2:?--out exige a pasta}"; shift ;;
    --only) ONLY="${2:?--only exige cenas}"; shift ;;
    --list) for r in $(reel_runs); do echo "$r: $(reel_scenes_of "$r")"; done; exit 0 ;;
    -h | --help) sed -n 2,15p "$0"; exit 0 ;;
    *) echo "argumento desconhecido: $1" >&2; exit 2 ;;
  esac
  shift
done
wanted() { [ -z "$ONLY" ] || case ",$ONLY," in *",$1,"*) return 0 ;; *) return 1 ;; esac; }
for s in ${ONLY//,/ }; do case " $REEL_SCENES " in *" $s:"*) ;; *) echo "cena desconhecida: $s (bash scripts/gameplay-reel.sh --list)" >&2; exit 2 ;; esac; done
GODOT="$(find_godot)" || { echo "$(lw_godot_missing_message)" >&2; exit 2; }
PY="$(command -v python3 || command -v python)" || { echo "falta python3" >&2; exit 2; }
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }

mkdir -p "$OUT/fotos"
OUT="$(cd "$OUT" && pwd)"
# #617: a pasta é de uma gravação só (a segunda apagaria as fotos e os vídeos da primeira); trava de gravação morta não vale.
take_lock() { # take_lock <pasta>: trava com o PID de quem a tem; falso se é de uma gravação viva
  # #696: quem decide é a criação exclusiva do `pid` (noclobber do bash, O_EXCL), não o `mkdir`: o do Ubuntu 26.04 (uutils) sai 0 também
  # para quem perdeu a corrida, e as duas gravações compilavam juntas.
  local holder
  mkdir -p "$1" 2>/dev/null
  ( set -C; echo $$ >"$1/pid" ) 2>/dev/null && return 0
  holder="$(cat "$1/pid" 2>/dev/null)"
  if [ -z "$holder" ] || kill -0 "$holder" 2>/dev/null; then return 1; fi
  # A do morto troca de dono uma vez só: quem cria `morta-<pid>` com exclusividade confere que o `pid` ainda é o do morto e assume.
  ( set -C; : >"$1/morta-$holder" ) 2>/dev/null || return 1
  if [ "$(cat "$1/pid" 2>/dev/null)" = "$holder" ]; then echo $$ >"$1/pid"; else holder=""; fi
  rm -f "$1"/morta-*
  [ -n "$holder" ]
}
drop_lock() { rm -f "$1/pid"; rmdir "$1" 2>/dev/null || true; } # só o que é seu: quem espera pode ter pego a pasta no meio (um `rm -rf` levaria o `pid` dele)
LOCK="$OUT/.gravando"; BUILDING=""
take_lock "$LOCK" || { echo "outra gravação (PID $(cat "$LOCK/pid" 2>/dev/null)) está usando $OUT: escolha outra pasta com --out, ou apague $LOCK se ela já acabou" >&2; exit 2; }
rm -f "$OUT"/*.avi "$OUT"/fotos/*.png "$OUT/index.md" "$OUT/relatorio.md"
WORK="$(mktemp -d)"; API_PID=""
stop_api() {
  [ -n "$API_PID" ] || return 0
  kill "$API_PID" >/dev/null 2>&1
  for _ in $(seq 1 20); do kill -0 "$API_PID" >/dev/null 2>&1 || break; sleep 0.5; done
  API_PID=""
}
cleanup() { stop_api; rm -rf "$WORK"; drop_lock "$LOCK"; [ -z "$BUILDING" ] || drop_lock "$BUILDING"; }
trap cleanup EXIT

# API própria: banco e dados (mundos, api.state) no temporário; a do jogador nunca é tocada.
API_DIR="${LW_REEL_API_DIR:-}"
if [ -z "$API_DIR" ]; then
  API_DIR="$WORK/api"
  echo "compilando a API (Release)…"
  # #613: duas gravações da mesma pasta do projeto não compilam ao mesmo tempo (o `obj/` é um só: CS2012); a segunda espera, até 5 min.
  mkdir -p artifacts
  for _ in $(seq 1 300); do take_lock "$ROOT/artifacts/.reel-build" && { BUILDING="$ROOT/artifacts/.reel-build"; break; }; sleep 1; done
  dotnet build src/LivingWorld.Api -c Release -o "$API_DIR" -v q -nologo >"$WORK/build.log" 2>&1 || { cat "$WORK/build.log" >&2; echo "build da API falhou" >&2; exit 3; }
  [ -z "$BUILDING" ] || drop_lock "$BUILDING"; BUILDING=""
fi
ADMIN="reel-$$-$RANDOM"
# Sobe a API em `$2` e espera ela dizer, no log dela, onde escuta (até 90 s). #613: sondar uma porta e só depois subir a API deixava duas
# gravações na mesma: a segunda API morria e o `curl` de prontidão ouvia a da outra. Falso = o processo morreu ou não escutou.
launch_api() {
  local d="$WORK/data-$1" log="$WORK/api-$1.log"
  mkdir -p "$d"; : >"$log" # a espera lê o log antes de a API escrever nele
  ADMIN_TOKEN="$ADMIN" LW_DATA_DIR="$(native "$d")" ConnectionStrings__World="Data Source=$(native "$d/reel.db")" TICK_LOOP_ENABLED=true \
    dotnet "$API_DIR/LivingWorld.Api.dll" --urls "$2" --Logging:LogLevel:Microsoft.Hosting.Lifetime=Information >"$log" 2>&1 &
  API_PID=$!
  API=""
  for _ in $(seq 1 180); do
    API="$(tr -d '\r' <"$log" | sed -n 's/^.*Now listening on: \(http:[^ ]*\).*$/\1/p' | head -n 1)"
    [ -n "$API" ] && return 0
    kill -0 "$API_PID" 2>/dev/null || return 1
    sleep 0.5
  done
  return 1
}
# Cada rodada tem a sua API zerada (banco e dados novos): um mundo não herda o relógio nem o estado do outro.
start_api() {
  local up=1 code
  if [ -n "${LW_REEL_PORT:-}" ]; then
    launch_api "$1" "http://localhost:$LW_REEL_PORT" && up=0 || { stop_api; echo "a API não abriu a porta $LW_REEL_PORT (LW_REEL_PORT): vou usar uma livre" >&2; }
  fi
  [ "$up" = 0 ] || launch_api "$1" "http://127.0.0.1:0" || { tail -n 20 "$WORK/api-$1.log" >&2; echo "a API própria não subiu" >&2; exit 3; }
  for _ in $(seq 1 30); do curl -fs "$API/simulation/status" >/dev/null 2>&1 && break; sleep 1; done
  curl -fs "$API/simulation/status" >/dev/null 2>&1 || { tail -n 20 "$WORK/api-$1.log" >&2; echo "API própria fora do ar em $API" >&2; exit 3; }
  # #617: o token recusado deixaria o mundo pausado e as cenas vazias até o fim; a leitura da auditoria não escreve nada nela.
  code="$(curl -s -o /dev/null -w '%{http_code}' -H "X-Admin-Token: $ADMIN" "$API/admin/audit")"
  [ "$code" = 200 ] || { echo "a API em $API recusou o token de admin da gravação (HTTP $code): nada foi gravado" >&2; exit 3; }
  export LW_API_URL="$API"
  echo "API própria da rodada $1 em $API"
}
admin_post() { curl -fs -X POST -H "X-Admin-Token: $ADMIN" -H "X-Admin-Actor: gameplay-reel" -H 'Content-Type: application/json' ${2:+--data "$2"} "$API/$1" >/dev/null; }

# A Cidade (400) do menu às 17 h: o mundo do período nasce pausado às 9 h e o admin anda 8 horas inteiras (passo determinístico).
open_city() {
  curl -fs "$API/periods/grande-metropole" | "$PY" -c '
import json, sys
body = json.loads(sys.stdin.buffer.read().decode("utf-8"))
scenario = body["periodDefinition"]
if isinstance(scenario, str): scenario = json.loads(scenario)
print(json.dumps({"scenarioJson": json.dumps(scenario), "name": "Cidade do reel", "periodId": "grande-metropole"}))' |
    curl -fs -X POST -H 'Content-Type: application/json' --data-binary @- "$API/worlds/create" >/dev/null || return 1
  admin_post simulation/pause
  for _ in $(seq 1 8); do admin_post simulation/step || return 1; done
}

LIMIT="${LW_REEL_LIMIT_S:-2400}"
limited() { if command -v timeout >/dev/null 2>&1; then timeout "$LIMIT" "$@"; else perl -e 'alarm shift; exec @ARGV' "$LIMIT" "$@"; fi; }
export LW_ADMIN_TOKEN="$ADMIN" LW_REEL_DIR="$(native "$OUT/fotos")" LW_USER_DIR="$(native "$WORK/user")" GODOT_BIN="$GODOT"
bash scripts/godot-dev.sh --headless --path client/godot --editor --import --quit >/dev/null 2>&1 || true
: >"$WORK/marks.txt"; : >"$WORK/snaps.txt"; : >"$WORK/checks.txt"
status=0
for run in $(reel_runs); do
  need=0; for s in $(reel_scenes_of "$run"); do wanted "$s" && need=1; done
  [ "$need" = 1 ] || continue
  stop_api; start_api "$run"
  if [ "$run" = cidade ]; then open_city || { echo "não consegui abrir a Cidade na API própria" >&2; exit 3; }; fi
  steps="$(reel_steps_until "$run" "$ONLY")"
  echo "rodada $run: $(printf '%s' "$steps" | tr ';' '\n' | sed -n 's/^rec:\([^,]*\).*$/\1/p' | tr '\n' ' ')"
  t=$SECONDS
  limited bash scripts/godot-dev.sh --path client/godot --resolution 1600x900 --fixed-fps 30 --write-movie "$(native "$WORK/$run.avi")" \
    -- --steps "$steps" >"$WORK/$run.log" 2>&1
  echo "  código $? em $((SECONDS - t)) s; $(grep -c '^reel-mark: start' "$WORK/$run.log") cenas marcadas"
  grep -E 'SCRIPT ERROR' -A2 "$WORK/$run.log" | head -n 12 >&2
  grep -E '^(reel-erro|(power|form|fx): ERRO): ' "$WORK/$run.log" >&2 && status=1 # #670: outro período; #692: poder ou forma que não aconteceu
  reel_marks "$run" "$WORK/$run.log" >>"$WORK/marks.txt"
  grep '^reel-snap: ' "$WORK/$run.log" | sed 's/^reel-snap: //' >>"$WORK/snaps.txt"
  grep -E '^reel-(check|parado|ritmo|motor|wall|wall-trecho|dentro|poste|enfeite|pele): ' "$WORK/$run.log" >>"$WORK/checks.txt"
  cp "$WORK/$run.log" "$OUT/$run.log"
done

# Um AVI por cena (na ordem do vídeo) e o arquivo único com todas.
n=0; made=()
for e in $REEL_SCENES; do
  s="${e%%:*}"; run="${e#*:}"
  wanted "$s" || continue
  n=$((n + 1)); file="$(printf '%02d-%s.avi' "$n" "$s")"
  line="$(awk -v r="$run" -v s="$s" '$1 == r && $2 == s' "$WORK/marks.txt" | tail -n 1)"
  if [ -z "$line" ] || [ ! -f "$WORK/$run.avi" ]; then echo "cena $s: sem marca no vídeo da rodada $run" >&2; status=1; continue; fi
  echo "$file $(echo "$line" | cut -d' ' -f3,4)" >"$WORK/one.txt"
  "$PY" scripts/reel_avi.py split "$(native "$WORK/$run.avi")" "$(native "$WORK/one.txt")" "$(native "$OUT")" && [ -f "$OUT/$file" ] && made+=("$file") || status=1
done
[ "${#made[@]}" -gt 1 ] && (cd "$OUT" && "$PY" "$ROOT/scripts/reel_avi.py" join reel.avi "${made[@]}") || true

# index.md: uma linha por arquivo; relatorio.md: o que a gravação viu de defeito, por cena, sem filtro.
{
  echo "# Gameplay reel ($(date +%F), semente $REEL_SEED, $(git rev-parse --short HEAD))"
  echo
  [ -f "$OUT/reel.avi" ] && echo "- \`reel.avi\` — todas as cenas juntas, na ordem abaixo ($("$PY" scripts/reel_avi.py info "$(native "$OUT/reel.avi")" | cut -d' ' -f3) s)"
  for f in "${made[@]}"; do
    s="${f#*-}"; s="${s%.avi}"
    echo "- \`$f\` — cena $s ($("$PY" scripts/reel_avi.py info "$(native "$OUT/$f")" | cut -d' ' -f3) s)"
    awk -F' [|] ' -v s="$s" '$1 == s { print "  - `fotos/" $2 "` — " $3 }' "$WORK/snaps.txt"
  done
  echo "- \`relatorio.md\` — defeitos medidos em cada cena (relógio, teleporte, câmera) e o ritmo da gravação"
  for r in $(reel_runs); do [ -f "$OUT/$r.log" ] && echo "- \`$r.log\` — o log do jogo na rodada $r (passos, marcas, erros)"; done
} >"$OUT/index.md"
{
  echo "# Relatório da gravação"
  echo
  echo "Por cena: \`saltos_relogio\` (o relógio do mundo pulou mais de 0,5 s num quadro), \`teleportes\` (alguém andou mais de 1 m num"
  echo "quadro), \`saltos_camera\` (> 3 m num quadro), \`camera_na_parede\` (#598: quadros com o plano perto da câmera dentro de parede,"
  echo "verga ou prédio; \`reel-wall\` diz o primeiro), \`vel_mps\` (#597: p50/p95/máx da velocidade desenhada de quem anda, em m/s de"
  echo "mundo; andar é ~1–2 m/s, correr ~3), \`vel_max_pessoa\` (#627: as 3 pessoas mais rápidas, \`casa:id\` = quem está na casa em foco)"
  echo "e o ritmo (\`k\`: tempo de vídeo por tempo real; o motor andou o mesmo k)."
  echo "#637/#640: \`agua_trechos\` (trechos de água separados que o motor diz: riacho, lago, cada fonte), \`celulas_fonte\`,"
  echo "\`pisando_fonte\` (pessoas com o centro dentro da água desenhada de uma fonte em algum quadro) e \`feixe_max_m\` (a linha de conversa mais longa)."
  echo "#653: \`relogio_volta\`/\`volta_max_s\` (quadros em que o relógio do mundo voltou ao motor e a maior volta, em s de mundo: só ao baixar o ritmo com o aviso atrasado; quem está na tela não recua, \`teleportes\` 0)."
  echo "Em \`pular\` o motor corre minutos de mundo por tick (é o pulo do tempo): quem saltaria some e volta no lugar (#782), e \`teleportes\` tem de dar 0."
  echo "#638: \`colados_2s\` (pares de corpos a menos de 0,3 m por mais de 2 s de vídeo) e \`maior_aglomerado\` (o maior grupo encadeado a"
  echo "menos de 0,3 m num quadro; 1 = ninguém colado). #632: \`reel-motor: trabalho\` traz a hora, quem trabalha, os lavradores trabalhando e"
  echo "o turno da Lavoura pelo dado do período e o nascer do sol do motor (o começo de quem é do meio e a folga do cronotipo)."
  echo "#641: \`camera_na_parede\` conta também o volume do telhado; \`camera_translucido\` (quadros com peça translúcida de prédio entre a"
  echo "câmera de gente e o corpo seguido) e \`janela_solta\` (quadros com janela, porta, placa ou toldo numa parede que se vê através);"
  echo "\`camera_no_comodo\` (a câmera no prédio do mundo em que o corpo seguido também está: não é entrada; em \`camera_na_parede\` contam"
  echo "as paredes dele) e \`recorte_pisca\` (peças de prédio que somem e voltam em menos de meio segundo)."
  echo "\`reel-dentro\` (#630): 2 s depois do Entrar e em cada foto de dentro, \`modo\` (interior = a casa em foco), o telhado fora do desenho"
  echo "e \`moradores_no_quadro\` (vistos/na casa, fora o corpo)."
  echo "\`reel-poste\` (#636): em cada foto, \`poste_mais_perto_m\` (do corpo seguido ao poste de lampião mais perto) e \`corpos_no_poste\`"
  echo "(corpos desenhados com o centro a menos de 0,3 m do eixo de um poste)."
  echo "\`reel-enfeite\` (#669): em cada foto, \`enfeite_mais_perto_m\` (do corpo seguido à borda do enfeite de chão mais perto),"
  echo "\`corpos_no_enfeite\` (a menos de 0,3 m de um) e, na cidade toda, a menor distância de um enfeite ao eixo da porta e à calçada."
  echo "\`reel-parado\` (#617): quadros em que o relógio do mundo quase não andou (menos de 0,5 s de mundo por s de vídeo) ou voltou. A conversa"
  echo "segura o mundo: ali m/s de mundo não existe (dava milhares), então quem se mexe entra aqui, em m/s de vídeo (\`vel_video_mps\`), e não em \`vel_mps\`."
  echo "\`reel-pele\` (#642): a pele dos rostos à vista na foto (pixels medidos, quantos abaixo de 10% de luminância, o mais escuro)."
  echo
  sed 's/^/- /' "$WORK/checks.txt"
} >"$OUT/relatorio.md"
echo "saída em $OUT ($(ls "$OUT"/fotos/*.png 2>/dev/null | wc -l | tr -d ' ') fotos, ${#made[@]} cenas)"
exit "$status"
