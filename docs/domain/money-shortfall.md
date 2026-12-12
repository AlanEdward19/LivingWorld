# O aperto de dinheiro: o básico barato, o fiado e o pedido de ajuda (#360, AD-306)

> Para humanos. Código: `Shortfall`, `Groceries` (Shop, Counter, TripEvent), `CareerWork` (Pay, PayPensions), `FoodSpoilage`
> (ServedAs, EatsAnyway), `MutualAidSystem`, `PlayerInteractions.Errands`. Dado: `Shopping.shortfall`, o item `basic` em `Objects`
> e em `Spoilage.items` de `scenarios/catalog/home-life.json`; estoque e preço do recurso 4 no mercado do sandbox.

## O que é
Antes, com a despensa curta (5 por pessoa), a aposentada que mora só (Dona Lúcia) ficava com 2 moedas do dia 4 ao 7 e
passava fome até a aposentadoria do dia 8. Uma pessoa real come o mais barato, leva fiado na venda do bairro e liga para
a família ou para um vizinho com quem tem laço. As três respostas são dado e valem igual para o NPC e para o jogador.

## (1) O básico barato (`basic`)
- Arroz e feijão (recurso 4): mantimento seco (`share` 0 no `Spoilage`: não estraga em 180 dias, não ocupa a geladeira),
  que `serves` a comida da lista (vai no prato no lugar dela). O mercado vende a 2 (o fresco custa 5); o fornecedor repõe.
- No balcão, quando o dinheiro da casa não paga a lista do fresco, a sacola leva o básico que a moeda paga.
- No prato, o básico só sai quando a comida da lista (o que a pessoa aceita comer) não dá a porção: o fresco vai antes de passar.
- Conta como comida: nos dias de comida da lista, na ajuda da vila (`MutualAidSystem` não socorre a casa com arroz) e como
  "outra comida" para quem está com fome e sem dinheiro (não come mais o estragado tendo arroz em casa).

## (2) O fiado (`tab`)
- Com a comida abaixo da linha da compra grande e a moeda sem pagar a lista, o que falta do básico vai na caderneta da venda,
  até `limit` (40 moedas) por freguês. Só é freguês quem já comprou comida (a conta da casa tem compra).
- Passada `graceDays` (10) com a conta aberta, a venda não fia mais. A entrega por telefone não leva fiado.

## (3) O pedido de ajuda (`ask`)
- Antes de sair, a casa sem moeda para uma unidade, com a comida acabando e sem um dia de comida coberto (moeda + fiado),
  liga pedindo o básico até a renda chegar (no máximo `days`, 7): parentes primeiro, depois quem tem afeto por ela de ao
  menos `minAffection` (15), do maior. Não liga de novo antes de `everyHours` (12), nem a quem ainda deve, nem a quem dorme.
- O corpo de um jogador entra na mesma lista, na mesma ordem, se `answerHours` (3) está no dado: quem decide é o jogador
  (ver "O jogador"). Sem o campo, o corpo do jogador não é pedido.
- Quem é pedido empresta até `share` (metade) do que a casa dele tem acima da reserva, com a chance (`accept`):
  `base` + `altruism`·(traço−50)/50 + `affection`·afeto/100 + `trust`·confiança/100 + `favor`·favor devido a ela/100 + `kin`.
  O sorteio é do RNG semeado (`shortfall-ask-{quem}-{a quem}-{ms}`).
- Emprestou: ela ganha `gratitude` de afeto por ele e fica devendo o favor (`debt` no eixo Debt): quando ele precisar, ela
  tende a emprestar (a reciprocidade, pelo peso `favor`).

## A dívida e a renda
- `FoodLedger.Debts`: quem deve, a venda ou quem emprestou, o que falta, o total e desde quando. Nulo sem dívida (fora do hash).
- Quando a renda chega (`CareerWork.Pay`, o salário; `PayPensions`, a aposentadoria) paga da conta mais antiga, guardando a
  reserva da casa e `keepDays` (2) de básico; o resto espera a próxima renda. O fiado vai ao caixa da venda; o empréstimo
  volta à carteira de quem emprestou, que ganha `repaidTrust` de confiança, e o favor devido some.
- Empréstimo que passa de `graceDays` (14) tira `lateTrust` (−10) da confiança de quem emprestou, uma vez. Quem morre leva a dívida.
- Avisos (`basic`, `tab`, `tabPaid`, `lent`, `refused`, `repaid`, `asked`, `noAnswer` em `Shopping.texts`) na casa de quem o jogador conduz.

## O jogador
- No balcão vale a mesma regra (a carteira dele): sem moeda para a lista, traz o básico e o fiado.
- Em casa, no aperto, a ordem "Pedir ajuda (ligar para a família ou um vizinho)" (verbo `help` de `errands`) chama
  `Shortfall.PlayerAsk`: a mesma lista de quem ligar, a mesma chance.
- Como credor: quando chega a vez do corpo dele na ligação (e ele tem sobra), o pedido fica em `FoodLedger.Requests` e a
  roda mostra a oferta `loan` (`lend`/`refuse`, frases `lendUse`/`refuseUse`), em qualquer lugar. Emprestar (`Shortfall.Answer`)
  passa o que ela pediu (até a carteira) com a mesma dívida, gratidão, favor e confiança na volta. Recusar, ou não responder
  em `answerHours` (`Shortfall.Hourly`), conta como recusa: a ligação segue para os seguintes da lista. A renda que chega
  antes da resposta cancela o pedido.

## Números (14 dias, despensa 5, sementes 11/123/275/277/280/31/5/99)
| | dias com fome sem dinheiro | dias sem comida e sem moeda | fome mínima da Dona Lúcia |
|---|---|---|---|
| antes (sem `shortfall`) | 1/0/0/0/1/0/1/1 = 4 | 7 | 0/46/47/33/24/51/24/24 |
| com o aperto | 0 | 0 | 48/46/47/46/52/51/49/48 |
Em toda semente ela leva o fiado (≈ 34 moedas de arroz e feijão) e a aposentadoria do dia 8 o paga (o mundo da cidade sem caixa;
com o caixa da #382 a do dia 1 cai e ela não fia, e a medida corre com `WithoutCityTreasury`). Quem tem dinheiro
(Dona Lúcia com +500) não leva o básico, não fia e não pede. Com a despensa 10 a fome sem dinheiro já não acontecia; a
Dona Lúcia ainda pode chegar ao aperto e então leva o básico em vez de poucas unidades do fresco.

## O orçamento de renda fixa (#350)
O aperto é o último recurso; planejar o gasto até a próxima renda para não chegar a ele é a #350
([income-budget](income-budget.md)): a reserva dos desejos e da roupa conta a comida até a renda e, no balcão
(`shortfall.untilIncome`), a sacola leva a comida até a renda, o fresco até onde o dinheiro dá e o resto no básico.

## O agasalho no aperto (#361)
Com o aperto, a Dona Lúcia passou a sair mais cedo de casa e o frio sem agasalho subiu (semente 11: 23 → 25%). A causa,
corrigida em `Visits.Depart`: quem saía para a visita já estava na soleira quando a porta decidia o agasalho (fora de casa, a
porta não o punha). Frio fora de casa sem agasalho, sementes 11/123/275/280/5/99: 25,4/8,3/6,5/5,3/6,4/6,7% →
20,3/5,7/4,1/3,4/3,6/5,1%. `Layers361` corre com o bloco; `FoodSpoilage322` mede a geladeira e corre sem ele.

## Pendências
- Quem sai da cama direto para a rua (o passeio das 6h30) ainda sai de pijama, sem o agasalho: proposta de issue no relatório.
