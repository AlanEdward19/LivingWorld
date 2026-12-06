# O plano do dia: hábitos, antecipação e compra com motivo (#277, #278, AD-249, AD-250)

O casal do sandbox agia quando uma barra cruzava uma linha: comia na fome 45, jantava à 00:30, saía para o turno com fome 13, acumulava R$ 3,8 mil sem querer nada. Uma pessoa de verdade
tem hora de comer, pensa no que vem a seguir e gasta por um motivo. **Nada disto está no código**: o bloco `DayPlan` de `scenarios/catalog/home-life.json` (irmão de `NeedCritical`) diz as horas,
os níveis e os desejos; o motor só lê a hora do mundo, o estado e a personalidade, e sorteia pelo RNG semeado. Sem LLM. Decisão: [ADR-0054](../adr/ADR-0054-plano-do-dia-como-dado.md) (aceito com mudanças).

## Quem vive isto
Só quem tem catálogo de necessidades (o sandbox, `npc.ExtraNeeds`) e livre-arbítrio: o parceiro do motor e o corpo conduzido solto. O mundo grande não paga nada (`HomePlan.Of` nulo
sem o bloco; `profile.sh --pop 300` igual). Código: `HomePlan.cs`, `HomePlanLoader.cs` (valida com o caminho do campo: erro de tipo, faixa ou móvel inexistente recusa o cenário com a mensagem).

## Um só caminho: fatores de urgência
`HomePlan.Pressures(world, npc, now)` devolve, por necessidade, a **linha abaixo da qual ela pesa agora** e o hábito que a pede. Dois consumidores, a mesma lista: a utilidade de comer/beber do mundo
(`DecisionContext.PlanHungerLine`/`PlanThirstLine` → `PlannedDeficit`) e o `CriticalNeeds.OnWake` do sandbox (`SeekLines`, junto da faixa `seek`). Fome e sede pesam igual nos dois; **bexiga e higiene só no sandbox**: o motor do mundo não tem ação de banheiro nem banho (`ActionType` só tem Eat, Sleep, Work…), então não há onde a linha pesar. A ceia e o `retryMin` do crítico são de `NeedCritical` (não dependem do `DayPlan`). Nenhum chama o uso direto; o hábito e a
antecipação não têm ordem própria nem gancho no turno. `NextWakeMs` diz quando olhar de novo (começo da janela, instante em que a necessidade cruza a linha), nunca de 10 em 10 minutos.

## Hábitos (`DayPlan.habits`)
`{id, name, need, from, to, below, shiftMin, dayOffMin, traits, together, waitMin}`: dentro da janela `from..to` a pessoa atende `need` se está **abaixo de `below`** e **ainda não cumpriu o hábito hoje**.
"Já almocei hoje" é estado do livro (`HabitsDone`: pessoa, hábito, dia, instante), canônico, salvo e no hash, ordenado (busca binária); `NoteServed` o marca **no ponto onde a necessidade é atendida** (comer: caminho do mundo e ordem do jogador; pausa do turno em `ApplyAway`; uso de móvel em `ObjectUsage.Apply`), só na primeira vez do dia e dentro da janela. `HomePlan.Prune` (diário) tira morto e hábito que o plano não tem mais.
A janela é da pessoa: `traits` (peso × (traço−50)/50 × `shiftMin`), um sorteio fixo por pessoa e hábito e outro menor por dia (`jitterMin`, `dayJitterShare`), e a folga (`dayOffMin`). Tudo
conta pura (chave `WindowKey`: plano, personalidade, carreira, nível, empregador; muda um, a conta refaz). `Pressures`, `NoteServed` e `NextWakeMs` olham o mesmo recorte (hoje e amanhã, `HabitView`), então ninguém acorda por uma janela que a pressão não vê. O carregador recusa o plano cuja soma de deslocamentos (traços, sorteio, folga) tira a janela do dia (`from − desloc ≥ 0`, `to + desloc + dayOffMin ≤ 24`).
**Refeição do casal**: `together` sobe a linha de quem vê o cônjuge de ter comido há pouco (come junto); `waitMin` faz esperar o cônjuge cuja janela abre em até esse tempo, se a fome ainda não apertou.
Quem está **fora de casa** volta quando o hábito chama (`HomePlan.CallsHome`). A **ceia** é dado: `bedtime.before.hunger`.

