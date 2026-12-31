#!/usr/bin/env bash
# Testa o que decide e prova a CI em partes (#1329), sem compilar nada: a divisão e a prova de completude (test-parts.py), o que cada
# mudança alcança (ci-scope.sh) e o veredito dos três checks (ci-verdict.sh). Uso: bash scripts/test-ci-parts.sh
set -uo pipefail
cd "$(dirname "$0")/.."
T="$(mktemp -d "${TMPDIR:-/tmp}/lw-parts.XXXXXX")"; trap 'rm -rf "$T"' EXIT
fails=0
ok() { if [ "$2" = "$3" ]; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1)); fi; }
parts() { python3 scripts/test-parts.py "$@"; }
rc() { "$@" >"$T/out" 2>&1; echo $?; }

# --- a divisão
printf 'N.A.x\nN.A.y\nN.B.x\nN.C.x\nN.Nova.x\n' > "$T/list"
printf 'N.A\nN.B\nN.C\nN.Nova\n' > "$T/classes"
printf '# s\n10.0\tN.A\n6.0\tN.B\n4.0\tN.C\n9.0\tN.Apagada\n' > "$T/w.tsv"
ok "a mais pesada fica sozinha até as outras a alcançarem" "$(parts plan "$T/classes" "$T/w.tsv" 1/2 2>/dev/null | paste -sd' ')" "N.A N.C"
ok "classe sem peso entra na divisão" "$(parts plan "$T/classes" "$T/w.tsv" 2/2 2>/dev/null | paste -sd' ')" "N.B N.Nova"
ok "parte vazia reprova" "$(rc parts plan "$T/classes" "$T/w.tsv" 5/5)" 1
ok "lista vazia reprova" "$(: > "$T/none"; rc parts plan "$T/none" "$T/w.tsv" 1/1)" 1
ok "sem arquivo de pesos: as partes ainda somam a lista" "$(for k in 1 2 3; do parts plan "$T/classes" "$T/nao-existe" $k/3 2>"$T/err"; done | sort | paste -sd' ')" "N.A N.B N.C N.Nova"
ok "e avisa" "$(grep -c 'aviso: sem pesos' "$T/err")" 1
ok "parte fora da faixa reprova" "$(rc parts plan "$T/classes" "$T/w.tsv" 3/2)" 1
ok "o filtro pega a classe, não o prefixo dela" "$(printf 'N.A\nN.B\n' > "$T/two"; parts filter "$T/two")" "FullyQualifiedName~N.A.|FullyQualifiedName~N.B."

# --- a prova de completude
trx() { # trx <arquivo> <resultado> <classe.método>...
  local file="$1" outcome="$2" i=0 defs="" res=""; shift 2; mkdir -p "$(dirname "$file")"
  for m in "$@"; do i=$((i + 1))
    defs="$defs<UnitTest id=\"$i\"><TestMethod className=\"${m%.*}\" name=\"${m##*.}(seed: 1)\"/></UnitTest>"
    res="$res<UnitTestResult testId=\"$i\" outcome=\"$outcome\" duration=\"00:00:01.5000000\" startTime=\"2026-01-01T00:00:00.0000000+00:00\" endTime=\"2026-01-01T00:00:0$((3 * i)).0000000+00:00\"/>"; done
  echo "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\">$defs$res</TestRun>" > "$file"
}
trx "$T/u/unit-1/a.trx" Passed N.A.x N.B.y; parts weigh "$T/new.tsv" "$T/u/unit-1" >/dev/null # dois juntos por 3 s, depois só o segundo
ok "o peso é a fatia da classe no relógio da corrida" "$(sed -n 2,3p "$T/new.tsv" | tr '\t\n' ' ')" "4.50 N.B 1.50 N.A "
trx "$T/u/unit-1/a.trx" Passed N.A.x N.A.y N.C.x; trx "$T/u/unit-2/b.trx" Passed N.B.x N.Nova.x
union() { cp "$T/list" "$T/u/unit-1/all-tests.txt"; cp "$T/list" "$T/u/unit-2/all-tests.txt"; parts union "$1" "$T/u"; }
ok "as duas partes somam a lista" "$(rc union 2)" 0
ok "a corrida de uma parte é a lista dela" "$(rc parts ran "$T/list" "$T/u")" 0
ok "faltou uma parte: reprova" "$(rc union 3)" 1
echo N.Nova.z >> "$T/list"
ok "teste que ninguém rodou reprova" "$(rc union 2)" 1
ok "e diz qual" "$(grep -c 'N.Nova.z' "$T/out")" 1
ok "a corrida que perdeu um teste reprova" "$(rc parts ran "$T/list" "$T/u")" 1
sed -i '$d' "$T/list"
trx "$T/u/unit-2/b.trx" Passed N.B.x N.Nova.x N.C.x
ok "teste em duas partes reprova" "$(rc union 2)" 1
trx "$T/u/unit-2/b.trx" Failed N.B.x N.Nova.x
ok "caso reprovado reprova a união" "$(rc union 2)" 1
cp "$T/list" "$T/u/unit-2/all-tests.txt"; echo N.Z.z >> "$T/u/unit-2/all-tests.txt"
ok "listas diferentes entre as partes reprovam" "$(rc parts union 2 "$T/u")" 1
trx "$T/u/unit-2/b.trx" Passed
ok "parte que não rodou nada reprova" "$(rc union 2)" 1

