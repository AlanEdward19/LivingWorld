#!/usr/bin/env bash
# Testa scripts/close-issues-from-pr.sh com um `gh` falso (sem rede): as listas do corpo, os PRs de um push (o do commit e os que
# entraram numa fatia), o PR não mergeado, e o corpo hostil, que só pode virar número. Uso: bash scripts/test-close-issues.sh
set -uo pipefail
cd "$(dirname "$0")/.."
T="$(mktemp -d "${TMPDIR:-/tmp}/lw-close.XXXXXX")"
trap 'rm -rf "$T"' EXIT
fails=0
ok() { if [ "$2" = "$3" ]; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1)); fi; }
flat() { tr '\n' ' ' | sed 's/ $//'; }
listed() { PR_BODY="$1" bash scripts/close-issues-from-pr.sh --list | flat; }

ok "lista com vírgula e 'e'" "$(listed 'Closes #1, #2 e #3')" "1 2 3"
ok "uma palavra por issue, separadas por ponto" "$(listed 'Closes #828 · Closes #794 · Closes #546')" "546 794 828"
ok "flexões e dois-pontos" "$(listed 'Fixes: #4, resolved #5')" "4 5"
ok "'Refs' não fecha" "$(listed 'Refs #196, #694')" ""
ok "corpo vazio" "$(listed '')" ""

# gh falso: o que o GitHub responderia a cada pedido, já filtrado; o que fecha fica em $T/closed.
mkdir -p "$T/bin"
cat > "$T/bin/gh" <<'G'
#!/usr/bin/env bash
case "$*" in
  *"/commits/depois/pulls"*) echo 10 ;;
  *"/compare/antes...depois"*) printf 'aaa\nbbb\nccc\n' ;;
  *"/pulls?state=all"*) printf '10 ccc\n11 aaa\n12 zzz\n' ;; # o 11 entrou junto na fatia; a ponta do 12 não está no push
  *"/pulls/9 "*merged*) echo false ;;
  *"/pulls/"*merged*) echo true ;;
  *"/pulls/10 "*) cat "$GH_FAKE/body" ;;
  *"/pulls/11 "*) echo 'Fixes #7' ;;
  "issue view 3 "*) echo CLOSED ;;
  "issue view "*) echo OPEN ;;
  "issue close "*) echo "$3" >> "$GH_FAKE/closed" ;;
  *) echo "gh falso: pedido inesperado: $*" >&2; exit 1 ;;
esac
G
chmod +x "$T/bin/gh"
run() { : > "$T/closed"; PATH="$T/bin:$PATH" GH_FAKE="$T" GITHUB_REPOSITORY=dono/repo GITHUB_ENV="$T/env" bash scripts/close-issues-from-pr.sh "$@" > "$T/out" 2>&1; }

echo 'Closes #1, #2 e #3' > "$T/body"
run --push antes depois; ok "push: termina bem" "$?" "0"
ok "... fecha as do PR do commit e as do que veio na fatia, e pula a já fechada" "$(flat < "$T/closed")" "1 2 7"
run --push antes depois --list
ok "... com --list só imprime" "$(flat < "$T/out")|$(flat < "$T/closed")" "10 1 10 2 10 3 11 7|"
run --pr 10; ok "à mão: fecha as do PR pedido" "$(flat < "$T/closed")" "1 2"
run --pr 9; ok "à mão: PR não mergeado é recusado" "$?|$(flat < "$T/closed")" "1|"
run --pr '10; touch x'; ok "à mão: o que não é número é recusado" "$?|$(flat < "$T/closed")" "2|"

# Corpo hostil: o delimitador antigo, uma variável de ambiente e comandos. Nada roda e nada vai para o GITHUB_ENV.
: > "$T/env"
printf '%s\n' '__EOF__' 'BASH_ENV=/tmp/x' 'PR_NUMBER=99' "\$(touch \"$T/hacked\") \`touch \"$T/hacked\"\`" "'; touch \"$T/hacked\"; '" 'Closes #1' > "$T/body"
run --pr 10
ok "corpo hostil: só o número citado conta" "$(flat < "$T/closed")" "1"
ok "... nada foi executado nem escrito no ambiente" "$([ -e "$T/hacked" ] && echo rodou || echo não)|$(wc -c < "$T/env" | tr -d ' ')" "não|0"
W=.github/workflows/close-issues.yml
ok "o workflow não lê o corpo do PR, nem usa GITHUB_ENV ou pull_request_target" \
  "$(grep -v '^#' "$W" | grep -cE 'body|GITHUB_ENV|pull_request_target')" "0"
if [ "$fails" = 0 ]; then echo "test-close-issues: OK"; else echo "test-close-issues: $fails falha(s)" >&2; fi
exit $((fails > 0))
