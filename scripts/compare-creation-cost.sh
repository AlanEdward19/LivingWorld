#!/usr/bin/env bash
# Compara 6000 NPCs. Uso: bash scripts/compare-creation-cost.sh <checkout-base> [diretório-saída]
# Os dois braços rodam ao mesmo tempo, 5 rodadas de 8 criações, para pegarem a mesma rajada da máquina (#162). O limite de +5% vale para
# os bytes alocados e para o menor tempo. Mesma versão nos dois braços, em 4 núcleos: um depois do outro o menor tempo deu de 0,94 a 1,13;
# ao mesmo tempo, 0,93 e 1,00 (mediana 0,95 e 1,04).
set -euo pipefail
cd "$(dirname "$0")/.."
BASE="${1:?informe o checkout base com o mesmo WorldCreationCostTests}"
CURRENT="$PWD"
OUT_DIR="${2:-$(mktemp -d)}"
mkdir -p "$OUT_DIR"
OUT_DIR="$(cd "$OUT_DIR" && pwd)"
for arm in "$BASE" "$CURRENT"; do (cd "$arm" && bash scripts/build.sh) >"$OUT_DIR/build.log" 2>&1; done
for round in 1 2 3 4 5; do
  for arm in before after; do
    TARGET="$CURRENT"
    [ "$arm" = before ] && TARGET="$BASE"
    (cd "$TARGET" && LW_CREATION_COST_SAMPLES=8 LW_CREATION_COST_OUT="$OUT_DIR/$arm-$round.txt" bash scripts/test.sh --project longrunning --no-build --filter WorldCreationCostTests) >"$OUT_DIR/$arm-$round.log" 2>&1 &
  done
  wait
done
python3 - "$OUT_DIR" <<'PY'
import json, statistics, sys
from pathlib import Path
out = Path(sys.argv[1])
result = {}
for arm in ['before', 'after']:
    lines = [file.read_text(encoding='utf-8').splitlines() for file in sorted(out.glob(f'{arm}-*.txt'))]
    if not lines or any(len(line) < 2 for line in lines):
        raise SystemExit(f'{arm}: sem a linha dos bytes alocados; o checkout precisa do mesmo WorldCreationCostTests')
    samples = [float(value) for line in lines for value in line[0].split(',')]
    allocated = [int(value) for line in lines for value in line[1].split(',')]
    result[arm] = {'samplesMs': samples, 'medianMs': statistics.median(samples), 'minMs': min(samples), 'medianBytes': statistics.median(allocated)}
result['medianTimeRatio'] = result['after']['medianMs'] / result['before']['medianMs']
result['timeRatio'] = result['after']['minMs'] / result['before']['minMs']
result['bytesRatio'] = result['after']['medianBytes'] / result['before']['medianBytes']
with open(out / 'comparison.json', 'w', encoding='utf-8', newline='\n') as fh: fh.write(json.dumps(result, indent=2) + '\n')
print(json.dumps(result))
if max(result['timeRatio'], result['bytesRatio']) > 1.05:
    raise SystemExit('criação excede o limite de +5% da issue #67')
PY
