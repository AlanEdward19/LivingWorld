#!/usr/bin/env bash
# Eval gate: docs + build + lint + testes. Saída 0 = pode concluir. Uso: bash scripts/verify.sh [--lote|--full|--nightly] [--only <suíte>]
#   (padrão)   gate de rotina: Unit sem `Category=Scenario`, em paralelo com o lint dos .cs mudados na branch (lint.sh).
#              Em CI ou sem base no git, o lint é o da solution inteira, como nos outros modos.
#   --lote     --full sem `Category=Century` (os séculos de 20 seeds): gate de cada junção de fatias. O --full roda 1x por dia.
#   --full     Unit inteiro (rápidos + `Category=Scenario`) + Integration + LongRunning sem `Category=Heavy`.
#              Antes de fechar fase / abrir PR grande.
#   --nightly  --full + `Category=Heavy` (10 mil NPCs, 100x, sensor de 5 mil).
#   --only <suíte>  roda só uma suíte do modo (docs e build continuam): é o que cada job da matriz noturna da CI chama, um
#              runner por suíte (#521). Suítes: lint unit unit-scenarios chemistry integration longrunning
#              well-century century longrunning-performance heavy reference report heavy-timing. E a mind-century, que só roda pelo nome.
# Um build só (build.sh); os `dotnet test` rodam com --no-build. As suítes independentes rodam em paralelo, cada uma
# com o seu log; os testes `Category=Timing` (asserts e medidas de tempo de relógio) rodam depois, sozinhos na máquina. Qualquer suíte reprovada derruba o gate e tem o log impresso. Logs: $LW_VERIFY_LOGS (padrão: dir temporário).
# O cliente web foi aposentado do gate (migração para Godot): build/test/tipos TS não rodam mais aqui.
set -euo pipefail
cd "$(dirname "$0")"
MODE=""; ONLY=""
while [ $# -gt 0 ]; do case "$1" in
  --lote|--full|--nightly) MODE="$1";;
  --only) ONLY="${2:?--only exige o nome da suíte}"; shift;;
  *) echo "uso: verify.sh [--lote|--full|--nightly] [--only <suíte>]" >&2; exit 2;;
esac; shift; done
SUITES="lint unit"
[ -n "$MODE" ] && SUITES="$SUITES unit-scenarios chemistry integration longrunning well-century longrunning-performance"
[ -n "$MODE" ] && [ "$MODE" != "--lote" ] && SUITES="$SUITES century"
[ "$MODE" = "--nightly" ] && SUITES="$SUITES heavy reference report heavy-timing"
[ "$MODE" = "--nightly" ] && [ "$ONLY" = mind-century ] && SUITES="$SUITES mind-century" # só pelo nome: fora da agenda da noite
case " $SUITES " in *" ${ONLY:-lint} "*) ;; *) echo "verify: suíte '$ONLY' não existe em '${MODE:-padrão}' ($SUITES)" >&2; exit 2;; esac
# AD-167: coletor de servidor nas suítes do gate (um heap por núcleo, coleta em paralelo). Só o coletor muda, nunca o mundo
# (hashes e goldens iguais). Medido no --full: 17 min 44 s → 15 min 02 s, pico de ~6 GB de RSS somando os processos, sem swap.
# Perfil e medidas de custo (profile.sh, compare-simulation-cost.sh) seguem com o coletor padrão. Quem já definiu a variável manda.
export DOTNET_gcServer="${DOTNET_gcServer:-1}"
LOGS="${LW_VERIFY_LOGS:-$(mktemp -d "${TMPDIR:-/tmp}/lw-verify.XXXXXX")}"
mkdir -p "$LOGS"

