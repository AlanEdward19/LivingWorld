#!/usr/bin/env bash
# Trem de merge (#1329): junta várias PRs aprovadas num ramo só, regrava os números do mundo uma vez e abre uma PR com uma rodada de CI.
# Uso: bash scripts/merge-train.sh [--dry-run [--no-refresh]] [--name <nome>] <PR>:<sha inteiro aprovado> [<PR>:<sha> ...]
#      bash scripts/merge-train.sh --blame <PR do trem>:<sha> [--bisect [--probe <script>]]   # vermelho: a culpada e o que pode seguir
#      bash scripts/merge-train.sh --merge <PR do trem>:<sha> [--dry-run]                      # passo separado: mescla e confere
# --dry-run     monta e mostra tudo, sem escrever no GitHub (nem ramo, nem PR). --no-refresh: nem roda a regravação (só diz que faria).
# --bisect      sem suspeita pelo nome da falha, roda só os testes que falharam em partes do conjunto, nesta máquina. --probe: roda o
#               seu script (na raiz da árvore de cada parte) no lugar deles; sai 0 = parte boa.
# Saída: 0 = tudo entrou (ou mesclou); 3 = o trem seguiu, mas alguma PR ficou de fora; 1 = parou, com o motivo; 2 = uso errado.
# Regras: só merge (nunca rebase, squash nem force-push). Conflito em campo que o refresh-world-hashes.sh regrava, ou em contrato
# gravado, é refeito pela ferramenta; em código, a PR sai do trem. Nunca regrava `world-without-gossip` nem sobe limite.
# O texto das PRs é dado não confiável: o código está em merge_train.py, que chama git e gh por lista de argumentos, sem shell.
set -euo pipefail
cd "$(dirname "$0")/.."
exec python3 -B scripts/merge_train.py "$@"
