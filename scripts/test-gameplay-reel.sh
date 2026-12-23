#!/usr/bin/env bash
# #591 (AD-400): valida o roteiro do scripts/gameplay-reel.sh sem Godot nem GPU (entra no verify.sh): todo passo existe no
# dev_steps.gd, no menu_steps.gd ou no reel_steps.gd (o do menu antes de entrar no jogo, o do jogo depois); cada cena do vídeo tem
# um `rec:` e um `cut` na rodada dela, na ordem do vídeo; as fotos têm nome único e descrição (20 ou mais); as marcas do log viram os
# cortes; o corte e a junção do AVI (scripts/reel_avi.py selftest, num AVI sintético); e, com API e Godot falsos, duas gravações
# juntas, token e mundo recusados, `--only` e LW_REEL_PORT (#613, #617). Uso: bash scripts/test-gameplay-reel.sh
set -uo pipefail
cd "$(dirname "$0")/.."
. scripts/gameplay-reel.sh
fails=0
# Na falha, a saída das gravações do caso (os nomes em CASE) sai junto, uma vez: sem ela o log da CI não dizia o motivo (#696).
CASE=""
ok() {
  local n
  if [ "$2" = "$3" ]; then echo "ok   - $1"; return; fi
  echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1))
  for n in $CASE; do echo "  saída da gravação $n:"; tail -n 40 "$T/$n.out" 2>/dev/null | sed "s/^/  $n| /"; done
  CASE=""
}

# Os passos que cada despachante conhece: os ramos do `match` (3 tabs) e as listas do reel_steps.gd.
arms() { grep -oE $'^\t\t\t"[a-z_]+"(, "[a-z_]+")*:' "$1" | grep -oE '"[a-z_]+"' | tr -d '"'; }
reel_list() { sed -n "s/^const $1 := \[\(.*\)\]/\1/p" client/godot/Scenes/dev/reel_steps.gd | tr -d '" ' | tr ',' '\n'; }
GAME=" $(arms client/godot/Scenes/dev_steps.gd | tr '\n' ' ') $(reel_list GAME_STEPS | tr '\n' ' ') "
MENU=" $(arms client/godot/Scenes/menu/menu_steps.gd | tr '\n' ' ') $(reel_list MENU_STEPS | tr '\n' ' ') "
MENU="$MENU menu " # o 1º passo de todo roteiro do menu (MenuSteps.is_menu)
ENTERS=" play sandbox quick resume createplay " # os passos do menu que abrem o jogo (os seguintes são do jogo)
knows() { local n; for n in $2; do case "$1" in *" $n "*) ;; *) echo "falta $n"; return ;; esac; done; echo sim; }
ok "o dev_steps conhece os passos de antes" "$(knows "$GAME" "wait city player quit")" "sim"
ok "o menu_steps conhece os passos de antes" "$(knows "$MENU" "wait new step quit")" "sim"

# check_run <rodada>: imprime um problema por linha (vazio = roteiro válido).
check_run() {
  local run="$1" mode=game step name arg want=() expect open="" snaps="" s
  IFS=';' read -r -a parts <<<"$(reel_steps_of "$run")"
  [ "${parts[0]}" = menu ] && mode=menu
  for s in $(reel_scenes_of "$run"); do want+=("$s"); done
  expect=0
  for step in "${parts[@]}"; do
    name="${step%%:*}"; arg=""; [ "$name" != "$step" ] && arg="${step#*:}"
    if [ "$mode" = menu ]; then
      case "$MENU" in *" $name "*) ;; *) echo "passo do menu desconhecido: $name" ;; esac
      case "$ENTERS" in *" $name "*) mode=game ;; esac
    else
      case "$GAME" in *" $name "*) ;; *) echo "passo do jogo desconhecido: $name" ;; esac
    fi
    case "$name" in
      rec)
        [ -z "$open" ] || echo "rec:$arg antes do cut de $open"
        open="${arg%%,*}"
        [ "${want[$expect]:-}" = "$open" ] || echo "cena fora da ordem do vídeo: $open (esperada ${want[$expect]:-nenhuma})"
        expect=$((expect + 1)) ;;
      cut) [ -n "$open" ] || echo "cut sem rec"; open="" ;;
      snap)
        case "$arg" in *"|"?*) ;; *) echo "foto sem descrição: $arg" ;; esac
        [ -n "$open" ] || echo "foto fora de cena: $arg"
        snaps="$snaps ${arg%%|*}" ;;
      pace) case "$arg" in off | [0-9]*) ;; *) echo "pace inválido: $arg" ;; esac ;;
    esac
  done
  [ -z "$open" ] || echo "cena sem cut: $open"
  [ "$expect" = "${#want[@]}" ] || echo "faltam cenas: ${want[*]:$expect}"
  echo "fotos:$snaps"
}
all_snaps=""
for run in $(reel_runs); do
  out="$(check_run "$run")"
  ok "rodada $run: roteiro válido" "$(printf '%s\n' "$out" | grep -v '^fotos:')" ""
  all_snaps="$all_snaps $(printf '%s\n' "$out" | sed -n 's/^fotos://p')"