bash check-docs.sh
bash test-find-godot.sh
bash test-client-stress.sh
bash test-client-open.sh # #546: o alvo da abertura é a parte do jogo, sobre a do projeto vazio (Godot falso)
bash test-test-affected.sh # #1329: a seleção local escolhe quem cita o que mudou, corta no orçamento e diz o que cortou
bash test-ci-parts.sh # #1329: a divisão da CI em partes, a prova de que não falta teste, o que cada mudança alcança e o veredito
bash test-close-issues.sh # o que o workflow close-issues.yml fecha, com um gh falso e um corpo de PR hostil
bash test-gameplay-reel.sh # #591: o roteiro da gravação de gameplay e o corte do AVI (sem Godot nem GPU)
bash test-package.sh
bash build.sh
bash test-python-utf8.sh # #581: todo Python dos scripts declara UTF-8 e escreve LF (sem PYTHONUTF8 no Windows)
bash test-incursion-pauses.sh # #691: o medidor da colisão de universos conta a última parada e não cala com erro do status
bash test-llm-benchmark.sh # #60: o benchmark da conta do jogador contra um servidor falso local (sem rede, sem credencial)

PIDS=(); NAMES=()
trap 'for p in "${PIDS[@]:-}"; do [ -n "$p" ] && pkill -P "$p" 2>/dev/null; kill "$p" 2>/dev/null; done' INT TERM
start() { # start <nome> <script> [args...]: roda em segundo plano, saída em $LOGS/<nome>.log (com --only, só a suíte pedida)
  local name="$1"; shift
  [ -n "$ONLY" ] && [ "$name" != "$ONLY" ] && return 0
  ( t=$SECONDS; bash "$@"; rc=$?; echo "verify-tempo: $name $((SECONDS - t))s"; exit $rc ) > "$LOGS/$name.log" 2>&1 &
  PIDS+=($!); NAMES+=("$name")
}
wait_all() { # espera todos; imprime o resumo de cada um e o log inteiro de quem reprovou
  local fail=0 i
  for i in "${!PIDS[@]}"; do
    if wait "${PIDS[$i]}"; then
      echo "verify: ${NAMES[$i]} OK ($(grep -E '^verify-tempo:' "$LOGS/${NAMES[$i]}.log" | tail -1 | cut -d' ' -f3)) $(grep -E '(Passed|Failed)!' "$LOGS/${NAMES[$i]}.log" | tail -1 | cut -c1-100)"
    else
      cat "$LOGS/${NAMES[$i]}.log" >&2
      echo "verify: ${NAMES[$i]} REPROVOU (log: $LOGS/${NAMES[$i]}.log)" >&2
      fail=1
    fi
  done
  PIDS=(); NAMES=()
  return $fail
}

# Fase quieta: só o que mede tempo de relógio (`Category=Timing`). O resto do namespace Performance (bytes, alocação,
# população, hash, harnesses sem assert de tempo) é determinístico e roda junto com as outras suítes.
PERF='Category=Timing'
NOT_PERF='Category!=Timing'
if [ -z "$MODE" ]; then
  start lint lint.sh
  start unit test.sh --no-build
  wait_all
