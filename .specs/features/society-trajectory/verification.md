# Verificação independente: trajetória da sociedade, fatias A e D (issue #125)

**Veredito: PASS.** Commit `057ea2fb`. Esta passada conferiu só o que mudou desde `b60a8121`, que reprovou por falta de teste em duas linhas de
`FactText.cs`. As duas agora têm teste (`FactTextTests.cs`), e apagar qualquer uma reprova. O que não mudou vale do parecer em `b60a8121`.

## Critérios

| Critério | Resultado | Evidência (`SocietyTrajectoryTests.cs`, salvo indicação) |
|---|---|---|
| 1 a 11 | PASS | os testes continuam passando; as mutações deles são do parecer em `22a30473` e não foram repetidas |
| 12. Fato preso à pessoa errada fora dos relatos, da biografia e do diário | PASS | `The_tales_leave_out…`, `Every_kind_heavy_enough…`, `After_the_dead_go_to_the_archive…`, `The_death_of_who_came_back…`; corridas abaixo |
| 13. Crônica e biografia em frase, sem registro cru | PASS | `Biography_and_chronicle_say…` e os dois de `FactTextTests.cs` (integração): data, registro cru, crime sem nome, fato alheio sem nome e arquivado com nome |

O diário não tem teste próprio do filtro: ele lê `NpcBiographyQuery.Timeline` (`PlayerDiary.cs:44`), e é lá que o filtro está provado.

## Falhas das passadas anteriores, resolvidas

- `3ebdcc75`: a morte de bicho ou planta passava a ser da pessoa de mesmo número depois que ela ia para o arquivo frio. Vale agora a data guardada no
  arquivo; o teste reprova as sete mutações do ramo.
- `b60a8121`: nome em fato alheio e nome de quem foi arquivado, sem teste. Resolvido.
- `057ea2fb`, com a #217: quem morreu e voltou à vida mantém a morte de antes. A conta dos dias é a mesma de quem emite (`Resurrection.cs:118`).

## Lista de tipos, conferida no enum e em quem emite

- Todo tipo que alcança 0,4 está do lado certo: os que começam por outro número estão na lista, 28 são emitidos com o id da pessoa primeiro, e
  `CompensatingCorrection` começa pelo id do fato, mas é gravada já com as pessoas certas.
- `SkySign`, `WindStorm` e `OutbreakEnded` chegam no máximo a 0,39: hoje não viram fato, e estar na lista é só precaução.
- Os ids do céu são texto (`impact-…`, `storm-…`, `end-…`), então o fato do céu sai sem pessoa nenhuma. O caso "impacto 9 = pessoa 9" não acontece hoje.
- Os seis tipos de poder que estavam na lista por engano saíram dela.
- Tipos da #217: `DeadReturned` (alcança 0,4), `EstateReclaimed`, `GhostNoticed`, `GhostDeparted` e `PastLifeRecalled` começam por pessoa, e
  `HouseAbandoned`, pela casa: todos do lado certo. Fora `DeadReturned`, nenhum chega a 0,4 (no máximo 0,39).

## Corridas (em `b60a8121`)

Cada fato comparado com o sistema que o emitiu, a cada 5 anos, com limiar 0,4:

| Mundo | Fatos | De outro dono | Errado que passou | Certo cortado | Registro cru |
|---|---|---|---|---|---|
| vila de código, semente 1, 25 anos, com bicho e planta, 59 arquivados | 1283 | 833 | 0 | 0 | 0 |
| `default.json`, semente 42, 15 anos, 4 arquivados | 32 | 0 | 0 | 0 | 0 |

Nenhum relato veio de fato errado. `default.json` não tem bicho nem planta; só a vila de código os semeia. Nenhuma das duas teve evento do céu.

## Mutações (uma compilação, ligadas por variável de ambiente; todas desfeitas)

- **Reprovam, em `b60a8121`:** `AreRight` sempre verdadeiro; sem filtro no relato; sem filtro na biografia; morto sem conferir a data; no arquivo frio,
  sem consultar, sempre verdadeiro e sempre falso; sem o arquivo, sempre verdadeiro, sempre falso, sem `NextNpcId` e sem o peso; dia, mês e ano;
  crime com nome; sem nomes; registro cru na afirmação e na prosa.
- **Reprovam, em `3ebdcc75` (trecho igual):** tirar da lista `SkySign`, `AsteroidImpact`, `GridFailure`, `WorldEnded`, `WindStorm`, `OutbreakStarted`,
  `OutbreakEnded`, `Evicted` e `FactRecorded`; a lista sempre errada; sem comparar o número; sem o caso doença = doente; cria, ninhada e muda; morto sempre certo.
- **Reprovam, em `057ea2fb`:** as duas linhas de `FactText.cs`; sem a volta à vida; volta sem conferir os dias.
- **Sobrevive por ser redundante:** volta sem conferir quem. `HistoryIndex.ByEntity` já só devolve as voltas daquela pessoa.
- **Sobrevivem sem efeito hoje:** tirar da lista `VentureFounded`, `WorkplaceBankrupt`, `RentUnpaid` e `LoanDefaulted` (não
  alcançam 0,4); não juntar nomes repetidos.

## Comandos (sem mutação)

| Comando | Commit | Resultado |
|---|---|---|
| `bash scripts/build.sh` | `057ea2fb` | EXIT=0 |
| `bash scripts/test.sh --no-build`, filtro SocietyTrajectory | `057ea2fb` | 59 passaram, 0 falharam |
| `bash scripts/test.sh --project integration --no-build`, filtros FactText e Narrative | `057ea2fb` | 29 passaram, 0 falharam |
| unit, filtros History, Narrative, Diary e PlayerGoals | `b60a8121` | 279 passaram, 0 falharam, 2 pulados |
| integração, filtros Narrative, History e PlayerGoals | `b60a8121` | 40 passaram, 0 falharam |
| `bash scripts/verify.sh` | `057ea2fb` | **pendente do CI do PR**; não foi rodado aqui |

## Limites e observações

- Cada morte por doença grava dois fatos (`OutbreakSystem.cs:70` e `:71`), e a crônica e a biografia repetem a mesma frase. Já era assim antes desta entrega.
- A crônica da cidade ainda conta a morte de bicho ou planta como "Um habitante faleceu", sem nome. O critério 12 só cobre relatos e biografia.
- Crime sai sem nome na frase, mas a biografia de quem o cometeu lista o crime entre os fatos dela.
- Custo do motor, medido pelo autor em `b60a8121` e não repetido aqui: 2,10 contra 2,24 µs por NPC-tick, alocação igual (3 rodadas alternadas).
- Os hashes do mundo e as fatias B e C não foram verificados nesta passada. A volta à vida só foi provada em teste montado.