done
ok "as fotos têm nome único" "$(printf '%s\n' $all_snaps | sort | uniq -d | tr '\n' ' ')" ""
ok "20 fotos ou mais para avaliar" "$([ "$(printf '%s\n' $all_snaps | grep -c .)" -ge 20 ] && echo sim || echo "só $(printf '%s\n' $all_snaps | grep -c .)")" "sim"
ok "o roteiro cobre o pedido da #591" "$(for s in menu criacao chegada andar casa conversa trabalho praca vila-dia vila-noite pular paineis; do case " $REEL_SCENES " in *" $s:"*) ;; *) printf '%s ' "$s" ;; esac; done)" ""

# Um roteiro com erro reprova (o teste não passa vazio).
reel_steps_of() { printf '%s' "wait:1;rec:menu;voar:3;snap:x;cut;rec:praca"; }
reel_scenes_of() { echo "menu praca"; }
bad="$(check_run x | grep -v '^fotos:')"
ok "passo inexistente reprova" "$(printf '%s\n' "$bad" | grep -c 'desconhecido: voar')" "1"
ok "foto sem descrição reprova" "$(printf '%s\n' "$bad" | grep -c 'foto sem descrição')" "1"
ok "cena sem cut reprova" "$(printf '%s\n' "$bad" | grep -c 'cena sem cut: praca')" "1"
. scripts/gameplay-reel.sh # o roteiro de verdade de volta

# As marcas do log viram os cortes: [início+1, fim-1), a cena sem fim fica de fora.
log="$(mktemp)"; trap 'rm -f "$log"' EXIT
printf 'reel-mark: start menu 14\nreel-snap: menu | a.png | x\nreel-mark: end menu 160\nreel-mark: start chegada 431\nreel-mark: start andar 600\nreel-mark: end andar 900\n' >"$log"
ok "as marcas do log viram os cortes" "$(reel_marks vila "$log" | tr '\n' ';')" "vila menu 15 159;vila andar 601 899;"
ok "--list não precisa de Godot" "$(bash scripts/gameplay-reel.sh --list | sed -n 1p | cut -d: -f1)" "vila"
bash scripts/gameplay-reel.sh --only nada >/dev/null 2>&1; ok "--only de cena desconhecida sai 2" "$?" "2"

# #617: `--only` para na última cena pedida: o roteiro acaba no `cut` dela (as de antes ficam: levam o mundo até ela).
recs() { printf '%s' "$1" | tr ';' '\n' | sed -n 's/^rec:\([^,]*\).*$/\1/p' | tr '\n' ' '; }
casa="$(reel_steps_until vila casa)"
ok "--only casa não grava as cenas depois de casa" "$(recs "$casa")" "menu criacao chegada casa "
ok "... e fecha o jogo no cut dela" "${casa: -9}" ";cut;quit"
ok "... com o mesmo roteiro até ali" "$(case "$(reel_steps_of vila)" in "${casa%quit}"*) echo sim ;; esac)" "sim"
ok "com várias cenas, para na última" "$(recs "$(reel_steps_until vila casa,menu)")" "menu criacao chegada casa "
ok "só o menu: nenhum mundo criado" "$(case "$(reel_steps_until vila menu)" in *createplay*) echo cria ;; *) echo não ;; esac)" "não"
ok "sem --only, o roteiro inteiro" "$(reel_steps_until vila "")" "$(reel_steps_of vila)"
ok "a última cena da rodada leva o roteiro inteiro (as fotos de pele da praça)" "$(reel_steps_until cidade menu,praca)" "$(reel_steps_of cidade)"

PY="$(command -v python3 || command -v python)"

