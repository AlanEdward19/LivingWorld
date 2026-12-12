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
- Até `SameHourTrips` (2) idas instantâneas por pessoa e tick (ir à fonte e voltar); a seguinte chega no próximo despertar. É um teto
  contra o vaivém sem fim, não regra do mundo: a solidão crítica escolhe `Travel` sem motivo e ia e voltava entre casa e posto (#406).
- A antecipação do turno e da cama (`CommuteLeadHours`, `RoutineWithCommuteLead`) usa `LegTicks`: a ida de segundos sai na hora do
  turno e começa a trabalhar nela; o teto sem rota (`TravelTicksCeiling`, AD-287) segue cobrindo a ida.

## A pose de quem viaja horas
A ida que ocupa mais de uma hora grava a perna na saída (`SetHourlyLeg`: destino e a hora cheia da chegada, como no passo fino); o
relógio põe a pose de cada hora (`TravelPose.Refresh`) no caminho, e percepção, testemunha e encontro (`AliveNpcIndex.At`) a veem lá,
não na origem. A ida de uma hora não tem hora do meio: sai e chega na hora seguinte.

## Medida (`LivingCityReport`, 14 d depois de 7, seed 2/7)
| mundo | idaTicks antes → depois | horas em viagem antes do 1º turno p50/p90 | em viagem 16–19 h (sem motivo) |
|---|---|---|---|
| cidade-media s2 | 2/2/2 → 1/1/1 | 2/2 → 0/0 | ver AD-323 |
| grande-metropole s2 | 2/2/2 → 1/1/1 | 2/2 → 0/0 | ~100 → ver AD-323 |

O que sobra "em viagem" é quase todo a solidão crítica sem destino (#406), que já existia (≈15 por hora antes, na metrópole s7).

## Testes
`HourlyTravel353Tests` (lama com um arredondamento, a sobra cobra o tempo real, o turno começa na hora da saída, a pose da ida de
horas no caminho), `WeatherTests` (a lama alonga o caminho real), `FinePoseTests` (de hora em hora, pose só da ida de horas).
