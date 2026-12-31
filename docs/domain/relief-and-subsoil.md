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
| Abrigo (`RestPlaceResolver`, `CaveLodging`) | quem não tem casa dorme num lugar vago da gruta mais perto, até `CaveShelterReachM` |
| Chão tomado (`HillGround`, `HillPath`) | poço, rejeito e boca de gruta: ninguém trabalha, passeia nem constrói ali; a rota dá a volta |
| Trabalho (`LaborValueIndex`) | mina esgotada não toma gente |

O bloco `Mine` da receita: `DigM3PerWorkerDay`, `ReachM`, `MaxDepthM`, `ProspectDepthM`, `FloodedExtraWork`, `StoneUnitsPerM3`. O livro das
minas (`WorldState.Mines`) entra no snapshot e no hash só depois que alguém cava. Num mapa sem subsolo a receita vale como antes.

## O monte de rejeito e os lugares da gruta
Ao abrir o poço, a mina marca o disco do monte (`MineSpoil`): fora de prédio, água e rua, encosta abaixo, longe do caminho da casa à boca.
Ele cresce com a terra e a pedra que ninguém leva, e o tamanho de hoje vai na leitura das minas (`heap`). Posto, rota e lote desviam do
disco inteiro; o jogador, do monte de hoje.
A mina só toma chão com uma célula livre em toda a volta (sem prédio, água, entrada ou galeria de gruta nem outra mina), e ninguém constrói encostado nela, com lote
ou sem: sempre há por onde contornar. Ponta que a mina cerque não se alcança: a rota acaba na última célula livre.

Cada gruta tem lugares de dormir (`Cave.Beds`) a pelo menos 3 m um do outro. Um lugar é de uma pessoa; gruta cheia manda para a seguinte
ao alcance, ou para o relento. Entra-se pela frente e pela boca, e segue-se a galeria (`Cave.Ways`).

## O save
Vai a receita, não a grade, com a versão da conta (`Generator`). **Mudou o resultado do gerador? Suba `ReliefSpec.CurrentGenerator`, guarde
a conta antiga para os mundos dela e acrescente o hash novo em `ReliefGoldenTests`.** Trocar o hash de uma versão publicada muda o chão de
quem já joga.

## Leituras
- `GET /world/relief`: alturas por canto, rocha à mostra, onde não há árvore, piso, bocas e lugares de dormir (`caveBeds`) de gruta. `width` 0 = mundo plano.
- `GET /world/mines`: células abertas, profundidade, quanto se cavou, quanto resta e o monte de rejeito.
- `GET /world/ground?x=&y=`: a coluna de uma célula.
- `GET /world/section?y=`: o corte de oeste a leste, todas as colunas até a mesma base.

## No cliente
Prédio, gente, bicho, árvore, rua e lavoura pousam na altura do motor (`Grid.to_world`, `Grid.lift_at`); a névoa do amanhecer segue o chão, junta no fundo do vale e some encosta acima. **U** abre o corte do chão (W e S
movem a linha, a rodinha aproxima, o mouse diz a camada). **G**, ou o clique na boca, entra na gruta. O clique na mina abre o corte na
linha da frente de lavra. Passos de captura: `underground:section,75`, `underground:cave,2`, `underground:walk,4`, `hills`.

## Limites conhecidos
O relevo não muda durante o jogo. Quem dorme na gruta aparece no lugar dele; o corpo do jogador ainda não entra nela nem na galeria (#741).
