#!/usr/bin/env bash
# Atualização explícita dos goldens após mudança de comportamento registrada em ADR/AD. Uso: refresh-world-hashes.sh [--rule-off]
# `rule-off-hashes.json` prova que desligar uma regra opcional devolve o mundo de antes dela, então este script só o confere. O PR que
# cria ou corrige a regra copia as entradas do `world-hashes.json` da `main`; `--rule-off` as regrava com o motor daqui e só serve ao
# PR que muda o mundo por outra razão, com a regra já na `main`.
set -euo pipefail
cd "$(dirname "$0")/.."
RULE_OFF=0
case "${1:-}" in "") ;; --rule-off) RULE_OFF=1;; *) echo "uso: refresh-world-hashes.sh [--rule-off]" >&2; exit 2;; esac
export RULE_OFF
bash scripts/build.sh
python3 - <<'PY'
import json, os, re, subprocess
from pathlib import Path
worker = Path('src/LivingWorld.Workers/bin/Release/net10.0/LivingWorld.Workers.dll')
def hashes(seed, ticks, scene='default'):
    return subprocess.check_output(['dotnet', str(worker), 'hash', str(seed), str(ticks), scene], text=True, encoding='utf-8').strip().split(';')
p = Path('tests/golden/world-hashes.json')
entries = json.loads(p.read_text(encoding='utf-8'))
for entry in entries:
    entry['CanonicalHash'] = hashes(entry['Seed'], entry['Ticks'], entry['Scenario'])[0]
with open(p, 'w', encoding='utf-8', newline='\n') as fh: fh.write(json.dumps(entries, indent=2) + '\n')
# O mundo com uma regra opcional desligada: só muda quando a mudança não é dessa regra.
p = Path('tests/golden/rule-off-hashes.json')
entries = json.loads(p.read_text(encoding='utf-8'))
for entry in entries:
    found = hashes(entry['Seed'], entry['Ticks'], entry['Without'])[0]
    if found != entry['CanonicalHash'] and os.environ['RULE_OFF'] == '0':
        print(f"ATENÇÃO: sem {entry['Without']}, seed {entry['Seed']} × {entry['Ticks']} h não é o gravado (ver o cabeçalho deste script).")
    entry['CanonicalHash'] = found
if os.environ['RULE_OFF'] == '1':
    with open(p, 'w', encoding='utf-8', newline='\n') as fh: fh.write(json.dumps(entries, indent=2) + '\n')
p = Path('tests/LivingWorld.Tests.Unit/Performance/OptimizationEquivalenceTests.cs')
s = p.read_text(encoding='utf-8')
for seed in [1, 2]:
    canonical, volatile = hashes(seed, 90 * 24)
    s, count = re.subn(r'\[InlineData\(' + str(seed) + r'UL, "[a-f0-9]{64}", "[a-f0-9]{64}"\)\]',
                      f'[InlineData({seed}UL, "{canonical}", "{volatile}")]', s)
    assert count == 1
with open(p, 'w', encoding='utf-8', newline='\n') as fh: fh.write(s)
print('Goldens e dois pins de 90 dias atualizados explicitamente.')

# #583: a diversidade das 20 sementes do default.json, que os hashes acima (vila de código) não veem mudar.
import tempfile
p = Path('tests/baselines/civilization-diversity.json')
base = json.loads(p.read_text(encoding='utf-8'))
with tempfile.TemporaryDirectory() as tmp:
    out = Path(tmp) / 'civ.json'
    subprocess.check_call(['dotnet', str(worker), 'civ-report', 'scenarios/' + base['Scenario'], str(base['FirstSeed']),
                           str(base['Seeds']), str(base['GateYears']), str(out)])
    new = json.loads(out.read_text(encoding='utf-8'))['summary']['diversity']
print(f"diversidade: {base['Gate']['Index']} -> {new['index']}")
base['Gate'] = {'Index': new['index'], 'ByMetric': {k: new['byMetric'][k] for k in base['Gate']['ByMetric']}}
with open(p, 'w', encoding='utf-8', newline='\n') as fh: fh.write(json.dumps(base, indent=2) + '\n')
PY
# As trocas de ação por dia (20 sementes) são gravadas pelo próprio teste.
LW_RECORD_ACTION_SWITCHES=1 bash scripts/test.sh --project longrunning --no-build --filter "FullyQualifiedName~Record_action_switches_baseline"
# A taxa de colapso da história também: um evento novo de rotina já a muda.
LW_RECORD_HISTORY_COLLAPSE=1 bash scripts/test.sh --scenarios --no-build --filter "FullyQualifiedName~Record_history_collapse_when_explicitly_requested"
# Vínculos e lembranças da vila padrão (20 sementes, 10 anos, uma corrida só para os dois; ~2 min).
LW_RECORD_VILLAGE_DECADE=1 bash scripts/test.sh --scenarios --no-build --filter "FullyQualifiedName~Record_village_decade"
# Bytes gravados por pessoa a 1.000 e a 5.000 (só o disco; tempo e alocação do sensor ficam como estão).
LW_RECORD_SCALE_STORAGE=1 bash scripts/test.sh --project longrunning --no-build --filter "FullyQualifiedName~Record_scale_storage_baseline_when_explicitly_requested"
git --no-pager diff --stat -- tests/golden tests/baselines tests/LivingWorld.Tests.Unit/Performance/OptimizationEquivalenceTests.cs
echo "Regravado. Explique no PR por que o mundo mudou (rules/tests.md) e confira: bash scripts/world-baselines.sh --no-build"
