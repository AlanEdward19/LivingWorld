# Relevo e subsolo do mapa local (#308, ADR-0072)

O chão da vila em metros: serras, vales, encostas e rio, e embaixo deles solo, rocha, veio, gruta e água. É dado opcional do cenário
(`Relief`); sem ele o mapa é o de sempre. Exemplo pronto: `scenarios/periods/vale-da-serra.json`.

## O bloco
| Campo | O que diz |
|---|---|
| `ReliefM`, `RangeSpacingM`, `RangeAngleDeg` | altura do vale à crista, distância entre cristas, rumo (ausente = pela semente) |
| `HillShare`, `PlateauShare`, `ValleyGradient` | colinas soltas, cristas cortadas em planalto, caimento do vale |
| `ErosionSteps`, `ErosionStrength`, `TalusSlope` | quanto a água entalha e até onde a encosta se segura |
| `SettlementRadiusM`, `MaxBuildSlope` | terraço plano da vila, declive máximo de obra e rua |
| `RiverCatchmentHa`, `StreamCatchmentHa` | bacia do rio que entra no mapa, bacia que já dá riacho |
| `Humidity`, `MeanTemperatureC`, `BaseElevationM` | o clima e a altitude do fundo do vale |
| `Covers[]` | terreno e bioma por declive, altura, umidade, temperatura e lençol; `ResourceIds` da superfície; `Trees` (0 a 1) |
| `Subsoil` | rocha, solo, espessura das camadas, falha, `CaveShare`, `StoneResourceId`, `Ores[]`, dureza por rocha |

A célula fica com a **primeira** cobertura que a aceita; a última tem de aceitar tudo. `Trees` é a parte do arvoredo de sempre que a
cobertura sustenta: o motor (`PlayerNature.Wooded`) e o cliente (`treeless`) usam a mesma resposta.

## O subsolo de uma célula
De cima para baixo: solo (fundo no vale, raso na encosta), camadas dobradas de rocha, veio e gruta onde houver, e a profundidade do lençol.
O minério tem processo, não sorteio solto:

- `Fault`: na zona de falha ao pé da serra;
- `Intrusion`: no contato do granito;
- `Seam`: camada que segue a dobra das rochas sedimentares.

`Hosts` diz em que rochas, `Abundance` quanto do lugar favorável tem veio, `UnitsPerCell` quanto cada célula guarda. A gruta abre em
calcário, no nível da água, com teto e boca na encosta.

## Quem lê
| Sistema | O que muda |
|---|---|
| Mina (`Mine` da receita, `MineWorks`) | acha o veio pelo sinal na superfície, abre poço por solo e rocha, segue por galeria, esgota |
| Rota (`MovementCost`, `HillTrail`) | paga os metros subidos; contorna o morro quando compensa |
| Obra e rua (`WorldMap.IsBuildable`) | só em declive de até `MaxBuildSlope` |
| Lavoura (`CropSystem`) | rende pela fertilidade do solo, contra `ReferenceFertility` |
| Abrigo (`RestPlaceResolver`) | quem não tem casa dorme na gruta mais perto, até `CaveShelterReachM` |
| Trabalho (`LaborValueIndex`) | mina esgotada não toma gente |

O bloco `Mine` da receita: `DigM3PerWorkerDay`, `ReachM`, `MaxDepthM`, `ProspectDepthM`, `FloodedExtraWork`, `StoneUnitsPerM3`. O livro das
minas (`WorldState.Mines`) entra no snapshot e no hash só depois que alguém cava. Num mapa sem subsolo a receita vale como antes.

## Leituras
- `GET /world/relief`: alturas por canto, rocha à mostra, onde não há árvore, piso e bocas de gruta. `width` 0 = mundo plano.
- `GET /world/mines`: células abertas, profundidade, quanto se cavou e quanto resta.
- `GET /world/ground?x=&y=`: a coluna de uma célula.
- `GET /world/section?y=`: o corte de oeste a leste, todas as colunas até a mesma base.

## No cliente
Prédio, gente, bicho, árvore, rua e lavoura pousam na altura do motor (`Grid.to_world`, `Grid.lift_at`). **U** abre o corte do chão (W e S
movem a linha, a rodinha aproxima, o mouse diz a camada). **G**, ou o clique na boca, entra na gruta. O clique na mina abre o corte na
linha da frente de lavra. Passos de captura: `underground:section,75`, `underground:cave,2`, `underground:walk,4`, `hills`.

## Limites conhecidos
O relevo não muda durante o jogo. O corpo do jogador e os NPCs não andam dentro da gruta nem da galeria: a gruta é abrigo na regra e
passeio na vista de quem assiste.
