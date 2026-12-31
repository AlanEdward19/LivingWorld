#!/usr/bin/env bash
# Testes. Uso: bash scripts/test.sh [--watch] [--fast] [--filter <padrão>] [--all|--scenarios] [--project <unit|integration|longrunning>]
#
# Padrão = o Unit do gate: LivingWorld.Tests.Unit sem `Category=Scenario` (~2 min em 4 núcleos, Release).
#   --fast        laço do dia a dia: tira também os testes `Speed=Slow` (os ~45 de 2 s ou mais; ~1 min). O verify.sh roda todos.
#   --scenarios   só os testes pesados (multi-seed / vários anos / processos separados)
#   --all         rápidos + pesados
#   --project     integration (host/DB/e2e) ou longrunning (100 anos, golden hashes) — sempre pesados
#   --no-build    não recompila (o verify.sh compila uma vez com build.sh e roda as suítes com --no-build)
#   --no-century  pula os testes `Category=Century` (20 seeds × 100 anos), que o gate de lote deixa para o --full diário
#   --filter @<arq> lê o padrão de um arquivo (a seleção do test-affected.sh passa do limite da linha de comando)
#   --part <k/N>  só a parte k de N, dividida por duração (tests/weights/, #1329), e falha se o que rodou não é a parte inteira
#   --list <arq>  não roda: grava em <arq> o nome inteiro de cada método que rodaria (é contra ela que o CI prova a divisão)
#   --heavy       inclui os testes `Category=Heavy` (10 mil NPCs / 100x / sensor de 5 mil), que o longrunning pula por padrão
# Release de propósito: reaproveita o build de `build.sh` (sem recompilar) e a simulação roda ~2x mais rápido.
set -euo pipefail
export LW_BLOCK_EGRESS=1 # LLM-14: o gate nunca sai para a rede (LivingWorld.AI.EgressGuard)
# gen0 de 64 MB: a simulação aloca muito e o padrão coleta cedo demais; medido ~10% menos CPU num lote de 200 vilas-ano.
# Só o coletor muda (nunca o resultado: hashes e goldens continuam os mesmos). Quem já definiu a variável manda.
export DOTNET_GCgen0size="${DOTNET_GCgen0size:-0x4000000}"
# #330: sem a espera de "partida quieta" do JIT em camadas. O runtime adia a promoção do código quente (camada 0, sem
# otimização) enquanto houver método novo sendo compilado, e numa suíte de 5 mil testes sempre há: a simulação rodava sem
# otimização por minutos (14 dias do sandbox: 4–5 s cedo na suíte, 0,4 s no fim). Só muda quando o JIT otimiza, nunca o
# resultado (hashes e goldens iguais). Medido no Unit do gate: 187 s → 155 s, CPU 684 s → 553 s. Quem já definiu manda.
export DOTNET_TC_CallCountingDelayMs="${DOTNET_TC_CallCountingDelayMs:-0}"
cd "$(dirname "$0")/.."
[ -f LivingWorld.sln ] || { echo "LivingWorld.sln não existe — rode a Fase 0 do ROADMAP.md" >&2; exit 1; }

WATCH=0; QUICK=0; FILTER=""; MODE="fast"; PROJECT="unit"; HEAVY=0; NOBUILD=0; NOCENTURY=0; PART=""; LIST=""
while [ $# -gt 0 ]; do case "$1" in
  --watch) WATCH=1;;
  --filter) FILTER="${2:?--filter exige um padrão}"; shift;;
  --all) MODE="all";;
  --fast) QUICK=1;;
  --scenarios) MODE="scenarios";;
  --heavy) HEAVY=1;;
  --no-century) NOCENTURY=1;;
  --no-build) NOBUILD=1;;
  --part) PART="${2:?--part exige k/N}"; shift;;
  --list) LIST="${2:?--list exige um arquivo}"; shift;;
  --project) PROJECT="${2:?--project exige unit|integration|longrunning}"; shift;;
  *) echo "arg desconhecido: $1" >&2; exit 2;;
esac; shift; done

case "$FILTER" in @*) FILTER="$(cat "${FILTER#@}")";; esac

case "$PROJECT" in
  unit) PROJ=tests/LivingWorld.Tests.Unit;;
  integration) PROJ=tests/LivingWorld.Tests.Integration; [ "$MODE" = fast ] && MODE=all;;
  longrunning) PROJ=tests/LivingWorld.Tests.LongRunning; [ "$MODE" = fast ] && MODE=all;;
  *) echo "projeto desconhecido: $PROJECT" >&2; exit 2;;
esac

case "$MODE" in
  fast) TRAIT='Category!=Scenario';;
  scenarios) TRAIT='Category=Scenario';;
  all) TRAIT='';;
esac
# longrunning pula os testes de escala extrema, salvo com --heavy (ou --filter explícito de Heavy).
if [ "$PROJECT" = longrunning ] && [ "$HEAVY" = 0 ]; then
  if [ -n "$TRAIT" ]; then TRAIT="($TRAIT)&Category!=Heavy"; else TRAIT='Category!=Heavy'; fi
