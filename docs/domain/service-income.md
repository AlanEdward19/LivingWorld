# De onde vem o caixa do escritório e da escola (#694, ADR-0090)

O escritório e a escola pagavam salário e não vendiam nada: em cinco anos o caixa dos dois acabava em toda rodada. Agora cada um tem de
onde receber, e quem paga é o tesouro da cidade, que já guardava o que a cidade compra de fora ([outside-trade](outside-trade.md)).
Tudo é dado do período, desligado por padrão e ligado nos quatro mundos de herói. A moeda só muda de mão.

## A venda para fora (`Careers.outsideSales`)
- `{career, markup, fundsShare}`: no fim de cada turno do cargo, o freguês de fora paga ao empregador salário × horas cumpridas × `markup`.
- Uma nota leva no máximo a fração `fundsShare` do que a cidade pode gastar fora (`CareerWork.OutsideFunds`).
- Falta, turno curto e escritório vazio trazem menos ou nada: a nota sai das horas, não do calendário.

## O serviço público (`Careers.publicServices`)
- `{employerType, perPerson, everyDays, firstDay, minAgeYears, maxAgeYears}`: no dia certo, a cidade paga `perPerson` por morador na faixa
  de idade. Dois locais do mesmo tipo dividem as pessoas; sem ninguém na idade, nada é pago.
- A próxima aposentadoria vem antes; com a bolsa curta, a escola recebe o que houver. O que a cidade deve à escola fica fora de `OutsideFunds`.
- `WageTaxRate` (0,3 nos quatro mundos) devolve à cidade parte do salário.

## Quem sai quando o caixa aperta (`Careers.rules.cashReserveDays`)
- Abaixo de metade da reserva da folha sai o último contratado (`CareerJob.HiredMs`), um por vez. A conta antiga usava os turnos feitos:
  no fim do dia de cada um os outros empatavam, ninguém saía e o caixa do mercado ia a zero com quatro empregados.
- O último assalariado sai quando o caixa não paga a semana seguinte dele.
- O posto com encomenda de fora (`workshop.orders`) traz o próprio salário: é contratado com o caixa de duas semanas dele e sai depois dos
  outros.

## Quem come em casa
- **O dinheiro da criança**: quem vai ao mercado sem moeda leva a do filho que ainda não tem idade para ir, só até o valor da lista.
- **O adolescente só** (`Shopping.groceries.aloneMinAgeYears`, 10): na casa sem ninguém de 16 anos, o mais velho faz a compra.
- **O choro atendido**: com só arroz e feijão na despensa, a pequena chorava ao lado dos pais até a fome zerar; agora quem está ali a serve.
- **O casamento** (`Marriage`, o costume do período moderno): o casal precisa de renda, e o emprego de carreira conta como renda. Antes
  adolescentes de 15 a 17 anos casavam e abriam casa sem ninguém com idade para trabalhar.
- Morrer de fome por pobreza continua possível: nada disto cria moeda nem comida.

## Medido
@@MEDIDO@@
