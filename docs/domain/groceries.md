# Compras da casa: despensa, geladeira, freezer, mercado e fornecedor (#298, #328, AD-279)

> Para humanos. Código: `Groceries`, `ShopTrip`, `ShoppingLoader`, `FoodSpoilage` (Stash, Appliances), `PlayerInteractions.Errands`.
> Dado: bloco `Shopping` e `Spoilage.storage` de `scenarios/catalog/home-life.json`; `pension` e `allHouses` em `careers.json`.

## O que é
Antes ninguém comprava comida em 14 dias (`bought` = 0 nas sementes 275, 11 e 280): a despensa de partida durava semanas.
Agora a partida é de poucos dias (`seedPerMember` 5 fresco + `InitialPantryPerMember` 10) e a casa vive da lista:
a mesma regra para o NPC e para o corpo do jogador (pela ordem).

## Onde a comida fica (dado `Spoilage.storage`)
- Geladeira (`capacity` 30), o congelador dela (10) e o **freezer** (objeto `freezer`, 60, à venda na loja de móveis por 60).
- O que cabe na geladeira é o que a casa come antes de passar; o resto da compra vai ao freezer; o que não cabe fica fora.
- Ao comer, a geladeira e a despensa saem antes; o congelado só quando elas acabam. O lote que já passa de `useFirstAt`
  (0,45 da validade) vai primeiro e inteiro no prato (a carne que vence amanhã vai no almoço de hoje).
