# Tempestades de grande escala e o tempo do planeta (#311, ADR-0071)

Sobre a climatologia de [planet-atmosphere.md](planet-atmosphere.md), o tempo de **uma hora qualquer**: vento e nuvem numa grade de
5° e as tempestades vivas, com nascimento, rota e fim por causa física. Dado: `Planet.Atmosphere.Storms` (`StormRules`; nulo = sem
tempestades). `PlanetWeather` é função pura do planeta, da semente e da hora: perguntar não muda o mundo, a ordem das perguntas não
importa e nada vai ao snapshot.

## Nascer, andar, acabar
| | Furacão (e tempestade tropical) | Ciclone das latitudes médias |
|---|---|---|
| Nasce | mar ≥ 26,5 °C num planeta de mar tropical como o da Terra (abaixo), a mais de 5° do equador (sem giro não há), ar úmido, pouco cisalhamento (Gray 1968) | onde a temperatura cai depressa para o polo e o planeta gira (Eady) |
| Quantos | Poisson por dia: `TropicalSeedsPerDay` × área × condição | `CycloneSeedsPerDay` × área × contraste |
| Anda | com o vento do lugar + deriva beta para o polo + variação de ~2 dias | para leste e para o polo, ~11 m/s |
| Cresce | rumo ao vento potencial da temperatura do mar, A + B·e^(C(T − 30)) (DeMaria e Kaplan 1994) | meia vida crescendo, meia enchendo |
| Acaba | em terra o vento decai 0,095/h (Kaplan e DeMaria 1995); em mar frio, em 1–2 dias | ao fim da vida (~4,5 dias) |

O limiar do furacão é **relativo**: 26,5 °C valem com o mar dos trópicos a 27 °C em média (`ReferenceTropicalSeaC`; 20° N a 20° S). Noutro
planeta, limiar e vento potencial andam com essa média (Vecchi e Soden 2007: conta o mar estar mais quente que o resto dos trópicos), e o
limiar nunca desce de 20 °C (`TropicalFloorSeaC`): num planeta frio não há furacão.

O sorteio é um fluxo por dia derivado da semente do mundo; o caminho inteiro (de 6 em 6 h) sai do nascimento. Taxas e vida são em
horas: o dia do planeta pode ter 6 ou 240 h.

## Na cidade (`PlanetStorms`, `WeatherGenerator.PlanetDay`)
- **Ciclone por perto**: a chance de chover sobe naquele dia (até 2 vezes, ou até o teto de 95%) e cai nos outros, de modo que a média do mês não
  muda (`CycloneShare`, medido ao carregar): chove quando o mapa do planeta mostra o ciclone em cima.