## Antecipação por projeção (`DayPlan.anticipate`)
`{leadMin, margin}`: até `leadMin` minutos antes de **sair para o turno** (`CareerWork.NextShift`, sem memória) cada necessidade tem a linha `margem − variação até a volta`, onde a variação é
a queda (taxa × horas fora, ida e volta inclusas) mais o que o cargo dá por hora (`awayEffects`) e as pausas (`breaks`). "Vou ficar 9 h fora: chego à fome 55?" Se não, cuida já, a mais baixa primeiro, na fila.
O tempo de ida é **canônico** (`CareerJob.CommuteMs`, com casa, empregador e dia; renova na contratação e uma vez por dia), não memória. A "rotina de trabalho" (`careDuring`, dado) não prende quem está em casa.

## Metas e compra com motivo (`DayPlan.goals`)
`{checkHour, windowHours, reserve, minAgeYears, traitScale, billsAheadDays, maxPending, items}`; cada item `{id, buy, chance, traits, when[], reason, room?, replaces?, gift?}`. Na hora das compras,
**em casa**, quem tem a idade mínima (dado) pesa os desejos: o `when` vale, a carteira passa da **reserva** (contas abertas com multa, mais as que o livro emite nos próximos `billsAheadDays` dias,
mais a folga `reserve` do dado) mais o preço, e o sorteio do dia (**um por casa, meta e dia**) deixa. **Uma compra por domicílio por dia** (`GoalsBought` no livro: o cônjuge não compra outra); fora de casa nada se faz (nem o pedido nem pôr a peça), e o despertar do depósito é a volta do turno, não o minuto seguinte. Compra pelo caminho do jogador (`buy`, `deliver`, `autoplace`, `sell`), então a moeda só muda de mão.
O pedido leva `Parcel.Buyer` (quem comprou): só os pedidos marcados são entregues e postos no lugar pelo morador, e o `gift` vale **na entrega**, para o cônjuge de quem comprou. Peça que substitui outra
confere que a nova cabe com a velha fora **antes** de vendê-la; em uso, espera `placeRetryMin` (sem acordar a cada minuto). O motivo sai dito no livro de avisos (`DayPlan.texts`).

## A tarde livre e o dinheiro que circula (#279, AD-252)
**Passatempos** (`DayPlan.pastimes`): na janela `from..to`, a cada `checkMin`, quem está **dentro de casa**, à toa, com a idade `minAgeYears` (dado: o idoso também tem tarde livre), com o corpo livre e sem turno nas próximas `leaveSlackMin`, pesa num **só ranking** os itens `{id, kind, use|name, weight, need?, perDeficit, when[]}`: `use` (TV, sofá, jornal de vagas se desempregado, a louça só com o momento `pots-dirty`/`plates-dirty` de quem cozinhou ou comeu e sem `tidy-home`), `talk` (puxar conversa com o cônjuge; um desejo aberto de gesto, como abraçar, tem peso triplo e vale mesmo sem solidão) e `visit` (ver um vizinho). Sorteia pelo RNG do mundo e marca `BodyTask.Auto` (também ao chegar na peça): só um comando que **vale** (uso, ir até, campainha) larga o passatempo; um comando recusado não tira ninguém da TV. Fim do uso acorda o corpo livre (`WakeNow`); o jornal lido **por vontade** leva à candidatura (`applyAfterSearch`, `CareerWork.Pursue`: a vaga que mais convém por salário, chance e ida, a ida ao empregador e o horário dele, o mesmo caminho do jogador); a leitura mandada pelo jogador só lista as vagas. Só o corpo conduzido anota no livro.
**Dinheiro** (`DayPlan.goals`): `helpShare` é a parte da carteira do cônjuge **em casa** que ele põe para completar a compra (a moeda só muda de mãos; o aviso "ajudou"). `save: true` faz a casa **guardar** para a meta que não cabe agora (`GoalSavings` no livro, canônico, vence em `saveDays`): as outras compras respeitam a reserva mais o preço, e a que guarda não sorteia de novo. Metas com `max` renovam (planta, poltrona); desejos nascem da experiência com a cláusula `moment` (dormiu mal troca a cama; tédio compra TV ou estante). As cláusulas `unemployed`, `employed` e `moment` valem também nos passatempos.
**O resto do dia**: o sono tem metabolismo (`SleepHungerFactor`/`SleepThirstFactor`: 35% e 45% dormindo); quem grava a taxa (lactação, poder) grava a de vigília e `Npc.AwakeDecayRate` a devolve, então `PlainNet`/`ShiftNet` e a volta ao acordar usam sempre a de vigília. A barra de partida segue a hora (`NeedStartCurve`). A esposa em casa atende a porta quando a espera do jogador acaba (`Social.visits.partnerAnswers`). **Refeição junta**: quem o motor conduz entra até `joinEarlyMin` antes da janela se o cônjuge em casa acabou de começar a mesma refeição (os dois começam juntos; quem não tem fome na hora come quando tem). O fim do turno comum fora da hora cheia paga o pedaço final (`CareerWork.ClosePlain`). Uma ação que cedeu a uma necessidade e nada atendeu volta com a perna da viagem. A compra de móvel do jogador também conta com a ajuda do cônjuge e encerra a poupança da peça (`HomePlan.HelpWith`, `NoteBoughtBy`); a poupança nascida de um momento dura até `saveDays`.
**O carro**: o motor diz a vaga (`HomeCarView.Footprint`: as células que cobre, `HomeFreight.ParkCells`) e o rumo (`HomeCarView.Heading`: paralelo à fachada, da porta); o cliente (`heading_from_engine`) só desenha o que veio. A vaga cabe na rua (`HomeHaul.parkSearchCells`, `parkMinOverlap`).

