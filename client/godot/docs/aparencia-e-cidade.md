# Cliente Godot: aparência pelo estado e a cidade que o motor diz

> Parte do [README](../README.md). Desempenho e medidas: [desempenho](desempenho.md).

## Aparência pelo estado (ADR-0047 etapa 3, AD-171)

Formas geradas por código (sem pacote de assets), a partir da projeção do observável (AD-170):
- **Pessoas (todas, não só a da ficha)**: escala pela altura real (bebê, criança, adulto, idoso), forma por sexo e idade (`Look.body_shape`, AD-340: ombro x quadril, vestido até a canela no medieval, grisalho pela idade, costas curvas e rugas de perto; o mesmo corpo na prévia do criador; captura `--steps "lineup:world"` / `"lineup:preview"`), cabelo pelo sexo, roupa e chapéu do ofício (catálogo `assets.json` ou o nome do ofício; o chapéu achata o cabelo acima da linha em que assenta, pelo contorno dele em cada direção, e faz a sombra do alto da cabeça, #650/AD-417), barriga de gravidez, palidez e esteira de quem está de cama, roupa de luto, postura pela emoção dominante, saco ou jarro da carga nas costas. **Perto** (zoom ≤ 7,5): ferramenta do ofício na mão no trabalho, recipiente levado (forma e cor de `/designs/{id}`) e rosto com expressão. Quem conversa com alvo vira para o outro e uma linha discreta liga os dois; quem conversa leva um balão claro com pontos escuros acima do chapéu, só de perto, como o do pensamento (#642/AD-417). Com o cartão da pessoa (dica do mouse) à vista, a etiqueta do nome dela some.
- **Prédios**: enfeite e placa pela função (`buildingStates`): chaminé, hospedaria com lanterna, fazenda com cerca, ferraria, padaria, mercado com toldo, taverna, pedreira, templo; fechado com tábuas na porta.
- **Lavoura**: canteiro por estágio (sem semear, plantado, crescendo, maduro, colhido, pousio), cor e altura pela cultura, amarelado com sede.
- **Estação e clima**: paleta do chão e das copas (primavera, verão/seca, outono, inverno), estação e temperatura da hora no relógio do topo; chuva, neve e chão pelo tempo do motor (AD-188, abaixo).
- **Paleta e luz (AD-339)**: uma paleta só, de pigmento (`render/palette.gd`: terra, grama, madeira, pedra, telhado, roupa; HSV `s` ≤ 0,55, chão com valor ≤ 0,7), luz por hora e estação (`day_cycle.gd`: exposição 0,64 ao meio-dia → 0,9 à noite, hora dourada mais quente, noite com menos cor, sol mais baixo e frio no inverno) e rótulos com contorno escuro opaco proporcional à fonte. O anel do jogador fica fora do teto. Captura: passo `light:HH[,estação[,clear]]`.
- **Fauna**: na cidade, cada bicho do motor, com o corpo montado pelas medidas do dado (`animal_mesh.gd`, #1427); bandos com o número no mapa-múndi. **Espólio** (saco e trouxa) e **objetos inventados** fora de casa pela forma e material do design.
- **Mapa-múndi (#537, AD-401)**: a vila tem contorno claro, um marco (casinha) e a placa com nome e população no mesmo tamanho de tela a qualquer zoom; a dica do mouse diz quantos estão na rua, o que fazem e a temperatura. Os pontos da multidão (cápsulas em lugares inventados) saíram.
- **LOD em três níveis**: mundo (densidade, bandos, eventos) · cidade (corpos, prédios, lavoura, animais, objetos) · perto (ferramenta, objeto em uso, rosto). Lavoura, fauna, itens, densidade e linhas de conversa são MultiMesh por tipo; peças do corpo têm malha e material compartilhados e não projetam sombra.
- **Chão e água (#450/#451, AD-337)**: o terreno é uma malha só com um vértice por canto de célula (cor = média dos tipos do motor em volta: sem xadrez, troca de tipo em degradê) e ruído coerente no shader; a estação são dois uniformes (`render/terrain_surface.gd`). A água do motor (`Rivers`) vira campo suave contornado por marching squares: uma malha por trecho, diagonal chanfrada, sem água em célula seca fora do chanfro, margem que desce ao leito, gelo com `ground: frozen` (`render/water_renderer.gd`). #537: trecho de até 4 células ligadas é olho-d'água: rente ao chão, sem leito nem mancha, margem de terra molhada e cor de água rasa; some no mapa-múndi. Cores pela paleta única da #452 (AD-339): base `Palette.earthy` no vértice, estação por `Season.ground_affine` e o teto `muted` no shader; água pelo `Palette.muted`.
- **Casas (#540)**: nove formas (`render/house_forms.gd`: palha, chalé, meia-água, enxaimel, quatro águas, mansarda, laje, galpão, duas águas) escolhidas pelo `id`, época, tamanho e andares do motor; a mesma casa tem sempre a mesma forma e as peças entram no lote de antes (nenhum desenho a mais).
- **Céu e horizonte (#540)**: `render/sky_backdrop.gd`, um triângulo na profundidade 0, só onde nada cobriu: nuvens, sol, lua e estrelas pela hora e pelo tempo do motor; abaixo do horizonte, o chão do mapa segue com a cor da borda. A malha do terreno passa 10 unidades da borda para receber sombra.
- **Incursão no céu (#912)**: `incursion_sky.gd` lê `GET /multiverse/incursions` e desenha só pelo número: `sky` abre os cacos
  (`render/rift_sky.gd`), `progress` aproxima o outro planeta e a cidade dele (`rift_city.gd`), `contact` diz onde o chão se solta (`rift_debris.gd`),
  `outcomeKind` escolhe o fim. Sombras baixas: sem cidade, sem trinca fina, sem segunda sombra; "Tremor da câmera" desliga também o clarão.
- **Noite (#540)**: a luz do céu (`day_cycle.NIGHT_AMBIENT`) deixa ler a parede de costas para a lua; os lampiões pintam o chão e a parede deles (`render/lamp_glow.gd`, um draw para a cidade toda, só à noite).
- **Som e música (#540)**: `audio/*.res`, de autoria própria (`tools/make_audio*.gd`, gerados por `scripts/make-audio.sh`). `ambience.gd` mistura vento, chuva, chuva no telhado, riacho, grilos, gente, pássaros, coruja e trovão pelo tempo do motor e pelo que há em volta (`soundscape.gd`, 1×/s); `music.gd` toca três faixas (dia, noite, chuva) com silêncio entre elas, no bus Música das Opções. Relâmpago só com `storm` do motor, no mínimo 9 s entre um e outro.

Delta enxuto (AD-172): num NPC já conhecido, `city: null` = mesma cidade, `appearance` ausente = a anterior, `actionStartedAtTick` ausente = início, alvo e intenção de antes (presente = grupo novo), `observable` ausente = não mudou; `rest`/`food` não reenviados avançam pelo tick do delta (`Store/observable_parse.gd` `advance_processes`). Nomes vêm do escopo (`observable.name`): a paginação periódica de `GET /npcs` saiu; prédio novo chega com a planta no delta (sem reler o retrato da cidade). **Leitura**: prédio que fica na frente do que está sob o mouse, da pessoa selecionada ou do que se segue fica translúcido enquanto cobrir (e o mouse atravessa o translúcido); quem divide uma célula se espalha nela (lugar estável por id) e quem se cruza passa pela direita — o clique pega o corpo onde ele está desenhado. (O quintal em volta de todo prédio e a "cidade inteira = rua" da AD-171 saíram na AD-177: ver abaixo.) Delta: chave ausente e `null` valem o mesmo. Resposta fora do contrato vira uma faixa no topo com o primeiro campo divergente (antes ficava em "Conectando…").

## Cidade que o motor diz (AD-177)

O cliente não inventa chão: fora de rua e de lote, a cidade é o terreno do mapa. **Rua** = cada célula da camada `Roads`
(`Store/city_ground.gd`), desenhada por `Scenes/render/ground_renderer.gd` pela superfície: trilha estreita e irregular de
capim pisado, terra batida, cascalho (pedrinhas), pedra (lajes); largo ocupa a célula e é mais claro; rua principal mais
larga com marco no meio; mais gente (`users`) alarga. **Lote** (`lot` do prédio): quintal só onde vem `croft`, com chão
próprio e cerca de varas, com o portão (dois mourões e a folha aberta para dentro) onde o motor deixa passar (`lot.gates`, #684); `frontPath` vira caminho da porta até a rua; `lot` nulo, listas vazias e
`street` nulo = nada desenhado; casa colada fica colada (a ficha diz "parede-meia"). Duas MultiMesh (ruas, lotes), uma caixa
e um material compartilhados; redesenho só quando muda (próximo quadro). Servidor sem rua no escopo (antes da AD-176):
`Scenes/road_sync.gd` relê a camada pela rota sem estado a cada 30 s e logo depois de um lote apontar uma rua desconhecida,
sem recarregar a cena (com delta de rua, ver AD-181 abaixo, não roda). **Ponto único** para a AD-176 (tipo de acesso, obra de rua) e superfície nova:
`Scenes/render/street_style.gd` (`ACCESS_STYLES`, `WORK_STYLE`, `access_of`, `works_of`); superfície desconhecida cai em
`NEUTRAL`, campo desconhecido fica em `road.extra`. Ficha da rua (`street`, id "x,y"): superfície, quantas pessoas passam,
principal/largo, prédios cuja porta dá ali; ficha do prédio: quintal (tamanho), rua da frente e caminho, parede-meia.

## Rua de verdade e gente andando por ela (AD-181)

**Rua por delta**: o escopo (Cidade e Mundo) manda `livingState.roads` no retrato e `roadUpserts`/`roadRemoved` a cada tick
(`Store/road_book.gd`, aplicado por `Store/scope_delta.gd`); a releitura de 30 s (`road_sync.gd`) só roda com servidor antigo
(sem o campo). Rua que nasce, alarga, muda de superfície ou some faz isso em 0,8 s (`ground_renderer.gd`: só nesses quadros a
malha de ruas é refeita). **Chão**: largura pela faixa de uso (`useBand`), cor e capim na beira pelo pisoteio (`wear`), lajes
faltando e terra à mostra com `condition` < 600; `planned` sem uso não é rua (traço na planta). **Obra** (`work`): trecho já
assentado cresce com o %, pilha de pedra/cascalho baixa, estacas; ficha diz o que vira, %, conserto ou obra nova e quem paga
(e quem trabalha nela, `work.workerIds`); `StreetWorkStarted`/`StreetWorkDone` viram marcador na obra e
entram na linha do tempo. **Acesso** (`lot.access`): viela (corredor escuro), escada encostada, passarela por cima; a ficha diz
como se chega e `none` é alerta. Peças em `Scenes/render/street_pieces.gd`. **Rota**: quem viaja anda célula a célula pela
`npc.route` (`Scenes/route_walk.gd`), chegando no `routeArrivalTick` pelo relógio do mundo (`Scenes/route_clock.gd`: tick do
delta + velocidade do jogo, nunca mais de 1 tick à frente; pausa congela; 200× só chega antes); anda pela direita (desvio só
visual), sai do espalhamento da célula e entra no da chegada; o clique e o F pegam o boneco onde está. Selecionado ou seguido:
a rota restante aparece como linha no chão (`Scenes/render/route_line.gd`). Dev: passos `roads`, `walker`, `heat`.

**Pulo do tempo (#782).** A ~8 h de mundo por segundo, qualquer caminhada cabe num quadro. Quem teria de saltar esmaece onde
estava, fica fora do desenho enquanto o tempo pula e volta aos poucos no lugar que o motor diz (`Scenes/skip_veil.gd`, um por
pessoa e só enquanto ela some ou volta); quem não sai do lugar segue à vista. `gameplay-reel.sh --only pular` conta `teleportes`: 0.

## O que o motor já mandava e agora aparece (AD-188)

- **Tempo do dia** (`climate.weather` do escopo; no Mundo, a região de centro mais perto da câmera pela camada `Climate`):
  chuva, neve e granizo caindo (`Scenes/render/weather_renderer.gd`: duas GPUParticles3D com teto fixo, quantidade pela
  `intensity`, inclinadas pelo `windMs`, do tamanho da vista em qualquer zoom, #540; nada chove dentro da casa aberta); sol pelo `sunriseHour`/`sunsetHour`
  (sem tempo, 5 h–19 h); céu encoberto com chuva/tempestade; luz mais quente/fria nas ondas de calor/frio; indicador no topo
  (estado, sensação, vento, chão, seca, ondas, geada; dica com mínima, máxima, chuva do dia, sol e dias perdidos no campo).
  Neve no chão só com `ground: snow`/`snowCm` (o "abaixo de 0 °C neva" do cliente saiu); lama, molhado, congelado e geada no
  terreno, quintal e caminho; **cada rua pelo `ground`/`snowCm` da própria célula** (lama e lamaçal com poças; cascalho e pedra
  só molham porque o motor diz). Ponto único: `Scenes/render/weather_look.gd`. Folha caindo: o motor não diz, não é desenhada.
- **Rota** (AD-185): saída pela `routeDepartedTick`; quem entra no escopo no meio da viagem já aparece no ponto da rota;
  `routeOver` sobe o boneco ao telhado do prédio da célula (o trecho entre o chão e a célula alta é a escada).
- **Acesso do lote**: `accessCells` (laje na altura do vizinho `accessViaBuildingId`, escada subindo até ela, corredor da viela
  ou caminho) e `accessState` (chão pisado, caminho claro, ou só traço e estacas da reserva); ficha com o vizinho como link.
- **Motivos e pessoas**: `involved.motive` no aviso, na linha do tempo e na ficha do evento (nunca em `recordOnly`); fundador
  na ficha da cidade (`state.founderId/founderName`, link); `motives` do `/npcs/{id}/brain` (xará, procurar companhia com
  quem ou "vai ao largo", criança acolhida); tracejado da pessoa selecionada até o alvo (`intentTarget` "tipo:id" ou `actionTarget`).
- **Prédio**: parede, telhado e inclinação pela função (`buildingStates`); à noite acendem 2 janelas por morador (casa) ou
  trabalhador (oficina), vazio fica escuro. Obra de rua: ficha com o nº e os links de quem trabalha (`work.workerIds`).
- **Animais** deslizam da célula de antes à nova em 0,9 s, virados para onde andam; salto de mais de 3 células vai direto.

