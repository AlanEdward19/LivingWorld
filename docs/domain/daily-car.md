# O carro no dia a dia (#296)

> Para humanos. Código: `DailyCar` (a decisão e a ida), `CarProjector` (o retrato), `car_layer.gd` e `car_book.gd` (o desenho).
> Dado: `Home.haul.daily` em `scenarios/catalog/home-build.json` e o passatempo `day-trip` em `home-life.json`.
> O carro que busca móvel é outro assunto: [buy-and-build](buy-and-build.md).

## O que é
Cada casa do sandbox tem um carro na vaga, e ele só saía para buscar móvel. Agora ele entra na rotina: o motor escolhe entre
ir a pé e ir de carro ao trabalho, às compras, a um chamado de fora e a um passeio. O carro sai com quem dirige, some do bairro
e volta. Enquanto está fora, o outro morador anda a pé. Sem o bloco `daily` o mundo é o de antes, com o mesmo hash.

## Quando vai de carro
Vale a mesma conta para o NPC e para o corpo do jogador. A caminhada é a do lugar (`walkMin`) e o carro leva
`parkMin` + a mesma distância à velocidade do veículo.

| ida | vai de carro quando |
|---|---|
| até `shortWalkMin` (5) min a pé | nunca |
| entre `shortWalkMin` e `minWalkMin` (12) | chove ou neva, ou a compra tem `loadUnits` (10) unidades ou mais |
| acima de `minWalkMin` | sempre que o carro está livre |

E só se: o carro está na vaga, vazio; a pessoa tem `minAgeYears` (18); ir de carro é mais rápido; e ninguém da casa sai com ele
para o turno antes da volta, com `slackMin` (10) de folga. O veículo que a casa inventou ([invenção](invention-sandbox.md)) concorre
com o carro: vai-se no que chega antes, e nunca nos dois.

- **Turno fora do bairro**: o carro é de quem tem a caminhada mais longa até o emprego. Ele sai de casa mais tarde, porque
  chega mais depressa. No sandbox de hoje todo emprego fica a 1 min, e todos vão a pé.
- **Compras** (supermercado, roupa): a lista grande longe vai de carro. A feira e o mercado ao lado seguem a pé.
- **Chamado de fora** (o marceneiro): fica a `callWalkMin` (25) min. Sem o carro a ida e a volta a pé somam no tempo do
  chamado; se não cabe no turno, ele recusa. O carro está na vaga de casa: ele anda do posto até ele, à vista, e na volta anda da
  vaga ao posto (`CarTrip.Foot`). Enquanto anda, o carro está parado na vaga, reservado, e a recusa diz com quem está a chave.
- **Olhar a loja** (`window-shop`): se a loja fica longe, vai de carro como na compra.
- **Passear de carro** (`day-trip`): um passatempo de quem gosta de novidade, longe, de 40 a 90 min. Só existe com o carro, e a
  volta é antes da refeição da casa: o casal segue comendo junto. Com o cônjuge acabando de se levantar, espera.

