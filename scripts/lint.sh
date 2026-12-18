#!/usr/bin/env bash
# Lint + format. Uso: bash scripts/lint.sh [--full|--fix]
#   (padrão)  numa branch: só os .cs de src/ e tests/ mudados desde a base (merge-base com $LW_LINT_BASE, padrão
#             origin/feat/gameplay-aaa, senão origin/main; inclui o que ainda não foi commitado): `dotnet format whitespace`
#             e `style` (ordem e uso dos usings, namespace de arquivo) neles. ~25 s e 50 s de CPU em vez de ~1 min e 3 min de
#             CPU (#330), que no verify.sh disputavam os núcleos com o Unit. Os analisadores (`dotnet format analyzers`) já
#             valem no build.sh (`-warnaserror`). Arquivos fora da diferença passaram no lint da base; o único caso que escapa
#             (using que fica sem uso num arquivo intocado) cai no --full da CI e do verify.sh --lote/--full/--nightly.
#             Sem base (clone raso, cópia sem .git) ou com CI=true: cai no --full.
#   --full    `dotnet format --verify-no-changes` na solution inteira (CI e verify.sh --lote/--full/--nightly).
#   --fix     aplica a formatação na solution inteira.
set -euo pipefail
cd "$(dirname "$0")/.."
[ -f LivingWorld.sln ] || { echo "LivingWorld.sln não existe — rode a Fase 0 do ROADMAP.md" >&2; exit 1; }

# #567: .gd com CRLF (editor/ferramenta no Windows) leva \r a strings e quebra testes do cliente só lá. Barato; roda sempre.
if git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
  CR=$'\r'
  mapfile -t GD_FILES < <(git ls-files -- '*.gd')
  CRLF_GD="$(grep -lU "$CR" "${GD_FILES[@]}" 2>/dev/null || true)"
  if [ -n "$CRLF_GD" ]; then
    printf 'lint: .gd com fim de linha CRLF (use LF; ex.: sed -i "s/\\r$//" arquivo):\n%s\n' "$CRLF_GD" >&2
    exit 1
  fi
fi

case "${1:-}" in
  --fix) exec dotnet format LivingWorld.sln;;
  --full) exec dotnet format LivingWorld.sln --verify-no-changes;;
  "") ;;
  *) echo "uso: lint.sh [--full|--fix]" >&2; exit 2;;
esac

BASE=""
if [ "${CI:-}" != "true" ] && git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
  for ref in "${LW_LINT_BASE:-}" origin/feat/gameplay-aaa origin/main; do
    if [ -n "$ref" ] && git rev-parse -q --verify "$ref^{commit}" >/dev/null 2>&1; then BASE="$ref"; break; fi
  done
fi
MERGE_BASE="$( [ -n "$BASE" ] && git merge-base HEAD "$BASE" 2>/dev/null || true)"
if [ -z "$MERGE_BASE" ]; then
  echo "lint: sem base para comparar (CI=${CI:-} ou sem origin/feat/gameplay-aaa e origin/main): solution inteira"
  exec dotnet format LivingWorld.sln --verify-no-changes
fi

mapfile -t FILES < <( { git diff --name-only --diff-filter=d "$MERGE_BASE" -- '*.cs'
                        git ls-files --others --exclude-standard -- '*.cs'; } | grep -E '^(src|tests)/' | sort -u || true)
if [ "${#FILES[@]}" -eq 0 ]; then
  echo "lint: nenhum .cs mudado desde $BASE ($(git rev-parse --short "$MERGE_BASE")): nada a formatar"
  exit 0
fi
echo "lint: ${#FILES[@]} .cs mudados desde $BASE ($(git rev-parse --short "$MERGE_BASE"))"
dotnet format whitespace --folder --verify-no-changes --include "${FILES[@]}"
dotnet format style LivingWorld.sln --verify-no-changes --include "${FILES[@]}"
echo "lint: OK"
