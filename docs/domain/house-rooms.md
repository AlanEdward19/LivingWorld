# Casa de verdade: parede em aresta e cômodos (#226, M2 da fatia jogável #246)

Antes, a borda da planta inteira era parede-célula: a casa inicial 3×3 sobrava 1 célula de piso (a escada) e não cabia móvel.
Agora **toda célula da planta é piso** e a parede é uma **aresta entre duas células**. Uma casa 3×3 tem 9 pisos (4,5 × 4,5 m).
Código: `Domain/Cities/Buildings/` (`BuildingFootprintGenerator`, `BuildingLayoutGenerator`, `WallSegment`, `RoomPlanner`,
`RoomCatalog`, `FurniturePlanner`), `Simulation/Cities/BuildingRooms.cs`, `Simulation/Players/PlayerGround.cs`.

## Planta
- `FootprintCell.Material`: só `Floor`, `Door` (a célula de entrada: piso com a abertura na aresta de fora) e `Stair`.
  As células de parede (`StoneWall`/`WoodWall`) deixaram de existir; esses materiais ficam no **trecho de parede**.
- `FloorLayout.Walls`: uma `WallSegment {A, B, Material}` por aresta da borda (A antes de B por linha e coluna), sem a porta.
  `FloorLayout.Doors`: a abertura da porta da rua (só no térreo; nos andares de cima a aresta vira parede).
- A pegada não mudou aqui; desde #214 (AD-343) ela vem em metros do motor (casa comum 6 × 9–12 m, ver [building-size](building-size.md)).

