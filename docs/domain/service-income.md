# De onde vem o caixa do escritório e da escola (#694, ADR-0090)

O escritório e a escola pagavam salário e não vendiam nada: em cinco anos o caixa dos dois acabava em toda rodada. Agora cada um tem de
onde receber, e quem paga é o tesouro da cidade, que já guardava o que a cidade compra de fora ([outside-trade](outside-trade.md)).
Os blocos abaixo são dado do período, desligados por padrão e ligados nos quatro mundos de herói. Os consertos de "Vale em qualquer mundo"
não têm chave. A moeda só muda de mão.

## A venda para fora (`Careers.outsideSales`)
- `{career, markup, fundsShare}`: no fim de cada turno do cargo, o freguês de fora paga ao empregador salário × horas cumpridas × `markup`.
- Uma nota leva no máximo a fração `fundsShare` do que a cidade pode gastar fora (`CareerWork.OutsideFunds`).
- Falta, turno curto e escritório vazio trazem menos ou nada: a nota sai das horas, não do calendário.

## O serviço público (`Careers.publicServices`)
- `{employerType, perPerson, everyDays, firstDay, minAgeYears, maxAgeYears}`: no dia certo, a cidade paga `perPerson` por morador na faixa
  de idade. Dois locais do mesmo tipo dividem as pessoas; sem ninguém na idade, nada é pago.
- A próxima aposentadoria vem antes; com a bolsa curta, a escola recebe o que houver. O que a cidade deve à escola fica fora de `OutsideFunds`.
- `WageTaxRate` (0,09 nos quatro mundos) devolve à cidade parte do salário. É o desconto do Brasil sobre salário baixo e médio: a tabela
  progressiva do INSS de 2026 dá de 7,5% (um salário mínimo) a 9,9% (três, o maior salário destes mundos) e o imposto de renda é zero até
  R$ 5 mil (Lei 15.270/2025). Com 30%, 16 de 28 rodadas tinham mais de 1 casa pobre em 4 no 3º mês; com 9%, nenhuma.

## Quem sai quando o caixa aperta (`Careers.rules.cashReserveDays`)
- Abaixo de metade da reserva da folha, no fim de um turno sai o último contratado (`CareerJob.HiredMs`), um por vez, mesmo de folga ou
  doente, nunca no meio do turno dele. A conta antiga usava os turnos feitos:
  no fim do dia de cada um os outros empatavam, ninguém saía e o caixa do mercado ia a zero com quatro empregados.
- O último assalariado sai quando o caixa não paga a semana seguinte dele.
- O posto com encomenda de fora (`workshop.orders`) traz o próprio salário: é contratado com o caixa de duas semanas dele e sai depois dos
  outros. A loja não gasta essas duas semanas com o fornecedor: sem isso punha a última moeda em estoque e não saía do zero.

## Quem come em casa
- **O adolescente só** (`Shopping.groceries.aloneMinAgeYears`, 10; sem o dado, ninguém vai): na casa sem ninguém de 16 anos, o mais velho faz
  a compra. Quem está preso não conta; com a despensa vazia, quem está no turno também não, e o filho leva o dinheiro que o pai deixou.
- **O casamento** (`Marriage`, o costume do período moderno): o casal precisa de renda.

## Vale em qualquer mundo
- **O dinheiro do filho**: quem vai ao mercado sem moeda leva a do filho sem idade para ir, só até o valor da lista e só quando a ida ou a
  entrega começa. O menor ausente não paga; o acolhido sem pai nem mãe na casa paga só a parte dele da lista, e ao menos uma unidade. A
  reserva da casa continua valendo.
