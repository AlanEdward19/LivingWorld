# Depois do turno: casa, largo, conhecido, passeio (#242)

A cidade parava porque quem acabava o turno (14 h) ficava à toa ou conversando onde estava, no posto ou na lavoura em volta,
até a hora de dormir: às 15–17 h só 3% dos empregados estavam em casa, 55% à toa no posto ou no terreno, e o passeio era um
passo sorteado a cada 3 h (`AmbientStepsPerHour`). A viagem em metros (AD-197o2) fez a ida durar segundos; faltava a pessoa **ter
aonde ir**. Diagnóstico completo: `.specs/features/realism-backlog/relatorios/cidade-viva-242.md`.

## A escolha do tempo livre (`BehaviorDecisionSystem.Outings.cs`)
Quando a escolha da hora é **À toa** ou **Conversar** (o refino de local, `RefineForLocation`), `OutingDestinationOf` diz aonde ir.
Nada de lugar novo: só o que o motor já tem.
- **Casa** (`Household.Location`), o **largo** (o centro da cidade), o **mercado** mais perto de casa, a **casa de quem a pessoa
  mais gosta** (afeto > 0, mesma cidade; os laços sociais) e um **passeio curto** (3, 5 ou 8 células, 4,5 a 12 m, da casa, numa das oito direções, só em
  terreno alcançável a pé). Tudo a até `SeekCompanyMaxCells` da casa (12; o cenário o declara: 24 no sandbox, #468).
- **O peso de cada lugar vem do estado**: cansaço (sono) e fim do dia (19 h; com `Rhythm`, perto da cama da pessoa) pesam a casa; a falta de gente (necessidade social)
  pesa largo, mercado e conhecido; o passeio só de dia. O sorteio é `world.Rng.DrawFor("outing", pessoa × bloco)`, sem stream
  guardado: a mesma pessoa no mesmo bloco de 6 h (`OutingBlockHours`) escolhe o mesmo lugar, então quem chegou fica.
- **Quem está num dos lugares** (em casa, no largo) fica 50% das vezes até o bloco virar; quem quer conversar e já tem gente por
  perto (colegas do posto, a família) fica 50% das vezes: a conversa não vira viagem.
- **Noite** (#282, ADR-0065): com `Rhythm` no catálogo não há janela de relógio; o fim do dia é o da pessoa (a `HomewardBeforeBedHours`
  da cama dela) e o escuro do motor multiplica largo, mercado, conhecido e passeio por `DarkOutingFactor` (0,15): quase todos vão para casa.
  Sem `Rhythm` (sandbox, `test-*`) vale a janela de antes (`OutingFromHour`/`UntilHour`, 6–20 h).
- Fica onde está: criança e **quem tem o trabalho na rotina da hora** (o à toa veio de humor ou corpo: ele não sai). Quem cuida de doente
  no dia de cuidado e quem está de luto (retraimento social) ficam **em casa**: fora dela (a soleira, a rua), a folga é a volta (#493, AD-355).
- A ida atrás de companhia (AD-186, só para quem conversa e está só em casa) vale primeiro; sem ela, a escolha acima.
- A viagem guarda o destino no intento `Socialize` (`PinCompanyTarget`, como a de AD-186) e o motivo da viagem passa a poder ser
  `Idle`; a projeção lê o alvo (`CompanyKey`: `household:`, `city:` ou `site:x,y`). Quem chega de uma viagem por outro motivo (o posto)
  decide de novo.
- Desligada (`StreetRules.AfterWorkOutings = false`, `LW_AD192=nooutings`) vale o de antes: só a ida de AD-186 e o passo a cada 3 h.

## Ver gente pelo que a pessoa sabe e vê (#378, AD-317)
Com `Social.rules.outing` (sandbox), a pessoa não sabe onde está todo mundo. **Ao chegar** ao largo ou ao mercado, olha em volta a cada
despertar (`SocialOuting.Look`): sem ninguém ao alcance de uma conversa (`SocialInteractions.AnyoneInReach`: mesmo andar, os dois fora ou
no mesmo prédio) por `aloneGiveUpMin` minutos, desiste e volta para casa. **De casa**, vai pelo costume que aprendeu: o lugar que achou vazio
àquela hora (`emptyHourSpan` para cada lado, por `emptyMemoryHours`) pesa `emptyFactor` na escolha; ver gente lá apaga a lembrança
(`CareerLedger.OutingsSeen`). A ida atrás de companhia (AD-186) usa a mesma crença no lugar da verdade do largo. Sem o bloco, nada muda.
O destino da saída que a trouxe (o intento `Socialize` guarda "x,y") também conta (#297, AD-327): o passeio curto que para numa célula
qualquer não deixa ninguém o bloco inteiro parado sozinho (Dona Lúcia, 155 min ao lado do largo na semente 277). Na vila de código
também (#441, AD-350: `StreetRules.SightAtOutingDestination`; `LW_AD192=nowentout` desliga para o pareado).
**A partida acorda quem fica (#488, AD-354).** Quem sai de onde está (a ida da decisão e a do posto, `SocialOuting.Left`) deixa só quem
esperava gente ali com ela como a única companhia que fica: a espera sozinha começa na partida e o despertar vem na hora da desistência
(antes só no despertar seguinte, até 3 h sozinha no fim do passeio). Quem está de saída não é companhia; o olhar de hora em hora (#353)
fica só para a companhia no turno (some para dentro do posto sem partir). Na vila de código o passeio é na rua (não na planta de um
prédio) e quem chega fora do prédio na mesma hora já saiu dele. Só de hora em hora (no passo fino o despertar é em minutos e já vê a
partida). `StreetRules.CompanyLeavingWakes`; `LW_AD192=noleftalone` desliga. Custo (#496): o alcance de hora em hora vem do `AliveNpcIndex` (células com gente
por bloco de 8×8, quem está fora de prédio e fora do turno por célula e prédio, os prédios com gente pelas regiões que alcançam), a mesma resposta da varredura de todos.

**Na vila de código (#398, AD-319)**, sem catálogo `Social`, valem os mesmos números em `StreetRules.SightOuting` (o bloco do catálogo manda
quando existe). Lá a casa de quem a pessoa gosta também é um lugar de ver gente: a ida atrás de companhia vai à casa do conhecido pelo
costume (não vai se lembra a casa vazia a essa hora), sem saber se ele está lá, e ao largo pela mesma crença; chegando sem ninguém ao
alcance, desiste e volta. "Alguém por perto" em casa é o alcance da conversa. Quem espera sem ninguém acorda na hora da desistência
(`SocialOuting.GiveUpDueMs` no `NpcWakeScheduler`): no passo de hora cheia a conversa de 3 h começada sozinha só acabava no fim da ação.
Quem desistiu volta para casa mesmo na hora do turno. O livro de carreiras que só guardava lembranças e esvaziou volta a nulo
(`WorldState.TrimCareers`, como o snapshot o restaura). `LW_AD192=nosight` volta à verdade, para o pareado.
**A mesma escolha em casa e fora dela (#495, AD-355).** O mercado perto de casa entra na conta pela casa mesmo vazia
(`MarketIndex.NearestFrom`; a visão do tick só tinha as células com gente, e a folga do largo sorteava outra coisa que a de casa). O lugar
achado vazio há menos de `emptyHourSpan` horas pesa 0 (o sorteio vale o bloco, e o peso baixo ainda caía nele a cada volta). Só a
necessidade que a casa atende agora chama para casa (`HomeLife.HomeCannotServe`: os usos que a sobem cortados pela conta ou quebrados).
**Cuidar antes de sair (#508, AD-363).** Em casa, a saída só vale se dura `Social.rules.outing.worthMin` (60 min): se no fim dela a casa
já o chamaria de volta pelas mesmas regras acima (`UrgentHomeServes`, `HomePlan.CallsHome`), fica, cuida e sai depois (`SocialOuting.CalledBackSoon`).
A #961 somou o que faltava à pergunta: o turno que começa no meio da saída, os hábitos de quem ainda está na cama, a hora de dormir
(`Rhythm.WantsBed`) e o frio que a porta não vê (`Wardrobe.ColdCallsBack`). Em 36 sementes, 56 dias: 14 voltas do largo em menos de 15 min viram 2.
A #1027 somou duas: a refeição aberta em que a pessoa só espera o cônjuge (espera-se em casa) e, para quem ainda dorme, a queda de vigília
das necessidades, também a da bexiga (`HomeLife.AwakeRate`).
**Passatempo ao largo (#297, AD-326)**: quem escolhe a praça em casa (`DayPlan.pastimes`, `outing.place: square`) vai pela mesma folga e
desistência; o destino é o largo até o fim da estada sorteada ([pastimes-and-outings](pastimes-and-outings.md)).
**A volta para casa não isola quem mora só (#489, AD-358).** Medida por pessoa (`LonelinessTally`, linhas `solidao` do `demography-report` e do
`MenuWorldsYearsReport` com `LW_MENU_LONELY=1`; pareie com `scripts/paired-loneliness.py`): as regras da desistência (#441, #488) baixam a solidão
de quem mora só, e mandá-lo pelo costume a outro lugar em vez de para casa não mudou nada; na vila de código o que sobe a dele é ir pelo costume, não pela verdade (nos mundos do menu nem isso).

## Dentro de casa (item 4)
`BuildingOccupancySystem.Place` recebe a posição do morador entre os da casa (`SleeperRank`, por id): o r-ésimo fica com a r-ésima
**cama** (`HomeFurniture.BedSpots`), passadas as camas, com o piso livre (fora da mobília, da porta e da escada); antes o hash dava a
mesma cama a todos e o snapshot do interior empilhava seis moradores numa célula.

## Sair de casa é sair do prédio (#371, AD-308)
Quem parte para fora do prédio em que está (o posto, o passeio, a visita, o mercado) sai dele na saída
(`BehaviorDecisionSystem.StepOutFor`, na perna da viagem e em `GoToWorkNow`); ir a outro cômodo da mesma casa não é sair. Quem está
dentro de um prédio não dá o passo à toa nem o da lida (`MoveOneAmbientStep`); em casa (a planta da própria casa) também não o à toa, no mundo sem as visitas do catálogo social (AD-345; com elas o passo segue como era). Antes só a passada horária tirava o viajante, o passo à toa
levava a célula do morador para a rua com o corpo no sofá e o passo da lida soltava o trabalhador do posto. Mesma regra para jogador e NPC:
o corpo do jogador que devolveu a escolha ao motor também fica no posto depois do turno (#354, `BuildingOccupancySystem`). No passo de
hora cheia (vila de código) quem sai do posto segue nele durante a hora da ida, como o #354 decidiu para a pose (ver #353).

## Placa da cidade (item 6)
`CityDensityVisual.Outdoors` (aditivo, opcional): dos que estão dentro dos limites (`Inside`), os que estão fora da planta do térreo
de qualquer prédio (`BuildingFootprints`, guardado por mundo). O cliente escreve "N na cidade · M na rua · P no pool"; sem o dado
do motor, só "N na cidade".

## Custo e limites
Uma escolha por despertar de À toa/Conversar (memória do tick, como a de AD-186), sem custo por tick de quem viaja. No passo de hora
cheia uma viagem custa ao menos um tick, então o número "viajando" nos relatórios por hora é maior que ao vivo (segundos).

**Alocação (#245, AD-287).** O #242 subiu a alocação de 64,2 para 77,1 kB/tick (+20%). Sem mudar decisão nenhuma, ela voltou:
81.398 → 68.327 B/tick (−16,1%) no `compare-simulation-cost` de 1000 NPCs × 720 ticks (3 rodadas alternadas), com CPU no ruído
(1,290 → 1,295 µs/NPC-tick). O mesmo mundo sem os passeios alocava ~69,4 kB/tick antes da mudança. O que sobra a mais é trabalho
real da viagem nova: rotas novas no cache nos primeiros 30 dias, o que se leva na saída e os laços de quem conversa.
