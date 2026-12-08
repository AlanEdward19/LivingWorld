# ADR-0064: Tectônica do planeta como dado (placas → relevo de continente, terra e mar, vulcão, sismo)

- **Status**: proposto
- **Data**: 2026-12-08
- **Decisores**: dono (épico #313, issue #310), agente

## Contexto
O `MapGenerator` sorteava cada célula sozinha (altitude 0–9, 10% de água): não havia continente, serra nem costa que
nascessem de causa física. A #309 pôs o corpo do planeta no cenário; a #310 é a fase 2 do épico: placas e relevo em escala
de continente, base da atmosfera (#311), dos oceanos (#312), do subsolo (#308) e dos desastres (#317). A célula do mapa local
mede 1,5 m (ADR-0052): um mapa inteiro cabe dentro de uma célula de continente.

## Decisão
1. **Dado**: `TectonicsRules` (`Climate.Weather.Planet.Tectonics`, dentro de `PlanetRules`): placas sorteadas pela semente
   do mapa (fluxo derivado) ou declaradas (centro, velocidade e rumo no centro, continental), fração continental, velocidades,
   pontos quentes, resolução da grade e parâmetros de relevo com padrões da Terra; limites físicos validados na borda.
2. **Modelo puro** (`PlanetTectonics.Generate`, `LivingWorld.Domain/Tectonics`): grade global latitude × longitude (180 × 90
   = 2°); Voronoi esférico deformado por ruído; movimento de placa como rotação rígida (ω = centro × v); limites pela
   velocidade relativa; crosta continental só nas placas continentais; idade do fundo pela distância à dorsal e profundidade
   por √idade; colisão, subducção (fossa + arco), rifte e ponto quente por distância pela grade (Dijkstra determinístico).
   Só + − × ÷, raiz e o cosseno de `DeterministicMath` (AD-108). Recomputável: fora do snapshot.
3. **Consumidor ligado**: o mapa procedural fica num lugar do planeta (latitude do tempo, `SiteLongitudeDeg`, terra mais
   próxima na mesma latitude se cair no mar) e herda a altitude da base (degrau de 154 m = 1 °C: temperatura base → tempo e
   conforto) e a amplitude do relevo local (custo de subir). O mesmo sorteio por célula: só a altitude muda.
4. **Mundo de antes intacto**: sem `Tectonics` o caminho é o de sempre, byte a byte; `Tectonics` nulo some do snapshot; o
   mapa autorado não muda.

## Alternativas consideradas
- Simular a convecção do manto e a deriva no tempo geológico — caro e fora de escala para gerar um mundo; o retrato atual
  das placas com velocidades já dá cordilheira, fossa e dorsal nos lugares certos.
- Ruído fBm de altura sem placas — dá serra em qualquer lugar; o aceite pede cordilheira e vulcão coerentes com os limites.
- Grade icosaédrica (sem distorção nos polos) — melhor nos polos, mas a grade lat × lon casa com a latitude do tempo e com
  o globo do cliente (#257); a distorção é compensada medindo distâncias em km reais.
- Mapa local com relevo contínuo vindo da tectônica — é a #308 (relevo local e subsolo); aqui a escala é de continente.

## Consequências
- **Positivas**: continentes, cordilheiras, arcos, fossas, dorsais e riftes onde as placas dizem; o lugar do mapa decide
  frio e declive; vulcão e sismo só nos limites e pontos quentes; ~90 ms por geração, zero no tick; hashes iguais sem tectônica.
- **Negativas / trade-offs**: retrato estático (sem deriva no tempo); grade de 2° não vê plataformas estreitas nem ilhas
  pequenas; terra ~34% contra 29% da Terra; teto de altitude não escala com a gravidade (o planeta ainda não tem gravidade).
- **Follow-ups**: #311 (relevo → circulação e chuva), #312 (nível do mar e costa), #308 (rocha e idade → subsolo e minério),
  #317 (sismo e vulcão → terremoto e erupção), #257 (globo no cliente). Detalhe: [planet-tectonics.md](../domain/planet-tectonics.md).
