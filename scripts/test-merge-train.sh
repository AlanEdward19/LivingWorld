#!/usr/bin/env bash
# Testa scripts/merge-train.sh com git de verdade numa pasta temporária (origin local) e um `gh` falso (fake-gh-train.py): cada recusa,
# as pilhas, os conflitos, a regravação única, o limite que estoura, links no worktree, a culpada, o merge, o GitHub fora do ar e o corpo hostil.
# As ferramentas do mundo são falsas: o "mundo" é o hash de src/. Sem rede. Uso: bash scripts/test-merge-train.sh
set -uo pipefail
cd "$(dirname "$0")/.."
T="$(mktemp -d "${TMPDIR:-/tmp}/lw-trem.XXXXXX")"
trap 'rm -rf "$T"' EXIT
fails=0
ok() { if [ "$2" = "$3" ]; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1)); fi; }
has() { if grep -qF -- "$2" "$T/out"; then echo "ok   - $1"; else echo "FAIL - $1: falta [$2] em:"; sed 's/^/       /' "$T/out"; fails=$((fails + 1)); fi; }
hasnt() { if grep -qF -- "$2" "$T/out"; then echo "FAIL - $1: não devia ter [$2]"; fails=$((fails + 1)); else echo "ok   - $1"; fi; }

export GIT_CONFIG_GLOBAL="$T/gitconfig" GIT_CONFIG_NOSYSTEM=1 GITHUB_REPOSITORY=dono/repo LW_TRAIN_WAIT=0
unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE
git config --global user.name teste; git config --global user.email teste@example.invalid
git config --global init.defaultBranch main; git config --global core.autocrlf false; git config --global advice.detachedHead false
W="$T/w"; O="$T/origin.git"
git init -q --bare "$O"; git -C "$O" config uploadpack.allowAnySHA1InWant true
git init -q "$W"; git -C "$W" remote add origin "$O"
mkdir -p "$W/scripts" "$W/src" "$W/tests/golden" "$W/tests/baselines" "$W/tests/contracts" "$W/tests/LivingWorld.Tests.Unit/Performance"
cp scripts/merge-train.sh scripts/merge_train.py scripts/train_numbers.py scripts/close-issues-from-pr.sh "$W/scripts/"
cp scripts/fake-gh-train.py "$T/gh.py"
export LW_TRAIN_GH="$T/gh.py" LW_FAKE="$T"
command -v cygpath >/dev/null && LW_TRAIN_GH="$(cygpath -m "$T/gh.py")" LW_FAKE="$(cygpath -m "$T")"

