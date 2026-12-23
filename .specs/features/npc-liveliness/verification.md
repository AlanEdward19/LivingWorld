# Verificação: índice de vivacidade dos NPCs (#143)

Verificador independente, em 2026-12-23. Commit `12c2e1d8ca43d05c1ba2463bc72c057fe5888dda`, diff `origin/main...HEAD`. A verificação anterior
(commit `c10c60fc`) reprovou só o critério 5, por falta de teste. O que vem dela está marcado "anterior"; o resto foi refeito aqui.

**Veredito: PASS.** O FAIL do critério 5 está resolvido e o commit não mudou nenhum número gravado.

## Critérios do plano

| # | Critério | Resultado | Evidência |
|---|---|---|---|
| 1 | Régua com mediana e faixa de 20 sementes, dois cenários | PASS | `world-baselines.sh`: as 20 sementes dos dois cenários dão os números gravados, também semente a semente |
| 2 | Mesma semente, mesmos números em dois processos | PASS (anterior) | `LivelinessProcessTests` reprova com o id do processo somado a uma métrica; o commit não toca nisso |
| 3 | Hash igual com e sem observador; nada contado sem ele | PASS (anterior) | Reprova com uma decisão trocada durante a escuta. O commit só move a condição do laço para `IsOutside`, que não escreve |
| 4 | Ocioso abaixo e ao acaso acima, por linha da tabela | PASS | Dez métricas escritas à mão no teste; tirar uma de `Sentinels` reprova. Trocar cada métrica por valor fixo: anterior |
| 5 | Vila pior é desvio (população, emprego, despensa, fome, despertares) | PASS | Era o FAIL: inverter ou tirar despensa, fome ou despertares agora reprova (3 a 4 testes cada) |
| 6 | Seção "indivíduos" e desvios no `civ-report`; outra corrida não é comparada | PASS (anterior) | Esconder a seção ou os desvios reprova. O commit não toca em `Describe` nem em `Run` |
| 7 | 20 sementes em `Category=Scenario`; conta e mutações no gate | PASS | 69 testes de vivacidade no gate, sem simular as 20 sementes |
| 8 | 18 de 20 sementes; extinta; métrica que sumiu | PASS (anterior) | Mutações da regra reprovam; `Compare` não mudou |
| 9 | Não regrava com desvio sem motivo | PASS | Comando real, abaixo. O script não mudou desde a prova de ponta a ponta anterior |
| 10 | Documento com cada métrica, até 100 linhas | PASS | 69 linhas; agora diz que `guard_wakes_without_effect` não dá alarme |

## Mutações (aplicadas, compiladas e desfeitas)

| Mutação | O que reprovou |
|---|---|
| Inverter o lado de `guard_pantry_days`, `guard_hunger_deaths`, `guard_wakes_per_day` | 3, 4 e 3 testes |
| Tirar cada uma das três de `OneSided` | 3, 4 e 3 testes |
| Tirar `sync_peak`; tirar `peer_distance` de `Sentinels` | 2 testes em cada |
| Recusa sai 0; `-` vale como motivo; a recusa escreve no arquivo | 1 teste em cada (`The_recording_command_refuses...`) |
| Parente próximo conta como laço de fora; mesma casa ignorada; casa **e** trabalho exigidos juntos | 1 teste em cada (`Family_and_housemates...`) |
| Mesmo trabalho ignorado (`LivelinessObserver.cs:198`) | Nenhum dos 69. A régua acusa: `bonds_outside` da vila vai de 0,238 para 4,455 |
| Cônjuge ignorado; pai e filho pelo lado do pai ignorados; irmão só de pai ignorado (`:201-202`) | **Nada nos 69** (observação 1) |
| Todo laço conta como de fora (`:190`) | Nenhum dos 69. Não medido na régua: `bonds_outside` viraria `bonds`, 6,292 contra 0,238 |
| Sem a guarda de casa nula (`:198`) | Nada nos 69 (observação 1) |

## Comando `liveliness-record` (binário limpo, pasta à parte)

| Relatório | Motivo | Saída | Arquivo |
|---|---|---|---|
| 0,5 dia de despensa a menos por semente | `-` | 3, com `DESVIO guard_pantry_days ... pior em 20 de 20 sementes` | mesmo sha256 |
| 0,5 dia de despensa a mais por semente | `-` | 0 | regravado |
| 0,5 dia a menos | texto | 0 | regravado, com motivo e desvio em `LastAccepted` |

A tela da recusa não diz mais "regravado sem comparar": diz "sem comparação, porque…".

## Gates (código sem mutação)

- `bash scripts/verify.sh`: saída 0; Unit 7282 passaram, 0 falharam, 4 pulados; lint OK.
- `bash scripts/world-baselines.sh --no-build`: saída 0; Unit 4 de 4, LongRunning 6 de 6. O commit não altera nenhum arquivo de `tests/baselines`.
- Custo do motor não foi medido de novo: vale o número do autor no plano (98,3% e 100,0%). Cliente Godot não foi tocado.

## Limite conhecido e aceito

A faixa de `test-civilization.json` não serve de régua enquanto alguma semente se extingue (PR 773). Está declarado, e o PR usa `Refs #143`.

## Observações

1. O teste de parentesco só cobre mãe, filho e irmão por parte de mãe. Cônjuge, pai e irmão só de pai não têm prova própria, nem a guarda
   de casa nula. Pela medida anterior, o parentesco inteiro não move nenhum número gravado hoje.
2. A `main` andou (`6289bc50`) e mudou o mundo: diversidade, trocas de ação e goldens foram regravados lá. A junção não dá conflito de
   texto, mas `npc-liveliness.json` é do mundo antigo: junte a `main`, rode `refresh-world-hashes.sh` e o `world-baselines.sh` antes do merge.
3. `life_crime_suffered` conta furto que falhou e `life_venture` conta oficina reaberta (`LivelinessObserver.cs:87-93`); o documento não diz.
