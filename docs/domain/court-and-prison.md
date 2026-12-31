# A corte, a guarda e a prisão (#165)

Continuação de [crime-and-justice.md](crime-and-justice.md). Quem julga é uma pessoa da cidade, com parentes, afetos, mágoas e
medo; a guarda é um ofício pago; a pena é proporcional. Tudo sai do estado e do RNG semeado; a LLM nunca dá veredito. Chave:
`CrimeRules.Court` (`CourtRules`); nulo ou `Enabled: false` = o mundo de antes, com o mesmo hash.

## Quem julga (`CourtSession`)
- Escolha por regra do cenário (`Judge`): o mais respeitado (assembleia; `Honor.RegardOf`), o mais rico (senhor; o herdeiro o
  sucede) ou o mais velho. Vale por toda a vida, salvo má fama, prisão ou mudança. Quem é parte no caso passa a vez ao seguinte;
  se todos são parte, julga a assembleia sem quem a presida.
- Parcialidade (`Partiality` × soma à chance de condenar): parente do acusado −0,35, da vítima +0,35, afeto até −0,15, mágoa até
  +0,25, medo do violento até −0,2.
- **Apelação**: condenado por até uma testemunha, sem flagrante, a cadeia ou mais → metade apela ao seguinte na ordem.
- **Perdão**: só de açoite para cima; a chance sobe com o vínculo de quem julga, a boa fama e o que a família paga (só se
  perdoado). A pena desce: forca vira banimento, o resto vira cadeia. O que se deve à vítima continua devido.

## A pena proporcional
Gravidade = (dano 0–2 + 0,6 × condenações anteriores − 1 se foi fome) × rigor. Rigor = costume da cidade (o precedente, 0,7–1,3)
× temperamento de quem julga × (1 − 0,3 × afeto).

| Gravidade | Pena | O que faz no mundo |
|---|---|---|
| < 0,8 | reposição | devolve o que tirou; por fome, sem multa |
| 0,8–1,6 | trabalho | mais 15 dias de meio salário devidos à cidade |
| 1,6–2,6 | cadeia | 10 a 40 dias; perde o emprego |
| 2,6–3,8 | açoite | perde saúde, nunca abaixo do piso de perigo |
| ≥ 3,8 | banimento | só furto grave de quem já tem 4 condenações |

- Quem não tem moeda deve (`PenalDebt`): paga até um dia de salário por dia do que tem além de cinco dias de reserva; sem emprego,
  trabalha para a cidade, que paga a vítima do caixa. A dívida prescreve em dois anos.
- Furto por fome nunca passa do trabalho, e a cidade compra 14 dias de comida para a casa (até onde o caixa dá). Com cadeia, a
  quebra de safra da semente 8 matava 5 vezes mais crianças: o preso era quem levava comida para casa.
- Homicídio, sequestro e violência sexual mantêm forca e banimento nas frações deles.

### As penas da época (`Court.Penalties`, #1023)
O arquivo do cenário diz quais penas existem (`Exists`), os dias de cadeia por gravidade (`Jail`) e a fração de cada pena nos crimes mais
graves (`Gravest`). Pena que falta vira a mais próxima que a época tem (empate: a mais leve; repor existe sempre); o perdão só alivia, e quem
fugiu e voltou onde não há banimento cumpre cadeia. Sem o bloco, as penas da tabela.

| Época | Penas | Cadeia (dias) | De onde vem |
|---|---|---|---|
| Pré-história | trabalho, açoite, banimento, forca | não há | sanção material, física, expulsão e morte em 131 sociedades [1]; não ter cadeia é escolha de modelo |
| Idade Média | todas | 10 a 40 | as de sempre |
| Moderna | trabalho, cadeia | 500 agressão, 630 a mais grave, 6300 homicídio, 2590 violência sexual, 1150 sequestro | medianas de 2018 (1,4, 17,5 e 7,2 anos; roubo, 3,2, no lugar do sequestro) [2] e média de 21 meses nos crimes contra o patrimônio [3]; 90 dias na faixa leve é escolha de modelo. Ano de 360 dias; os Estados Unidos prendem por mais tempo que muitos países |
| Futurista | trabalho, cadeia | metade da moderna | escolha de modelo |

## Guarda (`CityWatch`)
Moradores adultos contratados pela cidade (1 por 100, um quarto do menor salário), revistos a cada 30 dias; sem caixa, não há guarda.
Cada unidade de densidade tira 20% do sucesso do furto e dissuade; a ronda passa na hora com 15% de chance: vê o autor e aparta a
briga (metade do dano). Com o bloco `Patrol` a ronda [anda no mapa](watch-rounds-and-prison-visits.md), no lugar da chance.

## Prisão, fiança e asilo (`CourtCustody`)
- Denunciado por crime grave ou reincidente: preso se foi pego no ato, pela guarda (60% por densidade) ou pelos vizinhos (30%,
  com duas testemunhas). Quem furtou por fome espera solto.
