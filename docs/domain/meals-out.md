# Comida de fora: lojas, feira, lanchonete e marmita (#349)

> Para humanos. Código: `MealsOut`, `FairGround`, `Groceries` (`Ranked`, `FairDue`), `ShoppingLoader.MealsOut`, `CareerWork`, `WorkplacePlacer`.
> Dado: `Shopping.groceries.stores` e `Shopping.mealsOut` em `scenarios/catalog/home-life.json`; `places` 6–9 em `careers.json`;
> `Workplaces[]` 6–9 em `scenarios/periods/sandbox-casal.json`. Compra da casa: [groceries](groceries.md).

## O que é
Antes havia um mercado só, ninguém comia fora e a pausa do turno alimentava de graça. Agora a casa escolhe onde comprar,
vai à feira do sábado, come fora quando não tem comida, tempo ou disposição, e o turno come da marmita que sai da despensa.
Sem os blocos no dado, o mundo é o de antes, com o mesmo hash.

## Onde comprar (`groceries.stores`)
- O custo de uma loja é o **preço da unidade + o caminho** (ida e volta × `minuteCost` 0,75) **dividido pela lista**.
  A compra grande paga a caminhada de 22 min ao supermercado (preço 2 contra 5); a passada pelo fresco fica no mercado ao lado.
- `shelfWear` (0,1): o supermercado longe vende o fresco com parte da validade já gasta.
- **Feira** (`fair`, sábado das 7 às 13): só o fresco (`freshOnly`). Vai a casa a até `nearMin` (15) com menos de `belowDays`
  (4) dias de fresco, uma vez por feira, e traz até `targetDays` (5). A ida só pelo fresco no sábado cedo espera a feira abrir.
  Quem vende, a hora de cada casa e o passeio na feira: [street-fair](street-fair.md).
  Ela também espera `topUp.minGapDays` (2) desde a última ida: quem comprou ontem não volta só pelo fresco.