cat > "$W/scripts/refresh-world-hashes.sh" <<'S'
#!/usr/bin/env bash
# falso: os números saem do conteúdo de src/, como os de verdade saem do motor
set -euo pipefail
cd "$(dirname "$0")/.."
echo "refresh $*" >> "$LW_FAKE/refreshes"
if grep -q ESTOURA src/*.txt; then echo "  Failed LivingWorld.Tests.Unit.Teto.Pessoas_cabem_no_teto [1 ms]"; exit 1; fi
python3 - "${1:-}" <<'PY'
import glob, hashlib, json, re, sys
src = "".join(open(p, encoding="utf-8").read() for p in sorted(glob.glob("src/*.txt")))
h = lambda s: hashlib.sha256((src + s).encode()).hexdigest()
def save(p, d):
    with open(p, "w", encoding="utf-8", newline="\n") as fh: fh.write(json.dumps(d, indent=2) + "\n")
def load(p): return json.load(open(p, encoding="utf-8"))
p = "tests/golden/world-hashes.json"; d = load(p)
for e in d: e["CanonicalHash"] = h(str(e["Seed"]))
save(p, d)
p = "tests/golden/rule-off-hashes.json"; d = load(p)
for e in d:
    if e["CanonicalHash"] != h(e["Without"]) and sys.argv[1] != "--rule-off": print("ATENÇÃO: sem " + e["Without"] + " não é o gravado")
    if sys.argv[1] == "--rule-off": e["CanonicalHash"] = h(e["Without"])
save(p, d)
p = "tests/baselines/civilization-diversity.json"; d = load(p); d["Gate"]["Index"] = int(h("g")[:6], 16); save(p, d)
p = "tests/LivingWorld.Tests.Unit/Performance/OptimizationEquivalenceTests.cs"; s = open(p, encoding="utf-8").read()
for n in "12": s = re.sub(r'\(%sUL, "\w+", "\w+"\)' % n, '(%sUL, "%s", "%s")' % (n, h(n), h("v" + n)), s)
with open(p, "w", encoding="utf-8", newline="\n") as fh: fh.write(s)
if "FOFOCA" in src: save("tests/baselines/world-without-gossip.json", {"1": 9})
if "LINK" in src:  # o que uma ferramenta deixaria no worktree: um link para uma pasta de outra pessoa
    import os
    target = os.path.join(os.environ["LW_FAKE"], "alvo")
    if os.name == "nt":
        import _winapi
        _winapi.CreateJunction(os.path.normpath(target), os.path.abspath("src/link"))
    else: os.symlink(target, "src/link")
PY
S
cat > "$T/base.py" <<'PY'
import json, os, sys
def save(p, d):
    with open(p, "w", encoding="utf-8", newline="\n") as fh: fh.write(d if isinstance(d, str) else json.dumps(d, indent=2) + "\n")
for n in "abcdefgh": save("src/%s.txt" % n, n + "\n")
save("tests/contracts/shape.pessoa.json", {"nome": "string"})
save("tests/golden/world-hashes.json", [{"Scenario": "x", "Seed": i, "Ticks": 9, "CanonicalHash": "0" * 64} for i in (1, 2)])
save("tests/golden/rule-off-hashes.json", [{"Without": "Marriage", "Seed": 1, "Ticks": 9, "CanonicalHash": "0" * 64}])
save("tests/baselines/civilization-diversity.json", {"Gate": {"Index": 0}, "Reference": {"Index": 1}})
save("tests/baselines/world-without-gossip.json", {"1": 1})
save("src/launchSettings.json", "\ufeff" + json.dumps({"porta": 5000}) + "\n")
save("tests/LivingWorld.Tests.Unit/Performance/OptimizationEquivalenceTests.cs",
     "class T\n" + "".join('    [InlineData(%dUL, "%s", "%s")]\n' % (n, "0" * 64, "0" * 64) for n in (1, 2)))
save("tests/LivingWorld.Tests.Unit/PocoTests.cs", "class PocoTests {}\n")
save("tests/baselines/scale-sensor.json", {"1000": {"BytesAllocPerTick": 5, "BytesPerAliveNpcPerYear": 6000}})
PY
cd "$W"; python3 "$T/base.py"
export REFRESHED=1
bash scripts/refresh-world-hashes.sh --rule-off >/dev/null
git add -A; git commit -qm base; git push -q origin main
BASE="$(git rev-parse HEAD)"
mkdir -p "$T/alvo"; echo precioso > "$T/alvo/arquivo"

# pr <n> <base> <comando>: um ramo com um commit, aberto como PR n no GitHub falso
pr() { git checkout -q -B "pr$1" "$2"; eval "$3"; git add -A; git commit -qm "trabalho da $1"; git push -q origin "+pr$1"; git checkout -q main; put "prs/$1" "${4:-}"; }
put() { mkdir -p "$(dirname "$T/$1")"; printf '%s' "$2" > "$T/$1"; }
at() { echo "$1:$(git rev-parse "pr$1")"; }
world() { echo "$2" >> "src/$1.txt"; bash scripts/refresh-world-hashes.sh --rule-off >/dev/null; }
reference() { sed -i "s/\"Index\": 1\$/\"Index\": $1/" tests/baselines/civilization-diversity.json; }
train() { : > "$T/refreshes"; : > "$T/writes"; bash scripts/merge-train.sh "$@" > "$T/out" 2>&1; }
count() { wc -l < "$T/$1" | tr -d ' '; }
branches() { git ls-remote origin 'refs/heads/train/*' | wc -l | tr -d ' '; }
in_train() { git -C "$O" show "train/$1:$2"; }
expected() { # os números que o conjunto pede: a regravação sobre a árvore do trem
  git worktree add -q --detach "$T/e" "$(git ls-remote origin "refs/heads/train/$1" | cut -f1)" 2>/dev/null || { git fetch -q origin "train/$1"; git worktree add -q --detach "$T/e" FETCH_HEAD; }
  (cd "$T/e" && bash scripts/refresh-world-hashes.sh --rule-off >/dev/null && git status --porcelain | wc -l | tr -d ' ')
  git worktree remove --force "$T/e"; }

pr 1 main 'world a um' 'Closes #50, #51 e #52. Refs #60'
pr 2 main 'world b dois' 'Refs #61'
pr 3 main 'reference 7'
pr 4 main 'echo outro >> src/a.txt'
pr 5 main 'reference 8'
put issues/50 open; put issues/51 closed; put issues/53 open; put issues/60 open; put issues/61 open; put issues/62 open

echo "# recusas"
OLD="$(at 2)"
pr 6 main 'echo x >> src/f.txt'; OLD6="$(at 6)"; pr 6 pr6 'echo y >> src/f.txt'
pr 7 main 'echo z >> src/g.txt'; put prs/7.draft 1
pr 8 main 'echo z >> src/g.txt'; put prs/8.base outro
pr 9 main 'echo z >> src/g.txt'; put prs/9.state closed
git branch -q velho6 "${OLD6#*:}"; pr 10 main 'git merge -q --no-ff --no-edit velho6; echo w >> src/h.txt' # recebeu a 6 por merge, sem o último commit dela
pr 11 pr6 'echo w >> src/h.txt'                                    # contém a 6 inteira
train "$OLD6" "$(at 7)" "$(at 8)" "$(at 9)" "$(at 10)"
ok "nada pode entrar: sai 1 e nada é escrito" "$?|$(count writes)|$(branches)" "1|0|0"
has "ponta que mudou" "recusada #6: mudou de ponta desde a aprovação"
has "rascunho" "recusada #7: está em rascunho"
has "outra base" "recusada #8: não aponta para a main"
has "fechada" "recusada #9: não está aberta"
has "contém outra PR com commits de fora" "recusada #10: carrega parte da #6"
pr 19 main 'echo v >> src/h.txt'; put "checks/$(git rev-parse pr19)/gate" failure; put "checks/$(git rev-parse pr19)/client" success
train --dry-run "$(at 19)" "$(at 11)"; ok "vermelha sozinha é recusada; sem CI só avisa" "$?" "3"
has "... a vermelha" "recusada #19: reprova sozinha em gate"; has "... a sem CI" "aviso: a #11 ainda não tem o verde de gate (ausente)"
train 1:abc; ok "sha curto é uso errado" "$?" "2"
train "$(at 1)" "$(at 1)"; ok "PR repetida é uso errado" "$?" "2"
train --no-refresh "$(at 1)"; ok "trem de verdade não pula a regravação" "$?|$(count writes)" "2|0"

echo "# pilhas, forks e trens velhos"
pr 30 main 'echo um >> src/g.txt'; pr 31 pr30 'echo cima >> src/h.txt'; put prs/31.base pr30; pr 32 pr31 'echo topo >> src/f.txt'; put prs/32.base pr31
pr 33 pr30 'echo irma >> src/e.txt'; pr 34 pr30 'echo de fora >> src/e.txt'; put prs/34.fork estranho/repo
put prs/99.ref train/velho; put prs/99 ''; git push -q origin pr33:refs/heads/train/velho
pr 30 pr30 'echo dois >> src/g.txt'
train --dry-run "$(at 30)"; ok "a de baixo da pilha entra depois de ganhar commit, apesar de trem velho e fork" "$?" "0"
has "ramo que saiu do outro, sem dizer a base: só avisa" "aviso: a #30 e a #33 têm commits em comum"
has "... também no corpo" "- a #30 e a #33 têm commits em comum"
hasnt "... e não fala da pilha declarada" "e a #31"; hasnt "... nem do topo dela" "e a #32"; hasnt "... nem do fork" "#34"; hasnt "... nem do trem velho" "#99"
git push -q origin :refs/heads/train/velho; rm "$T/prs/99" "$T/prs/99.ref"
pr 35 main 'echo dono >> src/d.txt'; D="$(git rev-parse pr35)"; pr 35 pr35 'echo briga >> src/a.txt'; pr 36 main 'echo briga2 >> src/a.txt'
git branch -q parte35 "$D"; pr 37 main 'git merge -q --no-ff --no-edit parte35; echo 37 >> src/c.txt'; pr 38 main 'echo 38 >> src/b.txt'
train --dry-run "$(at 36)" "$(at 35)" "$(at 37)" "$(at 38)"
ok "a que caiu na montagem leva junto quem carrega commit dela" "$?|$(grep '^no trem' "$T/out" | tr '\n' ' ')" "3|no trem #36 no trem #38 "
has "... e diz" "recusada #37: carrega parte da #35"
pr 39 pr36 'echo 39 >> src/b.txt' 'Closes #54'; put prs/39.base outro; put issues/54 open; pr 40 pr39 'echo 40 >> src/c.txt'
train --dry-run "$(at 40)"; hasnt "contida que aponta para outro ramo não tem as issues prometidas" "Closes #54"; has "... e avisa" "a #39 vem dentro de outra, mas aponta para outro ramo"

echo "# dry-run"
train --dry-run "$(at 1)" "$(at 2)" "$(at 11)"
ok "dry-run: sai 0 sem escrever no GitHub" "$?|$(count writes)|$(branches)" "0|0|0"
has "... mostra o corpo" "Closes #50"
has "... e a PR que veio inteira dentro de outra" '- #6 `'
GITHUB_REPOSITORY=Dono/Repo train --dry-run "$(at 11)"; has "... também com o nome do repositório em maiúsculas" '- #6 `'
put broken 'GET .*/issues/50'; train "$(at 1)"; ok "GitHub fora do ar ao ler a issue: para sem escrever" "$?|$(count writes)|$(branches)" "1|0|0"
has "... e diz o erro" "HTTP 502"; rm "$T/broken"
train --dry-run --no-refresh "$(at 1)" "$(at 2)"
ok "... --no-refresh não roda a regravação" "$?|$(count refreshes)" "0|0"; has "... e diz que faria" "faria agora: números do mundo"
ok "o worktree do trem é apagado" "$(git worktree list | wc -l | tr -d ' ')" "1"