fi
# Medições sem asserção (`Category=Report`: MeasureHarness, BrainExperimentHarness) só rodam quando pedidas no --filter.
case "$FILTER" in *MeasureHarness*|*BrainExperiment*|*Report*) ;; *)
  if [ "$PROJECT" = longrunning ]; then
    if [ -n "$TRAIT" ]; then TRAIT="($TRAIT)&Category!=Report"; else TRAIT='Category!=Report'; fi
  fi;;
esac
if [ "$QUICK" = 1 ]; then
  if [ -n "$TRAIT" ]; then TRAIT="($TRAIT)&Speed!=Slow"; else TRAIT='Speed!=Slow'; fi
fi
if [ "$NOCENTURY" = 1 ]; then
  if [ -n "$TRAIT" ]; then TRAIT="($TRAIT)&Category!=Century"; else TRAIT='Category!=Century'; fi
fi
if [ -n "$TRAIT" ] && [ -n "$FILTER" ]; then COMBINED="($TRAIT)&($FILTER)"
elif [ -n "$TRAIT" ]; then COMBINED="$TRAIT"
else COMBINED="$FILTER"; fi

# #1329: a lista vem do próprio dll, com o mesmo filtro da corrida: teste novo entra nela sem ninguém registrar nada.
list_tests() { # list_tests <arquivo>
  [ "$NOBUILD" = 1 ] || dotnet build "$PROJ" -c Release --nologo >&2
  local out="$1"; command -v cygpath >/dev/null 2>&1 && out="$(cygpath -m "$1")"
  dotnet vstest "$PROJ/bin/Release/net10.0/$(basename "$PROJ").dll" --ListFullyQualifiedTests "--ListTestsTargetPath:$out" ${COMBINED:+"--TestCaseFilter:$COMBINED"} >&2
  [ -s "$1" ] || { echo "test: nenhum teste casa com o filtro '$COMBINED'" >&2; return 1; }
}
if [ -n "$LIST" ]; then list_tests "$LIST"; exit; fi
if [ -n "$PART" ]; then
  PARTDIR="$(mktemp -d)"; trap 'rm -rf "$PARTDIR"' EXIT
  list_tests "$PARTDIR/all"; NOBUILD=1
  sed -E 's/\.[^.]*$//' "$PARTDIR/all" | tr -d '\r' > "$PARTDIR/classes"
  python3 scripts/test-parts.py plan "$PARTDIR/classes" "tests/weights/$PROJECT$([ "$PROJECT-$MODE" != unit-scenarios ] || echo -scenarios).tsv" "$PART" > "$PARTDIR/mine"
  MINE="$(python3 scripts/test-parts.py filter "$PARTDIR/mine")"
  COMBINED="${COMBINED:+($COMBINED)&}($MINE)"
  list_tests "$PARTDIR/methods"
  export LW_TEST_TRX_DIR="${LW_TEST_TRX_DIR:-$PARTDIR/trx}"
  mkdir -p "$LW_TEST_TRX_DIR"; cp "$PARTDIR/all" "$LW_TEST_TRX_DIR/all-tests.txt" # a lista inteira, para a prova da união
fi

ARGS=(-c Release --nologo)
[ "$NOBUILD" = 1 ] && [ "$WATCH" = 0 ] && ARGS+=(--no-build)
if [ "${#COMBINED}" -gt 8000 ]; then # o Windows corta a linha de comando em 32 mil letras: filtro grande vai por arquivo
  SETTINGS="$(mktemp -d)"; trap 'rm -rf "$SETTINGS" ${PARTDIR:+"$PARTDIR"}' EXIT
  printf '<RunSettings><RunConfiguration><TestCaseFilter>%s</TestCaseFilter></RunConfiguration></RunSettings>' "$(printf '%s' "$COMBINED" | sed 's/&/\&amp;/g')" > "$SETTINGS/filter.runsettings"
  ARGS+=(--settings "$SETTINGS/filter.runsettings")
elif [ -n "$COMBINED" ]; then ARGS+=(--filter "$COMBINED"); fi
# LW_TEST_TRX_DIR: grava um .trx por suíte (duração de cada teste), para cronometrar o gate.
[ -n "${LW_TEST_TRX_DIR:-}" ] && ARGS+=(--logger "trx;LogFileName=$PROJECT-$MODE-$$.trx" --results-directory "$LW_TEST_TRX_DIR")
# #1361: na CI, um teste parado por 10 min cai com o nome no log; sem isto a parte inteira morria aos 30 min sem dizer em qual.
[ -n "$PART" ] && ARGS+=(--blame-hang --blame-hang-timeout "${LW_TEST_HANG:-10min}" --blame-hang-dump-type none)
if [ "$WATCH" = 1 ]; then
  exec dotnet watch --project "$PROJ" test "${ARGS[@]}"
fi
dotnet test "$PROJ" "${ARGS[@]}"
[ -z "$PART" ] || python3 scripts/test-parts.py ran "$PARTDIR/methods" "$LW_TEST_TRX_DIR"