- `big.earlyHours` (12): a poucas horas de vencer a compra da semana, a casa que sairia só pelo fresco já faz a grande.
- **O aperto vale em qualquer loja** (#350): onde não há o básico, a sacola leva a comida até a renda e guarda o das contas que
  vencem antes dela; sem dinheiro para as duas coisas, comer até a renda vem primeiro.
- Quem tem comida até a renda e não paga a lista **não vai** (nem ao mercado, nem à feira). O jogador que escolhe a loja na roda
  leva a lista da casa até onde a carteira der.
- O que vai nas lojas novas vem do fornecedor (`Shopping.supply`), pago do caixa delas.

## Comer fora (`mealsOut`)
Com a fome abaixo de `hungerBelow` (65) e em casa, a pessoa sai para comer por um destes motivos:

| motivo | quando | aviso |
|---|---|---|
| `empty` | menos de 0,25 dia de comida em casa | "{who} saiu para comer fora ({place}): não há comida em casa." |
| `time` | falta menos de `cookMin` (60) até sair para o compromisso | "{who} saiu para comer fora ({place}): não dá tempo de cozinhar." |
| `tired` | sono abaixo de `tiredBelow` (40), no máximo uma vez a cada `tiredEveryHours` (72) | "{who} saiu para comer fora ({place}): cansaço demais para cozinhar." |

- O lugar é o de menor preço + caminho − o que a refeição dá (`gains` × `pointCoins`), aberto na chegada e a tempo do turno.
- **Dinheiro**: fica sempre guardada a comida do mercado até a próxima renda (a conta do balcão, #350). A aposentada com
  pouco compra a comida de dias, não uma refeição.
- `choresWait`: a louça espera quem está cozinhando agora (quem volta do turno com fome cozinha fora da hora da casa).
- `takeaway`: traz a refeição de quem ficou em casa com fome, com a mesma conta do dinheiro. Se não dá para todos, a criança vem
  primeiro, depois quem tem mais fome, e a refeição fica guardada para eles por `takeawayHoldMin` (120). Quem está enjoado não pede.
  A moeda vai ao caixa e a refeição sai do estoque.

## A marmita (`mealsOut.lunch`)
- Quem sai para o turno com pausa que mata a fome leva da despensa o primeiro item de `box` que houver: a refeição pronta
  (`share` 1) ou o cru (0,9 da pausa). Quem trabalha em casa não leva.
- Sem marmita, compra o almoço perto do trabalho, se sobra dinheiro além da comida da casa até a renda. Sem nada, a pausa não mata a fome (`LunchesMissed`).

## Lugar sem prédio (`Workplaces[].NoBuilding`)
Caixa, estoque e preço num ponto do mapa, sem casa construída e sem vaga (`MaxVacancies` 0; o carregador recusa outra coisa).
A feira tem banca no largo só enquanto está aberta; os outros ficam fora do mapa, como o escritório da carreira.

## A feira à vista (#788)
- `fair.stalls` (4): quantas barracas o motor monta (`FairGround`), encostadas nas paredes do largo, do ponto da feira para fora. Nunca
  em rua, na frente de porta nem na passagem dela; sem parede que chegue, no aberto. É só desenho: 0 ou ausente, o mundo é o mesmo.
  O alcance é o raio do largo (`CityLayout.SquareRadiusCells`) mais 2.
- Quem sai para a feira já vai para a barraca com menos gente na hora dela (`GroceryTrip.Stall`) e não troca. O jogador compra na
  frente de qualquer uma. Dois na mesma mesa ficam lado a lado; o terceiro, atrás (`queue_offsets`, 0,6 m entre corpos).
- Quem está na parada da ida (`stayMin`) aparece numa barraca, virado para a mesa; a caminho segue fora do mapa. O corpo do jogador
  não: a cena de fora é que o mostra.
- Contrato, aditivo: `livingState.fairs` no retrato da cidade; `fairUpserts` e `fairRemoved` no delta (`stalls[].cell` e `side`, `goods`,
  `opensAtMs`, `closesAtMs`); a pessoa traz `actionTarget` `stall`.
- Godot (`fair_stalls.gd`): a feira é um nó e um desenho (malha repartida), sem nada por quadro. A mesa sai 0,4 m da parede e o meio da
  célula fica livre; quem anda desvia dela pelo índice dos postes.

## Para o cliente (contrato, aditivo)
- `reach` da casa (`errands`): verbos `store:<tipo>` (com `quantity`) e `eatout:<tipo>`, um por lugar aberto na chegada e que cabe antes
  do turno. Sem dinheiro para uma unidade, a recusa vem antes da caminhada. A meta de comida só aponta para banca que existe agora.
- `career.errand.kind`: `store`, `fair` e `meal`, além de `market`. Recusas com `compras:` ou `fora:` na frente.
- `food.account`: refeições fora e o que custaram, idas à feira, marmitas e almoços comprados.
- Godot: a roda **Sair ▸** lista os lugares; a cena de fora diz onde a pessoa está; o painel **O** mostra a comida de fora.

## Números (14 dias)
| medida | antes | com a #349 |
|---|---|---|
| 275/11/280: gasto com comida | 939/973/959 | 965/1024/941 |
| 275/11/280: unidades comidas | 285/286/283 | 359/358/364 |
| 275/11/280: comida jogada fora | 2/4/2 | 0/3/1 |
| 275/11/280: fome mínima · média | 21/26/35 · 82 | 21/26/27 · 82 |
| 275/11/280: refeições fora · idas à feira · marmitas | — | 1/2/1 · 3/4/2 · 77 |
| 24 sementes: tempo com fome abaixo de 20 | 0,120% | 0,131% |
| 24 sementes: fome média | 81,6 | 81,4 |
| 24 sementes: gasto por mundo | 956 | 952 |
| 24 sementes: comida jogada fora por mundo | 3,1 | 1,0 |
| 24 sementes: mortes | 0 | 0 |
| 32 sementes com a luz cortada: intoxicações | 32 | 18 |

O tempo com fome não mudou de fato: 0,011 ponto são 18 min somados nas oito pessoas em 14 dias, e 87% dele é de quem está enjoado (antes, 86%).
Comem mais da despensa porque a pausa do turno deixou de ser de graça; o supermercado e a feira seguram o gasto. Sem luz
adoece menos gente porque a marmita leva a sobra da véspera antes de ela passar.
Testes: `MealsOut349Tests`, `Fair788Tests`, `client/godot/tests/test_groceries.gd`, `test_fair_stalls_788.gd`.