echo "# números, código e a abertura"
train --name t1 "$(at 1)" "$(at 2)" "$(at 3)" "$(at 4)" "$(at 5)"
ok "conflito de número não tira ninguém; o de código tira só a PR dele" "$?|$(grep -c '^no trem' "$T/out")|$(count refreshes)" "3|3|1"
has "código: diz qual e com quem" "fora do trem #4: conflito com #1 em src/a.txt"
has "campo que a ferramenta não regrava é conflito de gente" "fora do trem #5: conflito com #1, #2, #3 em tests/baselines/civilization-diversity.json (campo que a regravação não refaz: Reference/Index)"
ok "a regravação é a do conjunto, com a regra desligada que as PRs regravaram" "$(cat "$T/refreshes")|$(expected t1)" "refresh --rule-off|0"
ok "o campo que só uma PR mudou fica" "$(in_train t1 tests/baselines/civilization-diversity.json | tail -4 | tr -dc 0-9)" "7"
ok "world-without-gossip fica como estava" "$(in_train t1 tests/baselines/world-without-gossip.json | tr -dc '0-9:')" "1:1"
ok "abriu uma PR só" "$(cat "$T/writes")" "POST repos/dono/repo/pulls"
ok "fecha só as issues abertas que os corpos fecham" "$(PR_BODY="$(cat "$T/prs/100")" bash scripts/close-issues-from-pr.sh --list | tr '\n' ' ')" "50 "
ok "o corpo lista os números e quais só existem no conjunto" "$(grep -c 'só no conjunto)' "$T/prs/100")" "8"
ok "só junções: cada PR é ancestral da ponta" "$(for n in 1 2 3; do git -C "$O" merge-base --is-ancestor "pr$n" train/t1 && echo sim; done | tr '\n' ' ')" "sim sim sim "