## A ida
`HomeEdit.Trip` (`CarTrip`) guarda quem dirige, a hora de sair e de voltar, a rota pelas ruas e o tempo por célula
(`streetMps`, 4 m/s). A posição é conta do relógio sobre a rota, então olhar não muda o mundo e um mundo salvo com o carro na
rua continua igual. Quem sai de casa anda da porta até o lado do carro, à vista, no passo de gente, e na volta dele até a porta
(`CarTrip.Foot`); os segundos saem do `parkMin`, então a hora de chegar e a de voltar não mudam. Ao volante, vai na mesma célula do carro. Destino fora do mapa: o carro sai pela rua mais perto que chega
à borda do mapa, com quem dirige à vista até lá. A rota (`CarRoad`) segue a rua, com curva aberta, sai da vaga e entra nela ao comprido, e desvia da
vaga e do carro parado das outras casas (a pegada de `sizeM`). Com a vaga do destino ocupada, para na livre mais perto da porta. Quem adoece a
caminho dá meia-volta no ponto em que está (#1233); casa sem frente não tem vaga, e quem mora nela vai a pé no tempo da caminhada. A busca do móvel usa o mesmo desvio e
a mesma caminhada: quem dirige e quem vai junto andam até o carro e, na volta, até a porta.
A ida é de quem dirige (`DailyCar.TripOf` a acha pelo motorista) e o carro é da casa de onde saiu. Quem se muda no meio dela traz o
carro à casa antiga e vai a pé para a nova.

**Carro sem ninguém** (`CarTrip.Lost`): quem dirigia morreu, foi preso, sequestrado, seguro, caiu ou saiu do mundo. O carro fica
parado onde a pessoa foi pega, sem motorista (`CarProjector.NoDriver`, -1: os ids de gente começam em 0) e sem ruído, e o corpo deixa
de ser da ida, mesmo solto antes da volta. A casa só dá pela falta na hora marcada: aí alguém livre dela anda até ele e o traz
(`CarTrip.Fetch`), com nova tentativa a cada hora. Se só há o corpo de um jogador, o motor não o manda: o carro perdido fora do mapa
aparece na entrada do bairro, e o jogador o dirige pela roda. Preso não é candidato ao carro do turno: o outro morador pode usá-lo.

- Quem dirige chega seco na chuva; a cabine abriga do frio como um prédio, também na busca do móvel.
- O jogador lê na roda se a ida é "min de carro" ou "min a pé" e, na casa dele, quem levou o carro e quando volta.

## Onde o carro para (#1418)
`CarBays` dá uma vaga a cada prédio com porta: no meio-fio, alinhada à rua, a mais perto da soleira que couber até `haul.curbSearchCells` (14)
células. Ela não tapa soleira, nem a chegada de uma porta ou de um portão de quintal à rua, nem mina, nem esquina, nem a vaga de outro prédio, com uma célula livre entre dois carros (na fila ou na diagonal, na rua ou na beira de terra), e deixa a outra metade da rua livre; o
largo só serve se não há outra. Sem rua por perto vale a regra da frente da porta (#279). É função dos prédios, dos quintais e do traçado, e nunca de quando se pergunta: a loja de móveis escolhe primeiro, depois as casas e os outros
locais, na ordem em que nasceram: não se salva nada, e um mundo salvo antes abre com o carro na vaga nova. O carro que alguém larga fora da vaga guarda o eixo
em que ficou (`CarSpot.AcrossY`).

## O carro só passa onde cabe (#1432)
`CarRoad` procura o caminho com a lataria inteira (`sizeM`, lida só em `CarGround.Body`), e não com um ponto. Ele anda em passos de meia célula (`CarTrip.Line`),
em oito rumos, por manobras prontas: reto, meia curva, curva de 90 graus e desvio de lado. Cada pose da manobra é testada contra prédio, cerca, água, poço,
mina, árvore, poste de porta e carro na vaga. Os dois eixos rodam em cima da linha, no motor e no desenho: o carro que se testa é o que se vê.
A beira rente à rua pesa pouco na escolha; o terreno que não encosta nela pesa cinco vezes mais, e o carro só o corta quando pela rua não cabe ou a volta é enorme. Perto da vaga a terra conta como beira: na rua estreita a meia-volta não cabe só no calçamento, e o carro a dá ali mesmo em vez de ir longe por isso. A vaga pode ser também a beira de terra rente à rua, quando a rua é estreita. A casa de cuja vaga o carro não sai tenta outra, a mais perto de que ele saia; sem
nenhuma, o carro fica e a pessoa vai a pé, no tempo de quem anda (`CarBays.Leaves`).

## Quem anda a pé dá a volta (#1417)
`CarWalk` refaz só o trecho da rota que passa por um carro, uma ou duas células de lado, para a pose, o desenho e o passo à toa. A vaga conta mesmo
vazia: ninguém muda de rumo no meio da ida quando um carro sai ou chega, e cada rota só é refeita uma vez por conjunto de prédios. O carro largado fora
de vaga conta enquanto está ali. A volta não atravessa parede: só a rota que já saía por uma passa por dentro daquele prédio. A volta de até um terço do caminho não muda a hora da chegada; a mais comprida soma o tempo dela (`CarWalk.Longer`). O corpo do jogador usa `ParkedCars` (#1361), com a mesma pegada.

## No cliente
O retrato do lugar traz `cars` (e `carUpserts` / `carRemoved` no delta): a vaga, a cor e o tamanho de cada carro e a ida em
curso. `car_layer.gd` desenha um nó por carro com duas superfícies e senta o motorista no banco. O cliente só interpola entre
os pontos que o motor deu; nada decide. Com gente na frente o carro desenhado freia (até 20 s de mundo) e depois recupera, sem salto na vaga. O carro que busca móvel segue em `home_freight_layer.gd`.

Para ver: passo `streetcar` em `--steps` (`streetcar:wait` espera um carro andar; `streetcar:4,4` segue o da casa 4 a 4 m).

## Limites
- Um carro por casa e uma pessoa por ida (só a busca do móvel leva carona), e não há congestionamento (dois carros andando ao mesmo tempo não se esperam).
- O carro da busca do móvel e o que o jogador dirige à mão ainda seguem a rota de quem anda a pé, sem o teste da lataria.
- O jogador não escolhe ir a pé quando o carro está livre: a regra é a mesma do NPC.
