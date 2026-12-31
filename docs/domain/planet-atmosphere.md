# Atmosfera do planeta (#311, ADR-0071)

Fase 3 do épico do planeta: o sol da astronomia ([planet-astronomy.md](planet-astronomy.md)) sobre o relevo da tectônica
([planet-tectonics.md](planet-tectonics.md)) dá temperatura, vento, chuva e bioma de cada lugar. Dado do cenário em
`Climate.Weather.Planet.Atmosphere` (`AtmosphereRules`, padrões da Terra; `{}` basta; pede `Tectonics`). `PlanetClimate.Generate` é
puro, em `LivingWorld.Domain/Atmosphere`, e roda uma vez por carga de mundo: 12 meses por célula de 2°.

```json
"Climate": { "Enabled": true, "Weather": { "LatitudeDeg": 45, "Planet": { "Tectonics": {}, "Atmosphere": {}, "Ocean": {} } } }
```

## O modelo
1. **Calor**: sol do mês por latitude (eixo, excentricidade) absorvido − onda longa (A + B·T, com 5,35·ln(CO₂ ÷ 280)) + transporte
   (North, Mengel e Short 1983). O mar guarda ~20 vezes mais calor que a terra: clima marítimo e continental. A temperatura do mar é
   da corrente e da ressurgência ([planet-ocean.md](planet-ocean.md)).
2. **Circulação**: a célula de Hadley vai até φ = √(5·g·H·Δ ÷ 3·Ω²·a²) (Held e Hou 1980): 30,9° na Terra, mais larga em planeta que
   gira devagar. Cinturões de pressão em volta da zona de convergência, que segue o lugar mais quente de cada meridiano (no verão
   entra no continente: a monção), mais a baixa térmica do chão quente. O vento sai da pressão, do giro e do atrito.
3. **Água**: evapora do mar, vai com o vento, chove quando a coluna se aproxima da saturação: antes onde o ar converge, sobre chão
   quente e com ciclones; depois onde o ar desce. A encosta de barlavento espreme a água: o outro lado fica na **sombra de chuva**.
   Em terra parte da chuva volta ao ar (Budyko 1974).
4. **Bioma**: limiares de Köppen–Geiger (Peel et al. 2007) sobre os 12 meses.

Parâmetros por grupo, cada um com a fonte no comentário de `AtmosphereRules`: ar (pressão, massa molar, CO₂, gravidade), calor,
célula de Hadley, cinturões, atrito, água. Os sem medida direta (transporte, atrito, início da chuva, mistura) foram ajustados contra
as observações da Terra, com o relevo real em grade de 2° (`EarthGeography`, só nos testes). Valor fora do limite físico: o cenário
falha citando `Climate.Weather.Planet.Atmosphere.<Campo>`.

**Uma fonte só**: com o bloco `Cosmos` ([cosmos.md](cosmos.md)), a luz (luminosidade ÷ distância²), a pressão e a gravidade vêm da estrela e do
planeta dele (`CosmosClimate`); escrever esses três campos aqui também recusa o cenário. O CO₂ e a massa molar seguem os de `Atmosphere`.

**Onde fica a vila** (`WorldPlace`: clima, tempestade, sol, céu e mapa leem o mesmo lugar): na latitude do tempo e na longitude da
tectônica, ou na terra mais próxima da mesma latitude. Com `"Settlement": {}` (`SettlementRules`; `StepC`, `StepRainMm` e `StepElevationM` pesam cada falta), na terra **temperada** mais próxima: média
de 6 a 18 °C, mês mais frio ≥ −5 °C, 450 a 1.600 mm, até 500 m. Os mundos do menu usam isto: sem ele, 71 de 2.000 sementes não criavam o mundo
(latitude toda no mar) e outras punham a vila num pico a −30 °C ou num deserto; com ele, as 120 sementes conferidas deram lugar habitável.