mkdir -p "$T/gd" "$T/c/client-1" "$T/c/client-2"
printf 'func test_um():\n\tpass\nfunc helper():\n' > "$T/gd/test_a.gd"; printf 'func test_dois() -> void:\n' > "$T/gd/test_b.gd"; printf 'func test_base():\n' > "$T/gd/test_base.gd"
echo '  ok   test_a::test_um' > "$T/c/client-1/x.log"; echo '  ok   test_b::test_dois' > "$T/c/client-2/x.log"
ok "cliente: as partes somam os testes dos fontes" "$(rc parts client "$T/gd" 2 "$T/c")" 0
echo 'func test_tres():' >> "$T/gd/test_b.gd"
ok "cliente: teste que não rodou reprova" "$(rc parts client "$T/gd" 2 "$T/c")" 1
echo '  FAIL test_b::test_tres' >> "$T/c/client-2/x.log"
ok "cliente: teste vermelho reprova" "$(rc parts client "$T/gd" 2 "$T/c")" 1

# --- o que a mudança alcança
export BASE_REF=main
scope() { local event="$1"; shift; printf '%s\n' "$@" | bash scripts/ci-scope.sh "$event" 2>/dev/null; }
is() { ok "escopo de $2" "$(scope pull_request "${@:2}" | sed -n 's/^scope=//p')" "$1"; }
is docs docs/harness-speed.md; is docs README.md; is docs site/content/pt/index.md; is docs client/godot/README.md
is client client/godot/Scenes/main.gd; is client client/godot/tests/test_admin.gd docs/README.md
is all src/LivingWorld.Api/Program.cs; is all client/godot/project.godot src/LivingWorld.Api/Program.cs; is all docs/domain/hero-packs.md
is all scenarios/default.json; is all tests/contracts/x.json; is all .github/workflows/ci.yml; is all scripts/test.sh; is all pasta-nova/leia.md
is all README.txt; is all src/README.md; is all ""
ok "PR empilhada roda tudo: o verde dela sobrevive à troca da base" "$(BASE_REF=feat/outra scope pull_request README.md | sed -n 's/^scope=//p')" all
ok "sem saber a base, roda tudo" "$(BASE_REF= scope pull_request README.md | sed -n 's/^scope=//p')" all
is docs docs/media/child.webp; is all docs/media/dados.json
ok "push da main roda tudo" "$(scope push README.md | sed -n 's/^scope=//p')" all
ok "manual roda tudo" "$(scope workflow_dispatch README.md | sed -n 's/^scope=//p')" all
ok "motor pode mudar o mundo" "$(scope pull_request src/a.cs | sed -n 's/^world=//p')" true
ok "teste não muda o mundo" "$(scope pull_request tests/a.cs | sed -n 's/^world=//p')" false
suites() { bash scripts/ci-scope.sh "$@" </dev/null 2>/dev/null | sed -n 's/^suites=//p'; }
ok "pesadas: sem a referência" "$(suites workflow_dispatch pesadas | grep -c ',reference,')" 0
ok "pesadas: com o século" "$(suites workflow_dispatch | grep -c ',century,')" 1
ok "a noite inteira tem a referência e o Unit" "$(suites schedule | grep -c ',unit,.*,reference,')" 1
ok "só as pedidas" "$(suites workflow_dispatch 'century, chemistry')" ",century,chemistry,"
ok "suíte que não existe reprova" "$(rc bash scripts/ci-scope.sh workflow_dispatch seculo </dev/null)" 1

