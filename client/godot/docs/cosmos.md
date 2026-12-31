# Cliente Godot: a visão do cosmos (#689)

> Parte do [README](../README.md). Decisão: [ADR-0074](../../../docs/adr/ADR-0074-visao-continua-do-cosmos.md).

Do mapa, continue afastando a câmera (ou **Espaço ▲** na barra, que aparece depois da primeira vez): planeta, sistema, estrelas
vizinhas, galáxia, multiverso. A subida começa no zoom em que o mapa está e a volta termina nele. Sem as rotas do cosmos no servidor, o zoom só para no fim.

| Ação | Como |
| --- | --- |
| Aproximar e afastar | roda, + −, pinça, dois dedos, gatilhos do controle; da escala do sistema para cima, para dentro vai ao que está sob o ponteiro |
| Girar | arrastar, WASD, setas ou direcional do controle |
| Ver os dados e viajar | clique num corpo, estrela, universo ou luz de cidade |
| Ir a uma escala | botões à direita; LB e RB |
| Voltar | Esc, Backspace ou B (antes fecham o que está aberto por cima), Home; o botão "Voltar para …"; o nome na borda da tela |
| Ir ao lugar de um acontecimento | clique nele, ou N |

**O zoom (#1376, `zoom_feel.gd`).** Um clique muda a altura em 1,18 vez em toda escala, do mapa ao multiverso; girar depressa acelera até 2,5 vezes. Na beira de uma escala a câmera para e pede mais um pouco, e um gesto só nunca passa de uma. Sensibilidade em Opções > Controles.
O foco só vira o que está sob o ponteiro quando a descida passa pela escala da troca (sistema, estrelas): em nenhum quadro aproximar afasta. Entre universos a troca só parte do topo; mais abaixo, clique na bolha. "Altura da vista" é a de verdade (`model.real_height`), sem a compressão das órbitas.
**Só quem observa chega aqui hoje.** Com um personagem conduzido a vista não abre; o acesso, o pouso e a descoberta são a #1377. Já está preparado: a volta é a `cosmos_host.stands_on()` (hoje, sempre o planeta do mapa), com a casa em outro corpo como segundo botão, e a ficha de quem conduz é uma lista do que se pode dizer (`cosmos_naked_eye.gd`: nome, cor, brilho, tamanho no céu).

## O que alimenta a tela

| Rota | Vira |
| --- | --- |
| `/cosmos/universe`, `/cosmos/systems` | galáxia (braços, passo, bojo), estrelas com a cor da temperatura |
| `/cosmos/systems/{id}` | corpos na posição de agora (Kepler com precessão), eixo, ar, anéis, cinturões, disco do buraco negro |
| `/planet/{id}/surface` | relevo, mar, neve, deserto e mata do planeta |
| `/planet/{id}/weather` | nuvens e vento (int16, cm/s); as 8 tempestades mais importantes: furacão (com olho), tempestade tropical, depressão e ciclone (frente), cada um com o seu desenho |
| `/cosmos/events` | erupção na estrela do aviso à chegada, depois aurora até a latitude dita; meteoros a partir do radiante; choque com cratera ou explosão no ar; supernova no lugar dela, no céu e entre as estrelas; os outros, na ficha |
| `/cosmos/voyages` | a luz de uma nave a caminho: a olho nu, só o rumo; medida por um observatório, a distância, a hora e o trajeto |
| `/admin/cosmos/voyages` | só com o token de administrador e o painel aberto: a viagem inteira e as ordens |
| `/multiverse/universes`, `/multiverse/incursions` | bolhas e linhas; o outro planeta no céu e o ponto de contato |
| estado do mapa | luzes à noite: as cidades do mundo, no lugar e no tamanho delas |

`/planet/*` é pedido pelo id do planeta do mundo e, se o servidor não o conhece, por `home`. `home.lat`/`home.lon` dizem onde o mapa fica; sem
eles, 40° N. Aberta, a vista relê tempo, acontecimentos, universos e incursões a cada 30 s. Só um "não tenho" (400, 404, 410) vira ausência; falha ou
20 s sem resposta valem outra tentativa. As respostas gravadas do motor estão em `tests/fixtures/` e `test_cosmos_contract.gd` as lê.

Só a primeira é obrigatória (com o sistema da casa); cada uma que falta tira só a parte dela. Dado ruim sai com um aviso no log (rota e campo). Sem `/planet/*`, um mundo com água líquida possível (ar e temperatura do motor) ganha mares e nuvens sorteados pela
semente dele (`cosmos_terrain.gd`), e a ficha diz "Superfície: ilustrativa". As cores do chão saem do que o corpo é (densidade, frio, ar), por regra única em `cosmos_tones.gd`.

`seed` vem em texto (64 bits) ou número. `isCurrent` diz qual universo é o aberto; `cosmosId` diz de que céu ele é: ramos do mesmo céu têm a
mesma galáxia, os outros têm a do `cosmosId` deles.

**A passagem.** A vista nasce com a luz, a exposição e a névoa que o mapa tem naquela hora (`cosmos_host.gd`, `cosmos_tone.gd`); a névoa
sai logo no começo da subida. O planeta continua a terra do mapa (`cosmos_land.gd`, `country.gdshaderinc`): a cor, o ruído e a estação do
terreno do jogo, árvores do mesmo tamanho, os rios saindo por onde cruzam a borda, estradas, lavoura conforme a população, matas e colinas.
Em volta da borda as árvores do jogo seguem em 3D e rareiam (`cosmos_fringe.gd`, até 4 mil, só enquanto a passagem se vê). Uma foto do mapa
e dessa faixa (`cosmos_ground.gd`) fica no chão quando o 3D sai. A câmera de cima recua com a vista (`camera_rig.gd`, `iso_back`), para o
pé da tela não ser cortado. O som da cidade, música inclusive, some no mesmo trecho, pausa enquanto o mapa está coberto e volta de onde parou.
**Entrada para outras telas.** `app.cosmos.universe_chosen(id)` avisa o universo escolhido no Multiverso; `app.cosmos.back_to_multiverse()` leva até lá.

**Nomes** (`cosmos_names.gd`). O do servidor manda. Onde ele só tem código: o nome do mundo salvo, "Lua", "Estrela do mundo", "Buraco negro
central" ou um nome próprio tirado da semente (mesma semente, mesmo nome).

**Tamanhos.** Entre o planeta e o sistema quase tudo é vazio: o corpo em foco e as luas dele são desenhados maiores que a escala. A ficha diz
o tamanho de verdade. Da galáxia ao multiverso, a galáxia em volume dá lugar ao disco dentro da bolha no mesmo plano e tamanho.

**Uma nave a caminho (#1181).** Clique: a câmera enquadra a nave e o mundo e desce com ela até o ponto do mapa em que ela cai (a roda solta a altura, qualquer
viagem solta a nave); perto de uma vila, ela já aparece montada (#1087), com a queda no meio da tela. Cheio = percorrido, tracejado = previsto, ponto forte = algo aconteceu; a chama aponta para onde o motor joga. Só a escolhida e a apontada mostram o trajeto inteiro; o das outras é curto e some perto do planeta. Nave atrás de um corpo, ou longe demais para brilhar, não tem nome. O botão **Viagens (admin)** mostra o
que ninguém do mundo sabe e dá as ordens, com a chance de chegar antes e depois. A posição entre leituras é a conta do motor; nada é sorteado. A opção *Reduzir clarões* tira
o anel e o tremeluzir. Sem nave, a camada não existe. A queda vista do chão: [ceu-visto-do-chao.md](ceu-visto-do-chao.md).

## Peças (`Scenes/cosmos/`)

| Arquivo | Papel |
| --- | --- |
| `cosmos_gate.gd` | a única peça viva na cidade: escuta o fim do zoom, pergunta ao servidor, abre e fecha |
| `cosmos_view.gd`, `cosmos_host.gd`, `cosmos_tone.gd` | a vista, a cola com o jogo (relógio, mapa, cidades, som) e a cor do mapa na vista |
| `cosmos_scale.gd`, `cosmos_camera.gd` | a escada de escalas e a câmera; viagem entre corpos |
| `cosmos_data.gd`, `cosmos_read.gd`, `cosmos_model.gd`, `cosmos_math.gd` | pedir, validar, pôr no lugar |
| `cosmos_quality.gd`, `cosmos_sharpness.gd` | os três níveis de detalhe; a vista usa os pixels da janela de verdade e baixa a escala se a placa passar de 9 ms |
| `cosmos_warm.gd`, `cosmos_bake.gd` | na tela de entrada, compilar um shader por quadro; assar céu, disco e nebulosas em faixas. Shader novo entra na lista de `cosmos_warm.gd` (um teste cobra) |
| `cosmos_ground.gd`, `cosmos_land.gd`, `cosmos_fringe.gd` | a passagem do mapa ao chão do planeta: costura e foto, a terra em volta, as árvores além da borda |
| `cosmos_names.gd` | os nomes |
| `cosmos_terrain.gd`, `cosmos_tones.gd` | relevo sorteado enquanto falta a rota; cores do chão |
| `cosmos_bodies.gd`, `_orbits`, `_heavens`, `_multiverse`, `_lights` | as camadas do desenho; shaders em `shaders/cosmos/` |
| `cosmos_voyage.gd`, `cosmos_craft.gd`, `cosmos_orders.gd` | a nave a caminho: ler e pôr em palavras, desenhar, mandar |
| `cosmos_hud.gd`, `cosmos_card.gd`, `cosmos_sound.gd` | título, caminho, volta, escada, rótulos, cartão e um som por escala |

## Memória e custo
Teto declarado de 48 MiB para todas as texturas (`Textures.CEILING`): no máximo dois planetas com relevo (1024 × 512), o céu, a galáxia,
as nebulosas, o ruído e o mapa pintado. Fechar a vista solta tudo; os testes conferem o pior caso e a soltura.

Script por quadro (mediana, headless): 0,3 a 0,7 ms conforme a escala; 63 nós com a vista aberta; no pior quadro medido, 22 desenhos
(Sistema Solar inteiro; 25 no meio da viagem). O teste trava 5 mil estrelas abaixo de 6 ms. O custo de verdade é de pixel: meça em placa.

Se pesar: **Opções > Gráficos > Detalhe do espaço** (Leve, Média, Alta) muda na hora a resolução da vista, as oitavas do relevo, os passos do
ar e do buraco negro e o número de nebulosas e estrelas de enfeite. No render por software, Média custa ~60% e Leve ~40% da Alta.

## Capturas e medida
Passo `cosmos:<lugar>[,yaw=graus][,pitch=graus][,nivel=N][,hora=H][,nitidez=E]` (`nitidez` prende a escala da imagem); lugares: `regiao`, `planeta`, `noite`, `sistema`, `cinturao`,
`cometa`, `lua`, `rochoso`, `estrela`, `gigante`, `aneis`, `buraco`, `estrelas`, `galaxia`, `multiverso`, `casa` (volta e fecha), `volta` (pelo botão), `roda` (`cliques=N,x=,y=`), `nave` (segue a que vem; `anos=0.02` usa a do exemplo, `luz=1` como quem joga a vê) e `viagem` (sobe e volta
medindo cada quadro). Um lugar que o mundo não tem é erro no log, e a câmera não se mexe. Sem a rota, os passos usam o exemplo do contrato. FPS por escala, em placa de verdade:

```bash
bash scripts/godot-dev.sh --path client/godot --resolution 1600x900 -- --steps "wait:3;cosmos:planeta;perf:5,planeta;cosmos:sistema;perf:5,sistema;cosmos:buraco;perf:5,buraco;cosmos:galaxia;perf:5,galaxia;cosmos:multiverso;perf:5,multiverso;cosmos:viagem;quit"
```

E a vila, antes e depois (nada do cosmos existe nela): `--steps "wait:2;stress:500;quit"`.
