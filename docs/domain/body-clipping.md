# Corpo que não atravessa (#589, #538)

O corpo desenhado (NPC e jogador) não entra no chão, no móvel nem na parede. A regra vale para todo corpo, pelo dado: a pose se
ancora na peça **medida** (a malha desenhada), não em altura solta. Decisão: AD-398.

## Detector (só em teste)

- `client/godot/Scenes/clip_probe.gd`: amostra a malha do corpo (vértices e pontos nas arestas) e confere o chão sob cada ponto e
  a caixa de cada parte do móvel (no giro dela) e da parede. Contato não é penetração: até **2 cm** no duro (metade da espessura
  numa peça fina, ex.: o vidro do box); o macio (`kind` `fabric`/`leaf`: assento, colchão, folhagem) cede até **5 cm**. A água
  (`liquid`) não é sólida.
- `clip_watch.gd` + passo `clipwatch:S[,rótulo[,pasta]]` do `--steps`: confere todo corpo de perto a cada quadro, imprime os casos
  e captura o 1º quadro de cada um (na casa aberta, também os moradores que o mundo desenha no modo jogador). O jogo normal não o chama.
  Também acusa o corpo **sentado no ar** (`rest_gap`, #600): mais de 5 cm entre quem senta ou deita e o topo da peça sob o quadril.
- Testes headless em `tests/test_no_clipping.gd` (falham na `main` antes do #589):
  - toda pose do catálogo × a peça em que ela se ancora × 4 corpos (adulto, adulta, idoso, criança);
  - andar e gestos na rua (nada abaixo do chão);
  - rampa, degrau e soleira (o pé de apoio a ≤ 2 cm do chão, nada dentro dele);
  - o jogador andando 2 s contra mesa, escrivaninha e cama (de frente, de lado, na diagonal, andando e correndo);
  - cama própria, cama de doente, caído, ajoelhado, vomitando e as posturas da emoção, com e sem rig.
- `test_no_clipping.gd::test_every_combat_reaction_keeps_the_shin_above_the_ground` (#612): esquiva, bloqueio, tranco e recuo,
  parado, andando e chegando. O caso do detector guarda o estado do corpo no pior quadro (pose, uso, gesto, reação, rig, passada).
- `tests/test_head_above_ground.gd` (#612): dormir na rua, levantar andando e cair, com cada cabelo, chapéu e os genes do motor
  (cabelo volumoso, porte largo), em 4 corpos, com e sem rig.
- `tests/test_camera_rig.gd::test_first_person_draws_no_part_of_the_own_head`.

## Ancoragem pela peça medida

- `use_anchor.gd` mede as partes desenhadas perto do lugar do uso (`interior_view.anchor_boxes`, no referencial do uso:
  +z para a peça, metros). O ator guarda em `use_boxes`; o jogador recebe o mesmo no uso (`app._anchor_player`).
- **Sentar** (`UseMotion._sit`): a pelve no topo medido do assento (o que cobre 25% do quadril, `SEAT_COVER`: a almofada solta não; o macio afunda `SINK_M`); o quadril avança o que falta para o
  joelho passar da borda; as costas ficam fora do encosto (`_clear_back`). A sola fica no chão (#592): a perna
  adulta tem a proporção real (coxa + canela = metade da altura) e, se o assento é alto para ela, o quadril vem para a beira e a coxa
  desce até o pé pousar (`_perch`). A criança pequena fica com o pé pendurado.
- **Deitar** (`bed_rest.gd`, #1249): quadril, ombros (até 2 cm), nuca, coxa, pé e mão (até 3) encostam no que está sob cada um. O
  tronco fica no plano do colchão (até 8 graus) e quem dobra é o pescoço, até uns 25: na cabeça grande o travesseiro cede até 10 cm.
  O corpo escorrega para os pés se os ombros caem num vão ou a cabeceira empurra. Na cama, sem chapéu e com o cabelo recolhido. A
  cama própria e a de doente são medidas igual (`UseAnchor.measure_own`; a coberta por cima do corpo não é onde ele deita).
- **Caído** (`_rest_on_floor`): o tronco girado encosta no piso pela malha; a nuca e o cabelo (maiores que as costas na criança)
  giram o mínimo no pescoço até pousar; de lado, a roda da saia assenta no apoio do tronco. **Dormir no chão** (#612): a mesma
  regra da cabeça (`UseMotion.rest_head`) e do tronco, guardada por ator até mudar a forma (`npc_actor.lying_rest`). **Ajoelhado**: o pé que gira ao ajoelhar sobe o que a malha do sapato pede já na transição.
- **Banheira** (`_tub_fit`): dobra os joelhos e escorrega ao comprido até pés, canela, costas e nuca caberem nas paredes.
- **Em pé** (`_settle`, `_clear_back`, `_clear_sides`): recua da frente da peça, avança do que fica atrás (o vidro do box) e dá um
  passo de lado (`side_x` do rig, medido no braço de cima já no passo; no máximo `SIDE_MAX`) se o braço chegaria à parede do lado.
  A pose com `step_past` (o interruptor do abajur) dá o passo até a cabeça sair de trás da cúpula (`_step_past`); quem passa por baixo
  (a criança) não se mexe.
- **Agachar andando** (`NpcRig.crouch_floor`): o gesto e a esquiva do jogador (#612) agacham raso no meio do passo: o quadril não
  desce abaixo do que a passada admite (a canela do pé de trás ia até 4,3 cm dentro do chão).
- **Alcance** (`NpcRig._reach_lean`): quem recuou da peça (ou está sentado à mesa) e não alcança o alvo dobra o quadril até a mão
  chegar, sem tronco, cabeça ou o braço no caminho entrarem na peça; o quadril vai para trás o que a barriga entraria na borda.
- **Mãos** (`_hand`): a mão encosta na superfície (não entra), paira sobre o tampo duro e para onde o braço encontra a peça.
  No rig (`_forearm_over`), o cotovelo abre para o lado ou vem à frente e, se preciso, a mão sobe até braço e antebraço (com o raio
  da malha) passarem por cima do fogão. O encaixe do quadro anterior é tentado primeiro (custo: 1–2 contas por braço).
- **Saia**: a barra cai até o apoio (chão, assento, degrau sob a roda) e fecha onde há parede do lado.

## Chão

- O piso da casa é desenhado no plano em que o corpo pisa (`InteriorView.FLOOR_TOP`, #592); estava 6 cm acima e comia as solas.
- Quando o rig (o corpo de perto) liga ou desliga, o desenho do outro esqueleto não fica até o LOD da pose (#564) posar de novo:
  a pelve baixa do rig sobre as pernas simples enfiava a coxa no chão por alguns quadros (`npc_actor._sync_rig`).
- Com `ground_probe` (o chão medido), o corpo vai na altura média do chão entre os pés, o pé acha o mais alto do calcanhar à ponta,
  no balanço já vai na altura de onde vai pisar, e o quadril desce o que o pé de apoio mais baixo pede (`npc_actor._on_ground`,
  `foot_ground`; `npc_rig`). Sem a sonda e no ar (`in_air`: voo, telhado, salto) vale a altura do motor.
- O chão desenhado é `WorldView.ground_at` (o triângulo do terreno, `TerrainRenderer.height_at`) nas células com relevo (`relief`) sob o centro ou os pés;
  fora delas vale o plano. É a sonda de todo boneco do jogo (`NpcRenderer.ground_probe`/`ground_zone`, #611), o chão do detector e o
  dos objetos soltos e dos bichos (o pequeno nada). No rig cada pé acha o chão do seu lado (`foot_ground(ahead, across)`) e, parado, o quadril
  desce até o pé mais baixo; sem o rig o corpo fica no mais alto do chão sob ele, e deitado, onde a malha encosta (`_resting_points`).
- **A margem desce dentro da célula com água** (#611, AD-426; `terrain_surface.gd`), nunca na terra: rua, lote, prédio e grama ficam no
  plano, sem degrau. Só a quina de terra que o rio corta na diagonal baixa (`QUOIN`), e volta ao plano com rua, lote ou prédio nela
  (`fit_shore`). A trilha, o quintal e o caminho da porta na água são um vau: ali não se desenha chão.
- Em pausa o corpo também assenta (uma vez por posição); quem sai da margem volta ao plano da rota; quem dorme na rua encosta no chão, de costas retas.
- Na margem o detector confere o chão sob **todo** ponto do corpo e mede o vão de quem flutua (`na_margem`, `flutuando` = mais de 2 cm,
  `vao_max_cm`); o passo `bank:x,y` põe gente andando, parada e dormindo ali. Testes: `tests/test_river_bank_611.gd`.

## Jogador (#538)

- **Móvel barra o corpo**: `interior_view.furniture_near` dá a planta de cada peça do andar entre o tornozelo e o alto do corpo
  (o tapete se pisa; a prateleira alta passa por cima). `PlayerBody.steer` tira do rumo a parte que entra no móvel a menos de
  `FURNITURE_RADIUS` (0,24 m) + o passo de `STEER_LEAD` (0,15 s): desliza pela borda; de frente, para. É o rumo que vai ao motor,
  então o corpo de lá também não entra (sem puxão de reconciliação). Quem já está dentro da planta (levantou da cadeira) sai livre.
- **1ª pessoa sem a própria cabeça**: a cabeça (pele, cabelo, chapéu, rosto, barba) vai para `OWN_HEAD_LAYER` (1 << 19), que só a
  câmera da 1ª pessoa não vê; a sombra fica. Peça refeita depois (chapéu novo) também. O olho fica na face (`HEAD_FRONT_M`), não
  no centro da cabeça, e o plano perto é de um olho (0,05 m): a mesa colada não some.
- **Olho fora da parede** (#598, AD-409): o corpo anda pelas regras do motor (parede = aresta da célula; o painel ocupa a borda de
  dentro dela), então rente à parede a cabeça chega ao painel. `CameraRig.clear_of_walls` mantém o olho a `EYE_CLEAR_M` (0,18 m) de
  todo painel do prédio em que ele ou a cabeça está, saindo para o lado do cômodo; por fora vale `push_out`. A conta usa o olho
  desenhado (`view_target`, a mola), não o corpo: num pulo do corpo a mola atrasada passaria pela parede. O verificador
  `Scenes/dev/camera_wall_probe.gd` conta, por quadro, o plano perto dentro de parede, verga ou prédio (`camera_na_parede` no reel).
  Com o olho no corpo a casa não esmaece parede nem móvel perto dele (`InteriorStage.eye_in_body`): a parede encostada é opaca.
- **3ª pessoa fora do prédio** (#641, #655, AD-419): a câmera desliza rente ao prédio (`slide`) e para antes dele (`reach`, `blend_reach`); sem espaço atrás do corpo, gira para o lado aberto (`_side_goal`), e nunca desce ao chão. A peça que tapa o corpo some com o que está preso nela (janela acesa, placa, ferida; `building_renderer._plan_cut`); o poste de lampião, da rua, fica.
- **Ferramenta** (#673, AD-424; `render/swing_room.gd`, `tests/test_swing_room.gd`): quem trabalha junto de cerca, parede, poste ou enfeite de fachada vira
  para onde o golpe inteiro cabe, senão dá um passo na célula do motor, senão golpeia curto; vira antes de levantar a ferramenta. O alcance é medido da peça desenhada; a conta é na chegada e na troca de ação, não por quadro. Com o rumo dado (#678, `test_tool_room.gd`; 1ª pessoa, bigorna, balcão): golpe inteiro, curto ou de lado, pelo que cabe; no canto, um passo de lado.

## Custo

Tudo é por corpo em uso ou por corpo andando com sonda: nada por NPC da cidade. Na rua plana (`NpcActor.ground_flat`: sem sonda e
rota sem desnível) o rig pula as consultas extras de chão do pé e da barra, e a saia só se assenta em quem a veste; em pé e andando
no plano a saia solta não é recalculada nem reescrita no nó (#612), e a sonda e o uso são guardados na troca: a pose da multidão custa
o de antes. Medida em `client-stress.sh --compare` (praça, Vila, Cidade, casa, stress) e no PR do #589.