CI=.github/workflows/ci.yml
ok "toda suíte da matriz da noite pode ser pedida" "$(suites workflow_dispatch tudo | tr ',' '\n' | grep -vxE '|century|reference' | sort)" "$(grep -oE 'suite: *[^,} ]+' $CI | sed 's/.*: *//' | sort -u)"
ok "a noite roda cada suíte sem consultar a lista" "$(grep 'needs.scope.outputs.suites' $CI | grep -v "',mind-century,'" | grep -vc "github.event_name == 'schedule' ||")" 0
century_parts="$(sed -n '/^  century-parts:/,/^  [a-z]/p' $CI | sed -n 's/^ *part: \[\(.*\)\]/\1/p' | tr -d ' ')"
ok "o século em partes: a prova da união pede todas elas" "$(sed -n 's/.*test-parts.py union \([0-9]*\) parts.*/\1/p' $CI)" "${century_parts##*,}"
ok "e cada parte roda a sua" "$(grep -cE 'LW_CENTURY_PART: \$\{\{ matrix.part \}\}/\$\{\{ strategy.job-total \}\}' $CI)$(grep -c 'LW_CENTURY_PART:+--part' scripts/verify.sh)" 11
ok "o século da mente se pede pelo nome" "$(suites workflow_dispatch mind-century,heavy)" ",mind-century,heavy,"
ok "e só pelo nome: nem a noite, nem tudo, nem pesadas" "$(for a in 'schedule' 'workflow_dispatch tudo' 'workflow_dispatch pesadas'; do suites $a; done | grep -c mind-century)" 0
asks() { printf '%s\n' "$@" | bash scripts/ci-scope.sh pull_request 2>&1 >/dev/null | grep -c '^::warning title=mind-century::'; }
ok "PR que muda a regra dele ganha um aviso só" "$(asks src/LivingWorld.Domain/Behavior/Needs/NeedCatalog.cs src/LivingWorld.Simulation/Cognition/Aspirations/Aspirations.cs src/LivingWorld.Domain/Behavior/SocialCalendar.cs)" 1
for path in src/LivingWorld.Simulation/Behavior/Needs/Customs.cs src/LivingWorld.Domain/Cognition/Aspirations/AspirationCatalog.cs src/LivingWorld.Domain/Behavior/LivingRhythmRules.cs; do
  ok "aviso por $path, que existe" "$(asks "$path")$([ -f "$path" ] && echo existe)" 1existe; done
ok "PR de outra coisa não ganha aviso" "$(asks src/LivingWorld.Domain/Behavior/ActionCatalog.cs)" 0
ok "o aviso não reprova" "$(printf 'src/LivingWorld.Domain/Behavior/SocialCalendar.cs\n' | bash scripts/ci-scope.sh pull_request >/dev/null 2>&1; echo $?)" 0
ok "e o job dele existe, uma regra por runner" "$(grep -cE "^    if: contains\(needs.scope.outputs.suites, ',mind-century,'\)|rule: \[needs, aspirations, routine\]" $CI)" 2

# Quem no .NET lê o cliente está na lista, e todo .md lido por teste faz rodar tudo.
READERS="$(bash scripts/ci-scope.sh --client-readers)"; lost=""
while IFS= read -r file; do case "$READERS" in *".$(basename "$file" .cs)."*) ;; *) lost="$lost $file";; esac
done < <(grep -rlE '"godot"|client/godot' tests --include='*.cs' | grep -v '/obj/')
ok "todo teste do .NET que lê client/ está em CLIENT_READERS" "$lost" ""
for name in $(echo "$READERS" | tr '|' '\n' | sed 's/.*~\.//; s/\.$//'); do
  [ -n "$(find tests/LivingWorld.Tests.Unit -name "$name.cs" -not -path '*/obj/*')" ] || lost="$lost $name"; done