# #613/#617: o script de verdade com um `dotnet` e um Godot falsos (sem build, sem GPU). A API falsa abre a porta pedida, morre se está
# ocupada (como o Kestrel), confere o token e recusa o 2º mundo; o Godot falso cria um mundo nela e grava um AVI de 40 quadros.
T="$(mktemp -d)"; trap 'rm -rf "$log" "$T"' EXIT
mkdir -p "$T/bin" "$T/api"
cat >"$T/api.py" <<'PYEOF'
# -*- coding: utf-8 -*-
import http.server, os, socket, sys
token = os.environ.get("FAKE_API_TOKEN") or os.environ["ADMIN_TOKEN"]
worlds = []
class Api(http.server.BaseHTTPRequestHandler):
    def answer(self, code):
        self.send_response(code)
        self.send_header("Content-Length", "0")
        self.end_headers()
    def do_GET(self):
        self.answer(403 if self.path.startswith("/admin") and self.headers.get("X-Admin-Token") != token else 200)
    def do_POST(self):
        self.rfile.read(int(self.headers.get("Content-Length", 0)))
        worlds.append(1)
        self.answer(200 if len(worlds) == 1 else 409)
    def log_message(self, *args):
        pass
class Server(http.server.ThreadingHTTPServer):
    allow_reuse_address = os.name != "nt"  # no Windows o reuso deixaria duas APIs na mesma porta
port = int(sys.argv[sys.argv.index("--urls") + 1].rsplit(":", 1)[1])
try:
    server = Server(("127.0.0.1", port), Api)
except OSError:
    sys.exit("Failed to bind to address: address already in use.")
print("      Now listening on: http://127.0.0.1:%d" % server.server_address[1], flush=True)
server.serve_forever()
PYEOF
cat >"$T/bin/dotnet" <<'SHEOF'
#!/usr/bin/env bash
if [ "$1" = build ]; then ( set -C; : >"$FAKE_OBJ" ) 2>/dev/null || { echo "error CS2012: em uso por outro build"; exit 1; }; sleep 2; rm -f "$FAKE_OBJ"; exit 0; fi
exec "$FAKE_PY" "$FAKE_API" "$@"
SHEOF
cat >"$T/godot" <<'SHEOF'
#!/usr/bin/env bash
case " $* " in *" --import "*) exit 0 ;; esac
while [ $# -gt 0 ]; do case "$1" in --write-movie) movie="$2" ;; --steps) steps="$2" ;; esac; shift; done
echo "fake-api: $LW_API_URL"
echo "fake-criar: $(curl -s -o /dev/null -w '%{http_code}' -X POST --data x "$LW_API_URL/worlds/create")"
"$FAKE_PY" -c 'import sys; sys.path.insert(0, "scripts"); import reel_avi; reel_avi._synthetic(sys.argv[1], 40, "a")' "$movie"
echo "reel-mark: start menu 1"; echo "reel-mark: end menu 20"
[ -n "${FAKE_REFUSE:-}" ] && { echo "reel-erro: o mundo não abriu: $FAKE_REFUSE"; exit 1; }
sleep "${FAKE_SLEEP:-0}"
echo "fake-passos: $steps"
SHEOF
# #696: o `mkdir` do Ubuntu 26.04 (uutils 0.5 a 0.8) sai 0 quando outro processo cria a pasta entre a checagem e a criação dele. Este faz o
# mesmo, com a janela aberta: uma trava que confia no `mkdir` deixa as duas gravações compilarem juntas.
cat >"$T/bin/mkdir" <<'SHEOF'
#!/usr/bin/env bash
case "$1" in -*) exec "$REAL_MKDIR" "$@" ;; esac
[ -e "$1" ] && exit 1
sleep 0.5; "$REAL_MKDIR" "$1" 2>/dev/null || [ -d "$1" ]
SHEOF
REAL_MKDIR="$(command -v mkdir)"; export REAL_MKDIR
chmod +x "$T/bin/dotnet" "$T/bin/mkdir" "$T/godot"
export FAKE_PY="$PY" FAKE_API="$T/api.py" FAKE_OBJ="$T/obj"
command -v cygpath >/dev/null 2>&1 && FAKE_API="$(cygpath -m "$FAKE_API")"
reel() { # reel <nome> [args]: a gravação com os falsos; saída em $T/<nome>.out, pasta $T/<nome> (um --out depois troca)
  local name="$1"; shift
  PATH="$T/bin:$PATH" GODOT_BIN="$T/godot" LW_REEL_API_DIR="${API_BUILT-$T/api}" bash scripts/gameplay-reel.sh --out "$T/$name" "$@" >"$T/$name.out" 2>&1
}
seen() { sed -n "s/^fake-$2: //p" "$T/$1/vila.log" 2>/dev/null; }
unset LW_REEL_PORT # a de quem roda o teste não decide os casos