- **O dinheiro do casal** (mundos de hora em hora): o casal paga a comida com o dinheiro comum. Com a despensa vazia, quem está em casa sem
  moeda usa a carteira do cônjuge, menos a de quem um jogador conduz. No tempo real não vale de propósito: a regra da despensa vazia (#1147),
  de que esta é parte, também não vale lá, e o defeito só foi medido de hora em hora. O cônjuge que nega o dinheiro é a #1319.
- **O choro atendido**: a pequena com fome é servida do arroz e feijão da casa, e a que chora no próprio quintal volta para dentro, se há em
  casa alguém com idade para cuidar.
- **A casa de dois andares**: a térrea mobiliada pelo cenário, encolhida no lote estreito, ganha um andar em vez de perder o fogão e a mesa.
- **O cargo de carreira é trabalho** (`WorldState.HasWork`): vale para a vontade de casar, o primeiro filho, a violência em casa, a separação,
  a emigração e os relatórios. Antes quem tinha cargo era lido como desempregado. A pena de prisão tira o cargo no dia.
- **A ida perdida** (`DropLostTrips`): quem morre ou se muda no caminho não deixa a casa sem poder comprar.
- **A folga da peça**: a ida em busca da peça do conserto só é dada por perdida uma hora depois da volta marcada.
- **O banho não custa a última compra** (mundos de hora em hora): quem entra no turno e volta com o mercado fechado compra antes do banho.
- Morrer de fome por pobreza continua possível: nada disto cria moeda nem comida.

## Medido
Quatro mundos, 60 meses, sementes 694, 301 a 304, 401, 402 e, declaradas antes, 501 e 502, com e sem o pacote de herói (72 rodadas de cada
lado). Antes = `main` 7d1a3c932f.

| Mundo | Pacote | Rodadas com caixa vazio | Casas 2 meses sem renda (soma) | Fome a zero (amostras) | Vivos (média) | Empregados, ano 5 |
|---|---|---|---|---|---|---|
| Altos do Varal | sem | 9 → 0 | 171 → 7 | 715 → 115 | 73,3 → 69,3 | 6,7 → 31,3 |
| Altos do Varal | com | 9 → 0 | 165 → 8 | 909 → 159 | 72,3 → 69,1 | 6,3 → 31,2 |
| Bairro das Horas | sem | 9 → 0 | 144 → 1 | 777 → 110 | 76,1 → 71,0 | 10,6 → 35,0 |
| Bairro das Horas | com | 9 → 0 | 144 → 3 | 774 → 112 | 75,6 → 72,2 | 10,4 → 34,7 |
| Campina do Poente | sem | 9 → 0 | 166 → 9 | 1002 → 246 | 74,2 → 67,9 | 6,7 → 29,6 |
| Campina do Poente | com | 9 → 1 | 165 → 10 | 1004 → 286 | 74,0 → 67,9 | 7,1 → 29,3 |
| Vale da Brasa | sem | 9 → 0 | 157 → 6 | 301 → 83 | 74,9 → 69,8 | 8,1 → 33,6 |
| Vale da Brasa | com | 9 → 0 | 157 → 4 | 442 → 88 | 73,2 → 68,0 | 8,0 → 33,1 |

Mortes por fome: 2 → 0. Fome a zero em duas amostras seguidas: 2095 → 178.

A tabela é de antes de o cargo contar como trabalho. Com ele, medido só com o pacote (36 rodadas), `main` → aqui: vivos 73,8 → 73,5,
casamentos 271 → 194, nascimentos 633 → 536, fome em duas amostras 1237 → 95. Casa-se menos porque o costume destes mundos agora é o de hoje
(28 e 30 anos, com renda): na `main` valia o medieval, e depois da primeira leva as moças casavam aos 18 (mediana, 5 rodadas). Aqui é aos 27.

## O que ainda reprova e o limite conhecido
- O aceite de cinco anos (`HeroPackWorldsTests`) passa em 12 das 36 rodadas com pacote (na `main`, em nenhuma). A fome reprova 23 e a pobreza 2.
- Dos 178 casos de fome da tabela, 158 são casas quebradas que esperavam a renda da semana ou a loja abrir (quase todos aposentados, avós com um neto e o
  caixa que cria o filho só), 16 são de quem está enjoado abaixo do limite da folga e 4 são de casas com dinheiro e a despensa vazia de noite.
- A aposentadoria (150 por semana) é cerca de metade do menor salário de semana cheia; no Brasil o piso é um salário mínimo (ADR-0090).
- **O caixa do escritório acaba no sexto ano**: em oito rodadas de dez anos os empregados caem de 36 para 20 no ano 6 e 17 no ano 10.
- Em duas rodadas do Bairro das Horas a pobreza fica em 27% das casas no 3º e no 4º mês, enquanto a casa forma poupança; depois cai.
- Custo contra a `main`: 1,02 em tempo e 1,00 em alocação no mundo padrão; nos quatro mundos, de 0,99 a 1,01 em tempo.
