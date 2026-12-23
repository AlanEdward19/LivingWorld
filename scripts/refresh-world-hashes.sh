#!/usr/bin/env bash
# Atualização explícita dos goldens após mudança de comportamento registrada em ADR/AD.
set -euo pipefail
cd "$(dirname "$0")/.."
bash scripts/build.sh
python3 - <<'PY'
import json, re, subprocess
from pathlib import Path
worker = Path('src/LivingWorld.Workers/bin/Release/net10.0/LivingWorld.Workers.dll')
def hashes(seed, ticks):
    return subprocess.check_output(['dotnet', str(worker), 'hash', str(seed), str(ticks)], text=True, encoding='utf-8').strip().split(';')
p = Path('tests/golden/world-hashes.json')
entries = json.loads(p.read_text(encoding='utf-8'))
for entry in entries:
    assert entry['Scenario'] == 'default'
    entry['CanonicalHash'] = hashes(entry['Seed'], entry['Ticks'])[0]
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
    summary = json.loads(out.read_text(encoding='utf-8'))['summary']
new = summary['diversity']
print(f"diversidade: {base['Gate']['Index']} -> {new['index']}")
base['Gate'] = {'Index': new['index'], 'ByMetric': {k: new['byMetric'][k] for k in base['Gate']['ByMetric']}}
with open(p, 'w', encoding='utf-8', newline='\n') as fh: fh.write(json.dumps(base, indent=2) + '\n')

# #143: a vivacidade das pessoas. A vila padrão sai da mesma corrida da diversidade; a de referência roda à parte.
p = Path('tests/baselines/npc-liveliness.json')
live = json.loads(p.read_text(encoding='utf-8'))
for name, entry in live['Scenarios'].items():
    if name == base['Scenario'] and (entry['Years'], live['Seeds'], live['FirstSeed']) == (base['GateYears'], base['Seeds'], base['FirstSeed']):
        people = summary['individuals']
    else:
        with tempfile.TemporaryDirectory() as tmp:
            out = Path(tmp) / 'civ.json'
            subprocess.check_call(['dotnet', str(worker), 'civ-report', 'scenarios/' + name, str(live['FirstSeed']),
                                   str(live['Seeds']), str(entry['Years']), str(out)], stdout=subprocess.DEVNULL)
            people = json.loads(out.read_text(encoding='utf-8'))['summary']['individuals']
    entry['Metrics'] = {k: {'Median': v['median'], 'Min': v['min'], 'Max': v['max']} for k, v in people.items()}
with open(p, 'w', encoding='utf-8', newline='\n') as fh: fh.write(json.dumps(live, indent=2) + '\n')
PY
# As trocas de ação por dia (20 sementes) são gravadas pelo próprio teste.
LW_RECORD_ACTION_SWITCHES=1 bash scripts/test.sh --project longrunning --no-build --filter "FullyQualifiedName~Record_action_switches_baseline"
git --no-pager diff --stat -- tests/golden tests/baselines tests/LivingWorld.Tests.Unit/Performance/OptimizationEquivalenceTests.cs
echo "Regravado. Explique no PR por que o mundo mudou (rules/tests.md) e confira: bash scripts/world-baselines.sh --no-build"
