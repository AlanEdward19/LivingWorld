# Comida que estraga, geladeira e intoxicação (#322, AD-270)

> Para humanos. Código: `FoodSpoilage`, `FoodLedger`, `SpoilageLoader`, `Vomiting` (Simulation/Objects), `Spoilage.cs` (Domain/Objects).
> Dado: bloco `Spoilage` (e `Symptoms.vomit`, causa `food-poisoning`) de `scenarios/catalog/home-life.json`. Sem o bloco nada roda.

## O que é
A despensa do sandbox nunca estragava. Agora a comida fresca e a refeição pronta têm validade, a geladeira
alonga e a geladeira sem luz (conta cortada) deixa de guardar. Quem cheira o estragado joga fora; quem come
passa mal pelo gancho dos sintomas (#320). A mesma regra vale para o corpo do jogador e para o NPC.

## Lotes e desgaste (preguiçoso)
- `world.Food` (nulo sem o bloco): por casa, os **lotes** frescos (`FoodLot`: recurso, unidades, desgaste, custo).
  O resto do estoque são mantimentos secos, que duram. A compra traz `share` fresco (comida 0,5; refeição 1).
- Desgaste = fração da validade vivida: `Wear + (agora − AtMs) / validade[guarda]`, **calculado na leitura**.
  Só a troca do lugar de guarda (conta cortada ou paga, passada da hora cheia) assenta o desgaste.
- Validade (`lifeHours`): comida fresca 48 h no ambiente, 168 h na geladeira; refeição 10 h / 96 h; `freezer` 2160 h.
- Estados (`states`): fresco < 0,75 ≤ **passando** < 1 ≤ **estragado** < 1,6 ≤ **claramente estragado**.
- Despensa de partida: `seedPerMember` (9) unidades frescas por morador; o resto, seco.

## Quem percebe, quem come mesmo assim
- Do estragado ao claro, a chance de perceber sobe de `notice.base` (0,35) a 1, mais o traço
  (`conscientiousness` 0,3 × (traço − 50)/50). Sorteio por pessoa e lote (`OneShot("spoil-look-…")`): o mesmo olhar sempre.
- Quem percebeu não come e joga fora (no uso e na passada da hora, quem está em casa acordado): aviso `food-threw`.
- **Come mesmo assim** quem não tem outra comida em casa e está com fome < `desperate.hungerBelow` (12),
  ou < `poorHungerBelow` (35) sem dinheiro para comprar: aviso `food-ateAnyway`.
- A escolha do que comer dá peso `eatFirst` (3) ao uso que gasta o que está passando (a sobra vai antes).
- #295: `items[].ready` (a refeição, 2) pesa o uso que gasta esse alimento enquanto há dele bom em casa: quem cozinhou come o que fez, não a comida crua na cadeira (vale o maior dos dois pesos). Antes, ~45% das refeições eram cruas com a pronta na geladeira e a última porção estragava; agora 5 a 8 de ~205 em 14 dias (`ReadyMeal295Tests`).
- Lista de compras e cozinhar contam só o que não estragou (`UsableStock`). Cozinhar com o estragado sem perceber
  faz a refeição já estragada (`taintWear`).

## Passar mal
- Comer o passando: chance `sick.passing` (0,5%); o estragado: de 0,5% (na validade) a `sick.spoiled` (60%) no claro.
- Sorteado, começa o episódio `food-poisoning` (náusea 85, dor 55, fraqueza 45, febre 45; sobe 90 min, fica 6 h,
  desce 15 h) de 1 a 6 h depois. Aviso `food-sick`; a conta da casa soma `Sick`.
- **Vômito** (`Symptoms.vomit`): com náusea > 60, um sorteio por hora (`perHour` 0,5 × excesso); sorteado, num
  instante da hora larga tudo e usa o vaso (`vomit`, 4 min, oculto do menu: sede −10, higiene −6). Só em casa. Aviso `vomited`.

## Conta da casa
`HouseFood`: comprado (unidades e moedas), comido (unidades e custo), jogado fora (unidades e valor), quem passou mal.
O custo é o preço do mercado mais barato no momento do lote.

## Para o cliente (contrato, aditivo)
- `CareerView.food` (nulo sem o bloco): `items [{resource, name, units, fresh, passing, spoiled, nextSpoilMs}]` e
  `account {sinceMs, bought, boughtCoins, eaten, eatenCoins, wasted, wastedCoins, sick, storage}`.
- Avisos no livro da casa: `food-threw`, `food-ateAnyway`, `food-sick`, `vomited`.
- `BusyView` do corpo: `use` `vomit`, pose `toilet` (o cliente pode desenhar inclinado sobre o vaso).
- A desenhar (não feito): comida com cor/mosca por `passing`/`spoiled`, saco de lixo após `food-threw`,
  geladeira apagada quando `storage` é `room` numa casa com geladeira.

## Pendências
- Não há freezer no catálogo de objetos (o dado já aceita `kind: freezer`); a geladeira não quebra nem gasta luz.
- O vômito não alivia a náusea; não há diarreia; fora de casa não vomita.
- No sandbox ninguém compra comida em 14 dias (despensa de 400 por morador): `bought` fica 0.
