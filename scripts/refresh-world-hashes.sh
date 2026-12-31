#!/usr/bin/env bash
# Atualização explícita dos goldens após mudança de comportamento registrada em ADR/AD.
# Uso: bash scripts/refresh-world-hashes.sh [--rule-off] [--aceita-desvio "<motivo>"]
#   Compara antes a vivacidade das pessoas com a gravada (#143). Se a vila piorou ou ficou sem vida, sai 3 sem regravar nada: conserte o
#   mundo ou, se a piora é de propósito, repita com --aceita-desvio e o motivo, que fica gravado na régua.
#   `rule-off-hashes.json` prova que desligar uma regra opcional devolve o mundo de antes dela, então este script só o confere. O PR que
#   cria ou corrige a regra copia as entradas do `world-hashes.json` da `main`; `--rule-off` as regrava com o motor daqui e só serve ao
#   PR que muda o mundo por outra razão, com a regra já na `main`.
set -euo pipefail
cd "$(dirname "$0")/.."
RULE_OFF=0
ACCEPT="-"
while [ $# -gt 0 ]; do
  case "$1" in
    --rule-off) RULE_OFF=1; shift ;;
    --aceita-desvio) ACCEPT="${2:-}"; [ -n "${ACCEPT// /}" ] && [ "$ACCEPT" != "-" ] || { echo "--aceita-desvio pede o motivo" >&2; exit 2; }; shift 2 ;;
    *) echo "uso: refresh-world-hashes.sh [--rule-off] [--aceita-desvio \"<motivo>\"]" >&2; exit 2 ;;
  esac
done
export RULE_OFF ACCEPT
bash scripts/build.sh
python3 - <<'PY'
import json, os, re, subprocess, sys, tempfile
from pathlib import Path
worker = Path('src/LivingWorld.Workers/bin/Release/net10.0/LivingWorld.Workers.dll')
# As corridas de 20 sementes vêm primeiro: se a vivacidade piorou sem motivo aceito, nenhum golden muda.
# A vila padrão serve à diversidade (#583) e à vivacidade (#143) quando os números são os mesmos; os outros cenários rodam à parte.
diversity_path, live_path = Path('tests/baselines/civilization-diversity.json'), Path('tests/baselines/npc-liveliness.json')
base, live = (json.loads(p.read_text(encoding='utf-8')) for p in (diversity_path, live_path))
with tempfile.TemporaryDirectory() as tmp:
    reports = {}
    def report(scenario, first, seeds, years):
        key = (scenario, first, seeds, years)
        if key not in reports:
            reports[key] = Path(tmp) / f'civ-{len(reports)}.json'
            subprocess.check_call(['dotnet', str(worker), 'civ-report', 'scenarios/' + scenario, str(first), str(seeds), str(years),
                                   str(reports[key])], stdout=subprocess.DEVNULL)
        return reports[key]
    diversity = json.loads(report(base['Scenario'], base['FirstSeed'], base['Seeds'], base['GateYears']).read_text(encoding='utf-8'))['summary']['diversity']
    people = [str(report(name, live['FirstSeed'], live['Seeds'], entry['Years'])) for name, entry in live['Scenarios'].items()]
    code = subprocess.call(['dotnet', str(worker), 'liveliness-record', os.environ['ACCEPT'], *people])
    if code: sys.exit(code)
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
print(f"diversidade: {base['Gate']['Index']} -> {diversity['index']}")
base['Gate'] = {'Index': diversity['index'], 'ByMetric': {k: diversity['byMetric'][k] for k in base['Gate']['ByMetric']}}
with open(diversity_path, 'w', encoding='utf-8', newline='\n') as fh: fh.write(json.dumps(base, indent=2) + '\n')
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
