extends Node3D
## Um NPC em 3D: corpo articulado procedural (placeholder estilizado) com animação por pose.
## Movimento e pose seguem o que o servidor projeta; nada aqui decide comportamento.

const Registry := preload("res://Store/entity_registry.gd")
const Grid := preload("res://Scenes/grid.gd")
const UseAnchor := preload("res://Scenes/use_anchor.gd")
const Anim := preload("res://Scenes/animation_catalog.gd")
const Look := preload("res://Scenes/npc_look.gd")
const Palette := preload("res://Scenes/render/palette.gd")
const Props := preload("res://Scenes/npc_props.gd")
const Grips := preload("res://Scenes/npc_grips.gd")
const RouteWalk := preload("res://Scenes/route_walk.gd")
const Rig := preload("res://Scenes/npc_rig.gd")
const BodyPose := preload("res://Scenes/body_pose.gd")
const CombatPose := preload("res://Scenes/combat_pose.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const BedRest := preload("res://Scenes/bed_rest.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const DesignMesh := preload("res://Scenes/render/design_mesh.gd")

const LEG_X := 0.08
const SHOE_HALF := 0.05 ## meia largura do sapato
const LEG_MESH := 0.36 ## o comprimento da malha da perna: a escala dela dá o do osso (a mesma malha para todo mundo)
## #237: o corpo deitado fica centrado na origem do ator (a pose antiga ia de z -1,43 a -0,28: com a origem na cama, o corpo cruzava a parede de trás)
const LYING_SHIFT := 0.855
const SKIN_TONES: Array[Color] = [Color("f1c9a5"), Color("e0ac7e"), Color("c68a5c"), Color("a06a44"), Color("7a4b30")]
const HAIR_COLORS: Array[Color] = [Color("2b1b12"), Color("5a3a22"), Color("a0652a"), Color("d6b36a"), Color("8b8b8b"), Color("b5482a")]
## Rampas dos genes de aparência do motor (#46 fatia 2), do mais claro ao mais escuro.
const SKIN_RAMP: Array[Color] = [Color("f6dcc2"), Color("f1c9a5"), Color("e0ac7e"), Color("c68a5c"), Color("a06a44"), Color("7a4b30"), Color("4e2f1f")]
const HAIR_RAMP: Array[Color] = [Color("e9dcae"), Color("d6b36a"), Color("a0652a"), Color("5a3a22"), Color("2b1b12")]
const EYE_RAMP: Array[Color] = [Color("8fb4d8"), Color("6f9f8a"), Color("7d6b3a"), Color("4a2f1c"), Color("1c1410")] ## AD-197t: olhos, do claro ao escuro
const OUTFIT_HATS: Array[String] = ["straw", "cap", "none", "none", "hood", "cap"] ## #267: o chapéu de cada traje (mesma ordem): duas pessoas do mesmo ofício não usam o mesmo chapéu se o motor deu trajes diferentes
const OUTFIT_COLORS: Array[Color] = [Color("8a7a52"), Color("5a6a7a"), Color("8a3a3a"), Color("5a3a8a"), Color("e8e4d8"), Color("4a6a3a")] ## AD-197t: traje, na ordem de `Appearance.OutfitNames` do motor
const GENE_STEP := 5 ## genes em passos de 5: no máximo 21 materiais por rampa, compartilhados entre todos os NPCs

## Simulação pausada: ninguém anda nem anima (um passo manual leva o NPC direto ao destino).
static var frozen := false
static var sky_omen := Vector4.ZERO ## #912: de onde o céu se abre (xyz) e quanto (w): quem está à toa ou andando olha para lá; 0 = céu de sempre
static var labels_muted := false ## #260: com a roda do E aberta o nome sobre a pessoa some (não cobre a roda)
const NAME_PIXEL_SIZE := 0.0015 ## #260: o nome tem tamanho fixo na tela (não incha quando a câmera chega perto). #540: ~15 px de cima e ~21 px na rua em 900 linhas (eram 11 e 15)
const NAME_GAP := 10.0 ## #1225: px entre o nome e a ficha
const NAME_FONT := 22
## Hora do mundo contínua (RouteClock), posta pelo renderizador a cada quadro: quem tem rota anda por ela.
static var world_tick := 0.0
## #653/#660 (AD-418): o ritmo do mesmo relógio (horas de mundo por segundo real; 0 parado ou sem relógio), posto junto: o passo sem rota, o
## rearranjo na célula e o desvio andam no tempo do MUNDO. Antes andavam no tempo real com a duração da largada: o motor segurado (a conversa)
## ou o ritmo trocado no meio deixavam a pessoa deslizar a 50–1800 m/s de mundo.
static var world_rate := 0.0
## #1164: quanto do tempo real o mundo anda para quem corre (1 = o de sempre): o gesto dos outros vai na mesma escala.
static var world_share := 1.0
const AVOID_MPS := 0.7 ## #660: o desvio de lado (AD-197r) não muda mais depressa que isto (m/s de mundo; meio passo de quem anda)
const SkipVeil := preload("res://Scenes/skip_veil.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
var plain := false ## #1188: fica no boneco (o título, enquanto a placa ainda não preparou as pessoas)
var skin: PersonSkin ## #1188: a pessoa nova desenhada sobre a pose de sempre (null: o boneco)
var embodied := false ## o corpo novo está montado (`skin.fig`): só então `skin.waits` tem o que dizer
var _drawn := false ## #782: já passou um quadro à vista: quem acabou de nascer não tem de onde sumir
static var world_skips := false ## #782: o tempo pula: quem teria de saltar some e volta no lugar (`skip_veil.gd`), posto pelo NpcRenderer
static var world_leaps := false ## #782: o tempo pula ou o relógio do mundo saltou neste quadro: só então se olha quem saltaria
var veil = null ## #782: SkipVeil de quem está sumindo, fora do desenho ou voltando; nulo quase sempre
var wanted := true ## #782: à vista pelo dono da cena (andar em foco, casa em foco), fora o véu do pulo
static var _meshes: Dictionary = {}
static var _materials: Dictionary = {}

var npc_id := 0
var far_lod := false
var bubble := false ## mapa-múndi muito afastado: só uma bolha colorida, sem corpo
var _bubble_node: MeshInstance3D
var _shadow_parts: Array[MeshInstance3D] = []
var _anim_accum := 0.0
var cell := Vector2i.ZERO
var action := -1
var pose := Anim.NEUTRAL_POSE
var look: Dictionary = {} ## genes do motor {skin_tone, hair_tone, hair_curl, build}; vazio = sorteio local de sempre. AD-197t: quem o jogador montou traz também eye_tone, face_shape e outfit
var _eye_color: Variant = null ## cor da íris do criador (eye_tone); sem ela, a cor sai da semente (id)
var _style: Dictionary = {} ## #254: corte de cabelo, barba, roupa do período e cores por semente (Look.style_of)
var form: Dictionary = {} ## #454: forma do corpo por fase, sexo e idade (Look.body_shape): ombro, quadril, membros, mãos, curvatura
var _hair_base := Color("2b1b12") ## #454: a cor do cabelo do motor (gene) antes dos fios brancos da idade
var breathless := false ## #1188: morto
var _beard: MeshInstance3D
var _blink := 1.0 ## abertura dos olhos (1 aberto, ~0,1 piscando)
var _blend := 1.0 ## #254: mistura da pose anterior com a nova (0 = pose velha, 1 = nova): troca suave
var _blend_from: Array = []
var _blend_rig := false ## #589: o desenho guardado para a mistura era o do rig (ou o simples)
var _drawn_rig := false ## #589: o último quadro foi desenhado com o rig
var _blend_lying := false ## #589: a mistura em curso entra ou sai do deitado (o corpo gira 90°: a meio caminho a perna varre o chão)
var _last_effective := ""
var _abed := false ## deitado numa cama (`UseMotion.abed`)
const LOOSE := {"long": "bob", "ponytail": "bob"}
var _pose_due := true ## #1002: em pausa, falta desenhar a pose de agora (nasceu, mudou de ação, de detalhe ou de lugar)
var _rig = null ## #230: esqueleto articulado (npc_rig.gd), só de perto; longe é null e não custa nada
var full_rig := false: ## prévia do criador: sempre articulado e com rosto
	set(value):
		full_rig = value
		if value:
			set_detail(true)
		_sync_rig()
var ground_probe := Callable(): ## (Vector3 do mundo) -> altura do chão ou NAN: o pé acompanha o terreno; sem ele usa as alturas da rota
	set(value):
		ground_probe = value
		_has_probe = value.is_valid()
## Corre agora por cima da água?
func skims() -> bool:
	return _skimmed.is_valid()


## #1361: quem corre por cima da água pisa na superfície dela, não no leito.
func skim(on: bool) -> void:
	if on == _skimmed.is_valid():
		return
	if not on:
		ground_probe = _skimmed
		_skimmed = Callable()
		return
	if not _has_probe:
		return
	_skimmed = ground_probe
	var bed := _skimmed
	ground_probe = func(point: Vector3) -> float:
		var y: float = bed.call(point)
		return y if is_nan(y) else maxf(y, WATER_Y + (Grid.lift_at(point.x, point.z) if Grid.hilly() else 0.0))


const WATER_Y := -0.05 ## a altura da água desenhada (`water_renderer.gd`, LEVEL)
var _skimmed := Callable() ## a sonda de antes, enquanto ele corre sobre a água
var _has_probe := false ## #612: há sonda (guardado na troca: a multidão não pergunta à Callable a cada quadro)
var probe_now := false ## #612: `probing()` deste quadro e o chão plano (`ground_flat()`), uma conta por pose: o rig lê daqui
var flat_now := true
var near_pieces: Array[Rect2] = [] ## #592: a planta dos móveis perto do corpo do jogador (células; a mesma do rumo dele, `PlayerBody.furniture`)
var ground_zone = null ## #589: as células com relevo (Dictionary do terreno); a sonda só é consultada nelas. null = em todo lugar (testes)
var _in_relief := false ## #589: o corpo está numa célula com relevo neste quadro (`_on_ground`)
var _base_y := 0.0 ## #589: a altura do corpo pela rota do motor (ou parado) antes do chão medido; onde a sonda dá NAN vale esta
var _ground_y := NAN ## #611: a altura que o chão medido deu ao corpo no último quadro; NAN = no plano da rota
var _frozen_at := Vector3.INF ## #611: onde o corpo já achou o chão: com o mundo em pausa só procura de novo se mudar de lugar, de pose ou de terreno
var _pants_color := Color("5a5a66")
var _torso_base := Vector3.ONE
var _head_base := Vector3.ONE
var _head_mult := Vector3.ONE
var _gesture_target := Vector3.INF
var _outfit_color: Variant = null ## cor do traje escolhido; vence a camisa do ofício
var _cloth_base := Color("7a8b99") ## #316: a camisa sem a roupa do motor (ofício, traje do criador ou a cor da semente)
var worn: Dictionary = {} ## #316: a peça vestida como o motor diz ({kind, color, dirt, condition}); vazia sem o catálogo de roupa
var worn_outer: Dictionary = {} ## #361: o agasalho por cima (`outfit.outer`, mesma forma); vazio sem agasalho
var hip_y := BodyPose.HIP_Y ## #592: a perna de quem é (`form`: a do adulto ou a curta da criança): altura do quadril em pé, coxa e canela
var thigh := BodyPose.THIGH
var shin := BodyPose.SHIN
var _coat: StandardMaterial3D ## #361: material do agasalho (nasce no 1º agasalho vestido; depois só troca de cor)
var _coat_node: MeshInstance3D ## #361: a casca do agasalho sobre o tronco (nasce no 1º agasalho; depois só liga e desliga)
var label_text := ""
var display_name := ""

var _from := Vector3.ZERO
var _to := Vector3.ZERO
var _t := 1.0
var _duration := 1.0
var _rate0 := 0.0 ## #653: o ritmo do mundo (world_rate) no 1º quadro do passo (a duração em segundos reais foi feita nele); -1 = a ler
var _clock := 0.0
var _body: Node3D ## tronco + cabeça + braços (gira/deita como um bloco)
var _torso: MeshInstance3D
var _head: Node3D
const HEAD_AT := Vector3(0, 0.98, 0) ## a cabeça no corpo em pé; deitado, o pescoço a leva ao travesseiro (`BedRest`)
var _arms: Array[Node3D] = []
var _legs: Array[Node3D] = []
var _tool: Node3D
var _hat: Node3D
var _hair_mesh: MeshInstance3D
var _skin_mesh: MeshInstance3D
var _bed: Node3D
var _label: Label3D
var _bubble: MeshInstance3D ## #642: o balão de conversa (`Props.talk_balloon`)
var _zzz: Label3D
var _ring: MeshInstance3D
var _aura: MeshInstance3D
var _shirt: StandardMaterial3D
var use_pose := "" ## pose declarada pelo objeto em uso (vazio = pose da ação)
var use_motion := "" ## #315: a animação do uso que o corpo do jogador faz agora (`use:<pose>` do motor); vence a pose da ação
var use_boxes: Array = []: ## #589: as peças perto do lugar do uso, medidas no referencial dele (use_anchor.gd; o interior e o app dizem): o corpo senta, deita e se apoia nelas
	set(value):
		use_boxes = value
		_pose_due = true
		has_use_boxes = not value.is_empty()
var has_use_boxes := false ## #612: há peças do uso (guardado na troca: a pose da multidão não pergunta à lista a cada quadro)
var rest_yaw := NAN ## #315: para onde o corpo se vira quando para no lugar do uso (NAN = sem lugar)
var _use_w := 0.0 ## #315: peso das mãos no alvo do uso (sobe ao chegar, sem estalo)
var use_bed := false ## o interior liga: cama só dentro de casa
var _selected := false
var _hovered := false
var power = null ## #692: `PowerBody` (forma e pose de poder); null em quem não tem poder à vista: nada a mais
var spec: Dictionary = {} ## aparência derivada do estado (Look.spec_of); vazio = corpo base
var near_detail := false ## LOD "perto": ferramenta, objeto em uso e rosto
var face_point := Vector3.INF ## alvo da ação (pessoa com quem conversa, oficina): o NPC parado vira para lá
var held_color := Color("9a7a52") ## cor do material do recipiente (vem de /designs/{id} quando conhecido)
var _skin_color := Color("e0ac7e")
var _tool_kind := "hammer"
var work_yaw := NAN ## #673: para onde quem trabalha junto de cerca ou parede vira antes do golpe (o NpcRenderer e a casa dizem); NAN = livre
var work_arc := SwingRoom.FULL ## #673: sem espaço nem virando: golpe curto (BRIEF); sem lugar nem para ele, só as mãos (HANDS)
var street_near := Callable() ## #678: (célula) -> Array[Rect2] do que está em volta do corpo do jogador que trabalha na rua; `house_near`, (lugar) dentro da casa
var house_near := Callable()
var aimed := false ## #678: a câmera manda no rumo do corpo (1ª pessoa)
var _near: Array[Rect2] = [] ## #678: os obstáculos já lidos em volta de `_near_at`
var _near_at := Vector2.INF
var _fit_key := Vector3.INF ## #678: lugar e rumo da última conta: parado, nada se refaz
var _drawn_arc := SwingRoom.FULL ## #1188: o golpe do último desenho
var _arc_top := SwingRoom.ARM_HIGH ## até onde o braço do jogador sobe agora: do golpe inteiro ao curto sem salto
var _tool_ready := true ## #673: a ferramenta só está na mão com o corpo no lugar, virado e o braço acima do chão que ela alcança
var _swing: Dictionary = {} ## #673: o alcance do golpe da ferramenta de agora (`SwingRoom.measure`), refeito quando ela ou a postura muda
var site_work := false ## AD-193: no lote de uma obra (alvo `work` do motor): martelo na mão, seja qual for o ofício
var _belly: MeshInstance3D
var _sack: Node3D
var _held: MeshInstance3D
var _load: MeshInstance3D ## #1273: a carga que vai nas mãos, fora do recipiente
var in_hands: MeshInstance3D ## o que as mãos seguram: `_load` se houver, senão `_held`
var _pulled: Variant = null ## #47: onde a peça puxada fica no plano (Transform3D); null se não puxa nada
var _held_design: Dictionary = {} ## #47: o design da peça levada, quando o motor diz como ela se leva
var _face: Node3D
var _face_expression := "-"
var _sickbed: Node3D
var _bubble_dots := 0
var _card := false ## #642: o cartão (dica do mouse) desta pessoa está à vista
var walk = null ## RouteWalk: anda pela rota do motor até a chegada (AD-181); null = movimento de sempre
var spread := Vector3.ZERO ## lugar dentro da célula quando ela é dividida (só apresentação; a célula é a do servidor)
const VEER := 0.16 ## desvio lateral no meio do passo: quem se cruza passa pela direita, não por dentro do outro


func setup(id: int, p_cell: Vector2i, p_action: int, labels, p_look: Dictionary = {}) -> void:
	npc_id = id
	look = p_look
	cell = p_cell
	position = Grid.to_world(cell)
	_from = position
	_to = position
	_build()
	set_action(p_action, labels)
	if PersonSkin.on and not plain:
		skin = PersonSkin.put_on(self, false)


func _mat(color: Color) -> StandardMaterial3D:
	return _rim_material(color)


## #561: estático para o pré-aquecimento criar o mesmo tipo de material sem montar uma pessoa.
static func _rim_material(color: Color) -> StandardMaterial3D:
	var material := StandardMaterial3D.new()
	material.albedo_color = color
	material.roughness = 0.85
	material.rim_enabled = true # #254: contorno de luz suave (fresnel simples): a figura se destaca do fundo sem textura
	material.rim = 0.28
	material.rim_tint = 0.45
	return material


## Cor numa rampa para um gene em [0,100], arredondado ao passo (cor igual = material compartilhado).
static func ramp_color(ramp: Array[Color], gene: int) -> Color:
	var snapped_gene := clampi(roundi(float(gene) / GENE_STEP) * GENE_STEP, 0, 100)
	var position := float(snapped_gene) / 100.0 * (ramp.size() - 1)
	var index := mini(int(position), ramp.size() - 2)
	return ramp[index].lerp(ramp[index + 1], position - index)


## Pele, cabelo, volume do cabelo e porte a partir dos genes; sem genes, não mexe em nada.
func apply_look(p_look: Dictionary) -> void:
	look = p_look
	if skin != null:
		skin.due = true
	if look.is_empty() or _skin_mesh == null:
		return
	_skin_color = ramp_color(SKIN_RAMP, int(look.skin_tone))
	_skin_mesh.material_override = _shared_mat(_skin_color)
	_hair_base = ramp_color(HAIR_RAMP, int(look.hair_tone))
	_paint_hair()
	_face_expression = "-" # a cor do cabelo pinta as sobrancelhas e a barba: o rosto refaz na próxima vez que estiver perto
	_fit_hair()
	var width := 0.85 + 0.4 * float(look.build) / 100.0
	_torso_base = Vector3(width, 1.0, width)
	_torso.scale = _torso_base
	_apply_made_look()
	if _rig != null:
		_rig.refit(self)


## AD-197t: o que só o criador de personagem manda: olhos, rosto (largura da cabeça) e traje. Quem não tem não cria nada.
func _apply_made_look() -> void:
	if look.has("face_shape"):
		var wide := 0.88 + 0.3 * float(look.face_shape) / 100.0
		_head_base = Vector3(wide, 1.0 + 0.08 * (1.0 - wide), 1.0)
		_apply_head_scale()
	if look.has("eye_tone"):
		_eye_color = ramp_color(EYE_RAMP, int(look.eye_tone))
		_face_expression = "-"
	if look.has("outfit"):
		_outfit_color = OUTFIT_COLORS[clampi(int(look.outfit), 0, OUTFIT_COLORS.size() - 1)]
		_set_cloth(_outfit_color)
		_set_hat(hat_for(String(spec.get("hat", "none")))) # #267: o traje que o motor deu também escolhe o chapéu


## A camisa de base (ofício, traje do criador): a roupa que o motor diz que a pessoa veste vence, e a sujeira e o desgaste pintam por cima.
func _set_cloth(color: Color) -> void:
	_cloth_base = color
	_paint_shirt()


## #1371: a veste do mundo mágico pinta também o boneco de longe.
func apply_garb() -> void:
	_paint_shirt()


## #316: a peça vestida (`outfit` do ocupante: {kind, name, color?, dirt, condition}; nulo sem o catálogo de roupa). Troca na hora (o fim do uso
## "dress" muda o `kind`); a mesma peça não refaz nada (chamado a cada delta do interior, nunca por quadro). Vale para as três fontes (o ocupante, o
## observável da rua e a ficha): sujeira e conservação em degraus de 10, como o observável manda, para as fontes concordarem e não repintar à toa.
## #361: o agasalho (`outfit.outer`, mesma forma) é a 2ª camada: entra na mesma comparação (presença, tipo, cor, sujeira e conservação em degraus).
func apply_outfit(outfit: Variant) -> void:
	var next := _garment(outfit)
	var outer := _garment(outfit.get("outer")) if outfit is Dictionary else {}
	if next == worn and outer == worn_outer:
		return
	var coat_changed := outer != worn_outer
	worn = next
	worn_outer = outer
	_paint_shirt()
	if skin != null:
		skin.due = true
	if coat_changed:
		_sync_coat()
	if _hat != null:
		_hat.visible = _wears_hat()
		_fit_hair()
	if power != null:
		power.dress()


## Uma peça do motor como a figura a guarda (sujeira e conservação em degraus de 10); vazia se não há peça.
static func _garment(piece: Variant) -> Dictionary:
	if not piece is Dictionary:
		return {}
	return {"kind": String(piece.get("kind", "")), "color": piece.get("color") if piece.get("color") is String else "",
		"dirt": Look.outfit_step(piece.get("dirt", 0)), "condition": Look.outfit_step(piece.get("condition", 100))}


func _paint_shirt() -> void:
	if _shirt == null:
		return
	var color: Color = _cloth_base if worn.is_empty() else Look.garment_color(worn, _cloth_base)
	var dirt := int(worn.get("dirt", 0))
	var condition := int(worn.get("condition", 100))
	color = get_meta("garb", {}).get("cloth", color)
	_shirt.albedo_color = Look.worn_cloth(color, dirt, condition)
	_shirt.roughness = Look.worn_roughness(dirt, condition)
	if _belly != null:
		_belly.material_override = Props.material(_outer_cloth())


## #361: o agasalho por cima. Com ele: a casca sobre o tronco (mais comprida que a camisa) e as mangas compridas na cor do agasalho, suja e
## gasta como a camisa; longe (só tronco e cabeça) o próprio tronco veste a cor do agasalho em vez de mais uma malha. Sem ele a casca fica
## escondida e nada muda do de sempre. Malha e material nascem no 1º agasalho; depois só liga, desliga e troca a cor (nada por quadro).
func _sync_coat() -> void:
	if _torso == null:
		return
	var on := not worn_outer.is_empty()
	if on:
		if _coat == null:
			_coat = _mat(Look.WEAR_COLORS.cold)
			_coat.cull_mode = BaseMaterial3D.CULL_DISABLED # casca aberta na barra e na gola: o avesso não some
		var dirt := int(worn_outer.get("dirt", 0))
		var condition := int(worn_outer.get("condition", 100))
		_coat.albedo_color = Look.worn_cloth(Look.garment_color(worn_outer, Look.WEAR_COLORS.cold), dirt, condition)
		_coat.roughness = Look.worn_roughness(dirt, condition)
	var shell := on and not far_lod
	if shell and _coat_node == null:
		_coat_node = _part(_torso, NpcMesh.coat(hip_y < BodyPose.HIP_Y), _coat, Vector3.ZERO)
		_coat_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF # a sombra do tronco já dá a silhueta: sombra sem custo a mais
	if _coat_node != null:
		_coat_node.visible = shell
	_torso.material_override = _coat if on and far_lod else _shirt
	var sleeve := sleeve_material()
	for arm in _arms:
		arm.get_child(0).material_override = sleeve
	if _belly != null:
		_belly.material_override = Props.material(_outer_cloth())
	if _rig != null:
		_rig.dress_sleeves(self)


## #361: a manga é da camada de fora: o agasalho, se vestido; senão a camisa.
func sleeve_material() -> StandardMaterial3D:
	return _coat if not worn_outer.is_empty() and _coat != null else _shirt


func _outer_cloth() -> Color:
	return sleeve_material().albedo_color


func _apply_head_scale() -> void:
	_head.scale = _head_base * _head_mult


## Materiais sem emissão variável são compartilhados entre todos os NPCs (menos memória e trocas de estado).
func _shared_mat(color: Color) -> StandardMaterial3D:
	var key := color.to_html()
	if not _materials.has(key):
		_materials[key] = _mat(color)
	return _materials[key]


func _shared_mesh(key: String, factory: Callable) -> Mesh:
	if not _meshes.has(key):
		_meshes[key] = factory.call()
	return _meshes[key]


func _part(parent: Node3D, mesh: Mesh, material: Material, at: Vector3) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	node.material_override = material
	node.position = at
	parent.add_child(node)
	return node


func _limb(parent: Node3D, shoulder: Vector3, mesh: Mesh, material: Material, length: float) -> Node3D:
	var pivot := Node3D.new()
	pivot.position = shoulder
	parent.add_child(pivot)
	_part(pivot, mesh, material, Vector3(0, -length / 2.0, 0))
	return pivot


func _build() -> void:
	var rng := RandomNumberGenerator.new()
	rng.seed = npc_id * 7919 + 17
	var hue := rng.randf()
	_shirt = _mat(Color.from_hsv(hue, 0.55, 0.8))
	_cloth_base = _shirt.albedo_color
	_pants_color = Color.from_hsv(snappedf(fmod(hue + 0.5, 1.0), 0.1), 0.35, 0.4)
	var pants := _shared_mat(_pants_color)
	_skin_color = SKIN_TONES[rng.randi() % SKIN_TONES.size()]
	var skin := _shared_mat(_skin_color)
	_hair_base = HAIR_COLORS[rng.randi() % HAIR_COLORS.size()]
	var hair := _shared_mat(_hair_base)
	_shirt.emission_enabled = true
	_shirt.emission = Color.BLACK

	_body = Node3D.new()
	add_child(_body)
	_torso = _part(_body, NpcMesh.torso("male"), _shirt, Vector3(0, 0.62, 0))
	_shadow_parts.append(_torso)
	_head = Node3D.new()
	_head.position = HEAD_AT
	_body.add_child(_head)
	_skin_mesh = _part(_head, NpcMesh.head(), skin, Vector3.ZERO)
	_shadow_parts.append(_skin_mesh)
	_hair_mesh = _part(_head, NpcMesh.hair("short"), hair, Vector3.ZERO)
	_shadow_parts.append(_hair_mesh)
	for side in [-1, 1]:
		_arms.append(_limb(_body, Vector3(side * 0.22, 0.82, 0), NpcMesh.limb(0.34, 0.05, 0.042), _shirt, 0.34))
		_legs.append(_limb(self, Vector3(side * 0.08, hip_y, 0), NpcMesh.limb(LEG_MESH, 0.066, 0.05), pants, LEG_MESH))
	plain_legs()

	apply_look(look)
	if not worn_outer.is_empty(): # #361: o agasalho chegou antes do corpo
		_sync_coat()

	var body := StaticBody3D.new()
	body.set_meta("npc_id", npc_id)
	var shape := CollisionShape3D.new()
	var cylinder := CylinderShape3D.new()
	cylinder.radius = 0.35
	cylinder.height = 1.2
	shape.shape = cylinder
	shape.position.y = 0.6
	body.add_child(shape)
	add_child(body)


## Partes raras (ferramenta, cama, anel, aura, textos) só existem quando precisam: 500 NPCs com tudo
## pronto custam muitos nós; assim a maioria dos NPCs tem só corpo, cabeça, braços e pernas.
## #1188: a mão que manda (0 a direita, 1 a esquerda, −1 nenhuma) e se tem aquela mão.
func main_hand() -> int:
	_read_hands()
	return _main_hand


func has_hand(i: int) -> bool:
	_read_hands()
	return _hands_left[i]


var _main_hand := 0
var _hands_left: Array[bool] = [true, true]
var _hands_of: Variant = null ## o `look` da última conta
func _read_hands() -> void:
	if is_same(_hands_of, look):
		return
	_hands_of = look
	var person: Dictionary = look.get("person", {})
	_main_hand = Grips.main_hand(npc_id, person)
	_hands_left = [Grips.has_hand(person, 0), Grips.has_hand(person, 1)]


## #1188: o que está em volta, para pousar a carga: {walls: paredes e cercas, things: móveis, pessoas e o que elas pousaram} (Array[Rect2], x/z).
## Quem o diz é a casa em foco (`house_around`) ou a rua (`street_around`).
var house_around := Callable()
var street_around := Callable()
func around() -> Dictionary:
	var asked := house_around if house_around.is_valid() else street_around
	return asked.call(self) if asked.is_valid() else {"walls": [] as Array[Rect2], "things": [] as Array[Rect2]}


func _get_tool() -> Node3D:
	if _tool == null:
		_tool = Props.tool(_body, _tool_kind) # #1188: do tronco; a mão vai até ela (`npc_holding.gd`)
	return _tool


## AD-193: o motor diz que a pessoa trabalha no lote da obra: martelo; fora dela volta a ferramenta do ofício.
func set_site_work(on: bool) -> void:
	if on == site_work:
		return
	site_work = on
	_set_tool_kind("hammer" if on else String(spec.get("tool", "hammer")))


## #673: por onde a ferramenta passa no golpe desta pessoa (a postura e a idade inclinam o tronco: o alcance muda com elas).
func swing() -> Dictionary:
	if _swing.is_empty():
		var posture := String(spec.get("posture", ""))
		_swing = SwingRoom.measure(_tool_kind, float({"slump": 0.18, "hunch": 0.12, "down": 0.08}.get(posture, 0.0)) + float(form.get("stoop", 0.0)),
			float({"slump": 0.03, "hunch": 0.04, "light": 0.025}.get(posture, 0.0)), hip_y)
	return _swing


## #673: a ferramenta aparece na mão quando o golpe pode começar: junto de cerca ou parede, depois de chegar e virar; a comprida (vara,
## lança), em qualquer lugar, só com o braço já acima do ponto em que ela tocaria o chão.
## `arm`: o braço do golpe no desenho em vista (a pega o leva a outro giro: `npc_rig.swing`); `arc`: o golpe com que ele foi desenhado.
func _ready_tool(working: bool, arm: float, arc: int) -> void:
	var low := float(swing().low)
	var ready := is_nan(work_yaw) and low >= SwingRoom.ARM_LOW and not (driven and not _near.is_empty())
	if not ready:
		ready = working and _blend >= 1.0 and work_arc != SwingRoom.HANDS and arm <= low + 0.02 and not (arc != SwingRoom.BRIEF and work_arc == SwingRoom.BRIEF) \
			and (work_arc == SwingRoom.FULL or arm >= low - SwingRoom.SHORT_ARC - 0.02) # #678: o braço do jogador ainda desce do golpe inteiro
	if ready != _tool_ready:
		_tool_ready = ready
		_sync_props()


## #678: o corpo do jogador não espera virar nem escolhe o rumo (em 1ª pessoa ele é o da câmera): a cada lugar ou rumo novo, o golpe que
## cabe ali (inteiro, curto ou a ferramenta de lado). Parado com a câmera parada, só compara.
func refit_swing() -> void:
	if not driven or pose != "work" or _tool_kind == "":
		return
	var at := Vector2(position.x, position.z)
	if at.distance_to(_near_at) > 0.25:
		_near_at = at
		_near = house_near.call(at) if house_near.is_valid() else (street_near.call(Grid.to_cell(position)) if street_near.is_valid() else _near)
		_fit_key = Vector3.INF
	var key := Vector3(at.x, at.y, rotation.y)
	if key == _fit_key:
		return
	_fit_key = key
	work_arc = SwingRoom.arc_at(swing(), at, rotation.y, scale.x, _near)
	if _tool != null and _tool_ready: # só guarda: quem volta à mão espera o desenho com o golpe novo
		_ready_tool(_last_effective == "work", _rig.swing if _rig != null and _rig.active else _arms[1].rotation.x, _drawn_arc)


## #678: os obstáculos em volta mudaram (cerca nova, móvel, entrou ou saiu da casa): lê de novo no próximo quadro.
func forget_near() -> void:
	_near_at = Vector2.INF


## #678: a câmera em 1ª pessoa aponta o corpo; a ferramenta já sai no quadro com o golpe que cabe.
func aim(yaw: float) -> void:
	aimed = true
	rotation.y = yaw
	refit_swing()


var _chopping := false
## #1188: quem racha lenha (o gesto) tem o machado nas mãos, qualquer que seja o ofício.
func _axe_for_chop() -> void:
	var on := near_detail and gesture_playing() == "chop"
	if on == _chopping:
		return
	_chopping = on
	_set_tool_kind("axe" if on else ("hammer" if site_work else String(spec.get("tool", "hammer"))))
	_sync_props()


## Troca a ferramenta pelo ofício (de perto, na mão durante o trabalho).
func _set_tool_kind(kind: String) -> void:
	if kind == _tool_kind:
		return
	_tool_kind = kind
	_swing = {}
	_pose_due = true
	if _tool != null:
		var shown := _tool.visible
		_tool.free()
		_tool = null
		_get_tool().visible = shown


func _get_bed() -> Node3D:
	if _bed == null:
		_bed = Node3D.new()
		add_child(_bed)
		var mattress := BoxMesh.new()
		mattress.size = Vector3(0.7, 0.14, 1.15)
		_part(_bed, mattress, _mat(Color("e9e2d0")), Vector3(0, 0.07, 0.0)).set_meta("kind", "fabric") # #589: colchão e travesseiro cedem
		var frame := BoxMesh.new()
		frame.size = Vector3(0.76, 0.06, 1.2)
		_part(_bed, frame, _mat(Color("6b4a2b")), Vector3(0, 0.03, 0.0))
		var pillow := BoxMesh.new()
		pillow.size = Vector3(0.3, 0.05, 0.2) # #1249: baixo, para o pescoço alcançar com as costas no colchão
		_part(_bed, pillow, _mat(Color("ffffff")), Vector3(0, 0.16, -0.45)).set_meta("kind", "fabric")
	return _bed


## #589: a cama própria (ou a de doente) desenhada sob o corpo, medida no referencial do uso dele (metros), para deitar nela como na da
## casa; vazio com peça do catálogo em uso ou sem cama à vista. Guardada até a escala ou a cama mudar.
var _bed_boxes: Array = []
var _bed_key := ""
func _own_bed_boxes() -> Array:
	if not use_boxes.is_empty():
		return []
	var bed: Node3D = _sickbed if _sickbed != null and _sickbed.visible else (_bed if _bed != null and _bed.visible else null)
	if bed == null:
		return []
	var key := "%d|%f" % [bed.get_instance_id(), scale.y]
	if key != _bed_key:
		_bed_key = key
		_bed_boxes = UseAnchor.measure_own(bed, Grid.cell_meters * maxf(scale.y, 0.01))
	return _bed_boxes


func _get_ring() -> MeshInstance3D:
	if _ring == null:
		_ring = MeshInstance3D.new()
		_ring.mesh = _shared_mesh("ring", func(): # uma para todos: são 110 KB, e cada pessoa apontada deixava a sua na placa
			var ring := TorusMesh.new()
			ring.inner_radius = 0.36
			ring.outer_radius = 0.46
			return ring)
		var ring_material := _mat(Palette.PLAYER_MARK) # #452: fora do teto de saturação da paleta, de propósito
		ring_material.emission_enabled = true
		ring_material.emission = Palette.PLAYER_MARK
		ring_material.emission_energy_multiplier = 1.4
		_ring.material_override = ring_material
		_ring.position.y = 0.03
		add_child(_ring)
	return _ring


## #268: o corpo que o jogador conduz, visto de cima (câmera alta, de cômodo ou de rua colada na parede), é uma "bolinha" de chapéu e cabelo: um realce sutil no chão (disco
## suave com contorno) o separa do resto e cresce com a distância da câmera (tamanho aparente mínimo), sem mexer na escala do corpo (a pegada e o chão são os do motor).
const HALO_RADIUS_M := 0.5
const HALO_REF_M := 3.0 ## até esta distância da câmera o realce tem o tamanho de base; depois cresce com ela
const HALO_MAX := 2.2
var _halo: Node3D
var legible := false


func _get_halo() -> Node3D:
	if _halo == null:
		_halo = Node3D.new()
		var fill := MeshInstance3D.new()
		var disc := CylinderMesh.new()
		disc.top_radius = HALO_RADIUS_M
		disc.bottom_radius = HALO_RADIUS_M
		disc.height = 0.01
		fill.mesh = disc
		var fill_material := _mat(Color(0.55, 0.85, 1.0, 0.22))
		fill_material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		fill_material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		fill.material_override = fill_material
		_halo.add_child(fill)
		var outline := MeshInstance3D.new()
		var torus := TorusMesh.new()
		torus.inner_radius = HALO_RADIUS_M - 0.035
		torus.outer_radius = HALO_RADIUS_M
		outline.mesh = torus
		var outline_material := _mat(Color(0.7, 0.92, 1.0, 0.7))
		outline_material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		outline_material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		outline.material_override = outline_material
		_halo.add_child(outline)
		_halo.position.y = 0.025
		_halo.visible = false
		add_child(_halo)
	return _halo


## Liga o realce quando o corpo é visto de cima; `distance_m` é a da câmera ao corpo em metros (o realce nunca fica menor que isto na tela).
func set_legible(on: bool, distance_m: float) -> void:
	if not is_self:
		on = false
	if not on and _halo == null:
		legible = false
		return
	legible = on
	var halo := _get_halo()
	halo.visible = on
	if on:
		var k := clampf(distance_m / HALO_REF_M, 1.0, HALO_MAX)
		halo.scale = Vector3(k, 1.0, k)


func _get_aura() -> MeshInstance3D:
	if _aura == null:
		_aura = MeshInstance3D.new()
		var aura := SphereMesh.new()
		aura.radius = 0.55
		aura.height = 1.1
		_aura.mesh = aura
		var aura_material := _mat(Color(0.45, 0.7, 1.0, 0.25))
		aura_material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		aura_material.emission_enabled = true
		aura_material.emission = Color(0.4, 0.7, 1.0)
		_aura.material_override = aura_material
		_aura.position.y = 0.6
		add_child(_aura)
	return _aura


func _get_label() -> Label3D:
	if _label == null:
		_label = _text(Vector3(0, 1.45, 0), NAME_FONT, Color.WHITE)
		_label.fixed_size = true
		_label.pixel_size = NAME_PIXEL_SIZE
		_label.outline_size = 6
		_label.visible = false
	return _label


## #642: o balão de conversa sobre a cabeça (balão branco com pontos, de frente para a câmera); um nó, criado na 1ª conversa.
func _get_bubble() -> MeshInstance3D:
	if _bubble == null:
		_bubble = MeshInstance3D.new()
		_bubble.mesh = Props.talk_balloon(maxi(_bubble_dots, 1))
		_bubble.material_override = Props.balloon_material()
		_bubble.position = Props.BALLOON_AT
		_bubble.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		add_child(_bubble)
	return _bubble


func _get_zzz() -> Label3D:
	if _zzz == null:
		_zzz = _text(Vector3(0, 0.9, 0), 34, Color("bfe3ff"))
		_zzz.text = "Z"
		_zzz.no_depth_test = false
	return _zzz


func _text(at: Vector3, size: int, color: Color) -> Label3D:
	var label := Label3D.new()
	label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
	label.position = at
	label.pixel_size = 0.007
	label.font_size = size
	label.outline_size = 10
	Palette.legible(label, color) # #452: contorno escuro opaco, legível de dia sobre chão claro
	label.no_depth_test = true
	add_child(label)
	return label


## Modelo por profissão e idade vindo do catálogo: camisa e chapéu da profissão, escala e cabelo da idade.
## Só mexe em materiais próprios do NPC e em um chapéu opcional; o corpo base continua o mesmo.
func apply_model(catalog, profession: int, age_years: float) -> void:
	var by_profession: Dictionary = catalog.profession_model(profession)
	if by_profession.has("shirt"):
		_set_cloth(_outfit_color if _outfit_color != null else Color(String(by_profession.shirt)))
	_set_hat(String(by_profession.get("hat", "none")))
	var by_age: Dictionary = catalog.age_model(age_years)
	scale = Vector3.ONE * float(by_age.get("scale", 1.0))
	if by_age.has("hair") and _hair_mesh != null:
		_hair_mesh.material_override = _shared_mat(Color(String(by_age.hair)))


## #267: o chapéu: o do traje do motor (`look.outfit`) vence o do ofício; sem traje, o do ofício.
func hat_for(trade_hat: String) -> String:
	if look.has("outfit"):
		return OUTFIT_HATS[clampi(int(look.outfit), 0, OUTFIT_HATS.size() - 1)]
	return trade_hat


## De pijama ou deitado numa cama (#1249), sem chapéu.
func _wears_hat() -> bool:
	return String(worn.get("kind", "")) != "sleep" and not _abed and not _hat_gone


var _hat_gone := false ## #1361: o vento da passagem o levou, até a pessoa o pegar de volta
var noticed_at := -1.0 ## #1361: o instante (ms de mundo) da última reação que o motor projetou


func hat_away(gone: bool) -> void:
	if _hat_gone == gone:
		return
	_hat_gone = gone
	if _hat != null:
		_hat.visible = _wears_hat()
	_fit_hair()
	_pose_due = true


func _set_hat(kind: String) -> void:
	kind = hat_for(kind)
	if _hat != null:
		_hat.free()
		_hat = null
	_hat = Props.hat(_head, kind) # #650: o mesmo chapéu do observável (antes um cilindro à parte, que o cabelo volumoso atravessava)
	if _hat != null:
		_hat.visible = _wears_hat()
	_fit_hair()


## #650 (AD-417): o cabelo sob o chapéu vestido fica dentro dele (achatado acima da linha em que o chapéu assenta, `NpcMesh.hair_under`);
## sem chapéu ou de pijama (chapéu guardado), o cabelo inteiro. Só troca a referência da malha (em cache por estilo, chapéu e degrau de volume).
func _fit_hair() -> void:
	if _hair_mesh == null:
		return
	var kind := String(_hat.get_meta("kind", "")) if _hat != null and _hat.visible else ""
	var curl := float(look.get("hair_curl", 0)) / 100.0
	var volume := NpcMesh.hair_volume(curl)
	var cut := String(_style.get("hair", "short"))
	if _abed: # #1249: o cabelo comprido e o rabo furavam o travesseiro e o colchão: deitado, só o que fica atrás da cabeça
		cut = LOOSE.get(cut, cut)
	_hair_mesh.mesh = NpcMesh.hair_under(cut, kind, Props.hat_shell(kind), volume)
	# o volume dos cachos: sob o chapéu, o do degrau para o qual a malha foi cortada (noutra escala o corte saía da linha do chapéu)
	_hair_mesh.scale = Vector3.ONE.lerp(NpcMesh.HAIR_FULL, curl) if Props.hat_shell(kind).is_empty() else NpcMesh.volume_scale(volume)
	_shade_head()


## #650: com chapéu, quem faz a sombra do alto da cabeça é o chapéu (a malha dele é uma só para todo mundo); o cabelo achatado sob ele não
## (é uma malha por corte e chapéu: na passada da sombra cada uma seria um desenho a mais). Longe (`far_lod`), nenhum dos dois.
func _shade_head() -> void:
	var hatted := _hat != null and _hat.visible
	_hair_mesh.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF if far_lod or hatted else GeometryInstance3D.SHADOW_CASTING_SETTING_ON
	if _hat != null:
		_hat.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF if far_lod else GeometryInstance3D.SHADOW_CASTING_SETTING_ON


## Corpo pelo estado (ADR-0047 etapa 3): escala por altura e idade, roupa e chapéu do ofício, cabelo pelo sexo, barriga de
## gravidez, palidez e cama de doente, roupa de luto, carga nas costas, recipiente e ferramenta. Só muda o que mudou.
func apply_observable(obs: Dictionary, catalog = null) -> void:
	set_combat_reaction(String(obs.get("combat", ""))) # #234: a briga em curso vale mesmo sem mudar o corpo
	var next := Look.spec_of(obs, catalog)
	if next == spec:
		return
	var before := spec
	spec = next
	_pose_due = true
	if spec.is_empty():
		return
	_apply_look(before)
	if skin != null:
		skin.due = true
	if power != null: # #692: a forma de poder por cima do que o motor vestiu
		power.dress()
	if _first_person: # #538: o chapéu, o rosto e a barba refeitos agora também ficam fora da 1ª pessoa
		_own_head_layers()


func _apply_look(before: Dictionary) -> void:
	scale = Vector3.ONE * float(spec.scale)
	_set_cloth(_outfit_color if _outfit_color != null else spec.cloth)
	if before.get("hat", "") != spec.hat:
		if _hat != null:
			_hat.free()
			_hat = null
		_hat = Props.hat(_head, hat_for(String(spec.hat)))
		if _hat != null:
			_hat.visible = _wears_hat()
	_apply_style() # o cabelo sob o chapéu novo (#650) refaz lá
	var skin := _skin_color * Look.SICK_SKIN if bool(spec.ill) else _skin_color
	_skin_mesh.material_override = _shared_mat(skin)
	if _rig != null:
		_rig.refit(self)
	_set_tool_kind("hammer" if site_work else String(spec.tool))
	_swing = {}
	if float(spec.belly) > 0.0:
		if _belly == null:
			_belly = Props.belly(_body, _outer_cloth())
		_belly.material_override = Props.material(_outer_cloth()) # #361: a barriga da grávida sob o agasalho é do agasalho
		_belly.scale = Vector3.ONE * (0.55 + 0.75 * float(spec.belly))
		_belly.visible = true
	elif _belly != null:
		_belly.visible = false
	if before.get("sack", {}) != spec.sack:
		if _sack != null:
			_sack.free()
			_sack = null
		if not spec.sack.is_empty():
			_sack = Props.sack(_body, spec.sack)
	if before.get("load", {}) != spec.get("load", {}):
		_refresh_load(spec.get("load", {}))
	_refresh_held()
	if spec.sick_pose == "bed" or _sickbed != null:
		if _sickbed == null:
			_sickbed = Props.sickbed(self)
		_sickbed.visible = spec.sick_pose == "bed"
	_face_expression = "-" # o rosto refaz na próxima vez que estiver perto
	_refresh_face()


## #254: corte de cabelo, barba, roupa do período e proporções pelo estágio e sexo (do motor) e pela semente (id). Malhas compartilhadas:
## trocar de estilo só troca a referência da malha, nunca cria geometria por NPC. #454: a forma (ombro x quadril, membros, idade) vem de
## `Look.body_shape`, a mesma para NPC, jogador e prévia; longe só muda a malha do tronco, o lugar do ombro e a espessura (nenhum nó a mais).
func _apply_style() -> void:
	var stage := String(spec.get("stage", "adult"))
	var female := bool(spec.get("female", false))
	_style = Look.style_of(npc_id, stage, female, String(spec.get("era", "")))
	form = Look.body_shape(stage, female, float(spec.get("age", 30)))
	_fit_hair() # #650: o corte novo, achatado sob o chapéu se houver
	_hair_mesh.position = Vector3.ZERO
	_torso.mesh = NpcMesh.torso(String(form.torso))
	hip_y = float(form.hip_y)
	thigh = float(form.thigh)
	shin = float(form.shin)
	if _coat_node != null:
		_coat_node.mesh = NpcMesh.coat(hip_y < BodyPose.HIP_Y)
	if _rig == null or not _rig.active: # com o rig as pernas são coxa e canela (ele as mede em `refit`)
		plain_legs()
	_pants_color = _style.pants
	for leg in _legs:
		leg.get_child(0).material_override = _shared_mat(_pants_color)
	for i in _arms.size():
		_arms[i].position = Vector3((-1 if i == 0 else 1) * float(form.shoulder_x), float(form.shoulder_y), 0)
	for limb in _arms + _legs:
		var girth: float = form.arm_girth if limb in _arms else form.leg_girth
		var mesh_node: Node3D = limb.get_child(0)
		mesh_node.scale = Vector3(girth, mesh_node.scale.y, girth)
	_paint_hair()


## #454: o cabelo na cor do motor com os fios brancos da idade (degraus de 0,1: o material continua compartilhado). Barba e sobrancelha
## seguem o material do cabelo.
func _paint_hair() -> void:
	if _hair_mesh == null:
		return
	var grey := Look.grey_of(float(spec.get("age", 0)), npc_id) if spec.has("age") else 0.0
	var material := _shared_mat(Look.aged_hair(_hair_base, grey))
	if _hair_mesh.material_override != material:
		_hair_mesh.material_override = material
		_face_expression = "-"


## #592: a perna simples (longe, sem joelho) do comprimento de quem a tem: a escala da malha comum.
func plain_legs() -> void:
	for leg in _legs:
		var bone: Node3D = leg.get_child(0)
		bone.scale.y = hip_y / LEG_MESH
		bone.position.y = -hip_y / 2.0


func wants_held() -> bool:
	return near_detail and not spec.get("held", {}).is_empty()


## #1188: a forma da carga que vai na mão: {box, turn, way (`Grips.carry_of`), handle}; vazio se vai nas costas ou puxada.
var load_shape: Dictionary = {}
func _measure_load() -> void:
	if _load == null and (_held == null or _held.mesh == null or not held_pose() in ["", DesignMesh.HOLD]):
		load_shape = {}
		return
	var turn: Basis = in_hands.get_meta("turn", Basis.IDENTITY)
	var box: AABB = Transform3D(turn) * in_hands.mesh.get_aabb()
	var handle: Variant = Grips.handle_of(_held_design) if _load == null else null
	load_shape = {"box": box, "turn": turn, "way": Grips.carry_of(box, handle), "handle": handle}


const LOAD_AT := Vector3(0, 0.62, 0.24) ## a carga à frente da barriga de quem é visto de longe, sem os braços dobrados

## #1273: a carga das mãos entra ou sai: o recipiente que ia na mão passa para as costas, e volta.
func _refresh_load(spec_load: Dictionary) -> void:
	if _load != null:
		_load.free()
		_load = null
	if not spec_load.is_empty():
		_load = Props.load_in_hands(_body, spec_load)
	in_hands = _load if _load != null else _held
	if _held != null:
		_held.set_meta("unit", 0.0)
		if _held_design.is_empty() and _load == null:
			_held.transform = Transform3D(Basis(), Vector3(0, -0.4, 0.06))
			_reparent_held(_arms[0])
			if _rig != null and _rig.active:
				_rig.attach_new_prop(self, _held)
	_measure_load()


## O recipiente às costas de quem tem as mãos cheias: a borda de cima no ombro, encostado no corpo.
func _held_to_back() -> void:
	_reparent_held(_body)
	var turn: Basis = _held.get_meta("turn", Basis.IDENTITY)
	var box: AABB = Transform3D(turn) * _held.mesh.get_aabb()
	_held.transform = Transform3D(turn, Vector3(-box.get_center().x, DesignMesh.SHOULDER - box.end.y, -DesignMesh.BACK - box.end.z))


func _refresh_held() -> void:
	_pose_due = true
	var wants: bool = not spec.get("held", {}).is_empty()
	if wants and _held == null:
		_held = Props.held(_arms[0], "cylinder", held_color)
		if _load == null:
			in_hands = _held
		if _rig != null and _rig.active:
			_rig.attach_new_prop(self, _held)
		if not _held_design.is_empty():
			_held.mesh = DesignMesh.mesh_of(_held_design)
			_held.material_override = null
	if _held != null:
		_held.visible = wants and near_detail and not (blurred and held_pose() == DesignMesh.PULL) # a peça puxada não é filha do corpo
		if _held_design.is_empty():
			_held.material_override = Props.material(held_color)
			if load_shape.is_empty():
				_measure_load()
		elif wants:
			_place_held()
		if _load != null and held_pose() in ["", DesignMesh.HOLD]:
			_held_to_back()
	if _load != null and (_rig == null or not _rig.active): # com o rig quem a mostra e a leva é `npc_holding`
		_load.visible = has_hand(0) or has_hand(1)
		_load.position = LOAD_AT
	if _sack != null: # #47: a carga de quem leva a peça nas costas vai dentro dela, não num saco no mesmo lugar
		_sack.visible = not (_held != null and _held.visible and (held_pose() == DesignMesh.WEAR or _load != null and held_pose() != DesignMesh.PULL))


## #47: como o corpo leva a peça (`hold`, `wear`, `pull`); vazio = a forma genérica na mão (design ainda não lido, ou motor antigo).
func held_pose() -> String:
	return "" if _held_design.is_empty() else String(DesignMesh.carry_point(_held_design).name)


func _place_held() -> void:
	var unit := Grid.units(1.0) / maxf(scale.y, 0.01)
	if is_equal_approx(float(_held.get_meta("unit", 0.0)), unit): # já no lugar: só muda se a peça troca ou se a pessoa cresce
		return
	_held.set_meta("unit", unit)
	var pose := held_pose()
	var place := DesignMesh.placement(_held_design, unit)
	if pose == DesignMesh.HOLD:
		_held.basis = place.basis
		_held.set_meta("grip", place.origin)
		_held.set_meta("turn", place.basis)
		_measure_load()
		if _rig != null and _rig.active:
			_rig.attach_new_prop(self, _held)
			_held.basis = place.basis
		else:
			_reparent_held(_arms[0])
			_held.position = Vector3(0, -0.4, 0.06) + place.origin
		return
	_measure_load()
	_reparent_held(_body if pose == DesignMesh.WEAR else self)
	_held.transform = place
	_pulled = place if pose == DesignMesh.PULL else null
	_pulled_box = place * _held.mesh.get_aabb()
	_trailed_at = null
	_trail_held()


## #47: a peça puxada tem o chão dela, atrás da pessoa: na encosta e na margem ela sobe, desce e se inclina com o que há sob as pontas. Quatro
## alturas por quadro, só para quem puxa uma peça, está perto da câmera e se mexeu (na margem medida, sempre).
var _pulled_box := AABB()
var _trailed_at: Variant = null ## onde a pessoa estava na última conta; null: refazer
func _trail_held() -> void:
	if _pulled == null or _held == null or not _held.visible:
		return
	var place: Transform3D = _pulled
	if _footing > 0.0 and (_has_probe or Grid.hilly()):
		if transform == _trailed_at and not _has_probe:
			return
		_trailed_at = transform
		var box := _pulled_box
		var mid := box.get_center()
		var back := floor_under(Vector3(mid.x, 0.0, box.position.z))
		var front := floor_under(Vector3(mid.x, 0.0, box.end.z))
		var left := floor_under(Vector3(box.position.x, 0.0, mid.z))
		var right := floor_under(Vector3(box.end.x, 0.0, mid.z))
		var along := (front - back) / maxf(box.size.z, 0.001)
		var across := (right - left) / maxf(box.size.x, 0.001)
		for axis in 3:
			place.basis[axis].y += place.basis[axis].x * across + place.basis[axis].z * along
		place.origin.y += (front + back) * 0.5 + (place.origin.x - mid.x) * across + (place.origin.z - mid.z) * along
	else:
		_trailed_at = null
	if not _held.transform.is_equal_approx(place):
		_held.transform = place


## A altura do chão num ponto do corpo (`at` nas unidades dele), contada dos pés. #1188: dentro de casa é o piso do andar; na rua, a encosta, com
## o que a pessoa está acima dela (a escada, a laje).
func floor_under(at: Vector3) -> float:
	var point := transform * at
	var plane := _on_plane()
	var indoors := house_around.is_valid()
	var y: Variant = ground_probe.call(point) if _has_probe and not indoors and not in_air() else NAN
	var ground := float(y) if y is float and not is_nan(y) else (plane.y if indoors else _carried(plane, point).y)
	return (ground - position.y) / maxf(scale.y, 0.01)


func _reparent_held(parent: Node3D) -> void:
	if _held.get_parent() != parent:
		_held.get_parent().remove_child(_held)
		parent.add_child(_held)


## #47 (ADR-0081): a peça levada no tamanho e no lugar que o motor descreve. Sem ponto de uso, fica a forma genérica de `set_held_look`.
func set_held_design(design: Dictionary) -> void:
	if not _held_design.is_empty() and int(_held_design.get("id", 0)) == int(design.get("id", 0)):
		return
	_held_design = design
	if _held != null:
		_held.mesh = DesignMesh.mesh_of(design)
		_held.material_override = null
		_held.set_meta("unit", 0.0)
	_refresh_held()


## Cor e forma do recipiente vindas do design (o renderizador lê `/designs/{id}` uma vez e repassa).
func set_held_look(shape: String, color: Color) -> void:
	held_color = color
	if not _held_design.is_empty(): # trocou de peça: volta para a mão, sem a medida da outra
		_held_design = {}
		_pulled = null
		if _held != null:
			_held.free()
			_held = null
			in_hands = _load
			_refresh_held()
	if _held != null:
		_held.mesh = Props.shape_mesh(shape, 0.14)
		_measure_load()
	_refresh_held()


## LOD "perto" (câmera bem próxima): ferramenta e objeto em uso na mão e rosto com expressão simples.
func set_detail(value: bool) -> void:
	if near_detail == value:
		return
	near_detail = value
	_sync_rig()
	_sync_props()
	_refresh_held()
	_refresh_face()


func _refresh_face() -> void:
	var expression := String(spec.get("expression", ""))
	var wants := near_detail and not bubble and not far_lod
	if wants and expression != _face_expression:
		if _face != null:
			_face.free()
		var iris: Color = _eye_color if _eye_color != null else Look.eyes_for(npc_id, _skin_color, _hair_base)
		_face = Props.face(_head, expression, iris, _hair_mesh.material_override.albedo_color.darkened(0.15), String(spec.get("stage", "adult")), _skin_mesh.material_override,
			float(spec.get("age", 30)))
		_face_expression = expression
		_blink = 1.0
	if _face != null:
		_face.visible = wants
	var beard_kind := int(_style.get("beard", 0))
	if wants and beard_kind > 0:
		if _beard == null:
			_beard = _part(_head, NpcMesh.beard(beard_kind == 2), _hair_mesh.material_override, Vector3.ZERO)
			_beard.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		_beard.mesh = NpcMesh.beard(beard_kind == 2)
		_beard.material_override = _hair_mesh.material_override
		_beard.visible = true
	elif _beard != null:
		_beard.visible = false


func set_action(new_action: int, labels, p_use_pose: String = "") -> void:
	_frozen_at = Vector3.INF # #611: deitar ou levantar em pausa também acha o chão de novo
	_pose_due = true
	action = new_action
	use_pose = p_use_pose
	pose = p_use_pose if UseMotion.has(p_use_pose) else Anim.pose_for(new_action, p_use_pose) # #315: a pose de cada uso da casa
	label_text = labels.label_for(new_action) if labels != null else ""
	_refresh_label()
	_sync_props()


## #315: a animação do uso em curso do corpo do jogador ("" solta; vale por cima da pose da ação enquanto o motor diz que dura).
func set_use_motion(name: String) -> void:
	var next := name if UseMotion.has(name) else ""
	if next == use_motion:
		return
	use_motion = next
	_pose_due = true
	_sync_props()


## A pose que o corpo desenha parado: a do uso do jogador, senão a da ação (ou a do objeto em uso).
func base_pose() -> String:
	return use_motion if use_motion != "" else pose


## #315: chega ao lugar do uso andando (em `seconds`), em vez de aparecer nele; ao parar vira para `rest_yaw`.
func glide_to(target: Vector3, seconds: float) -> void:
	walk = null
	_leave_aside()
	_from = position
	_to = target
	_t = 0.0
	_duration = maxf(seconds, 0.05)
	_rate0 = -1.0


## Longe da câmera os NPCs são só tronco e cabeça (sem braços, pernas nem sombra): 500 NPCs fluidos.
func set_far(value: bool) -> void:
	if far_lod == value:
		return
	far_lod = value
	_calm = false # de longe não se vira para o rumo: de perto outra vez, vira
	_pose_due = true
	_refresh_thought()
	_sync_rig()
	for arm in _arms:
		arm.visible = not value
	_show_parts()
	if skin != null:
		skin.step_back(value)
	for part in _shadow_parts:
		part.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF if value else GeometryInstance3D.SHADOW_CASTING_SETTING_ON
	_shade_head()
	if not worn_outer.is_empty():
		_sync_coat() # #361: longe a casca some e o tronco veste a cor do agasalho
	if value:
		_reset_pose()
	elif skin != null: # #1188: as peças do boneco voltaram a se desenhar: some com elas já, sem esperar a pose
		skin.sync()


## Bolha de longe: esconde corpo e pernas e mostra uma esfera na cor da camisa (nada de animar nem sombrear).
func set_bubble(value: bool) -> void:
	if bubble == value:
		return
	bubble = value
	_pose_due = true
	if skin != null:
		skin.step_back(value or far_lod) # quem já era a figura de longe continua sendo
	_refresh_thought()
	_sync_rig()
	_show_parts()
	if value:
		if _bubble_node == null:
			_bubble_node = MeshInstance3D.new()
			_bubble_node.mesh = _shared_mesh("bubble", func():
				var m := SphereMesh.new()
				m.radius = 0.35
				m.height = 0.7
				m.radial_segments = 8
				m.rings = 4
				return m)
			var material := _shared_mat(_shirt.albedo_color.lightened(0.15))
			_bubble_node.material_override = material
			_bubble_node.position.y = 0.4
			_bubble_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			add_child(_bubble_node)
		_bubble_node.visible = not blurred
		_reset_pose()
	elif _bubble_node != null:
		_bubble_node.visible = false
	if skin != null and not value: # #1188: como em `set_far`: some com as peças do boneco já
		skin.sync()


## #232: fase, peso e corrida da passada do rig ([] sem rig, ou no ar: quem voa não pisa): o tempo dos passos do corpo do jogador.
func step_state() -> Array:
	if aloft or _rig == null or not _rig.active:
		return []
	return [_rig.phase, _rig.gait, _rig.run]


## #230: o rig só existe para quem está perto, é o corpo do jogador ou a prévia; ao sair de cena (longe/bolha) os nós são liberados.
func _sync_rig() -> void:
	if _body == null:
		return
	var want := (near_detail or driven or full_rig) and not far_lod and not bubble
	if not want and _rig != null and (far_lod or bubble):
		_rig.deactivate(self, true)
		_rig = null
		return
	var on: bool = _rig != null and _rig.active
	if want == on:
		return
	_calm = false # #1129: com o rig o pé alcança a célula vizinha: olha o chão de novo
	if want:
		if _rig == null:
			_rig = Rig.new()
		_rig.activate(self)
	else:
		_rig.deactivate(self, false)
	_pose_due = true
	_reset_pose() # #589: o desenho do outro esqueleto (a pelve baixa do rig sobre as pernas simples) não fica até o LOD posar de novo


## Altura do chão sob o pé que vai `ahead` à frente, relativa ao corpo (unidades do boneco): o pé sobe o degrau e desce a rampa. Com o
## chão medido, o mais alto do calcanhar à ponta (#589: a ponta do pé que chega ao degrau já pisa nele, não entra nele).
const HEEL := 0.05 ## #592: a do sapato desenhado (`NpcMesh.shoe`): 6 mm a menos na ponta e o pé entrava na quina do degrau
const TOE := 0.126
## #589: chão plano sob o corpo (sem a sonda e com a rota do motor sem desnível, ou parado): `foot_ground` dá 0 em todo ponto, e o rig
## pula as consultas extras do pé e da barra (o custo por pose fica o de antes do #589 na rua plana).
var _flat_walk: RefCounted = null
var _flat_route := true
func ground_flat() -> bool:
	if probing():
		return false
	return _route_flat()


func _route_flat() -> bool:
	if walk == null or walk.done:
		return true
	if walk != _flat_walk:
		_flat_walk = walk
		_flat_route = true
		for point in walk.points:
			if absf(point.y - walk.points[0].y) > 0.0001:
				_flat_route = false
				break
	return _flat_route


## #589: a sonda do chão vale aqui: há sonda e (sem zona) em todo lugar, ou o corpo está numa célula com relevo.
func probing() -> bool:
	return _has_probe and _footing > 0.0 and (ground_zone == null or _in_relief)


func foot_ground(ahead: float, across: float = 0.0) -> float:
	if power != null and power.climb != null and power.climb.mode != "": # #953
		return power.climb.rise(Vector3(across, 0.0, ahead))
	var raw := 0.0
	var route: bool = walk != null and not walk.done
	var d: float = walk.fraction(world_tick) * walk.total if route else 0.0
	if probing():
		var fwd := Vector3(sin(rotation.y), 0.0, cos(rotation.y))
		var lateral := Vector3(cos(rotation.y), 0.0, -sin(rotation.y)) * across * scale.x # o pé do lado dele (`across`, unidades)
		var high := -INF
		for along in [ahead - HEEL, ahead, ahead + TOE * 0.5, ahead + TOE]: # a soleira estreita cabia entre o meio e a ponta
			var y: Variant = ground_probe.call(position + fwd * along * scale.x + lateral)
			if not y is float or is_nan(y): # chão plano ali (rua, lote): a altura da rota naquele ponto
				y = _base_y + (_route_dy(d, along) if route else 0.0)
			high = maxf(high, float(y))
		raw = (high - position.y) * _footing
	elif route:
		raw = _route_dy(d, ahead)
	return clampf(raw / maxf(scale.y, 0.01), -BodyPose.MAX_STEP, BodyPose.MAX_STEP)


## #592: até onde (unidades do boneco, à frente do corpo) o pé do lado `across` pode ir sem a ponta entrar num móvel de `near_pieces`; INF =
## livre. O limite fica parado no mundo: o pé que já pisou encurtado não desliza. Só o corpo do jogador, que chega ao móvel andando solto.
func foot_room(across: float) -> float:
	var room := INF
	var into := Transform2D(-rotation.y, Vector2(position.x, position.z)).affine_inverse()
	for rect: Rect2 in near_pieces:
		var there: Rect2 = into * Rect2(rect.position * Grid.CELL, rect.size * Grid.CELL)
		if there.position.x < (across + SHOE_HALF) * scale.x and there.end.x > (across - SHOE_HALF) * scale.x and there.end.y > 0.0:
			room = minf(room, there.position.y / scale.x - TOE)
	return maxf(room, 0.0)


func _route_dy(d: float, ahead: float) -> float:
	return BodyPose.route_height(walk.points, walk.along, d + ahead * scale.x) - BodyPose.route_height(walk.points, walk.along, d)


func _sync_props() -> void:
	var shows_tool := pose == "work" and near_detail and _tool_kind != "" and _tool_ready and use_motion != "retch" or _chopping # quem passa mal apoia as mãos nos joelhos
	if shows_tool or _tool != null:
		_get_tool().visible = shows_tool
	if (pose == "sleep" and use_bed) or _bed != null:
		_get_bed().visible = pose == "sleep" and use_bed
	if pose == "power" or _aura != null:
		_get_aura().visible = pose == "power"
	if _talks() or _bubble != null:
		_get_bubble().visible = _talks()
	var asleep := pose == "sleep" or UseMotion.asleep(base_pose()) # #315: o cochilo sentado também
	if asleep or _zzz != null:
		_get_zzz().visible = asleep


func enable_bed(enabled: bool) -> void:
	use_bed = enabled
	_pose_due = true
	_sync_props()


func set_display_name(value: String) -> void:
	display_name = value
	_refresh_label()


func set_label(text: String) -> void:
	label_text = text
	_refresh_label()


func _refresh_label() -> void:
	if _label == null and not (_selected or _hovered):
		return
	var label := _get_label()
	var shown: String = Registry.shown_name(npc_id, display_name) # #209: quem possui não lê o nome que não sabe
	label.text = ("%s\n%s" % [shown, label_text]) if shown != "" else label_text
	label.visible = (_selected or _hovered) and not is_self and not labels_muted and not _card


## #1225: o nome desliza para a esquerda até sair de trás da ficha (`rect`, na tela); retângulo vazio = volta ao lugar.
func name_clear_of(rect: Rect2) -> void:
	if _label == null:
		return
	var shift := 0.0
	var camera := get_viewport().get_camera_3d() if rect.has_area() and _label.visible else null
	if camera != null and not camera.is_position_behind(_label.global_position):
		var zoom := camera.get_camera_projection().y.y if camera.projection == Camera3D.PROJECTION_PERSPECTIVE else 1.0
		var unit := _label.pixel_size * zoom * get_viewport().get_visible_rect().size.y / 2.0 # px de tela por px do texto (`fixed_size`)
		var text_size := _label.font if _label.font != null else ThemeDB.fallback_font
		var half := text_size.get_multiline_string_size(tr(_label.text), HORIZONTAL_ALIGNMENT_CENTER, -1, _label.font_size).x / 2.0 * unit
		shift = shift_for(camera.unproject_position(_label.global_position), half, rect) / unit
	if absf(shift - _label.offset.x) > 0.5:
		_label.offset.x = shift


## Quanto (px, negativo = para a esquerda) o texto de meia largura `half` centrado em `at` anda para não ficar atrás de `rect`. A pessoa
## inteira atrás da ficha não muda nada: o nome fica com ela.
static func shift_for(at: Vector2, half: float, rect: Rect2) -> float:
	var area := rect.grow(NAME_GAP)
	if at.y < area.position.y or at.y > area.end.y or at.x + half <= area.position.x or at.x - half >= area.position.x:
		return 0.0
	return area.position.x - at.x - half


## AD-197p: o corpo do próprio jogador: sem nome, ação nem anel sobre ele (quem joga já sabe quem é).
var is_self := false


## #538: o alto do corpo (unidades do mundo, do piso ao topo da cabeça): o móvel até essa altura barra quem anda.
func body_top() -> float:
	return (_head.position.y + 0.2) * scale.y


## AD-197r: na 1ª pessoa a câmera fica na altura dos olhos: a própria cabeça (o cabelo, o chapéu, o rosto, a barba) não se desenha.
## #538: em vez de sumir (e levar a sombra junto), a cabeça vai para a camada OWN_HEAD_LAYER, que só a câmera da 1ª pessoa não vê: a
## sombra dela fica no chão, e nada da cabeça entra na tela, nem a peça trocada depois (chapéu novo, barba: `apply_observable`).
const OWN_HEAD_LAYER := 1 << 19
func set_first_person(on: bool) -> void:
	_head.visible = true
	_first_person = on
	_own_head_layers()
	_refresh_thought()


func _own_head_layers() -> void:
	for node in _head.find_children("*", "GeometryInstance3D", true, false):
		(node as VisualInstance3D).layers = OWN_HEAD_LAYER if _first_person else 1


## #271: o balão sobre a cabeça. O motor diz o que a pessoa faz ou vai fazer (`thought`: o uso do catálogo, a conversa, o "ir até") e o humor (emoção dominante do catálogo:
## nome e cor); o cliente só desenha, sem regra própria. Um Label3D de tamanho fixo na tela por linha, criado só para quem tem o que dizer e refeito só quando o texto muda.
const THOUGHT_FONT := 20
## #1410: o balão nasce no alto da cabeça de agora (em pé, sentado, deitado, criança), não numa altura fixa; antes 1,8 unidade = 2,7 m do
## chão, uns 90 cm acima da cabeça, solto no meio da rua. O texto é de tamanho fixo na tela: o que o separa da cabeça também é em pixels.
const THOUGHT_HEAD_CLEAR := 0.22 ## do meio da cabeça ao alto do cabelo e do chapéu mais alto (unidades do boneco)
const THOUGHT_LINE_PX := 26.0 ## pixels de texto entre a linha da ação e a do humor
const THOUGHT_BASE_PX := 17.0 ## do ponto no alto da cabeça ao meio da linha de baixo: meia linha e um respiro
var thought_text := ""
var mood_text := ""
var mood_color := ""
var _first_person := false
var _thought: Label3D
var _mood_tag: Label3D
static var hud_rects: Array = [] ## #274: os retângulos (tela) que o HUD cobre (cartão do corpo, relação, barra de ação); o balão de quem está atrás deles sobe para o topo do cartão, em vez de sumir atrás
var _hud_lift := 0.0 ## px que o balão sobe para sair de trás do HUD


func set_thought(text: String, mood_name: String = "", color_hex: String = "") -> void:
	if text == thought_text and mood_name == mood_text and color_hex == mood_color:
		return
	thought_text = text
	mood_text = mood_name
	mood_color = color_hex
	if text != "":
		if _thought == null:
			_thought = _thought_label(Color("ffffff"))
		_thought.text = text
	if mood_name != "":
		if _mood_tag == null:
			_mood_tag = _thought_label(Color.WHITE)
		_mood_tag.text = "● " + mood_name
		_mood_tag.modulate = Color(color_hex) if color_hex != "" else Color("d8d8d8")
	_place_thought()
	_refresh_thought()


## O ponto do balão no ator: logo acima da cabeça como ela está agora. Com o balão de conversa (#642) ou o nome à vista, acima deles.
func thought_anchor() -> Vector3:
	var head: Transform3D = _body.transform * _head.transform
	var at := head.origin + Vector3(0, THOUGHT_HEAD_CLEAR * _head.scale.y, 0)
	if _bubble != null and _bubble.visible:
		at.y = maxf(at.y, Props.BALLOON_AT.y + Props.BALLOON_CENTER.y + Props.BALLOON_SIZE.y)
	if label_visible():
		at.y = maxf(at.y, _label.position.y)
	return at


## As duas linhas do balão (ação e humor) no lugar de agora, para cima da cabeça: o humor embaixo, a ação sobre ele, as duas levantadas por `_hud_lift`.
func _place_thought() -> void:
	if _body == null:
		return
	var at := thought_anchor()
	var base := _hud_lift + THOUGHT_BASE_PX + (THOUGHT_LINE_PX if label_visible() else 0.0)
	if _mood_tag != null:
		_mood_tag.position = at
		_mood_tag.offset = Vector2(0, base)
	if _thought != null:
		_thought.position = at
		_thought.offset = Vector2(0, base + (THOUGHT_LINE_PX if mood_text != "" else 0.0))


## #274: quanto subir o balão (px) para não ficar atrás do cartão do HUD: a cabeça (`at`, tela) dentro de algum retângulo, ou a poucas linhas dele, sobe até o topo do retângulo mais duas linhas. 0 fora.
static func lift_for(at: Vector2, rects: Array, line_px: float) -> float:
	for entry in rects:
		var rect: Rect2 = (entry as Rect2).grow(6.0)
		if rect.has_point(at) or rect.has_point(at - Vector2(0, line_px * 2.0)):
			return at.y - rect.position.y + line_px * 2.0
	return 0.0


func _process(_delta: float) -> void:
	if _body == null or (thought_text == "" and mood_text == ""):
		set_process(false) # o motor liga o `_process` de todo ator novo: sem balão não há o que fazer por quadro
		return
	_place_thought() # a cabeça muda de lugar com a pose (#1410)
	var camera := get_viewport().get_camera_3d()
	var line: Label3D = _mood_tag if _mood_tag != null else _thought
	var at := to_global(line.position)
	if camera == null or camera.is_position_behind(at):
		return
	var lift := lift_for(camera.unproject_position(at), hud_rects, THOUGHT_LINE_PX)
	if not is_equal_approx(lift, _hud_lift):
		_hud_lift = lift
		_place_thought()


func _thought_label(color: Color) -> Label3D:
	var label := _text(Vector3.ZERO, THOUGHT_FONT, color)
	label.fixed_size = true
	label.pixel_size = NAME_PIXEL_SIZE
	label.outline_size = 8
	label.no_depth_test = false
	return label


func _refresh_thought() -> void:
	var shown := not bubble and not far_lod and not _first_person and not labels_muted
	set_process(shown and (thought_text != "" or mood_text != "")) # #274: só quem tem balão à vista confere se o HUD o cobre
	if _thought != null:
		_thought.visible = shown and thought_text != ""
	if _mood_tag != null:
		_mood_tag.visible = shown and mood_text != ""
	if _bubble != null:
		_bubble.visible = _talks()


## #642: o balão de conversa à vista: conversando e com o corpo à vista de perto (como o balão do pensamento; longe, na bolha ou na
## figura sem pose, não se lê e só custaria desenho).
func _talks() -> bool:
	return pose == "socialize" and not bubble and not far_lod and not _first_person


func set_self(value: bool) -> void:
	is_self = value
	if _ring != null:
		_ring.visible = _ring_shown()
	_refresh_label()


## AD-197s2: o corpo do jogador visto de cima dentro de casa (3ª pessoa sobre o telhado) leva um anel discreto para se achar no meio da gente.
var marked := false


func set_marked(on: bool) -> void:
	if on == marked:
		return
	marked = on
	if _ring != null or on:
		_get_ring().visible = _ring_shown()


func _ring_shown() -> bool:
	return ((_selected or _hovered) and not is_self) or marked


## AD-197s2: na 1ª pessoa quem está colado no olho não se desenha (só o desenho; o motor não muda).
func set_eye_hidden(on: bool) -> void:
	visible = not on


func label_visible() -> bool:
	return _label != null and _label.visible


func label_text_shown() -> String:
	return _label.text if _label != null else ""


const SPREAD_S := 0.35 ## #616: o rearranjo sem ritmo do relógio (pausado, ou sem o NpcRenderer): o passo de antes


## Novo lugar dentro da mesma célula (outro chegou ou saiu): anda até lá em `seconds` reais (#616: o NpcRenderer dá o passo da pessoa
## no ritmo do relógio; antes 0,35 s fixos, 2,6 m/s a 1×). No meio de um passo, o passo continua de onde o corpo está desenhado (antes
## só o destino mudava e o corpo saltava a fração já andada da diferença).
func set_spread(offset: Vector3, seconds: float = SPREAD_S) -> void:
	if offset.is_equal_approx(spread):
		return
	spread = offset
	if walk != null: # andando pela rota: o lugar na célula vale na chegada
		return
	if frozen: # pausado: parado aparece no lugar; no meio de um passo, o passo (que o relógio parado segura) termina nele
		_to = _place()
		if _t >= 1.0:
			position = _carried(_to, _to + aside)
		return
	_from = _on_plane()
	_from = _carried(_from, _from - aside)
	_to = _place()
	_duration = maxf(seconds, 0.001)
	_rate0 = -1.0
	_t = 0.0


## O lugar do corpo na célula. #308: fora do centro ele pisa a encosta dali, não a altura do centro; na gruta (`spread` desce), o piso é um só.
func _place() -> Vector3:
	var at := Grid.to_world(cell) + spread
	return Grid.on_ground(at, spread.y) if on_hills and Grid.hilly() and spread.y >= 0.0 else at


## #308: já no lugar na célula, sem andar até ele.
func settle_on_hill() -> void:
	position = _place()
	_ground_y = NAN
	_from = position
	_to = position
	_t = 1.0


var avoid := Vector3.ZERO ## AD-197r: desvio (só desenho) de quem anda ao redor de quem está parado; some nas pontas do trecho
var aloft := false ## #653: no ar por poder (`power.air`: voo, salto, amarra): a altura é a do motor, o chão embaixo não puxa o corpo; sem faixa da rua, desvio nem fila
var avoid_goal := Vector3.ZERO
var aside := Vector3.ZERO ## #653: o passo para o lado de quem dá passagem no vão (`npc_renderer._give_way`), por cima do lugar dele; só desenho
var aside_goal := Vector3.ZERO
var post_way: Array = [] ## #653: da entrada do lugar de trabalho ao posto em que a pessoa está (`npc.post_route`): sai por onde veio
var _arrive_at := Vector3.ZERO ## #653: `spread` seguido sem salto enquanto a caminhada termina


## #653: pode dar um passo para o lado. Quem dorme, está sentado, deitado ou de joelhos num uso, voa, ou é conduzido pelo jogador, não.
func can_step_aside() -> bool:
	var still := base_pose()
	return not driven and not aloft and still != "sleep" and String(spec.get("sick_pose", "")) != "bed" and UseMotion.base_of(still) in ["", UseMotion.STAND]


## #653: sai de onde está desenhado para outro lugar: o passo para o lado passa a fazer parte do ponto de partida.
func _leave_aside() -> void:
	if aside != Vector3.ZERO:
		_calm = false
	aside = Vector3.ZERO
	aside_goal = Vector3.ZERO


## Rumo de quem anda agora (para onde desviar do lado): o da rota, ou o do passo; ZERO parado.
func heading_now() -> Vector3:
	if walk != null and not walk.done:
		return walk.heading
	return _to - _from if _t < 1.0 else Vector3.ZERO


## O ponto do trecho sem o desvio (para onde a rota/o passo o levaria): base do desvio de AD-197r.
func base_position() -> Vector3:
	if walk != null and not walk.done:
		return walk.position
	return _from.lerp(_to, _t)


## #1192: o corpo que um impacto move (`loose_people.gd`). `routed`: a posição é a do trajeto do motor; `loose`: o corpo solto que o desenha; `sway`: o
## quanto pende de pé (eixo × ângulo, no mundo); `stepping`: dá passos para se equilibrar.
var routed := false
var stepping := false
var loose = null
var sway := Vector3.ZERO


## #1163: corre rápido demais para o olho comum: some, e quem o mostra é o rastro (`speed_streaks.gd`).
var blurred := false:
	set(value):
		if blurred == value:
			return
		blurred = value
		_show_parts()
		if _held != null:
			_refresh_held()
		if skin != null: # #1188
			skin.sync()


## O que se desenha dele, num lugar só: a troca de vista não traz de volta quem corre borrado.
func _show_parts() -> void:
	_body.visible = not (blurred or bubble)
	if blurred and _rig != null:
		_rig._pelvis.visible = false # a pose seguinte o devolve
	for leg in _legs:
		leg.visible = not (blurred or bubble or far_lod)
	if _bubble_node != null:
		_bubble_node.visible = bubble and not blurred


## #1188: some a partir desta distância (0 = nunca): a do corpo caído no chão.
var seen_u := 0.0


## O trajeto acabou: o corpo fica onde o motor o deixou; só anda se o lugar dele é outro (a célula mudou enquanto ele caía).
func leave_route() -> void:
	_calm = false
	_frozen_at = Vector3.INF
	_pose_due = true
	if walk != null or driven:
		_from = position
		_to = position
		_t = 1.0
		return
	var home := _place() if not has_use_boxes and get_meta("indoors", false) == false else _to
	if Vector2(home.x - position.x, home.z - position.z).length() < Grid.CELL:
		home = position
	_from = position
	_to = Vector3(home.x, position.y if not Grid.hilly() else home.y, home.z)
	_duration = maxf(_from.distance_to(_to) / Grid.units(1.1), 0.05)
	_rate0 = -1.0
	_t = 0.0


## De pé, o corpo inteiro pende em volta dos pés.
func _lean_out() -> void:
	var angle := sway.length()
	var axis := (basis.orthonormalized().inverse() * sway).normalized()
	var turn := Basis(axis, angle)
	_body.transform = Transform3D(turn, Vector3.ZERO) * _body.transform
	for leg in _legs:
		leg.transform = Transform3D(turn, Vector3.ZERO) * leg.transform
	for i in 2: # os braços abrem para se equilibrar
		if _rig != null and _rig.active and _rig.holds(i): # a que segura algo fica nele
			continue
		_arms[i].rotation.z += (-1.0 if i == 0 else 1.0) * minf(angle * 3.0, 1.1)


var driven := false: ## AD-197k: o corpo do jogador anda solto pela posição fina (o delta da grade não o puxa ao centro da célula)
	set(value):
		driven = value
		aimed = false
		forget_near()
		_sync_rig() # #230: o corpo do jogador é sempre articulado


## AD-197k: a posição fina (células, absoluta) do corpo do jogador; vira para onde anda.
const SLIDES := 0.6 ## rad
## `facing`: o rumo que quem joga pede (células); ZERO = fica virado como está; INF = para onde anda. #1361: a correção do motor o punha de lado ao frear.
func set_fine(at: Vector2, facing := Vector2.INF) -> void:
	if routed:
		return
	var plane := _on_plane()
	var to := _carried(plane, Vector3(at.x * Grid.CELL, plane.y, at.y * Grid.CELL))
	var heading := Vector3(to.x - position.x, 0.0, to.z - position.z)
	walk = null # #222: o corpo do jogador anda pela posição fina, nunca pela rota do motor desenhada
	_leave_aside()
	if heading.length() > 0.001:
		var way := Vector2(heading.x, heading.z)
		if facing != Vector2.INF and (facing == Vector2.ZERO or absf(way.angle_to(facing)) < SLIDES): # mais torto que isso, desliza por uma parede: olha para onde vai
			way = facing
		if way != Vector2.ZERO:
			rotation.y = lerp_angle(rotation.y, atan2(way.x, way.y), 0.35)
		# #222: só marca "andando" (a pose de passo) sem interpolar de volta da posição anterior: antes o _from velho puxava o
		# corpo para trás a cada quadro e o passo saía em trancos
		_from = to
		_to = to
		_duration = 0.15
		_t = 0.0
		if heading.length() > Grid.units(SkipVeil.OWN_M) and veil == null and visible:
			SkipVeil.arrive(self) # #782: o motor o pôs longe (o pulo do tempo); a câmera vai junto, e ele aparece aos poucos
	var rise := to.y - plane.y # #308: o plano da rota sobe com a encosta, e o que a margem do rio desceu vai junto
	position = Vector3(to.x, position.y + rise, to.z) # #611: na margem, a altura é a do chão medido até o próximo quadro medir de novo
	_base_y += rise
	_ground_y += rise
	cell = Vector2i(floori(at.x), floori(at.y))


## `real_time` (#660): o passo previsto do corpo do jogador e a correção dele duram segundos reais de tela; o ritmo do mundo não os alonga nem
## encurta (ao sair da conversa o ritmo medido sobe de ~0 a 1×: na proporção dele, o passo acabava num quadro só).
func move_to(new_cell: Vector2i, duration: float, real_time := false) -> void:
	if driven:
		return
	cell = new_cell
	_leave_aside()
	_from = _on_plane()
	_to = _place()
	_duration = maxf(duration, 0.001)
	_rate0 = 0.0 if real_time else -1.0
	_t = 0.0
	dash_hours = 0.0
	if frozen: # pausado (passo manual): sem caminhada, o NPC aparece no destino
		position = _to
		_t = 1.0
		SkipVeil.put(self, _from) # #782: as primeiras mudanças do pulo chegam com o relógio ainda parado


## #1361: quem corre sem rota (o corpo solto de outro jogador) anda até `new_cell` em `hours` horas de mundo, no relógio do motor: ele conta uma célula a cada
## tanto, e entre duas ninguém sabe mais. `bend`: a esquina por onde passa quando a reta entraria numa parede.
var dash_hours := 0.0 ## 0 = o passo de sempre
var _dash_tick := 0.0
var _bend := Vector3.INF
var _bend_t := 0.0
func dash_to(new_cell: Vector2i, hours: float, bend := Vector3.INF) -> void:
	walk = null
	move_to(new_cell, 1.0)
	if driven or frozen:
		return
	dash_hours = maxf(hours, 0.0000001)
	_dash_tick = world_tick
	_bend = bend
	if bend != Vector3.INF:
		var first := _from.distance_to(bend)
		_bend_t = clampf(first / maxf(first + bend.distance_to(_to), 0.001), 0.001, 0.999)


func dashing() -> bool:
	return dash_hours > 0.0 and _t < 1.0 and walk == null and not driven and not routed


## O caminho do último trecho corrido, enquanto a notícia seguinte ainda pode chegar; 0 para quem não vem correndo.
func dash_reach() -> float:
	if dash_hours <= 0.0 or walk != null or driven or routed or world_tick - _dash_tick > dash_hours * 2.0:
		return 0.0
	return _from.distance_to(_to) if _bend == Vector3.INF else _from.distance_to(_bend) + _bend.distance_to(_to)


func _dash(dt: float) -> void:
	_t = clampf((world_tick - _dash_tick) / dash_hours, 0.0, 1.0)
	var a := _from
	var b := _to
	var part := _t
	if _bend != Vector3.INF:
		if _t < _bend_t:
			b = _bend
			part = _t / _bend_t
		else:
			a = _bend
			part = (_t - _bend_t) / (1.0 - _bend_t)
	var at := a.lerp(b, part)
	_draw_at(_on_slope(at) if Grid.hilly() else at, b - a if a.distance_squared_to(b) > 0.0001 else Vector3.ZERO, dt)


## #653/#660: o motor segura o mundo (a conversa, a janela aberta) com a pessoa no meio de um passo: ela para em pé, em vez de ficar a marcar
## passo no lugar ou de pernas abertas. O corpo do jogador (`driven`, ou o passo previsto dele, no tempo real) não é segurado.
const HELD_RATE := 0.1 ## segundos de mundo por segundo real; o passo mais lento do jogo é 1
func held() -> bool:
	return world_rate > 0.0 and world_rate * 3600.0 < HELD_RATE and world_share >= 1.0 and not driven and (walk != null or _rate0 != 0.0)


func is_moving() -> bool:
	if is_instance_valid(carrier): # #869: no colo, quem anda é quem o leva
		return false
	if routed:
		return stepping
	if seated:
		return false
	return _t < 1.0 or (walk != null and not walk.done) or aside != aside_goal


## Rota do motor (células, início da viagem, chegada em ticks). A mesma rota já em curso não recomeça. False se não dá.
func set_route(cells: Array, start: float, arrival: float, heights: Dictionary = {}) -> bool:
	if walk != null and walk.same(cells, start, arrival):
		return true
	var next = RouteWalk.new()
	var via := PackedVector3Array()
	if walk != null and cells.size() > 1: # #838: acaba a perna de antes; em linha reta cortava as paredes
		via = walk.tail_to(cells)
		if via.is_empty():
			via = walk.back_to(cells)
	elif cells.size() > 1 and post_way.size() > 2 and post_way[0] == cells[0]: # #653: do posto à entrada do trabalho, por onde veio
		for i in range(post_way.size() - 2, 0, -1):
			via.append(Grid.to_world(post_way[i]))
	if not next.setup(cells, start, arrival, position, heights, via):
		walk = null
		return false
	_leave_aside()
	post_way = []
	walk = next
	_arrive_at = Vector3.ZERO
	_t = 1.0
	return true


func clear_route() -> void:
	walk = null


var ride: Dictionary = {} ## #1426: o lugar de quem dirige no modelo do veículo (`VehicleRider`)
var seated := false ## #296: ao volante: quem põe o corpo é o carro (`CarLayer`), não a célula nem a rota


## Ao volante: sentado em `at`, virado para `yaw` e inclinado com o banco (`pitch`, a ladeira), até `leave_seat`.
func sit_in(at: Vector3, yaw: float, pitch := 0.0, p_ride: Dictionary = {}) -> void:
	ride = p_ride
	if not seated:
		seated = true
		walk = null
		set_use_motion(String(ride.get("pose", "sit")))
	position = at
	rotation.y = yaw
	rotation.x = pitch


## Desceu do carro: em pé na célula onde o motor o tem.
func leave_seat() -> void:
	if not seated:
		return
	seated = false
	set_use_motion("")
	rotation.x = 0.0
	settle_on_hill()


func set_selected(selected: bool) -> void:
	_selected = selected
	if _ring != null or selected or _hovered:
		_get_ring().visible = _ring_shown()
	_refresh_label()


## #642: o cartão desta pessoa (a dica do mouse) está à vista: a etiqueta do nome some enquanto isso (o mesmo texto não aparece duas vezes).
func set_card(on: bool) -> void:
	if on == _card:
		return
	_card = on
	_refresh_label()


func set_hovered(hovered: bool) -> void:
	_hovered = hovered
	if _ring != null or hovered or _selected:
		_get_ring().visible = _ring_shown()
	_refresh_label()


var on_hills := true ## #308: falso dentro da casa em foco (as peças dela são montadas no plano)


## #308: o ponto `to` com a mesma altura ACIMA do chão que `from` tem (o corpo que anda de lado na encosta sobe e desce com ela).
func _carried(from: Vector3, to: Vector3) -> Vector3:
	if not on_hills or not Grid.hilly():
		return to
	var here := Grid.lift_at(from.x, from.z)
	if from.y < here - UNDER_HILL: # na galeria da gruta o piso é um só: não segue a encosta de cima
		return Vector3(to.x, from.y, to.z)
	return Vector3(to.x, from.y + Grid.lift_at(to.x, to.z) - here, to.z)


## #308: a altura acima do chão do corpo e das duas pontas do passo em curso (para voltar a elas quando o relevo muda).
func heights_above() -> Vector3:
	var plane := _on_plane() # #611: sem o que a margem do rio desceu: quem a mede é o próximo quadro
	return Vector3(plane.y - Grid.lift_at(plane.x, plane.z), _from.y - Grid.lift_at(_from.x, _from.z), _to.y - Grid.lift_at(_to.x, _to.z))


func stand_above(above: Vector3) -> void:
	if not on_hills:
		return
	position.y = Grid.lift_at(position.x, position.z) + above.x
	_calm = false # #1129: quem descansa olha o chão de novo
	_ground_y = NAN
	_frozen_at = Vector3.INF
	_from.y = Grid.lift_at(_from.x, _from.z) + above.y
	_to.y = Grid.lift_at(_to.x, _to.z) + above.z
	if walk != null:
		walk.relift()


## #308: o ponto do passo entre `_from` e `_to` na altura do chão (com a altura a mais de cada ponta: escada, laje).
func _on_slope(at: Vector3) -> Vector3:
	if not on_hills or not Grid.hilly():
		return at
	var above := lerpf(_from.y - Grid.lift_at(_from.x, _from.z), _to.y - Grid.lift_at(_to.x, _to.z), _t)
	return Grid.on_ground(at, above)


## #869: no colo de `carrier`, de frente para ele; ou às costas, virado para onde ele vai. O chão e o passo são os dele.
func _in_arms() -> void:
	var ahead := Vector3(sin(carrier.rotation.y), 0.0, cos(carrier.rotation.y)) * (-1.0 if on_back else 1.0)
	var at: Vector3 = carrier.position + (ahead * LAP_AHEAD + Vector3.UP * LAP_UP) * carrier.scale.y
	var yaw: float = carrier.rotation.y + (0.0 if on_back else PI)
	_calm = false
	if position != at or rotation.y != yaw:
		transform = Transform3D(Basis(Vector3.UP, yaw).scaled(Vector3.ONE * snappedf(scale.x, SCALE_STEP)), at)


## Movimento (posição e rumo): roda todo quadro para todo NPC, assim a caminhada dura exatamente o passo do servidor.
func advance_motion(dt: float, plain := false) -> void:
	_drawn = true
	if routed or seated: # #1192: um impacto o move, quem o põe no lugar é `loose_people.gd`, pelo trajeto do motor; #296: ao volante, é o carro
		return
	if carrier != null:
		if is_instance_valid(carrier) and carrier.visible:
			_in_arms()
			return
		carrier = null
	# #1129: parado, assentado e sem nada mudado desde o último quadro: não há conta a refazer (com véu, só quando é ele quem pede)
	if _calm and (plain or veil == null) and avoid == avoid_goal and _halted() \
			and transform == _calm_at and _frozen_at == _calm_at.origin and aloft == _calm_aloft:
		return
	_calm = false
	# #782: `plain` é o próprio véu pedindo o movimento de sempre. #1129: quem está parado e à vista não tem o que saltar: não passa pela conta
	if not plain and (veil != null or (world_leaps and not at_rest())):
		SkipVeil.step(self, dt)
		return
	if frozen:
		if _has_probe and (position != _frozen_at or _footing != (0.0 if in_air() else 1.0)): # #611: com o mundo em pausa também se pisa no chão (o mundo nasce pausado)
			_on_ground()
			_trail_held()
			_pose_due = true
		return
	if avoid != avoid_goal:
		avoid += (avoid.lerp(avoid_goal, minf(1.0, dt * 10.0)) - avoid).limit_length(_sideways(dt))
		if avoid.is_equal_approx(avoid_goal):
			avoid = avoid_goal
	var step_aside := Vector3.ZERO
	if aside != aside_goal:
		step_aside = aside
		aside = aside.move_toward(aside_goal, _sideways(dt))
		step_aside = aside - step_aside
	if walk != null:
		walk.step(world_tick)
		if _arrive_at != spread: # #653: o fim da rota é o lugar dele na célula, não o centro dela por dentro de quem já chegou
			_arrive_at = spread if walk.arriving <= 0.0 else _arrive_at.move_toward(spread, _sideways(dt))
		var heading_to: Vector3 = walk.heading
		var turning := _draw_at(_route_point(), heading_to if not far_lod and heading_to.length_squared() > 0.0001 else Vector3.ZERO, dt)
		if _has_probe:
			_on_ground(dt)
		if _pulled != null:
			_trail_held()
		if _has_probe:
			if walk.done and not turning:
				_calm_down()
		return
	if dash_hours > 0.0 and _t < 1.0:
		_dash(dt)
	elif _t < 1.0: # #653: no tempo do mundo (a duração foi feita no ritmo da largada; parado ou sem relógio na largada, no tempo real)
		if _rate0 < 0.0: # o ritmo lido no quadro (o mesmo relógio que deu a duração; o de antes do 1º quadro podia ser de outro mundo)
			_rate0 = world_rate
		_t = minf(1.0, _t + (dt * world_rate / _rate0 if _rate0 > 0.0 else dt) / _duration)
		var heading := _to - _from
		var at := _from.lerp(_to, _t) + avoid * sin(PI * _t) + aside
		if heading.length() > 0.5: # passo de verdade: desvia para a direita no meio e volta ao lugar no fim
			at += Vector3(-heading.z, 0, heading.x).normalized() * VEER * sin(PI * _t)
		if Grid.hilly(): # #308: no plano, nenhuma conta a mais por quadro
			at = _on_slope(at)
		_draw_at(at, heading if heading.length() > 0.01 and not far_lod else Vector3.ZERO, dt)
	elif step_aside != Vector3.ZERO: # quem está parado não grava nada: somar zero todo quadro refazia o corpo inteiro da vila parada
		position = _carried(position, position + step_aside)
	if _has_probe:
		_on_ground(dt)
	if _pulled != null:
		_trail_held()
	if _has_probe:
		if _t >= 1.0:
			_calm_down()


## #1129: guarda como ficou quem está parado no plano: enquanto nada disto mudar, `advance_motion` não refaz nada. Na margem do rio
## (`_in_relief`) o chão é medido todo quadro, como antes. `_frozen_at` cai quando a ação ou o terreno mudam (#611).
var _calm := false
var _calm_at := Transform3D.IDENTITY
var _calm_aloft := false
func _calm_down() -> void:
	if ground_zone == null or _in_relief or avoid != avoid_goal or _footing != (0.0 if in_air() else 1.0) or not at_rest():
		return
	_calm = true
	_calm_at = transform
	_calm_aloft = aloft


## #1129/#653: nada a andar: sem passo a dar nem passo para o lado por acabar, e com a rota (se há) já andada até o lugar dele na célula.
func _halted() -> bool:
	if aside != aside_goal:
		return false
	return _t >= 1.0 if walk == null else (walk.done and world_tick >= walk.done_at and _arrive_at == spread)


## #1129: parado no lugar dele, e desenhado nele. Enquanto for assim, nada nele salta.
func at_rest() -> bool:
	if not _halted():
		return false
	if walk == null:
		return true
	var at := _route_point()
	return position.x == at.x and position.z == at.z


const FACED := 0.002 ## radianos (0,1°): daqui para o rumo certo não se vê
const SCALE_STEP := 0.00001 ## a escala lida de volta da transformação perde a última casa: arredondada, não anda sozinha com o tempo


## #653: a posição e o giro deste quadro numa gravação só, e nenhuma se nada mudou: cada uma, mesmo com o valor igual, refaz a transformação do
## corpo e de todas as peças (#1129; a altura do chão medido não conta como mudança: quem a põe é `_on_ground`). `heading` ZERO: não gira.
## True se ainda está a virar. O corpo só tem giro em Y e escala igual nos três eixos.
func _draw_at(at: Vector3, heading: Vector3, dt: float) -> bool:
	if heading != Vector3.ZERO:
		var facing := atan2(heading.x, heading.z)
		if absf(angle_difference(rotation.y, facing)) > FACED:
			var yaw := lerp_angle(rotation.y, facing, minf(1.0, dt * 10.0))
			transform = Transform3D(Basis(Vector3.UP, yaw).scaled(Vector3.ONE * snappedf(scale.x, SCALE_STEP)), at)
			return true
	if at != _on_plane():
		position = at
	return false


## O ponto desenhado de quem está na rota: o dela, com o desvio, o lugar na célula perto do fim (#653) e o passo para o lado.
func _route_point() -> Vector3:
	var at: Vector3 = walk.position + aside
	if avoid != Vector3.ZERO:
		at += avoid * walk.taper
	if walk.arriving > 0.0:
		at += _arrive_at * walk.arriving
	return _carried(walk.position, at) if Grid.hilly() else at # #308: o que ele anda de lado sobe e desce com a encosta


## #660: o que o corpo anda de lado neste quadro (AVOID_MPS), em unidades, no tempo do mundo (sem relógio, no real).
func _sideways(dt: float) -> float:
	return Grid.units(AVOID_MPS) * (dt * world_rate * 3600.0 if world_rate > 0.0 else dt)


## À vista ou não, pelo dono da cena; quem está fora do desenho pelo pulo (#782) segue fora até voltar.
func show_if(on: bool) -> void:
	wanted = on
	visible = on and (veil == null or veil.phase != SkipVeil.GONE)


## #782: o que falta andar (unidades) e não cabe no passo de gente: a rota inteira que resta ou o passo corrido até a célula. O passo que
## dá tempo de se ver (uma célula por segundo no mundo sem jogador) não conta.
func trip_left() -> float:
	if walk != null:
		return 0.0 if walk.done else walk.total * (1.0 - walk.fraction(world_tick))
	if _t >= 1.0 or _from.distance_to(_to) <= Grid.units(SkipVeil.RUN_MPS) * _duration:
		return 0.0
	return position.distance_to(_to)


## #782: fora do desenho: vai direto para onde o motor diz, sem o atraso de quem andou até a rota nem o passo a dar.
func settle(dt: float) -> void:
	_leave_aside()
	_ground_y = NAN # #308: a altura do lugar novo é medida de novo (encosta, margem)
	if walk != null:
		walk.from_tick = walk.start_tick - walk.lead / walk.pace
		walk.early = 0.0 # #653: já na hora do motor: nada a devolver, nem passagem a esperar
		walk.give = 0.0
		walk.halt = 0.0
		if frozen: # em pausa `advance_motion` não anda a rota: sem isto a pessoa voltava no lugar velho e saltava ao retomar
			walk.step(world_tick)
			_draw_at(_route_point(), Vector3.ZERO, dt)
	else:
		_t = 1.0
		_draw_at(_to, Vector3.ZERO, dt)
	advance_motion(dt, true)


## #782: quanto o relógio da rota já passou de onde o corpo parado pela pausa está (unidades): o que ele saltaria ao retomar.
func route_gap() -> float:
	if not frozen or walk == null:
		return 0.0
	walk.step(world_tick)
	return Vector2(walk.position.x - position.x, walk.position.z - position.z).length()


## #782: o lugar do corpo na cena: sumindo ou fora do desenho pelo pulo, é para onde ele vai, não onde ainda se vê.
func spot() -> Vector3:
	return position if veil == null or walk != null else _to


## #782: põe o corpo num lugar sem passo (a casa em foco); no pulo, some de onde estava em vez de saltar.
func place(to: Vector3) -> void:
	if routed:
		_from = to
		_to = to
		return
	var was := position
	position = to
	_from = to
	_to = to
	_t = 1.0
	if (world_skips and _drawn) or veil != null:
		SkipVeil.put(self, was)


## #589: com o chão medido (`ground_probe`: a rampa, o degrau, a soleira), o corpo vai na altura média do chão entre os pés (meia passada
## atrás e à frente; o rig ainda desce o quadril o que o pé de apoio mais baixo pede); os pés acham o deles (`foot_ground`). Sem a sonda, a altura é a da rota do motor.
const GROUND_SPAN := 0.15 ## unidades do boneco: meia passada
const LYING_REACH := 0.9 ## #611: unidades do boneco: do meio do corpo deitado à cabeça e aos pés
func _on_ground(dt := INF) -> void: # sem `dt` (mundo em pausa): assenta na hora
	var here := Vector2i(floori(position.x / Grid.CELL), floori(position.z / Grid.CELL))
	if here == _dry_cell and _frozen_at != Vector3.INF and _footed and _footing == 1.0 and is_nan(_ground_y) and not aloft and (not in_air() if Grid.hilly() else position.y <= 0.0001):
		_frozen_at = position # #653: na rua, longe da margem: nada a perguntar até mudar de célula (ou o terreno mudar: `_frozen_at` cai)
		return
	_dry_cell = NO_CELL
	var footing := 0.0 if in_air() else 1.0
	if _footing != footing:
		_footing = move_toward(_footing, footing, dt / FOOTING_S) if _footed else footing
	_footed = true
	if _footing <= 0.0: # no ar a altura é a do motor: o chão embaixo não puxa o corpo nem estica a perna
		position.y = _on_plane().y
		_ground_y = NAN
		_in_relief = false
		_frozen_at = position
		return
	if ground_zone != null: # no jogo: só nas células com relevo (fora delas o chão é o plano da rota; uma consulta por quadro)
		_in_relief = not ground_zone.is_empty() and (ground_zone.has(here) or _reaches_relief())
		if not _in_relief:
			if _dry_around(here):
				_dry_cell = here
			if not is_nan(_ground_y): # #611: saiu da margem: de volta ao plano da rota
				position.y = _on_plane().y
				_ground_y = NAN
			_frozen_at = position
			return
	_base_y = _on_plane().y
	var fwd := Vector3(sin(rotation.y), 0.0, cos(rotation.y)) * GROUND_SPAN * scale.x
	var side := Vector3(cos(rotation.y), 0.0, -sin(rotation.y)) * LEG_X * scale.x
	var high := -INF
	var sum := 0.0
	var n := 0
	var at_points := [position - fwd, position, position + fwd, position - side, position + side]
	var now := base_pose()
	var lying := _lies(now) or String(spec.get("sick_pose", "")) == "bed"
	if lying: # #611: o corpo inteiro no chão, da cabeça aos pés: quem dorme na rua junto da margem não fica com a cabeça na terra
		for part in [-1.0, -0.66, -0.33, 0.33, 0.66, 1.0]:
			at_points.append(position + fwd * (LYING_REACH / GROUND_SPAN) * part)
	for k in at_points.size():
		var y: Variant = ground_probe.call(at_points[k])
		var h: float = _base_y # plano ali (rua, lote): a altura da rota
		if y is float and not is_nan(y):
			n += 1
			h = float(y)
		high = maxf(high, h)
		if k < 3:
			sum += h
	if n == 0:
		position.y = _base_y
		_ground_y = NAN
		_frozen_at = position
		return
	if lying: # #611: assenta onde a malha encosta: a quina baixa sob o tronco não o deixa no ar por causa do chão alto sob os pés
		var rests := _resting_points()
		if not rests.is_empty():
			high = -INF
			for at: Vector3 in rests:
				var y: Variant = ground_probe.call(position + at)
				high = maxf(high, (float(y) if y is float and not is_nan(y) else _base_y) - at.y)
	# no rig cada pé acha o chão dele (`foot_ground`, com o lado do pé) e o quadril desce até o que pisa mais baixo: o corpo vai na média
	# do pé de trás ao da frente (sobe o degrau aos poucos). Sem o rig (a perna inteira) e deitado, o corpo fica no mais alto do chão sob
	# ele: nada dele entra no chão, nem a perna do lado da rua na beira da margem (#589); e ajoelhado também
	# (em pausa também: a pose não é refeita, as pernas não acham o chão de cada pé)
	position.y = sum / 3.0 if _rig != null and _rig.active and not lying and not frozen and UseMotion.base_of(now) != UseMotion.KNEEL else high
	if _footing < 1.0:
		position.y = lerpf(_base_y, position.y, _footing)
	_ground_y = position.y
	_frozen_at = position


const NO_CELL := Vector2i(-2147483648, 0)
var _dry_cell := NO_CELL ## #653: a célula de agora, se nem ela nem as vizinhas têm relevo: o pé não passa das vizinhas


func _dry_around(at: Vector2i) -> bool:
	if ground_zone.is_empty():
		return true
	for x in range(at.x - 1, at.x + 2):
		for z in range(at.y - 1, at.y + 2):
			if ground_zone.has(Vector2i(x, z)):
				return false
	return true


## #611/#698: não pisa no chão: no ar por poder (`aloft`), ou a rota ou o andar o põe acima do plano (o telhado por cima do qual se passa a pé).
## #308: na serra a altura conta a partir do chão da encosta; quem está bem abaixo dele (a galeria da gruta) também não pisa na margem.
func in_air() -> bool:
	if not Grid.hilly() or not on_hills:
		return aloft or (position.y > 0.0001 and _on_plane().y > 0.0001)
	var above := _on_plane().y - Grid.lift_at(position.x, position.z)
	return aloft or above > 0.001 or above < -UNDER_HILL


const UNDER_HILL := 0.5 ## #308: unidades abaixo do chão da encosta em que o corpo já está na gruta
const FOOTING_S := 0.15 ## quem pousa na margem ou sai voando dela passa de uma altura à outra neste tempo, sem tranco (o leito fica até 33 cm abaixo do plano)
var _footing := 1.0 ## 1 = apoiado no chão, 0 = no ar
var _footed := false ## já houve um quadro: quem aparece no ar ou no chão nasce assim, sem passagem


## #611: o pé que pisa passa da célula do centro do corpo: quem sai da água tinha o de trás ou o da frente ainda sobre a descida, até
## 2,6 cm no ar. Só para quem se vê de perto (o rig): os outros seguem com uma consulta.
const STEP_REACH := 0.35 ## unidades do boneco: meia passada e a ponta do pé
const SIDE_REACH := 0.12
func _reaches_relief() -> bool:
	if _rig == null or not _rig.active:
		return false
	var along := Vector3(sin(rotation.y), 0.0, cos(rotation.y)) * STEP_REACH * scale.x
	var across := Vector3(cos(rotation.y), 0.0, -sin(rotation.y)) * SIDE_REACH * scale.x
	return (ground_zone.has(Grid.to_cell(position + along + across)) or ground_zone.has(Grid.to_cell(position + along - across))
		or ground_zone.has(Grid.to_cell(position - along + across)) or ground_zone.has(Grid.to_cell(position - along - across)))


## #611: os pontos mais baixos do corpo deitado no chão, por fatia do comprimento e por lado (do ator ao ponto, no mundo). Mede a malha uma
## vez, com a pose já assentada e só na margem (`_on_ground`); vazio enquanto ela muda ou se há cama.
const REST_SLICES := 12
var bare_floor := false ## deitado sem cama (`UseMotion.lie`)
var _resting_key: Array = []
var _resting: Array[Vector3] = []
func _resting_points() -> Array[Vector3]:
	if not bare_floor or _blend < 1.0 or _rest_key.is_empty() or not is_inside_tree():
		return []
	var key := [_rest_key, rotation.y, scale]
	if key == _resting_key:
		return _resting
	_resting_key = key
	var lows := {}
	var width := 2.0 * LYING_REACH / REST_SLICES
	var inv := global_transform.affine_inverse()
	for part: MeshInstance3D in ClipProbe.body_meshes(self):
		var xf: Transform3D = inv * part.global_transform
		for p in ClipProbe.mesh_points(part.mesh):
			var at: Vector3 = xf * p
			var slice := Vector2i(floori(at.z / width), 0 if at.x < 0.0 else 1)
			if not lows.has(slice) or at.y < (lows[slice] as Vector3).y:
				lows[slice] = at
	_resting.clear()
	for at: Vector3 in lows.values():
		_resting.append(transform.basis * at)
	return _resting


## #611: o corpo no plano da rota do motor: a posição de agora sem o que o chão medido (`_on_ground`) desceu ou subiu. É dela que saem o
## passo e a posição fina novos (senão a descida da margem ia junto e o corpo saía dela afundado).
func _on_plane() -> Vector3:
	if is_nan(_ground_y) or not is_equal_approx(position.y, _ground_y):
		return position
	return Vector3(position.x, _base_y, position.z)


## Pose: só quando o NPC está à vista; `dt` pode ser o tempo acumulado de quadros pulados.
func animate(dt: float) -> void:
	if frozen:
		if _pose_due and not far_lod and not bubble:
			_pose_still()
		elif skin != null and not far_lod and not bubble: # #1188: em pausa a câmera anda e a malha segue o tamanho na tela
			skin.check()
		return
	_clock += dt
	if not far_lod and not bubble:
		if power != null and power.climb != null: # #953
			dt = power.due(dt)
			if dt == 0.0:
				return
		_animate(dt)
		_pose_due = false


## #1002: o mundo nasce em pausa: quem aparece ou muda nela recebe a pose uma vez, já assentada (sem mistura e sem o relógio andar), e os
## quadros seguintes não a refazem. No meio de um passo o ritmo fica como está.
const SETTLE_S := 1.0
func _pose_still() -> void:
	_last_effective = ""
	_blend = 1.0
	_face_now()
	if _has_probe:
		_on_ground()
	_animate(0.0 if is_moving() or power != null else SETTLE_S)
	if _has_probe and _lies(_last_effective): # deitado, o corpo assenta onde a malha encosta: só com a pose pronta
		_on_ground()
	_pose_due = false


## #1002: em pausa não há quadros para virar aos poucos: o corpo parado já fica no rumo a que `_animate` o levaria.
func _face_now() -> void:
	var still := base_pose()
	if is_moving():
		return
	if not is_nan(rest_yaw):
		rotation.y = rest_yaw
	elif still == "work" and not is_nan(work_yaw):
		rotation.y = work_yaw
	elif face_point != Vector3.INF and still != "sleep" and String(spec.get("sick_pose", "")) != "bed":
		var to := face_point - position
		if to.length() > 0.2:
			rotation.y = atan2(to.x, to.z)


func advance(dt: float) -> void:
	advance_motion(dt)
	animate(dt)


## Chamado todo quadro pelo dono da cena: movimento sempre; pose só quando `due` (o tempo pulado se acumula). True se está parado e assentado:
## é a maioria da cidade, e a pergunta de `advance_motion` é feita já aqui (#653), sem uma chamada por pessoa.
func tick(dt: float, near: bool, due: bool) -> bool:
	var rests: bool = _calm and walk == null and _t >= 1.0 and veil == null and avoid == avoid_goal and aside == aside_goal \
			and transform == _calm_at and _frozen_at == _calm_at.origin and aloft == _calm_aloft
	if not rests:
		advance_motion(dt)
	if not near:
		_anim_accum = 0.0
		return rests
	_anim_accum += dt
	if due:
		pose_now()
	return rests


var sprints := false ## #1188: corre mais que gente e é dos maiores na tela: posa em todo quadro (quem decide é o NpcRenderer)
var ran: Array = [] ## a medida disso: [quadro, onde estava, tick, m/s de mundo]
var posed_frame := -1000000 ## #564: quadro (do NpcRenderer) da última pose refeita: o LOD por tela sabe quem está atrasado


## #564: refaz a pose agora com o tempo acumulado desde a última (o passo não muda, só a frequência com que é desenhado).
func pose_now() -> void:
	animate(_anim_accum)
	_anim_accum = 0.0


## #692: de onde sai o efeito de poder ("hands", "chest", "eyes"), no mundo e relativo ao corpo.
func power_socket(socket: String) -> Vector3:
	return PowerBody.socket(self, socket)


## Postura pela emoção e pela doença, por cima da pose da ação: cabeça baixa, encolhido, duro ou leve.
func _apply_posture(effective: String) -> void:
	if effective == "sleep":
		return
	match String(spec.get("posture", "")):
		"down":
			_head.rotation.x += 0.35
			_body.rotation.x += 0.08
		"slump":
			_head.rotation.x += 0.25
			_body.rotation.x += 0.18
			_body.position.y -= 0.03
		"hunch":
			_body.position.y -= 0.04
			_body.rotation.x += 0.12
			_head.rotation.y = sin(_clock * 3.0) * 0.5
		"stiff":
			_arms[0].rotation.z = 0.15
			_arms[1].rotation.z = -0.15
		"light":
			_body.position.y += _bounce(sin(_clock * 4.0), 0.025)


## #611: o balanço do corpo de quem está de pé (alegre, na conversa, no choro). Com o rig ele dobra os joelhos e o pé fica no chão (subir o
## corpo com a perna já esticada erguia os pés 3 cm); na peça em uso e sem o rig o corpo sobe, como antes (descer entraria no assento).
## Andando, some com a passada: ela já sobe e desce o corpo, e o quadril mais baixo levava a canela de trás ao chão da margem.
func _bounce(wave: float, height: float) -> float:
	var up := absf(wave)
	return ((up - 1.0) * (1.0 - _rig.gait) if _rig != null and _rig.active and not has_use_boxes else up) * height


## #912: só apresentação. Quem está à toa ou andando, sem nada a que se virar, levanta os olhos para a rachadura, de tempos em tempos e cada um na sua hora (mais, quanto mais aberta);
## parado, vira-se para ela, e um em cada quatro aponta.
var gaze_at := Vector3.INF ## #1320: o ponto que os olhos acompanham (`render/gaze.gd`); INF = ninguém
var _gaze := Vector2.ZERO ## a volta (x) e a inclinação (y) da cabeça agora
const NECK := Vector2(1.0, 0.35)
var _glance_until := -1.0 ## #1361: até quando ele acompanha o que passou, antes de voltar a olhar quem está perto


## #1361: vira a cabeça para um ponto por `seconds`.
func glance(at: Vector3, seconds: float) -> void:
	gaze_at = at
	_glance_until = _clock + seconds


func glancing() -> bool:
	return _clock < _glance_until


## #1320: a cabeça acompanha `gaze_at` por cima da pose parada ou da caminhada, dentro do que o pescoço alcança.
func _look_to(effective: String, dt: float) -> void:
	var want := Vector2.ZERO
	if gaze_at != Vector3.INF and effective in ["idle", "walk"] and not guarding and combat_reaction == "" and _clock >= _strike_until:
		var to := gaze_at - position - Vector3(0, 0.95 * scale.y, 0)
		var flat := Vector2(to.x, to.z).length()
		var turn := angle_difference(rotation.y, atan2(to.x, to.z))
		if flat > 0.15 and absf(turn) < 2.0:
			want = Vector2(clampf(turn, -NECK.x, NECK.x), clampf(-atan2(to.y, flat), -NECK.y, NECK.y))
	elif _gaze == Vector2.ZERO:
		return
	_gaze = _gaze.lerp(want, 1.0 - exp(-5.0 * maxf(dt, 0.0)))
	if want == Vector2.ZERO and _gaze.length_squared() < 0.0001:
		_gaze = Vector2.ZERO
	_head.rotation.y += _gaze.x
	_head.rotation.x += _gaze.y


func _watch_sky(effective: String, dt: float) -> void:
	if sky_omen.w < 0.02 or not effective in ["idle", "walk"] or not base_pose() in ["idle", "walk"] or is_self or driven:
		return
	if face_point != Vector3.INF or not is_nan(rest_yaw) or not is_nan(work_yaw): # o corpo já tem para onde se virar
		return
	if guarding or combat_reaction != "" or _clock < _strike_until or gesture_playing() != "" or defense_playing() != "":
		return
	var turn_of_mine := fposmod(_clock * 0.09 + float(npc_id % 17) / 17.0, 1.0)
	var share := lerpf(0.3, 0.85, sky_omen.w)
	var k := smoothstep(0.0, 0.06, turn_of_mine) * (1.0 - smoothstep(share, share + 0.06, turn_of_mine))
	if k <= 0.0:
		return
	var there := atan2(sky_omen.x, sky_omen.z)
	var standing := effective == "idle" and not is_moving()
	if standing:
		rotation.y = lerp_angle(rotation.y, there, k * (1.0 - exp(-3.0 * maxf(dt, 0.0))))
	var turn := angle_difference(rotation.y, there)
	if absf(turn) > 2.0: # às costas: quem anda segue o caminho
		return
	_head.rotation.y = lerpf(_head.rotation.y, clampf(turn, -1.0, 1.0), k)
	_head.rotation.x = lerpf(_head.rotation.x, -0.5, k)
	if standing and npc_id % 4 == 0 and absf(turn) < 0.6 and sky_omen.w > 0.4:
		_arms[1].rotation.x = lerpf(_arms[1].rotation.x, -2.2, k)


func _reset_pose() -> void:
	_body.position = Vector3.ZERO
	_body.rotation = Vector3.ZERO
	_head.position = HEAD_AT
	_head.rotation = Vector3.ZERO
	for limb in _arms + _legs:
		limb.rotation = Vector3.ZERO
	for i in _legs.size():
		_legs[i].position = Vector3(LEG_X * (-1 if i == 0 else 1), hip_y, 0)
	_torso.scale = _torso_base
	if _rig != null and _rig.active:
		_rig.reset_joints()
	if _shirt.emission != Color.BLACK: # só o poder acende a roupa: não reenvia o material de 500 NPCs a cada quadro
		_shirt.emission = Color.BLACK


const STRIKE_TIME := 0.42 ## s do golpe (AD-197j, #234): antecipação (braço sobe), impacto (desce rápido) e recuo (volta)
const STRIKE_WINDUP := 0.4 ## fração do golpe na antecipação
const STRIKE_IMPACT := 0.6 ## fração em que o impacto termina e o recuo começa


## AD-197j: o golpe que o motor aceitou (ou tentou): o braço da frente desce no alvo.
func play_strike() -> void:
	_strike_until = _clock + STRIKE_TIME


## #234: a fase do golpe (k de 0 a 1): "windup" (antecipação), "impact" (impacto) ou "recover" (recuo).
static func strike_phase(k: float) -> String:
	return "windup" if k < STRIKE_WINDUP else ("impact" if k < STRIKE_IMPACT else "recover")


## #234: o braço da frente no golpe (rotação em x): sobe devagar, desce rápido, volta ao repouso.
static func strike_arm(k: float) -> float:
	if k < STRIKE_WINDUP:
		return lerpf(0.0, -2.6, k / STRIKE_WINDUP)
	if k < STRIKE_IMPACT:
		return lerpf(-2.6, 0.5, (k - STRIKE_WINDUP) / (STRIKE_IMPACT - STRIKE_WINDUP))
	return lerpf(0.5, 0.0, (k - STRIKE_IMPACT) / (1.0 - STRIKE_IMPACT))


func striking() -> bool:
	return _clock < _strike_until


const DEFENSE_TIME := {"dodge": 0.38, "block": 0.32, "hurt": 0.4, "recoil": 0.3} ## s de cada reação no corpo
var _defense := ""
var _defense_from := -1.0
var carrier: Node3D = null ## #869: quem leva este corpo no colo agora (o motor diz): a posição e o rumo são os dele
var raising := false ## #1369: tem um carro erguido sobre a cabeça: os braços para o alto
var carrying := false ## #869: leva alguém no colo: os braços à frente, também andando
const LAP_UP := 0.42 ## unidades do boneco adulto: o quanto os pés de quem vai no colo ficam acima do chão
var on_back := false ## #869: a segunda criança vai às costas, não no mesmo lugar da primeira
const LAP_AHEAD := 0.31 ## e à frente do peito de quem leva (as duas malhas não se cruzam)
var guarding := false ## #234: a guarda do motor vale agora (braços cruzados à frente)
var combat_reaction := "" ## #234: a reação de briga em curso que o motor projetou (retaliate, flee, callHelp, recoil; #1460: cower, argue, wary, watch, aid)
var combat_to: WeakRef = null ## #1460: quem ele encara enquanto dura (`combat_pose.gd`)
var combat_drawn := "" ## a postura desenhada e o quanto dela (0 a 1)
var combat_w := 0.0


## #234: reação do corpo ao golpe recebido: esquiva (desvia e agacha), bloqueio (braços à frente), ferida (tranco para trás)
## ou recuo (passo atrás).
func play_defense(kind: String) -> void:
	if not DEFENSE_TIME.has(kind):
		return
	_defense = kind
	_defense_from = _clock


func defense_playing() -> String:
	return _defense if _defense_from >= 0.0 and _clock < _defense_from + float(DEFENSE_TIME.get(_defense, 0.0)) else ""


func set_guard(on: bool) -> void:
	guarding = on


## #234: o que o motor projetou da briga deste NPC (campo opcional `combat` do observável). Fugir é correr; revidar é golpear;
## pedir ajuda é chamar (e correr); recuar é o passo atrás. Só reage quando a reação muda, e nunca no corpo do jogador.
func set_combat_reaction(kind: String) -> void:
	if kind == combat_reaction:
		return
	combat_reaction = kind
	if is_self:
		return
	running = kind == "flee" or kind == "callHelp"
	match kind:
		"retaliate":
			play_strike()
		"callHelp":
			play_gesture("call", 1.4)
		"recoil":
			play_defense("recoil")


## #222: o pulo que o motor deixou: o corpo sobe e desce em `air_s` segundos (parábola), pernas encolhidas no alto. #1441: a altura sai do tempo de mundo no ar, a mesma do motor.
## `hold_s`: o quanto as mãos na cerca o seguram no alto além do voo.
## `pace`: quantos segundos do relógio do corpo passam por segundo real (2×, 3×).
func play_jump(air_s: float, hold_s := 0.0, pace := NAN) -> void:
	var fell := air_s * (pace if not is_nan(pace) else (world_rate * 3600.0 if world_rate > 0.0 else 1.0))
	_jump_rise = Grid.units(9.81 * fell * fell / 8.0) / maxf(scale.y, 0.01)
	_jump_from = _clock
	_jump_at = position
	_jump_hold = hold_s
	_jump_air = maxf(0.15, air_s) + hold_s


## #1361: o motor respondeu ao pulo que a tela já começou: outra altura e outra duração, da mesma saída; 0 = não deixou, e o corpo volta ao chão.
func retime_jump(air_s: float, pace := 1.0) -> void:
	if _jump_from < 0.0 or _clock >= _jump_from + _jump_air:
		return
	var from := _jump_from
	var at := _jump_at
	play_jump(air_s if air_s > 0.0 else minf(_jump_air, maxf(2.0 * (_clock - from), 0.15)), _jump_hold if air_s > 0.0 else 0.0, pace)
	_jump_from = from
	_jump_at = at


## #224: gesto curto por cima da pose (o verbo que o motor aceitou: pegar, dar, beber, comer, empurrar a porta, subir, conversar,
## trabalhar). Toca igual em 1ª e 3ª pessoa; em 1ª as mãos sobem para dentro do quadro.
const GESTURES := ["reach", "give", "drink", "eat", "push", "climb", "talk", "work", "rest", "call", "chop", "hug", "kiss", "laugh", "argue", "plead", "lift", "putdown"]
var carries := false ## #1361: leva alguém nos braços (`carried_people.gd`)
var _gesture := ""
var _gesture_from := -1.0
var _gesture_len := 0.0
var running := false ## #224: o motor disse que o corpo corre (só o do jogador): passada mais larga e rápida, corpo inclinado


## `target` (ponto do mundo, opcional): onde a mão vai (o objeto pego/empurrado); sem ele usa o ponto típico do gesto à frente do corpo.
func play_gesture(kind: String, seconds: float = 0.9, target: Vector3 = Vector3.INF) -> void:
	if not kind in GESTURES:
		return
	_gesture_target = Vector3.INF if target == Vector3.INF else Basis(Vector3.UP, rotation.y).inverse() * (target - position) / maxf(scale.x, 0.01)
	_gesture = kind
	_gesture_from = _clock
	_gesture_len = maxf(0.2, seconds)
	_gesture_loop = false


var _gesture_loop := false ## #241: gesto em laço enquanto a ação do motor dura (cortar madeira...): peso constante, ciclo pelo relógio


## #241: o gesto da ação que ocupa o corpo, em laço por `seconds` reais (o fim vem do motor; `stop_gesture` corta antes).
func play_loop(kind: String, seconds: float) -> void:
	if not kind in GESTURES:
		return
	play_gesture(kind, seconds)
	_gesture_loop = true


func stop_gesture() -> void:
	_gesture_from = -1.0
	_gesture_loop = false


func gesture_playing() -> String:
	return _gesture if _gesture_from >= 0.0 and _clock < _gesture_from + _gesture_len else ""


## `amplitude` < 0: envelope em seno (corpo sem rig). O rig passa 1 e mistura por conta própria (envelope de platô).
func _apply_gesture(amplitude: float = -1.0) -> void:
	var t := (_clock - _gesture_from) / _gesture_len
	var k := sin(clampf(t, 0.0, 1.0) * PI) if amplitude < 0.0 else amplitude # sobe e volta
	match _gesture:
		"reach": # agacha e estende as duas mãos ao chão/à prateleira (pegar, recolher, encher o cântaro)
			_body.rotation.x = 0.55 * k
			_body.position.y = -0.08 * k
			_arms[0].rotation.x = -1.1 * k
			_arms[1].rotation.x = -1.3 * k
			_legs[0].rotation.x = 0.4 * k
			_legs[1].rotation.x = 0.4 * k
		"give": # estende a mão para a frente (guardar, devolver, comprar, vender)
			_arms[1].rotation.x = -1.55 * k
			_arms[0].rotation.x = -0.4 * k
			_body.rotation.x = 0.12 * k
		"drink": # leva a mão à boca e inclina a cabeça para trás
			_arms[1].rotation.x = -2.5 * k
			_arms[1].rotation.z = 0.35 * k
			_head.rotation.x = -0.3 * k
		"eat": # mão à boca, mastigando
			_arms[1].rotation.x = -2.2 * k + sin(_clock * 12.0) * 0.15 * k
			_arms[1].rotation.z = 0.3 * k
			_head.rotation.x = 0.1 * k
		"push": # empurra a porta com as duas mãos e dá um passo
			_arms[0].rotation.x = -1.6 * k
			_arms[1].rotation.x = -1.6 * k
			_legs[1].rotation.x = -0.4 * k
			_body.rotation.x = 0.15 * k
		"climb": # passos altos alternados (escada)
			_legs[0].rotation.x = -0.9 * maxf(0.0, sin(t * TAU * 2.0))
			_legs[1].rotation.x = -0.9 * maxf(0.0, -sin(t * TAU * 2.0))
			_arms[0].rotation.x = 0.5 * sin(t * TAU * 2.0)
			_arms[1].rotation.x = -0.5 * sin(t * TAU * 2.0)
			_body.position.y = 0.05 * absf(sin(t * TAU * 2.0))
		"talk": # gesticula com as mãos à frente
			_arms[0].rotation.x = -1.0 * k + sin(_clock * 6.0) * 0.25 * k
			_arms[1].rotation.x = -1.2 * k + cos(_clock * 5.0) * 0.3 * k
			_head.rotation.y = sin(_clock * 3.0) * 0.25 * k
		"work": # golpe de ferramenta para a frente
			_arms[1].rotation.x = -2.4 * k + sin(t * TAU * 2.0) * 0.8 * k
			_arms[0].rotation.x = -1.2 * k
			_body.rotation.x = 0.2 * k
		"rest": # deixa o corpo cair (deitar, sentar)
			_body.position.y = -0.1 * k
			_head.rotation.x = 0.3 * k
		"chop": # #241: golpe de machado em laço: as duas mãos sobem e descem juntas, o corpo acompanha
			var swing := BodyPose.chop_swing(_clock / BodyPose.CHOP_PERIOD)
			_arms[0].rotation.x = lerpf(-1.1, -2.9, swing) * k
			_arms[1].rotation.x = lerpf(-1.2, -3.0, swing) * k
			_body.rotation.x = lerpf(0.3, -0.12, swing) * k
			_legs[0].rotation.x = 0.12 * k
			_legs[1].rotation.x = -0.12 * k
		"hug": # #259: abraço: os dois braços à frente e para dentro, o corpo se inclina para o outro
			_arms[0].rotation.x = -1.35 * k
			_arms[1].rotation.x = -1.35 * k
			_arms[0].rotation.z = 0.55 * k
			_arms[1].rotation.z = -0.55 * k
			_body.rotation.x = 0.16 * k
			_head.rotation.z = 0.18 * k
		"kiss": # #259: beijo: o corpo e a cabeça se inclinam, uma das mãos sobe ao rosto do outro
			_body.rotation.x = 0.2 * k
			_head.rotation.x = 0.22 * k
			_head.rotation.z = -0.2 * k
			_arms[1].rotation.x = -1.2 * k
			_arms[0].rotation.x = -0.5 * k
		"laugh": # #259: risada: a cabeça vai para trás e o tronco sacode
			_head.rotation.x = -0.35 * k
			_body.rotation.x = -0.08 * k + sin(_clock * 15.0) * 0.05 * k
			_arms[0].rotation.x = -0.5 * k + sin(_clock * 15.0) * 0.18 * k
			_arms[1].rotation.x = -0.35 * k - sin(_clock * 15.0) * 0.18 * k
		"argue": # #259: discussão: braços agitados e a cabeça balançando
			_arms[0].rotation.x = -1.6 * k + sin(_clock * 9.0) * 0.6 * k
			_arms[1].rotation.x = -1.4 * k + cos(_clock * 8.0) * 0.6 * k
			_head.rotation.y = sin(_clock * 7.0) * 0.4 * k
			_body.rotation.x = 0.1 * k
		"plead": # #259: pedido de desculpa: as mãos juntas à frente, a cabeça baixa
			_arms[0].rotation.x = -1.15 * k
			_arms[1].rotation.x = -1.15 * k
			_arms[0].rotation.z = 0.35 * k
			_arms[1].rotation.z = -0.35 * k
			_head.rotation.x = 0.38 * k
			_body.rotation.x = 0.1 * k
		"lift", "putdown": # #1361: abaixa-se, passa os braços por baixo da pessoa e se ergue com ela; pousar é o contrário
			var low := (1.0 - smoothstep(0.35, 0.85, t) if _gesture == "lift" else smoothstep(0.1, 0.6, t)) * k
			_body.rotation.x = 0.6 * low - 0.06 * (k - low)
			_body.position.y = -0.1 * low
			_head.rotation.x = 0.2 * k
			for i in 2:
				_arms[i].rotation.x = lerpf(-1.15, -0.9, low) * k
				_legs[i].rotation.x = 0.45 * low
		"call": # #234: pedir ajuda: os dois braços para o alto, acenando
			_arms[0].rotation.x = -2.8 * k
			_arms[1].rotation.x = -2.9 * k
			_arms[0].rotation.z = -0.3 * k + sin(_clock * 11.0) * 0.35 * k
			_arms[1].rotation.z = 0.3 * k + sin(_clock * 11.0 + 1.0) * 0.35 * k
			_head.rotation.x = -0.25 * k


## #254: pisca a cada ~3,6 s (fase pela semente, para ninguém piscar junto); dormindo, de olhos fechados.
func _blink_eyes(asleep: bool) -> void:
	if _face == null or not _face.visible:
		return
	var cycle := fposmod(_clock + float(npc_id % 7) * 0.9, 3.6)
	var open := 0.12 if asleep else (1.0 if cycle > 0.16 else 1.0 - sin(cycle / 0.16 * PI) * 0.88)
	if absf(open - _blink) < 0.01:
		return
	_blink = open
	for eye in _face.get_meta("eyes", []):
		eye.scale.y = float(eye.get_meta("open", 1.0)) * open


## #1188: os olhos fechados de quem morreu, e sem respirar (`breathless`).
func shut_eyes() -> void:
	breathless = true
	_blink_eyes(true)


func _apply_defense() -> void:
	var t := (_clock - _defense_from) / float(DEFENSE_TIME[_defense])
	var k := sin(clampf(t, 0.0, 1.0) * PI)
	match _defense:
		"dodge": # desvia para o lado e agacha
			_body.rotation.z = 0.35 * k
			_body.position.x = 0.14 * k
			_body.position.y = -0.1 * k
			_legs[0].rotation.x = 0.35 * k
			_legs[1].rotation.x = 0.35 * k
		"block": # braços à frente, ombros encolhidos
			_arms[0].rotation.x = -1.7 * k
			_arms[1].rotation.x = -1.7 * k
			_body.rotation.x = 0.18 * k
		"hurt": # o tranco do golpe: corpo e cabeça para trás, braços soltos
			_body.rotation.x = -0.32 * k
			_head.rotation.x = -0.35 * k
			_arms[0].rotation.x = 0.7 * k
			_arms[1].rotation.x = 0.7 * k
		"recoil": # um passo atrás
			_body.rotation.x = -0.14 * k
			_legs[0].rotation.x = 0.35 * k
			_legs[1].rotation.x = -0.3 * k


var _jump_from := -1.0
var _hop := 0.0


## #1361: quanto (u) o corpo está desenhado acima do lugar dele: o pulo e o voo.
func air_lift() -> float:
	return (_hop + (power.lift if power != null else 0.0)) * scale.y


var _jump_air := 0.0 ## o voo e a parada
var _jump_hold := 0.0
var _jump_rise := 0.22 ## a altura do salto em unidades do boneco
var _jump_at := Vector3.ZERO ## #1441: de onde saiu: quem salta para a frente encolhe as pernas
const FENCE_TOP := 0.4 ## o alto da cerca de quintal (`ground_renderer._fence`)
const HOP_TUCK := 0.1


## #1441: o quanto o corpo já saiu do lugar neste pulo (0 = pula parado; 1 = 10 cm à frente).
func _jump_ahead() -> float:
	return Vector2(position.x - _jump_at.x, position.z - _jump_at.z).length() / Grid.units(0.1)


## Quanto as pernas sobem além do salto: parado no lugar, pouco; indo para a frente, o que falta para o pé passar limpo por cima de uma cerca de quintal.
func _jump_tuck(t: float) -> float:
	if not jump_over: # sem cerca: sobe esticado e dobra um pouco ao cair
		return STRETCH_TUCK * smoothstep(0.45, 0.8, t) * (1.0 - smoothstep(0.85, 1.0, t))
	return lerpf(HOP_TUCK, clampf(_jump_over(), HOP_TUCK, hip_y * TUCK_MAX), minf(_jump_ahead(), 1.0)) * smoothstep(0.0, 0.6, sin(t * PI))


const STRETCH_TUCK := 0.05
const LAND_S := 0.22 ## quanto o corpo leva para amortecer o pouso
const LAND_DIP := 0.1 ## em alturas do quadril: um joelho que cede, não um agachamento
var jump_over := true ## #1361: há cerca à frente: só então as pernas vão ao peito
const TUCK_MAX := 0.45 ## quanto da altura do quadril a perna encolhe sem o joelho dobrar até amassar
func _jump_over() -> float:
	return (FENCE_TOP + Grid.units(0.06)) / maxf(scale.y, 0.01) - _jump_rise * 0.8


## A perna curta não chega: as mãos na cerca erguem o corpo pelo que falta.
func _jump_push(t: float) -> float:
	if not jump_over:
		return 0.0
	return maxf(_jump_over() - hip_y * TUCK_MAX, 0.0) * minf(_jump_ahead(), 1.0) * smoothstep(0.0, 0.6, sin(t * PI))


var _strike_until := -1.0


## #612: deitado no chão sem cama, a cabeça e o quanto o corpo sobe ou desce para a malha encostar no chão sem entrar nele (`UseMotion.rest_head` e o
## tronco). Mede vértices só quando muda o que dá a forma (o cabelo, a cabeça, o chapéu, a barba, o porte); senão devolve o guardado.
var _rest_key: Array = []
var _rest: Array = []
func lying_rest() -> Array:
	if not is_inside_tree(): # fora da cena não há chão nem desenho a medir
		return [_head.rotation, 0.0]
	var key := [_hair_mesh.mesh, _hair_mesh.scale, _hair_mesh.visible, _head.scale, _head.rotation, _head.get_child_count(), _torso.scale.x, _torso.scale.z, # (a respiração só mexe no comprimento)
		_body.transform, is_visible_in_tree(), _hat.get_instance_id() if is_instance_valid(_hat) else 0]
	if key != _rest_key:
		_rest_key = key
		var inv := global_transform.affine_inverse()
		var torso := UseMotion._lowest(inv, [_torso])
		var rest := UseMotion.rest_head(self, inv)
		# #611: e desce até encostar: quem dorme na rua ficava 7 a 14 cm acima do chão (o eixo do corpo é o da cama, `UseMotion.lie`)
		var held := _head.rotation
		_head.rotation = rest[0]
		var head := UseMotion._lowest(inv, _head.find_children("*", "MeshInstance3D", true, false))
		_head.rotation = held
		_rest = [rest[0], -minf(head, torso)]
	return _rest


## #1249: como este corpo assenta na cama `boxes`: medido quando a cama, o corpo ou a roupa muda, não a cada quadro.
var _lie_boxes: Array = []
var _lie_key: Array = []
var _lie: Dictionary = {}
func bed_rest(boxes: Array, hip: float, k: float) -> Dictionary:
	var key := [k, hip, hip_y, _torso.mesh, _torso_base, _coat_node.mesh if _coat_node != null and _coat_node.visible else null, _hair_mesh.mesh, _hair_mesh.scale, _hair_mesh.visible, _head.scale,
		_head.get_child_count(), _hat.get_instance_id() if is_instance_valid(_hat) and _hat.visible else 0, _legs[0].get_child_count(), _body.get_child_count(), form, _rig != null and _rig.active]
	if key != _lie_key or not (is_same(boxes, _lie_boxes) or boxes == _lie_boxes):
		_lie_key = key
		_lie = BedRest.solve(self, boxes, hip, k)
	_lie_boxes = boxes
	return _lie


## A barra da roupa de quem está deitado numa peça medida: [giro, fundo] (`BedRest`); no chão, a de sempre.
func hem_on_bed() -> Vector2:
	return _lie.hem if not bare_floor and _lie.has("hem") and _lies(_last_effective) else Vector2(0.0, _torso_base.z)


## A pose que o motor pede é de deitado?
func lies_down() -> bool:
	return String(spec.get("sick_pose", "")) == "bed" or _lies(base_pose())


static func _lies(key: String) -> bool:
	return key == "sleep" or UseMotion.lying(key)


## #254: nós que a pose mexe; a troca de pose mistura o último desenho com a pose nova (sem estalo).
func _pose_nodes() -> Array[Node3D]:
	return [_body, _head, _arms[0], _arms[1], _legs[0], _legs[1]]


const POSE_BLEND_S := 0.28
const WORK_ALIGNED := 0.06 ## #673: quanto falta virar (rad) para o golpe já caber


func _animate(dt: float) -> void:
	if loose != null and loose.weight >= 1.0: # #1192: solto: quem o desenha é o corpo solto
		return
	var rig_on: bool = _rig != null and _rig.active
	if rig_on:
		probe_now = probing()
		flat_now = not probe_now and _route_flat()
		if power != null and power.climb != null and power.climb.mode != "": # #953: agarrado na parede ou no telhado (`aloft`): no lugar da sonda, a água em que pisa
			probe_now = power.climb.treading()
			flat_now = not probe_now
	var phase := _clock * 7.0 + float(npc_id)
	var lying: bool = String(spec.get("sick_pose", "")) == "bed"
	var still := base_pose()
	if power != null and power.climb != null and power.climb.mode != "" and (lying or _lies(still)): # #953: na parede e no telhado não há cama: fica agachado (`power_director`)
		lying = false
		still = "idle"
	var moving := is_moving() and still != "sleep" and not lying
	var effective := ("idle" if held() or (walk != null and walk.waiting and aside == aside_goal) else "walk") if moving else ("sleep" if lying else still) # segura no meio do passo: de pé, sem golpear a ferramenta fora do lugar
	if effective == "work" and aside != Vector3.ZERO: # #653: fora do lugar, a dar passagem: a ferramenta não acertaria a peça
		effective = "idle"
	if not is_moving() and not is_nan(rest_yaw): # #315: parou no lugar do uso: vira para onde a peça manda
		rotation.y = lerp_angle(rotation.y, rest_yaw, 1.0 - exp(-10.0 * maxf(dt, 0.0)))
		if effective == "work" and not is_nan(work_yaw) and absf(angle_difference(rotation.y, work_yaw)) > WORK_ALIGNED and not driven:
			effective = "idle" # #678: na bigorna junto da parede também: vira primeiro
	elif effective == "work" and not is_nan(work_yaw): # #673: junto da cerca ou da parede, vira primeiro e só então levanta a ferramenta
		if not aimed:
			rotation.y = lerp_angle(rotation.y, work_yaw, 1.0 - exp(-8.0 * maxf(dt, 0.0)))
		if absf(angle_difference(rotation.y, work_yaw)) > WORK_ALIGNED and not driven: # o rumo do jogador é da câmera (1ª pessoa): ele não espera
			effective = "idle"
	elif not is_moving() and face_point != Vector3.INF and effective != "sleep":
		var to := face_point - position
		if to.length() > 0.2:
			rotation.y = lerp_angle(rotation.y, atan2(to.x, to.z), 0.25)
	_axe_for_chop()
	refit_swing()
	var key := "idle" if (rig_on and effective == "walk") else effective
	if key != _last_effective:
		if _last_effective != "": # guarda o desenho do quadro anterior (ainda não zerado) para misturar com a pose nova
			_blend_rig = _drawn_rig
			_blend_lying = _lies(_last_effective) or _lies(key)
			_blend_from.clear()
			for node in _pose_nodes():
				_blend_from.append([node.rotation, node.position])
			_blend = 0.0
		_last_effective = key
		_use_w = 0.0
		if UseMotion.abed(key) != _abed: # #1249: na cama, sem chapéu e com o cabelo comprido recolhido
			_abed = not _abed
			if _hat != null:
				_hat.visible = _wears_hat()
			_fit_hair()
			if skin != null: # #1188
				skin.due = true
	_reset_pose()
	var own := UseMotion.drawn_here(key) # #315: o uso da casa desenha o corpo inteiro por cima da respiração parada
	_use_w = BodyPose.approach(_use_w, 1.0 if own else 0.0, UseMotion.BLEND_RATE, maxf(dt, 0.0))
	match "" if own else key: # com rig a caminhada é uma camada (abaixo), não uma pose
		"walk":
			var swing := sin(phase * 1.3)
			_legs[0].rotation.x = swing * 0.7
			_legs[1].rotation.x = -swing * 0.7
			_arms[0].rotation.x = -swing * 0.6
			_arms[1].rotation.x = swing * 0.6
			_body.position.y = absf(sin(phase * 1.3)) * 0.04
			_body.rotation.x = 0.08
		"sleep":
			UseMotion.lie(self, _own_bed_boxes()) # #589: deitado no topo medido da cama em uso ou da própria (colchão, travesseiro); as pernas junto ao quadril
			var zzz := _get_zzz()
			zzz.position = Vector3(0.1 + sin(_clock) * 0.05, 0.9 + fmod(_clock * 0.3, 0.6), 0)
			zzz.modulate.a = 1.0 - fmod(_clock * 0.3, 0.6) / 0.6
			_torso.scale.y = 1.0 + sin(_clock * 1.6) * 0.03
		"work":
			var low := float(swing().low) # #673: a vara comprida para antes do chão; o golpe curto fica no fim do arco
			var top := SwingRoom.ARM_HIGH if work_arc == SwingRoom.FULL else low - SwingRoom.SHORT_ARC
			_arc_top = move_toward(_arc_top, top, maxf(dt, 0.0) * 6.0) if driven else top
			_arms[1].rotation.x = lerpf(_arc_top, low, 0.5 + 0.5 * sin(phase * 1.1))
			_arms[0].rotation.x = -0.5
			_body.rotation.x = 0.15 + sin(phase * 1.1) * 0.05
			if near_detail and work_arc != SwingRoom.HANDS and _tool_kind != "": # #1188: o golpe se curva até o chão, com o corpo de lado e o rosto na peça
				var twist := Grips.twist(_tool_kind, 1.0 if main_hand() == 1 else -1.0, work_arc == SwingRoom.BRIEF)
				_body.rotation.x += Grips.bend(_tool_kind, _arms[1].rotation.x)
				_body.rotation.y = twist
				_head.rotation.y = -twist * 0.8
			_legs[0].rotation.x = 0.1
		"eat":
			_arms[1].rotation.x = -1.8 + sin(phase * 0.8) * 0.5
			_head.rotation.x = 0.12 + maxf(0.0, sin(phase * 0.8)) * 0.15
		"socialize":
			_head.rotation.y = sin(phase * 0.45) * 0.6
			_arms[0].rotation.x = -0.9 + sin(phase * 0.9) * 0.5
			_arms[1].rotation.x = -0.7 + cos(phase * 0.8) * 0.5
			_body.position.y = _bounce(sin(phase * 0.9), 0.02)
			var dots := 1 + int(_clock * 2.0) % 3
			if _bubble_dots != dots: # AD-189: o texto só muda quando o número de pontos muda (refazer o texto custa)
				_bubble_dots = dots
				_get_bubble().mesh = Props.talk_balloon(dots)
		"buy":
			_arms[1].rotation.x = -1.3
			_arms[0].rotation.x = -1.3
			_head.rotation.x = 0.1
		"steal": # furtivo: agachado, olha para os lados, um braço estendido e rápido para a frente
			_body.position.y = -0.06
			_body.rotation.x = 0.35
			_head.rotation.y = sin(phase * 0.9) * 0.9
			_arms[1].rotation.x = -1.4 + sin(phase * 2.2) * 0.25
			_arms[0].rotation.x = 0.3
			_legs[0].rotation.x = 0.45
			_legs[1].rotation.x = -0.2
		"cry": # cabeça baixa, mãos no rosto, ombros sacudindo
			_head.rotation.x = 0.45
			_arms[0].rotation.x = -2.3
			_arms[1].rotation.x = -2.3
			_arms[0].rotation.z = -0.35
			_arms[1].rotation.z = 0.35
			_body.position.y = _bounce(sin(phase * 2.6), 0.025)
			_body.rotation.x = 0.12
		"power":
			_body.position.y = 0.12 + sin(phase * 0.6) * 0.06
			_arms[0].rotation.z = 0.9
			_arms[1].rotation.z = -0.9
			_shirt.emission = Color(0.4, 0.7, 1.0) * (0.5 + 0.5 * sin(phase * 0.7))
			_get_aura().scale = Vector3.ONE * (1.0 + sin(phase * 0.7) * 0.08)
		_:
			_torso.scale.y = 1.0 + sin(phase * 0.4) * 0.015
			_head.rotation.y = sin(phase * 0.15) * 0.4
			_arms[0].rotation.x = sin(phase * 0.4) * 0.05
			_arms[1].rotation.x = -sin(phase * 0.4) * 0.05
	if own:
		UseMotion.apply(self, key, rig_on, _use_w)
	elif has_use_boxes and key != "sleep": # #589: a pose base no lugar do uso (comer em pé à mesa) recua da peça como as do uso
		UseMotion.settle(self, rig_on)
	if _rig != null and (not has_use_boxes or not own):
		_rig.side_x = 0.0 # o passo de lado do uso (UseMotion._clear_sides) acaba com ele
		_rig.step_x = 0.0
	if not UseMotion.lying(effective):
		_apply_posture(effective)
		_look_to(effective, dt)
		_watch_sky(effective, dt)
	var breath := 0.0 if breathless else sin(_clock * 1.7 + float(npc_id))
	_torso.scale *= Vector3(1.0 + 0.008 * breath, 1.0 + 0.014 * breath, 1.0 + 0.012 * breath) # respiração
	if rig_on:
		_rig.locomotion(self, dt, moving, effective == "sleep" or UseMotion.lying(effective))
	if effective == "walk" and running and not rig_on: # #224: correr: passada mais rápida e larga, corpo inclinado
		var stride := sin(_clock * 15.0 + float(npc_id))
		_legs[0].rotation.x = stride * 1.0
		_legs[1].rotation.x = -stride * 1.0
		_arms[0].rotation.x = -stride * 0.9
		_arms[1].rotation.x = stride * 0.9
		_body.rotation.x = 0.25
		_body.position.y = absf(stride) * 0.06
	if gesture_playing() != "": # por cima da pose: o gesto do verbo aceito
		if rig_on:
			_rig.gesture(self)
		else:
			_apply_gesture()
	elif carries: # #1361: o peso no colo: o corpo para trás e os dois braços por baixo
		_body.rotation.x -= 0.06
		if rig_on:
			_rig.cradle()
		else:
			for i in 2:
				_arms[i].rotation.x = -1.15
	_hop = 0.0
	if _jump_from >= 0.0 and _clock < _jump_from + _jump_air: # por cima da pose: o pulo
		var spent := _clock - _jump_from
		var t := (spent - clampf(spent - (_jump_air - _jump_hold) * 0.5, 0.0, _jump_hold)) / (_jump_air - _jump_hold)
		var lift := 4.0 * _jump_rise * t * (1.0 - t) + _jump_push(t)
		_body.position.y += lift
		_hop = lift
		if rig_on:
			_rig.air(lift, _jump_tuck(t))
			_rig.gather = maxf(_rig.gather, smoothstep(0.0, 0.25 if jump_over else 0.18, t))
			_rig.stretch = 0.0 if jump_over else 1.0
			if not jump_over:
				_rig.dip(LAND_DIP * hip_y * 0.6 * (1.0 - smoothstep(0.0, 0.18, t))) # o impulso
			_rig.feet_ahead = 0.0 if not jump_over else smoothstep(1.0, 2.5, _jump_ahead()) * smoothstep(0.2, 0.45, t) * (1.0 - smoothstep(0.6, 0.95, t)) # só depois de o pé subir: antes, a ponta furava a cerca
		else:
			for i in _legs.size():
				_legs[i].position.y += lift
				_legs[i].rotation.x = -0.5 * sin(t * PI) * (1 if i == 0 else 0.6)
	elif rig_on and _rig.gather > 0.0:
		_rig.gather = maxf(0.0, _rig.gather - dt * (6.0 if jump_over else 1.0 / LAND_S))
		if not jump_over and _jump_from >= 0.0:
			_rig.dip(LAND_DIP * hip_y * sin(PI * clampf((_clock - _jump_from - _jump_air) / LAND_S, 0.0, 1.0)))
	if raising: # #1369
		if rig_on:
			_rig.raise()
		else:
			for i in 2:
				_arms[i].rotation.x = -PI + 0.1
	if carrying: # #869: os dois antebraços por baixo de quem vai no colo
		for i in 2:
			_arms[i].rotation.x = -1.15
			_arms[i].rotation.z = 0.2 if i == 0 else -0.2
	if combat_reaction != "" or combat_w > 0.0: # #1460
		CombatPose.apply(self, moving, dt)
	if guarding: # #234: a guarda do motor: braços cruzados à frente, corpo firme
		_arms[0].rotation.x = -1.7
		_arms[1].rotation.x = -1.7
		_arms[0].rotation.z = 0.35
		_arms[1].rotation.z = -0.35
		_body.rotation.x = 0.12
	if defense_playing() != "":
		if rig_on: # #612: a esquiva agacha; andando, só o raso que o passo admite (a canela do pé atrás não entra no chão)
			_rig.crouch_floor(self)
		_apply_defense()
	if _clock < _strike_until: # por cima da pose: o golpe (antecipação, impacto, recuo)
		var k := 1.0 - (_strike_until - _clock) / STRIKE_TIME
		_arms[1].rotation.x = strike_arm(k)
		_body.rotation.x = lerpf(-0.1, 0.25, clampf(k / STRIKE_IMPACT, 0.0, 1.0)) * (1.0 - maxf(0.0, (k - STRIKE_IMPACT) / (1.0 - STRIKE_IMPACT)))
	if _blend < 1.0 and _blend_rig != rig_on: # #589: o rig ligou ou desligou no meio da mistura (a câmera passou): as pernas do outro
		_blend = 1.0 # esqueleto (na altura do quadril do rig) não entram nas simples, que nasciam dentro do chão; a troca de esqueleto não mistura
	if _blend < 1.0 and not _blend_from.is_empty():
		_blend = minf(1.0, _blend + dt / POSE_BLEND_S)
		var w := smoothstep(0.0, 1.0, _blend)
		var nodes := _pose_nodes()
		for i in nodes.size():
			nodes[i].rotation = Vector3(_blend_from[i][0]).lerp(nodes[i].rotation, w)
			nodes[i].position = Vector3(_blend_from[i][1]).lerp(nodes[i].position, w)
		if _blend_lying: # #589: deitar e levantar: a meio da mistura nada do corpo fica abaixo do chão (sobe o que a malha pede)
			var low := UseMotion._lowest(global_transform.affine_inverse(), [_torso] + _legs[0].find_children("*", "MeshInstance3D", true, false)
				+ _legs[1].find_children("*", "MeshInstance3D", true, false) + _head.find_children("*", "MeshInstance3D", true, false)) # #612: e a cabeça
			var bed := _own_bed_boxes()
			if not bed.is_empty(): # #1249: nem atravessa a cama própria, que ele já tem embaixo dos pés
				low = minf(low, -BedRest.lift_over(self, bed, UseMotion._k(self)))
			if low < 0.0:
				_body.position.y -= low
				for leg in _legs:
					leg.position.y -= low
	if _tool != null and pose == "work":
		_ready_tool(effective == "work", _arms[1].rotation.x, work_arc)
	_drawn_arc = work_arc
	_blink_eyes(effective == "sleep" or UseMotion.eyes_closed(effective)) # #320: o desmaiado também (sem o "z")
	_drawn_rig = rig_on
	if rig_on:
		_rig.finalize(self, effective == "sleep" or UseMotion.lying(effective))
	if sway != Vector3.ZERO:
		_lean_out()
	if power != null: # #692: a pose de poder sai da de sempre e volta a ela
		power.apply(dt)
	if loose != null: # #1192: acaba de se levantar: do corpo solto à pose de sempre, sem estalo
		loose.draw()
	if rig_on and (sway != Vector3.ZERO or power != null): # (o corpo solto já o faz)
		_rig.settle_held(self)
	if skin != null: # #1188
		skin.follow()
	if _ring != null and (_selected or _hovered):
		_ring.rotation.y = _clock * 1.5
