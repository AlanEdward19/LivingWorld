#!/usr/bin/env bash
# O que a CI roda para esta mudança (#1329). Uso: bash scripts/ci-scope.sh <evento> [suítes] < caminhos mudados, um por linha
# Imprime `chave=valor` para o $GITHUB_OUTPUT:
#   scope   docs    só texto que nenhum teste lê: check-docs e os testes dos scripts de CI
#           client  só o cliente (e textos): build, lint e o cliente inteiro; do .NET, só as classes que leem arquivos do cliente
#           all     qualquer outro caminho, nenhum caminho, ou evento que não é pull_request (main, noite e manual rodam sempre tudo);
#                   e PR cuja base ($BASE_REF) não é a main: o verde dela continua valendo quando a base vira main, então vale pelo todo
#   unit, integration, client   partes de cada suíte, em JSON
#   world   true se a mudança pode mudar o mundo (compara os hashes com os da main)
# Em stderr, um aviso (nunca reprova) quando a PR muda uma regra que só a mind-century confere por cem anos.
#   suites  suítes pesadas, `,a,b,`: na noite todas; no disparo manual, as pedidas. As de BY_NAME só pelo nome: nem a noite, nem `tudo`
# `ci-scope.sh --client-readers` imprime o filtro das classes do .NET que leem client/.
set -euo pipefail
cd "$(dirname "$0")/.."
UNIT_PARTS=5; INTEGRATION_PARTS=2; CLIENT_PARTS=2 # escolhidos pelo tempo medido (docs/harness-speed.md)
# Quem no Unit lê client/ (test-ci-parts.sh reprova se um teste novo ler e não estiver aqui).
CLIENT_READERS="HouseLotsTests NoWrittenOriginTests PassageTests ObjectCatalogTests ObjectUseTests HeroPacksTests CareerCardTests WayOut1448Tests DarkCity1504Tests"
if [ "${1:-}" = "--client-readers" ]; then
  for name in $CLIENT_READERS; do printf '%s' "${sep:-}FullyQualifiedName~.$name."; sep='|'; done; echo; exit 0
fi

kind_of() { # docs, client ou all, por caminho; na dúvida, all
  case "$1" in
    # Textos que os testes do .NET leem.
    docs/domain/hero-packs.md|docs/domain/neural-brain-numbers.md|docs/domain/packs.md|docs/domain/period-authoring-example.md|docs/domain/scenario-rules.md|docs/roadmap/phase-07-family.md) echo all;;
    client/godot/README.md|client/godot/docs/*.md) echo docs;;
    client/godot/*) echo client;;
    docs/*.md|docs/media/*.webp|docs/media/*.svg|docs/media/*.png|docs/media/*.jpg|docs/media/*.gif|docs/media/*.mp4|docs/media/*.webm|rules/*.md|.specs/*.md|site/*|scripts/README.md) echo docs;;
    */*) echo all;;
    AGENTS.md|CODE_OF_CONDUCT.md|CONTRIBUTING.md|HARNESS.md|README.md|ROADMAP.md|SECURITY.md|STATE.md) echo docs;;
    *) echo all;;
  esac
}
parts() { seq -s, 1 "$1" | sed 's/.*/[&]/'; }

EVENT="${1:?uso: ci-scope.sh <evento> [suítes] < caminhos}"; ASKED="${2:-}"
scope=docs; world=false; seen=0; century=""
if [ "$EVENT" = pull_request ]; then
  while IFS= read -r path; do
    [ -n "$path" ] || continue
    seen=$((seen + 1)); kind="$(kind_of "$path")"
    [ "$kind" = docs ] || echo "ci-scope: $kind por $path" >&2
    case "$kind" in all) scope=all;; client) [ "$scope" = all ] || scope=client;; esac
    case "$path" in src/*|scenarios/*|Directory.Build.props|NuGet.config) world=true;; esac
    case "$path" in # as regras da mind-century: necessidades, vontades e a rotina do ano
      src/LivingWorld.*/Behavior/Needs/*|src/LivingWorld.*/Cognition/Aspirations/*|src/LivingWorld.Domain/Behavior/LivingRhythmRules.cs|src/LivingWorld.Domain/Behavior/SocialCalendar.cs) century="${century:-$path}";;
    esac
  done
  [ -z "$century" ] || echo "::warning title=mind-century::$century muda uma regra que a noite só confere por dez anos. Rode a suíte dos séculos nesta branch: gh workflow run ci.yml --ref <ramo> -f suites=mind-century" >&2
fi
[ "$seen" -gt 0 ] && [ "${BASE_REF:-}" = main ] || scope=all

# As suítes que existem saem do próprio ci.yml: uma nova na matriz da noite já pode ser pedida.
KNOWN="$(sed -nE 's/^ *- \{.*suite: *([A-Za-z0-9_-]+).*/\1/p' .github/workflows/ci.yml | uniq | tr '\n' ' ')century reference"
BY_NAME="mind-century" # três séculos de 52, 33 e 52 min (#147, #148, #149): quando a regra deles muda
suites=""
case "$EVENT:$ASKED" in
  schedule:*|workflow_dispatch:tudo) suites="$KNOWN";;
  workflow_dispatch:|workflow_dispatch:pesadas) # o que o gate não roda, sem a referência de 300 anos e sem o relatório
    for s in $KNOWN; do case "$s" in unit|integration|lint|report|reference) ;; *) suites="$suites $s";; esac; done;;
  workflow_dispatch:*)
    for s in ${ASKED//,/ }; do
      case " $KNOWN $BY_NAME " in *" $s "*) suites="$suites $s";; *) echo "ci-scope: suíte '$s' não existe (há: $KNOWN $BY_NAME; ou pesadas, tudo)" >&2; exit 1;; esac
    done;;
esac

echo "scope=$scope"
echo "world=$world"
case "$scope" in all) echo "unit=$(parts $UNIT_PARTS)";; client) echo 'unit=["cliente"]';; docs) echo 'unit=[]';; esac
case "$scope" in all) echo "integration=$(parts $INTEGRATION_PARTS)";; *) echo 'integration=[]';; esac
case "$scope" in docs) echo 'client=[]';; *) echo "client=$(parts $CLIENT_PARTS)";; esac
echo "suites=,$(echo $suites | tr ' ' ',' ),"
