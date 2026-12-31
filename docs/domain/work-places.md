# Onde nasce a oficina, a lavoura e a casa de quem funda (#195)

Quem abre uma oficina compara alguns lotes de rua e fica com o que custa menos por ano. Nada marca bairros no mapa. A casa já escolhia assim ([build-works](build-works.md)); aqui a mesma conta chega ao trabalho.

## A conta de cada lote (`WorkPlaces`)
Tudo na moeda da escolha da casa: horas pela rota × o valor da hora (jornal ÷ jornada).
- **Quem vai trabalhar**: ida e volta por dia da turma, contada das casas mais perto com gente sem emprego ou do ofício.
- **Freguesia e insumo**: viagens por ano entre ela e quem usa o que ela faz (insumo, ferramenta) ou faz o que ela consome, em cargas de
  `UnitsPerTrip`; se vende comida, a ida das casas. Com outras do mesmo ofício, a freguesia se reparte.
- **Incômodo** (`NuisanceByLocationType`): cada família a menos de `NuisanceRadiusCells` perde até `NuisanceDaysPerYear` dias de jornal
  por ano. A casa que já ouve um ofício igual não perde de novo. Quem incomoda é dado do cenário (`CityLayout.Streets.Places`): a
  ferraria na vila de código e nos três tamanhos do menu, a marcenaria (metade) na Campina e no Vale; o código não supõe nenhum.
- **Terra**, só na lavoura: a caminhada até o canteiro livre mais perto e o dia perdido de quem fica sem terra. O campo de outra lavoura,
  o prédio e a rua não contam como terra.

A casa nova também paga o incômodo na escolha dela, então a moradia se afasta da ferraria e a ferraria da moradia.

## A rua do ofício (#900, `CompareRules`, `ShopCustom`)
O freguês (casa, oficina, cidade) não sabe de longe o preço do dia: vai a um lugar e compra do mais barato que vê ali; o que faltar, no lugar
seguinte. Escolhe o lugar pela ida menos o que espera poupar comparando: o menor de n preços com desvio-padrão de 0,19 (o piso da faixa de 0,19 a
0,36 de [Kaplan e Menzio, 2015](https://www.nber.org/papers/w19877)). É a explicação de [Wolinsky, 1983](https://ideas.repec.org/a/rje/bellje/v14y1983ispringp275-282.html)
para lojas iguais ficarem juntas. Quem abre soma ao custo do lote a venda de um ano que ficaria com os outros. Em 20 sementes, três ferrarias
abertas em seguida ficam mais perto umas das outras em 14, mais longe em nenhuma e no mesmo lugar em 6. Ir só ao mais perto fazia o contrário
(mais longe em 13). O alcance da vista (`SightCells`, 30 m) é estimativa. `LW_900=off` ou `Compare` ausente (mundo salvo antes): como antes.

## Quem usa
A oficina de quem empreende ([venture](venture.md)) e a obra da fila da cidade que tem local de trabalho. O que nasce com o mundo
(cenário, semeadura) fica onde o cenário pôs.

## A casa de quem funda (`FounderHouse`)
O aglomerado já existe quando vira cidade. Por isso não é a casa que vai ao largo: o largo se abre na porta de quem liderou a saída, um
pouco para o lado se for preciso para não cobrir prédio nem água. Se ali ele cobriria mais do que no centro do aglomerado, fica no
centro. O valor da casa e os lotes seguintes já partem do largo. Quem funda sem ter casa ali escolhe o primeiro lote.
`City.FounderHouse` guarda o prédio; o cliente recebe `houseOfFounderId` no prédio e o link na ficha da cidade.

## Limites
- Vale só com a rua e a busca de água de verdade e com água no mapa; sem isso, o lote mais perto do largo, como antes.
- `StreetRules.Places` nulo (`LW_195=off`) devolve a colocação de antes.
- Os números do incômodo (raio, dias de jornal) são estimativas sem fonte firme. **Precisam de conferência.**

## Custo
A escolha só acontece quando alguém abre: 2 ou 3 vezes em cinco anos na metrópole do menu (cerca de 440 pessoas), 8 a 18 ms e 2,6 a 2,8 MB cada.
Diluída no tick dá no máximo 1,0008 em tempo e 1,005 em alocação. `WorkPlacesCostReport` (relatório, fora do gate) repete a medida da escolha.
