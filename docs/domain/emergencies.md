# Emergências

Um assalto, um roubo a caixa, alguém no alto de um prédio, um avião em pane: cenas em que alguém pode ajudar. Bloco opcional `Emergencies` do cenário (ou de um
pacote); ausente ou com `Enabled: false`, nada muda no mundo nem no hash. Vale em qualquer mundo, com ou sem poderes, para jogador e NPC (o avião, só o jogador segura por enquanto).

Quem vive fora da lei (`Persona` de lado `outlaw`, [double-life.md](double-life.md)) também assalta e rouba caixa por ofício. Ele põe a máscara, ou veste a forma
de poder que traz o outro nome, e volta a ser quem é uns 20 minutos depois.

Nenhuma nasce do nada. A causa é um estado que o motor já simula, e a frase do fim a diz.

| Cena | De onde vem | Se ninguém ajuda |
|---|---|---|
| `holdup` (assalto na rua) | fome em casa, parcela atrasada, pobreza, ou ter muito menos que os outros sem emprego | leva 70% do que há no bolso da vítima |
| `robbery` (roubo a caixa, com gente dentro) | parcela atrasada, ou o crime como ofício | leva `RobberyShare` do que está na gaveta |
| `ledge` (alguém no telhado) | luto acima de `LedgeGrief` | quase sempre desce sozinha; às vezes perde o equilíbrio |
| `plane` (avião em pane) | desgaste sem revisão | pousa no lugar mais vazio que alcança; perto de prédio, estrago e fogo |

## A chance

Uma vez por dia, um sorteio semeado por adulto. Só quem cai abaixo do teto tem a situação conferida. A chance do assalto é a taxa por ano do cenário, vezes o aperto, a
propensão à violência, a dureza (o contrário do altruísmo) e o que falta para o medo da guarda (a mesma dissuasão do furto). Quem é conduzido por jogador nunca entra por sorteio.

