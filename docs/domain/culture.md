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
6. **Cisão**: 5 anos seguidos a mais de 3 pontos da referência, 20 moradores e a maioria mais perto do novo jeito que do antigo →
   cultura nova, evento `CultureEmerged`. O idioma não muda: quem se separa segue com a língua e com a técnica que já tinha.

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
| `belief.possession` | pessoa | o quanto crê que alguém possa ser possuído: concluir, procurar ritual e fazê-lo (#208) |

A migração lê a **dissonância** (distância da casa ao perfil da cidade): passa a procurar outra cidade quando ela supera a tolerância
e desconta na nota de cada candidata.

## Ganchos para governo, comércio, revolta e guerra
- Alvo novo: constante em `CultureTargets` + linha em `Effects`; leia com `CultureMechanic.CityFactor` ou `PersonFactor` (1 sem cultura).
- Distância entre povos: `CultureMechanic.CityDistance`; da casa à cidade: `CultureMechanic.Dissonance` (as duas em 0 a 1).
- Evento que marca um povo: linha em `Experiences` (`npc:`, `city:` ou `workplace:` + o campo do payload).

## Ver e medir
`GET /cultures` traz as culturas, o perfil de cada cidade e a distância às outras (404 sem o bloco). O observatório ganha as chaves
`culture*` ([civilization-observatory.md](civilization-observatory.md)).

## O que é suposição
As magnitudes do preset (taxas, pesos, empurrões) são declaradas, não medidas na história; o sentido segue a literatura (ameaça e
escassez → normas mais rígidas). O limiar de 3 pontos foi calibrado: vilas isoladas de 100 pessoas distam entre si, em média, 1,7 ponto
aos 10 anos, 2,2 aos 20 e 3,3 aos 30 (6 seeds), então a cisão leva gerações.