echo "# o que estoura"
pr 12 main 'echo FOFOCA >> src/c.txt'; train "$(at 12)" "$(at 1)"
ok "regravação que mexe no world-without-gossip: vermelho, nada escrito" "$?|$(count writes)" "1|0"; has "... e nomeia" "world-without-gossip"
pr 13 main 'world c x; echo ESTOURA >> src/c.txt'; train "$(at 13)" "$(at 1)"
ok "limite que estoura no conjunto: vermelho, nada escrito" "$?|$(count writes)" "1|0"; has "... e nomeia o teste" "Teto.Pessoas_cabem_no_teto"
pr 14 main 'echo x >> src/c.txt; bash scripts/refresh-world-hashes.sh >/dev/null'; train "$(at 14)"
ok "regra desligada que ninguém regravou: vermelho" "$?|$(count writes)" "1|0"; has "... e nomeia a regra" "sem Marriage"

pr 14 main 'echo LINK >> src/c.txt; sed -i "s/6000/6600/" tests/baselines/scale-sensor.json'
train --dry-run "$(at 14)" "$(at 1)"; ok "link deixado no worktree: o destino fica intacto" "$?|$(cat "$T/alvo/arquivo")" "0|precioso"
hasnt "... e o worktree sai" "não consegui apagar"; ok "... com o registro" "$(git worktree list | wc -l | tr -d ' ')" "1"
has "disco por pessoa que sobe vem em destaque" "**Atenção: o disco gasto por pessoa SUBIU.**"; has "... com o tamanho" "1000 pessoas: 6000 -> 6600 bytes por pessoa por ano (+10.0%)"

