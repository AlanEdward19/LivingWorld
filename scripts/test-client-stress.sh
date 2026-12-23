#!/usr/bin/env bash
# Testa o veredito de scripts/client-stress.sh sobre amostras fixas (#457, #528): o ruído da máquina dividida passa, uma queda acima
# da tolerância reprova (na média e no p1), uma ponta isolada não reprova, par com rodada falha é descartado, e o piso AAA reprova
# abaixo dele, mas só avisa quando está pendente de uma issue. #683: com o motor diferente da ref, cada braço roda na API dele (API e
# Godot falsos). Uso: bash scripts/test-client-stress.sh
set -uo pipefail
cd "$(dirname "$0")/.."
. scripts/client-stress.sh
fails=0
ok() { if [ "$2" = "$3" ]; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1)); fi; }
verdict() { stress_verdict "$1" "$2" "$3" | awk '{ $1 = $2 = $3 = $4 = $5 = ""; sub(/^ +/, ""); print }'; }

# Ruído de verdade (ordem do desempenho-por-pr.md: 116,4 a 117,1 e 115,4 a 116,7): passa.
ok "ruído de 1% passa" "$(verdict '116.4 116.0 116.6 116.5 116.1' '116.2 116.9 116.0 115.4 116.7' 3)" "sem regressao"
ok "igual passa" "$(verdict '100 100 100' '100 100 100' 3)" "sem regressao"
ok "ganho passa" "$(verdict '58 57 59' '70 69 71' 3)" "sem regressao"
# Queda de 10% em todos os pares: reprova.
ok "queda de 10% reprova" "$(verdict '116 116 116 116 116' '104 105 104 104 105' 3)" "regressao"
# Queda de 4% constante (acima de 3%) reprova; de 2% (abaixo) passa; a tolerância é configurável.
ok "queda de 4% reprova" "$(verdict '100 100 100 100 100' '96 96 96 96 96' 3)" "regressao"
ok "queda de 2% passa" "$(verdict '100 100 100 100 100' '98 98 98 98 98' 3)" "sem regressao"
ok "tolerância maior aprova" "$(verdict '100 100 100 100 100' '96 96 96 96 96' 5)" "sem regressao"
# Uma ponta ruim (um par a 50%) com o resto igual: a mediana segura, passa.
ok "ponta isolada não reprova" "$(verdict '100 100 100 100 100' '50 100 100 100 100' 3)" "sem regressao"
# Mediana do atual abaixo, mas só 2 de 5 pares caíram além do limiar: ruído, não reprova.
ok "queda sem maioria de pares passa" "$(verdict '100 100 100 100 100' '95 95 99 99 99' 3)" "sem regressao"
# Rodada falha ("-") descarta o par; o resto decide.
ok "par falho é descartado" "$(verdict '100 - 100 100' '90 90 - 90' 3)" "regressao"
ok "tudo falho é insuficiente" "$(verdict '- -' '- -' 3)" "insuficiente"
# Medianas e delta.
ok "medianas e delta" "$(stress_verdict '100 110 90' '99 99 99' 3 | awk '{print $1, $2, $3}')" "100.0 99.0 -1.0"
ok "mediana com n par" "$(stress_verdict '100 120' '100 120' 3 | awk '{print $1}')" "110.0"
# #528: o p1 (percentil 99 do tempo de quadro) tem veredito próprio: a média igual e o p1 10% abaixo em todos os pares reprova.
ok "p1 10% abaixo reprova" "$(verdict '50.0 50.4 49.6 50.2 49.8' '45.0 45.4 44.6 45.2 44.8' 5)" "regressao"
ok "p1 com ruído de 3% passa" "$(verdict '50.0 50.4 49.6 50.2 49.8' '48.6 51.0 49.0 50.9 48.5' 5)" "sem regressao"
ok "uma travada isolada no p1 não reprova" "$(verdict '50 50 50 50 50' '30 50 50 50 50' 5)" "sem regressao"
# Piso AAA: abaixo reprova, pendente (com a issue que conserta) só avisa, "-" é sem piso nesse número.
ok "piso cumprido" "$(floor_verdict 95.2 55.0 '90:50:-')" "ok"
ok "piso da média furado" "$(floor_verdict 85.0 55.0 '90:50:-')" "abaixo (média 85.0 < 90)"
ok "piso do p1 furado" "$(floor_verdict 95.0 7.6 '90:50:-')" "abaixo (p1 7.6 < 50)"
ok "cidade a 15 FPS antes da #527: pendente, não abaixo" "$(floor_verdict 15.6 7.6 '90:50:#527')" "pendente #527 (média 15.6 < 90, p1 7.6 < 50)"
ok "pendente que já cumpre passa" "$(floor_verdict 120 60 '90:50:#527')" "ok"
ok "sem piso de p1" "$(floor_verdict 58 - '50:-:-')" "ok"
ok "sem medida fura o piso" "$(floor_verdict - - '50:-:-')" "abaixo (média - < 50)"
ok "o piso de cada cenário" "$(floor_spec city) $(floor_spec house) $(floor_spec stress) $(floor_spec nada)" "90:50:- 55:50:- 50:-:- -:-:-"
# A linha de cada rodada: o `perf` da #527 (vista da cidade e casa), o `stress` e o `fps` de antes (base sem `perf`).
PERF='perf[cidade]: frames=1426 avg_fps=178.2 p1_fps=103.1 p5_fps=140.6 worst_ms=31.0 hitch33=0 draws=882 objs=1200 nodes=21000 npcs=400 scope=City hitch50=0 hitch100=0 mem_mb=520 vmem_mb=215 ms/quadro: processo=1.20 física=0.10 render_cpu=2.00 gpu=4.00'
ok "linha do perf" "$(parse_measure city "$PERF")" "178.2 103.1 140.6 31.0 882"
ok "vista da cidade que ficou no mapa do mundo falha" "$(parse_measure city "${PERF/scope=City/scope=World}")" "- - - - -"
ok "a casa não confere o escopo" "$(parse_measure house "${PERF/scope=City/scope=Building}")" "178.2 103.1 140.6 31.0 882"
ok "linha do stress" "$(parse_measure stress 'stress: npcs=500 fps=57.9 pior_quadro_ms=136.2 (monitor 60)')" "57.9 - - 136.2 -"
ok "fps de antes (base sem perf)" "$(parse_measure city 'fps: 14.6 pior_quadro_ms=146.6 nos=21755 objetos_desenhados=31708')" "14.6 - - 146.6 -"
ok "rodada sem linha falha" "$(parse_measure city '')" "- - - - -"
# Queda vista pede confirmação (mais N pares); o p1 do stress sintético é só informativo.
ok "regressão reconhecida" "$(is_regression "$(stress_verdict '100 100 100' '80 80 80' 3)" && echo sim || echo nao)" "sim"
ok "sem regressão não é regressão" "$(is_regression "$(stress_verdict '100 100 100' '100 100 100' 3)" && echo sim || echo nao)" "nao"
ok "insuficiente não é regressão" "$(is_regression "$(stress_verdict '- -' '- -' 3)" && echo sim || echo nao)" "nao"
ok "p1 reprova na cena real, não no stress" "$(for s in city village house stress; do p1_gated $s && printf '%s ' $s; done)" "city village house "
# Vila do PR da #528 contra a main (mesmo desenho dos dois lados): 3 de 5 pares caíram por carga alheia; os 5 pares de
# confirmação (aqui ilustrativos, sem a carga alheia) diluem o ruído. Uma queda real de 10% em todos os pares fica.
ok "ruído de 5 pares é diluído na confirmação" "$(verdict '115.2 150.0 144.9 132.0 124.5 128.0 140.2 119.9 135.1 131.0' '117.2 132.0 110.0 171.2 90.0 133.5 141.0 125.2 136.0 128.4' 5)" "sem regressao"
ok "queda real de 10% sobrevive à confirmação" "$(verdict '130 140 120 135 125 128 140 119 135 131' '117 126 108 121 112 115 126 107 121 118' 5)" "regressao"
ok "mediana ignora rodada falha" "$(median_of '60 - 58 59')" "59.0"
ok "mediana sem rodada válida" "$(median_of '- -')" "-"
# #564: a praça (Cidade de 400, câmera de gente perto da multidão) tem piso próprio (média 60, p1 45), confere o escopo e o p1 reprova.
ok "piso da praça" "$(floor_spec praca)" "60:45:-"
ok "praça a 30 FPS fura o piso" "$(floor_verdict 30.0 22.0 "$(floor_spec praca)")" "abaixo (média 30.0 < 60, p1 22.0 < 45)"
ok "praça que ficou no mapa do mundo falha" "$(parse_measure praca "${PERF/scope=City/scope=World}")" "- - - - -"
ok "praça na cidade mede" "$(parse_measure praca "$PERF")" "178.2 103.1 140.6 31.0 882"
ok "p1 da praça reprova" "$(p1_gated praca && echo sim || echo nao)" "sim"
# #683: cada braço na API do motor dele. O script de verdade, num repositório de mentira, com `dotnet` e Godot falsos (sem build, sem
# GPU): o "motor" é o número em src/engine.txt, a API falsa o entrega e o Godot falso o devolve como `draws`, como a planta de uma vila.
PY="$(command -v python3 || command -v python)"
T="$(mktemp -d)"; trap 'rm -rf "$T"' EXIT
mkdir -p "$T/bin"
cat >"$T/api.py" <<'PYEOF'
# -*- coding: utf-8 -*-
import http.server, os, sys
engine = open(os.path.join(os.path.dirname(sys.argv[1]), "engine.txt"), encoding="utf-8").read().strip()
state = {"hours": 0, "running": 0, "world": "nenhum"}
class Api(http.server.BaseHTTPRequestHandler):
    def answer(self, code, body=""):
        data = body.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)
    def do_GET(self):
        if self.path.startswith("/periods/"): return self.answer(200, '{"periodDefinition": {"Seed": 7}}')
        self.answer(200, "%s %s %d %d" % (engine, state["world"], state["hours"], state["running"]))
    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", 0))).decode("utf-8")
        if self.path == "/worlds/create":
            # como a API de verdade: a biblioteca de mundos fica ao lado do banco e a mesma semente dá o mesmo id de mundo
            period = body.rsplit('"periodId": "', 1)[1].split('"')[0]
            saved = os.path.join(os.path.dirname(os.environ["ConnectionStrings__World"].split("=", 1)[1]), period + ".owner")
            if os.path.exists(saved) and open(saved, encoding="utf-8").read() != str(os.getpid()): return self.answer(500)
            with open(saved, "w", encoding="utf-8", newline="\n") as f: f.write(str(os.getpid()))
            state.update(hours=0, world=period)
        elif self.headers.get("X-Admin-Token") != os.environ["ADMIN_TOKEN"]: return self.answer(403)
        elif self.path == "/simulation/step": state["hours"] += 1
        elif self.path in ("/simulation/resume", "/simulation/pause"): state["running"] = int(self.path.endswith("resume"))
        self.answer(200)
    def log_message(self, *args):
        pass
