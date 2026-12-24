# Verificação independente da #827 (rodada 5)

Commit `17bddb4c0`, comparado com a main `1f90b3f80`. Veredito: **REPROVADO por um item**. O resto da junção está certo.
A rodada 4 aprovou `a6d48add7`; o defeito nasceu do encontro com código que a main trouxe depois.

## Falha
**O jogador que morre pode ler a causa errada depois da virada do ano.** `TownHistory.cs:59` grava o fato do ano com a data da última
morte da série, já passada, no fim de `world.Facts`. `BodyPeril.CauseOf` (`BodyPeril.cs:57`) lê a lista de trás para a frente e para no
primeiro fato mais antigo que a morte. Ao topar com a fome do ano, desiste antes de achar a morte do jogador.

Reprodução: quatro mortes de fome na hora 0, o corpo do jogador morre de velhice na hora 500, o ano vira.

| | Antes da virada | Depois da virada |
|---|---|---|
| Com `Towns` | "morreu de velhice" | "morreu de sede" |
| Sem `Towns` | "morreu de velhice" | "morreu de velhice" |

Nenhum teste pega. Falta um que feche o ano entre a morte do jogador e a leitura da causa.

## Pontos pedidos
| Ponto | Resultado |
|---|---|
| `TickContext.cs` | certo: fato da cidade ou fato das pessoas, nunca os dois; com `Towns` nulo, o caminho é o da main |
| `TownHistory.cs` e fofoca | certo: fundação e surto dão um fato e um relato por pessoa; o fato do ano não tem gente e não entra na fofoca |
| `FactPeople.cs` | certo: todo tipo da lista da main, com os quatro de vendaval, está em `EventPeople`, que é igual ao da main |
| Janela da cidade | certo nos quatro marcos: a frase é de várias pessoas e não traz a contagem |
| Critério 13 | atendido no texto; ver a primeira ressalva |
| Critério 12 | em parte: fatos e tamanho são de `a6d48add7`; o custo novo, do autor, é de um build anterior a este commit |

## Mutações (em cópia à parte, desfeitas)
| Mutação | Resultado |
|---|---|
| Fato da cidade não avisa a fofoca (`TownHistory.cs:95`) | morta |
| Fato das pessoas não avisa a fofoca (`TickContext.cs`) | morta |
| Fato da cidade também vira fato das pessoas | morta |
| Texto do ano volta a ser o de uma pessoa | morta nos 4 casos |
| `SocietyTale` sem `Milestone` | morta |
| Vendaval declarado como de pessoa em `EventPeople` | morta |
| `FactPeople` sem os tipos de vento | morta só por `WindStorm`; os três de vendaval não têm caso próprio ali |
| Tirar `!ofNature` da cidade ou da fofoca | sobrevivem, mas são equivalentes: `SocietyMilestones.Of` e `EventPeople.Of` já recusam |
| `SeriesOf` sem exigir fato sem gente | sobrevive; na janela o texto não muda |

## Testes
Passaram, por `scripts/test.sh`: `TownHistoryTests` 21, `GossipTests` 18, `SocietyTrajectoryTests` 65, `EventPeopleTests` 44,
`NatureFactsTests` 8, `PackBlockCoverageTests` 247, `SpatialSettlementFoundingSystemTests` 23, `PositionalSnapshotTests` 10, `BodyCare908Tests` 27 e, na
integração, `CityTrajectoryEndpointTests` 13.

## Ressalvas (não reprovam)
- `toldMagnitude` sai na resposta. Sem distorção, 4 mortos em 20 dão 0,80, e com o peso e a população se chega à contagem.
  A janela não mostra o número, e o campo já existia.
- `MinPerYear` omitido vale 1: um cenário assim diz "várias pessoas" por uma morte só. Os cenários da casa usam 3.
- `FactText.cs:18` e a comparação de universos (`MultiverseService.Diff.cs:92`) ainda dizem "A fome causou uma morte" para o ano.
- Pela leitura, `LineComparison.FactsNotIn` pode mostrar a fome do ano como diferença se só um dos lados já virou o ano. Não rodei.
- O comentário de `TownHistory.cs:95` fala de quem descobriu, mas o evento de técnica não cita ninguém.

## Não verificado
`tests/golden`, LongRunning, `verify.sh`, CI, tela do cliente, custo e tamanho neste commit, mundo gravado pela main atual e
`CivilizationDiversityBaselineTests` (vermelho conhecido).
