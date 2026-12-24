# Verificação independente da #827 (rodada 7)

Commit local `7877d3cc4` (main `ffd3c6e59` junta). Conferi o que mudou desde `4855812ec`, aprovado na rodada 6.
Veredito: **APROVADO**, sem nada que impeça a entrega. Há três observações.

## As sugestões da rodada 6
| Ponto | Resultado |
|---|---|
| `CityYears.cs:41` conta as partidas pelos casos | certo: 6 partidas, `{n}` = 6; contar 1 por fato derruba o teste |
| `CityYears.cs:40` ignora as chegadas | certo: tirar a linha derruba o teste |
| Frase do ano na linha do tempo e na comparação | as duas mutações que sobreviviam agora morrem em `LineDiffTests` |

## As junções da main
| Arquivo | Resultado |
|---|---|
| `WorldState.Cities.cs:100` (`MergeCityInto`) | os dois valem. `BeforeMerge` e a média de cultura só leem a população: entre eles a ordem não importa, e os dois vêm antes de os moradores mudarem de cidade |
| `FactPeople.cs` | os 65 tipos da lista da main estão em `EventPeople` sem pessoa no primeiro campo; nenhum se perdeu |
| `TickContext.cs` | a chamada nova da #115 ficou; o filtro de bicho e planta é o mesmo |
| `GossipTests.cs` | `Towns = null` e `Evolution = null` juntos; nenhum limite afrouxado |

Cenário sem o bloco segue igual à main nova: mesmo hash em `test-civilization`, `vale-da-serra` e `default` com 5.000 horas, e em dois
mundos gravados pela main, reabertos e levados por mais 9.000 horas.

## O teste que saiu de `SocietyTrajectoryTests`
A garantia continua. `EventPeopleTests.Every_kind_of_event_declares_where_its_people_are` reprova todo tipo novo sem declaração, pesado ou
não, e `The_people_of_every_kind_match_the_documented_payload` reprova a declaração que contradiz o formato documentado. Só passa um tipo
declarado errado e sem `payload:` no comentário; o teste antigo também dependia de quem o declarasse.

## Os eventos novos da main
Gravei cada um dos 189 tipos com e sem o bloco, com limiar 0,4 e 0. Nenhum vira dois fatos nem se perde. Só os sete marcos da cidade mudam,
como esperado; doença nova, organização, cultura, poço, animal de tração, corte e prisão dão o mesmo resultado nos dois casos. Em três cenários rodados de
4 a 6 anos não há fato repetido.

## Cenários
O bloco está em todos os 10 arquivos de `scenarios/` e `scenarios/periods/` com `CitiesEnabled: true`. Os cinco sem ele têm as cidades
desligadas; os mundos do menu recebem o bloco de `DefaultPeriodSeeder.cs:269` e `:493`.

## Observações
1. `CityYears.cs:41`: se o limiar de significância for até 0,35, cada partida também vira fato e o ano conta em dobro. Rodei com 0,3:
   6 partidas, `{n}` = 12. Nenhum cenário chega lá, porque `ScenarioLoaderV2.cs:133` fixa 0,4, e os padrões não usam `Emigrated`.
2. `DiseaseIntroductions.cs:63` (defeito da main, #166): doença solta numa região com duas cidades grava `OutbreakStarted` de novo a cada
   troca de cidade na lista. Rodei com 40 casos: 2 fatos na mesma cidade, com e sem este PR. Com ele, a cidade conta o mesmo surto duas vezes.
3. Povo novo e doença nova viram fato, mas não são marcos em `SocietyMilestones`, e os moradores não os contam como da cidade. Organização,
   poço, animal de tração e prisão ficam abaixo do limiar de 0,4 e nem viram fato. Já era assim na main.

## Mutações (em cópia à parte, já apagada)
| Mutação | Resultado |
|---|---|
| Sem `BeforeMerge`; `BeforeMerge` depois de os moradores mudarem | mortas |
| Média de cultura depois de os moradores mudarem | morta |
| `BeforeMerge` logo depois da média de cultura | sobrevive: dá o mesmo resultado |
| Tipo novo sem declaração; `PowerWeakened` sem declaração | mortas |
| `OrganizationFounded` e tipo novo declarados como de pessoa, com formato documentado | mortas |
| Tipo novo declarado errado e sem formato documentado | sobrevive (ver acima) |
| Partida contada como 1; chegada contada; as duas frases do ano | mortas |

## Testes
Passaram, por `scripts/test.sh`: 230 de unidade (história das cidades, `EventPeople`, trajetória, culturas, junção), mais 638 (fofoca, retrato,
pacotes, fundação, corpo do jogador, arquitetura, organizações, doenças) e 246 de integração (multiverso, frases, janela da cidade, períodos).

## Ressalvas anteriores que continuam
- A crônica mensal não cita a fome do ano, salvo se o último caso for no último mês; a janela do jogo a mostra.
- `toldMagnitude` sai na janela da cidade; com o peso e a população dá para chegar à contagem.
- Critério 12 em parte: custo e tamanho não medidos neste commit.

## Não verificado
A suíte inteira (só li o número informado), `tests/golden`, LongRunning, `verify.sh`, CI, tela do cliente, custo e tamanho, os quatro períodos
que pedem pacotes (não os rodei) e `CivilizationDiversityBaselineTests` (vermelho conhecido, à espera da #1242).
