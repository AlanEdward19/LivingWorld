# Índice de vivacidade das pessoas (issue #143)

Mede se as pessoas do mundo parecem vivas: nem todas iguais e paradas, nem agindo ao acaso. É a seção
"indivíduos" do `civ-report` ([observatório](civilization-observatory.md)). **Só lê**: o hash do mundo é o mesmo com e sem
ela. Horas, laços e casa são lidos entre um tick e outro; motivos e eventos de vida são anotados quando acontecem, só com o observador
ligado. Se alguém acha o mundo divertido de assistir continua sendo julgamento humano.

## Como rodar

```bash
bash scripts/civ-report.sh scenarios/default.json 1 20 10
```

A tela mostra mediana e faixa de cada métrica, a mediana gravada e as linhas `DESVIO`. Só há comparação com as mesmas sementes e anos da
régua; com outros, a tela diz por quê. O JSON traz `individuals` por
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
| `life_<evento>`, `life_events` | casamento, separação, ofício, mudança, luto, negócio (também o reaberto), crime sofrido (também o furto que falhou), por pessoa-década | 0 | altíssimo |
| `life_diversity` | fração de anos × estados (ofício, emprego, união, filhos, oficina) em que duas vidas diferem | 0 | acaso |

O motivo sai do rastro real da decisão: na urgente, cada termo da ação vencedora pesa pelo tamanho que teve na soma; na calma, vale a
rotina ou o que a trocou: despensa (plano), luto e vergonha (emoção), cólica, adolescência, necessidade de dentro (#147) e cérebro (jeito de ser). A ceia antes de
dormir é rotina. O que o corpo ou a percepção muda depois da escolha (náusea, refeição servida) não entra. Termo novo em `UtilityTerm` sem motivo reprova em teste.

## Régua: `tests/baselines/npc-liveliness.json`

Mediana, mínimo e máximo de 20 sementes: vila padrão (10 anos) e cenário de referência (1 ano). Não há limiar escolhido à mão.

1. A issue que mexe em pessoas declara **qual métrica move e em que direção**, e mostra a tabela antes e depois.
2. As chaves `guard_*` vão junto: população, emprego, dias de despensa, mortes de fome e despertares por pessoa-dia (o custo).
   Mais variedade com a vila pior é `DESVIO`.
3. `DESVIO` sai de dois grupos de `LivelinessVerdict`:
   - **dez métricas com os dois lados**: a mediana abaixo do mínimo ou acima do máximo das sementes. Um mundo sintético ocioso cai abaixo e
     um ao acaso passa acima (`LivelinessMutationTests`);
   - **oito com um lado ruim só** (`bonds_outside`, `isolated`, `idle_unexplained` e as `guard_*`, menos `guard_wakes_without_effect`): também comparadas semente a semente.
     Pior em 18 de 20 é desvio, mesmo dentro da faixa, porque a faixa entre sementes é larga: a vila vai de 16 a 31 pessoas. Semente que
     se extingue também é.
4. As outras métricas ajudam a achar a causa e não dão alarme. Piora em menos de 18 sementes aparece só na tabela antes e depois.
5. Mudança de propósito regrava com `bash scripts/refresh-world-hashes.sh`. Ele compara antes com a régua gravada e, se houver `DESVIO`, **não
   regrava nada**. Se a piora é o preço aceito da mudança, repita com `--aceita-desvio "<motivo>"`: o motivo e os desvios ficam em
   `LastAccepted`, à vista de quem revisa o PR.

## Retrato de partida (2026-12-31)

- **Vila padrão**: 12% dos despertares mantêm a ação (eram 42 a 45% no AD-126); 78% das decisões são rotina e 2% têm emoção no motivo.
- **Cenário de referência**: nenhuma das 20 sementes se extingue desde a #141 (mínimo de 94 pessoas), então a faixa dele também é régua.
- **Contra a primeira medida (2026-12-23)**, a vila padrão gasta 2% do tempo na estrada em vez de 21%, e o tempo foi para trabalho, sono,
  conversa e ócio. As pessoas do mesmo ofício ficaram mais parecidas (55% → 45% das horas diferentes), mais gente troca de ação na mesma
  hora (53% → 63%) e o ócio sem motivo subiu (4% → 11%). É a `main` que mudou; os desvios estão em `LastAccepted`.
