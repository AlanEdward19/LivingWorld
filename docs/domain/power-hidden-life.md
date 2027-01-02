# A vida de dentro (#1371)

Quem vive só no mundo mágico, do que vive, os bichos que só existem lá, as chaves andantes, a jornada de quem quer ser bruxo e as fotos que se mexem.
Tudo são campos de `Extraordinary.Study.Society`; o [mundo sorteado](power-arcana.md) os escreve a partir da receita `scenarios/catalog/arcana.json`, em qualquer período.

## A vila escondida (`Hamlet` na receita)
Famílias inteiras (velhos, casais, crianças) moram, comem e trabalham lá dentro e pertencem à cidade mais perto. Encontram-se no largo da vila, não na praça da cidade
(`StudySquare`). Quantas famílias: `Arcana.Families` (0 a 9), no "Personalizar".

## O dinheiro que gira (`Trades`, `StudyTradesLife`)
| Campo | Papel |
|---|---|
| `Posts` | Os lugares em que se trabalha, o traço de quem se dá bem ali e se o conselho o sustenta (`Public`) |
| `Wage` · `SharePm` · `LessonPay` | Salário do dia, nunca além de uma fração do caixa do lugar; quanto cada aula paga a quem ensina |
| `LevyPm` · `Council` | A parte que a loja com sobra deixa para o conselho, que paga escola, prisão e estação |
| `Wares` | Miudezas que se compram por gosto, conforme o traço |
| `CompanyPerHour` | Trabalhar com gente em volta também é companhia |

Nenhuma moeda nasce nem some. Oito horas de turno, dois dias de folga, e o lugar que não paga perde quem trabalha nele. O corpo do jogador nunca é preso a um posto.

## Oficinas (`Crafts`, `StudyCrafts`)
**A varinha é fabricada.** Cada peça pede mãos (um empregado que sabe), matéria (madeira do mundo) e uma parte de uma fera **viva**: crina, pena, escama. Sem uma delas a prateleira
esvazia, e loja vazia não vende. O mesmo vale para vassoura, veste e **maleta sem fundo**, a que guarda muito mais do que o tamanho dela diz.

## As feras (`Wildlife`, na receita)
Dragão-de-brasa, boi-de-lua, cervo-de-vidro, ave-de-trovão, pavão-de-cinza, toupeira-de-moeda, gato-de-duas-sombras e serpente-do-lago. São espécies comuns da
[fauna](wildlife.md): comem, caçam umas às outras, têm cria e morrem, dentro da reserva escondida. Quem não acha o lugar não as vê.

## Chaves andantes (`Waykeys`, `StudyWaykeysLife`)
Um objeto velho no chão, com uma ponta em cada lugar. Dorme, e só leva alguém nas horas de `Hours`: quem encosta vai na hora, com a família que estiver junto. Na tela o objeto fica
no chão e brilha quando acorda; `Form` diz o desenho (`boot`, `kettle`, `umbrella`, `can`, `tire`, `tin`, `clock`).

## De fora para dentro (`Journey`, `StudyJourneys`)
1. Alguém do povo confia nele (`Trust`) e lhe abre a porta, a pedido ou por vontade do curioso.
2. Ele faz a **prova de entrada**. Quem não passa tenta de novo depois de `RetryDays`.
3. Em idade de escola, entra na turma. Mais velho, aprende à noite com um **mestre**.
4. Com idade, provas e domínio, pode virar **professor** de uma vaga aberta. Quem falta demais a perde.

## Fotos que se mexem (`Gallery`, `StudyPictures`)
Tudo que seria foto parada é um filme curto da **própria pessoa**: a do jornal, a do cartaz de procurado e a da moldura.
- **Jornal:** cada notícia guarda de quem é. Abre ao escolher «ler o jornal» na roda «Sua vida». A folha traz as notícias do povo; as edições guardadas, com a foto de quem é citado, são as do [jornal do mundo](press.md).
- **Mural:** ao lado da porta dos lugares de `Walls`. Mostra quem o conselho acusa e ainda não prendeu, e quem chefia o círculo, sempre de costas: ninguém sabe o rosto. O que sobra é a capa do jornal.
- **Moldura:** o grão-mestre e os mais velhos das escolas (`Portraits`), no móvel `arcana-portrait`.

`GET /extraordinary/pictures?playerNpcId=` traz o que esse corpo acha (204 para quem é de fora) e as pessoas como na rua, com a veste delas.

| Cliente (`Scenes/pictures/`) | O que faz |
|---|---|
| `picture_studio.gd` | Filma cada pessoa uma vez, 16 quadros numa folha, e se desmonta |
| `moving_pictures.gd` | O material de qualquer foto; começa como uma vista desenhada e vira a pessoa |
| `street_pictures.gd` · `news_sheet.gd` | Os murais e as chaves na rua · a folha do jornal |

Depois de filmada, a foto é um plano com uma textura: não há corpo nem câmera a mais em cena.

## Limites
- Quem chefia o círculo não é denunciado pela foto, e o motor não manda quem é.
- O retrato não conversa com texto livre: a conversa com ele é um uso do móvel.
