# Tipos de comida, desejos e aversões da gestante (#420, AD-361)

> Para humanos. Código: `Cravings`, `FoodSpoilage` (`AddSplit`, `KindStock`, `Take`), `Groceries` (`Craving`, `CravingRun`,
> `CounterKind`, `PlayerCraving`), `PregnancyBody.CooksFor`, `HomeTending` (Simulation/Objects); `FoodKind`, `PregnancyCravings` (Domain/Objects).
> Dado: `Spoilage.items[].kinds` e `Pregnancy.cravings` de `scenarios/catalog/home-life.json`. Sem os dois, o mundo é o de antes.

## Variedade de comida (por dado)
- A comida fresca (recurso 1) tem tipos: `{id, name, share, price, cook, shelf}`. **share**: parte da compra comum
  (carne .18, frango .2, peixe .07, ovos .1, legumes .22, fruta .15, pão .08; sorvete e chocolate 0 = só a compra avulsa).
  **price**: fator sobre o preço do balcão (a média da compra pesada pelo share dá ≈1: o gasto da casa não muda).
  **cook**: vai ao fogão (carne, peixe...) ou se come como está (fruta, pão, doce). **shelf**: parte do estoque do mercado.
- A compra e a despensa de partida se dividem em lotes por tipo (maior resto; empate roda pelo número do lote).
- O fogão gasta só tipos que vão ao fogão; a refeição pronta herda o tipo que foi para a panela (`PendingKind`).
- #505 (AD-365): a validade, a saciedade, a diversão, a dieta e o gosto por tipo: [food-nutrition](food-nutrition.md).

## Desejo do dia
- `cravings {weeks, chance, kinds, buy, fun, weight, eatBelow, aversions}`. Por dia, sorteio do RNG do mundo
  (`DrawFor("craving", pessoa, dia)`) contra `chance × curva das semanas`; o tipo pelo peso de `kinds`, sem os que enjoam.
- Aviso `pregnancy-craving` uma vez por dia. Matar o desejo (comer o tipo) soma `fun` à diversão e avisa `craved`.
- Ao comer, o lote do tipo desejado vai primeiro; o uso que o serve pesa `weight` na escolha.
- `eatBelow` (85): com o desejado em casa e sem ir ao fogão (sorvete, fruta), ela vai ao lanche com fome abaixo disso.
- A casa deixa o desejo para ela: quem mora com a gestante não come o tipo desejado enquanto houver outra coisa.

## O parceiro vai comprar
- Sem o tipo em casa, um adulto em casa e à toa (pelo cuidado da casa, `HomeTending`) sai **só pelo desejo**: a mesma
  ida `ShopTrip` (eventos `ga`/`gb`), mercado aberto, dinheiro para uma unidade, sem esperar a chuva. Uma ida por dia.
  A gestante só vai ela mesma se não há outro adulto em casa. Compra `buy` unidades, limitado à prateleira do tipo.
- Na ida comum da semana, o desejado entra junto na lista. Sem achar no mercado: aviso `cravingNone`.
- Desejo que vai ao fogão e só existe cru em casa: o parceiro cozinha para ela (`cookedCraving`).

## Aversões
- `aversions {weeks, count, kinds}`: `count` tipos sorteados uma vez por gravidez (`StreamStateFor("aversion", ...)`),
  enquanto a curva de semanas > 0. Ela não come esses lotes (não joga fora) e pega outro; sem outro, segue a regra do
  estragado (com fome apertando come). Motivo da recusa: "o enjoo da gravidez não deixa comer o que há".

## Jogador
- Mesmas regras no corpo do jogador (desejo, aversão). O parceiro conduzido vê no **Sair ▸** a ida
  "Comprar sorvete para Marina (desejo)" (verbo `craving`); a gestante conduzida, sozinha em casa, "Comprar sorvete (desejo)".
  Recusa com o motivo do motor ("Não deu para ir ao mercado: ..."). Teste do cliente: `test_groceries.gd`.

## Números
Ver a tabela da medida em AD-361 ([decisions-log](../decisions-log.md)) e o PR da #420.
