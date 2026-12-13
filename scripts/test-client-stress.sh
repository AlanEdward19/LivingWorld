#!/usr/bin/env bash
# Testa o veredito de scripts/client-stress.sh sobre amostras fixas (#457): o ruído da máquina dividida passa, uma queda acima
# da tolerância reprova, uma ponta isolada não reprova, par com rodada falha é descartado. Uso: bash scripts/test-client-stress.sh
set -uo pipefail
cd "$(dirname "$0")/.."
. scripts/client-stress.sh
fails=0
ok() { if [ "$2" = "$3" ]; then echo "ok   - $1"; else echo "FAIL - $1: esperado [$3] veio [$2]"; fails=$((fails + 1)); fi; }
verdict() { stress_verdict "$1" "$2" "$3" | awk '{ $1 = $2 = $3 = $4 = $5 = ""; sub(/^ +/, ""); print }'; }

# Ruído de verdade (ordem do desempenho-por-pr.md: 116,4 a 117,1 e 115,4 a 116,7): passa.
ok "ruído de 1% passa" "$(verdict '116.4 116.0 116.6 116.5 116.1' '116.2 116.9 116.0 115.4 116.7' 3)" "sem regressao"
ok "igual passa" "$(verdict '100 100 100' '100 100 100' 3)" "sem regressao"
ok "ganho passa" "$(verdict '58 57 59' '70 69 71' 3)" "sem regressao"
# Queda de 10% em todos os pares: reprova.
ok "queda de 10% reprova" "$(verdict '116 116 116 116 116' '104 105 104 104 105' 3)" "regressao"
# Queda de 4% constante (acima de 3%) reprova; de 2% (abaixo) passa; a tolerância é configurável.
ok "queda de 4% reprova" "$(verdict '100 100 100 100 100' '96 96 96 96 96' 3)" "regressao"
ok "queda de 2% passa" "$(verdict '100 100 100 100 100' '98 98 98 98 98' 3)" "sem regressao"
ok "tolerância maior aprova" "$(verdict '100 100 100 100 100' '96 96 96 96 96' 5)" "sem regressao"
# Uma ponta ruim (um par a 50%) com o resto igual: a mediana segura, passa.
ok "ponta isolada não reprova" "$(verdict '100 100 100 100 100' '50 100 100 100 100' 3)" "sem regressao"
# Mediana do atual abaixo, mas só 2 de 5 pares caíram além do limiar: ruído, não reprova.
ok "queda sem maioria de pares passa" "$(verdict '100 100 100 100 100' '95 95 99 99 99' 3)" "sem regressao"
# Rodada falha ("-") descarta o par; o resto decide.
ok "par falho é descartado" "$(verdict '100 - 100 100' '90 90 - 90' 3)" "regressao"
ok "tudo falho é insuficiente" "$(verdict '- -' '- -' 3)" "insuficiente"
# Medianas e delta.
ok "medianas e delta" "$(stress_verdict '100 110 90' '99 99 99' 3 | awk '{print $1, $2, $3}')" "100.0 99.0 -1.0"
ok "mediana com n par" "$(stress_verdict '100 120' '100 120' 3 | awk '{print $1}')" "110.0"
if [ "$fails" = 0 ]; then echo "test-client-stress: OK"; else echo "test-client-stress: $fails falha(s)" >&2; fi
exit "$fails"