http.server.ThreadingHTTPServer(("127.0.0.1", int(sys.argv[3].rsplit(":", 1)[1])), Api).serve_forever()
PYEOF
cat >"$T/bin/dotnet" <<'SHEOF'
#!/usr/bin/env bash
if [ "$1" = build ]; then
  while [ $# -gt 0 ]; do [ "$1" = -o ] && out="$2"; shift; done
  mkdir -p "$out" && cp src/engine.txt "$out/" && echo "$(cat src/engine.txt)" >>"$FAKE_LOG.builds"; exit
fi
exec "$FAKE_PY" "$FAKE_API" "$@"
SHEOF
cat >"$T/godot" <<'SHEOF'
#!/usr/bin/env bash
case " $* " in *" --import "*) exit 0 ;; esac
while [ $# -gt 0 ]; do case "$1" in --path) project="$2" ;; esac; shift; done
read -r engine world hours running < <(curl -s "$LW_API_URL/fake"; echo)
arm=cur; case "$project" in */base/client/godot) arm=base ;; esac
others=""; for p in $FAKE_PORTS; do [ "$LW_API_URL" = "http://localhost:$p" ] || others="$others$(curl -s "http://localhost:$p/fake" | cut -d' ' -f4)"; done
echo "$arm motor=$engine mundo=$world horas=$hours andando=$running outra=${others:--}" >>"$FAKE_LOG.runs"
echo "perf[x]: avg_fps=100.0 p1_fps=80.0 p5_fps=90.0 worst_ms=12.0 draws=$engine scope=City"
SHEOF
chmod +x "$T/bin/dotnet" "$T/godot"
command -v cygpath >/dev/null 2>&1 && NATIVE_API="$(cygpath -m "$T/api.py")" || NATIVE_API="$T/api.py"
g() { git -c user.name=t -c user.email=t@t -c commit.gpgsign=false -c core.autocrlf=false "$@"; }
# fake_repo <pasta>: o repositório com o motor 100 na ref `antes`; quem chama muda o que quiser depois.
fake_repo() {
  mkdir -p "$1/scripts" "$1/src" "$1/scenarios" "$1/client/godot/Scenes"
  cp scripts/client-stress.sh scripts/find-godot.sh scripts/godot-dev.sh "$1/scripts/"
  echo 100 >"$1/src/engine.txt"; echo '{}' >"$1/scenarios/a.json"; printf '"perf":\n"praca":\n' >"$1/client/godot/Scenes/dev_steps.gd"
  (cd "$1" && g init -q . && g add -A && g commit -qm antes && g tag antes)
}
free_ports() { "$PY" -c 'import socket
a, b = socket.socket(), socket.socket()
a.bind(("127.0.0.1", 0)); b.bind(("127.0.0.1", 0)); print(a.getsockname()[1], b.getsockname()[1])' | tr -d '\r'; }
# compare_fake <nome>: `--compare antes` no repositório $T/<nome>, 3 pares da Vila e da praça; saída em $T/<nome>.out
compare_fake() {
  local ports; ports="$(free_ports)"
  (cd "$T/$1" && unset LW_STRESS_API_DIR LW_STRESS_BASE_API_DIR && PATH="$T/bin:$PATH" GODOT_BIN="$T/godot" FAKE_PY="$PY" FAKE_API="$NATIVE_API" FAKE_LOG="$T/$1" \
    FAKE_PORTS="$ports" LW_STRESS_PORT="${ports% *}" LW_STRESS_BASE_PORT="${ports#* }" \
    bash scripts/client-stress.sh --compare antes --rounds 3 --only village,praca >"$T/$1.out" 2>&1)
}
runs() { grep "mundo=$2 " "$T/$1.runs" 2>/dev/null | sort | uniq -c | sed 's/^ *//' | tr '\n' ';'; }
fake_repo "$T/motor"; (cd "$T/motor" && echo 200 >src/engine.txt && g commit -qam motor)
fake_repo "$T/cliente"; (cd "$T/cliente" && echo '# outro' >>client/godot/Scenes/dev_steps.gd && g commit -qam cliente)
# #794: aqui o ramo mede pelo relógio e a ref ainda não
(cd "$T/cliente" && mkdir -p client/godot/Scenes/dev && touch client/godot/Scenes/dev/frame_clock.gd && g add -A && g commit -qm relogio)
compare_fake motor & m=$!; compare_fake cliente & c=$!
wait "$m"; ok "motor diferente: a comparação termina" "$?" "0"
wait "$c"; ok "motor igual: a comparação termina" "$?" "0"
ok "motor diferente: compila a API de cada lado" "$(sort "$T/motor.builds" | tr '\n' ' ')" "100 200 "
ok "... a base roda na API da ref e o ramo na dele, com o mesmo mundo" "$(runs motor cidade-media)" \
  "3 base motor=100 mundo=cidade-media horas=0 andando=0 outra=0;3 cur motor=200 mundo=cidade-media horas=0 andando=0 outra=0;"
ok "... na praça, a mesma hora nos dois, e só o mundo medido anda" "$(runs motor grande-metropole)" \
  "3 base motor=100 mundo=grande-metropole horas=8 andando=1 outra=0;3 cur motor=200 mundo=grande-metropole horas=8 andando=1 outra=0;"
ok "... a saída diz a API de cada braço" "$(sed -n 's/http:[^)]*/URL/g; s/desde [0-9a-f]*/desde REF/; /^API:/p' "$T/motor.out")" \
  "API: o motor mudou desde REF; base = API da ref (URL), atual = API do ramo (URL)"
ok "... e a mudança do motor aparece na medida" "$(grep -c 'draws 100 -> 200' "$T/motor.out")" "2"
ok "motor igual: compila uma API só" "$(tr '\n' ' ' <"$T/cliente.builds")" "100 "
ok "... os dois braços nela" "$(runs cliente cidade-media)" \
  "3 base motor=100 mundo=cidade-media horas=0 andando=0 outra=-;3 cur motor=100 mundo=cidade-media horas=0 andando=0 outra=-;"
ok "... e a saída diz isso" "$(sed -n 's/http:[^)]*/URL/g; s/da ref [0-9a-f]*/da ref REF/; /^API:/p' "$T/cliente.out")" \
  "API: o motor é o mesmo da ref REF; base e atual = API do ramo (URL)"
ok "medidas diferentes: a saída e a linha do registro avisam" "$(grep -c 'ATENÇÃO: a ref ainda mede pelo delta' "$T/cliente.out")" "2"
ok "medidas iguais: nada a avisar" "$(grep -c 'ATENÇÃO' "$T/motor.out")" "0"
ok "ramo sem a main da #794 contra uma ref com ela: avisa" "$(measure_note "$T/cliente/client/godot" "$T/motor/client/godot" | cut -d'(' -f1)" "ATENÇÃO: o ramo ainda mede pelo delta do motor "
ok "nenhum worktree fica para trás" "$(cd "$T/motor" && git worktree list | grep -c .)" "1"
# O que conta como motor: também o que ainda não foi commitado.
changed() { (cd "$T/cliente" && engine_changed antes && echo sim || echo nao); }
ok "só o cliente mudou: motor igual" "$(changed)" "nao"
echo '{}' >"$T/cliente/scenarios/novo.json"; ok "cenário novo sem git add: motor diferente" "$(changed)" "sim"; rm "$T/cliente/scenarios/novo.json"
echo 300 >"$T/cliente/src/engine.txt"; ok "src mudado sem commit: motor diferente" "$(changed)" "sim"
for n in motor cliente; do [ "$fails" = 0 ] || { echo "--- saída de $n:"; tail -n 25 "$T/$n.out"; }; done
if [ "$fails" = 0 ]; then echo "test-client-stress: OK"; else echo "test-client-stress: $fails falha(s)" >&2; fi
exit "$fails"