ok "toda classe de CLIENT_READERS existe" "$lost" ""
# Linha de teste que fala de docs/, rules/, site/, .specs/ ou de um .md da raiz: ou traz o caminho inteiro de um .md que faz rodar tudo, ou
# reprova. Exceções, tiradas da linha antes: a chave "rules" dos dados, o provedor "rules" da LLM, a relação "site" e quem só procura a raiz.
text_reads() { # text_reads <pasta>: as linhas que reprovam
  local line rest doc
  while IFS= read -r line; do
    rest="$(printf '%s\n' "$line" | sed -E 's/\["rules"\]//g; s/\{"rules"://g; s/\["LLM_PROVIDER"\] = "rules"//g; s/\[InlineData\("rules", false\)\]//g; s/Assert\.Equal\(\(?"rules", ("offline"|body\.Source|status\.Provider)//g; s/Relation == "site"//g; s/Same\("Careers", "rules"\)//g; s/File\.Exists\(Path\.Combine\(dir!?\.FullName, "AGENTS\.md"\)\)//g')"
    printf '%s\n' "$rest" | grep -qE "$TEXT" || continue
    doc="$(printf '%s\n' "$rest" | grep -oE '"(docs|rules|site|\.specs)["/][^()]*\.md"' | sed 's/"//g; s/, */\//g')"
    [ -n "$doc" ] && [ "$(scope pull_request "$doc" | sed -n 's/^scope=//p')" = all ] || printf '[%s]' "$line"
  done < <(grep -rhE "$TEXT" "$1" --include='*.cs' --exclude-dir=obj --exclude-dir=bin)
}
TEXT='"(docs|rules|site|\.specs)["/\\]|"[A-Za-z_]+\.md"'
ok "todo texto lido por teste faz rodar tudo" "$(text_reads tests)" ""
mkdir "$T/cs"
for bad in 'Path.Combine(root, "rules", "tests.md")' 'string docs = Path.Combine(root, "docs");' 'Path.Combine(root, "README.md")' 'Read("docs/README.md")' 'Path.Combine(root, "docs", "domain")'; do
  echo "$bad" > "$T/cs/a.cs"; ok "teste novo com $bad reprova" "$(text_reads "$T/cs")" "[$bad]"
done
echo 'Path.Combine(root, "docs", "domain", "hero-packs.md")' > "$T/cs/a.cs"; ok "texto já conhecido passa" "$(text_reads "$T/cs")" ""

# --- o veredito
verdict() { NEEDS="$1" bash scripts/ci-verdict.sh "${@:2}" >"$T/out" 2>&1; echo $?; }
needs() { printf '{"scope":{"result":"%s","outputs":{"scope":"%s"}},"checks":{"result":"%s"},"unit":{"result":"%s"}}' "$@"; }
ok "tudo verde" "$(verdict "$(needs success all success success)" checks= unit=docs)" 0
ok "parte vermelha" "$(verdict "$(needs success all success failure)" checks= unit=docs)" 1
ok "parte cancelada" "$(verdict "$(needs success all success cancelled)" checks= unit=docs)" 1
ok "parte pulada sem motivo" "$(verdict "$(needs success all success skipped)" checks= unit=docs)" 1
ok "parte pulada num PR de textos" "$(verdict "$(needs success docs success skipped)" checks= unit=docs)" 0
ok "diz o que pulou" "$(grep -c 'unit pulado' "$T/out")" 1
ok "o que nunca pula, pulado" "$(verdict "$(needs success docs skipped skipped)" checks= unit=docs)" 1
ok "o escopo falhou" "$(verdict "$(needs failure '' skipped skipped)" checks= unit=docs)" 1
ok "escopo desconhecido" "$(verdict "$(needs success nada success skipped)" checks= unit=docs)" 1
ok "job que não veio" "$(verdict "$(needs success all success success)" checks= outro=docs)" 1

[ "$fails" = 0 ] && echo "test-ci-parts: OK" || echo "test-ci-parts: $fails falha(s)" >&2
[ "$fails" = 0 ]