## O vizinho tem intenção (`VisitIntent`)
Quem toca e não é atendido, ou é recusado por motivo passageiro, guarda a intenção **por domicílio** (`HomeId`, `FromHome`): tentar um morador ou outro da mesma casa é a mesma intenção. O porquê é um
**código** que guarda o motivo real (`noAnswer`, o `of` do termo que mais pesou na aceitação, ou `refused`); o texto sai de `Social.retry` + `texts.retryWhy.*`. Tenta de novo a cada `afterMin`, `maxTries` vezes, até `untilHour`, `maxAgeHours` no máximo; desiste lembrando
por `memoryHours`. `Visits.Prune` (uma vez por dia) tira a intenção de quem morreu, se mudou ou de casa sem morador vivo.

## O turno cansa de um jeito por ofício e humor (`awayMood`)
`Careers.rules.awayMood` e `careers[].awayMood`: o que o turno dá por hora vale 1 + peso × (humor − 50)/50, limitado por `awayMoodMin`/`awayMoodMax` (dado, 0,2 a 2). O humor é lido na hora (sem memória).

## Custo (medido, alternado `bc2fdc8f` / rodada 14 (`b5e46c4d`) / agora)
- **Mundo grande** (`profile.sh --pop 300 --ticks 720`, 2 rodadas): 5,45 e 5,52 µs/NPC-tick na base, 5,54 e 5,53 na rodada 14, 5,46 e 5,48 agora; 78 B/NPC-tick nos três.
- **Sandbox** (`SandboxTickCostHarness`: casal e vizinhos, 7 NPCs, 20 dias a 5 min, 2 x 5 repetições, `LW_SANDBOX_PERF=1`): CPU por NPC-ciclo, mínimo / mediana: base 30,9 / 43,6 µs; rodada 14 30,1 / 45,1; agora
  30,3 / 39,1. KB por NPC-ciclo: base 66,5; rodada 14 66,4; agora 70,5. Os +4 KB vêm de o crítico tentar de novo a cada `retryMin` (6 min) mesmo sem `DayPlan` (antes o dado morava no plano):
  com o plano vazio, agora 55,8 KB contra 42,2 na rodada 14. Ruído da máquina compartilhada: ±15% na CPU; os bytes variam menos de 0,2%.

## Custo da rodada 15 e da revisão (#279, alternado `35bfb555` base / `bf7a1589` rodada 15 / agora, 2 rodadas)
- **Mundo grande** (`profile.sh --pop 300 --ticks 720`): 5,75 e 5,52 µs/NPC-tick na base, 5,63 e 5,60 na rodada 15, 5,57 e 5,58 agora; 78 B nos três. Os goldens do mundo grande mudaram só pela intenção social velha que cai em qualquer ação (P1-d, conferido ligando e desligando a correção); o número de intenções largadas não foi medido.
- **Sandbox** (`SandboxTickCostHarness`, 7 NPCs, 2 x 5 repetições): CPU por NPC-ciclo, mínimo / mediana: base 31,5 / 38,2 µs; rodada 15 31,2 / 41,2 (+8%); agora 24,5 / 33,2 (−13% contra a base). KB por NPC-ciclo: 70,5; 72,7; 41,0. Veio de despertar por evento (`PastimeWakeMs`, só agenda com `CouldPastime`) e de tirar alocação do caminho quente (buffer do sorteio, `MoodMechanic.HasMoment`, `ParkFor` sem `new[]`).

## Ver também
[needs-and-objects.md](needs-and-objects.md) · [meal-routine.md](meal-routine.md) · [buy-and-build.md](buy-and-build.md) · [neighbors-and-visits.md](neighbors-and-visits.md) · [careers-and-bills.md](careers-and-bills.md)
