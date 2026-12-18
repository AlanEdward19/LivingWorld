# Corpo que não atravessa (#589, #538)

O corpo desenhado (NPC e jogador) não entra no chão, no móvel nem na parede. A regra vale para todo corpo, pelo dado: a pose se
ancora na peça **medida** (a malha desenhada), não em altura solta. Decisão: AD-398.

## Detector (só em teste)

- `client/godot/Scenes/clip_probe.gd`: amostra a malha do corpo (vértices e pontos nas arestas) e confere o chão sob cada ponto e
  a caixa de cada parte do móvel (no giro dela) e da parede. Contato não é penetração: até **2 cm** no duro (metade da espessura
  numa peça fina, ex.: o vidro do box); o macio (`kind` `fabric`/`leaf`: assento, colchão, folhagem) cede até **5 cm**. A água
  (`liquid`) não é sólida.
- `clip_watch.gd` + passo `clipwatch:S[,rótulo[,pasta]]` do `--steps`: confere todo corpo de perto a cada quadro, imprime os casos
  e captura o 1º quadro de cada um (na casa aberta, também os moradores que o mundo desenha no modo jogador). O jogo normal
  nunca chama o detector.
- Testes headless em `tests/test_no_clipping.gd` (falham na `main` antes do #589):
  - toda pose do catálogo × a peça em que ela se ancora × 4 corpos (adulto, adulta, idoso, criança);
  - andar e gestos na rua (nada abaixo do chão);
  - rampa, degrau e soleira (o pé de apoio a ≤ 2 cm do chão, nada dentro dele);
  - o jogador andando 2 s contra mesa, escrivaninha e cama (de frente, de lado, na diagonal, andando e correndo);
  - cama própria, cama de doente, caído, ajoelhado, vomitando e as posturas da emoção, com e sem rig.
- `tests/test_camera_rig.gd::test_first_person_draws_no_part_of_the_own_head`.

## Ancoragem pela peça medida

- `use_anchor.gd` mede as partes desenhadas perto do lugar do uso (`interior_view.anchor_boxes`, no referencial do uso:
  +z para a peça, metros). O ator guarda em `use_boxes`; o jogador recebe o mesmo no uso (`app._anchor_player`).
- **Sentar** (`UseMotion._sit`): a pelve no topo medido do assento (o macio afunda `SINK_M`); o quadril avança o que falta para o
  joelho passar da borda; as costas ficam fora do encosto (`_clear_back`). A canela pende: a perna do boneco é curta para móvel de
  altura real (o pé só toca o chão onde alcança).
- **Deitar** (`lie`): o eixo do corpo no colchão medido, o travesseiro inclina a cabeça, a cabeceira empurra o corpo. A cama
  própria do NPC e a de doente são medidas do mesmo jeito (`UseAnchor.measure_own`; colchão e travesseiro são tecido, a coberta
  por cima do corpo não é onde ele deita).
- **Caído** (`_rest_on_floor`): o tronco girado encosta no piso pela malha; a nuca e o cabelo (maiores que as costas na criança)
  giram o mínimo no pescoço até pousar. **Ajoelhado**: o pé que gira ao ajoelhar sobe o que a malha do sapato pede já na transição.
- **Banheira** (`_tub_fit`): dobra os joelhos e escorrega ao comprido até pés, canela, costas e nuca caberem nas paredes.
- **Em pé** (`_settle`, `_clear_back`, `_clear_sides`): recua da frente da peça, avança do que fica atrás (o vidro do box) e dá um
  passo de lado (`side_x` do rig) se o braço erguido chegaria à parede do lado.
- **Mãos** (`_hand`): a mão encosta na superfície (não entra), paira sobre o tampo duro e para onde o braço encontra a peça.
  No rig (`_forearm_over`), o cotovelo abre para o lado ou vem à frente e, se preciso, a mão sobe até braço e antebraço (com o raio
  da malha) passarem por cima do fogão. O encaixe do quadro anterior é tentado primeiro (custo: 1–2 contas por braço).
- **Saia**: a barra cai até o apoio (chão, assento, degrau sob a roda) e fecha onde há parede do lado.

## Chão

- Quando o rig (o corpo de perto) liga ou desliga, o desenho do outro esqueleto não fica até o LOD da pose (#564) posar de novo:
  a pelve baixa do rig sobre as pernas simples enfiava a coxa no chão por alguns quadros (`npc_actor._sync_rig`).

- Com `ground_probe` (o chão medido), o corpo vai na altura média do chão entre os pés, o pé acha o mais alto do calcanhar à ponta,
  no balanço já vai na altura de onde vai pisar, e o quadril desce o que o pé de apoio mais baixo pede (`npc_actor._on_ground`,
  `foot_ground`; `npc_rig`). Sem a sonda vale a altura da rota do motor (o telhado na rota "por cima").

## Jogador (#538)

- **Móvel barra o corpo**: `interior_view.furniture_near` dá a planta de cada peça do andar entre o tornozelo e o alto do corpo
  (o tapete se pisa; a prateleira alta passa por cima). `PlayerBody.steer` tira do rumo a parte que entra no móvel a menos de
  `FURNITURE_RADIUS` (0,24 m) + o passo de `STEER_LEAD` (0,15 s): desliza pela borda; de frente, para. É o rumo que vai ao motor,
  então o corpo de lá também não entra (sem puxão de reconciliação). Quem já está dentro da planta (levantou da cadeira) sai livre.
- **1ª pessoa sem a própria cabeça**: a cabeça (pele, cabelo, chapéu, rosto, barba) vai para `OWN_HEAD_LAYER` (1 << 19), que só a
  câmera da 1ª pessoa não vê; a sombra fica. Peça refeita depois (chapéu novo) também. O olho fica na face (`HEAD_FRONT_M`), não
  no centro da cabeça, e o plano perto é de um olho (0,05 m): a mesa colada não some.

## Custo

Tudo é por corpo em uso ou por corpo andando com sonda: nada por NPC da cidade. Na rua plana (`NpcActor.ground_flat`: sem sonda e
rota sem desnível) o rig pula as consultas extras de chão do pé e da barra, e a saia só se assenta em quem a veste: a pose da
multidão custa o de antes. Medida em `client-stress.sh --compare` (praça, Vila, Cidade, casa, stress) e no PR do #589.

## Limites conhecidos

- O terreno do mundo é plano fora das margens de rio; a sonda de chão não está ligada ao terreno da cidade (só a rota do motor e os
  testes). Ligar a sonda ao relevo é trabalho à parte se o relevo crescer.
- A perna curta do boneco não alcança o chão sentada em cadeira de altura real (o pé pende; não atravessa): #592.
