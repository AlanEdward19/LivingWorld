# Quem decide pela pessoa do jogador (#1187, #955, #1065, #1088)

O personagem próprio nunca decide sozinho. O corpo possuído é de outra pessoa, que continua a ser ela.

| | Personagem próprio | Vida possuída |
|---|---|---|
| Como se sabe | `PlayerCharacterOf` = quem conduz (`BodyCare.IsOwn`) | `ControllerId` sem isso |
| Sem ordem | espera; não bebe, não come, não dorme, não anda | se cuida (`player-life.md`, #908) |
| Livre-arbítrio do catálogo | desligado até o jogador ligar | o do cenário, com o liga e desliga de sempre |
| Vontade contra a ordem | não há: é ele mesmo | recusa e objeção (`PlayerOrders`) |
| Carteira | só por ordem | só por ordem (compra, empréstimo, ajuda) |
| Vida (casar, mudar, emprego) | proposta | proposta; sem emprego, segue a procurar como antes |

## Cuidado automático (personagem próprio)
Desligado de início (`Players.OwnCharacterCare` muda isso no cenário). O alto da janela da pessoa (**Tab**) liga e
desliga; a escolha fica na pessoa (`Npc.CareChoice`, nulo enquanto ninguém escolheu). Ligado, vale o cuidado de
qualquer corpo conduzido. Uma ordem dada segue até o fim, e o caminho dela não é uma decisão.

## Aviso antes do perigo
`CareWatch` lê sede, fome, sono e as necessidades do catálogo em dois degraus: **cedo** (`Players.Time.EarlyNeedDeficit`)
e **perigo**. O aviso cedo vem em `danger` (com `early`) no `GET /players/{id}/time`. Com um jogador só no mundo
(`Players.Time.HoldOnDanger`):
- no aviso cedo, o tempo volta a 1× (quem dorme segue dormindo);
- no perigo, o pulo e o sono acabam e o tempo para (`heldForCare`); uma ordem, ou mexer no tempo, o solta.

O frio avisa cedo quando a noite ao relento cai abaixo de `Players.Time.EarlyColdNightC` (8 °C). A geada é sorteada e
age na mesma hora: a primeira sem aviso na véspera só enfraquece o personagem próprio; a seguinte já pode matar.

Cada degrau age uma vez; depois de melhorar, volta a contar. Com mais de um jogador o tempo é de todos: só avisa.

## Propostas da vida
Onde o motor decidiria pelo morador, ele pergunta (`LifeOffers`, `LifeOfferActs`; livro em `WorldState.LifeOffers`,
nulo sem jogador). Cada proposta aparece uma vez, com quem propõe, o que muda e o prazo. Aceitar, recusar ou ver
depois; **sem resposta no prazo, vale a recusa**. O sim passa pela mesma função do morador, que ainda pode recusar.
Prazos e intervalos: `Players.Offers` (`AnswerDays`, `UrgentDays`, `QuietDays`, `ChildMonths`, `PledgeDays`, `HostMonths`).

| Tipo | De onde vem |
|---|---|
| namoro, casamento, casamento pela gravidez, filho | `CourtshipSystem`, `NatalitySystem` |
| servir em outra casa; receber criado na casa que ele chefia (#192) | `ServiceSystem`, na feira de contratar |
| mudar a família, partir só, acolher órfão | `MigrationSystem`, `EmigrationSystem`, `OrphanCareSystem` |
| sócio, empréstimo, oficina em garantia | `VentureCapital`, `Lending`, `WorkingCapitalSystem` |
| o ofício que nasceu do que ele já faz (#96) | `TradeEmergenceSystem` |
| emprego, obra por dia, ceifa | `BehaviorDecisionSystem`, `SiteWork`, `DayLabourSystem` |
| casa vazia, pensão (só o personagem próprio), conserto | `BuildWorks`, `LodgingSystem`, `RepairWorks` |
| cama de aluguel, refeição, comida para levar, noite; a própria casa aberta a gente de fora (#186) | `OpenHouseSystem`, `OpenHouses` |
| cobrar ou perdoar quem deve ao jogador | `Debts`, `Pledges` |
| peixe do vizinho, peça do mercado, material | `FishingOuting`, `InventionMarket`, `DesignWorkshop` |
| ir ao casamento, ao velório ou ao batizado de gente dele (#149) | `Customs` |
| uma ideia de invenção (só o personagem próprio) | `InventionSystem`, `CarryInvention` |

- O pedido de casamento vale enquanto dura a [paciência do noivo](engagement.md), e o prazo na tela anda com ela.
- Sociedade e empréstimo para negócio são promessas (`PledgeDays`): o dinheiro só sai quando a oficina abre.
- Casa vazia com dono (#171): a proposta diz se é compra, aluguel, de parente ou abrigo, e quanto custa. O sim nunca
  paga mais que o combinado. Sem ordem, só um teto sem custo; na ordem de despejo, esse teto vem no fim do prazo.
- O motor não compra nem vende casa ou terra dele, não empenha a casa dele e não mexe no salário nem nas mãos da oficina
  dele. Herdar é da lei: ele fica dono, e mudar para a casa é ordem dele.
- O órfão fica com o próximo cuidador enquanto o jogador pensa; o sim o traz, com os irmãos pequenos.
- Preso ou sequestrado, ele responde às propostas da cela: recusar e ver depois sempre; o sim que pede sair ou trabalhar
  diz o motivo e fica em aberto. Um teto de graça, a família solta aceita sem esperar por ele.
- Largar o corpo devolve as escolhas em aberto à pessoa.

## O que o jogador pede
Oferta `life` em `GET /players/{id}/reach` (`LifeRequests`). A quem está ao lado: namorar, casar, separar-se, ter um
filho, acolher, emprestar. De si: deixar o serviço, mudar de cidade, abrir negócio do ofício, ocupar casa vazia (com a lista), ver o
preço e encomendar casa, consertar a sua. À porta de uma casa que atende, comer, levar comida ou alugar a cama por uma noite. Casa, mudança para casa vazia e conserto passam pela vontade de quem é
possuído. A outra pessoa responde pela regra do morador, e a recusa diz por quê.

Sem teto, a meta diz quem está na rua com ele, que a família espera a decisão e o que dá para fazer agora.

## O que ainda age sem ordem, e por quê
O corpo (fome, sono, doença, idade), o tempo, a gente em volta e o que já foi combinado (conta que vence, demissão,
parcela). Não é escolha dele. `OwnCare1187Tests` deixa o corpo trinta dias sem ordem e falha se aparecer um
fato novo com ele como autor. Testes das propostas: `LifeOffers955Tests`.
