# Cultura como estado (#115)

Como o motor guarda e muda o que um povo valoriza. A visão está em [society.md](society.md). Tudo mora atrás do bloco opcional
`CultureValues` do cenário: sem ele nada roda, nada entra no snapshot e o mundo é o de antes, byte a byte. `"CultureValues": {}` liga
o preset medieval inteiro.

## O que existe
| Estado | Onde | O que é |
| --- | --- | --- |
| Valores da pessoa | `Npc.CultureValues` | um inteiro por eixo; é o que pesa na decisão e na ajuda |
| Perfil da cidade | `City.Culture` | valores, cultura da maioria (empate: menor id) e anos longe da referência |
| Livro das culturas | `WorldState.Cultures` | cada cultura com mãe, cidade e data de origem, e a **referência** dela |

Os eixos são dado (`Axes`): id, norma da época, faixa e o quanto cada traço de temperamento puxa. O motor não conhece nome de eixo;
`MedievalCulture` é o único arquivo com os 11 de `society.md`, e um teste de arquitetura vigia isso.

## A virada do ano (`CultureSystem`)
1. **Quem ainda não tem valores** recebe os de quem o cria (criança) ou os do povo dele (adulto), mais o temperamento e um acaso.
2. **Criança** anda 25% ao ano na direção dos adultos da casa, parentes ou não. **Adulto** anda 4% na direção da cidade e 4% na de
   quem ele gosta. O alvo soma o temperamento: o avesso ao costume para antes dele, e é daí que sai o divergente.
3. **Experiência** (`Experiences`): surto, fome, crime, falência e negócio novo empurram eixos de quem vive na cidade, com teto por ano.
4. **Cidade** anda 20% na direção dos moradores e até 15% na das vizinhas ao alcance de um dia de caminhada (contato).
5. **Referência** de cada cultura anda 10% na direção das cidades dela, por população: o povo inteiro muda sem deixar de ser um.
6. **Cisão**: 25 anos seguidos a mais de 3 pontos da referência, 50 moradores e a maioria mais perto do novo jeito que do antigo →
   cultura nova, evento `CultureEmerged`, com causa: o acontecimento de `Experiences` que mais marcou a cidade desde que ela tem
   aquele povo (sem nenhum, só deriva e a causa fica vazia). O idioma não muda: quem se separa segue com a língua e com a técnica que já tinha.

Cidade fundada herda o perfil da mãe; fusão faz a média pela população.

## Quem lê (`Effects`: alvo, eixo, peso)
O fator é `1 + Σ peso × (valor − norma) / meia faixa`, nunca negativo; na norma da época vale 1, então ligar a cultura não desloca
as constantes do cenário, só as faz variar por povo.

| Alvo | Lê | Efeito |
| --- | --- | --- |
| `decision:<ação>` | pessoa | peso da ação na decisão (termo `Culture`), sem alocar |
| `aid.give` | pessoa | chance de socorrer outra casa |
| `norm.vocation-pressure` | cidade | quanto a casa cobra que o filho siga o ofício |
| `norm.separation` | cidade | chance de quem deixou de amar sair |
| `norm.spouse-share` | cidade | parte da viúva na herança |
| `belief.possession` | pessoa | o quanto crê que alguém possa ser possuído: concluir, procurar ritual e fazê-lo (#208); a fé de cada um (`faith.md`) multiplica. Ligado no sandbox (Dona Lúcia, benzedeira) e nos mundos de antes da indústria (curandeiro, xamã): `Players.Possession.Rite`, o ofício e um eixo `crenca`; nos outros mundos o ritual não existe |

A migração lê a **dissonância** (distância da casa ao perfil da cidade): passa a procurar outra cidade quando ela supera a tolerância,
e a nota de cada cidade vale `1 ÷ (1 + peso × dissonância)`.

O bloco `Ideologies`, dentro de `CultureValues`, liga as [ideologias](ideology.md): valores que nascem de um acontecimento e passam por laço.

## Ganchos para governo, comércio, revolta e guerra
- Alvo novo: constante em `CultureTargets` + linha em `Effects`; leia com `CultureMechanic.CityFactor` ou `PersonFactor` (1 sem cultura).
- Distância entre povos: `CultureMechanic.CityDistance`; da casa à cidade: `CultureMechanic.Dissonance` (as duas em 0 a 1).
- Evento que marca um povo: linha em `Experiences` (`npc:`, `city:` ou `workplace:` + o campo do payload).

## Opinião sobre outro povo (#1226)
`CultureValues.Opinions` (`{}` liga; ausente = ninguém tem opinião). Uma vez por ano, cada um tem de −1 a 1 sobre cada outro povo: o adulto começa pela
estranheza entre os dois, a criança recebe a de quem a cria, amigo, cônjuge e vizinho de lá melhoram, e o crime de que se acusa alguém de lá piora (quando o caso acaba).
Pesa em socorrer uma casa e em querer casar. Contratar e acolher quem chega ainda não leem.

## Ver e medir
`GET /cultures` traz as culturas, o perfil de cada cidade e a distância às outras (404 sem o bloco). O observatório ganha as chaves
`culture*` ([civilization-observatory.md](civilization-observatory.md)).

## O que é suposição
As magnitudes do preset (taxas, pesos, empurrões) são declaradas, não medidas na história; o sentido segue a literatura (ameaça e
escassez → normas mais rígidas).

**Cisão, calibrada em mundos inteiros** (3 vilas de 100 pessoas, 100 anos, `CultureCenturyReport`). Com os limiares de antes (3 pontos,
5 anos, 20 moradores) os quatro mundos sem contato se dividiam entre o ano 10 e o 18, menos de uma geração, quase sempre num vilarejo de
20 a 40 pessoas: ali a média anda por acaso. Os 3 pontos ficaram. Os anos passaram a uma geração (25: quem nasceu já no jeito novo é
adulto) e o mínimo, a 50 moradores. Os números foram escolhidos nas sementes 1 a 4 e conferidos nas 5 a 20, com o mesmo resultado:

| Braço | Mundos | Dividiram | Ano da primeira cisão | Mediana |
| --- | --- | --- | --- | --- |
| Vilas longe, sem contato | 20 | 20 | 37 a 90 | 54 |
| Vilas ligadas por estrada | 20 | 2 | 38 a 71 | 54,5 |
| Vilas longe, deriva desligada (controle) | 20 | 0 | — | — |

Cada mundo para na primeira cisão, e todas tiveram um acontecimento como causa. Os três braços usam as
mesmas 20 sementes. Para repetir: `LW_CULTURE_ARM=far LW_CULTURE_STOP=1 LW_CULTURE_FROM=1 LW_CULTURE_TO=20 bash scripts/test.sh
--project longrunning --filter "Category=Report&FullyQualifiedName~CultureCenturyReport.Peoples"` (`near`, `off`: os outros braços; ~40 min por mundo).

A migração também foi calibrada em mundo inteiro (3 vilas de 100, 20 anos). Dentro de um povo só, a casa típica fica a 5,5 pontos do
perfil da cidade e 1 em 100 passa de 9 a 10, só pelo temperamento. A tolerância é 6: quem mal passa dela pensa em sair uma vez em
décadas; a 15 pontos (outro povo), uma vez a cada cinco anos. O peso 5 faz, a 15 pontos, a cidade dos seus valer ~40% mais.
Resultado (4 sementes, ~8.400 casas-ano): 8 famílias mudaram no dia em que a dissonância as fez pensar em sair, e 13 quando as vilas
começam como povos diferentes; com a tolerância antiga, de 15, nenhuma. De 30 casas cercadas por outro povo, ~5 saem por ano.
