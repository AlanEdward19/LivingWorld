# Verificação independente da #827 (rodada 6)

Commit local `4855812ec`; conferi só a diferença desde `17bddb4c0`. Veredito: **APROVADO**, com dois pontos sem teste e as ressalvas abaixo.

## A falha da rodada 5
Corrigida. O jogador que morre de velhice continua lendo "morreu de velhice" depois da virada, mesmo com a fome do ano gravada no fim da
lista com data passada (`BodyPeril.cs:57`). Voltar ao código antigo derruba
`The_player_reads_the_same_cause_of_death_after_the_year_closes`.

## Alguém deixou de ser achado em `BodyPeril.CauseOf`?
Comparei a resposta com uma varredura da lista inteira, para cada morto do mundo.

| Caso | Mortos | Divergências |
|---|---|---|
| Mundos gravados por uma main antiga (vila e test-civilization) | 10 e 81 | 0 |
| Dois mundos de 3 anos: vivo, reaberto de JSON e do posicional | 11 e 9 em cada um | 0 |
| Voltou da morte e morreu de novo, com fato de bicho de mesmo número depois | 1, vivo e reaberto de JSON | 0 |

Quatro mortos da vila não têm fato de morte gravado: a causa sai "morreu". Quem está no arquivo frio não chega a `CauseOf`: `LossOf` só
olha `world.Npcs`, como antes. Isso é da leitura; não rodei.

## As outras mudanças
| Ponto | Resultado |
|---|---|
| `LineComparison.cs:70` | testado em 16 pares em volta da virada: a mesma fome nunca separa; a que só um lado teve aparece quando os dois passam da virada |
| Mínimo de dois (`TownHistory.cs:56`) | certo, com teste |
| Frase em `LivingEventPresentationCatalog.Describe(Fact)` | certa nos quatro marcos, sem a contagem |
| Comentário de `TownHistory.Record` | certo |

## Mutações (em cópia à parte, já apagada)
| Mutação | Resultado |
|---|---|
| `CauseOf` antigo; sem `Closed`; sem o mínimo de dois; ano errado em `Closed` | mortas |
| Frase de uma pessoa na crônica (`FactText.cs:18`) e na janela da cidade | mortas |
| Frase de uma pessoa na linha do tempo (`MultiverseService.cs:295`) | **sobrevive** |
| Frase de uma pessoa na comparação de universos (`MultiverseService.Diff.cs:92`) | **sobrevive** |
| `CauseOf` sem o corte da hora da morte | sobrevive: falta o caso de quem voltou e cuja segunda morte não virou fato |
| `CauseOf` sem inverter a ordem; `<=` no lugar de `<` em `Closed` | sobrevivem; não achei caso em que mudem a resposta |

## Outros leitores dos fatos
Li todos os que usam `world.Facts`, `HistoryIndex` ou a data do fato. Dois ainda supõem que o passado não ganha fato novo ou que cada fato
é uma pessoa. Nenhum quebra os cenários da casa.
- `ChronicleGenerationSystem.cs`: a crônica do mês sai no fim do mês e fica guardada. A fome do ano ganha a data do último caso, num mês já
  publicado, e nenhuma crônica mensal a cita, salvo se o último caso for no último mês. Rodei: 0 crônicas. Uma janela lida antes da virada
  também fica sem ela. A janela do jogo pede o período até agora e a mostra.
- `CityYears.cs:29`: num cenário que ponha `Emigrated` em `PoolLife`, o fato do ano conta como uma partida. Rodei com 6 partidas: `{n}` = 1.
  Os padrões não usam `Emigrated`, e as mortes não sofrem, porque o fato do ano não cita gente.

Sem problema: `InventionIntake`, `CrossingRoll`, `SocietyLegacyQuery`, `HistoryTruthGateway`, `AdminHistory`, `NpcBiographyQuery`,
`LineageQuery`, `PeopleHistory`, `PlayerDiary`, `EntityInspectionQuery`, `MultiverseService.Rewrite`.

## Testes
Passaram, por `scripts/test.sh`: 261 de unidade (história das cidades, corpo do jogador, fofoca, trajetória, arquitetura, `PeopleHistory`,
narrativa) e 156 de integração (multiverso, `FactTextTests`, `CityTrajectoryEndpointTests`).

## Ressalvas da rodada 5 que continuam
- `toldMagnitude` sai na resposta da janela da cidade; sem distorção, com o peso e a população, dá para chegar à contagem.
- Critério 12 em parte: o custo e o tamanho não foram medidos neste commit.

## Não verificado
`tests/golden`, LongRunning, `verify.sh`, CI, tela do cliente, custo e tamanho neste commit, e `CivilizationDiversityBaselineTests`
(vermelho conhecido).