- A geladeira e o freezer gastam luz (`meterPerHour` na conta `luz`) e quebram pelas horas ligadas (`Wear.items[].run: on`, #428): parados
  o `repair` do item de `Wear` (horas e custo), pago à loja que vende o objeto. Avisos `wear-broke` e `wear-fixed`.

## A lista e a ida (dado `Shopping.groceries`)
- Dias de comida = o que não estragou (fresco + refeição) ÷ (moradores × `perMemberPerDay` 3).
- **Compra grande**: abaixo de `big.belowDays` (2) ou a cada `big.everyDays` (7) desde a última; leva até `targetDays` (8).
- **Ida rápida**: abaixo de 1 dia, ou o fresco fora do freezer abaixo de `freshBelowDays`; traz só o perecível (2,5 dias).
  Só pelo fresco, espera `minGapDays` (2) desde a volta da última ida (#382, AD-313): quem tem comida em casa come o que tem.
- A lista nunca passa do que cabe frio. Paga da carteira, acima da reserva da casa (com menos de 2 dias, a reserva não segura).
  #362 (AD-299): a reserva é guardada uma vez pela casa: paga o dinheiro da casa acima dela, até a carteira de quem vai (antes cada carteira guardava a conta inteira e o casal ia duas vezes).
  A mesma regra (`HomePlan.AboveReserve`) vale na loja de roupa e nos desejos da casa.
- **Chuva** (`waitRain`, #362): chovendo na porta, a casa com ao menos `aboveDays` (1,5) de comida e `freshAboveDays` (0,25) de
  fresco espera (olha de novo a cada `retryMin`; o tempo é do dia); abaixo disso a comida acabou e vai molhando. A sugestão
  "Ir ao mercado" do jogador diz "chove; a comida dá para esperar", e ele ainda pode ir.
- Sai quem está em casa, acordado, adulto (`minAgeYears`), com o mercado aberto na chegada e sem turno antes da volta
  (+ `slackMin`), sem a refeição pronta para começar; com fome, come antes. Fora do mapa como a ida ao remédio:
  chega pela caminhada, fica `stayMin`, compra no balcão (carteira → caixa, estoque sai), volta e guarda.
- **Entrega** (`delivery`): quem está de cama, ou quis ir e não teve como, com menos de `belowDays` de comida, pede por
  telefone: paga a lista e a taxa (`fee` 8) e a compra chega `hours` (2) depois.

## Lojas, luz e aposentadoria
- **Fornecedor** (`Shopping.supply`): a cada `everyDays`, na `hour`, a loja do tipo recebe o recurso até `keep` e paga
  `unitCost` por unidade do caixa ao tesouro da cidade (a economia de fora; a moeda não some do mundo). Comida (300/2 d),
  remédio (40/3 d), roupa (40/7 d).
- **Torneira** (`Shopping.tap`): a caixa d'água da casa enche da rede até `keepPerMember` por hora.
- Conta de luz para toda casa habitada (`allHouses`), com ou sem emprego. Aposentadoria (`Careers.pension`): 150 a cada
  7 dias do tesouro da cidade para quem tem 65 anos ou mais. A cidade do sandbox começa com o caixa juntado dos impostos
  (`Cities[].Treasury` 600, um mês da aposentadoria; #382, AD-313): a do dia 1 cai inteira.

- A compra de comida pesa no orçamento das metas da casa (#279): a meta pequena (preço até `goals.smallShare` 0,2 da meta
  guardada) não espera a grande; sem isso a estante de 20 esperava a cama de 140 e não vinha (semente 11).

## Para o cliente (contrato, aditivo)
- `CareerView.food.items[].frozen` (unidades no freezer) e `account.{bigRuns, topUps, freezer, broken[], shopperOut}`.
- **Ordem "Sair"** na roda de dentro de casa: `GET /players/{id}/reach` traz `kind: "errands"` (id = a casa) com os verbos
  `market` (rótulo "Ir ao mercado (lista: N)") e `doctor` ("Ir ao Posto de saúde (consulta: 50)").
  `POST /players/{id}/interact {kind: "errands", id, verb: "market", quantity?}`: `quantity` é a lista do jogador
  (sem ela, a da casa). `verb: "doctor"`: a consulta com taxa e atestado. Recusa = 409 com o motivo ("está fechado na
  chegada", "não dá tempo antes do turno", "a consulta custa 50"). Fora de casa o corpo é `CareerWork.IsAway`.
- Avisos (só na casa de quem o jogador conduz): `plan` com `goBig`, `goTopUp`, `stored`, `ordered`, `delivered`, `noBuy`; `pension`.
- AD-290 (aditivo): na oferta, `uses[market].quantity` (a lista da casa) e `resources` (o balcão: estoque e preço); na ficha,
  `career.errand` (`market`/`doctor`/`remedy`/`clothes`, `backMs`, `backText`, `place`), `mates` com quem está numa ida e
  `career.house` (os avisos da casa que caíram para outro morador). Na ida, andar e agir são recusados como no turno.

## No cliente Godot
- Roda de dentro de casa: **Sair ▸** (sempre por último, nunca o E sob os pés) → "Ir ao mercado (lista: N) ▸" ou "Ir ao Posto".
  A lista do jogador: a da casa, a metade, 6/12/24, até o estoque do balcão, com o preço e quanto a carteira paga.
- Recusa do motor em aviso longo: "Não deu para ir ao mercado: o mercado está fechado na chegada."
- Fora do mapa: a figura some; o cartão diz "No mercado · volta às 10:40"; com alguém em casa a câmera passa a ele; sozinho,
  a cena "Marina foi ao mercado — volta às 10:40" com **Pular para a volta**.
- Painel **O**, bloco "Casa e compras": despensa (e quanto no freezer), idas e custo, peça quebrada, quem está no mercado e os
  avisos da casa (compras, entrega, geladeira, aposentadoria, conta de luz). Reposição do mercado é da loja: sem aviso.
- Casa: o freezer de baú (`furniture_models._freezer`); geladeira e freezer apagam (LED e poça) sem luz ou quebrados, e a peça
  quebrada leva a etiqueta laranja do conserto. Testes: `client/godot/tests/test_groceries.gd`.

## Números (14 dias, sementes 275/11/280)
| | idas por casa | comprado (unid.) | jogado fora | intoxicações | fome mínima | água |
|---|---|---|---|---|---|---|
| base (`feat/gameplay-aaa`, despensa 400) | 0 | 0/0/0 | — | — | 14/26/34 | — |
| controle sem `Shopping` (despensa curta) | 0 | 238/233/235 pela banca da vila | 0/0/1 | 0 | 0/0/0 | 0 em 5 casas |
| com compras | 4–6 (≈2/semana) | 298/295/278 (3 moedas) | 0/1/0 | 0/0/0 | 14/26/34 | > 0 |
| sem freezer | 2–5 | 298/297/292 | 4/0/9 | 0/1/0 | 14/26/34 | > 0 |
O mercado vende e recebe do fornecedor (300 → 319–329); a fome mais baixa é igual à da base, sempre com comida em casa.

## Pendências
- #420 (AD-361): a ida só pelo desejo da gestante e o tipo desejado na lista comum: [pregnancy-cravings](pregnancy-cravings.md).
- #505 (AD-365): a cesta pelo gosto de quem mora e, no aperto, pelo preço (a sacola paga a cesta que leva): [food-nutrition](food-nutrition.md).
- Sem dinheiro para a lista: o básico barato, o fiado e o pedido de ajuda (#360) em [money-shortfall](money-shortfall.md).
- O dinheiro até a próxima renda (a comida até lá, a mistura de fresco e básico, a poupança da renda fixa, #350) em [income-budget](income-budget.md).
- A aposentada gasta a sobra nas metas da casa (#279) e termina a quinzena com pouco (14–97): #350.
- A refeição de fora (marmita, restaurante) e a feira de rua não existem; um só mercado por bairro: #349.
