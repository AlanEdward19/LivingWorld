#!/usr/bin/env bash
# Testa a seleção local (test-affected.py) num repositório de mentira, sem compilar nada. Uso: bash scripts/test-test-affected.sh
set -uo pipefail
cd "$(dirname "$0")/.."
TOOL="$PWD/scripts/test-affected.py"
T="$(mktemp -d "${TMPDIR:-/tmp}/lw-affected-test.XXXXXX")"; trap 'rm -rf "$T"' EXIT
fails=0
ok() { if [ "$2" = "$3" ]; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1)); fi; }
R="$T/r"; U="$R/tests/LivingWorld.Tests.Unit"; O="$T/o"
mkdir -p "$R/src/Motor/Crime" "$R/src/Motor/Clima" "$U/Crime" "$U/Clima" "$U/Core" "$R/tests/weights" "$R/client/godot/Scenes" "$R/client/godot/tests" "$R/docs" "$O"
echo 'public class Guarda { public int Ronda() => 1; }' > "$R/src/Motor/Crime/Guarda.cs"
echo 'public class Vento { public int Forca() => 1; }' > "$R/src/Motor/Clima/Vento.cs"
unit() { printf 'namespace N.%s;\npublic class %s\n{\n%s\n}\n' "$1" "$2" "$3" > "$U/$1/$2.cs"; }
unit Crime GuardaTests '[Fact] public void Rapido() { new Guarda(); }
[Fact] public void Lento() { }'
unit Clima VentoTests '[Fact] public void Sopra() { new Vento().Forca(); }'
unit Core MundoTests '[Fact] public void Hash() { }'
unit Core SoltoTests '[Fact] public void Nada() { }'
printf '1.00\tN.Clima.VentoTests\n9.00\tN.Crime.GuardaTests\n2.00\tN.Core.MundoTests\n1.00\tN.Core.SoltoTests\n' > "$R/tests/weights/unit.tsv"
printf '8.00\tN.Crime.GuardaTests.Lento\n7.00\tN.Crime.GuardaTests.Apagado\n' > "$R/tests/weights/unit-slow.tsv"
printf '# sentinelas\nN.Core.MundoTests.\n' > "$R/tests/weights/sentinels.txt"
printf '1.00\ttest_porta\n1.00\ttest_ceu\n' > "$R/tests/weights/client.tsv"
echo 'const Porta := preload("res://Scenes/porta.gd")' > "$R/client/godot/tests/test_porta.gd"; echo 'func test_x(): pass' > "$R/client/godot/tests/test_ceu.gd"
echo 'extends Node' > "$R/client/godot/Scenes/porta.gd"; echo a > "$R/docs/a.md"
g() { git -C "$R" -c user.name=t -c user.email=t@example.invalid -c core.autocrlf=false "$@"; }
g init -q; g add -A; g commit -qm base

plan() { python3 "$TOOL" HEAD "${1:-90}" "$O" "$R" > "$T/out" 2>&1 || cat "$T/out"; UNIT="$(sed 's/FullyQualifiedName//g' "$O/unit.filter")"; g checkout -q -- .; g clean -qfd; }
GUARDA='~N.Core.MundoTests.|(~N.Crime.GuardaTests.&!~N.Crime.GuardaTests.Lento)|~N.Crime.GuardaTests.Lento'
echo '// x' >> "$R/src/Motor/Crime/Guarda.cs"; plan
ok "motor: sentinela e quem cita o tipo mudado, e mais ninguém" "$UNIT" "$GUARDA"
ok "nada do cliente" "$(cat "$O/client.files")" ""
echo '// x' >> "$R/src/Motor/Crime/Guarda.cs"; plan 5
ok "o orçamento corta o teste lento" "$UNIT" "~N.Core.MundoTests.|(~N.Crime.GuardaTests.&!~N.Crime.GuardaTests.Lento)"
ok "e diz o que cortou" "$(cat "$O/left.txt")" "$(printf '8.0 s\tN.Crime.GuardaTests.Lento')"
echo '// x' >> "$U/Core/SoltoTests.cs"; plan
ok "teste mudado roda, sem as sentinelas do motor" "$UNIT" "~N.Core.SoltoTests."
unit Core NovoTests '[Fact] public void Um() { }'; plan
ok "teste novo, sem peso e sem commit, roda" "$UNIT" "~N.Core.NovoTests."
echo x >> "$R/docs/a.md"; plan
ok "só texto: nada" "$UNIT$(cat "$O/client.files")" ""
echo '# x' >> "$R/client/godot/Scenes/porta.gd"; plan
ok "cliente: quem carrega o arquivo mudado" "$UNIT$(cat "$O/client.files")" "test_porta"
echo '<Project/>' > "$R/Directory.Build.props"; plan
ok "arquivo central: só as sentinelas" "$UNIT" "~N.Core.MundoTests."
ok "e avisa" "$(grep -c 'arquivo central' "$T/out")" 1
echo 'public class Orfa { }' > "$R/src/Motor/Clima/Orfa.cs"; plan
ok "tipo que nenhum teste cita: avisa" "$(grep -c 'nenhum teste do Unit cita' "$T/out")" 1

# As sentinelas do repositório existem: renomear um teste não pode esvaziar a lista em silêncio.
lost=""
while IFS= read -r line; do
  case "$line" in \#*|"") continue;; esac
  method="${line##*.}"; class="${line%.*}"; class="${class##*.}"
  grep -rqE "class $class\b" tests/LivingWorld.Tests.Unit --include="*.cs" && { [ -z "$method" ] || grep -rqE "\b$method\(" tests/LivingWorld.Tests.Unit --include="*.cs"; } || lost="$lost $line"
done < tests/weights/sentinels.txt
ok "toda sentinela existe" "$lost" ""
ok "uso errado sai 2" "$(bash scripts/test-affected.sh --budget x >/dev/null 2>&1; echo $?)" 2

[ "$fails" = 0 ] && echo "test-test-affected: OK" || echo "test-test-affected: $fails falha(s)" >&2
[ "$fails" = 0 ]
