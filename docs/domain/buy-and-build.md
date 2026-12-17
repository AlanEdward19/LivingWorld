# Comprar, posicionar e construir (#264, épico #246)

Modo comprar e construir do sandbox: um catálogo de móveis à venda, a casa que o morador monta e reforma, a beleza do cômodo. **Nada disto está no código**:
móvel, preço, beleza, categoria, tinta e custo da obra vêm de `scenarios/catalog/home-build.json` (bloco `Home`), estendido pelo período
(`CatalogExtends: [..., "moods", "home-build"]`). O código tem só o mecanismo. Decisão: AD-230. Sandbox: [sandbox.md](sandbox.md); cômodos: [house-rooms.md](house-rooms.md).

## O bloco `Home` (`HomeCatalog`, `HomeLoader`)
- `rules`: `resalePercent` (quanto a loja devolve ao recomprar), `deliveryMin` (sem uso desde o #265: a entrega é `haul.delivery`), `orderMarkupPercent` (a encomenda custa mais), `maxPieces`.
- `categories[]` `{id, name}`; `items[]` `{object, category, price, beauty, resource, wall?, rooms?, craft?:{hours, materials:{recurso: qtd}}}`: o `object` é um do catálogo de
  objetos (os novos, `plant`, `painting`, `bookshelf`, `rug`, `armchair`, `floorlamp`, são objetos como os outros, com partes e usos); `resource` é o recurso em que a loja o guarda;
  `wall` pede o fundo na parede; `rooms` limita os cômodos (o chuveiro no banheiro); `craft` diz o que a loja gasta e quanto leva para fazer sob encomenda.
- `paints[]` `{id, name, kind: floor|wall, color, beauty, price, default?}`; `build` `{contractor, wall, door, demolish, cell, maxExtraCells}` (preços em moeda do mundo).
- Referência quebrada recusa o cenário com o caminho do campo (`Home.items[0].object`); sem o bloco, o mundo não tem modo comprar e o hash não muda.

## Origem realista e moeda conservada
- A **loja de móveis** é um local do cenário (`Workplaces[]` do tipo `Home.build.contractor`) com estoque (um recurso por móvel), caixa e quem a abastece: no sandbox, a peça de `craft`
  sai da bancada do marceneiro (as horas dele e a madeira, #498, [outside-trade](outside-trade.md)) e o resto do fornecedor de fora (`Shopping.supply`). Comprar tira 1 do estoque da loja (fica **reservado em nome da casa**, ver abaixo) e leva a moeda da carteira ao caixa; **sem estoque**, o motor encomenda
  se a loja tem o material (sai do estoque dela), cobra o acréscimo e a loja o faz no prazo (`Parcel.ReadyAtMs`); sem material, "esgotado".
- Vender devolve `resalePercent` do preço **do caixa da loja** (sem caixa, recusa) e o móvel volta ao estoque; descartar não devolve nada. Nada nasce por regra.
- A obra (parede, porta, ampliar, pintura) é paga ao mesmo caixa (o marceneiro faz). Falta de dinheiro recusa com o motivo.

## O que o motor guarda: `Building.Edit` (`HomeEdit`)
Nulo = nada mudou (fora do snapshot e do hash). Móveis comprados (índice depois dos do catálogo, só cresce; vendido fica com `Gone`, o índice não troca: luzes e usos seguem),
movidos e vendidos; arestas editadas (`wall|open|door`); células de piso novas; pinturas; encomendas. A planta e os cômodos **de origem** continuam funções puras do prédio
(o planejador de móveis trabalha neles: a obra não reembaralha a mobília do catálogo); `HomeEditor` aplica a obra por cima: células e paredes de fora refeitas, cômodos de novo
como regiões ligadas por aresta aberta, cada um com o tipo do cômodo de origem em que mais tem células (dividir a sala dá duas "sala"). `BuildingLayoutCache`, `BuildingRooms`,
`HomeFurniture` e o chão do passo (`PlayerGround`) leem a planta de agora, então o corpo e os NPCs respeitam a parede nova.

## Validação (`HomeCommands`, verbos do `interact {kind:"home"}`)
`buy:objeto` · `place:seq:andar:x:y:giro` · `move:peça:andar:x:y:giro` · `sell:peça` · `discard:peça` · `wall|open|door|shut:andar:ax:ay:bx:by` · `extend:x:y` · `paint:floor|wall:andar:x:y:tinta`.
Lugar (`place`, o móvel já no depósito): piso livre (nunca porta nem escada), sem outro móvel nem encomenda, fora da passagem das portas, cômodo permitido, fundo na parede se o móvel pede, e **toda célula livre segue
ligada à porta** (a mesma regra do planejador). Obra: só a aresta interior certa (parede de fora não muda), e depois de cada mudança a conexão com a porta é conferida (nada prende
ninguém); ampliar só encostado na casa, dentro do mapa, sem rua nem outro prédio, até `maxExtraCells`. Vai pela fila e pelo registro de sessões (replay igual).

## Beleza e o momento (`RoomBeauty`)
Beleza do cômodo = soma da beleza dos móveis que estão nele + média da pintura do piso + média da pintura das paredes (o não pintado vale a tinta `default`). Cache por versão da obra.
O catálogo de humor ganha o **gatilho de ambiente** `{kind: "state", ambient: "beauty", above|below}` (`MomentTrigger.Ambient`): vale enquanto a pessoa está no cômodo, lido na hora
(os momentos `pretty-room` "Cômodo bonito" e `ugly-room` "Cômodo feio" em `moods.json`).

## Contrato (só aditivo)
`GET /players/{id}/home` (catálogo com estoque, peças, cômodos com beleza, tintas, preço da obra, encomendas), `GET /players/{id}/home/check?verb=` (`{ok, reason, price, refund, note}`),
`interior.paint` (marcas e cor de cada tinta). Comprar e construir usam o `interact` de sempre (resposta com `note`).

## Cliente
`buy_mode.gd` (B): a câmera sobe (`camera_rig.set_build_view`, ortogonal), painel com abas Loja / Na casa / Construir, categorias, cartões com miniatura desenhada por código
(`furniture_thumb.gd`, o objeto do catálogo num SubViewport), preço, efeitos, beleza e estoque; fantasma verde ou vermelho pela resposta do motor (com o motivo), Q/E/R giram, clique
põe, botão direito e Esc cancelam; popup de pausa como os outros. Passos de captura: `buy`, `buyitem`, `buyfind`, `buyat`, `buyclick`, `buycut`, `buyhome`, `partner`.

## #266: pegada, giro e modelos
O fantasma e a validação do motor usam a **pegada inteira** no giro pedido (`FurniturePlacement`): sobrepor qualquer célula de outro móvel, atravessar parede, tapar a porta ou deixar o móvel sem lado livre
é vermelho, com o motivo. A miniatura é o modelo procedural do catálogo (`render/furniture_models.gd`), o mesmo da casa. Ver [house-rooms.md](house-rooms.md).
põe, botão direito e Esc cancelam; popup de pausa como os outros. Em 'Loja' o cartão escolhido mostra peso, volume e como trazer e o botão Comprar; em 'Seus pedidos' cada móvel pago diz onde está e os botões do transporte. Passos de captura: `buy`, `buyitem`, `buyfind`, `buyat`, `buyclick`, `buycut`, `buyhome`, `partner`.

## O móvel vem da loja (#265, AD-232)
Pagar não põe o móvel em casa: ele fica **reservado na loja em nome da casa** (`Parcel`, `Building.Edit.Parcels`: `Where` = `shop`, `hands`, `car`, `courier` ou `depot`). Dado em `Home.haul`
(`HomeHaul`, validado ao carregar com o campo no erro): `heft` (kg e litros de cada móvel), `hands` (`maxKg`, `maxLiters`, `slowPercent`, `helperFactor`), `vehicles` e `fleet` (porta-malas `trunkKg` e
`trunkLiters`, `mps`; `fleet` = o que a casa própria tem estacionado em frente à porta), `delivery` (`fee`, `perKg`, `openHour`/`closeHour`, `prepMin`, `mps`) e `reachM` (a que distância da porta se pega e se deixa).
- **Nas mãos** (`HomeFreight`): `fetch:seq` na loja (ao alcance) leva só o que cabe nas mãos; a carga atrasa o passo na proporção do peso (`LoadFactor` em `SpeedMps`; dividida entre dois com `fetchhelp:seq`,
  que pede outra pessoa da casa adulta também na loja); `drop:seq` em casa leva ao depósito. Grande demais recusa com os caminhos (carro, ajuda, entrega).
- **O carro em escala real (#276)**: `vehicles[].sizeM` [comprimento, largura, altura] em metros (4,2 × 1,8 × 1,5) e `style` (cor por papel: vidro, pneu, aro, friso, farol, lanterna, placa) vão em `haul.car`; o motor não os lê, só o cliente os desenha
  (`render/vehicle_models.gd`: capô, cabine com vidros, rodas com aro, faróis, lanternas, retrovisores, para-choques; malhas do cache de `furniture_models.gd`). Parado, o carro escolhe o eixo que não cobre célula de prédio e fica de lado para a soleira.
- **De carro**: `load:seq` (carro na loja, corpo ao lado, cabe em kg e litros), `drive:shop|home` (o corpo entra no carro e anda a rota do chão à velocidade do veículo; `Edit.Car` guarda onde parou, nulo = de
  partida), `unload:seq` (carro em casa) leva ao depósito. Sem carro no `fleet`, só mãos e entrega.
- **Entrega**: `deliver:seq` cobra a taxa (carteira → caixa da loja); quem entrega é o primeiro empregado vivo da loja que ninguém conduz; sai no próximo horário (`NextDeparture`), anda a rota real
  (`HomeFreight.Path`, a mesma busca do `Approach`) e o evento agendado deixa o móvel no depósito; o mesmo entregador só sai de novo depois de voltar. Aviso na ficha (`home.arrived`).
- **Depósito**: `place` (lugar validado como antes), `stash:peça` (guarda de volta), `sellp:seq` (a loja recompra), `cancel:seq` (desfaz a compra do que está pronto na loja: devolve tudo).
- Contrato aditivo: `haul` em `GET /players/{id}/home` (pedidos com `actions` já respondidas pelo motor, carro, entregadores com rota e tempos, peso de cada móvel) e `home` na ficha do corpo (`carry`, `arrived`, `coming`).
- Cliente: `home_freight_layer.gd` desenha o móvel nas mãos, o carro e o entregador só do que o motor diz e avisa "Seu pedido chegou". Limites: o corpo do entregador no mapa segue a rotina dele e o ajudante não anda sozinho com quem carrega. A casa que o motor conduz compra pelos desejos do plano do dia
  (#279; #299: a falta clara, peça quebrada, quarto sem o básico, aspiração, ver [day-plan](day-plan.md)) e traz pela mesma escolha do jogador (#422, abaixo).

## #268: entrega com hora
A entrega diz a hora do jogo calculada pelo motor ("Seu Tomás entrega Sofá por 30: chega amanhã às 08:12", `CareerWork.When`), no preview do botão, no `parcel.dueText` e no preparo da loja (`readyText`), em vez de "em 788 min".
"Ir à loja" é uma linha da roda do E de qualquer lugar (oferta `freight`, verbo `goto:shop`: o mesmo "ir até", desfecho `going`).
## #269: onde o móvel cabe (AD-238)
`fit:seq[:cômodo | :andar:x:y:giro]` (só leitura, em `home/check` como `fit {floor,x,y,facing}`) e `autoplace:seq[...]` (põe) respondem o lugar válido mais perto da âncora (célula pedida, cômodo pedido ou o centro do térreo), com a regra de `Placement`
(`HomeFit`). Sem lugar, recusa dizendo o que fazer. O depósito ganha a ação "Pôr onde cabe" (`autoplace`) e o clique em lugar vermelho põe onde o motor disse. Passo de captura: `buyfind:#N[,cômodo]`.
## #270: mais para comprar (AD-240)
Quatro peças novas só em dado (`home-build.json`, estoque e receita do marceneiro no período): `pouf` (relax), `cactus`, `palm`, `bigpainting`, com os modelos procedurais que já existem (`armchair`, `plant`, `painting`, estilos e tamanhos próprios); comprar, entregar e pôr onde cabe têm teste.

## #271: mais peças (AD-242)
`computer` (Computador: navegar na internet = diversão; estudar = diversão leve + Administração) e `bathtub` (Banheira 1×1, só no banheiro: higiene e diversão, gasta água; o banheiro do sandbox só cabe uma peça nova se o morador tirar outra, a reforma é dele) são objetos (`computer` em `home-build.json`; `bathtub` em `home-life.json`, porque a conta de água mede o uso `bath` e o catálogo de carreiras só aceita uso que existe), à venda na loja (recursos 43 e 44, receita do marceneiro). Modelos procedurais `computer` e `bathtub` em `furniture_models.gd`.

## #273: dinheiro com destino (AD-244)
Versões melhores em dado (`home-build.json`, objetos em `home-life.json`, recursos 45/46 e estoque no período): `bed-deluxe` 140 (efeito `sleep:0.4`: a taxa de sono sobe 1,4× na noite, `BedQuality.Factor` lido da melhor cama da casa) e `stove-pro` 110 (cozinhar rende 3 refeições de 2 comidas em 7 min; `HomeTending` cozinha no fogão que mais rende).
Móvel que não cabe: `HomeFit.WhyNot` diz qual peça ocupa o cômodo permitido e o que fazer (vender ou mover, ou ampliar a casa).

## #272: ampliar com anexo (AD-245)
`extend:x:y:w:h` amplia até 12 células de uma vez (tudo ou nada, preço `build.cell` por célula, a primeira que falha diz qual e por quê); a célula nova se junta ao cômodo vizinho, então ampliar o banheiro faz a banheira caber sem vender a pia. Ver [neighbors-and-visits.md](neighbors-and-visits.md).

**Comprar sem lugar (playtest 9).** Se a casa não tem onde pôr a peça, a compra vale (a casa pode crescer) mas a resposta traz o aviso do motor (`HomeFit.WhyNot`: "amplie a casa"); antes o dinheiro ia calado e não sobrava para ampliar.

## Para que lado ampliar (#274, AD-246)
`HomeView.Build.Extend`: um item por lado (`n`, `s`, `l`, `o`; eixo do mundo, y para baixo) com as células de fora encostadas na casa que `Extend` aceitaria (mesma regra, `HomeCommands.ExtendCellRefusal`: lote, frente da porta, tamanho, rua, outro prédio) e, sem nenhuma, o motivo ("a rua está aí"). O modo construção marca as células em verde com a ferramenta Ampliar e lista "Oeste: dá para ampliar (4 células)" / "Sul: a rua está aí"; nada é adivinhado no cliente.

## A casa do motor busca o móvel (#422, AD-360)
`HomeHaulTrip`, dado `Home.haul.choice` (`walkMaxMin`, `idleCoinsPerHour`, `stayMin`, `waitHours`; `"choice": null` desliga): o pedido do plano pronto na loja vem **nas mãos** se cabe nelas e a volta carregada cabe em `walkMaxMin`, **de carro** se a casa tem um no `fleet` e o porta-malas o leva, e só vence a **entrega** se o tempo de quem iria (o salário da hora; sem emprego, `idleCoinsPerHour`) custa mais que a taxa. Quem da casa trabalha na loja leva a peça pequena na volta do turno.
A ida é o corpo no mapa (tarefa `haul-walk`, ou `haul-drive` com o carro): sai pela porta, anda a rota do chão célula a célula até a soleira da loja (a vaga, de carro), usa os verbos do jogador (`fetch`, `load`), volta mais devagar com a carga (`LoadFactor`), `drop`/`unload` no depósito, entra e põe no lugar (`autoplace`). Na chuva, o carro antes da caminhada; ninguém sai com necessidade crítica nem com a refeição da casa caindo na volta. Sem dar para ir agora (a loja fechada na chegada, o turno, a chuva sem carro), espera até `waitHours` e pede a entrega; na loja sem poder levar, pede no balcão. O balão diz "Buscar Tapete na loja".
A peça nova comprada para trocar a quebrada cancela o conserto da velha (`HomePlan.ReplacementOrdered`). Teste: `NpcFetchesFurniture422Tests`. A peça pesada pede ajudante (`liftKg`): [lift-helper](lift-helper.md) (#503).
