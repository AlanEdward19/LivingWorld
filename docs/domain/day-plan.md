# O plano do dia: hábitos, antecipação e compra com motivo (#277, AD-249)

O casal do sandbox agia quando uma barra cruzava uma linha: comia na fome 45, jantava à 00:30, saía para o turno com fome 13, acumulava R$ 3,8 mil sem querer nada. Uma pessoa de verdade
tem hora de comer, pensa no que vem a seguir e gasta por um motivo. **Nada disto está no código**: o bloco `NeedCritical.plan` de `scenarios/catalog/home-life.json` diz as horas, os níveis
e os desejos; o motor só lê a hora do mundo, o estado e a personalidade, e sorteia pelo RNG semeado. Sem LLM. Decisão: AD-249, [ADR-0054](../adr/ADR-0054-plano-do-dia-como-dado.md).

## Quem vive isto
Só quem tem catálogo de necessidades (o sandbox, `npc.ExtraNeeds`) e livre-arbítrio: o parceiro do motor e o corpo conduzido solto. O mundo grande não paga nada
(`HomePlan.NextWakeMs` sai no primeiro `if`; `profile.sh --pop 300` igual). Código: `HomePlan.cs` (hábitos, antecipação, metas), `HomePlanLoader.cs` (valida com o caminho do campo).

## Hábitos (`plan.habits`)
`{id, name, need, from, to, below, shiftMin, dayOffMin, traits}`: dentro da janela `from..to` (horas, fração) a pessoa atende `need` se ela está **abaixo de `below`**; o nível já diz se acabou de comer
(sem estado novo, e quem comeu às 06:15 não toma um segundo café às 07:30). A janela é da pessoa: `traits` (peso × (traço−50)/50 × `shiftMin` min: o consciencioso madruga, o extrovertido janta tarde),
um sorteio fixo por pessoa e hábito e outro menor por dia (`jitterMin`), e na **folga** (`dayOffMin`: quem tem emprego e hoje não tem turno dorme e janta mais tarde).
O sandbox: café 6h30–9h30 (abaixo de 72), almoço 12h–15h (78, de quem está em casa), jantar 18h30–21h30 (76). `CriticalNeeds.OnWake` cuida do hábito pelo mesmo caminho do que procura
(`TryCritical`: cozinha, mesa, lanche); `NextCheckMs` acorda no começo da janela e, dentro dela, no instante em que a fome cruza o nível. Quem está **fora de casa** (passeio, largo) volta
quando o hábito chama (`CareCallsHome`). A **ceia** é dado: `bedtime.before.hunger` 80, junto do vaso e do banho de antes de deitar.

## Antecipação (`plan.anticipate`)
`{leadMin, needs}`: até `leadMin` minutos antes de **sair para o turno** (`CareerWork.NextShift`), cada necessidade abaixo do nível dado é cuidada, a mais baixa primeiro, em fila
(fome 78, bexiga 75, higiene 60, sede 70 em 110 min). A "rotina de trabalho" de quem tem emprego (`candidate == Work` antes de sair) deixou de bloquear o cuidado de casa:
antes ficava parada "indo trabalhar" e saía com fome 13 a 23. O despertar de quem já cruzou uma linha e não achou como se atender tenta de novo a cada `plan.retryMin` (6 min), não de hora em hora.

## Metas e compra com motivo (`plan.goals`)
`{checkHour, reserve, maxPending, items}`; cada item `{id, buy, chance, traits, when[], reason, room?, replaces?, gift?}`. Às `checkHour` (19h), em casa, a pessoa pesa os desejos: o `when` vale
(`need` abaixo/acima, `owns` quantas peças a casa tem, `spouse`, `mood`, `trait`), a carteira passa da `reserve` mais o preço (as contas e a folga) e o sorteio do dia (`chance` mais o que os `traits`
pesam, chave `goal-pessoa-meta-dia`) deixa. Compra **pelo caminho do jogador**: `buy` (a moeda vai da carteira ao caixa da loja, o móvel fica reservado em nome da casa), `deliver` (taxa ao caixa,
o entregador anda), `autoplace` onde cabe (`room`) e, com `replaces`, vende o móvel velho à loja (cama melhor). `gift` aplica os efeitos de uma interação social ao cônjuge (um presente). O motivo
sai dito no livro de avisos (`kind: plan`: "Rafael comprou Estante: a diversão anda baixa e sobra dinheiro depois das contas"). Um pedido por vez na casa; só quem ninguém conduz compra (o dinheiro do jogador é dele).

## O turno cansa de um jeito por ofício e humor (`awayMood`)
`Careers.rules.awayMood` e `careers[].awayMood` (necessidade → peso): o que o turno dá por hora (`awayEffects`) vale 1 + peso × (humor − 50)/50 (0,2 a 2). Escritório pesa mais a diversão
(0,9), a escola mais a companhia (0,6) e dá diversão no recreio. As pausas continuam em `breaks`.

## Custo (medido, 2 a 3 rodadas alternadas contra `7f7a1d7d`)
- **Mundo grande** (`profile.sh --pop 300 --ticks 720`): base 6,647 e 5,864 µs/NPC-tick, plano 5,891 e 5,916; 78 B/NPC-tick nos dois. Sem catálogo de necessidades o plano sai no primeiro `if`.
- **Tick do sandbox** (casal e três vizinhos, 20 dias a 5 min por ciclo): base 29,1 / 33,6 / 30,6 µs e 69,5 KB por NPC-ciclo; plano 34,3 / 35,0 / 34,7 µs e 78,0 KB (+12%: mais usos por dia, compras, 3,8% mais despertares).
  A primeira versão custava 6 vezes: um pedido que não cabia em casa repetia a busca de lugar (`HomeFit.Nearest`) a cada despertar; agora a peça nova vende a velha primeiro e o que não cabe sai do rol do plano.
- A janela de cada hábito e o próximo turno ficam em memória por pessoa e dia (`HomePlan.WindowMemory`: derivada do dado, nunca estado); o retry de 6 min só vale na primeira hora depois de cruzar uma linha.

## Ver também
[needs-and-objects.md](needs-and-objects.md) · [meal-routine.md](meal-routine.md) · [buy-and-build.md](buy-and-build.md) · [neighbors-and-visits.md](neighbors-and-visits.md) · [careers-and-bills.md](careers-and-bills.md)
