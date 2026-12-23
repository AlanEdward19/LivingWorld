# Verificação independente da #827 (rodada 4)

Commit `a6d48add7`, comparado com a main `7e5c0656b`. Veredito: **APROVADO**, com os itens não verificados abaixo.

## Falhas da rodada anterior (`8a7580678`)
| Falha | Agora | Mutação que o teste do repositório matou |
|---|---|---|
| Fome da aldeia absorvida sumia (`TownHistory.cs:56`) | corrigida: `Left` guardado em `BeforeMerge` | tirar a chamada em `WorldState.Cities.cs:94` |
| Carga do cenário sem teste (`ScenarioLoaderV2.cs`) | testada | `Towns = null` |
| Hash de `TownYear` sem teste (`WorldState.Towns.cs:17`) | testado | tirar `MarkPropertyDirty` |
| `CompensatingCorrection` lida errado (`FactPeople.cs:18`) | corrigida | tirar o caso |

As quatro mutações foram feitas num build só; cada uma derrubou o teste próprio (4 falhas em 22 casos).

## O que procurei no conserto
| Caso | Resultado |
|---|---|
| Fusão em cadeia (filha, mãe, cidade de 5.000) | cada série mantém o seu `Left`; as duas fomes são contadas pela última cidade |
| Morte registrada depois da fusão com o lugar antigo | soma na série da absorvida, `Left` mantido (4/22 em vez de 4/20) |
| Cidade extinta e depois fundida (`Left` = 0) | contada, peso 1 |
| JSON, posicional inteiro e posicional delta, com `Left` | mesma série e mesmo hash |
| `Left` ausente | não é escrito; reabre com o mesmo hash |
| Reabrir entre as duas fusões e o fim do ano | mesmo hash no fim |

Testes: 39 de 39 (17 sondas minhas, 21 casos de `TownHistoryTests`, 1 da correção).

## Mundo gravado antes
Gravados pela main `d93ce6c7`, continuados por 8.800 h (vila) e 8.700 h (test-civilization): hash igual ao abrir, e o
arquivo final é idêntico byte a byte ao da main `7e5c0656b` nos dois.

## Ressalvas (não reprovam)
- Duas mortes antes e duas depois da fusão ficam em séries de cidades diferentes; nenhuma chega ao mínimo, e a fome não é contada.

## Não verificado neste commit
- Salvar e reabrir a cada 1.999 h por 18.000 h: rodou até o fim, mas não li a comparação dos hashes; a repetição não coube.
- Testes de fundação, distorção, trajetória (fora o da correção), posicional, natureza e blocos do pacote: esgotaram o
  tempo sem resultado. Passaram em `8a7580678`.
- `tests/golden`, integração, LongRunning, `verify.sh`, CI, custo e tamanho dos fatos.
