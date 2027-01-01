# Eventos do cosmos (#688)

O que acontece no céu, calculado **por janela de tempo**, nunca por tick. A mesma janela dá sempre a mesma lista e nada fica guardado.
Código: `src/LivingWorld.Domain/Cosmos/CosmosEvents.cs`. Números do dado: `CosmosEventRules` (bloco `Cosmos.Events`).

## `GET /cosmos/events?fromMs&toMs&kinds`
Janela `[fromMs, toMs)` em ms do mundo; sem ela, os próximos 365 dias; até `Events.MaxWindowDays`. `kinds` filtra, separado por vírgula.
`{ fromMs, toMs, events: [{ id, kind, bodyId, startMs, endMs, lat, lon, magnitude, data }] }`, do que começa antes para o que começa depois.
O `id` é estável. `data.peakMs` vem sempre; `data.warningMs` diz desde quando dava para ver chegando.

| `kind` | `magnitude` | `lat, lon` | Em `data` |
|---|---|---|---|
| `solarEclipse`, `lunarEclipse` | fração do diâmetro coberta | sombra mais funda; lua a pino | `type` (total, annular, partial, penumbral), `sourceId` (a lua) |
| `comet` | magnitude aparente no auge | — | `sourceId`, `name` |
| `meteorShower` | meteoros por hora | — | `radiant` (vetor na eclíptica), `sourceId` |
| `impact` | Mt de TNT | onde cai | `type` (airburst, surface), `diameterM`, `velocityKmS`, `craterKm`, `coolingC` |
| `solarStorm` | nT (módulo do Dst) | — | `auroraLatDeg` (até onde a aurora desce) |
| `supernova` | magnitude aparente no auge | — | `pos`, `distanceLy` |
| `worldEnd` | população | — | `type` (a causa), `sourceId` (sistema), `civilization`, `pos`, `distanceLy` |
| `fall` | 0 | onde cai | rocha pequena que chega ao chão ([power-arrivals.md](power-arrivals.md)): só os campos da queda |
| `arrival` | anos-luz andados | onde pousa; nulo para quem foge | `departMs`, `shipYears`, `sourceId`, `civilization`; `type` = a causa de que fugiu; `warningMs` se o motor dela se vê. Sem o token de administrador, só sai depois da queda ([cosmos-voyages.md](cosmos-voyages.md)) |

**Os campos da queda** (`impact`, `fall`, `arrival`), todos opcionais: `diameterM`; `entryAzimuthDeg`, de onde vem, em graus a partir do norte (a
linha de cima do mapa) no sentido do relógio; `entryAltitudeDeg` sobre o horizonte; `craterKm`, a cova (Collins 2005; a cápsula chega freada); `cell` `[x, y]`, a célula no mapa, conhecida ao menos um dia
antes (ausente até lá e quando cai fora dele; se alguém entrar nela, a final é a vizinha livre); `leavingId`, o objeto no chão depois da queda.

## De onde vêm os números
- **Eclipses**: geometria dos cones de sombra. A lua anda na órbita média, sem evecção nem variação: o instante erra **até 6 h** (tolerância
  declarada). Conferido com 11 eclipses reais de 2017 a 2027 e a contagem de 2001 a 2020 (catálogo da NASA).
- **Cometas**: `m = H + 5·log Δ + 10·log r`; é evento enquanto passa de `NakedEyeMagnitude`. O Halley volta em meados de 2061.
- **Chuvas**: uma por ano onde a órbita do cometa passa perto da do planeta. A taxa cai com essa distância e bate com as publicadas pela IMO para
  Eta Aquáridas, Oriônidas e Perseidas. As demais podem ser declaradas em `Showers.Declared`.
- **Impactos**: `N(>E) = 3,7·E^−0,9` por ano, E em kt (Brown et al. 2002), escalado pelo tamanho e pela gravidade do planeta. Cratera, sobrepressão
  e calor: Collins, Melosh e Marcus 2005. Declarados em `Impacts.Declared` com lugar, tamanho, velocidade e aviso.
- **Frio da poeira**: 7 °C para um asteroide de 500 m (Dai e Timmermann 2025) e 26 °C para o de 10 km (Bardeen et al. 2017); no meio, a reta no log.
- **Tempestades solares**: 5 por ano com 100 nT ou mais, expoente 2,8: dá os 12% por década de Riley 2012 para uma como a de 1859.
- **Supernovas**: 1,9 por século na galáxia (Diehl et al. 2006); a poeira esconde quase todas do olho nu.

## Escolhas de ficção (ninguém mediu)
Chance de civilização (`Life.CivilizationChance`), nível técnico, população por nível e quantos mundos acabam por século
(`Events.Ends.PerCentury`) e quantos fogem para cá (`Events.Exodus.PerEnd`; sem o bloco, ninguém). Tudo é dado; zero desliga.

## Mundos que acabam e quem chega
Um fim declarado (`Events.Ends.Declared`) precisa de causa que a física permita para o alvo, senão o cenário é recusado:
`AtDay` pode ser antes do primeiro dia (quem fugiu já vem a caminho) e `Sends` diz quantos fogem para cá, em vez do sorteio de `PerEnd` (#1369).
- `Supernova`: estrela com massa que não vira anã branca.
- `StellarExpansion`: estrela no fim da vida e corpo dentro do raio de gigante.
- `GiantImpact`: energia por área acima de `SterilizingJPerM2`.
- `TidalBreakup`: lua dentro do limite de Roche.

`Voyages` declara viagens: aceleração constante até o meio e freio, com a relatividade restrita. `Voyage.PositionLy(ms)` dá onde a nave está e a
chegada é um evento com lugar de queda (declarado ou da semente). Quem foge de um mundo que acaba: [cosmos-strangers.md](cosmos-strangers.md).
