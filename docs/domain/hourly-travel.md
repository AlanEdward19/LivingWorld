# A viagem no passo de hora cheia (#353, AD-323)

No mundo sem jogador o relógio anda de hora em hora (Δ = 1 h, [time-in-milliseconds](time-in-milliseconds.md)). O trajeto real,
com 1,5 m por célula a 1,4 m/s (AD-197o2), leva segundos ou minutos. Antes, toda ida custava horas inteiras: `TravelTicks` tinha
piso de 1 tick, o chão do dia (lama, neve) multiplicava a hora já arredondada e arredondava de novo (1 h × 1,1 → 2 h), e a pessoa
saía `CommuteLeadHours` (essas horas) antes do turno e ficava na célula de origem, "em viagem", até a hora da chegada. Na
grande-metropole, 95–108 de 399 pessoas estavam "em viagem" a cada hora das 16 h às 19 h, por idas de segundos.

## A conta (`Simulation/Emergence/Mobility.cs`)
- **Uma conta só** (`TravelHours`): custo do caminho (rota real, água, mapa) × corpo × carga, o chão do dia sobre as horas
  fracionárias e a tecnologia de mobilidade da cidade. `TravelMs` (o passo fino), `TravelTicks` e `HourlyTicks` saem dela.
- **`TravelTicks`**: as horas de cima, ao menos 1, um arredondamento só. É a pergunta "quantas horas no máximo?" (é longe?, o lanche
  da viagem, a meta da despensa). A ida de segundos na lama passa de 2 h para 1 h.
- **`HourlyTicks`**: quanto a ida **ocupa** no passo de hora cheia: o caminho real mais a sobra da pessoa (`Npc.TravelCarryMs`), na
  hora mais perto. A ida de segundos ocupa 0 h. A chegada acerta a sobra (o caminho mais a sobra, menos o tempo ocupado, entre −½ h e
  ½ h): a cada meia hora de caminho acumulada, uma ida ocupa uma hora. O tempo de caminho do mundo é o real, sem sorteio.

## A chegada no mesmo tick (`BehaviorDecisionSystem`)
- A saída de hora em hora agenda a chegada em `TravelArrivalTick` (= `LegTicks`: `HourlyTicks` de hora em hora, `TravelTicks` no
  passo fino). Chegada no próprio tick: a pessoa volta ao lote do tick, depois de todos, e a decisão de quem chega roda no destino
  (a chegada, a ida de água, o espólio, o pisoteio e a ação do motivo: o turno, a compra, a cama). Mesma regra para todo corpo.
- Até `SameHourTrips` (2) idas instantâneas por pessoa e tick (ir à fonte e voltar); a seguinte chega no próximo despertar. A ida
  sem motivo (a solidão crítica escolhe `Travel` sem destino e vai e volta entre casa e posto, #406) chega no próximo despertar, como
  antes: refazer a decisão dela no mesmo tick só gastava conta. O despertar de quem chega no tick sai da decisão no destino.
- A antecipação do turno e da cama (`CommuteLeadHours`, `RoutineWithCommuteLead`) usa `LegTicks`: a ida de segundos sai na hora do
  turno e começa a trabalhar nela; o teto sem rota (`TravelTicksCeiling`, AD-287) segue cobrindo a ida.

## A espera no lugar de ver gente (#398)
Sem a ida fantasma, quem larga o turno no mercado e fica ali conversando começa a esperar na hora: a decisão olha em volta de novo
depois de começar a ação (`SocialOuting.Look`) e, se ainda via alguém (os colegas que saem na mesma hora), acorda na hora seguinte
para olhar outra vez. Assim a desistência de #398 (no máximo 3 h sozinho) vale também para essa espera.

## A pose de quem viaja horas
A ida que ocupa mais de uma hora grava a perna na saída (`SetHourlyLeg`: destino e a hora cheia da chegada, como no passo fino); o
relógio põe a pose de cada hora (`TravelPose.Refresh`, só para a lista curta `AliveNpcIndex.HourlyLegs`, refeita do estado ao
reabrir) no caminho, e percepção, testemunha e encontro (`AliveNpcIndex.At`) a veem lá,
não na origem. A ida de uma hora não tem hora do meio: sai e chega na hora seguinte.

## Medida (`LivingCityReport`, 14 d depois de 7; antes → depois)
| mundo, seed | ida (ticks) | horas em viagem antes do 1º turno p50/p90/max | em viagem por hora, 16–19 h (sem motivo) |
|---|---|---|---|
| cidade-media 2 | 2 → 1 | 2/2/2 → 0/0/1 | 41 → 0,9 (0,8) |
| cidade-media 7 | 2 → 1 | 2/2/2 → 0/0/1 | 43 → 2,3 (2,3) |
| grande-metropole 2 | 2 → 1 | 2/2/2 → 0/0/1 | 100 → 4,9 (4,6) |
| grande-metropole 7 | 2 → 1 | 2/2/2 → 0/0/1 | 106 → 11,2 (10,7) |

O que sobra "em viagem" é quase todo a solidão crítica sem destino (#406), que já existia. Efeitos: o turno começa na hora da saída
(os turnos do dia sobem 1221 → 1365 na cidade-media 2) e a turma chega junta (pico 3×3 de 7,6 → 11,9); a fração de despertares sem
efeito cai de 11 % para 6,8 % (`scale-sensor.json`, regravada).

**Custo** (`compare-simulation-cost.sh`, 1000 NPCs): o tempo que era viagem sem decisão virou atividade no destino; os despertares
sobem 9 % (261 600 → 285 651 em 720 ticks), a alocação por despertar cai (48,7 → 47,5 B) e a por tick sobe 2,4 % (63 306 → 64 828 B).
A sobra (pular a fronteira da rotina sem efeito de quem está à toa, a cópia do `SkillSet`) está em #413.
**Vila de 100 anos** (20 seeds, `demography-report.sh`, antes → depois): população final 192,4 → 188,0 (mín. 101 → 140), e0 32,0 → 31,3,
TFR 6,96 → 7,06, horas de trabalho por dia 6,38 → 7,26, fome crítica 9,07 → 7,41 h/pessoa-ano; 3 mortes de sede e 1 de fome de
adulto em casa (antes 0) estão em #414.

## Testes
`HourlyTravel353Tests` (lama com um arredondamento, a sobra cobra o tempo real, o turno começa na hora da saída, a pose da ida de
horas no caminho), `WeatherTests` (a lama alonga o caminho real), `FinePoseTests` (de hora em hora, pose só da ida de horas).