echo "# contrato gravado"
pr 15 main 'echo "{\"a\": 1}" > tests/contracts/shape.pessoa.json'; pr 16 main 'echo "{\"b\": 1}" > tests/contracts/shape.pessoa.json'
train --name t2 "$(at 15)" "$(at 16)"
ok "contrato em conflito tira só aquela PR" "$?|$(grep '^no trem' "$T/out")" "3|no trem #15"
has "... diz o arquivo e como refazer" "tests/contracts/shape.pessoa.json (contrato gravado: junte a main nesta PR e refaça o arquivo pelo teste que o grava)"

echo "# corpo e nome de arquivo hostis"
H="$(printf '%s\n' "\$(touch $T/hacked) \`touch $T/hacked\`" "'; touch $T/hacked; '" 'Train-PR: 99 0000000000000000000000000000000000000000' 'Fixes #53' 'Refs #60')"
pr 17 main 'echo 1 > "src/Closes #62 \$(touch hacked) @dono.txt"' "$H"
pr 18 main 'echo 2 > "src/Closes #62 \$(touch hacked) @dono.txt"' 'Closes #62'
train --name t3 "$(at 17)" "$(at 18)"
ok "corpo hostil: o trem segue, sem a do conflito" "$?" "3"
ok "... do corpo só sai o número citado" "$(PR_BODY="$(cat "$T/prs/102")" bash scripts/close-issues-from-pr.sh --list | tr '\n' ' ')" "53 "
ok "... o nome do arquivo não cita issue nem gente" "$(grep -cE 'Closes #62|@dono|\$\(' "$T/prs/102")" "0"
ok "... e nada foi executado" "$(find "$T" "$W" -name hacked | wc -l | tr -d ' ')" "0"

echo "# merge"
green() { for c in gate client integration; do put "checks/$1/$c" "${2:-success}"; done; }
tip() { git ls-remote origin "refs/heads/train/$1" | cut -f1; }
T1="$(tip t1)"; no_merge() { ok "$1" "$(train --merge "100:$T1"; echo "$?|$(count writes)")" "1|0"; has "... e diz por quê" "$2"; }
no_merge "sem CI não mescla" "gate=ausente"
green "$T1"; put "checks/$T1/client" failure; no_merge "um check vermelho não mescla" "client=failure"
put "checks/$T1/client" success; put "checks/$T1/integration" in_progress; no_merge "check rodando não mescla" "integration=in_progress"
green "$T1"
ok "sha que não é a ponta não mescla" "$(train --merge "100:$BASE"; echo "$?|$(count writes)")" "1|0"
git push -q origin "+pr1~1:refs/heads/pr2"; no_merge "ponta de uma contida diferente da aprovada não mescla" "ponta diferente da aprovada: #2"
git push -q origin "+pr2"
# commits que se dizem do trem e não são: código com a marca da regravação, e uma junção com código a mais
fake() { git fetch -q origin train/t1; git checkout -q --detach FETCH_HEAD; eval "$1"; git push -q origin "+HEAD:refs/heads/train/t1"; git checkout -q main; green "$(tip t1)"
  train --merge "100:$(tip t1)" --dry-run; }
fake 'echo porta >> src/h.txt; git commit -qam "Trem: regrava

Train-Refresh: sim"'
ok "código com a marca da regravação não mescla" "$?" "1"; has "... e nomeia" "depois da regravação"
git push -q origin "+$T1:refs/heads/train/t1"
fake 'git reset -q --hard HEAD~1; echo porta >> src/h.txt; git commit -qam "Trem: regrava

Train-Refresh: sim"'
ok "regravação que mexe em código não mescla" "$?" "1"; has "... e nomeia" "src/h.txt (o arquivo)"
git push -q origin "+$T1:refs/heads/train/t1"
fake 'git reset -q --hard HEAD~1; echo porta >> src/h.txt; git commit -qa --amend --no-edit'
ok "junção com código a mais não mescla" "$?" "1"; has "... e nomeia" "muda o que o trem não regrava: src/h.txt"
git push -q origin "+$T1:refs/heads/train/t1"
fake 'sed -i s/5000/6666/ src/launchSettings.json; git commit -qa --amend --no-edit'
ok "regravação que mexe em JSON com BOM fora da tabela não mescla" "$?" "1"; has "... e nomeia" "src/launchSettings.json (o arquivo)"
ok "arquivo da tabela com JSON ilegível também não passa" "$(cd scripts && python3 -B -c 'import train_numbers as n
print(len(n.outside("tests/baselines/action-switches.json", "\ufeff{}", "\ufeff{\"1\": 2}")))')" "1"
git push -q origin "+$T1:refs/heads/train/t1"
train --merge "100:$T1" --dry-run; ok "--merge --dry-run só confere" "$?|$(count writes)" "0|0"
git fetch -q origin train/t2; git checkout -q --detach FETCH_HEAD; git commit -q --allow-empty -m 'Train-Refresh: não'; git push -q origin HEAD:refs/heads/train/t2; git checkout -q main
green "$(tip t2)"; train --merge "101:$(tip t2)"; ok "commit de fora no ramo do trem não mescla" "$?|$(count writes)" "1|0"; has "... e diz" "não é do trem"
put noclose 1; train --merge "100:$T1"; ok "mescla, mas a issue que não fechou é acusada" "$?|$(cat "$T/writes")" "4|PUT repos/dono/repo/pulls/100/merge"
has "... pelo número" "ainda está aberto: issue #50"
T3="$(tip t3)"; green "$T3"; train --merge "102:$T3"; ok "a main andou: não mescla" "$?|$(count writes)" "1|0"; has "... e diz" "a main andou"
rm "$T/noclose"; train --name t4 "$(at 17)"; green "$(tip t4)"; train --merge "103:$(tip t4)"
ok "merge limpo: PRs mescladas e issues fechadas" "$?|$(cat "$T/issues/53")" "0|closed"; has "... conferido" "conferido: as PRs contidas"
again() { git fetch -q origin main; git reset -q --hard origin/main; put issues/55 open; pr "$1" main "echo $1 >> src/h.txt" 'Closes #55'; train --name "m$1" "$(at "$1")"
  G="$(sed -n 's/^trem aberto: #\([0-9]*\) .*/\1/p' "$T/out"):$(tip "m$1")"; green "${G#*:}"; }
again 41; put broken-after 'issues/55'; train --merge "$G"; ok "não deu para ler a issue depois do merge: não diz que fechou" "$?" "4"
has "... diz que não sabe" "não sei se fechou (o GitHub não respondeu): issue #55"; rm "$T/broken-after"
again 42; put lost 1; train --merge "$G"; ok "resposta do merge perdida: relê e confere" "$?" "0"; has "... " "conferido: as PRs contidas"; rm "$T/lost"
again 43; put broken 'PUT '; train --merge "$G"; ok "merge sem resposta e sem prova: não sei" "$?" "4"; has "... e diz" "NÃO SEI se o trem entrou na main"; rm "$T/broken"
again 46; put cut 1; train --merge "$G"; ok "resposta do merge cortada: não sei" "$?" "4"; has "... e diz" "NÃO SEI se o trem entrou na main"; rm "$T/cut"
again 44; put race 1; train --merge "$G"; ok "a main andou no instante do merge: alerta" "$?" "4"; has "... e diz" "ALERTA: a main tinha andado"; rm "$T/race"
put broken 'POST '; again 45; has "a PR do trem não abriu: diz o que fazer com o ramo" "git push origin --delete train/m45"; rm "$T/broken"

echo "# culpada"
git fetch -q origin main; git reset -q --hard origin/main
red() { cp "$T/out" "$T/opened"; N="$(sed -n 's/^trem aberto: #\([0-9]*\) .*/\1/p' "$T/out")"; put "checks/$(tip "$1")/$2" failure; put "logs/$(tip "$1")/$2" "$3"; }
LOG='2026-12-27T12:13:05.7797948Z   Failed LivingWorld.Tests.Unit.PocoTests.O_poco_tem_agua(seed: 1) [2 s]'
pr 20 main 'echo 20 >> src/c.txt'; pr 21 main 'echo // >> tests/LivingWorld.Tests.Unit/PocoTests.cs'; 
pr 24 main 'echo METADE1 >> src/f.txt'; pr 25 main 'echo METADE2 >> src/g.txt'
train --name c1 "$(at 20)" "$(at 21)" "$(at 24)"; red c1 gate "$LOG"
train --blame "$N:$(tip c1)"
ok "pelo nome da falha, sem escrever nada" "$?|$(count writes)" "0|0"
has "... é a que mexe no teste, como suspeita" "SUSPEITA #21: é a única que mexe em tests/LivingWorld.Tests.Unit/PocoTests.cs"
has "... e o que pode seguir, pronto para colar" "merge-train.sh $(at 20) $(at 24)"
C20="$(git rev-parse pr20)"; put "checks/$C20/gate" failure; put "logs/$C20/gate" "$LOG"; BL="$(sed -n 's/^trem aberto: #\([0-9]*\) .*/\1/p' "$T/opened")"
train --blame "$BL:$(tip c1)"; has "quem sozinha já reprova no mesmo teste é a culpada" "CULPADA #20: sozinha já reprova em LivingWorld.Tests.Unit.PocoTests.O_poco_tem_agua"
rm -r "$T/checks/$C20"
pr 26 pr20 'echo 26 >> src/e.txt'
train --name c2 "$(at 20)" "$(at 26)" "$(at 24)" "$(at 25)"; red c2 gate "outro erro qualquer"
put "checks/$C20/gate" failure; put "logs/$C20/gate" "$LOG"; train --blame "$N:$(tip c2)"
has "só o nome do check coincide: é suspeita" "SUSPEITA #20: sozinha também reprova em gate, mas só o nome do check coincide"
hasnt "... e não culpada" "CULPADA"; has "... tira junto a que a traz dentro" "a trazem dentro: #26"
rm -r "$T/checks/$C20"; train --blame "$N:$(tip c2)"
ok "nome que não aponta ninguém: não culpa, propõe as metades" "$?|$(count writes)" "1|0"
has "... com o comando de cada uma" "merge-train.sh $(at 24) $(at 25)"; hasnt "... sem nome" "CULPADA"

if [ "$fails" = 0 ]; then echo "test-merge-train: OK"; else echo "test-merge-train: $fails falha(s)" >&2; fi
exit $((fails > 0))
