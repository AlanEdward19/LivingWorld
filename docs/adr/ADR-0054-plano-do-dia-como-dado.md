# ADR-0054: plano do dia como dado (hábitos, antecipação e metas de gasto por cima da decisão por barra)

- **Status**: proposto
- **Data**: 2026-11-29
- **Decisores**: dono do projeto (orientação de 2026-11-29: "uma simulação realista do que uma pessoa real faria e como ela pensa"); rascunho por agente (AD-249)

## Contexto
O 11º teste de jogo (`playtest-ux-11.md`) marcou o casal como "boneco movido por barra": come só quando a fome cruza 45, janta à 00:30, sai para o turno com fome 13, junta R$ 3,8 mil sem querer nada,
o vizinho toca uma vez e some, o turno zera a diversão. O motor decide por utilidade e por cruzamento de limiar (`NeedCritical.seek`, `bedtime`, `leisure`); falta a camada que uma pessoa tem: hora habitual,
olhar o próximo compromisso e ter um motivo para gastar. Restrições: tudo em dado (`scenarios/catalog`), RNG semeado, sem LLM, sem dependência nova, sem encarecer o tick do mundo grande.

## Decisão
Uma camada de **plano do dia** por cima do que já existe, no mesmo bloco `NeedCritical` (`plan`), lida por `HomePlan` e chamada por `CriticalNeeds.OnWake`:
1. **Hábitos** com janela horária por pessoa (traços, sorteio semeado, folga) e nível de saciedade como única memória (sem estado novo).
2. **Antecipação** antes do próximo turno (`CareerWork.NextShift`): atende o que não aguenta até a volta.
3. **Metas de gasto** com motivo dito: o desejo (`when` sobre necessidade, posse, cônjuge, humor, traço) e a reserva vêm do dado; a compra usa os comandos do jogador (`buy`, `deliver`, `autoplace`,
   `sell`), então a moeda só muda de mão. O sorteio é `OneShot` por (pessoa, meta, dia).
4. **Vizinho com intenção persistente** (`VisitIntent` no livro, nulo até a primeira) e **humor no turno** (`awayMood`), os dois também em dado.
5. O despertar de quem já cruzou uma linha passa a tentar de novo a cada `plan.retryMin` (era uma hora).

## Alternativas consideradas
- Agenda fixa por profissão em código — contraria "regra em dado" e não varia por pessoa.
- Planejador de metas (GOAP) por NPC — caro por tick e opaco; o sandbox precisa só de janelas e cláusulas legíveis.
- LLM escolhendo o plano — proibido (`rules/llm-boundary.md`): o motor valida e aplica.

## Consequências
- **Positivas**: horário de refeição, antecipação e compra com motivo observáveis e testáveis; novo período ajusta o dia só editando JSON; sem custo no mundo grande.
- **Negativas / trade-offs**: mais despertares por NPC no sandbox (janelas, hora das compras, retry de 6 min); `Parcel` não guarda quem comprou (o presente é dado na compra, não na entrega).
- **Follow-ups**: aprovar o ADR; estender os hábitos para fora de casa (almoço no trabalho/mercado) e para o mundo grande só se medido; ligar para o vizinho (telefone) quando ninguém atende.
