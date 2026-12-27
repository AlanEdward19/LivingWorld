#!/usr/bin/env bash
# Regrava a diversidade do cenário de referência (bloco `Reference.Diversity` de tests/baselines/civilization-diversity.json, #141) a
# partir das corridas de 20 seeds × 300 anos. Só quando o mundo muda de propósito, dizendo no PR por que mudou.
# Uso: bash scripts/refresh-reference.sh <pasta>   com os reference-seed-NN.json dos shards da noite (artefatos `reference-runs-*`) ou de
#      LW_REFERENCE_SHARD=0/1 LW_REFERENCE_DIR=<pasta> bash scripts/verify.sh --nightly --only reference   (~8 h de CPU)
set -euo pipefail
cd "$(dirname "$0")/.."
[ -d "${1:-}" ] || { sed -n 's/^# //p' "$0" >&2; exit 1; }
dir="$(cd "$1" && pwd)"; report=artifacts/civ-report-reference.json
run() { LW_REFERENCE_DIR="$dir" bash scripts/test.sh --project longrunning --no-build --heavy --filter "Baseline=Reference"; }
bash scripts/build.sh
rm -f "$report"
run >/dev/null 2>&1 || true # o teste grava o relatório antes de comparar com o número antigo
[ -f "$report" ] || { echo "refresh-reference: o relatório não saiu; rode o teste e leia o erro" >&2; run; exit 1; }
python3 - "$report" <<'PY'
import json, sys
from pathlib import Path
path = Path('tests/baselines/civilization-diversity.json')
base = json.loads(path.read_text(encoding='utf-8'))
found = json.loads(Path(sys.argv[1]).read_text(encoding='utf-8'))['summary']['diversity']
base['Reference']['Diversity'] = {'Index': found['index'], 'ByMetric': found['byMetric']}
path.write_text(json.dumps(base, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')
PY
run # propriedades (ninguém extinto, longevidade, moeda) e diversidade têm de passar agora: o script não aceita um mundo quebrado
git --no-pager diff --stat -- tests/baselines/civilization-diversity.json
