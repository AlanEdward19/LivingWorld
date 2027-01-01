# De onde vem o caixa do escritório e da escola (#694, ADR-0090)

O escritório e a escola pagavam salário e não vendiam nada: em cinco anos o caixa dos dois acabava em toda rodada. Agora cada um tem de
onde receber, e quem paga é o tesouro da cidade, que já guardava o que a cidade compra de fora ([outside-trade](outside-trade.md)).
Os blocos abaixo são dado do período, desligados por padrão e ligados nos quatro mundos de herói. Os consertos de "Vale em qualquer mundo"
não têm chave. A moeda só muda de mão.

## A venda para fora (`Careers.outsideSales`)
- `{career, markup, fundsShare}`: no fim de cada turno do cargo, o freguês de fora paga ao empregador salário × horas cumpridas × `markup`.
- Uma nota leva no máximo a fração `fundsShare` do que a cidade pode gastar fora (`CareerWork.OutsideFunds`).
- Um catálogo que só completa (`"fragment": true`) acrescenta a venda dos ofícios dele: a do bar vem de `nightlife.json` (#1281).
- Falta, turno curto e escritório vazio trazem menos ou nada: a nota sai das horas, não do calendário.

## O serviço público (`Careers.publicServices`)
- `{employerType, perPerson, everyDays, firstDay, minAgeYears, maxAgeYears}`: no dia certo, a cidade paga `perPerson` por morador na faixa
  de idade. Dois locais do mesmo tipo dividem as pessoas; sem ninguém na idade, nada é pago.
- `consults: true` (#1426): a consulta do médico entra no caixa deste lugar quando alguém dele, que não o próprio paciente, está no turno.
  Sem ninguém no posto, vai para a bolsa da cidade, como sempre foi.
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
Quatro mundos com o pacote de herói, 60 meses, nove sementes (694, 301 a 304, 401, 402 e, declaradas antes, 501 e 502): 36 rodadas de cada
lado, `main` 7d1a3c932f → aqui.

| Mundo | Rodadas com caixa vazio | Fome a zero, 2 amostras seguidas | Fome a zero, 1 amostra | Vivos (média) | Casamentos | Nascimentos |
|---|---|---|---|---|---|---|
| Altos do Varal | 9 → 0 | 554 → 46 | 822 → 279 | 72,3 → 72,4 | 62 → 50 | 151 → 127 |
| Bairro das Horas | 9 → 0 | 223 → 6 | 709 → 61 | 75,6 → 75,6 | 70 → 41 | 173 → 147 |
| Miudópolis | 9 → 0 | 345 → 24 | 872 → 179 | 74,0 → 70,8 | 69 → 46 | 149 → 114 |
| Vale da Brasa | 9 → 0 | 115 → 19 | 400 → 105 | 73,2 → 75,2 | 70 → 57 | 160 → 148 |

- Sem o pacote (12 rodadas: 694, 303 e 402): caixa vazio 12 → 1, fome em duas amostras 435 → 29, empregados no ano 5 de 8 → 30,
  casamentos 90 → 69, nascimentos 217 → 192.
- **Casa-se e nasce menos**: o costume destes mundos agora é o de hoje (28 e 30 anos, com renda). Na `main` valia o medieval, e depois da
  primeira leva as moças casavam aos 18 (mediana, 5 rodadas); aqui, aos 27. Os casais do começo têm os mesmos filhos nos dois lados.
- **Homicídios: 1 → 6** em 12.730 pessoas-ano (uns 47 por 100 mil, acima do Brasil).

## O que ainda reprova e o limite conhecido
- O aceite de cinco anos (`HeroPackWorldsTests`) passa em 12 das 36 rodadas (na `main`, em nenhuma). A fome reprova 23 e a pobreza 2.
- A fome que dura fica com quem não tem emprego nem reserva: nas 12 rodadas sem pacote, 27 dos 29 casos são de moços de 15 a 22 anos ou
  velhos de 68 a 76, com no máximo 77 moedas em casa (17 moram sós, 10 são um avô com um neto). Os outros 2 são de casas com dinheiro.
- A aposentadoria (150 por semana) é cerca de metade do menor salário de semana cheia; no Brasil o piso é um salário mínimo (ADR-0090).
- **O caixa do escritório acaba no sexto ano**: em oito rodadas de dez anos (antes de o cargo contar como trabalho) os empregados caem de
  36 para 20 no ano 6 e 17 no ano 10.
- Em duas rodadas do Bairro das Horas (402 e 502) a pobreza fica em 27% das casas no 3º mês, enquanto a casa forma poupança; depois cai.
- Custo contra a `main`: 1,00 em tempo e em alocação no mundo padrão; nos quatro mundos, de 0,99 a 1,01 em tempo e de 1,00 a 1,01 em alocação.
- Em 2.160 horas, quatro mundos sem carreiras (medieval, Vale da Serra, moderno e o padrão) têm o mesmo hash da `main`. O `sandbox-casal`, que usa o
  catálogo de carreiras, muda: os consertos sem chave o alcançam.
