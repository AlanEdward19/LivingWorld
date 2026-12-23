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
- Despensa de partida: `seedPerMember` (5) unidades frescas por morador; o resto, seco (poucos dias: #298, [groceries](groceries.md)).
- Guarda (`storage`): geladeira, o congelador dela e o freezer, com capacidade; ao comer, o congelado sai por último
  e o lote acima de `useFirstAt` (0,45) vai primeiro e inteiro.

## Quem percebe, quem come mesmo assim
- Do estragado ao claro, a chance de perceber sobe de `notice.base` (0,35) a 1, mais o traço
  (`conscientiousness` 0,3 × (traço − 50)/50). Sorteio por pessoa e lote (`OneShot("spoil-look-…")`): o mesmo olhar sempre.
- Quem percebeu não come e joga fora (no uso e na passada da hora, quem está em casa acordado): aviso `food-threw`.
- **Come mesmo assim** quem não tem outra comida em casa e está com fome < `desperate.hungerBelow` (12),
  ou < `poorHungerBelow` (35) sem dinheiro para comprar: aviso `food-ateAnyway`.
- A escolha do que comer dá peso `eatFirst` (3) ao uso que gasta o que está passando (a sobra vai antes).
- #295: `items[].ready` (a refeição, 2) pesa o uso que gasta esse alimento enquanto há dele bom em casa: quem cozinhou come o que fez, não a comida crua na cadeira (vale o maior dos dois pesos). Antes, ~45% das refeições eram cruas com a pronta na geladeira e a última porção estragava; agora 5 a 8 de ~205 em 14 dias (`ReadyMeal295Tests`).
- #362 (AD-299): `items[].serves` (a refeição: 1) — a panela serve os dois. Numa refeição (uso com `untilFull`) que não cozinha, o prato leva a refeição pronta no lugar da
  comida crua enquanto há dela em casa que a pessoa não viu estragada (`FoodSpoilage.Served`): o casal come junto e quem fica com a cadeira come a segunda porção. Jogador e NPC.
  O lanche da geladeira segue com a crua; o peso da escolha não conta o que o prato substitui (sozinha, a pessoa senta à mesa). Crua com a pronta em casa, todas as refeições: 9 a 11 → 0 a 1 de ~215.
- #358 (AD-303): `items[].perEater` (a refeição: 1) — o fogão cozinha para quantos comem: o uso que produz esse alimento faz uma porção por morador vivo, até o que rende, e gasta na mesma
  proporção, arredondada para o mais perto (quem mora só faz 1 porção com 1 crua no fogão profissional, não 3 com 2; o casal faz 2 — com 1 crua no profissional). E a sobra vai antes do cru: o uso que gasta a crua com a sobra da panela em casa (`serves`)
  não ganha o `eatFirst` e vale 1/`ready` da sobra (o lanche da crua passando vencia a mesa). Quem mora só, 40 sementes × 28 dias: 105 cruas com a sobra em casa → 0; sobra no lixo 1 → 0.
  Na madrugada (#386) e na ceia, na hora de deitar (#341), só o uso curto é aceito: com `nightServes`, o lanche leva a sobra pronta, não a crua.
- Lista de compras e cozinhar contam só o que não estragou (`UsableStock`). Cozinhar com o estragado sem perceber
  faz a refeição já estragada (`taintWear`).

## Passar mal
- Comer o passando: chance `sick.passing` (0,5%); o estragado: de 0,5% (na validade) a `sick.spoiled` (60%) no claro.
- Sorteado, começa o episódio `food-poisoning` (náusea 85, diarreia 70, dor 55, fraqueza 45, febre 45; sobe 90 min, fica 6 h,
  desce 15 h) de 1 a 6 h depois. Aviso `food-sick`; a conta da casa soma `Sick`.
- **Vômito** (`Symptoms.vomit`): com náusea > 60, um sorteio por hora (`perHour` 0,5 × excesso); sorteado, num
  instante da hora larga tudo e usa o vaso (`vomit`, 4 min, oculto do menu: sede −10, higiene −6). Aviso `vomited`.
- **Vomitar alivia** (`relief: vomit-relief`): a náusea cai 30 por ~1 h e vem fraqueza 35 (deita, toma banho, bebe).
- **Fora de casa** (`outMin` 3): no trabalho fora do mapa, o turno acaba ali e volta para casa (`CareerWork.LeaveSick`,
  paga só o trabalhado; `vomited-work`); de visita, alguém da casa acode e a visita volta para casa (`Visits.GoHomeNow`;
  `vomited-visit`); na rua, curva-se onde está (`retch`, `outMin` minutos) e a fraqueza o leva para casa (`vomited-street`).
- **Diarreia** (def `diarrhea`, `drain`): a 100 de intensidade, bexiga −30/h (na taxa dela, aos poucos, #368) e sede −8/h (a água do corpo, #301).
  Mais idas ao vaso e mais copos d'água; acima de 35 não vai ao turno (`sick-call`). Humor "com diarreia".

## Conta da casa
`HouseFood`: comprado (unidades e moedas), comido (unidades e custo), jogado fora (unidades e valor), quem passou mal.
O custo é o preço do mercado mais barato no momento do lote.

## Para o cliente (contrato, aditivo)
- `CareerView.food` (nulo sem o bloco): `items [{resource, name, units, fresh, passing, spoiled, nextSpoilMs}]` e
  `account {sinceMs, bought, boughtCoins, eaten, eatenCoins, wasted, wastedCoins, sick, storage}`.
- Avisos no livro da casa: `food-threw`, `food-ateAnyway`, `food-sick`, `vomited`, `vomited-work`, `vomited-street`, `vomited-visit`.
- O uso `vomit` declara a pose `vomit` (recuo `eat`), o lugar à frente do assento (`slot` [0, 0,4]) e o giro (`facing` 180): o motor
  põe o corpo de joelhos diante do vaso, de frente para ele, igual para o jogador (`BusyView`) e o NPC (ocupante); o cliente só desenha.
- Na rua o corpo vira `BusyView` `use` `retch`, estado `retching` (vomita ali mesmo e volta para casa); quem o vê de fora o lê
  no observável (`body`) e o cliente o desenha curvado, mãos nos joelhos ([use-animations](use-animations.md)).
- O cliente desenha (`render/home_food_marks.gd`, pela ficha de quem mora na casa aberta): o prato amarelado na mesa com
  `passing`, esverdeado e com moscas com `spoiled`; o saco de lixo ao lado da pia por um dia de mundo após `food-threw`; a
  geladeira com o LED apagado e a poça do degelo quando `storage` é `room` numa casa com geladeira. #298: o freezer também
  (`account.freezer` falso ou em `account.broken`), e a peça quebrada leva a etiqueta laranja do conserto.

## Pendências
- #420 (AD-361): a comida fresca tem tipos por dado (lotes por tipo, o fogão só gasta o que vai ao fogão, a recusa do que enjoa): [pregnancy-cravings](pregnancy-cravings.md).
- #505 (AD-365): a validade por tipo (`kinds[].life`: o peixe estraga antes da carne), a saciedade e a dieta: [food-nutrition](food-nutrition.md).
- Fora do mapa num recado (posto, loja, mercado) o vômito não muda o caminho: só gasta o corpo e alivia.
- Fechadas pela #298 ([groceries](groceries.md)): o freezer está à venda, geladeira e freezer gastam luz e quebram; a casa compra (`bought` > 0).
- #299 (AD-330): com o conserto mais caro que uma nova (`broken` nos desejos, [day-plan](day-plan.md)), a casa com dinheiro acima da reserva compra outra; a quebrada vai para o lixo (a loja não a recompra) e o conserto não vem mais (`FoodSpoilage.Retired`, também quando o jogador a descarta).
- #424 (AD-331): a lista de conserto agora também leva os móveis gastos pelo uso (`BrokenStorage.Piece`): o mesmo pagamento à loja, aviso `wear-fixed`; ver [furniture-wear](furniture-wear.md).
