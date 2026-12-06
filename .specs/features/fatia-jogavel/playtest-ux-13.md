# 13º teste de jogo do sandbox do casal (#246, issue #279 "o casal quase passa, o mundo não", 2026-12-06)

Parte do 12º teste ([playtest-ux-12](playtest-ux-12.md)). Tudo em dado; o mundo grande mudou duas vezes de propósito (intenção social velha; 15c: intenção de companhia completa ao conversar e desejo aberto igual para todos), com goldens refeitos e custo igual.
**[ao vivo]** = visto pela API/cliente; **[teste]** = só em teste de unidade; **[feito]** = corrigido aqui, com teste; o teste só vale como prova onde diz "conferido sem a correção" (o teste falhou ao desfazê-la).

## P1 — realismo de pensamento
1. **Seu Joaquim morria de sono em salto** [feito, teste]: a intenção social velha cede a necessidade urgente (`BehaviorDecisionSystem`, só no sandbox).
2. **Ofício comum perdia saúde** [feito, teste]: pausas e antecipação valem para todo emprego (`plainShift` em dado; `HomePlan.ShiftNet`).
3. **Marina parada 6,5 h** [feito, teste]: `DayPlan.pastimes` (TV, sofá, jornal de vagas, louça), ociosidade 83% para menos de 35%. Revisão: jornal ordenado não candidata sozinho, vaga escolhida por salário, chance e ida; idade em dado; um só ranking com a conversa e a visita; louça só depois de sujar [conferidos sem a correção]. 15c: a louça é da casa (`sink-dirty`: cozinhar e comer sujam de verdade, lavar limpa para todos, não vence); idoso e menor não se candidatam; quem o motor conduz vai ao empregador e volta (corpo fora de casa, entrevista só lá).
4. **Dinheiro sem destino** [feito, testes]: ajuda do cônjuge (`helpShare`), guardar para a meta (`GoalSavings`), metas que renovam e desejo vindo do momento vivido.

## P2 — polimento
5. Campainha: a esposa acordada em casa atende quando a espera do jogador acaba (`partnerAnswers`) [feito, teste].
6. Sono com metabolismo próprio (`SleepHungerFactor`, `SleepThirstFactor`) [feito, teste].
7. Vaga do carro cabe na rua (pegada, `parkSearchCells`) e o motor diz o rumo (`HomeCarView.Heading`/`Footprint`); o cliente só desenha [feito, testes C# e do cliente; conferido sem a correção].
8. Refeição em casal: `together` + `WakeNow`, a espera do outro e entrar até `joinEarlyMin` antes da janela quando o cônjuge acabou de começar: de 123, 115 e 82 min de diferença para 17 de 19 refeições juntas em 8 dias (≤30 min, contra 16 sem a correção; os outros dois casos são o cônjuge sem fome na hora) [feito, conferido sem a correção].
9. Estado inicial pela hora (`NeedStartCurve`) [feito, teste].

## Efeitos nos testes antigos (decisão de realismo, não regressão)
Café da manhã passou a `below 88` (o sono mais lento deixa a fome alta às 07h). O corpo livre agora decide ao fim de cada uso: testes que supunham o corpo parado desligam o livre-arbítrio ou olham só o uso que importa. O corpo livre também puxa conversa e age pelo desejo aberto (Playtest7 volta a 3 dias).

## Aceite
30 dias de salto com todos vivos, saúde mínima 70, empregados e sem faltas: 3 sementes x com e sem corpo (`Playtest16Tests`). Medidas e gates: ver `docs/domain/day-plan.md` e o relatório da entrega.
