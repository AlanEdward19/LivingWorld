# Astronomia do planeta (#309, ADR-0062, AD-276)

Fase 1 do épico do planeta (#313). O planeta, a órbita e a lua são **dado do cenário** (`PlanetRules`, bloco
`Climate.Weather.Planet`); dia, ano, estação, luz do dia, luar e maré **saem dele** (`PlanetAstronomy`, puro, em
`LivingWorld.Domain/Astronomy`). Base de desenho: [cosmos.md](cosmos.md) (o sistema estelar é um degrau de LOD acima).

## O dado (`PlanetRules` e `MoonRules`)
| Campo | Terra (`PlanetRules.Earth`) | O que muda |
|---|---|---|
| `RadiusKm` | 6.371 | tectônica ([planet-tectonics.md](planet-tectonics.md)): larguras em km → células da grade global |
| `DayHours` | 24 | dia solar → horas do dia do calendário |
| `YearDays` | 365,25 | órbita em dias solares → o ano do calendário é uma órbita |
| `AxialTiltDeg` | 23,44 | declinação do sol → luz do dia e amplitude da estação |
| `Eccentricity`, `PerihelionDay` | 0,0167; 2,5 | equação do centro: a metade do ano perto do periélio passa mais depressa |
| `SolsticeLeadDays` | 10 | onde o ano do calendário começa na órbita (21/22 de dezembro → 1º de janeiro) |
| `Moon.SynodicPeriodDays` | 29,530589 | fases, luar, marés vivas e mortas, meses do calendário |
| `Moon.TideRatio` | 2,17 | maré da lua ÷ maré do sol |
| `Moon.PhaseAtEpoch` | 0 | fase no dia 0 do mundo (voltas; 0 = nova) |

`Moon: null` = planeta sem lua. Limites (o cenário falha apontando o campo): raio (100, 100.000] km, dia [6, 240] h,
ano [10, 100.000] d, eixo [0, 90]°, excentricidade [0; 0,5), lunação [1, 10.000] d.

**Planeta não declarado** = `PlanetRules.Default`: a Terra com as constantes que o motor usava antes (órbita circular,
ano de 365 d). Dá a luz do dia de antes bit a bit, e o `Planet` nulo some do snapshot: o mundo de hora em hora e os goldens
não mudam (`Default_planet_gives_the_pre_309_daylight_bit_for_bit`, `OptimizationEquivalenceTests`).

## O que deriva (e quem lê)
| Derivado | Fórmula | Consumidor |
|---|---|---|
| Calendário | horas = dia solar; meses = lunações no ano; dias do mês = ano ÷ meses (arredondados) | `ScenarioLoaderV2` (mundo do cenário com planeta) |
| Semana (AD-293) | um quarto do mês, inteiro (as fases da lua): Terra 7, lua de 40 d → 9; `WorldCalendar.WeekdayOf` | folga do lugar (`Rhythm`), dias das carreiras e do posto de saúde, "uma vez por semana" da obra e do mutirão |
| Declinação do sol | δ = −ε·cos(λ), λ do solstício de dezembro, com a equação do centro até e² | luz do dia |
| Luz do dia | cos H = −tg φ · tg δ (arco-cosseno por bisseção) na latitude do lugar | `WeatherSystem` → `DaylightMinutes` → nascer do sol do acordar (`Rhythm`, `RestedWake`, `HomeTending`), luz dos cômodos, jornada do campo (`CropSystem`), folhagem, cliente (`sunriseHour`) |
| Amplitude da estação | inclinação ÷ 23,44° (a das climatologias, medidas na Terra) | `WeatherRules.MeanTempAt`: a média do dia é a média anual + desvio da climatologia × amplitude → toda a temperatura do tempo |
| Fase e luar | fase = época + dias ÷ lunação; luz = (1 − cos fase) ÷ 2 | **futuro** (#335): visão, medo e caça à noite |
| Maré | amplitude do dia √(L² + 1 + 2L·cos 2fase) ÷ (L + 1); nível = semidiurna da lua + do sol | maré na costa da cidade ([planet-ocean.md](planet-ocean.md)) |

A forma δ = ε·sen(λ) é a de Cooper (1969): erro &lt; 0,3° na Terra, coerente em qualquer eixo (o máximo é sempre ε). O
modelo é geométrico (sem refração): o dia sai até ~20 min mais curto que o publicado.

## Medido (testes em `PlanetAstronomyTests`)
- Terra a 51,5° N: dia mais longo 16,46 h em junho (publicado 16,63 h com refração), mais curto 7,54 h em dezembro (7,83 h);
  equador 12 h ± 0,1 o ano todo; 60° N em junho ~6,5 h a mais que o equador; o sul inverte.
- Eixo reto (0°): 12 h em qualquer latitude e dia; a temperatura média do dia é a média anual (sem estação). Eixo 46,88°:
  o balanço janeiro × julho dobra.
- Excentricidade da Terra: dias com mais de 12 h a 45° N passam de ~182 para ~186 (publicado: 186,4 contra 178,8).
- Maré: sizígia na lua nova e cheia (1), quadratura nas quartas (0,37); lua de 20 dias → sizígia no dia 10.
- Calendário: a Terra e o padrão impõem 24 h, 12 meses de 30 dias (o de sempre); dia de 30 h, ano de 500 d, lua de 40 d →
  30 h, 13 meses de 38 dias.

## Não entregue (dívida, com issue)
#335: altura do sol por hora (sombra, luz do quadro), eclipses previsíveis (presságio), luar na decisão (noite clara ×
escura), céu no contrato do cliente. Sem issue ainda, por fase: estrela (luminosidade) e várias luas, insolação pela distância ao sol (a excentricidade mexe só
na data, não no calor), calendário próprio no mundo de código (`ScenarioRunner` segue o padrão).

## Ver também
[climate.md](climate.md) · [time-and-ticks.md](time-and-ticks.md) · [cosmos.md](cosmos.md) ·
[ADR-0062](../adr/ADR-0062-astronomia-do-planeta.md)
