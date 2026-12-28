#!/usr/bin/env bash
# Uso: bash scripts/compare-simulation-cost.sh <checkout-base> [diretório-saída]
# LW_AFTER_ENV="VAR=1 ..." vale só no braço novo (ex.: a mesma árvore com e sem uma flag, AD-142); o resto do ambiente
# (LW_MEASURE_POP, LW_MEASURE_SCALE_ONLY) vale nos dois.
# #158 (AD-186): mede em regime (contagem de chamadas do JIT sem atraso nos dois braços) e grava o modo do JIT junto do número: com o atraso
# padrão, a primeira chamada tardia de um caminho novo aparecia como +3% a +5% de CPU sem custo de verdade.
set -euo pipefail
export DOTNET_TC_CallCountingDelayMs="${DOTNET_TC_CallCountingDelayMs-0}"
cd "$(dirname "$0")/.."
BASE="${1:?informe checkout base}"
CURRENT="$PWD"
OUT_DIR="${2:-$(mktemp -d)}"
mkdir -p "$OUT_DIR"
OUT_DIR="$(cd "$OUT_DIR" && pwd)"
for round in 1 2 3; do
  for arm in before after; do
    TARGET="$CURRENT"
    [ "$arm" = before ] && TARGET="$BASE"
    EXTRA=""
    [ "$arm" = after ] && EXTRA="${LW_AFTER_ENV:-}"
    # shellcheck disable=SC2086
    (cd "$TARGET" && env $EXTRA LW_MEASURE_OUT="$OUT_DIR/$arm-$round.txt" bash scripts/test.sh --project longrunning --filter MeasureHarness) >"$OUT_DIR/$arm-$round.log" 2>&1
  done
done
python3 - "$OUT_DIR" <<'PYCODE'
import json, os, re, statistics, sys
from pathlib import Path
out = Path(sys.argv[1])
result = {}
for arm in ['before', 'after']:
    samples = [tuple(float(v.replace(',', '.')) for v in re.search(r'microsPerNpcTick=([\d.,]+) allocPerTick=([\d.,]+)', f.read_text(encoding='utf-8')).groups()) for f in sorted(out.glob(f'{arm}-*.txt'))]
    result[arm] = {'samples': samples, 'micros': statistics.median(s[0] for s in samples), 'allocated': statistics.median(s[1] for s in samples)}
result['jit'] = {v: os.environ.get(v, 'padrão') for v in ('DOTNET_TieredCompilation', 'DOTNET_TC_CallCountingDelayMs')}
result['cpuRatio'] = result['after']['micros'] / result['before']['micros']
result['allocationRatio'] = result['after']['allocated'] / result['before']['allocated']
with open(out / 'comparison.json', 'w', encoding='utf-8', newline='\n') as fh: fh.write(json.dumps(result, indent=2) + '\n')
print(json.dumps(result))
if result['cpuRatio'] > 1.03 or result['allocationRatio'] > 1.02:
    raise SystemExit('regressão acima de +3% CPU ou +2% alocação')
PYCODE
