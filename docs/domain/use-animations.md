# Animação de cada uso da casa (#315)

Cada uso de móvel do catálogo da casa (`scenarios/catalog/home-life.json`, `home-build.json`) tem a animação própria do corpo,
alinhada à peça. Nada é decidido no cliente: o motor diz o uso (`usingObject`/`usingUse` do ocupante, ou a tarefa `use` do
corpo do jogador), o catálogo diz a pose e o lugar, o cliente desenha. Decisão: AD-268 ([decisions-log](../decisions-log.md)).

## Do dado ao corpo

- **Pose** (`uses[].pose`): o nome da animação. Pose nova leva `poseFallback` (uma pose base que o cliente antigo conhece); o
  motor manda `pose ?? poseFallback` e o `HomeLifeLoader` recusa pose desconhecida sem fallback.
- **Lugar** (`uses[].slot`, metros no referencial da peça) e **giro** (`facing`): o motor põe o corpo do jogador ali; o
  cliente põe o NPC no mesmo ponto (metros → unidades da grade, preso dentro da pegada, a mesma conta do motor).
- **Vocabulário** (`client/godot/Scenes/use_motion.gd`, `MOTIONS`): cada nome vira uma base — em pé, sentado (`SEAT_M` 0,45 m),
  deitado, na banheira, ajoelhado — mais o quanto recosta ou inclina, se dorme, e as mãos do uso.
- Só transformações dos nós do boneco: nada de material ou shader, para o estilo de arte (cel shading, #327) trocar sem tocar aqui.

| Pose | Usos | O corpo |
|---|---|---|
| `sit`, `dine`, `sit-talk` | cadeira, pufe, mesa, conversa sentada | sentado; mãos nas coxas / garfo do prato à boca / gesticula |
| `lounge`, `watch` | sofá, poltrona, TV | recostado, mãos largadas; TV em pé com mãos na cintura |
| `doze` | dormir no sofá (#314) | sentado, cabeça caída, olhos fechados, "z" |
| `sleep`, `cuddle` | cama | deitado no colchão; abraçados acordados |
| `cook`, `dishes`, `wash`, `drink` | fogão, pia | inclinado sobre a peça; mexe a panela, esfrega, leva o copo |
| `fridge`, `read`, `switch` | geladeira, estante, luminária | abre e pega; livro e página; aperta o interruptor |
| `type`, `toilet` | computador, vaso | sentado; digita no teclado / cotovelos nos joelhos |
| `shower`, `bathe` | chuveiro, banheira | esfrega o cabelo; recostado dentro da banheira, joelhos para cima |
| `fallen`, `kneel` | desmaio e quem acode (#320) | caído no chão onde estava; ajoelhado ao lado, de frente para ele |
| `dress`, `vomit` | guarda-roupa, vaso (#316, #322) | em pé puxando a peça por cima; de joelhos diante do vaso (lugar e giro do dado), debruçado |
| `tidy`, `water` | cama, planta (#297) | debruçado esticando e alisando o lençol; o regador inclinado sobre o vaso, a outra mão na cintura |
| `retch` | vomitando longe do vaso (#322, `body`) | em pé onde parou, joelhos dobrados, curvado, mãos nos joelhos, cabeça dando trancos |
| `repair` | consertar a peça quebrada (#427, dado `Repair.use`) | de joelhos diante da peça, curvado; a esquerda segura, a direita gira a ferramenta em vaivém |
| `backache` | gestante parada com dor nas costas (#323, `body`, dado `Pregnancy.pose`) | em pé, tronco para trás, as duas mãos na lombar, balanço lento |

## Mãos e pernas

- De perto (dentro da casa o corpo é sempre o de perto, `set_detail(true)`) o IK do rig (`npc_rig.gd`) leva a mão ao alvo do
  uso (`UseMotion._hand` → `_aim`) e, sentado ou ajoelhado, o tornozelo ao lugar pedido (`seat(foot_y, foot_z, toe)`); o joelho
  dobra sozinho. Longe (sem rig) o braço e a perna inteiros apontam para o alvo.
- Os alvos são pontos da peça em metros (`_at`): a altura da bancada, do teclado, da mesa. As mãos entram em ~0,4 s
  (`BLEND_RATE`) e a pose base mistura em 0,28 s: chegar, sentar e levantar sem estalo.

## Chegar, deitar a dois, cochilar

- O NPC chega ao lugar do uso **andando** (`glide_to`, 0,5 s) e só então vira para o giro da peça (`rest_yaw`); ao sair do uso
  levanta misturando a pose.
- Cama de casal: cada um no seu lado (`BED_SIDE_M` 0,27 m do meio), **o de menor id à esquerda**; o lugar de dormir é o do uso do
  catálogo mesmo quando o motor não manda o uso (`_catalog_use_by_action`): a cabeça no travesseiro, o corpo sobre o colchão
  (`lie_lift` pela altura do colchão, `FurnitureModels.MATTRESS_TOP_M`).
- Dormir num assento (o sofá do #314) vira `doze`.

## Corpo caído e quem acode (#320)

- O ocupante traz `body` = `{state: fainted|aiding, label, pose: fallen|kneel, with}`; a pose do `body` manda sobre a da ação.
- `fallen`: no **chão onde estava** (sem saltar para o meio da célula, virado como vinha), de costas e meio rolado de lado, um braço
  acima da cabeça e o outro aberto, um joelho dobrado, olhos fechados **sem o "z"** e sem a cama do NPC: não é dormir.
- `kneel`: quem acode chega andando ao lado do peito de quem caiu (`FALLEN_CHEST`, a `KNEEL_REACH` dele, pelo lado em que veio),
  de frente para ele (`with`), joelhos no chão, tronco inclinado e as mãos no peito, uma dando tapinhas.
- Corpo do jogador: a tarefa `faint`/`aid`/`retch` do motor (`busy.pose`) escolhe a mesma animação (`UseMotion.for_kind`); a barra
  diz o `busy.label` do motor ("Vomitando"), não "Ocupado".
- #322 `retch` (`state: retching`): fica onde parou, como `fallen`; o balão mostra o `label` quando o ocupante não traz `thought`.
- Na rua (fora da casa em foco) o corpo vem do observável (`NpcObservable.body`, mesmo formato): `npc_renderer` põe a pose por cima
  da ação, para onde está (quem acode, virado para `with`) e o rótulo no balão sem apagar o humor; o corpo do jogador fica com o app.

## Testes e capturas

- Cliente: `test_use_motion.gd` — todo uso dos dois catálogos tem animação própria (nenhum cai no fallback), cada uso põe o corpo
  na pose, no lugar e no giro da peça, mãos no alvo, casal lado a lado, cochilo, chegar-sentar-levantar, caído e ajoelhado, e a
  tarefa do motor vira a animação do corpo do jogador. `test_furniture_models.gd`: o corpo deita no lugar do uso de dormir.
- Capturas (não versionadas): `godot --path client/godot res://tools/use_poses.tscn -- out=<pasta> [only=<peça-uso>]`.

## Custo

Só o desenho do boneco (sem nó novo por quadro, sem material). `stress:500` (rua, 500 NPCs) pareado no
[README do cliente](../../client/godot/README.md#desempenho).
