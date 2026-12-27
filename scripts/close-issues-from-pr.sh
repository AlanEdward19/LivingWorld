#!/usr/bin/env bash
# Fecha as issues citadas com palavra de fechamento no corpo de um PR mergeado em main (branch padrão). O GitHub só fecha sozinho
# com uma palavra por issue; listas ("Closes #1, #2 e #3") ficariam abertas, então o workflow `close-issues.yml` chama este script.
# Uso: bash scripts/close-issues-from-pr.sh --push <antes> <depois> [--list]  # os PRs que este push levou à main
#      bash scripts/close-issues-from-pr.sh --pr <n> [--list]                 # um PR já mergeado em main
#      PR_BODY="..." bash scripts/close-issues-from-pr.sh --list              # só os números deste corpo, sem rede
# --list só imprime (`<pr> <issue>` com --push e --pr). Precisa de gh com GH_TOKEN e GITHUB_REPOSITORY (padrão: o repo da pasta).
# Reconhece "Closes #1, #2 and #3", "Closes #1 e #2", "Fixes: #4", "resolved #5" (close/fix/resolve em qualquer flexão, sem diferenciar maiúsculas).
# O corpo do PR é dado não confiável: fica numa variável deste script, só sai dele como número, e nunca passa por GITHUB_ENV nem pelo YAML.
set -euo pipefail

MODE="" PR="" BEFORE="" AFTER="" LIST=0
while [ $# -gt 0 ]; do case "$1" in
  --push) MODE=push BEFORE="${2:?--push exige <antes> <depois>}" AFTER="${3:?--push exige <antes> <depois>}"; shift 2 ;;
  --pr) MODE=pr PR="${2:?--pr exige um número}"; shift ;;
  --list) LIST=1 ;;
  *) echo "close-issues: argumento desconhecido: $1" >&2; exit 2 ;;
esac; shift; done

numbers_in() { # numbers_in <corpo>: os números citados com palavra de fechamento, um por linha
  printf '%s\n' "$1" \
    | grep -oiE '\b(close[sd]?|fix(e[sd])?|resolve[sd]?):?[[:space:]]+#[0-9]+([[:space:]]*(,|and|e|\&)[[:space:]]*#[0-9]+)*' \
    | grep -oE '#[0-9]+' | tr -d '#' | sort -un || true
}
if [ -z "$MODE" ]; then
  [ "$LIST" = 1 ] || { echo "uso: close-issues-from-pr.sh --push <antes> <depois> | --pr <n> | --list" >&2; exit 2; }
  numbers_in "${PR_BODY:-}"
  exit 0
fi
REPO="${GITHUB_REPOSITORY:-$(gh api 'repos/{owner}/{repo}' -q .full_name)}"
export GH_REPO="$REPO"

# Os PRs do push: o do último commit e os que entraram junto dele numa fatia (o GitHub os marca mergeados, mas a main só recebe um push).
prs_of_push() {
  local commits recent n sha
  gh api "repos/$REPO/commits/$AFTER/pulls" -q '.[] | select(.base.ref == "main" and (.merged_at != null or .state == "open")) | .number'
  commits="$(gh api --paginate "repos/$REPO/compare/$BEFORE...$AFTER?per_page=100" -q '.commits[].sha')"
  # `open`: o push pode chegar antes de o GitHub marcar o PR; com a ponta dele na main, ele está mergeado
  recent="$(gh api "repos/$REPO/pulls?state=all&base=main&sort=updated&direction=desc&per_page=100" \
    -q '.[] | select(.merged_at != null or .state == "open") | "\(.number) \(.head.sha)"')"
  while read -r n sha; do
    case "$commits" in *"${sha:-nenhum}"*) echo "$n" ;; esac
  done <<<"$recent"
}

close_from() { # close_from <pr>: fecha o que o corpo deste PR cita (ou só imprime, com --list)
  local pr="$1" body numbers n state
  body="$(gh api "repos/$REPO/pulls/$pr" -q '.body // ""')"
  numbers="$(numbers_in "$body")"
  if [ "$LIST" = 1 ]; then for n in $numbers; do echo "$pr $n"; done; return 0; fi
  [ -n "$numbers" ] || { echo "close-issues: nenhuma issue com palavra de fechamento no corpo do PR #$pr"; return 0; }
  for n in $numbers; do
    state=$(gh issue view "$n" --json state --jq .state 2>/dev/null || echo MISSING)
    if [ "$state" != "OPEN" ]; then echo "close-issues: #$n já está $state, nada a fazer"; continue; fi
    gh issue close "$n" --reason completed --comment "Fechada automaticamente: o PR #$pr foi mergeado em \`main\` e cita esta issue." >/dev/null
    echo "close-issues: #$n fechada pelo PR #$pr"
  done
}

if [ "$MODE" = pr ]; then
  [[ "$PR" =~ ^[0-9]+$ ]] || { echo "close-issues: '$PR' não é número de PR" >&2; exit 2; }
  merged="$(gh api "repos/$REPO/pulls/$PR" -q '.merged and .base.ref == "main"')"
  [ "$merged" = true ] || { echo "close-issues: o PR #$PR não foi mergeado em main" >&2; exit 1; }
  close_from "$PR"
  exit 0
fi
found="$(prs_of_push)"
[ -n "$found" ] || { echo "close-issues: este push não trouxe PR"; exit 0; }
for pr in $(sort -un <<<"$found"); do close_from "$pr"; done
