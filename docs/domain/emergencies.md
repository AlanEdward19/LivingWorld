# Emergências

Um assalto, um roubo a caixa, alguém no alto de um prédio, um avião em pane: cenas em que alguém pode ajudar. Bloco opcional `Emergencies` do cenário (ou de um
pacote); ausente ou com `Enabled: false`, nada muda no mundo nem no hash. Vale em qualquer mundo, com ou sem poderes, para jogador e NPC (o avião, só o jogador segura por enquanto).

Quem vive fora da lei (`Persona` de lado `outlaw`, [double-life.md](double-life.md)) também assalta e rouba caixa por ofício. Ele põe a máscara, ou veste a forma
de poder que traz o outro nome, e volta a ser quem é uns 20 minutos depois.

Nenhuma nasce do nada. A causa é um estado que o motor já simula, e a frase do fim a diz.

| Cena | De onde vem | Se ninguém ajuda |
|---|---|---|
| `holdup` (assalto na rua) | fome em casa, parcela atrasada, pobreza, ou ter muito menos que os outros sem emprego | leva 70% do que há no bolso da vítima |
| `robbery` (roubo a caixa, com gente dentro) | parcela atrasada | leva `RobberyShare` do caixa |
| `ledge` (alguém no telhado) | luto acima de `LedgeGrief` | quase sempre desce sozinha; às vezes perde o equilíbrio |
| `plane` (avião em pane) | desgaste sem revisão | pousa no lugar mais vazio que alcança; perto de prédio, estrago e fogo |

## A chance

Uma vez por dia, um sorteio semeado por adulto. Só quem cai abaixo do teto tem a situação conferida. A chance do assalto é a taxa por ano do cenário, vezes o aperto, a
propensão à violência, a dureza (o contrário do altruísmo) e o que falta para o medo da guarda (a mesma dissuasão do furto). Quem é conduzido por jogador nunca entra por sorteio.

O caráter e a família freiam de verdade (#1426, `Crime/Conscience.cs`), com a mesma conta para todos. Quem é muito altruísta, ou honesto (responsável e cordato), ou leal com a família em casa não
toma nada de ninguém por aperto comum: pesa a partir de 50 em 100 e fecha a porta em 75. Ter só menos que os outros, sem faltar nada, não move quem não é frio. Em vez do assalto, pede aos seus, e o parente ou amigo que pode e quer dá do que lhe sobra; sem isso, restam
as saídas de sempre: a esmola, a procura de trabalho e, na fome, o furto de comida. Só um filho passando fome abre a porta para ele, e rara (2% da chance). Quem é frio com os outros fica como estava,
mesmo leal aos seus, e o mascarado fora da lei também: já escolheu essa vida.

O avião de uma linha (`Flights[]`: `Id`, `Name`, `From`, `To`, `HeightM`, `Mps`, `Hours`) gasta `WearPm` por voo. A cada `ServiceDays`, a cidade paga `ServicePrice` a uma oficina do tipo
`Workshop` que tenha gente; sem dinheiro ou sem oficina não há revisão. Acima de `FailsFromPm`, cada voo pode ser o último.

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
