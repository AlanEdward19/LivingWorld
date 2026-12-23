# Índice de vivacidade dos NPCs (issue #143) [Estado: Implementado]

## Problema

"NPC mais vivo" não tinha número: o gate provava que o mundo é coerente, não que as pessoas parecem vivas. As
issues #144 a #151 precisam dizer qual métrica movem e em que direção.

## Fluxo

1. `DecisionProbe` (novo): a decisão entrega os termos reais da escolha; sem observador ligado, a referência é nula.
2. `LivelinessObserver` (novo): colhe horas (4 janelas de 8 dias por ano), laços e casa fora do tick, e os eventos de vida.
3. `LivelinessTally` (novo): conta pura, sem mundo dentro; uma métrica por nome.
4. `CivilizationRunner` e `CivilizationReport` (existem): levam `individuals` por semente e no resumo.
5. `LivelinessVerdict` (novo): compara as medianas com a faixa gravada, nos dois sentidos, e confere a vila junto.
6. `refresh-world-hashes.sh` (existe): regrava `tests/baselines/npc-liveliness.json`.

## Decisões

| Porta | Escolha | Alternativa recusada |
|---|---|---|
| Amostra | janelas de 8 dias seguidos | dias soltos: não há N−1 nem N−7 para comparar |
| Pares | as 8 pessoas seguintes do mesmo grupo | todos contra todos: custo quadrático |
| Motivo | termos da ação vencedora, pelo tamanho | só o termo maior: esconderia emoção e memória |
| Diversidade de vidas | fração de estados diferentes | `TrajectoryDiversity` direta: ofício é categoria, não número |
| Faixa | mínimo e máximo das 20 sementes | limiar escolhido à mão |

## Critérios

1. A régua tem mediana e faixa de 20 sementes para `default.json` (10 anos) e `test-civilization.json` (1 ano).
2. A mesma semente dá os mesmos números em dois processos.
3. O hash do mundo é o mesmo com e sem o observador; sem ele, nada é contado no tick.
4. Por linha da tabela da issue, um mundo ocioso cai abaixo da faixa e um ao acaso passa acima.
5. Vila pior (população, emprego, despensa, fome, despertares) é desvio, mesmo com mais variedade.
6. `civ-report.sh` mostra a seção "indivíduos" e os desvios dos dois lados; corrida com outras sementes ou anos não é comparada.
7. As corridas de 20 sementes são `Category=Scenario`; a conta e as mutações rodam no gate.
8. `docs/domain/npc-liveliness.md` explica cada métrica em até 100 linhas.

## Dado guardado e desempenho

Nenhum campo novo no mundo salvo (a sonda não é serializada). Custo do motor sem observador: um teste de nulo por decisão.
Medido em 3 rodadas alternadas (`compare-simulation-cost.sh`): 1,887 → 1,854 µs por NPC-tick (98,3%) e 64.446 → 64.424 bytes por tick
(100,0%).

## Fora de escopo

Dizer se o mundo é divertido de assistir. Corrigir o cenário de referência (PR #773).