## Cômodos: dado do cenário, algoritmo no código
- O cenário declara em `Rooms` (ao lado de `Objects`/`Furnishings`): `kinds` (`id`, `uses` = ids de `ActionType` que o cômodo atende,
  `weight` = proporção da área, `minCells`, `minSide` = lado do quadrado que o cômodo tem de caber, #251) e `plans` (por tipo de prédio ou `"default"`; `"<tipo>@up"` para os andares de cima):
  a lista ordenada de cômodos. O primeiro é o que a porta da rua abre; os outros se encadeiam a partir dele.
- `RoomPlanner` (puro, sem RNG nem tick) divide o andar por cortes retos proporcionais ao peso, cada lado conexo, e liga
  os cômodos por **uma porta por ligação** de uma árvore que parte da entrada (a aresta de menor hash entre dois cômodos).
  Andar pequeno demais perde cômodos do fim do plano; com menos de dois fica um cômodo só. Sem `Rooms`, um cômodo só.
  Com `minSide` 2 o corte não deixa faixa de 1,5 m: todo cômodo cabe 3 × 3 m (o catálogo do menu; ausente ou 1 = sem exigência, e o mundo gravado antes reabre com o mesmo hash).
- Mobília: cada peça vai às células dos cômodos cujo `uses` casa com um `Action` dos pontos de uso do objeto (a cama no cômodo
  de dormir, a mesa no de comer); `rooms` da peça vence (a mesa na cozinha) e, sem esse cômodo no andar, vale o uso; sem uso
  declarado ou sem cômodo que atenda, em qualquer um. Sempre mantém o caminho:
  toda célula livre continua ligada à porta atravessando só portas. Prefere encostar na parede (fundo da peça para ela).

## Passo e contrato
- `PlayerGround.TerrainRefusal` (e a máscara `GET /players/{id}/ground`, a mesma regra) barra o passo pela **aresta** fechada
  (de fora ou de cômodo); diagonal só sem tocar nenhuma aresta fechada; de fora para dentro só da soleira à célula da porta.
- Aditivo: `layout.floorLayouts[].walls/doors` (interior), `rooms[]` (`rooms`, `walls`, `doors` por andar) no snapshot do interior,
  `groundWalls`/`groundDoors` nos prédios da cidade e do escopo. O cliente desenha só onde o motor diz (`wall_panels.gd`).
- Célula de casa do domicílio (`DwellingCapacity.InteriorCellOf`): a de piso logo à frente da porta, por dentro.
- Sem compatibilidade com mundos salvos (decisão do dono, AD-215): a planta muda, goldens regravados.

## Pegada e giro dos móveis (#266, AD-233)
- O catálogo (`scenarios/catalog/home-life.json`, `home-build.json`) dá a cada móvel `footprint: [largura, profundidade]` em células (cama 1×2, sofá 2×1, o resto 1×1; sem ele vale 1×1),
  `near: [ids]` (a cadeira junto da mesa, de frente para ela) e `model: {kind, sizeM:[l,p,a] em metros, align: back|center, style: {papel: cor}}`. O código só tem os geradores genéricos por `kind`.
- A origem (`Spot.Cell`) é a célula de trás à esquerda; o giro (0, 90, 180, 270) gira a pegada em volta dela, com o fundo para a parede (`ObjectFootprint`, o cliente repete a conta em `furniture_footprint.gd`).
- Uma regra só (`FurniturePlacement`) para o planejador e para comprar/mover: toda a pegada em piso, nenhuma célula de outra peça, fora da passagem das portas, sem aresta de parede entre as células da
  pegada, o fundo encostado na parede quando o móvel pede, um lado livre para usar (frente ou lados) e a casa sempre ligada à porta. Sem `Rooms` no catálogo e sem pegada, o plano de uma célula de sempre.
- **Causa do móvel dentro da parede**: o modelo era desenhado em unidades de célula (a cama 1,2×1,4 de uma célula só), com a parede de 0,22 de espessura centrada na aresta; o motor só conhecia uma célula.
  Agora o modelo cabe na pegada menos a meia parede (`sizeM ≤ células × 1,5 m − 0,33 m`), centrado nela, e o ponto de uso (`ObjectUsage.Resolve`) parte do centro da pegada.

**Câmera de dentro (#268, AD-235)**: o cliente enquadra o cômodo do corpo (`rooms` do motor): corpo no centro, quatro cantos do chão no campo de visão, parede do lado da câmera cortada.

## A cama de cada um (#516)
- `Furnishings` aceita `"<tipo>@up"` (e `"default@up"`): a mobília do andar de cima, posta só lá. A casa de família do menu tem baú e banco no quarto de cima.
- `FamilyBeds: {"<tipo>": {"object", "max"}}` (ao lado de `Furnishings`): a cama que a casa ganha por morador que ainda não tem a sua. No menu, a enxerga (`straw-bed`), até 8.
  Erro na borda diz o campo (`FamilyBeds.-1.max`). Sem o bloco, a casa e o hash de antes.
- **Quem dorme onde** (`Objects/FamilyBeds.cs`): o chefe e o cônjuge dividem a cama que dorme dois (`sleepPlaces`); cada um dos outros tem a sua, por id, a mesma toda noite, NPC ou corpo do jogador.
  Com duas famílias na mesma casa a conta é do prédio, família por família pela data da mudança (`Household.JoinedHomeAtTick`, canônico, omitido para quem estava lá primeiro): o dono não troca de cama quando
  chega hóspede, nem se for um viúvo na cama de casal. O hóspede fica com o que sobra; depois das camas, um pedaço de chão para cada um.
  Cama só se divide com o próprio cônjuge. Quem chega e acha a sua ocupada (a conta mudou com alguém já dormindo) vai, até a noite seguinte, para uma cama de solteiro vazia, para a enxerga que a casa
  ainda pode pôr ou para o chão; a cama do casal ele não toma, mesmo vazia, porque os donos ainda vão deitar. Ninguém é tirado de onde dorme.
  Nos mundos com `Needs` vale o mesmo (`SleepPlace.Settle`); lá, quem não tem cama tenta antes o sofá. O cliente recebe quem dorme no chão sem peça.
  Quem não acha lugar põe mais uma ao deitar. O lugar das `max` camas é planejado de uma vez, depois da mobília da casa (quarto de baixo primeiro, o resto em cima), então a cama nova não muda peça nem índice.
- `Building.FamilyBeds` (canônico, omitido com 0) conta as camas postas; só cresce: a cama fica quando alguém sai de casa.
- O cliente deita a pessoa na peça cuja pegada contém a célula que o motor deu (`interior_view.gd::_slot_under`).

## Quem não tem leito (#182)
- `FamilyBeds.<tipo>.floorRest` (0 a 1, opcional; 0,8 no menu): o quanto recupera o sono de quem mora numa casa com mais gente que leitos e dorme no chão dela (`FamilyBeds.FloorRestOf`, lido por
  `RestPlaceResolver`). É mais que o descanso de quem não tem casa (`HomelessSleepEfficiency`, 0,5): há teto e fogo. Quem tem leito descansa como antes.
- **Contágio**: a parte dos moradores que dorme no chão conta como aperto na sujeira da casa (`Quarter.HomeSqualor`, que pesa em `OutbreakSystem`), se for maior que o aperto de gente por andar.
- **Cliente**: quem dorme no chão vem sem `usingObject`, para não aparecer deitado na cama de outro.
- Sem o campo, descanso, contágio e hash são os de antes.
- O lugar de cada peça é o mesmo em dois processos (`furniture-digest <arquivo do cenário>` nos Workers) e continua dentro da planta depois de dez anos (`FurnitureTenYears182Tests`).

## Cada casa do seu jeito (#1505)
- `FurnishingSwaps: {"rug": ["rug", "pouf"], ...}` (ao lado de `Furnishings`): o que pode vir no lugar de cada móvel da lista. Entra uma opção a mais, que é o próprio móvel; repetir um
  id pesa mais. A escolha sai do id do prédio (`HouseChoice`), sem sorteio e sem nada gravado: a mesma semente dá a mesma casa. Num prédio de andares iguais (`@each`) há três plantas mobiliadas
  que se revezam. A troca fica no lugar que o plano deu ao móvel da lista (por isso não pode ser maior que ele) e tem de ter todos os usos dele, e o índice das peças não muda. Sem o campo, a mobília e o hash de antes; o mundo já criado fica como estava.
- `Rooms.kinds[].ownOnly: true`: a mobília de partida sem cômodo certo não vem para este (o abajur no banheiro). O morador continua livre para pôr o que quiser.
- `HomesBySize[]` (até 40 regras): `id` (o cenário troca a do catálogo com o mesmo id), `has` (os cômodos que o andar já tem), `fromCells` (a partir de quantas células), `rooms` e `furniture` (o que entra a mais), `every` (os móveis entram outra vez a cada tantas células, até 8 vezes). As regras que valem somam: o andar
  pequeno fica com a lista do tipo, o grande ganha quartos, banheiro e móveis. Só cresce o prédio com medida declarada. A regra de um cômodo que o mundo não tem não conta.
- `Presentation.houseStyles[]` (até 40; também em pacote): `id`, `pieces` (cor por material, `wood`, ou por modelo e material, `sofa.fabric`, que vence), `floors` (`sala: {kind, color}`) e
  `walls` (`sala: cor`). Só aparência, então o mundo antigo também ganha. Sem ele valem os de `scenarios/catalog/house-styles.json`, 14 modernos e 8 antigos, pela época do mundo.
- Só tem estilo o prédio com `quarto`. A casa tem um gosto só; no prédio de apartamentos, cada andar tem o seu. A tinta que o morador passou vence a do estilo.
- Quem decide: `Objects/HouseStyles.cs`; quem leva à tela: `InteriorProjector`; quem pinta: `object_factory.gd::styled` e `interior_view.gd`.
