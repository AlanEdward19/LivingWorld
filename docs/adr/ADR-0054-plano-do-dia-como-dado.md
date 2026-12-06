# ADR-0054: plano do dia como dado (hábitos, antecipação e metas de gasto por cima da decisão por barra)

- **Status**: Aceito com mudanças (2026-12-06, decisão do dono sobre a revisão da #277; implementado na #278)
- **Data**: 2026-11-29
- **Decisores**: dono do projeto (orientação de 2026-11-29: "uma simulação realista do que uma pessoa real faria e como ela pensa"); rascunho por agente (AD-249)

## Contexto
O 11º teste de jogo (`playtest-ux-11.md`) marcou o casal como "boneco movido por barra": come só quando a fome cruza 45, janta à 00:30, sai para o turno com fome 13, junta R$ 3,8 mil sem querer nada,
o vizinho toca uma vez e some, o turno zera a diversão. O motor decide por utilidade e por cruzamento de limiar (`NeedCritical.seek`, `bedtime`, `leisure`); falta a camada que uma pessoa tem: hora habitual,
olhar o próximo compromisso e ter um motivo para gastar. Restrições: tudo em dado (`scenarios/catalog`), RNG semeado, sem LLM, sem dependência nova, sem encarecer o tick do mundo grande.

## Decisão
Uma camada de **plano do dia** por cima do que já existe, em **bloco próprio do catálogo de vida (`DayPlan` em `home-life.json`, fora de `NeedCritical`)**, lida por `HomePlan`:
1. **Hábitos** com janela horária por pessoa (traços, sorteio semeado, folga) e nível de saciedade como única memória (sem estado novo).
2. **Antecipação** antes do próximo turno (`CareerWork.NextShift`): atende o que não aguenta até a volta.
3. **Metas de gasto** com motivo dito: o desejo (`when` sobre necessidade, posse, cônjuge, humor, traço) e a reserva vêm do dado; a compra usa os comandos do jogador (`buy`, `deliver`, `autoplace`,
   `sell`), então a moeda só muda de mão. O sorteio é `OneShot` por (pessoa, meta, dia).
4. **Vizinho com intenção persistente** (`VisitIntent` no livro, nulo até a primeira) e **humor no turno** (`awayMood`), os dois também em dado.
5. O despertar de quem já cruzou uma linha passa a tentar de novo a cada `plan.retryMin` (era uma hora).

## Mudanças aceitas (#278)
- **(a) Bloco próprio**: `DayPlan` é irmão de `NeedCritical`, não filho; o carregador (`HomePlanLoader`) valida com o caminho do campo e falha com mensagem.
- **(b) Fatores de urgência**: hábito e antecipação não chamam uso nenhum. `HomePlan.Pressures` devolve, por necessidade, a linha abaixo da qual ela pesa agora; a utilidade do mundo
  (`DecisionContext.PlanHungerLine`/`PlanThirstLine` em `EatUtilityOf`) e o `CriticalNeeds.OnWake` do sandbox consomem a mesma lista. Sem acoplamento escondido com `beforeShift`.
- **(c) Sem memória com efeito causal**: o que alimenta decisão é canônico (livro: `HabitsDone`, `VisitIntents` por domicílio, `Parcel.Buyer`) e entra no hash e no save. O que sobra em memória é conta
  pura com chave completa (`WindowKey`: plano, personalidade, carreira, nível, empregador); o humor do turno é lido na hora, sem memo; o próximo turno não tem memo.
- **(d) Aceite**: mesma seed dá o mesmo hash, outra dá outro, e salvar às 12h30 dá o mesmo mundo que seguiu rodando, com o plano ligado (`DayPlanDeterminismTests`).
- **(e) Degradação sob LOD (#257)**: o plano só existe para quem tem catálogo de necessidades (a casa simulada em detalhe). Em nível agregado (passo de 1 h) a janela do hábito vira "uma refeição
  na janela" (hora cheia que cai dentro dela, sem minuto), a antecipação vira o que o turno agregado já dá, e as metas de gasto viram uma chance por dia sobre o mesmo `When`, com a mesma reserva;
  os dados são os mesmos, só muda a resolução. Quem sai do detalhe leva o livro (`HabitsDone`, intenções) e o reabre sem perda.
- **Realismo**: antecipação por **projeção** ("vou ficar N h fora: chego à fome X?", margem em dado, o mesmo cálculo acorda no instante em que a resposta vira não); reserva = contas abertas e
  as que o livro emite nos próximos dias mais a folga do dado; o hábito lembra "já almocei hoje"; refeição do casal (`together` sobe a linha de quem vê o outro comer, `waitMin` espera).
- **Mesmo fator nos dois caminhos (#278, rodada 14)**: fome e sede entram na utilidade do mundo e no crítico do sandbox pela mesma `Pressures`; bexiga e higiene ficam **só no sandbox** porque o motor do mundo não tem ação de banheiro ou banho (a utilidade só pesa o que uma `ActionType` atende). Tempo de ida, uma compra por domicílio por dia (`GoalsBought`) e `HabitsDone` ordenado são canônicos; `NextWakeMs` e `Pressures` leem o mesmo `HabitView`. Ceia e `retryMin` voltaram a `NeedCritical`.
- **P2**: constantes de tempo, idade mínima, limites do humor (`awayMoodMin/Max`) e idade da intenção (`retry.maxAgeHours`) em dado; textos em dado (`DayPlan.texts`, `retryWhy.*`);
  o porquê da visita é um código; o pedido do plano é marcado pelo comprador (`Parcel.Buyer`), não por texto, e o presente vale na entrega.

- **Rodada 15 (#279)**: `pastimes` (a tarde livre), `helpShare`/`save`/`saveDays` (o dinheiro circula), cláusulas `unemployed`/`employed`/`moment`, e a utilidade do plano com o mesmo fator no motor e no sandbox. Mesma regra: dado, RNG semeado, estado no livro canônico (`GoalSavings`).
- **Revisão da rodada 15 (#279)**: a candidatura vem só do passatempo por vontade (`BodyTask.Auto`) e pelo caminho do jogador (a vaga por salário, chance e ida; `pickCommuteWeight`); a taxa de vigília é guardada (`AwakeDecayRate`) e o fator do sono só se aplica sobre ela; `minAgeYears` e os tipos `use`/`talk`/`visit` dos passatempos são dado; a intenção social velha cai em qualquer ação que não seja a ida (também no mundo grande: goldens refeitos); `joinEarlyMin` junta as refeições do casal; o motor diz o rumo e a pegada do carro parado; a poupança nascida de um momento dura até `saveDays`; a ajuda do cônjuge e o fim da poupança valem para a compra do jogador; o passatempo só cede a comando válido; a louça depende do momento causal (`pots-dirty`, `plates-dirty`).
- **Rodada 15c (#279)**: idade de trabalhar em dado (`Careers.rules.minWorkAgeYears`/`maxWorkAgeYears`; cláusula `workingAge`), a ida à candidatura de quem o motor conduz é viagem de verdade (sai, espera no empregador, volta; entrevista só com o corpo lá); `Visits.RetryAtMs` só acorda de dia, em casa e com a intenção viva; a ida de companhia completa (e não invalida) a intenção ao chegar e conversar; a louça é **marca da casa** (`DayPlan.marks`, `sink-dirty`; sai o humor pessoal `pots-dirty`/`plates-dirty`); o desejo aberto vale igual no ranking e na iniciativa, para todos; `PlainPaids` (turno pago até aqui), `togetherWindowMin` e o nome do passatempo de visita em dado.

## Alternativas consideradas
- Agenda fixa por profissão em código — contraria "regra em dado" e não varia por pessoa.
- Planejador de metas (GOAP) por NPC — caro por tick e opaco; o sandbox precisa só de janelas e cláusulas legíveis.
- LLM escolhendo o plano — proibido (`rules/llm-boundary.md`): o motor valida e aplica.

## Consequências
- **Positivas**: horário de refeição, antecipação e compra com motivo observáveis e testáveis; novo período ajusta o dia só editando JSON; sem custo no mundo grande.
- **Negativas / trade-offs**: mais despertares por NPC no sandbox (janelas, hora das compras, retry de 6 min) e mais atividade real (+10 a 19% de CPU, +15% de bytes por NPC-ciclo contra a base da #277; as funções do plano são ~4%).
- **Follow-ups**: estender os hábitos para fora de casa (almoço no trabalho/mercado) e para o mundo grande só se medido; ligar para o vizinho (telefone) quando ninguém atende.
