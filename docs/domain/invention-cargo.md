# Carga, material e peixe como coisas físicas (#176)

Parte de [invenção por composição física](invention.md) (ADR-0045). Dado do cenário: o bloco `Invention.Cargo` liga; sem ele
o mundo e o hash são os de antes. Membro desconhecido ou valor fora da faixa é erro que cita o campo
(`CargoRulesReader`, `CargoRules.Validate`). `{}` usa os valores abaixo.

## Um lugar só
Cada peça (`CraftedItem`) está num lugar: em casa, com quem a leva (`InventionLedger.HeldItemsOf`), na banca
(`MarketId`) ou no chão (`Leavings`). Só serve a quem a tem (`Gear`): veículo que saiu de manhã não serve a quem
ficou, e quem vai ao mercado saindo do trabalho não conta com o cesto que ficou em casa (`Gear.CarrierOf`). Quando a casa
acaba sem herdeiro, a peça, mesmo exposta à venda, volta para a mão de quem sobrou. O que vai nas mãos e no recipiente é um inventário só, com o mesmo limite de peso e volume; a ficha da
pessoa (`NpcPackView`) mostra as duas coisas.

## O que derrama e o que estraga (`Spill`)
- Recipiente é fechado quando uma peça cobre `LidCoverPm` da abertura: a sonda mede, ninguém declara "tampa".
- Líquido em recipiente aberto se perde por distância, mais no chão sem calçamento. Perto, o cântaro maior entrega
  mais; longe, o que fecha. A despensa em recipiente fechado estraga menos.
- O que se perdeu vira horas de trabalho perdidas e entra como problema (`InventionMind.NeedsClosed`): a busca passa
  a propor peça que cobre.

## Material que acaba (`RawMaterials`)
Madeira, junco, couro, resina e pedra são recursos da economia. Quem faz a peça usa o que tem em casa, compra ou
colhe, o que custar menos tempo; a colheita sai da árvore do mapa (`TreeLedger`, #243) ou do estoque da célula, que
volta por crescimento logístico (pedra não volta). Se nem somando casa, vendedores e natureza há o bastante (`Enough`), a encomenda não
abre; se faltar no meio, ela espera `MaterialWaitDays` e é largada. Nos dois casos a pessoa só volta a tentar depois de
`RetryAfterFailureMonths`.
O cascalho da obra de rua sai da mesma conta.

## Pescaria (`FishingOuting`)
No mês a casa com uma peça que serve escolhe quem pesca. Na hora livre, de dia e com tempo bom, a pessoa vai à beira
d'água com a peça, as horas são ação dela (não conversa, não ajuda na obra, não descansa) e ficam registradas. O
peixe volta na carga, se come antes do grão, estraga por dia na taxa dele e a sobra se vende aos vizinhos.
`EconomyRules.FoodIn` soma grão e fresco para quem decide se falta comida.

## Peça vista e lembrada (`DesignSights`)
Quem chega ao mercado vê a peça exposta; quem chega à água vê a de quem pesca; na rua vê a em uso. Fica a lembrança
`LifeEventKind.SawDesign` (`Other` = id do design com sinal trocado, para nunca parecer uma pessoa). Quando o
problema aperta, a cópia sai do que se viu ou do que mais se lembra. A lápide do design perdido conta quem lembra.

## Valores e de onde vêm
| Campo | Padrão | Origem |
|---|---|---|
| `OpenSpillPmPerKm` | 50 ‰ por km | o líquido derrama porque a passada fica perto da frequência dele no balde (Mayer e Krechetnikov, 2012, *Phys. Rev. E* 85, 046117); a taxa é escolha do modelo |
| `SoftGroundSpillPm`, `ClosedSpillPm` | 1500, 50 ‰ | escolha do modelo |
| `LidCoverPm`, `ClosedSpoilagePm` | 900, 300 ‰ | escolha do modelo |
| `Materials[].UnitGrams` | madeira e pedra 12,5 kg; junco 5; couro 4; resina 1 | madeira e pedra: a unidade que a obra já usa; os outros, o que uma pessoa carrega de uma vez |
| `Materials[].GramsPerCell`, `RegrowthPm` | por material | escolha do modelo |
| `FishUnitGrams` | 3100 g | energia da ração de grão (700 g, ~2400 kcal) em carpa crua, 1270 kcal/kg (USDA), 60% comestível |
| `FishSpoilagePmPerDay` | 300 ‰ | peixe fresco sem sal nem gelo dura de 2 a 3 dias |
| `FishValuePm`, `FishSaleRadiusCells` | 1200 ‰, 100 células | escolha do modelo |
| `ShoreSightCells`, `SightSalience` | 20 células (30 m), 20 | escolha do modelo |

"Escolha do modelo" = sem medida de campo por trás: é o que ajustar primeiro se aparecer uma.

## Medir
`LW_PROVISION=+cargo` nos relatórios do `Workers`; `LW_MEASURE_CARGO=1` em `compare-simulation-cost.sh`.

## Limite conhecido
O cântaro simples, que toda casa tem, não é uma peça: não tem massa nem gasta.
