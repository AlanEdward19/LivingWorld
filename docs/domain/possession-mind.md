# O que quem conduz um corpo sabe (#209, revista na #1462)

Duas perguntas, nesta ordem (`PossessorLore`):

1. **O corpo sabe?** Pelo nome: a família, os da casa, os colegas, os vizinhos de porta e quem ele já encontrou. Os outros, como se veem:
   o ofício ("a padeira"), a vizinhança ou a aparência. O nome entra quando alguém se apresenta ou é perguntado.
2. **Quem conduz alcança?** O personagem próprio sabe tudo o que ele sabe. Quem possui um morador alcança só uma parte.

Nunca há lista de nomes para adivinhar. O nome escrito à mão no texto livre segue valendo: errado, quem ouve estranha.

## Os níveis
O acesso (0 a 100) é a parte do controle na disputa de vontade, `controle / (controle + resistência)`, entre o piso e o teto do modo.
Nada novo é gravado: ele sai do que a posse já guarda.

| Nível | A partir de | O que dá |
|---|---|---|
| Superfície | 0 | só o que se vê e se ouve |
| Lembranças soltas | 40 | a família e a casa |
| Memória quase toda | 60 | quem ela conhece |
| Mente aberta | 90 | tudo, inclusive de quem ela gosta em segredo |

Sobe com o tempo no corpo, ao vasculhar a memória (`POST /players/{id}/persuade`, uma vez por hora) e quando ela cede; cai quando ela
resiste ou alguém a apoia.

| Modo | Piso | Teto | Quando |
|---|---|---|---|
| `common` | 0 | 89 | encarnar sem poder |
| `power` | 10 | 89 | por poder de possuir |
| `yielded` | 90 | 100 | a resistência dela ficou abaixo de `ResumeWill` |
| `swap` | 0 | 55 | troca de mentes: a dona da memória não está ali |
| `full` | 100 | 100 | administrador |

Os números são escolha do modelo e vêm por dado: `Players.Possession.Knowledge.Access` (`MindAccessRules`). O bloco ausente usa os do modelo.
O motor não tem posse por espírito nem um "sim" dado antes: a consentida é a de quem cedeu.

## O que falta se diz
A oferta, a conversa e o ponto de partida trazem `unreached` (`homeUnreached`): "Você ainda não alcança esta lembrança", com o nível que
a abre e como chegar. Quem o corpo nunca conheceu não traz: aí não falta acesso. Perguntar o nome de quem ele devia conhecer causa um
pouco de estranheza (`AskDeviation`), menos que errar (`NameDeviation`).

`GET /players/{id}/goals` diz o nível (`mindAccess`) e quem está à vista sem nome (`strangers`). O administrador lê o nome do mundo
marcado (`[admin: …]`), e desliga na janela da pessoa.

## As falas
Vêm do dado: `Social.dialogue` do mundo ou `scenarios/catalog/dialogue.json`. Uma saudação, até `front` (5) falas na frente e o resto em
"Mais". `regard` é o apreço que a fala muda em quem ouve, uma vez por hora do par; a provocação sempre pesa.

## A suspeita à vista
Só de morador possuído, nunca do personagem próprio. As contas são as de `PossessionWitness`; `PossessionManner` as mostra:
- **Antes de escolher**: `odd` na fala e na interação social, `oddStrike` na pessoa ("Não é do jeito de Ana: há carinho entre Ana e Rui").
- **Quando alguém estranha**: um aviso com quem e por quê, e a fala de quem estranhou sobre a cabeça. A causa fica em `Suspicion.Why`.
- **Na ficha**: `suspicion` das metas: ninguém, desconfiado (`RumorAt`: já comenta em casa), quase certo (a meio caminho de `ConcludeAt`),
  certo; o que acontece no próximo e o que a pessoa costuma fazer agora. Quem não crê em possessão não passa de desconfiado.

Tratar mal quem a pessoa ama desvia `HarshDeviation` (15). Usar um poder só levanta suspeita se fere alguém: o motor não guarda desde
quando a pessoa tem cada poder.

## Mundo antigo
`HomeDeviation`, `CraftDeviation`, `NameChoices` e as frases da adivinhação seguem lidos, sem efeito. Mundo sem o bloco tem os níveis.
Testes: `PossessorLore209Tests`, `DialogueOffers455Tests`, `test_conversation.gd`.
