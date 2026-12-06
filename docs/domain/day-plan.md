# O plano do dia: hábitos, antecipação e compra com motivo (#277, #278, AD-249, AD-250)

O casal do sandbox agia quando uma barra cruzava uma linha: comia na fome 45, jantava à 00:30, saía para o turno com fome 13, acumulava R$ 3,8 mil sem querer nada. Uma pessoa de verdade
tem hora de comer, pensa no que vem a seguir e gasta por um motivo. **Nada disto está no código**: o bloco `DayPlan` de `scenarios/catalog/home-life.json` (irmão de `NeedCritical`) diz as horas,
os níveis e os desejos; o motor só lê a hora do mundo, o estado e a personalidade, e sorteia pelo RNG semeado. Sem LLM. Decisão: [ADR-0054](../adr/ADR-0054-plano-do-dia-como-dado.md) (aceito com mudanças).

## Quem vive isto
Só quem tem catálogo de necessidades (o sandbox, `npc.ExtraNeeds`) e livre-arbítrio: o parceiro do motor e o corpo conduzido solto. O mundo grande não paga nada (`HomePlan.Of` nulo
sem o bloco; `profile.sh --pop 300` igual). Código: `HomePlan.cs`, `HomePlanLoader.cs` (valida com o caminho do campo: erro de tipo, faixa ou móvel inexistente recusa o cenário com a mensagem).

## Um só caminho: fatores de urgência
`HomePlan.Pressures(world, npc, now)` devolve, por necessidade, a **linha abaixo da qual ela pesa agora** e o hábito que a pede. Dois consumidores, a mesma lista: a utilidade de comer/beber do mundo
(`DecisionContext.PlanHungerLine`/`PlanThirstLine` → `PlannedDeficit`) e o `CriticalNeeds.OnWake` do sandbox (`SeekLines`, junto da faixa `seek`). Nenhum chama o uso direto; o hábito e a
antecipação não têm ordem própria nem gancho no turno. `NextWakeMs` diz quando olhar de novo (começo da janela, instante em que a necessidade cruza a linha), nunca de 10 em 10 minutos.

## Hábitos (`DayPlan.habits`)
`{id, name, need, from, to, below, shiftMin, dayOffMin, traits, together, waitMin}`: dentro da janela `from..to` a pessoa atende `need` se está **abaixo de `below`** e **ainda não cumpriu o hábito hoje**.
"Já almocei hoje" é estado do livro (`HabitsDone`: pessoa, hábito, dia, instante), canônico, salvo e no hash; `NoteServed` o marca quando a necessidade é atendida dentro da janela.
A janela é da pessoa: `traits` (peso × (traço−50)/50 × `shiftMin`), um sorteio fixo por pessoa e hábito e outro menor por dia (`jitterMin`, `dayJitterShare`), e a folga (`dayOffMin`). Tudo
conta pura (chave `WindowKey`: plano, personalidade, carreira, nível, empregador; muda um, a conta refaz). A janela de ontem, de hoje e de amanhã valem (virada do dia).
**Refeição do casal**: `together` sobe a linha de quem vê o cônjuge de ter comido há pouco (come junto); `waitMin` faz esperar o cônjuge cuja janela abre em até esse tempo, se a fome ainda não apertou.
Quem está **fora de casa** volta quando o hábito chama (`HomePlan.CallsHome`). A **ceia** é dado: `bedtime.before.hunger`.

## Antecipação por projeção (`DayPlan.anticipate`)
`{leadMin, margin}`: até `leadMin` minutos antes de **sair para o turno** (`CareerWork.NextShift`, sem memória) cada necessidade tem a linha `margem − variação até a volta`, onde a variação é
a queda (taxa × horas fora, ida e volta inclusas) mais o que o cargo dá por hora (`awayEffects`) e as pausas (`breaks`). "Vou ficar 9 h fora: chego à fome 55?" Se não, cuida já, a mais baixa primeiro, na fila.
A "rotina de trabalho" (`careDuring`, dado) não prende quem está em casa.

## Metas e compra com motivo (`DayPlan.goals`)
`{checkHour, windowHours, reserve, minAgeYears, traitScale, billsAheadDays, maxPending, items}`; cada item `{id, buy, chance, traits, when[], reason, room?, replaces?, gift?}`. Na hora das compras,
**em casa**, quem tem a idade mínima (dado) pesa os desejos: o `when` vale, a carteira passa da **reserva** (contas abertas com multa, mais as que o livro emite nos próximos `billsAheadDays` dias,
mais a folga `reserve` do dado) mais o preço, e o sorteio do dia (**um por casa, meta e dia**) deixa. Compra pelo caminho do jogador (`buy`, `deliver`, `autoplace`, `sell`), então a moeda só muda de mão.
O pedido leva `Parcel.Buyer` (quem comprou): só os pedidos marcados são entregues e postos no lugar pelo morador, e o `gift` vale **na entrega**, para o cônjuge de quem comprou. Peça que substitui outra
confere que a nova cabe com a velha fora **antes** de vendê-la; em uso, espera `placeRetryMin` (sem acordar a cada minuto). O motivo sai dito no livro de avisos (`DayPlan.texts`).

## O vizinho tem intenção (`VisitIntent`)
Quem toca e não é atendido, ou é recusado por motivo passageiro, guarda a intenção **por domicílio** (`HomeId`, `FromHome`): tentar um morador ou outro da mesma casa é a mesma intenção. O porquê é um
**código** (`noAnswer`, `refused`); o texto sai de `Social.retry` + `texts.retryWhy.*`. Tenta de novo a cada `afterMin`, `maxTries` vezes, até `untilHour`, `maxAgeHours` no máximo; desiste lembrando
por `memoryHours`. `Visits.Prune` (uma vez por dia) tira a intenção de quem morreu, se mudou ou de casa sem morador vivo.

## O turno cansa de um jeito por ofício e humor (`awayMood`)
`Careers.rules.awayMood` e `careers[].awayMood`: o que o turno dá por hora vale 1 + peso × (humor − 50)/50, limitado por `awayMoodMin`/`awayMoodMax` (dado, 0,2 a 2). O humor é lido na hora (sem memória).

## Custo (medido, contra `bc2fdc8f`, alternado)
- **Mundo grande** (`profile.sh --pop 300 --ticks 720`): 5,54 e 5,48 µs/NPC-tick na base, 5,52 e 5,46 no plano; 78 B/NPC-tick nos dois.
- **Sandbox** (casal e três vizinhos, 20 dias a 5 min, 5 repetições): base 36 µs (mínimo) e 52 (mediana), 71,3 KB por NPC-ciclo; plano 43 e 57 µs, 82,2 KB. As funções do plano somam ~2 µs
  (4%, `Pressures` 0,6, `NextWakeMs` 0,4, `Goals` 0,9); o resto é atividade real a mais (mais comida, compras, avisos). Ruído da máquina compartilhada: ±10%.

## Ver também
[needs-and-objects.md](needs-and-objects.md) · [meal-routine.md](meal-routine.md) · [buy-and-build.md](buy-and-build.md) · [neighbors-and-visits.md](neighbors-and-visits.md) · [careers-and-bills.md](careers-and-bills.md)
