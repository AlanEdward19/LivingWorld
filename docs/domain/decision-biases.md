# Vieses de decisão (#163)

Ninguém no mundo escolhe como uma calculadora: a pessoa desconta o futuro, teme perder mais do que gosta de ganhar, repete o
que sempre faz, imita os seus e decide pelo que acredita, não pelo que é. São cinco vieses, todos dado do cenário
(`PsycheRules.Biases`, `BiasRules`). Na pessoa mediana cada fator vale 1: o viés **espalha** as pessoas em volta do comportamento
de antes, não desloca todo mundo. `BiasRules.Disabled` devolve o mundo de antes, byte a byte.
O mundo novo nasce com eles; o arquivo salvo antes deles não tem o bloco e abre com eles desligados (o mesmo vale para o luto por afeto e a
[personalidade](personality.md)). O bloco gravado traz só o que difere do padrão.

## Os cinco
| Viés | De onde vem | O que muda |
|---|---|---|
| Desconto do futuro | impulsividade menos disciplina, menos de 21 anos, carteira quase vazia | meta da despensa, treino pago, capital posto em negócio, empréstimo dado, farra no dia do pagamento: parte do salário e até 3% ao mês do que passa de três salários guardados |
| Aversão à perda | aversão ao risco em volta da mediana 2,25 | abrir negócio, emprestar, partir da cidade, furtar (a pena pesa mais), a dor de pagar na compra |
| Hábito | a ação que a pessoa mais repete em cada parte do dia (`Npc.Habits`) | soma até 8 pontos à ação de sempre |
| Imitação | quem é próximo (afeto ≥ 40, até 8) e quem da casa está ali | comprar a peça nova, usar contraceptivo, partir, trocar de ofício, a ação da hora |
| Decisão pela crença | preços que viu ou ouviu (`PsycheState.Prices`), perigo lembrado, vagas de que sabe | a que banca ir, se vai, a que emprego se candidata |

No rastro aparecem como `FutureDiscount`, `LossAversion`, `Habit`, `PeerImitation` e `Belief`
([cognition.md](cognition.md)); tirar o termo muda a nota da ação (`BiasTests`).

## A crença sobre o preço
- A pessoa guarda até 4 preços de comida por 60 dias: os que viu na banca e os que lhe contaram na conversa, estes com erro de
  até 10% e com quem contou. Só outra ida ou outra conversa corrige; a verdade do mercado nunca entra sozinha.
- Escolhe a banca que **acredita** render mais, contada a viagem. Quem não sabe da banca mais barata compra na cara.
- A vaga de emprego também: sabe das perto de casa (24 células), das de onde trabalha alguém que conhece e, com 15% de chance
  por dia, de uma que achou perguntando. Entre essas procura a que contrata: a vaga de que não soube não esconde a outra. Na vila padrão isso não pesa: toda oficina fica a 3 a 6 células de casa e quase todos conhecem
  alguém em cada uma. Pesa para o recém-chegado e na cidade grande.
- `PriceSource.Truth` (a melhor banca de verdade) existe só para o braço de controle dos testes.

## O que não muda
- Casar já lia a esperança de meios e a prudência ([household-provisioning.md](household-provisioning.md)); não ganhou um segundo desconto.
- A cidade distante continua escolhida pelo que se ouviu dela; o viés só entra na vontade de partir.

## Fontes
A conferir na consulta de cada número: Steinberg et al. 2009 (idade), Haushofer e Fehr 2014 (pobreza), Daly et al. 2009 (temperamento),
Tversky e Kahneman 1992 (perda), Lally et al. 2010 (hábito, 66 dias), Stephens 2003 (dia do pagamento),
Fagereng et al. 2021 (gasto do dinheiro guardado). Peso sem número publicado é
escolha do modelo e está marcado no código.

## Ver também
[memory.md](memory.md) · [inner-life.md](inner-life.md) · [behavior.md](behavior.md) · [economy.md](economy.md)
