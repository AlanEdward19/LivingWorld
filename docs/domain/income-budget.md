# O orçamento até a próxima renda (#350, AD-309)

> Para humanos. Código: `IncomeBudget` (SpendingReserve, FoodUntil, BillsBefore, FixedIncome), `Shortfall.AtCounter`,
> `Groceries` (Counter, Shop), `HomePlan.Goals`, `Wardrobe.Shop`. Dado: `DayPlan.goals.income` e `Shopping.shortfall.untilIncome`
> em `scenarios/catalog/home-life.json`. Encaixa no aperto da #360 ([money-shortfall](money-shortfall.md)).

## O que é
A Dona Lúcia (aposentada, mora só, 150 a cada 7 dias) guardava para os desejos e para a roupa nova só as contas da
semana e a folga do dado; comprava duas peças de roupa na semana da aposentadoria e, dias depois, sem dinheiro para a
lista do fresco, o balcão trazia só arroz e feijão (19 de básico e nada fresco, em toda semente). Uma pessoa real que vive
de renda fixa conta o dinheiro até o próximo pagamento: a comida e a luz primeiro, o desejo com o que sobra.

## (1) A reserva dos desejos e da roupa (`goals.income`)
- A reserva da casa (`HomePlan.ReserveOf`: as contas e a folga `reserve`) mais a comida que a casa ainda compra até a
  próxima renda (`Shortfall.IncomeInDays`): o que come até lá mais a linha da compra grande, menos o que tem em casa,
  ao preço do fresco do mercado, vezes `foodShare` (1).
- Quem vive de renda fixa (`IncomeBudget.FixedIncome`: ninguém da casa trabalha e alguém recebe a aposentadoria) guarda
  as contas até o próximo pagamento (se vem depois de `billsAheadDays`) e a poupança `fixedKeep` (0,2) da renda de cada
  pagamento, pesada pelos traços (`fixedTraits`: cuidado +0,5, aversão ao risco +0,3, impulso −0,3; peso·(traço−50)/50)
  e pela idade (`fixedPerYear` 0,02 por ano acima da idade da aposentadoria).
- Vale para as metas da casa (`HomePlan.Goals`) e para a roupa que gastou (`Wardrobe.Shop`): a peça nova espera o dinheiro.
- O casal que trabalha recebe a cada turno: a comida até o próximo turno quase nunca pesa, e a poupança é só da renda fixa.

## (2) O balcão no aperto (`shortfall.untilIncome`)
- A casa paga a lista em fresco, a comida que ainda compra antes da renda (além da lista) e, com a comida abaixo da linha
  da compra grande, as contas que vencem antes da renda (`BillsBefore`)? Então não é aperto: compra como sempre.
- Senão, pela lista da casa leva só a comida até a renda (mais a linha e `extraDays` 0,5); o resto da lista espera a renda.
  Em fresco se o dinheiro paga; senão o fresco até onde ele dá e o resto no básico (a mistura); sem pagar nem o básico até
  a renda, o dinheiro todo vai no básico e o fiado completa (comer vem antes das contas).
- `lean` (#297, AD-327): o dinheiro (menos as contas antes da renda) não paga em fresco a comida até a renda com a linha, mas
  paga a comida até a renda e a ida depois dela (`extraDays`, sem a linha)? Leva essa em fresco e guarda o troco; a mistura e o
  fiado ficam para quando nem isso dá. Semente 5 (cidade sem caixa): 15 moedas, a aposentadoria em 1,8 dia; levava 5 de básico e
  4 no fiado, agora 3 de fresco por 9 (carteira mínima 6; fome mínima 46,5).
- A lista que o jogador pediu vale como ele pediu (a mistura, sem cortar a lista). A casa que já tem a comida até a renda e
  não paga a lista não sai (a sacola sairia vazia).
- Sem o bloco: o aperto da #360 (o básico inteiro no lugar do fresco).

## Números (30 dias, sandbox, sementes 275/11/280/5/99/123; antes = sem os dois blocos)
| | antes | depois |
|---|---|---|
| idas ao mercado no aperto (o básico, o fiado) | 1 em cada semente | 0 |
| carteira mínima da Dona Lúcia | 11/3/10/15/12/3 | 25/26/15/35/23/19 |
| carteira no dia 14 | 79/3/82/84/87/83 | 69/64/72/80/68/76 |
| carteira no dia 30 | 102/141/132/105/194/118 | 191/176/208/187/175/167 |
| peças de roupa compradas | 5/4/4/5/3/5 | 3/3/2/3/3/3 |
| fiado, empréstimo, luz atrasada | 0 | 0 |
- As metas das outras casas em 30 dias: as mesmas em toda semente (275: 7/4/3/4 dias de compra).
- Com 300 a mais na carteira ela ainda compra metas (275/11/280: 2/2/2 → 2/2/1) e nunca fica no aperto.
- Despensa curta (5, o mundo da #360), sementes 275/11/280: fiado 34/34/34 → 14/20/20 moedas. O que resta vem da
  aposentadoria do dia 1, que não cai: o caixa da cidade do sandbox começa vazio (ela contava com ela e comprou a semana
  inteira em fresco no dia 0). Resolvido na #382 (AD-313): a cidade começa com caixa, a do dia 1 cai e o fiado vai a 0.
