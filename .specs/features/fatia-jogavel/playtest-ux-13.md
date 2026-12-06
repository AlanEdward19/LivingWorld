# 13º teste de jogo do sandbox do casal (#246, issue #279 "o casal quase passa, o mundo não", 2026-12-06)

Parte do 12º teste ([playtest-ux-12](playtest-ux-12.md)). Tudo em dado; o mundo grande não muda (hash do cenário padrão igual, custo igual).
**[ao vivo]** = visto pela API/cliente; **[teste]** = só em teste de unidade; **[feito]** = corrigido aqui, com teste que falha sem a correção.

## P1 — realismo de pensamento
1. **Seu Joaquim morria de sono em salto** [feito, teste]: a intenção social velha cede a necessidade urgente (`BehaviorDecisionSystem`, só no sandbox).
2. **Ofício comum perdia saúde** [feito, teste]: pausas e antecipação valem para todo emprego (`plainShift` em dado; `HomePlan.ShiftNet`).
3. **Marina parada 6,5 h** [feito, teste]: `DayPlan.pastimes` (TV, sofá, jornal de vagas, louça), ociosidade 83% para menos de 35%.
4. **Dinheiro sem destino** [feito, testes]: ajuda do cônjuge (`helpShare`), guardar para a meta (`GoalSavings`), metas que renovam e desejo vindo do momento vivido.

## P2 — polimento
5. Campainha: a esposa acordada em casa atende quando a espera do jogador acaba (`partnerAnswers`) [feito, teste].
6. Sono com metabolismo próprio (`SleepHungerFactor`, `SleepThirstFactor`) [feito, teste].
7. Vaga do carro cabe na rua (pegada, `parkSearchCells`) [feito no motor, teste]. **Falta**: `parked_heading` do cliente ainda escolhe o rumo do desenho.
8. Refeição em casal: `together` + `WakeNow`, e a espera do outro [feito, testes].
9. Estado inicial pela hora (`NeedStartCurve`) [feito, teste].

## Efeitos nos testes antigos (decisão de realismo, não regressão)
Café da manhã passou a `below 88` (o sono mais lento deixa a fome alta às 07h). O corpo livre agora decide ao fim de cada uso: testes que supunham o corpo parado desligam o livre-arbítrio ou olham só o uso que importa. Desejos de conversa saem mais devagar com a casa mais ocupada (Playtest7: 5 dias em vez de 3).

## Aceite
30 dias de salto com todos vivos, saúde mínima 70, empregados e sem faltas: 3 sementes x com e sem corpo (`Playtest16Tests`). Medidas e gates: ver `docs/domain/day-plan.md` e o relatório da entrega.
