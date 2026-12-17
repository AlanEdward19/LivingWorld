# O agasalho e a roupa em camadas (#359, #361, #375, #376)

Parte de [clothes.md](clothes.md) (a roupa como estado, #316). O agasalho é o tipo com `outer` no dado (o `cold`,
`cleanHours` 60: vai por cima, suja devagar).

## A peça de cima (#359)
Regras iguais para NPC e corpo do jogador (sem a flag `outer`, o comportamento antigo):
- **Banho**: não vai ao cesto a cada banho (a regra `freshAfter`); só pela própria sujeira (`hamperAt`).
- **Lavagem** (`Wardrobe.Wash`): o último agasalho do dono (nenhum outro fora do cesto) fica de fora se ele vai sentir
  frio antes de secar: a soleira agora e, pela curva do dia de hoje, as horas até secar em que ele está acordado e fora
  do turno (dormindo, de pijama ou trabalhando não conta). Lava num dia ameno, ou imundo (`outerWashAnywayAt`).
- **Lavar por ele**: sujo (`outerWashAt`) e cabendo a janela, a casa lava sem esperar o cesto encher (cláusula
  `outerDue` do passatempo `laundry-coat`); quem veste o pijama (`laundry.outerOnDress`) com o agasalho no cesto lava
  antes de deitar (seca à noite), se cabe ou se está imundo, e não com a refeição da casa para começar (#505). Na lavagem o agasalho sujo entra primeiro.
- **Frio**: sem agasalho guardado, veste o do cesto (o menos usado), sujo; a sujeira cobra o que o dado já cobra
  (higiene, humor). Com o único agasalho no corpo no frio, não o troca pela roupa de casa; só a chuva o tira (vai
  secar). A noite ao relento (`BestWarmthC`) conta o agasalho do cesto. Na entrevista o agasalho fica no cabide da
  porta: a peça de cima não pesa na chance (`InterviewFactor`).

Medida (`Coat359Tests`, 14 d, sementes 275/11/280, acordados abaixo de 15 °C, uma peça por vez): agasalho fora de
alcance 25,1/13,5/13,8% → 5,5/3,4/1,4% do tempo (a maior parte, molhado da chuva); vestido imundo 0 → 6,9/0/0,7%.

## Camadas (#361)
Com o bloco `layers` em `Clothes` (e `moments.cold` de um tipo `outer`), a pessoa veste duas peças: a de baixo (a do
momento: casa, turno, sair, pijama; `WardrobeState.Worn`) e, por cima, o agasalho (`WardrobeState.Over`). O frio deixa
de trocar a roupa de baixo pelo agasalho (`Wanted` não pede mais o `cold`). Regras iguais para NPC e corpo do jogador
no livre-arbítrio (sem o bloco, uma peça por vez, como no #359):
- **Na porta** (`Wardrobe.Door`: o turno fora do mapa, o posto do bairro, a loja, o mercado, o remédio, a candidatura,
  a visita, a saída a pé da decisão): põe o agasalho se a soleira está abaixo de `coldBelowC` agora **ou** fica antes
  da volta pela curva do dia de hoje (a volta do turno ou da loja; o fim do turno no posto do bairro; sem volta
  marcada, `layers.lookAheadHours`). Sem outro, vai o do cesto (sujo) ou o que ainda seca (úmido, seca no corpo).
- **No destino fechado** (o empregador, a loja fora do mapa) fica no cabide: `OverSinceMs = -1`, não suja até a volta.
- **Em casa** (`Wardrobe.AtHome`, a cada despertar em casa): a casa abriga `indoorC`; com a sensação + `indoorC`
  abaixo da linha veste, acima de `coldBelowC + coldMarginC` pendura na porta (o guarda-roupa; o cesto a partir de
  `hamperAt`). De pijama o agasalho fica pendurado. Fora de casa fica no corpo (não há onde pendurar nem buscar); de saída (`Work`/`Travel`, #357) a casa amena não tira o que a porta pôs.
- **Chuva** (`CameHome`): molha primeiro o agasalho, que vai secar; a roupa de baixo fica seca (sem camadas, ela molha).
- **Calor somado**: `chill` e a noite ao relento (`BestWarmthC`: a melhor de baixo + a melhor de cima) somam o
  `warmthC` das duas. Soma, não o máximo: o isolamento de roupas sobrepostas é aditivo (o clo de cada peça soma, como
  na ISO 9920); com a roupa de baixo sem `warmthC` no dado, a noite ao relento não muda.
- **Sujeira por peça**: cada camada suja pelo próprio tempo vestida e o próprio `cleanHours`. A higiene (`Sweat`) lê
  só a de baixo (a que toca o corpo); o laço, a que se vê (a de cima); o humor, a pior das duas; a entrevista, a de
  baixo (o agasalho fica no cabide da porta).
- **Jogador**: o uso `overUse` do guarda-roupa ("Pôr ou tirar o agasalho", 1 min) põe ou tira o agasalho (o do cesto
  se não há outro); sem camadas ele não faz nada.

Medida (`Layers361Tests`, 14 d, sementes 275/11/280, acordados no mapa, base com o #362; sem camadas → com camadas):
- fora de casa com frio onde está (a sensação + o abrigo do prédio) sem agasalho: 80,7/81,0/87,4% → 13,5/15,1/10,7%;
- com frio no corpo (`chill` > 0) no posto do bairro: 30,4/18,0/23,6% → 2,1/0/0% do tempo de posto;
- com frio onde está e o único agasalho fora de alcance: 5,0/0,2/0% → 3,8/5,0/0% (o molhado da chuva secando);
- lavagens de agasalho 12/8/8 → 9/7/4 (pendurado em casa, só suja na rua); sujeira média vestido 0,45/0,41/0,41 →
  0,44/0,31/0,42; sujo de vez 138/11/0 → 71/0/37 amostras (até 2% do tempo vestido).

O `Coat359Tests` de 14 dias mede as regras do #359 sozinhas (sem camadas): com camadas o agasalho sai de casa e volta
molhado mais vezes (fora de alcance bruto 4,0/1,8/1,0% → 6,0/6,6/3,1%, quase tudo em casa amena, onde não faz falta).

## Vestir para sair (#375, #376, AD-310)
Regras iguais para NPC e corpo do jogador no livre-arbítrio, por dado:
- **Pijama não sai de casa**: o tipo com `indoors` no dado (o `sleep`; o loader recusa `indoors` nos momentos `home`,
  `work`, `out`, `cold` e nos cargos). Na porta (`Wardrobe.Door`, antes de abrir), quem o veste troca na hora pela
  roupa da saída: a do cargo se o turno sai em `shiftLeadMin`, senão a de sair (sem ela no dado, a de casa). Sem peça
  limpa, a do cesto menos usada entre o tipo e os substitutos (`fallback`), nunca o pijama; sem nenhuma, sai como está.
- **A porta vale como acordado**: a decisão chama a porta no passo em que a pessoa larga o sono (a ação ainda é
  `Sleep`); o agasalho no frio vale como para quem já estava de pé (antes ela saía sem ele). Só chama quem sai do
  prédio da casa (a perna da viagem fora dele): ir à cama noutra célula da casa não é sair.
- **A espera conta**: em casa, quem sai para o turno em `shiftLeadMin` e vai ter frio na soleira agora ou até a volta
  não pendura o agasalho (`AtHome`); antes a casa amena o tirava e a pessoa esperava na rua sem ele.
- **O posto ao ar livre conta**: a previsão do posto do bairro vai até o fim do turno; no posto coberto (prédio que
  não é lavoura: o posto é o piso, `WorkStands`) as horas do turno ganham `indoorC` e só o caminho e a volta contam.
  No sandbox o mercado tem tipo de lugar próprio (#386, AD-314): o posto é o piso, coberto, como o da loja de móveis;
  o chão em volta como posto é só o da lavoura (tipo de lugar `CropSystem.DefaultFarmLocationTypeId`).

Medida (14 d, sementes 275/11/280/277/279/5/99/123, base a main com a #371 → agora): passos de pijama longe de casa
1/0/0/3/0/27/49/0 → 0 em todas; frio fora de casa sem agasalho 2/1/4/4/0/2/14/0 → 1/1/4/4/0/2/0/1 amostras de 10 min
(o que sobra não passa pela porta de casa: a volta da casa do vizinho no frio da hora seguinte, o agasalho no cesto);
à espera do turno no frio sem agasalho 2 → 0; frio no corpo no posto igual (0, e 12 na 99: com agasalho, frio demais).
`DressToGoOut375Tests` guarda a medida com controle (sem `indoors`: 3/27/61 passos nas sementes 277/5/99).

Continua em [clothes-bed-and-exits.md](clothes-bed-and-exits.md): o pijama do cesto, o frio do destino, a peça que falta.

Cliente: `outfit.outer` desenha uma casca de casaco sobre o tronco (até o meio da coxa, mangas longas de perto) na cor
do dado, com a mesma sujeira e o mesmo desbote da roupa de baixo; a ficha diz "agasalho por cima".