- **Furacão**: soma chuva (~130 mm no dia, no centro; Lonfat et al. 2004) e vento (r^−0,6 a partir do anel do olho; Holland 1980; `TropicalEyeRingKm`, `TropicalWindFalloff`, `TropicalRainFalloffKm`, #875) ao
  tempo do dia; a chuva comum do mês desconta a que eles trazem em média, para a do lugar continuar a mesma → safra, conforto, obra, trabalho ao ar livre, que já liam o tempo.
- **Prédio** (#317, `WindDamage`): vento acima de 25,7 m/s destrói parte da estrutura (metade a 74,7 m/s; Emanuel 2011, casa de hoje), e cada
  dia só acrescenta o que o vento subiu desde a véspera: um vendaval de vários dias conta pelo dia mais forte, e o que amaina e volta a subir fere de novo. Entra no `DamagePm` do prédio e na obra de reparo paga pelo dono (ADR-0073). Dado: `Storms.WindDamage`
  (ausente ou nulo = sem dano; o mundo do menu o liga). Prédio interditado ou caído: #754.
- **Gente e lavoura** (#317, `Gales`): na hora em que o vento da tempestade passa de 17,2 m/s (força 8 de Beaufort), quem está na rua larga o que
  faz, de onde o corpo está (no meio do caminho, no canteiro), e corre para casa ou, a mais de 15 min dela, para a casa ou a oficina com prédio mais
  perto, onde cada um fica num lugar do piso. Quem trabalha debaixo de teto segue; os outros não saem, salvo à beira de morrer de fome ou sede, ou
  quem vai buscar o que falta em casa para a criança ou o doente que está (um por casa; quem precisa espera). Acima de 20,8 m/s (força 9), cada hora na rua pode ferir,
  também o corpo do jogador, e o fraco morre. O grão em pé perde 20% por dia. O vento de cada hora sai do caminho da tempestade, fora do snapshot.
  Dado: `Storms.Gale` (ausente ou nulo = nada; o mundo do menu o liga).
- **Aviso e fim** (#966, `Gale.WarningHours`, 3 no menu): tantas horas antes sai o evento `GaleWarning`; a lida segue, e na hora anterior a rua se
  recolhe: o vento só encontra na rua quem a sede ou a fome obriga. A mudança de cidade espera ele passar. No fim, `GalePassed` traz as horas e o maior vento.
- **Ciclone das latitudes médias** (#966, `Gale.CycloneWindShare`, 1 no menu): o vento dele chega à cidade quando passa do vendaval; abaixo disso já
  está na climatologia. Metade no centro, o maior a 3/10 do raio, 3/10 na borda. Os dois campos ausentes = como antes.

## Rota `GET /planet/{bodyId}/weather?atMs=`
`bodyId` = `home` ou `home_world` (o planeta da cidade). `atMs` = hora do mundo em ms (ausente = agora). Resposta: `w` 72, `h` 36 (linha 0 no norte,
coluna 0 em −180°), `windEast` e `windNorth` (int16 little-endian, cm/s) e `cloud` (uint8, 0–255) em base64; `storms[]`, da mais
perigosa à menos (furacão, tempestade tropical, depressão, ciclone; em cada tipo, a mais forte primeiro), com `id`
(estável do nascimento ao fim), `kind` (`cyclone`, `tropicalDepression`, `tropicalStorm`, `hurricane`), `lat`, `lon`, `radiusKm`,
`intensity` (vento ÷ 70 m/s, 0–1), `headingDeg` (do norte, horário) e `windMs`; `tide` ([planet-ocean.md](planet-ocean.md)).

## Medido (Terra, 20 anos; `PlanetStormTests`)
| Por ano | Modelo | Observado (IBTrACS) |
|---|---|---|
| Tempestades nomeadas; furacões; maiores (≥ 50 m/s) | 86; 47; 15 | ~85; ~45; ~22 |
| Vida média; latitude em que nasce | 8,2 d; 12° | 6–9 d; ~10–15° |
| Pico no norte; no sul | setembro; março | setembro; fevereiro–março |
| Ciclones das latitudes médias por dia | 5,4 | ~5 (Ulbrich et al. 2009) |
| Nuvem média | 0,70 | ~0,67 (ISCCP) |

**Onde erra**: 44% das tempestades nomeadas nascem no norte (observado 69%): o Pacífico sul rende demais (32 contra 10) e o Atlântico norte de
menos (4 contra 14), e o Atlântico sul tem ~6 por ano (observado ~0). A grade da rota sai em ~4 ms.

## Onde se vê um vendaval (sementes 2, 7, 47, 194 e 612; lugares de 4 em 4° até 60°, 40 anos)
| Tempestades por século com vento de | 17,2 m/s ou mais | 25,7 ou mais (fere prédio) | 33 ou mais |
|---|---|---|---|
| Litoral, 10–30° | 23 | 9 | 4 |
| Litoral, 30–40° (temperado) | 4 (4) | 1 (1) | 0,3 |
| Litoral, 40–50° | 0,9 | 0,4 | 0,2 |
| Interior, 20–30° | 1,4 | 0,2 | 0 |
| O resto | até 1 | até 0,2 | 0 |

Isso é só o furacão. Com o ciclone (`CycloneWindShare` 1), dias com vendaval por ano na Terra (20 anos; observado: Met Éireann):

| Valentia | Dublin | Shannon | Claremorris | Belmullet | Birmingham | Paris |
|---|---|---|---|---|---|---|
| 7 (9) | 7 (8) | 7 (7) | 9 (5) | 11 (30) | 3 (menos de 6) | 0,3 |

**Onde erra**: a costa mais exposta (Belmullet) tem um terço do observado, porque o modelo não conhece a exposição do lugar. A vila do menu, que nasce em
lugar temperado (37 a 47°), vê de 0 a 2 dias por ano conforme a semente (0; 1,0; 1,7; 0,8 nas sementes 2, 7, 47 e 194).

## Ver também
[climate.md](climate.md) · [planet-atmosphere.md](planet-atmosphere.md) · [ADR-0071](../adr/ADR-0071-atmosfera-e-oceano-do-planeta.md)
