# O mundo mágico sorteado (`Arcana`, #1371)

Quem marca **Magia escondida neste mundo** no "Personalizar" (o pacote «Varinha e vassoura») recebe um mundo mágico inteiro, em **qualquer** período. O bloco `"Arcana": {"Enabled": true}` do
pacote pede isso; sem ele, o cenário fica idêntico. A receita é dado: `scenarios/catalog/arcana.json`. O motor só sorteia, assenta e confere.

## O que nunca falta
Loja de varinhas, de livros, de vassouras e de roupas; taverna; banco com cofres; conselho; prisão; casa das feras; duas escolas-castelo; estação;
plataforma escondida e o trem até a escola. E mais duas lojas, que a semente escolhe: doces ou ervas, lanternas ou correio. Tudo mobiliado. Só a estação fica à vista de quem não tem magia.

A vila escondida, a reserva das feras e as chaves de portal: [power-hidden-life.md](power-hidden-life.md).

## O que muda com a semente
Nomes (escolas, casas, ruas, loja, trem, plataforma, moeda), quantas casas a escola tem (3 a 5), a ordem das lojas, de que lado ficam a rua e a escola, e a
forma de cada prédio. A mesma semente dá o mesmo mundo.

## Como assenta (`Simulation/Packs/Arcana/`)
- **Mapa plano** (`Annex`): o mapa cresce 80 células para leste. A rua fica do lado da vila e a escola na ponta do trilho, ao lado da água.
- **Número de lugar já usado** pelo cenário (10 a 24), ou serra sem chão livre: o mundo é recusado com o motivo, em vez de sair estragado.
- **Serra** (`Scatter`): cada lugar procura o chão plano mais perto, do maior para o menor, a 18 células ou mais da vila (até 9, se faltar chão). O trilho some em túnel no morro.
- O resultado é cenário comum: `Study`, `Society`, lugares, prédios, plantas e móveis. Vale a mesma conferência de tudo que se escreve à mão.
- O limite da cidade vai até esses prédios (`CityOccupancy.AbsorbAll`): fora dele o prédio não entra em cena nem para quem está na porta. Por isso, neste mundo a vila
  não se divide em outra.

## Móveis
30 modelos `arcana-*` no catálogo: mesa comprida, cátedra, atril, lousa, caldeirão, estante de livros e de frascos, globo, cama de cortina, lareira verde,
caixas de varinha, suporte de vassouras, balança, porta de cofre, barril, gaiola, catre, marco de guarda e outros. Cada um tem uso de verdade (comer, dormir,
ler, conversar, acender). Os de treino ensinam feitiço a quem tem o dom, até um teto: dali em diante, só na aula.

## Comida e bebida (`PlacePantry`)
A mesa do salão (de graça, para a escola) e a mesa e o barril da taverna (pagos) gastam o que **o lugar** tem guardado. O uso do móvel diz como, no campo `place`: `keep` (quanto cada móvel quer ter),
`price` (moedas; 0 é de graça) e `below` (com fome ou sede abaixo disso, quem foi chamado para a aula se serve). Vazio, o uso é recusado. Uma vez por dia o lugar repõe:
água do rio perto (menos na seca), ou compra de quem vende na cidade: todos juntos, até um quarto do que há. Paga o caixa dele; a mesa de graça, sem caixa, a cidade paga. Essa comida não conta como comida à venda.
Nenhum morador tem hora marcada na taverna: ela entra na lista de [passatempos](pastimes-and-outings.md) (`pastime`, na receita) e disputa com a TV, a conversa e a praça. Vai quem tem falta de gente
e gosta disso, quando está livre; lá pede se o corpo pede e o bolso deixa. O mundo sem `DayPlan` não tem essa lista: lá só quem joga bebe.

## Mudar à mão
No "Personalizar" do Novo mundo, **Mudar o mundo mágico…**. O que fica vazio o mundo sorteia, e mudar um nome não desloca o sorteio dos outros. São campos de `Arcana`:

| Campo | O que é |
|---|---|
| `Say` | nome de cada lugar, rua, linha, plataforma, jogo, jornal, círculo e pó: `{"wands": "Varetas da Nair"}` |
| `Shops` | qual loja opcional fica em cada lugar da rua (doces ou ervas, lanternas ou correio) |
| `Houses` | `{"school": [{Name, Trait, Motto}], "college": [...]}`, de 2 a 8 por escola, um traço para cada |
| `Coin` · `Kin` | as peças do dinheiro (a menor vale 1) · as quatro palavras da família |
| `Train` · `Families` | `Price` e `EveryMinutes` · quantas famílias vivem na vila escondida (0 a 9) |

## Trem
`Society.Line` diz de onde, aonde, o ciclo e o tempo de viagem. A hora vem só do relógio do mundo (`StudyTrains`): meio ciclo ida, meio volta. Quem marcou
lugar e está na beirada na partida paga e vai junto, também num pulo de tempo; quem se afasta perde o trem e fica com o dinheiro. Os alunos vão à plataforma na hora da aula e aprendem na escola.

## Desenho (`client/godot/Scenes/render/`)
O motor manda planta, porta, janela e colisão; o cliente veste. `GET /extraordinary/presentation` traz `places` (tipo, casca, placa, onde a água cai) e `rails`,
sem o que está escondido para quem não o acha (`PresentationVeil`).

| Arquivo | O que faz |
|---|---|
| `arcane_look.gd` | Troca o telhado comum pela casca, de perto e de longe, fora da linha principal; guarda por forma |
| `arcane_halls.gd` | A casca de cada tipo na medida da planta: castelo, loja, banco, taverna, conselho, prisão, estação |
| `arcane_furniture.gd` | Os móveis, em metros, uma malha por tamanho e cor |
| `arcane_water.gd` | A cascata: três folhas de água que correm, espuma e névoa |
| `arcane_rails.gd` | Trilho, plataformas, máquina e vagões, na hora do motor |
| `arcane_forms.gd`, `_castle`, `_places`, `_wilds` | As formas e os cenários grandes que serviram para aprovar o estilo |

Fotos: `Scenes/dev/arcane_town_shots.gd` (o que o jogo usa) e `Scenes/dev/arcane_shots.gd` (os cenários de estilo).

## Limites
- As lojas do jogo têm um tipo de telhado por casca; a floresta e o campo de jogo do estudo de estilo ainda não têm lugar próprio no mapa.
- O trem não tem interior: quem viaja fica com o corpo no trilho, sem cabine.
