# Índice de vivacidade das pessoas (issue #143)

Mede se as pessoas do mundo parecem vivas: nem todas iguais e paradas, nem agindo ao acaso. É a seção
"indivíduos" do `civ-report` ([observatório](civilization-observatory.md)). **Só lê**: o hash do mundo é o mesmo com e sem
ela, e a conta acontece entre um tick e outro. Se alguém acha o mundo divertido de assistir continua sendo julgamento humano.

## Como rodar

```bash
bash scripts/civ-report.sh scenarios/default.json 1 20 10
```

A tela mostra mediana e faixa de cada métrica, a mediana gravada e as linhas `DESVIO`. O JSON traz `individuals` por
semente e `summary.individuals` (`median`, `min`, `max`).

## Amostra

- **Horas**: 4 janelas de 8 dias por ano, adultos e idosos que viveram o dia inteiro. Oito dias porque o dia N se compara com o N−7.
- **Laços, ofício, casa e despensa**: uma vez por mês. **Eventos de vida**: todos, do ano inteiro.
- **Pares de pessoas**: cada uma com as 8 seguintes do mesmo grupo, em ordem de id. O custo cresce com as pessoas, não com o quadrado.

## Métricas

| Chave | O que mede | Mundo morto | Ruído |
|---|---|---|---|
| `time_<ação>` | fração das horas em cada ação | | |
| `time_evenness` | quão repartido é esse tempo (entropia, bits) | uma ação só | todas iguais |
| `idle_unexplained` | ócio de adulto que não está de cama nem de luto | sobe | |
| `day_entropy` | variedade de ações no dia de uma pessoa (bits) | 0 | máximo |
| `day_distance_1`, `day_distance_7` | fração das horas em que o dia difere de ontem e da semana passada | 0 | quase 1 |
| `peer_distance` | o mesmo, entre duas pessoas do mesmo ofício e fase da vida | 0 | quase 1 |
| `sync_peak` | maior fração de pessoas trocando de ação na mesma hora do dia | 0 | quase 1 |
| `bonds` | vínculos fortes por pessoa (confiança ou afeto a partir de 60) | 0 | todos |
| `bonds_outside`, `isolated` | vínculos fora de casa, família e trabalho; fração sem nenhum | 0; 1 | |
| `motive_<motivo>` | por que decidiu: rotina, urgência, plano, memória, emoção, jeito de ser | só rotina | |
| `motive_evenness` | quão repartidos são os motivos (bits) | 0 | máximo |
| `life_<evento>`, `life_events` | casamento, separação, ofício, mudança, luto, negócio, crime sofrido, por pessoa-década | 0 | altíssimo |
| `life_diversity` | fração de anos × estados (ofício, emprego, união, filhos, oficina) em que duas vidas diferem | 0 | acaso |

O motivo sai do rastro real da decisão: na urgente, cada termo da ação vencedora pesa pelo tamanho que teve na soma; na calma, vale a
rotina ou o que a trocou (despensa, humor, cérebro). Termo novo em `UtilityTerm` sem motivo reprova em teste.

## Régua: `tests/baselines/npc-liveliness.json`

Mediana, mínimo e máximo de 20 sementes: vila padrão (10 anos) e cenário de referência (1 ano). Não há limiar escolhido à mão.

1. A issue que mexe em pessoas declara **qual métrica move e em que direção**, e mostra a tabela antes e depois.
2. As chaves `guard_*` vão junto: população, emprego, dias de despensa, mortes de fome e despertares por pessoa-dia (o custo).
   Mais variedade com a vila pior é `DESVIO`.
3. A faixa tem teto: um mundo sintético ocioso cai abaixo dela e um ao acaso passa acima, em cada métrica
   (`LivelinessMutationTests`).
4. Mudança de propósito regrava com `bash scripts/refresh-world-hashes.sh`, e o PR explica por quê.

## Retrato de partida (2026-12-23)

- Vila padrão: 19% dos despertares mantêm a ação (eram 42 a 45% no AD-126); 67% das decisões são rotina e 6% têm emoção no motivo.
- **Cenário de referência**: 60% do tempo na estrada e, em algumas sementes, a vila morre em 2 anos. É o defeito da #141; com a
  correção do PR 773 a estrada cai para 2%. Enquanto alguma semente se extingue, a faixa dele não serve de régua.
