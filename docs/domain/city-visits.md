# Visita de lazer ao bairro denso de outra cidade (#204)

Quem tem curiosidade pelo bairro denso, tempo livre e dinheiro sobrando vai a outra cidade vê-lo, paga cama e comida lá e volta. Nenhuma cidade é
marcada como turística e nada é sorteado: tudo sai do estado. Código: `Cities/Visits/`. Regra: `StreetRules.CityVisits` (nula = ninguém viaja).

## Quem vai (`VisitChoice.Decide`)
Um dia em cada `ThinkEveryDays` (7, espalhado pelo id), na hora de folga, a pessoa pesa cada outra cidade:

`vontade = curiosidade × fama × gosto por sair × novidade − horas de caminho × WalkHourCost`

- **Curiosidade**: a aversão negativa de [dense-quarter](dense-quarter.md). O crime que ela conhece de lá já entra nessa conta: com medo, não vai.
- **Fama**: a parte densa da cidade (cada casa conta pelo caminho entre a sujeira da casa típica, 0,12, e a do bairro denso, 0,35;
  `FullFameHouses` = 4 dão a fama inteira) × o que ela ouviu: conhecidos que moram lá, conhecidos que foram e gostaram (quem não gostou
  desconta) e crime de lá que chegou pelo boato. `KnownByContacts` = 3 notícias bastam.
- **Gosto por sair**: metade fixa, metade pela falta de companhia. **Novidade**: volta aos poucos em `NoveltyDays` = 180.
- Vai com vontade ≥ `GoAbove` (0,05) e até `MaxWalkHours` (8) de caminho.

Não vai quem cuida de doente, tem alguém à espera, está de cama, grávida, deixaria criança sozinha, não tem comida e água em casa, está de mudança ou sem casa, tem
menos de 16 anos, não tem folga de `MinHoursThere` (3 h) fora a viagem, ou não tem dinheiro. O dinheiro da viagem é `PurseShare` (10%) do que
passa de `SpareFoodDays` (60) dias de comida da casa.

Do cuidado da casa ([#151](household-care.md)): não vão o idoso que depende de outro (`dependente`), a parida no resguardo (`resguardo`), quem a
cobre (`ajuda-em-casa`) nem quem mora com um idoso dependente sem outro adulto em casa que fique com ele (`cuida-de-idoso`). Se a falta
aparece durante a visita, ela **encurta**, com esse motivo no evento da partida.

Também não vai quem o jogador conduz (`conduzido`) nem quem vive pelo catálogo de necessidades (`necessidades-da-casa`): **no sandbox ninguém
visita outra cidade** (#1207). A recusa está na própria decisão, então o painel diz o mesmo que o motor faz.

`GET /npcs/{id}/brain` traz em `visit` a decisão de agora: se vai, o motivo (`medo`, `sem-fama`, `dinheiro`, `hora`…) e cada termo da conta.

## A viagem (`CityVisits.Steer`)
A visita guarda o passo (indo, lá, voltando) e a célula para onde a pessoa anda; o caminho é o da rota, como qualquer outro. Lá ela passeia e conversa
junto da casa mais densa; com fome ou sede vai à banca mais perto e come pago; à noite paga uma cama. Vai embora no fim do tempo, na hora do trabalho, quando sabe
de crime do bairro (**encurta**), ou sem comida ou cama que o dinheiro pague. Busca de água, mudança de cidade e perda da casa encerram a visita.

Quem fica de cama não passeia nem viaja: antes de sair, desiste; no caminho, volta; lá, fica no quarto enquanto o dinheiro da viagem paga cama e
comida, mesmo passado o tempo da visita, e só sem elas vai para casa.

## Custo (`CitySights`)
As casas de bairro denso e o limite de cada cidade ficam guardados entre uma pessoa e outra. A chave é o que a conta lê (prédios, ruas,
moradores), não a hora: a leitura do painel no meio da hora não muda o que o motor vê.

## O dinheiro fica lá (`VisitSpending`)
- **Cama**: a estalagem com diária (`GuestLodging`) se houver; senão um lugar na casa de uma família, a menos apertada, uma pessoa
  por casa, ao preço de `NightMeals` (2) refeições. O dinheiro entra na carteira de quem chefia a casa; na casa
  aberta (#186), na de quem a mantém. A cama vale só na célula dela: cansado noutro lugar, o visitante volta para ela. Casa em que um
  jogador decide não hospeda visitante.
- **Comida e água**: preço da banca, para o caixa dela. Moeda só troca de mão.

## O que se vê
Eventos `VisitorArrived` e `VisitorLeft` (causa = a chegada), com célula, gasto e motivo. Renda por cidade e ano em `GroundLedger.Visits.Income`;
`VisitTally` põe a tabela no relatório de demografia (`demography-report`).

## Limites
- Povoado novo costuma ter gente nascida na cidade-mãe, que não tem curiosidade por ela: nos mundos do menu a visita é rara. Cresce com cidades
  separadas e com bairro denso de verdade.
- Curiosidade de fora pelo bairro pobre: Freire-Medeiros, *Touring Poverty* (2013), qualitativo. Todos os números daqui são escolhidos.

Desligar para medir: `LW_AD192=novisits`.