## Quem lê
| Saída | Consumidor |
|---|---|
| Clima do lugar da cidade (`SiteClimatology` → `CityClimatology`) | as listas mensais de `WeatherRules`, que o gerador diário (AD-180) já lia: temperatura, amplitude, dias e mm de chuva, vento, rosa, anomalia → lama, seca, safra, conforto, folhagem |
| Grade de 2° (`PlanetSurface`) | `GET /planet/{bodyId}/surface` → globo do cliente (#689) |
| Vento, umidade, contraste de temperatura | tempestades e tempo do dia ([planet-storms.md](planet-storms.md)) |
| Vento do ano | correntes do mar ([planet-ocean.md](planet-ocean.md)) |

Lista escrita no cenário ganha da derivada. O índice de safra é recalibrado no clima do lugar (200 anos do gerador, com os ciclones e furacões que passam), para o ano médio
continuar 1000. Hemisfério sul: a lista entra na ordem do calendário do gerador (que desloca seis meses).

## Rota `GET /planet/{bodyId}/surface`
`bodyId` = `home` ou o id do planeta do mundo no universo (`home_world`). `w` 180, `h` 90 (linha 0 no norte, coluna 0 em −180°, linha por linha), `radiusKm`, `version` (muda se a superfície
muda), `biomes[]` (nomes, pelo índice) e camadas em base64, little-endian: `height` int16 (m; negativo = fundo), `biome` uint8,
`water` uint8 (0 terra, 1 mar, 2 mar gelado), `temperature` int16 (média do ano, décimos de °C), `rain` uint16 (mm por ano). Vai com `ETag` (304 se não mudou) e gzip; a resposta
fica pronta. Respostas gravadas do motor, para o teste dos dois lados: `tests/contracts/sample.planet-*.json`.

## Medido (Terra com o relevo real; `PlanetClimateEarthTests`)
| | Modelo | Observado |
|---|---|---|
| Temperatura média; chuva média | 14,0 °C; 1.001 mm/ano | 13,9 (NOAA); ~990 (GPCP) |
| Chuva em terra; no mar | 830; 1.073 mm | ~790; ~1.070 |
| 55° N, 35° N, 5° N, 25° S, 45° S | 1,6; 14,6; 26,0; 21,5; 12,2 °C | 1,5; 17; 26,5; 20,8; 9,7 |
| Alísio a 15° N e S; vento de oeste a 45° N e S | −4,8; −5,3; 6,2; 6,3 m/s | −5; −6; 5; 7,5 |
| Desertos | Saara, Arábia, Austrália e Gobi no lugar | Peel et al. 2007 |
| Úmidos | Amazônia, Congo, barlavento dos Andes | idem |

**Onde erra** (40 cidades conferidas: temperatura ±4 °C em média, chuva por um fator de ~2,4): Bornéu sai savana (1.070 mm contra ~3.000);
norte da China, leste dos EUA e Pampa secos demais; Europa do noroeste fria no verão (Londres 10,5 °C em julho contra 18) e Noruega
fria no inverno (falta a deriva funda do Atlântico Norte); Ártico −28 contra −17 °C. A grade de 2° põe cidade de costa em serra
(Vancouver, Santiago, Antofagasta, que perde o Atacama): vale a altitude da célula.

**Custo** (`PlanetClimateCostTests`, mediana de 3, 4 núcleos): gerar o planeta 0,36 s; carregar o mundo com ele, 0,78 s a mais ao todo,
uma vez por mundo. A prévia do Novo mundo paga só a geração, uma vez por semente, e a criação aproveita. Cada planeta em uso ocupa 19,7 MB,
soltos com o mundo. No tick, as tempestades custam 56 µs e 8 KB por dia do mundo (até 262 µs a frio): 0,15 a 0,7% do dia de 1.000 pessoas.

## Ver também
[climate.md](climate.md) · [planet-storms.md](planet-storms.md) · [planet-ocean.md](planet-ocean.md) ·
[ADR-0071](../adr/ADR-0071-atmosfera-e-oceano-do-planeta.md)