O caráter e a família freiam de verdade (#1426, `Crime/Conscience.cs`), com a mesma conta para todos. Quem é muito altruísta, ou honesto (responsável e cordato), ou leal com a família em casa não
toma nada de ninguém por aperto comum: pesa a partir de 50 em 100 e fecha a porta em 75. Ter só menos que os outros, sem faltar nada, não move quem não é frio. Em vez do assalto, pede aos seus, e o parente ou amigo que pode e quer dá do que lhe sobra (uma vez por semana); sem isso, restam
as saídas de sempre: a esmola, a procura de trabalho e, na fome, o furto de comida. Só um filho passando fome abre a porta para ele, e rara (2% da chance). Quem é frio com os outros fica como estava,
mesmo leal aos seus, e o mascarado fora da lei também: já escolheu essa vida.

O avião de uma linha (`Flights[]`: `Id`, `Name`, `From`, `To`, `HeightM`, `Mps`, `Hours`; `Craft: "airship"` o desenha como dirigível, lento e baixo) gasta `WearPm` por voo. A cada `ServiceDays`, a cidade paga `ServicePrice` a uma oficina do tipo
`Workshop` que tenha gente; sem dinheiro ou sem oficina não há revisão. Acima de `FailsFromPm`, cada voo pode ser o último.

## O dinheiro que se rouba

O tesouro de um negócio é tudo o que ele tem, e quase tudo está no banco. Um assalto só alcança o que fica no prédio (`Tills`, opcional):

- quem vende no balcão (tem preço à mostra) junta o movimento de `CounterDays` dias (4); a fábrica, o escritório e o serviço público, `BackDays` (0,1). O dia se mede
  pela folha do lugar: casa com mais gente gira mais. Nunca passa do que o negócio tem;
- a gaveta levada enche de novo um dia de movimento por dia, e por `AlertDays` dias (90) o dono leva o dinheiro ao banco mais vezes: metade no começo;
- `Types[]` (`LocationType`, `Days`, `Coins`, `Risk`, `Guard`) diz quem foge à regra: o banco ou a joalheria guardam `Coins` a mais e são mais vigiados; a delegacia não
  guarda nada e é o posto da guarda. Um golpe grande só existe onde o dado põe um cofre.

Na rua é igual: o assalto leva o que a pessoa carrega, `PocketDays` dias do ganho dela (5 nos mundos de herói); quem tem muito anda com um pouco mais, até o dobro. A poupança não
anda no bolso. Sem `PocketDays`, leva sete décimos de tudo o que ela tem: é o mundo sem banco, onde o dinheiro anda junto.

Quem rouba por dívida ou por ofício pesa o que imagina levar contra o risco e o que tem a perder. O saldo ninguém vê.

- **Risco**: cada pessoa que trabalha ali (`StaffRisk`), a vigilância (`Risk`), um posto da guarda a até `GuardCells` (`GuardRisk`) e o alerta de quem foi roubado, ou impediu um roubo, há pouco
  (`AlertRisk`, que some em `AlertDays`). Risco 1 é ser pego metade das vezes.
- **A perder**: a pena vale `StakeDays` dias de um salário comum da cidade (3) para qualquer um, outro tanto para quem tem emprego e outro para quem tem família em casa. Por isso
  a loja roubada há pouco, de gaveta vazia e alerta, fica uns meses sem compensar.
- **O caixa ou a rua**: um sorteio entre o melhor caixa e a rua à noite (o que um desconhecido dali costuma carregar, com `StreetRisk`), na proporção do que sobra de cada um. Se
  nada compensa, hoje ele não rouba; a conta vale também onde não há caixa nenhum. Entre os caixas que ele tem por abertos (de perto, vê se há gente; de longe, só sabe o
  horário), outro sorteio igual; abaixo de `RobberyTill` não vale, nem o negócio dele, nem o lugar onde trabalha.

Nos mundos de herói, `StreetRisk` é 1: quase metade dos assaltos de rua lá acaba com alguém acudindo. Quem rouba por fome ou falta de dinheiro segue só na rua. `RobberyPerYear`
lá é 30: com 80, três de cada quatro saídas davam em porta fechada; agora ele sabe quem abre naquela hora, e a mesma conta de crimes pede menos saídas.

## A cena

- Quem age vai a pé. Se a vítima andou, segue no máximo duas vezes, e depois desiste. Não assalta parente, amigo nem criança.
- Cada passo só confere se quem ameaça ainda está de pé: um golpe, um agarrão, um poder ou o colo de sempre encerram a cena. Quem assalta é pego em flagrante, e a justiça segue
  o caminho dela ([crime-and-justice.md](crime-and-justice.md)).
- Um vizinho de coragem pode acudir, um só por cena. Quem tem poder ouve de mais longe e tem mais chance de ir. No telhado, só vai quem gosta da pessoa.
- No telhado, conversar acalma: pelo afeto entre os dois e pelo jeito de quem fala. Calma o bastante, ela aceita a mão; o luto dela alivia. O assunto não tem detalhe na tela.
- Quem cai leva o tempo que a altura dá, e quem voa ou tem força de sobra pode segurar no ar.
- O avião em pane só é seguro por quem está no ar junto dele e ergue ao menos 15% do peso; dali em diante vai com o herói e pousa quando ele pousar.

Quem ajudou ganha a gratidão de quem foi salvo. De máscara, quem ganha a fama é o nome da máscara ([double-life.md](double-life.md)).

## Quem joga

`GET /players/{id}/powers` traz `alerts` (o que a pessoa ouve ou vê: texto, metros, lado em graus, altura, fim) e `news` (como acabou a última cena por perto). Ouve-se a 60 m, vezes o
`attribute.perception`; avião se vê a 900 m. Os verbos vêm da oferta de sempre, com o tipo `emergency`: `face`, `give`, `talk`, `hand`, `catch`, `hold`.

O retrato da cidade traz `emergencies` (e o delta, `emergencyUpserts` e `emergencyRemoved`). Do avião, o cliente recebe o caminho e a hora, e desenha sozinho.

## Como roda

Sem cena, custa o sorteio diário. Com cena, um passo por segundo; numa hora avançada de uma vez, em que ninguém pode intervir, vai direto ao fim. O estado (`Emergencies`: cenas, desgaste e
os últimos 12 desfechos) entra no snapshot e no hash só com o bloco ligado.

## O que falta

- Os bandos ([organizations.md](organizations.md)) não planejam roubos juntos: cada um decide o seu.
- Os que estão a bordo do avião são gente de fora do mapa: não viram pessoas do mundo.
