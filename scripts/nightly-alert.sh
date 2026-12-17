#!/usr/bin/env bash
# Deixa a noite visível (#521, AD-371). Uso: bash scripts/nightly-alert.sh <resultado do job nightly> [url do run]
#   vermelha (failure/cancelled/timeout): abre a issue `nightly-red` com os jobs que caíram, ou comenta na que já está aberta.
#   verde (success): comenta e fecha a issue `nightly-red` aberta, se houver.
# Na CI usa o GITHUB_TOKEN do próprio workflow (GH_TOKEN). LW_ALERT_DRY_RUN=1 só lê (issues e jobs) e imprime o que faria:
# é como o run de uma branch (workflow_dispatch fora da main) exercita o caminho sem abrir issue.
set -euo pipefail
RESULT="${1:?uso: nightly-alert.sh <resultado> [url do run]}"
REPO="${GITHUB_REPOSITORY:-AlanEdward19/LivingWorld}"
RUN_URL="${2:-${GITHUB_SERVER_URL:-https://github.com}/$REPO/actions/runs/${GITHUB_RUN_ID:-}}"
LABEL=nightly-red
DRY="${LW_ALERT_DRY_RUN:-0}"
SHA="${GITHUB_SHA:-local}"
say() { echo "nightly-alert: $*"; }
act() { if [ "$DRY" = 1 ]; then say "(dry-run) gh api $*"; else gh api "$@" >/dev/null; fi; }

OPEN="$(gh api "repos/$REPO/issues?state=open&labels=$LABEL&per_page=1" -q '.[0].number // empty')"
# Jobs da noite que não passaram neste run (nome da matriz + conclusão), para o texto da issue.
FAILED=""
if [ -n "${GITHUB_RUN_ID:-}" ]; then
  FAILED="$(gh api "repos/$REPO/actions/runs/$GITHUB_RUN_ID/jobs?per_page=100" \
    -q '.jobs[] | select((.name | startswith("nightly")) and .conclusion != null and .conclusion != "success" and .conclusion != "skipped") | "- `\(.name)`: \(.conclusion)"')"
fi
say "resultado=$RESULT, issue aberta=${OPEN:-nenhuma}, sha=$SHA"
[ -n "$FAILED" ] && printf '%s\n' "$FAILED"

case "$RESULT" in
  success)
    [ -z "$OPEN" ] && { say "noite verde, nada a fechar"; exit 0; }
    act -X POST "repos/$REPO/issues/$OPEN/comments" -f body="Noite verde em $SHA: $RUN_URL. Fechando."
    act -X PATCH "repos/$REPO/issues/$OPEN" -f state=closed
    say "issue #$OPEN fechada";;
  skipped) say "noite não rodou"; exit 0;;
  *)
    BODY="A noite (\`verify.sh --nightly\`, uma suíte por job) terminou **$RESULT** em $SHA: $RUN_URL
${FAILED:-(jobs não listados)}

Veja o log e o artefato \`nightly-<suíte>\` (.trx com a duração de cada teste) do job vermelho. Bug real vira issue própria;
cancelado por tempo é a #521 de novo (\`docs/harness-speed.md\`)."
    if [ -n "$OPEN" ]; then
      act -X POST "repos/$REPO/issues/$OPEN/comments" -f body="$BODY"
      say "comentado na issue #$OPEN"
    else
      # O rótulo pode não existir ainda: criar é idempotente (422 se já existe).
      [ "$DRY" = 1 ] || gh api -X POST "repos/$REPO/labels" -f name="$LABEL" -f color=b60205 \
        -f description="A noite da CI (verify.sh --nightly) está vermelha" >/dev/null 2>&1 || true
      act -X POST "repos/$REPO/issues" -f title="Noite vermelha: $RESULT em ${SHA:0:8}" -f body="$BODY" -f "labels[]=$LABEL"
      say "issue $LABEL aberta"
    fi;;
esac