- O preso come da própria casa; se falta, da casa de um parente; se falta, a cidade compra na banca. Sem ninguém, sai sob palavra. Na carestia ele não entra no rol da cozinha do celeiro (#191); ao banido escondido, alguém da casa leva o prato.
- Quem está preso, em asilo, escondido ou sequestrado não leva frete nem trabalha em obra, rua ou poço (`WorldState.IsHeld`). O portador
  preso antes de pegar a carga perde a encomenda, e outro vai.
- Quem é pego no meio de um turno ou de uma ida (compras, médico, passeio, visita, carro) larga tudo ali (`Seizure`, #1264): o empregador paga
  as horas feitas, a compra já paga vai à despensa e a casa deixa de esperar. Preso, não sai para nenhuma ida, e o dia de trabalho é falta.
- A casa de todo preso: se quem ficou não tem um dia de comida nem salário, a cidade compra 14 dias (até onde o caixa dá). Criança
  sem outro adulto em casa vai para quem a acolha (`OrphanCareSystem`) e volta quando quem cuida dela sai (`CourtLedger.Wards`).
- **Lactente** (`CellNursling`, #1258): vai com a mãe para a cela ou o asilo, mama nela e volta com ela quando é solta, banida ou morre, ou
  quando desmama; se ela passa fome, ele come papa de quem a sustenta. Com `NurslingStaysHome: true` ele fica: outra lactante da casa ou
  papa, e o leite da mãe seca no prazo de sempre (`LapseDays`). Quem é sequestrada vai sozinha. Ninguém amamenta de longe.
  Quem nasce na cadeia fica com a mãe desde o parto. A cela conta como lugar fechado: a noite de geada não alcança o preso sem casa nem o
  filho com ela (`CellNursling.UnderRoof`; o prédio próprio é da #124).
- Fiança: o dobro do que pode vir a dever, paga pela casa ou por parente ao caixa e devolvida no julgamento; 5% fogem e a perdem.
- Asilo: só onde o cenário diz qual local acolhe (`AsylumLocationTypeId`). Aos 40 dias, entrega-se ou jura não voltar.
- **Fora da lei**: o banido com família na cidade pode voltar escondido (15% ao ano, uma vez), vive da comida da casa, pode ser
  reconhecido, e a corte o perdoa ou bane de novo. Também quem fugiu da cela por uma passagem ([timelines-passages.md](timelines-passages.md)).

- **Fuga por poder** (`JailBreak`, #1247): quem tem um poder ativo que atravessa, voa ou salta, e com que pagar o uso, pensa nisso uma vez por dia (o uso cobra o de sempre). Pesam a coragem, a
  pena que falta, quem deixa em casa e o preço no corpo; a guarda pode apanhá-lo (mais 10 dias; antes do julgamento, a corte os soma se condenar). Desmaiado, não tenta. Fugindo, vira fora da lei. Dado: `Court.Breakout`.
- Quem sai do jogo preso acha na volta a mesma cela, o mesmo caso e o mesmo tempo por cumprir. Quem parte para outro mundo sob fiança a perde.
- **Ritual na cela** (`RiteVisits`, #1279): das 7 às 21 h a guarda deixa entrar quem trata um possuído; o preso não sai.

## O jogador diante da corte (`PlayerCustody`)
Preso, a ordem que o tiraria dali é recusada com o motivo e o prazo, sem mudar o mundo; ele anda pela cela (3 × 3 células; no asilo e no
esconderijo, pelo prédio). A pose e a ficha levam `custody` (texto, quanto falta, quanto já cumpriu). Pela roda do E ele paga a fiança
(a própria moeda, ou a família, que responde uma vez por dia), avisa que vai apelar, pede perdão se é banido escondido (uma resposta
por corte) ou se entrega. O perdão de açoite para cima corre sozinho no julgamento, como para todos. Banido, perde o corpo e escolhe outro.

## Denúncia tardia
A vítima de crime contra a pessoa que calou volta a pensar uma vez por mês, por três anos: 0,4% por vez, mais se o medo caiu,
6× se apareceu outra testemunha ou outro caso do mesmo acusado; o medo que resta corta.

## Má fama (`Fame`)
O patrão recusa (até 80% por tentativa), a família do outro desfaz o noivado (até 70%) e a vizinhança ajuda menos (até −60%; com
criança na casa, metade do peso). A fama violenta pesa 1,3×.

## Eventos, dados e custo
`OfficeTaken`, `Arrested`, `Released`, `Pardoned`, `OutlawReturned`, `AsylumTaken`; `Verdict` ganha quem julgou, a apelação e a comida
de socorro; `CrimeReported` ganha `tardia`. O cenário muda cada campo de crime em `{"Crime": {"Court": {...}, "Justice": {"BanishBundleCoin": 5}}}`; campo errado falha pelo nome.
Custo: por caso, por preso e por revista mensal; sem preso, a decisão faz uma checagem nula.

## Fontes
[1] [Norm violations and punishments across human societies](https://www.cambridge.org/core/journals/evolutionary-human-sciences/article/norm-violations-and-punishments-across-human-societies/F5B13F32B188E8A874A333A19E532615).
[2] [BJS, Time Served in State Prison, 2018](https://bjs.ojp.gov/document/tssp18st.pdf). [3] [BJS, 2016](https://bjs.ojp.gov/document/tssp16.pdf).

De memória, a conferir: asilo de 40 dias e abjuração do reino, fiança por fiadores, clamor público e cadeia curta à espera da corte: costume inglês dos
séculos XIII–XIV. As taxas e chances são calibração, não medida histórica.

Lida: crianças pequenas iam para a prisão com a mãe, nunca com o pai, sobretudo sem outro lugar para ficar, na Irlanda do século XIX
([Farrell, Social History Blog](https://socialhistoryblog.com/?p=404)). Usar o mesmo costume na Idade Média é extrapolação.
