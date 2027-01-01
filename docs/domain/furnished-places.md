# Lugares mobiliados e elevador por dado (#1369)

Como encher de móvel e equipamento qualquer prédio: redação, hospital, escola, banco, celeiro. O cômodo e a parede estão em
[house-rooms.md](house-rooms.md); aqui está o que se escreve a mais. O exemplo é `scenarios/catalog/work-places.json` e o bloco `Rooms` de
`periods/campina-do-poente.json`.

## Cômodos
- `Rooms.kinds[].floor`: `{"kind": "tiles", "color": "e2ebe8"}`, o piso daquele cômodo.
- `Rooms.plans` (e `Furnishings`, com as mesmas chaves) vai do mais certo ao mais geral:

| Chave | Vale para |
|---|---|
| `"<tipo>"` | o térreo |
| `"<tipo>@top"` | só o último andar (a direção, a cobertura) |
| `"<tipo>@each"` | cada andar de cima, repetido: a torre inteira sai mobiliada |
| `"<tipo>@up"` | os andares de cima |

## O lugar da peça
| `place` | Onde fica |
|---|---|
| `head` | no meio da parede do fundo: altar, quadro, balcão |
| `rows` | em fileiras, de frente para ela: banco, poltrona |
| `rows-back` | em fileiras, de costas para ela: a mesa com a cadeira atrás |
| `spread` | solta no meio da sala, longe das outras: a vitrine, a sala de estar |
| ausente | encostada na parede, como antes |

O salão maior recebe mais peças pela regra `HomesBySize` ([house-rooms.md](house-rooms.md)).

`rooms` escolhe o cômodo e `near` a junta a outra peça. A peça que não cabe fica de fora: o caminho até a porta vale mais.

## Onde se trabalha
`post`: `{"cell": [0, 1], "use": "<uso>"}`. Quem trabalha no prédio ocupa a peça que tem posto, um por peça, na pose daquele uso: o jornalista
senta no computador dele, o caixa fica atrás do balcão. Sem posto livre, vale o chão do lugar ([work-stands.md](work-stands.md)).

## Móvel novo só com dado
`model.kind: "parts"` monta a peça com `shape`, uma lista de partes: `shape` (`box`, `cylinder`…), `size` e `offset` em metros a partir do
centro da pegada, `color`, `turn` em graus, `symmetry` (`x`, `z`, `xz`) e `material` (`wood`, `metal`, `plastic`, `fabric`, `screen`, `glow`…).
`screen` e `glow` acendem. Nenhum código novo é preciso para uma máquina nova.

## Elevador
- `Rooms.elevatorFrom: 3`: todo prédio com três andares ou mais tem um, na célula da escada. Sem o campo, só escada.
- Na cabine ou ao lado dela aparece «Elevador ▸», com os andares. Vai direto ao andar escolhido, na hora, como a escada; se há
  alguém parado na cabine daquele andar, espera-se. A escolha é do jogador: os moradores seguem mudando de andar pela rotina deles.
- O interior chega ao cliente com `elevator`; a cabine, as portas e o visor do andar são desenho.

## Onde mora
- Motor: `Domain/Objects/ObjectCatalog.cs`, `RoomCatalog.cs`, `RoomPlanner.cs`, `FurniturePlanner.Rows.cs`; `Simulation/Cities/WorkPosts.cs`,
  `BuildingRooms.cs`; `Simulation/Players/PlayerInteractions.cs` (`Ride`).
- Cliente: `furniture_models.gd` (`parts`), `interior_view.gd`, `lift_cabin.gd`, `lift_menu.gd`.
- Testes: `WorkPlaces1369Tests`, `test_work_places_1369.gd`.
