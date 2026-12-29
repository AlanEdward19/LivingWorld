#!/usr/bin/env bash
# Só o que a sua mudança alcança, em 1,5 a 3 min (#1329). Não é o gate: quem roda tudo é o PR.
# Uso: bash scripts/test-affected.sh [--base <ref>] [--budget <s>] [--cores <N>] [--plan] [--no-world] [--no-client]
#   --base    contra o que comparar (padrão: merge-base com origin/main); conta também o que não está commitado
#   --budget  segundos de teste, sem o build (padrão 60; dividido com o cliente quando os dois mudaram)
#   --cores   núcleos que tudo aqui pode usar (padrão 4): vários agentes rodam ao mesmo tempo, cada um na cópia dele, sem trava
#   --plan    só mostra o que rodaria
# Faz: escolhe os testes (test-affected.py), compila o Unit, roda a escolha e, se src/ ou scenarios/ mudou, compara os hashes dos mundos
# padrão com os da base (world-diff.sh). Cliente só com GODOT_BIN. Lint, integração e suítes pesadas ficam para o PR, sempre.
# Saída: 0 nada do que rodou reprovou (o que ficou de fora é dito); 1 reprovou; 2 uso; 3 nada rodou, e isso não prova nada.
set -euo pipefail
cd "$(dirname "$0")/.."
BASE=""; BUDGET=60; CORES=4; PLAN=0; WORLD=1; CLIENT=1
while [ $# -gt 0 ]; do case "$1" in
  --base) BASE="${2:?--base exige um commit}"; shift;;
  --budget) BUDGET="${2:?--budget exige segundos}"; shift;;
  --cores) CORES="${2:?--cores exige um número}"; shift;;
  --plan) PLAN=1;;
  --no-world) WORLD=0;;
  --no-client) CLIENT=0;;
  *) echo "uso: test-affected.sh [--base <ref>] [--budget <s>] [--cores <N>] [--plan] [--no-world] [--no-client]" >&2; exit 2;;
esac; shift; done
case "$BUDGET$CORES" in *[!0-9]*) echo "test-affected: --budget e --cores são números inteiros" >&2; exit 2;; esac
[ "$BUDGET" -gt 0 ] && [ "$CORES" -gt 0 ] || { echo "test-affected: --budget e --cores são maiores que zero" >&2; exit 2; }
SHA="$(git rev-parse --verify "${BASE:-$(git merge-base HEAD origin/main)}^{commit}")"
T="$(mktemp -d "${TMPDIR:-/tmp}/lw-affected.XXXXXX")"; trap 'rm -rf "$T"' EXIT
START=$SECONDS; failed=""; ran=""; skipped=""; worlds=""

python3 scripts/test-affected.py "$SHA" "$BUDGET" "$T"
if [ "$PLAN" = 1 ]; then
  tr '|' '\n' < "$T/unit.filter" | sed -E 's/^\(?FullyQualifiedName~([^&)]*).*/  \1/'; tr ',' '\n' < "$T/client.files" | sed 's/^/  cliente /'; exit 0
fi

# O limite de núcleos vale para o build, o xUnit e as threads dos testes de várias sementes: todos perguntam ao runtime quantos há.
export DOTNET_PROCESSOR_COUNT="$CORES"
world=1; if git diff --quiet "$SHA" -- src scenarios Directory.Build.props NuGet.config && [ -z "$(git ls-files --others --exclude-standard src scenarios)" ]; then world=0; fi
if [ "$world" = 1 ] && [ "$WORLD" = 0 ]; then world=0; skipped="$skipped mundos (--no-world);"; fi
if [ -s "$T/client.files" ] && [ "$CLIENT" = 0 ]; then skipped="$skipped cliente (--no-client): $(cat "$T/client.files");"; fi
if [ -s "$T/unit.filter" ] || [ "$world" = 1 ]; then
  bash scripts/build.sh unit > "$T/build.log" 2>&1 || { grep -E 'error|warning' "$T/build.log" | sort -u | head -20; echo "test-affected: não compilou"; exit 1; }
  echo "test-affected: compilou em $((SECONDS - START)) s"
fi
if [ -s "$T/unit.filter" ]; then
  at=$SECONDS; ran="$ran Unit"
  LW_TEST_TRX_DIR="$T/trx" bash scripts/test.sh --no-build --filter "@$T/unit.filter" > "$T/unit.log" 2>&1 || failed="$failed Unit"
  # Filtro que não acha teste sai 0: sem nenhum caso no .trx, a escolha não rodou.
  grep -qs '<UnitTestResult ' "$T"/trx/*.trx || { failed="$failed Unit"; echo "test-affected: nenhum teste do Unit rodou"; }
  python3 scripts/test-affected.py ran "$T/unit.items" "$T/trx" || failed="$failed Unit(incompleto)"
  grep -aE '^ +Failed |^(Passed|Failed)! ' "$T/unit.log" || tail -20 "$T/unit.log"
  echo "test-affected: Unit em $((SECONDS - at)) s"
fi
if [ -s "$T/client.files" ] && [ "$CLIENT" = 1 ]; then
  if [ -x "${GODOT_BIN:-}" ]; then
    at=$SECONDS; ran="$ran cliente"
    bash scripts/client-test.sh --files "$(cat "$T/client.files")" > "$T/client.log" 2>&1 || failed="$failed cliente"
    grep -aE '^ *FAIL |SCRIPT ERROR|Parse Error' "$T/client.log" | head -20 || true
    echo "test-affected: cliente em $((SECONDS - at)) s"
  else
    echo "test-affected: cliente NÃO rodou: defina GODOT_BIN"; skipped="$skipped cliente (sem GODOT_BIN);"; tr ',' '\n' < "$T/client.files" | sed 's/^/?\tcliente /' >> "$T/left.txt"
  fi
fi
if [ "$world" = 1 ]; then
  at=$SECONDS; ran="$ran mundos"
  bash scripts/world-diff.sh --base "$SHA" --jobs "$CORES" --no-build | tee "$T/world.log" || failed="$failed mundos"
  worlds="$(sed -nE 's/^world-diff: (.* mundos mudaram).*/ \1;/p' "$T/world.log")"
  for kind in novo "não existe mais"; do n="$(grep -c "^- $kind:" "$T/world.log" || true)"; [ "$n" = 0 ] || worlds="$worlds $n $kind;"; done
  echo "test-affected: mundos em $((SECONDS - at)) s"
fi

left="$(wc -l < "$T/left.txt" | tr -d ' ')"
if [ "$left" -gt 0 ]; then
  mkdir -p artifacts; cp "$T/left.txt" artifacts/test-affected-left.txt
  echo "test-affected: ficaram para o PR $left grupos relacionados (artifacts/test-affected-left.txt), os primeiros:"
  head -8 "$T/left.txt" | sed 's/^/  /'
fi
[ -z "$skipped" ] || echo "test-affected: PULADO, e era preciso:$skipped"
if [ -n "$failed" ]; then echo "test-affected: REPROVOU:$failed;$worlds ($((SECONDS - START)) s)"; exit 1; fi
if [ -z "$ran" ]; then echo "test-affected: NADA RODOU: isto não prova nada"; exit 3; fi
echo "test-affected: rodou:$ran;$worlds sem reprovação, em $((SECONDS - START)) s. É uma amostra: o resto do Unit, o lint, a integração e as suítes pesadas rodam no PR."