else
  # O LongRunning é o mais longo: entra primeiro; Unit, Integration e lint enchem os núcleos em volta dele. #521: o século
  # (`Category=Century`, 20 seeds × 100 anos, ADR-0044) é o caminho crítico e vira suíte própria (na CI, um runner só para
  # ele); os outros leitores do século (SkillByAge, VillageSurvives seed 7) simulam o próprio mundo, como no --lote.
  # LW_PREWARM_SHARED_RUNS: o século começa no carregamento do assembly. Só nesta suíte: no LongRunning.Performance ele
  # competiria com os asserts de tempo.
  start longrunning test.sh --project longrunning --no-build --no-century --filter "$NOT_PERF&Baseline!=WellCentury" ${LW_SUITE_PART:+--part "$LW_SUITE_PART"} # #1393: 55 min num runner só
  # #583: 20 vilas com poço × 100 anos: um teste só, de um terço da suíte. Num runner lento o longrunning passava dos 60 min com ele
  start well-century test.sh --project longrunning --no-build --filter "Baseline=WellCentury"
  if [ "$MODE" != "--lote" ] && [ -n "${LW_CENTURY_SHARD:-}" ]; then
    # Na CI o século se divide em runners: LW_CENTURY_SHARD=k/n simula só as seeds do shard e grava em LW_CENTURY_DIR; o
    # job final (sem o shard, com LW_CENTURY_DIR) lê as 20 e roda os `Category=Century` (DefaultVillageCentury, AD-371).
    start century test.sh --project longrunning --no-build --filter "Category=CenturyShard"
  elif [ "$MODE" != "--lote" ]; then
    export LW_PREWARM_SHARED_RUNS=1
    # LW_CENTURY_PART=k/N roda só a parte k (na CI, uma por runner; a união das partes é conferida contra a lista inteira de testes).
    start century test.sh --project longrunning --no-build --filter "Category=Century" ${LW_CENTURY_PART:+--part "$LW_CENTURY_PART"}
    unset LW_PREWARM_SHARED_RUNS
  fi
  # #521: o Unit em duas suítes (as do gate e os `Category=Scenario`), cada uma num runner na noite da CI.
  start unit test.sh --no-build
  # #1329: até 45 min num runner; na CI, LW_SUITE_PART=k/N, só com --only, roda a parte k da suíte (cada parte confere que rodou a lista dela inteira).
  start unit-scenarios test.sh --scenarios --no-build --filter "Baseline!=ChemistrySeeds" ${LW_SUITE_PART:+--part "$LW_SUITE_PART"}
  start chemistry test.sh --scenarios --no-build --filter "Baseline=ChemistrySeeds" # #177: 120 vilas × 25 anos, um runner só para elas na noite
  start integration test.sh --project integration --no-build
  start lint lint.sh --full
  wait_all
  start longrunning-performance test.sh --project longrunning --no-build --filter "$PERF"
  wait_all
fi
if [ "$MODE" = "--nightly" ]; then
  start heavy test.sh --project longrunning --no-build --heavy --filter "Category=Heavy&Baseline!=Reference&Baseline!=MindCentury&$NOT_PERF"
  # #141: o cenário de referência (20 seeds × 300 anos) não cabe num runner. LW_REFERENCE_SHARD=k/n simula só as seeds do shard
  # e grava em LW_REFERENCE_DIR; sem o shard, o teste lê as 20 da pasta (ou simula todas aqui, se ela não existe).
  if [ -n "${LW_REFERENCE_SHARD:-}" ]; then
    start reference test.sh --project longrunning --no-build --filter "Category=ReferenceShard"
  else
    start reference test.sh --project longrunning --no-build --heavy --filter "Baseline=Reference"
  fi
  # #147, #148, #149: a vila com cada regra da mente por 100 anos, 20 seeds: num runner, needs 52 min, aspirations 33 e routine 52. LW_MIND_CENTURY=needs|aspirations|routine roda só
  # uma (na CI, um runner por regra). Os dez primeiros anos de quatro seeds ficam no `heavy`, toda noite.
  if [ "$ONLY" = mind-century ]; then
    case "${LW_MIND_CENTURY:-}" in
      "") RULE="";; needs) RULE="&FullyQualifiedName~NeedsCenturyTests";; aspirations) RULE="&FullyQualifiedName~AspirationsCenturyTests";;
      routine) RULE="&FullyQualifiedName~RoutineCenturyTests";; *) echo "verify: LW_MIND_CENTURY='$LW_MIND_CENTURY' não existe (needs, aspirations, routine)" >&2; exit 2;;
    esac
    start mind-century test.sh --project longrunning --no-build --heavy --filter "Baseline=MindCentury$RULE"
  fi
  start report test.sh --project longrunning --no-build --filter "Category=Report"
  wait_all
  # #521: os pesados que medem relógio (sensor de 5 mil, razão 10 mil/5 mil) na fase quieta, sem outro pesado ao lado.
  start heavy-timing test.sh --project longrunning --no-build --heavy --filter "Category=Heavy&$PERF"
  wait_all
fi
echo "verify: OK${ONLY:+ (só $ONLY)}"
