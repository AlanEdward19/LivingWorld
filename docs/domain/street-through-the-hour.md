# A rua pela hora inteira em 1× (#594, AD-403)

Medido na Vila (cidade-media, 150 moradores) em 1× (passo fino, Δ 1 s), das 6 h às 21 h do segundo dia: só andava gente nos
minutos 0–1 depois da hora cheia (média 7 andando no minuto 0, 0 do minuto 2 ao 59) e 97% das janelas de 30 s de dia ficavam sem
ninguém andando. Causas no motor, nenhuma no cliente (a terceira, a entrada no tempo real, em §3):
1. **O plano pessoal era em horas inteiras.** `PersonalRhythm` arredondava acordar, turno, companhia e cama para a hora; o
   despertar da rotina caía na hora cheia (`NextRoutineBoundaryWake`). No tempo real todos saíam juntos na virada.
2. **Entre as trocas da rotina ninguém tinha motivo para sair.** Quem estava à toa em casa ficava até a próxima necessidade.

## 1. A rotina no minuto (só no passo fino)
Com `world.FineTime` o plano do dia é em ms (`PersonalRhythm.Span`: o minuto do cronotipo, da folga, do sol); de hora em hora segue
o arredondamento de antes, byte a byte (`plan.Fine` entra na chave da memória). `CareerRoutine.AtMs`/`NextChangeMs` dão a ação no
instante e a próxima troca; `RoutineWithCommuteLeadMs` sai para o turno ou a cama quando faltam os ms do caminho (`Mobility.TravelMs`)
e o despertar da rotina é esse instante (`NpcWakeScheduler.RoutineBoundaryWakeMs`), nunca um por tick. O cargo no local
(`CareerWork.OnSiteOf`) e a tabela (`RoutineSlots`, o mundo sem ritmo pessoal) seguem na hora cheia, mas a **saída** conta o mesmo
caminho em ms (#409): no sandbox a ida de segundos saía uma hora antes e a pessoa esperava essa hora no posto; o turno comum que o
plano da casa antecipa (`CareerWork.NextPlainShift`) também. A ida de horas do mapa de região sai essas horas antes
(`CommuteLead409Tests`). Luz com minutos: `PersonalRhythm.IsDarkMs`/`LightFromMs`.

## 2. A rua perto de casa (`Rhythm.Outdoors`, dado por fase da vida)
`RhythmOutdoors(Stage, MinAgeYears, RadiusCells, PauseMin/MaxSeconds, HomeMin/MaxMinutes, HomeShare, HomeBeforeBedHours, LeisureShare)`.
Vale para quem está à toa (Idle ou Socialize sem companhia que o segure), no passo fino, de dia e longe da cama:
- em casa, sai depois de `HomeMin..HomeMax` min (sorteado pela chegada); quem esperava no escuro sai nos primeiros `HomeMin` min de luz;
- anda até um ponto da rua a 1/3, 2/3 ou o raio inteiro da porta (oito direções; fora de prédio, alcançável de casa), para
  `PauseMin..PauseMax` s e vai a outro ponto ou, com a chance `HomeShare`, para casa; com `LeisureShare`, a saída de casa é o tempo
  livre de sempre (largo, mercado, conhecido: [after-work-outings](after-work-outings.md));
- parar com alguém ao alcance é conversar (`ApplySocialize`: a necessidade social e o laço);
- de luto (retraimento), no escuro, a `HomeBeforeBedHours` da cama ou com a comida em plano (AD-186) fica em casa ou volta.
Sorteios sem estado guardado: `world.Rng.DrawFor("outdoors-*", id·1000003 + instante)`. O agendador acorda no fim da pausa
(`OutdoorsWakeMs`); passada a hora sem sair (o turno vem já, ficou com a família), olha de novo depois de `HomeMin`.

Os mundos do menu (`ScenarioRunner.DefaultOutdoors`, gravado por `DefaultPeriodSeeder`; o preset salvo sem o bloco ganha versão nova):

| Fase | Idade | Raio | Pausa | Em casa | Volta | Cama | Tempo livre |
|---|---|---|---|---|---|---|---|
| Criança (brinca) | ≥ 4 | 12 (18 m) | 10–60 s | 10–40 min | 10% | 1 h antes | — |
| Adulto (recado, vizinho) | — | 20 (30 m) | 30–180 s | 5–45 min | 50% | 1 h antes | 50% |
| Idoso (a volta, a soleira) | — | 10 (15 m) | 1–5 min | 10–60 min | 50% | 1 h antes | 33% |

O cenário de código (`DefaultLivingRhythm`) não tem o bloco: as goldens e os hashes de hora em hora não mudam.

## 3. A entrada no passo fino (`NpcWakeScheduler.CatchUpOnFineEntry`)
De hora em hora os despertares ficam na hora cheia: quando o jogador entrava (ou voltava a 1×) às 9:00 a vila ficava parada até as 10:00
(medido: 119 de 120 janelas vazias na primeira hora). No primeiro tick fino (o relógio vê o Δ, que é entrada) quem não está a caminho
acorda na rua perto de casa ou na troca da rotina, se vierem antes; quem já devia ter saído sai dentro de uma pausa (sorteio por pessoa).
Só adianta o despertar guardado: no passo fino seguido, nada muda.
"Já entrou" é do mundo (`WorldState.InFineStep`, nulo de hora em hora), não do relógio: o mundo salvo no meio da hora e reaberto segue de onde
estava (#771). Memória "deste tick" no motor usa o instante em ms como chave, nunca a hora: no passo fino a hora tem centenas de ticks. A que vale por mais tempo (o valor do trabalho e quem divide o pote no dia, a visão da hora) vai no mundo salvo. A que só muda com o
mundo (onde há árvore, as barracas da feira) confere os carimbos do que ela lê: prédios, calçada e gente.

## Medida (`WalkThroughHourReport`, Category=Report; rode com `LW_WALK_OUT=arquivo`)
Janelas de 30 s de dia sem ninguém andando, 6–21 h (a noite antes no passo fino), semente → antes / depois: cidade-media 4242
96,8% → 1,0%; 2: 97,9% → 0,3%; 7: 96,7% → 0,1%; grande-metropole 4242: 95,4% → 0,0%. Entrando no tempo real às 9 h (9–14 h): a
primeira hora parada (119 de 120 vazias) → 0 vazias nas quatro. Média andando por minuto da hora (Vila 4242): antes 7,1 no minuto
0, 0,5 no 1 e 0 no resto; depois 1,5–3,4 em todos os 60. O que sobra cai nos primeiros 25 min depois do nascer do sol de inverno, com
dois terços das crianças ainda dormindo (#606: com `Rhythm.Light` levantam com a luz). Custo: de hora em hora
2,172 → 2,007 µs/NPC-tick (ruído); em 1× (120 min, Δ 50 ms) Vila 0,006 → 0,010, Cidade 0,000 → 0,006 µs/NPC-tick (antes, parada).

## A noite clara (#606)
`Rhythm.Light` ([large-world-rhythm.md](large-world-rhythm.md)) segura a cama até depois do pôr do sol, e das `EveningFromHour` (18 h) em
diante o que resta do tempo em casa encurta para `EveningHomeFactor` (criança 0,3; adulto e idoso 0,5): a criança brinca, o vizinho sai à
porta. Vila cidade-media no dia 181, 1×, das 19 h ao pôr do sol: janelas de 30 s sem ninguém andando, sem o bloco → com ele, da menor à
maior latitude (a vila muda de lugar com a semente, #311): semente 2 (37° N) 1 de 29 → 0; 7 (41°) 7 de 53 → 0; 5 (51°) 49 de 132 → 0;
4242 (53°) 80 de 153 → 0; 13 (57°) 184 de 206 → 0.

## Testes
`StreetThroughHour594Tests` (unit: troca no minuto e hora cheia de hora em hora, o bloco só do dado e do passo fino, recusas do
carregador; integração: o aceite na Vila 4242 entrando no tempo real às 9 h), `DefaultPeriodSeederTests` (o preset gravado ganha `Outdoors`).
