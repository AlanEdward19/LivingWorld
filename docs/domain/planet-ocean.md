# Oceano do planeta (#312, ADR-0071)

Fase 4 do épico do planeta: o vento da atmosfera ([planet-atmosphere.md](planet-atmosphere.md)) move o mar, o mar muda a costa. Dado
do cenário em `Climate.Weather.Planet.Ocean` (`OceanRules`, padrões da Terra; pede `Atmosphere`). Puro, em `LivingWorld.Domain/Ocean`,
calculado uma vez por carga de mundo. Sem o bloco: mar que só guarda calor, sem corrente, sem maré na costa.

## O dado
| Campo | Terra | Fonte |
|---|---|---|
| `SeaLevelM` | 0 | +100 afoga a planície; −120 é a última era do gelo |
| `MixedLayerM` | 60 | camada de mistura, 50–75 m |
| `GyreDepthM`, `BoundaryWidthKm` | 200; 350 | profundidade equivalente do giro; largura da corrente de margem (Stommel 1948) |
| `AirSeaExchangeWm2PerC` | 35 | calor trocado por °C entre mar e ar (Haney 1971) |
| `MarineAirKm` | 250 | até onde o ar marítimo entra em terra |
| `UpwellingColderC` | 7 | água de 200 m contra a da superfície (Peru, Benguela: 5–8 °C) |
| `SolarTideM` | 0,113 | maré de equilíbrio do sol (S2, Pugh 1987); a da lua é ela × `Moon.TideRatio` |
| `ShelfBreakM`, `MaxShelfResonance` | 200; 5 | quebra da plataforma; teto da ressonância (atrito do fundo) |
| `UpwellingForFishM2PerS`, `TideFishPerM`, `MaxFisheryFactor` | 0,8; 0,1; 5 | ganho de peixe (Ryther 1969; Simpson e Hunter 1974) |

## O modelo
1. **Nível do mar** (`TectonicMap.WithSeaLevel`): desloca o zero do relevo; terra, mar, plataforma e o lugar da cidade saem do novo.
2. **Correntes** (`OceanCirculation`): função de corrente de Stommel, atrito + β = rotacional do vento, ψ = 0 na costa. Dela saem os
   giros e a corrente estreita e forte na margem oeste da bacia.
3. **Ressurgência**: transporte de Ekman τ ÷ (ρ·f), a parte que o vento empurra para fora da costa.
4. **Temperatura do mar** (`SeaSurface`): a água que a corrente traz e a fria que sobe, contra a troca com o ar. A anomalia volta ao
   balanço de calor da atmosfera (o oceano leva calor para o polo) e entra na costa como ar marítimo.
5. **Maré na costa** (`CoastalSea`): equilíbrio lua + sol × ressonância da plataforma (quarto de onda, 1 ÷ |cos(2πL ÷ λ)|) × funil do
   golfo. A do dia segue a lua pela conta da astronomia (`PlanetAstronomy.TideRange`).
6. **Peixe**: 1 na costa comum; sobe com a ressurgência (saturando) e com a maré média, até `MaxFisheryFactor`.

## Quem lê
| Saída | Consumidor |
|---|---|
| Temperatura do mar | clima da costa: temperatura, convecção e chuva da atmosfera → clima da cidade → tempo, safra, conforto |
| Temperatura do mar | onde o furacão nasce e quanto cresce ([planet-storms.md](planet-storms.md)) |
| Nível do mar | terra × mar: o lugar da cidade (`MapScenarioLoader`), a superfície do cliente |
| `FisheryFactor` do lugar | `Fishing.Capacity`: quanto peixe a água perto da cidade sustenta |
| Maré da cidade | `tide` em `GET /planet/{bodyId}/weather` (amplitude da sizígia, do dia e nível da hora) |

## Medido (Terra com o relevo real; `PlanetClimateEarthTests`, `CoastalSeaTests`)
| | Modelo | Observado |
|---|---|---|
| Mar do Peru (13° S), média do ano; contra a média da latitude | 20,2; −5,1 °C | ~19; −6 |
| Califórnia; Canárias | 13,8; 19,8 °C | ~14; ~20 |
| Mar da Carolina (37° N, 75° O) | 20,4 °C (+4,1 sobre a latitude) | ~20 |
| Ressurgência: Peru, Canárias, Califórnia, Benguela | 3,5; 0,39; 0,21; 0,20 m²/s | ~1 em cada (ordem de grandeza) |
| Maré principal (período); mar aberto; plataforma larga | 12,42 h; 0,4–1,2 m; 3–17 m (faixas do teste) | 12,42 h; 0,5–1 m; até ~16 m |

**Onde erra**: a ressurgência é forte demais no Peru e fraca nas outras três; a corrente da margem oeste chega a 0,13 m/s na célula de
220 km (a do Golfo real passa de 1 m/s em 100 km); Benguela esfria só 1,3 °C (observado ~5).

## Não entregue
Pesca por espécie e pelo horário da maré (#216); foz do rio (#215); El Niño e variação de ano a ano; circulação profunda; gelo que
anda. Ilha, estreito e baía menores que a célula (2°, ~220 km) não existem: a baía de Fundy real não aparece, só golfos largos.

## Ver também
[planet-atmosphere.md](planet-atmosphere.md) · [planet-storms.md](planet-storms.md) · [planet-astronomy.md](planet-astronomy.md) ·
[planet-tectonics.md](planet-tectonics.md) · [ADR-0071](../adr/ADR-0071-atmosfera-e-oceano-do-planeta.md)
