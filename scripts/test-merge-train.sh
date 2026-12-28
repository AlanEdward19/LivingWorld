#!/usr/bin/env bash
# Testa scripts/merge-train.sh com git de verdade numa pasta temporária (origin local) e um `gh` falso (fake-gh-train.py): cada recusa,
# o conflito de número, de contrato e de código, a regravação única, o limite que estoura, a culpada, o merge e o corpo hostil.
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
mkdir -p "$W/scripts" "$W/src" "$W/tests/golden" "$W/tests/baselines" "$W/tests/contracts" "$W/tests/LivingWorld.Tests.Unit/Performance" "$W/tests/LivingWorld.Tests.Integration"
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
PY
S
cat > "$W/scripts/test.sh" <<'S'
#!/usr/bin/env bash
# falso: regrava o contrato, ou reprova conforme o que há em src/ (RUIM sozinho; METADE1 com METADE2)
cd "$(dirname "$0")/.."
echo "test $*" >> "$LW_FAKE/tests"
if [ "${LW_RECORD_CONTRACT:-}" = 1 ]; then sort src/campos.txt | tr '\n' ' ' > tests/contracts/shape.pessoa.json; exit 0; fi
grep -q RUIM src/*.txt && exit 1
grep -q METADE1 src/*.txt && grep -q METADE2 src/*.txt && exit 1
exit 0
S
cat > "$T/base.py" <<'PY'
import json, os, sys
def save(p, d):
    with open(p, "w", encoding="utf-8", newline="\n") as fh: fh.write(d if isinstance(d, str) else json.dumps(d, indent=2) + "\n")
for n in "abcdefgh": save("src/%s.txt" % n, n + "\n")
save("src/campos.txt", "".join("campo%d\n" % i for i in range(1, 10)))
save("tests/golden/world-hashes.json", [{"Scenario": "x", "Seed": i, "Ticks": 9, "CanonicalHash": "0" * 64} for i in (1, 2)])
save("tests/golden/rule-off-hashes.json", [{"Without": "Marriage", "Seed": 1, "Ticks": 9, "CanonicalHash": "0" * 64}])
save("tests/baselines/civilization-diversity.json", {"Gate": {"Index": 0}, "Reference": {"Index": 1}})
save("tests/baselines/world-without-gossip.json", {"1": 1})
save("tests/LivingWorld.Tests.Unit/Performance/OptimizationEquivalenceTests.cs",
     "class T\n" + "".join('    [InlineData(%dUL, "%s", "%s")]\n' % (n, "0" * 64, "0" * 64) for n in (1, 2)))
save("tests/LivingWorld.Tests.Unit/PocoTests.cs", "class PocoTests {}\n")
save("tests/LivingWorld.Tests.Integration/PessoaContractTests.cs", "// shape.pessoa.json\n")
PY
cd "$W"; python3 "$T/base.py"
export REFRESHED=1
bash scripts/refresh-world-hashes.sh --rule-off >/dev/null; LW_RECORD_CONTRACT=1 bash scripts/test.sh
git add -A; git commit -qm base; git push -q origin main
BASE="$(git rev-parse HEAD)"

# pr <n> <base> <comando>: um ramo com um commit, aberto como PR n no GitHub falso
pr() { git checkout -q -B "pr$1" "$2"; eval "$3"; git add -A; git commit -qm "trabalho da $1"; git push -q origin "+pr$1"; git checkout -q main; put "prs/$1" "${4:-}"; }
put() { mkdir -p "$(dirname "$T/$1")"; printf '%s' "$2" > "$T/$1"; }
at() { echo "$1:$(git rev-parse "pr$1")"; }
world() { echo "$2" >> "src/$1.txt"; bash scripts/refresh-world-hashes.sh --rule-off >/dev/null; }
reference() { sed -i "s/\"Index\": 1\$/\"Index\": $1/" tests/baselines/civilization-diversity.json; }
train() { : > "$T/refreshes"; : > "$T/tests"; : > "$T/writes"; bash scripts/merge-train.sh "$@" > "$T/out" 2>&1; }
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
git branch -q velho6 "${OLD6#*:}"; pr 10 velho6 'echo w >> src/h.txt' # contém a 6 sem o último commit dela
pr 11 pr6 'echo w >> src/h.txt'                                    # contém a 6 inteira
train "$OLD6" "$(at 7)" "$(at 8)" "$(at 9)" "$(at 10)"
ok "nada pode entrar: sai 1 e nada é escrito" "$?|$(count writes)|$(branches)" "1|0|0"
has "ponta que mudou" "recusada #6: mudou de ponta desde a aprovação"
has "rascunho" "recusada #7: está em rascunho"
has "outra base" "recusada #8: não aponta para a main"
has "fechada" "recusada #9: não está aberta"
has "contém outra PR com commits de fora" "recusada #10: contém parte da #6"
train 1:abc; ok "sha curto é uso errado" "$?" "2"
train "$(at 1)" "$(at 1)"; ok "PR repetida é uso errado" "$?" "2"
train --no-refresh "$(at 1)"; ok "trem de verdade não pula a regravação" "$?|$(count writes)" "2|0"

echo "# dry-run"
train --dry-run "$(at 1)" "$(at 2)" "$(at 11)"
ok "dry-run: sai 0 sem escrever no GitHub" "$?|$(count writes)|$(branches)" "0|0|0"
has "... mostra o corpo" "Closes #50"
has "... e a PR que veio inteira dentro de outra" '- #6 `'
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

echo "# contrato gravado"
contract() { sed -i "$1" src/campos.txt; LW_RECORD_CONTRACT=1 bash scripts/test.sh; }
pr 15 main 'contract "1a\\campoA"'; pr 16 main 'contract "8a\\campoB"'
train --name t2 "$(at 15)" "$(at 16)"
ok "contrato em conflito é refeito pelo teste que o grava" "$?|$(in_train t2 tests/contracts/shape.pessoa.json | tr ' ' '\n' | grep -c 'campo[AB]')" "0|2"
ok "... só pelo teste dele" "$(cat "$T/tests")" "test --project integration --all --filter FullyQualifiedName~.PessoaContractTests."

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
train --merge "100:$T1" --dry-run; ok "--merge --dry-run só confere" "$?|$(count writes)" "0|0"
git fetch -q origin train/t2; git checkout -q --detach FETCH_HEAD; git commit -q --allow-empty -m 'Train-Refresh: não'; git push -q origin HEAD:refs/heads/train/t2; git checkout -q main
green "$(tip t2)"; train --merge "101:$(tip t2)"; ok "commit de fora no ramo do trem não mescla" "$?|$(count writes)" "1|0"; has "... e diz" "não é do trem"
put noclose 1; train --merge "100:$T1"; ok "mescla, mas a issue que não fechou é acusada" "$?|$(cat "$T/writes")" "1|PUT repos/dono/repo/pulls/100/merge"
has "... pelo número" "ainda está aberto: issue #50"
T3="$(tip t3)"; green "$T3"; train --merge "102:$T3"; ok "a main andou: não mescla" "$?|$(count writes)" "1|0"; has "... e diz" "a main andou"
rm "$T/noclose"; train --name t4 "$(at 17)"; green "$(tip t4)"; train --merge "103:$(tip t4)"
ok "merge limpo: PRs mescladas e issues fechadas" "$?|$(cat "$T/issues/53")" "0|closed"; has "... conferido" "conferido: as PRs contidas"

echo "# culpada"
git fetch -q origin main; git reset -q --hard origin/main
red() { put "checks/$(tip "$1")/$2" failure; put "logs/$(tip "$1")/$2" "$3"; }
LOG='2026-12-27T12:13:05.7797948Z   Failed LivingWorld.Tests.Unit.PocoTests.O_poco_tem_agua(seed: 1) [2 s]'
pr 20 main 'echo 20 >> src/c.txt'; pr 21 main 'echo // >> tests/LivingWorld.Tests.Unit/PocoTests.cs'; pr 22 main 'echo RUIM >> src/d.txt'
pr 23 pr22 'echo 23 >> src/e.txt'; pr 24 main 'echo METADE1 >> src/f.txt'; pr 25 main 'echo METADE2 >> src/g.txt'
train --name c1 "$(at 20)" "$(at 21)" "$(at 24)"; red c1 gate "$LOG"
train --blame "104:$(tip c1)"
ok "culpada pelo nome da falha, sem rodar nada" "$?|$(count tests)|$(count writes)" "0|0|0"
has "... é a que mexe no teste" "CULPADA #21: é a única que mexe em tests/LivingWorld.Tests.Unit/PocoTests.cs"
has "... e o que pode seguir, pronto para colar" "merge-train.sh $(at 20) $(at 24)"
put "checks/$(git rev-parse pr20)/gate" failure; train --blame "104:$(tip c1)"
has "quem já reprova sozinha no mesmo check é a culpada" "CULPADA #20: já reprova sozinha em gate"
rm -r "$T/checks/$(git rev-parse pr20)"
train --name c2 "$(at 20)" "$(at 22)" "$(at 23)" "$(at 24)" "$(at 25)"; red c2 gate "$LOG"
train --blame "105:$(tip c2)"; ok "nome que não aponta ninguém: não culpa, propõe as metades" "$?|$(count tests)" "1|0"
has "... com o comando de cada uma" "merge-train.sh $(at 24) $(at 25)"
train --blame "105:$(tip c2)" --bisect; ok "--bisect divide o conjunto" "$?|$(count writes)" "0|0"
has "... acha a que falha sozinha" "CULPADA #22: falha sozinha sobre a main"
has "... tira junto a que a traz dentro" "trazem a culpada dentro: #23"
has "... e a que só falha com outra" "CULPADA #25: só falha junto de #20, #24"
has "... e o resto segue" "podem seguir: #20, #24"
ok "... rodando só o teste que falhou" "$(sort -u "$T/tests")" "test --project unit --all --filter FullyQualifiedName~LivingWorld.Tests.Unit.PocoTests.O_poco_tem_agua"
train --blame "104:$(tip c1)" --bisect; ok "falha que não se repete não culpa ninguém" "$?" "1"; has "... e diz" "não se repete nesta máquina"
hasnt "... sem nome" "CULPADA"

if [ "$fails" = 0 ]; then echo "test-merge-train: OK"; else echo "test-merge-train: $fails falha(s)" >&2; fi
exit $((fails > 0))
