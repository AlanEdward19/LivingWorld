# ADR-0062: Astronomia do planeta como dado (corpo, órbita, lua → dia, ano, estação, maré)

- **Status**: proposto
- **Data**: 2026-12-07
- **Decisores**: dono (épico #313, issue #309), agente

## Contexto
O motor tinha a astronomia espalhada em constantes: a luz do dia usava 23,44°, 365 dias e 10 dias de defasagem dentro de
`WeatherRules.DaylightHours`; o calendário era fixo (`ScenarioRunner.DefaultCalendar`); a estação era só a tabela mensal da
climatologia. Um planeta de outro eixo, outro ano ou outra lua não tinha como existir. A #309 abre o épico do planeta: as
fases seguintes (tectônica, atmosfera, oceanos) consomem o que esta produz.

## Decisão
1. **Dado**: `PlanetRules` (raio, dia solar, ano, inclinação, excentricidade, periélio, defasagem do solstício) e
   `MoonRules` (lunação, razão de maré, fase na época) em `LivingWorld.Domain/Astronomy`, declarados no cenário em
   `Climate.Weather.Planet` e validados com limites físicos na borda (`PlanetAstronomy.Validate`).
2. **Derivação pura**: `PlanetAstronomy` calcula calendário, declinação (Cooper, com equação do centro), luz do dia por
   latitude e data, amplitude da estação, fase, luar e maré, só com `DeterministicMath` e raiz (AD-108).
3. **Consumidores ligados**: `WeatherRules.DaylightHours` (luz do dia → acordar, cômodos, lavoura, folhagem, cliente) e
   `WeatherRules.MeanTempAt` (amplitude da estação → temperatura do tempo) leem o planeta; `ScenarioLoaderV2` tira o
   calendário do planeta declarado.
4. **Mundo de hora em hora intacto**: planeta não declarado = `PlanetRules.Default`, a Terra com as constantes de antes
   (órbita circular, 365 d), que dá a luz do dia bit a bit; `Planet` nulo some do snapshot (`WhenWritingNull`). A Terra
   medida (`PlanetRules.Earth`: 365,25 d, e = 0,0167) é escolha do cenário.

## Alternativas consideradas
- Trocar o padrão pela Terra medida — muda a luz do dia em minutos, o acordar de todos e os hashes de 90 dias e goldens sem
  ganho de comportamento no sandbox; fica para o cenário que quiser.
- Declinação exata (arco-seno de sen ε · sen λ) — difere de Cooper em até 0,25° na Terra e quebraria a igualdade bit a bit
  do padrão; Cooper é coerente em qualquer eixo (o máximo é ε).
- Estação calculada pela insolação (balanço de radiação) — pertence à atmosfera (#311); aqui a climatologia autorada é
  escalada pela razão das inclinações, o que já zera a estação com o eixo reto.
- Sistema de simulação próprio (`AstronomySystem`) — nada a guardar por tick: tudo é função da data, lida por quem usa.

## Consequências
- **Positivas**: dia, ano, estação, luar e maré nascem do planeta; outro planeta muda o calendário, a luz e a estação de
  forma coerente; o mundo padrão não muda (hashes e goldens iguais); custo zero no tick.
- **Negativas / trade-offs**: o ano do calendário é uma órbita em meses inteiros (a sobra de 5,25 d é absorvida, sem
  bissexto); a excentricidade mexe na data das estações, não no calor; luar e maré ainda sem consumidor causal
  (`FUTURE_DEPENDENCY`: noite e oceanos); o mundo de código (`ScenarioRunner`) segue o calendário padrão.
- **Follow-ups**: #310 (raio → placas), #311 (insolação → circulação), #312 (maré → oceanos), luar na decisão noturna,
  altura do sol por hora e eclipses (#335, presságio, [cosmos.md](../domain/cosmos.md)); campos do céu no contrato do cliente.
  Detalhe: [planet-astronomy.md](../domain/planet-astronomy.md).
