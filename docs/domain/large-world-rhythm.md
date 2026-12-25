# O ritmo pessoal do mundo grande (#282, #253, ADR-0065, AD-288)

O mundo grande tinha uma tabela global de horas (`RoutineSlots`): todo lavrador trabalhava das 6 h às 14 h, todo adulto dormia
das 22 h às 5 h e conversava das 18 h às 20 h. A saída de casa no tempo livre tinha janela de relógio (`OutingFromHour`/`UntilHour`).
Resultado (#253): 65–70% dos primeiros turnos do dia começavam na mesma hora, e a turma inteira da fazenda (30+) chegava junta e
se empilhava nas células mais perto da planta. Uma pessoa de verdade não vive assim.

## O dado (`ActionCatalog.Rhythm`, `LivingRhythmRules`)
O bloco `Rhythm` substitui `RoutineSlots` no cenário (`default.json`, os presets do menu, `scenarios/periods/{medieval,modern,
futuristic,prehistoric,creatures}.json`). Com ele, o carregador recusa `RoutineSlots` e qualquer campo de janela de relógio
(`OutingFromHour`, `HourStart`…), nomeando o campo. Sem ele, a tabela de antes segue valendo (o sandbox `sandbox-casal`, que tem o
ritmo do `DayPlan`, ADR-0055, e as fixtures `test-*`, que cobrem o caminho da tabela).

## A conta (`Simulation/Behavior/Needs/PersonalRhythm.cs`, por `CareerRoutine.At`/`HoursUntilChange`)
Pura do estado canônico e do dado; o sorteio é `world.Rng.DrawFor("rhythm-chrono", id)` (fixo por pessoa, sem stream guardado).
- **Cronotipo** (horas; + é mais tarde): o peso de cada traço (`ChronoTraits`: conscienciosidade adianta, impulsividade e
  extroversão atrasam) × `ChronoSpreadHours` + o sorteio × `ChronoDrawHours`, escalado e deslocado pela fase da vida (`Stages`);
  o cônjuge vivo da mesma casa puxa `SpouseShare` da diferença.
- **Turno do lugar** (`Shifts`, só adulto): o do tipo de local do empregador; sem empregador, o do ofício; sem nada, `DayLabour`
  (o diarista; nulo nos presets do menu, como a tabela deles). Começo fixo ou desde o nascer do sol (`FromSunrise`: a lavoura),
  mais o cronotipo limitado a ±`FlexHours`; `RestWeekdays` são os dias de folga do lugar, na semana do
  calendário (AD-293: `WorldCalendar.WeekdayOf`, a semana é um quarto do mês e sai do planeta; o carregador recusa `WeekDays` no
  bloco e a folga fora da semana).
- **Acordar**: nascer do sol do motor (`Weather`; sem tempo, `FallbackSunriseHour`) + `WakeAfterSunriseHours` + cronotipo; na folga
  `RestDayLaterHours` mais tarde; no dia de turno, no máximo `PrepHours` antes dele (a ida sai antes pela conta de deslocamento).
- **Cama**: `SleepHours` da fase antes do próximo acordar; na noite longa mais cedo (`BedAfterSunsetHours` depois do pôr do sol,
  sem passar de `MaxExtraSleepHours` a mais); com sono abaixo de `TiredBelow`, até `TiredPullHours` mais cedo (quem já deitou na
  faixa puxada segue dormindo).
- **A luz nas duas pontas** (#606, `Rhythm.Light`, opcional; sem o bloco a conta é a de antes, byte a byte): por fase da vida, a cama
  espera até `BedAfterSunsetHours` depois do pôr do sol (mais o cronotipo) sem descer de `MinSleepHours` de sono; o cansaço puxa a cama
  só até o pôr do sol (o sono crítico é da decisão e vence sempre); quem não tem turno levanta depois do mínimo de sono, e quem tem
  dorme menos no verão. Na noite longa o atraso `WakeAfterSunriseHours` some aos poucos até a noite sobrar `LongNightHours` além do
  sono: levanta-se com a luz. Nos mundos do menu (`ScenarioRunner.DefaultLight`): criança 1,5 h e 8 h de sono, adulto 2 h e 7 h, idoso
  2 h e 7 h; o preset gravado sem o bloco ganha versão nova. A noite curta descansa: quem deixa a cama antes do fim da ação recupera, do que falta
  para o teto do lugar de descanso, a parte das horas dormidas (antes, nada). O cenário de código não tem o bloco.
- **Companhia** (adulto): `SocialHours` (+ `SocialExtroversionHours` pela extroversão) antes de `SocialBeforeBedHours` da cama; na
  folga desde `RestDaySocialAfterWakeHours` depois de acordar; nunca dentro do turno. O dado põe 4 h até deitar (0): com 2,5 h
  acabando 1 h antes da cama, o turno mais tarde e a volta para casa comiam a janela e 20% dos adultos ficavam com social 0.
- **Nada a comprar** (#253): com a despensa na meta, Comprar vale metade do piso, abaixo do à toa e do turno. O empate no piso
  deixava quem estava na solidão recolhida (necessidade urgente que não se resolve) dias parado na banca, sem ir ao turno.
- **Saída no tempo livre**: o fim do dia é `HomewardBeforeBedHours` antes da cama da pessoa; o escuro do motor multiplica largo,
  mercado, conhecido e passeio por `DarkOutingFactor` (mole, nunca portão). Ver [after-work-outings.md](after-work-outings.md).
- **No passo fino** (#594) o plano é no minuto, não na hora inteira, e `Outdoors` leva quem está à toa à rua perto de casa:
  ver [street-through-the-hour.md](street-through-the-hour.md). De hora em hora, a conta acima byte a byte.

## Custo
Um plano de 4 dias por pessoa numa memória de uma entrada por thread (`[ThreadStatic]`), com a chave inteira (pessoa, hora, empregador,
cônjuge, ofício, fase, sono, luz, dormindo); a resposta não depende da ordem das perguntas (`OptimizationEquivalenceTests`).
Os laços sobre o dado andam por índice (a interface encaixotaria o enumerador a cada plano: era +44% de alocação). Medida pareada
(`compare-simulation-cost.sh`, 300 NPCs): 2,159 → 2,061 µs por NPC-tick (−4,5%), 29,4 → 25,7 KB por tick (−12,6%).

## Onde a turma fica (#253)
O espalhamento no tempo vem do ritmo; no espaço, do canteiro de cada lavrador e dos campos de uma turma (AD-291,
[work-stands.md](work-stands.md)). Depois do turno, quem fica no lugar fica no posto (#354, AD-294). A ida de segundos não ocupa a
hora: sai na hora do turno e começa nela ([hourly-travel](hourly-travel.md), #353).

## O que é de todos (#149)
Dia de descanso, feira, festa, casamento, velório e a jornada da roça que segue a luz: [social-calendar.md](social-calendar.md).

## Testes
`PersonalRhythmTests` (cotovia e coruja, turno e folga do lugar, noite longa, cansaço, cônjuge, snapshot, semente), `OutingsTests`
(escuro, com controle `DarkOutingFactor` 0), `HouseholdProvisioningTests` (nada a comprar), `WorkStandsTests` (canteiros; turma da cidade-media espalhada no tempo e no espaço),
`BedBySunset606Tests` (a cama e o acordar com e sem a luz; o descanso em julho; recusas), `SummerEvening606Tests` (a Vila de verão em 1×),
`BehaviorScenarioLoaderTests` (recusas), `DefaultPeriodSeederTests` (o preset gravado com a tabela ganha o ritmo em versão nova).
Relatório por hora (Category=Report): `tests/LivingWorld.Tests.Integration/Cities/LivingCityReport.cs`.
