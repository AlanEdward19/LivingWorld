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
  sem motivo (a fonte d'água, a fuga, a vontade de sair de quem não está só) chega no próximo despertar, como antes: refazer a
  decisão dela no mesmo tick só gastava conta. O despertar de quem chega no tick sai da decisão no destino.

## A solidão sem destino (#406)
Com a necessidade social crítica (`SocialAt` ≤ `SocialCriticalNeed`), a utilidade desconta `Socialize` pela solidão e o `Travel` sem
motivo ganhava: a pessoa ia e voltava entre casa e posto sem procurar ninguém. `LonelyInsteadOfAimless` troca esse `Travel` (quando
não há ida d'água, mudança ou recado com destino) por `Socialize`, que o refino de lugar leva à companhia com destino (AD-186,
`SocialOuting`) ou deixa em casa; quem não pode `Socialize` (a criança pequena) fica à toa. Mesma regra para jogador e NPC, sem
atalho na chegada. `AimlessTravel406Tests` falha sem a troca.
- **Longe de casa (#426)**: o portão `Away` de `CompanyDestinationOf` só fecha para quem a decisão da hora acha no turno (a rotina com a
  antecipação); de folga, quem está só sai de onde está atrás do conhecido ou do largo e, sem ninguém, volta para a casa onde mora com
  alguém (antes conversava sozinho no posto). O teste roda sem o passeio do tempo livre (#242), que já levava para casa à tarde.
- A antecipação do turno e da cama (`CommuteLeadHours`, `RoutineWithCommuteLead`) usa `LegTicks`: a ida de segundos sai na hora do
  turno e começa a trabalhar nela; o teto sem rota (`TravelTicksCeiling`, AD-287) segue cobrindo a ida.
- No passo fino a antecipação é o caminho em ms para toda rotina (#594, #409): ver
  [street-through-the-hour.md](street-through-the-hour.md).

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
| cidade-media 2 | 2 → 1 | 2/2/2 → 0/0/1 | 41 → 0,1 (0,0) |
| cidade-media 7 | 2 → 1 | 2/2/2 → 0/0/1 | 43 → 0,1 (0,0) |
| grande-metropole 2 | 2 → 1 | 2/2/2 → 0/0/1 | 100 → 0,4 (0,0) |
| grande-metropole 7 | 2 → 1 | 2/2/2 → 0/0/1 | 106 → 0,5 (0,1) |

Sem #406 sobravam 0,9/2,3/4,9/11,2 em viagem (0,8/2,3/4,6/10,7 sem motivo). Efeitos: o turno começa na hora da saída
(os turnos do dia sobem 1221 → 1365 na cidade-media 2) e a turma chega junta (pico 3×3 de 7,6 → 11,9); a fração de despertares sem
efeito cai de 11 % para 6,8 % (`scale-sensor.json`, regravada).

**Custo** (contra main 2025ccee, máquina dividida): a chegada no mesmo tick decide de novo no destino (despertares 366 → 385 por
tick), e a decisão ficava 7 a 13 % mais cara. O corte, sem mudar o mundo (goldens e pins de 90 dias idênticos): o alcance da conversa
(`AnyoneInReach`, ~16 % da decisão) olha só as células a até 3 da pose (`AliveNpcIndex.LocatedAt`) e, de quem está dentro de prédio,
os grupos por prédio com a origem guardada (`InteriorGroups`, pose = origem + célula local), em vez de todos os vivos; o prédio da
célula (`PlayerGround.BuildingIdAt` e `At`, ~12 % da decisão, uma volta por todos os prédios) sai de `BuildingGroundIndex`, refeito
quando os prédios ou a planta mudam. `ReachIndex353Tests` confere as duas respostas contra a varredura, hora a hora. Antes:
`KnownHome` com `MayBeHomeAt`, a rotina uma vez por decisão, `InReach` pela distância, `SkillSet` sem enumerador encaixotado.
`compare-simulation-cost.sh` 3 vezes: CPU ×0,88 / ×0,97 / ×1,03, alocação ×1,007 (o índice montado uma vez por
mundo); as 9 amostras por braço juntas, mediana 1,77 → 1,72 µs (mín. 1,74 → 1,68).
**Vila de 100 anos** (40 seeds, `demography-report.sh`, este ramo e9100335 contra main 2025ccee, já com #419/#417; o ramo dá os
mesmos números de antes das junções): população final média 187,1 vs 192,8, **mín. 139 vs 111**; 0 mortes de fome/sede vs 18/2;
fome crítica 7,02 vs 8,95 h/pessoa-ano; e0 31,2 vs 31,4. Solidão (média/mediana, h/pessoa-ano): nas seeds 1–20, o aceite de #426,
0,525/0,43 vs 0,532/0,38 (média empatada, **mediana pior**); nas 40, 0,667/0,53 vs 0,659/0,52. A vantagem de solidão que o ramo
tinha (main antiga: 0,731/0,655; seeds 1–20 0,613/0,48) sumiu porque a main melhorou com #419/#417, não porque o ramo piorou.
A população mínima é a peste: o surto entra no mesmo dia em todo braço (`disease-import` por dia) e se espalha pela casa, pela turma
e por sorteio na cidade, sem lugar; a mesma peste no ano 10 de 40 seeds matava 22,9 por surto em main e 11,5 neste ramo.
Depois (#443, AD-347): com fome e comida em casa, `TryCare` passava TV e banho na frente de comer e a roupa da fila depois do banho
não cedia ao crítico (seed 263); `NeedCritical.vitalFirst` resolve as duas ([meal-routine](meal-routine.md)).

## Quem não viaja sozinho (#414)
As 4 mortes de sede/fome de adulto em casa da primeira medida eram um viúvo que mora só e cujo corpo não passa na ontogenia de
`Travel` (motor grosso < 0,6): a ida d'água virava `Idle` e, por ser adulto, o vizinho não a trazia. `WaterFetch.GoesForWater` pede
as duas coisas (crescido e capaz de viajar); quem não pode é servido como a criança (`NeighbourWatersChild`).
Sem teto (o abandono despeja quem fica sozinho, seed 35), a sede urgente passa pelo mesmo `ThirstyWithoutWater` e vai à fonte mais
perto de onde está: antes o portão era só de quem tem casa, e o marido abandonado morria à toa em 33 h a duas células da fonte.

## Quem acorda com a despensa vazia (#404)
Quem acabou de dormir passa pela compra ao acordar (`Groceries.ShopsFirst(..., woke)` → `ShopTrip.Plan(woke)`): antes, a decisão de
quem saía da cama não via o mercado e o adulto que dormiu a tarde de despensa vazia acordava às 21 h e esperava o mercado fechar.

## Testes
`HourlyTravel353Tests` (lama com um arredondamento, a sobra cobra o tempo real, o turno começa na hora da saída, a pose da ida de
horas no caminho), `WeatherTests` (a lama alonga o caminho real), `FinePoseTests` (de hora em hora, pose só da ida de horas),
`WaterFetchTests` (o adulto que não viaja sozinho recebe água do vizinho; sem teto, a sede vai à fonte). Controles com margem robusta: `SleepFirst396` mede as
horas acordado exausto (sono < 12), `HungryEmptyPantry404` as horas de fome crítica (< 18), `SmallRealisms289` conta a "segunda
janta" no dia da pessoa (turno da noite: 13 h depois de acordar; os demais seguem depois das 20 h).
