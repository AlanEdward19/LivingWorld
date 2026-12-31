#!/usr/bin/env bash
# Testa o alvo de scripts/client-open.sh (#546): a parte do jogo é a mediana até o título menos a do projeto vazio, com um limite
# para a máquina ociosa e outro para a carregada; o total sozinho não reprova. A rodada inteira corre com um Godot falso, sem janela.
# Uso: bash scripts/test-client-open.sh
set -uo pipefail
cd "$(dirname "$0")/.."
. scripts/client-open.sh
fails=0
ok() { if [ "$2" = "$3" ]; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1)); fi; }
verdict() { open_verdict "$@" > /dev/null 2>&1; echo $?; }

ok "alvo da ociosa e da carregada" "$(open_target 0) $(open_target 1)" "1000 1500"
ok "medido no Windows, ociosa: 822 ms do jogo passam" "$(verdict 2892 2070 1000)" "0"
ok "medido no Windows, carregada: 1309 ms do jogo passam" "$(verdict 6386 5077 1500)" "0"
ok "no limite passa" "$(verdict 3000 2000 1000)" "0"
ok "um ms acima reprova" "$(verdict 3001 2000 1000)" "1"
ok "total baixo com motor rápido reprova se a parte do jogo passa" "$(verdict 1982 570 1000)" "1"
ok "alvo 0 só mede" "$(verdict 9000 1000 0)" "0"
ok "sem título reprova" "$(verdict - 2000 1000)" "1"
ok "sem o projeto vazio reprova" "$(verdict 2000 - 1000)" "1"
ok "a parte do jogo sai escrita" "$(open_verdict 2892 2070 1000)" "parte do jogo: 822 ms (alvo 1000 ms)"
ok "mediana pula a abertura que falhou" "$(median 30 - 10 20)" "20"
ok "o relógio não perde o zero à esquerda dos ms (date do Ubuntu 26.04)" \
  "$(date() { case "$1" in *%3N) echo 1798493045163 ;; *) echo 1798493045016325188 ;; esac; }; now)" "1798493045016"

# A rodada inteira, com um Godot falso: o vazio desenha na hora, o jogo demora LW_FAKE_S.
T="$(mktemp -d "${TMPDIR:-/tmp}/lw-open-test.XXXXXX")"
trap 'rm -rf "$T"' EXIT
cat > "$T/godot" <<'G'
#!/usr/bin/env bash
case "$*" in *opened*) sleep "$LW_FAKE_S" ;; esac
echo "abertura: quadro=0 ms"
G
chmod +x "$T/godot"
round() { GODOT_BIN="$T/godot" LW_FAKE_S="$1" bash scripts/client-open.sh --runs 1 "${@:2}" > "$T/out" 2>&1; }
round 3; ok "jogo 3 s acima do vazio reprova sem pedir alvo" "$?" "1"
ok "... e o total e o vazio saem impressos" "$(grep -cE '^mediana \(1, ociosa\): título [0-9]+ ms · projeto vazio [0-9]+ ms$' "$T/out")" "1"
round 3 --max 60000; ok "com outro alvo, passa" "$?" "0"
[ "$fails" = 0 ] || { echo "--- saída da rodada:"; cat "$T/out"; }
if [ "$fails" = 0 ]; then echo "test-client-open: OK"; else echo "test-client-open: $fails falha(s)" >&2; fi
exit $((fails > 0))
