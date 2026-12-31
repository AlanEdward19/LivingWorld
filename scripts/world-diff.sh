#!/usr/bin/env bash
# "Mudei algo que não devia?" (#1329): o hash canônico dos mundos padrão daqui contra o da base, nas mesmas sementes. Informa, não reprova
# (quem reprova são as suítes). Uso: bash scripts/world-diff.sh [--base <ref>] [--jobs N] [--no-build]
#   --base  commit de comparação (padrão: merge-base com origin/main); --jobs  mundos ao mesmo tempo (padrão: núcleos, até 4)
# Mundos: a vila padrão (`hash`, sementes 42 e 43, 3.650 h) e cada época do menu e o default.json (`pack-hash`, com os pacotes que o
# cenário pede; 30 dias, ou 7 dias na cidade com pacotes e no sandbox, ~10x mais caros por hora). Cada lado usa o motor e os cenários dele.
# Os hashes da base ficam em artifacts/world-diff/<sha>.tsv desta cópia: só a primeira comparação compila a base.
# Saída: 0 com ou sem mudança; 1 se algum lado não deu para medir.
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"; BASE=""; JOBS="$(nproc 2>/dev/null || echo 4)"; [ "$JOBS" -le 4 ] || JOBS=4; BUILD=1
while [ $# -gt 0 ]; do case "$1" in
  --base) BASE="${2:?--base exige um commit}"; shift;;
  --jobs) JOBS="${2:?--jobs exige um número}"; shift;;
  --no-build) BUILD=0;;
  *) echo "uso: world-diff.sh [--base <ref>] [--jobs N] [--no-build]" >&2; exit 2;;
esac; shift; done
SHA="$(git rev-parse --verify "${BASE:-$(git merge-base HEAD origin/main)}^{commit}")"
T="$(mktemp -d "${TMPDIR:-/tmp}/lw-world.XXXXXX")"; trap 'rm -rf "$T"' EXIT
CACHE="artifacts/world-diff/$SHA.tsv"; mkdir -p artifacts/world-diff

build() { dotnet build "$1/src/LivingWorld.Workers" -c Release --nologo -v quiet >"$T/build.log" 2>&1 || { tail -20 "$T/build.log" >&2; echo "world-diff: $1 não compilou" >&2; exit 1; }; }
hashes() { # hashes <pasta do repositório> <saída>
  python3 - "$1" "$2" "$JOBS" <<'PY'
import json, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
root, out, jobs = Path(sys.argv[1]), sys.argv[2], int(sys.argv[3])
worker = root / "src/LivingWorld.Workers/bin/Release/net10.0/LivingWorld.Workers.dll"
runs = [(f"vila padrão, semente {seed}, 3650 h", ["hash", str(seed), "3650"]) for seed in (42, 43)]
for path in [root / "scenarios/default.json", *sorted((root / "scenarios/periods").glob("*.json"))]:
    packs = json.loads(path.read_text(encoding="utf-8-sig")).get("Packs", [])
    hours = 168 if packs or path.stem == "sandbox-casal" else 720
    runs.append((f"{path.stem}, {hours} h", ["pack-hash", str(path), str(hours), *(str(root / "scenarios/packs" / p / "pack.json") for p in packs)]))
def measure(run):
    done = subprocess.run(["dotnet", str(worker), *run[1]], capture_output=True, text=True, encoding="utf-8")
    if done.returncode != 0:
        raise SystemExit(f"world-diff: {run[0]}: {done.stderr.strip()[-400:]}")
    return done.stdout.strip().split(";")[0]
with ThreadPoolExecutor(jobs) as pool:
    found = list(pool.map(measure, sorted(runs, key=lambda r: r[1][-1] != "168")))
names = [r[0] for r in sorted(runs, key=lambda r: r[1][-1] != "168")]
with open(out, "w", encoding="utf-8", newline="\n") as fh:
    fh.writelines(f"{name}\t{value}\n" for name, value in sorted(zip(names, found)))
PY
}

[ "$BUILD" = 0 ] || build "$ROOT"
hashes "$ROOT" "$T/here.tsv"
if [ ! -s "$CACHE" ]; then
  mkdir "$T/base"; git archive "$SHA" src scenarios Directory.Build.props BannedSymbols.txt NuGet.config | tar -x -C "$T/base"
  build "$T/base"; hashes "$T/base" "$T/base.tsv"; mv "$T/base.tsv" "$CACHE"
fi
python3 - "$CACHE" "$T/here.tsv" "$SHA" <<'PY'
import sys
from pathlib import Path
sys.stdout.reconfigure(encoding="utf-8", newline="\n")
base, here = (dict(line.split("\t") for line in Path(p).read_text(encoding="utf-8").splitlines()) for p in sys.argv[1:3])
changed = [name for name in here if name in base and here[name] != base[name]]
new, gone = [n for n in here if n not in base], [n for n in base if n not in here]
print(f"world-diff: {len(changed)} de {len(here)} mundos mudaram contra {sys.argv[3][:10]}")
for title, names in (("mudou", changed), ("novo", new), ("não existe mais", gone)):
    for name in names:
        print(f"- {title}: {name}")
if not changed and not new and not gone:
    print("- Nenhum: nas horas medidas, a mudança não toca o mundo de ninguém.")
PY