CASE="a b"
API_BUILT= FAKE_SLEEP=3 reel a --only menu & a=$!
API_BUILT= FAKE_SLEEP=3 reel b --only menu & b=$!
wait "$a"; ra=$?; wait "$b"; rb=$?
ok "duas gravações juntas (compilando na mesma pasta): as duas gravam" "$ra $rb" "0 0"
ok "... cada uma na sua API" "$([ -n "$(seen a api)" ] && [ "$(seen a api)" != "$(seen b api)" ] && echo sim || echo "$(seen a api) $(seen b api)")" "sim"
ok "... e o mundo de uma não recusa o da outra" "$(seen a criar) $(seen b criar)" "200 200"

CASE="dono dono2"; FAKE_SLEEP=4 reel dono --only menu & dono=$!
for _ in $(seq 1 100); do [ -s "$T/dono/.gravando/pid" ] && break; sleep 0.1; done
reel dono2 --only menu --out "$T/dono"; ok "pasta de saída de outra gravação: sai 2" "$?" "2"
wait "$dono"; ok "... sem estragar a que estava gravando" "$? $([ -f "$T/dono/01-menu.avi" ] && echo vídeo)" "0 vídeo"
mkdir "$T/dono/.gravando"; (exit 0) & wait $!; echo $! >"$T/dono/.gravando/pid"
CASE=dono3; reel dono3 --only menu --out "$T/dono"; ok "a trava de uma gravação morta não vale, e a pasta sai sem trava" "$? $([ -e "$T/dono/.gravando" ] && echo trava)" "0 "

# #696: quatro chegam juntas à trava de uma gravação morta, todas leem o PID do morto antes de alguém assumir (`cat` lento): só uma fica com ela.
CASE=""; mkdir "$T/slow"; printf '#!/usr/bin/env bash\n"%s" "$@"; sleep 0.5\n' "$(command -v cat)" >"$T/slow/cat"; chmod +x "$T/slow/cat"
eval "$(sed -n '/^take_lock() {/,/^}/p' scripts/gameplay-reel.sh)"; export -f take_lock
mkdir "$T/morta"; (exit 0) & wait $!; echo $! >"$T/morta/pid"
for i in 1 2 3 4; do PATH="$T/slow:$PATH" bash -c 'take_lock "$1" && echo $$ >>"$2"; sleep 3' _ "$T/morta" "$T/donas" & done; wait
ok "trava de uma gravação morta: só uma das quatro assume" "$(grep -c . "$T/donas") $([ "$(cat "$T/morta/pid")" = "$(tail -n 1 "$T/donas")" ] && echo dela) $(ls "$T/morta" | tr '\n' ' ')" "1 dela pid "

CASE=recusado; FAKE_API_TOKEN=outro reel recusado --only menu; ok "token de admin recusado: sai 3" "$?" "3"
ok "... com o motivo, antes de abrir o jogo" "$(grep -c 'recusou o token de admin.*HTTP 403' "$T/recusado.out") $([ -f "$T/recusado/vila.log" ] && echo gravou)" "1 "
CASE=recusa; FAKE_REFUSE="Já existe um mundo com esta semente" reel recusa --only menu; ok "createplay sem jogo aberto: sai 1" "$?" "1"
ok "... com o motivo na tela" "$(grep -c '^reel-erro: o mundo não abriu: Já existe um mundo' "$T/recusa.out")" "1"
CASE=casa; reel casa --only casa; ok "o jogo recebe só o roteiro até casa" "$(seen casa passos)" "$casa"

# LW_REEL_PORT: a porta pedida vale; ocupada por outra API, a gravação vai para uma livre e nunca fala com a que está lá.
PORT="$("$PY" -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])' | tr -d '\r')"
CASE=fixa; LW_REEL_PORT="$PORT" reel fixa --only menu; ok "LW_REEL_PORT vale" "$? $(seen fixa api)" "0 http://127.0.0.1:$PORT"
ADMIN_TOKEN=alheio "$T/bin/dotnet" x --urls "http://localhost:$PORT" >"$T/alheia.out" 2>&1 & alheia=$!
for _ in $(seq 1 100); do grep -q listening "$T/alheia.out" && break; sleep 0.1; done
CASE=ocupada; LW_REEL_PORT="$PORT" reel ocupada --only menu; rc=$?
ok "LW_REEL_PORT ocupada: grava numa porta livre" "$rc $([ "$(seen ocupada api)" != "http://127.0.0.1:$PORT" ] && echo outra) $(seen ocupada criar)" "0 outra 200"
kill "$alheia" 2>/dev/null; wait "$alheia" 2>/dev/null

CASE=""; "$PY" scripts/reel_avi.py selftest >/dev/null 2>&1; ok "reel_avi.py corta e junta o AVI (selftest)" "$?" "0"

if [ "$fails" = 0 ]; then echo "test-gameplay-reel: OK"; else echo "test-gameplay-reel: $fails falha(s)" >&2; fi
exit "$fails"
