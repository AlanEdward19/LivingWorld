#!/usr/bin/env bash
# #591 (AD-400): valida o roteiro do scripts/gameplay-reel.sh sem Godot nem GPU (entra no verify.sh): todo passo existe no
# dev_steps.gd, no menu_steps.gd ou no reel_steps.gd (o do menu antes de entrar no jogo, o do jogo depois); cada cena do vídeo tem
# um `rec:` e um `cut` na rodada dela, na ordem do vídeo; as fotos têm nome único e descrição (20 ou mais); as marcas do log viram os
# cortes; e o corte e a junção do AVI (scripts/reel_avi.py selftest, num AVI sintético). Uso: bash scripts/test-gameplay-reel.sh
set -uo pipefail
cd "$(dirname "$0")/.."
. scripts/gameplay-reel.sh
fails=0
ok() { if [ "$2" = "$3" ]; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1)); fi; }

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
ok "--list não precisa de Godot" "$(bash scripts/gameplay-reel.sh --list | head -n 1 | cut -d: -f1)" "vila"
bash scripts/gameplay-reel.sh --only nada >/dev/null 2>&1; ok "--only de cena desconhecida sai 2" "$?" "2"

PY="$(command -v python3 || command -v python)"
"$PY" scripts/reel_avi.py selftest >/dev/null 2>&1; ok "reel_avi.py corta e junta o AVI (selftest)" "$?" "0"

if [ "$fails" = 0 ]; then echo "test-gameplay-reel: OK"; else echo "test-gameplay-reel: $fails falha(s)" >&2; fi
exit "$fails"
