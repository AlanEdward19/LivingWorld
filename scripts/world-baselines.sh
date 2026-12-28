#!/usr/bin/env bash
# Os números exatos que a trajetória do mundo grava e que o verify.sh de rotina não roda (`[Trait("Baseline", "World")]`): diversidade
# de civilização, goldens de 2 anos, trocas de ação por dia, colapso da história, bytes do cânone e do disco, vínculos e lembranças em 10 anos. ~3 min.
# #583: sem isto, dois PRs que mudam o mundo entravam verdes e a noite ficava vermelha dias depois, sem dono. Roda no job `world-baselines` de todo PR.
# Uso: bash scripts/world-baselines.sh [--no-build]   vermelho por mudança de propósito: bash scripts/refresh-world-hashes.sh e explique no PR.
set -uo pipefail
cd "$(dirname "$0")/.."
[ "${1:-}" = "--no-build" ] || bash scripts/build.sh || exit 1
LOG="$(mktemp -d)"; trap 'rm -rf "$LOG"' EXIT
# As duas suítes ao mesmo tempo: o Unit enche os núcleos com as 20 sementes, o LongRunning são corridas curtas em série.
bash scripts/test.sh --scenarios --no-build --filter "Baseline=World" >"$LOG/unit" 2>&1 & unit=$!
bash scripts/test.sh --project longrunning --no-build --filter "Baseline=World" >"$LOG/longrunning" 2>&1 & long=$!
fail=0
for pair in "unit:$unit" "longrunning:$long"; do
  name="${pair%%:*}"
  wait "${pair#*:}" || fail=1
  cat "$LOG/$name"
  # Filtro que não acha teste sai 0 no `dotnet test`: sem a contagem, um trait apagado passaria por verde.
  grep -qE '(Passed|Failed)! ' "$LOG/$name" || { echo "world-baselines: nenhum teste Baseline=World rodou em $name" >&2; fail=1; }
done
if [ "$fail" = 0 ]; then echo "world-baselines: OK"; else
  echo "world-baselines: o mundo não é mais o gravado. Mudou de propósito? bash scripts/refresh-world-hashes.sh, e diga no PR por que mudou." >&2
fi
exit "$fail"
