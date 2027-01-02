extends RefCounted
## #230: esqueleto articulado do NpcActor, só de perto (LOD). Longe nada disto existe: o ator segue com tronco, cabeça e quatro
## caixas, o caminho barato de sempre. Perto (câmera próxima, o corpo do jogador, a prévia do criador) o rig liga: cotovelos, joelhos,
## pés, mãos, quadril, cinto, nariz e orelhas; camisa, calça e sapato em camadas; passada contínua andar→correr→parar (peso suave, fase
## contínua, passo pela velocidade real) e IK de pé no chão (degrau) e de mão no objeto (gestos), com a parte de cima independente das pernas.
## Pivôs `Node3D` (sem Skeleton3D: a hierarquia de 4 membros já existia e um esqueleto custaria mais para o mesmo resultado).

const LostLimb := preload("res://Scenes/lost_limb.gd")
const Pose := preload("res://Scenes/body_pose.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const Look := preload("res://Scenes/npc_look.gd")
const UseAnchor := preload("res://Scenes/use_anchor.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const Holding := preload("res://Scenes/npc_holding.gd")
const LOOSE_FLEX := 0.10 ## rad: o cotovelo de quem não usa a mão
## #1419: o braço solto de quem anda (rad): o ombro vai e vem `SWING` para cada lado no passo cheio (menos no passo curto) e o cotovelo, sempre
## dobrado para a frente, fecha `SWING_FLEX` a mais quando a mão vai à frente. `SWING_OFF`: longe disto do balanço, o braço já é de outra pose.
const SWING := 0.46
const SWING_FLEX := 0.24
const SWING_OFF := 0.25
const SWING_BACK := 0.06 ## o meio do vaivém fica um pouco atrás: a dobra do cotovelo já leva a mão à frente
## #1361: o braço de quem corre (rad): o cotovelo a cerca de 90 graus, a mão do quadril (atrás) ao queixo (à frente), junto ao corpo.
const PUMP_MID := -0.1 ## o ombro, no meio do vaivém
const PUMP := 0.85
const PUMP_FLEX := 1.65
const PUMP_CLOSE := 0.3 ## à frente o cotovelo fecha; atrás, abre
const SHOE := Color("4a3524")
const BELT := Color("3a2a1c")
const LEG_X := 0.08

var active := false
var built := false
var gait := 0.0 ## peso da passada (0 parado .. 1 andando); sobe e desce suave
var run := 0.0 ## peso extra de corrida (0 anda .. 1 corre)
var _bend: Array[float] = [0.0, 0.0] ## #1361: a dobra do cotovelo na corrida
var rush := 0.0 ## #1361: 0..1: corre muito acima de uma pessoa: o corpo se deita sobre a passada (quem põe é `Scenes/speed/`)
var bank := 0.0 ## #1361: rad: o corpo cai para dentro da curva
var phase := 0.0 ## fase contínua do ciclo (rad): nunca reinicia, a frequência é que muda
var speed := 0.0 ## unidades/s medidas do movimento desenhado (suavizadas)
var free_arm: Array[float] = [0.0, 0.0] ## #1419: 0..1: neste quadro o braço só balança com o passo (nenhum gesto, golpe ou peça o tomou)
var _swung: Array[Vector3] = [Vector3.ZERO, Vector3.ZERO] ## onde o balanço o deixou: [ombro x, ombro z, dobra do cotovelo]
var _arm_room: Array[float] = [PI, PI] ## junto do móvel: até onde cada braço vai à frente (rad)
var _own := Vector4(1.0, 1.0, 0.0, 0.0) ## o andar desta pessoa: quanto balança cada braço, a dobra a mais e o atraso do braço (fração do ciclo)
var _last := Vector3.INF
var _uppers: Array[MeshInstance3D] = []
var _elbows: Array[Node3D] = []
var _hands: Array[Node3D] = []
var _knees: Array[Node3D] = []
var _ankles: Array[Node3D] = []
var _skin_parts: Array[MeshInstance3D] = []
var _forearms: Array[MeshInstance3D] = []
var _shins: Array[MeshInstance3D] = []
var _feet: Array[MeshInstance3D] = []
var _shoulders: Array[MeshInstance3D] = [] ## #361: o ombro é da manga: camisa ou agasalho
var _sleeve_long := false
var _pelvis: MeshInstance3D
var _belt: MeshInstance3D
var _hem: MeshInstance3D
var _hand_nodes: Array[MeshInstance3D] = []
var _closed: Array[bool] = [false, false] ## #1188: a mão fechada em volta do que segura
var _hand_size := 1.0
var torso_front := 0.1 ## a frente da malha do tronco
var holding: Holding = null ## #1188: o que as mãos seguram; só de quem segura algo
var swing := 0.0 ## #1188: o braço do golpe neste quadro (o que a pose pediu, antes de a mão ir à pega)
var _leg_x := LEG_X ## #454: meia distância entre as pernas (o quadril da mulher é mais largo)
var _extras: Array[Node3D] = []
# camadas do quadro (zeradas a cada pose): o gesto e o pulo pedem, a finalização aplica
var _drop := 0.0 ## quanto o quadril desce (agachar, passada, gesto)
var _arm_fit: Array[Vector2i] = [Vector2i.ZERO, Vector2i.ZERO] ## #589: o cotovelo (pólo, quantos cm a mão subiu) que passou no quadro anterior
var _arm_wait: Array[int] = [0, 0] ## #589: quadros até tentar a busca inteira de novo (sem encaixe)
var _arm_misses: Array[int] = [0, 0] ## #589: buscas inteiras seguidas sem encaixe
var side_x := 0.0 ## #589: o passo de lado que o corpo deu no lugar do uso (o braço erguido longe do vidro do box); persiste no uso, some fora dele
var step_x := 0.0 ## #589: o passo de lado que o uso pede neste quadro (UseMotion: sair de trás da cúpula do abajur), refeito a cada quadro
var hip_z := 0.0 ## #589: o quadril à frente (+) ou atrás (-) do lugar do corpo neste quadro (sentar na borda, recuar da peça)
var floor_lift := 0.0 ## #589: o chão sob os pés está acima do piso (o box do chuveiro) neste quadro
var drape_floor := NAN ## #589: o apoio da saia neste quadro (o assento, o fundo da banheira); NAN = o chão, ou nenhum deitado
var _squat_floor := -INF ## #589: o quadril mais baixo que o gesto deste quadro admite (o agachar fundo; -INF sem gesto)
var _hem_len := 0.19 ## #589: o comprimento da saia/túnica (a barra dobra sobre o colo quando o quadril desce)
var _hem_r := 0.2 ## #589: o raio da barra (cós + roda)
var _hem_waist := 0.15 ## #589: o raio do cós
var hem_room := INF ## #589: o espaço dos lados da barra neste quadro (unidades; o vidro do box, o braço da poltrona): a roda fecha até caber
var _hem_free := Vector3.ZERO ## #612: a escala da saia solta já posta (o porte, sem dobra; ZERO = dobrada): em pé e andando no plano fica
## assim sem conta nem escrita no nó por quadro
## #589: o agachar mais fundo: a coxa na altura do joelho (canela em pé + a grossura da coxa); abaixo disso a coxa, a canela e a saia
## entravam no chão (o gesto `reach` descia o quadril a 0,11)
const SQUAT_ROOM := Pose.ANKLE_H + 0.03
const WAIST_Y := 0.43 ## a cintura (cinto, cós da saia) no corpo de perna curta; `fit_y` a leva à do adulto
var _waist_y := WAIST_Y
var _foot_dy: Array[float] = [0.0, 0.0]
var _foot_dz: Array[float] = [0.0, 0.0]
var _ik_w: Array[float] = [0.0, 0.0]
var _ik_target: Array = [null, null]
var _air := 0.0
var _tuck := 0.0
const HOP_FEET: Array[float] = [0.3, 0.2] ## em alturas do quadril
var feet_ahead := 0.0 ## ... e por cima da cerca os dois pés vão à frente do corpo: debaixo dele a canela deitava e a bota amassava
var stretch := 0.0 ## #1361: ... e, sem cerca, estica para o chão (1): a corrida anda de joelho dobrado, e no ar ele parecia sentado
var gather := 0.0 ## #1441: no salto a perna de trás vem para baixo do corpo (1), em vez de seguir a passada: era ela que descia em cima da cerca
var _stride := 0.3
var _pace := Vector3(-1.0, 0.0, 0.0) ## a velocidade, a escala e a corrida da passada em uso: ela só é refeita se mudaram
var _open := 0.0 ## #1361: a corrida extrema em uso na passada
var _short := 1.0 ## #953: o quanto o passo em uso está encurtado
var _hip := Pose.HIP_Y ## #592: o quadril, a coxa e a canela de quem o corpo é (`_fit_legs`), lidos a cada quadro
var _thigh := Pose.THIGH
var _shin := Pose.SHIN
var _planted: Array[Vector2] = [Vector2.INF, Vector2.INF] ## #592: onde cada pé pisou (mundo), no chão medido (`_plant`)
var _lift := 0.05
var _duty := 0.6
var sit_w := 0.0 ## #315: peso do assento (0 em pé .. 1 sentado): os pés vão ao lugar do assento e voltam ao chão sem estalo
var splay := Vector2.ZERO ## #1426: montado (moto, bicicleta): quanto cada perna abre para o lado dela (rad): em volta do quadril para a frente, e para fora
var _sit_on := false
var _sit_foot := Vector2(Pose.ANKLE_H, 0.0) ## altura e avanço do tornozelo sentado (o último pedido, para o levantar)
var _sit_toe := 0.0 ## #320: giro do pé no assento (rad): ajoelhado, o peito do pé deita no chão com os dedos para trás


## ---- ciclo de vida ----------------------------------------------------------------------------------------------------

func activate(a) -> void:
	if not built:
		_build(a)
	active = true
	_last = Vector3.INF
	for i in 2:
		var upper := _uppers[i]
		upper.scale.y = Pose.UPPER_ARM / 0.34
		upper.position.y = -Pose.UPPER_ARM / 2.0
		_elbows[i].visible = true
		_knees[i].visible = true
	for node in _extras:
		node.visible = true
	LostLimb.refresh(a) # #1369
	_attach_props(a, true)
	_own = own_swing(a.npc_id)
	refit(a)


func deactivate(a, free_nodes: bool) -> void:
	if not built:
		active = false
		return
	active = false
	_attach_props(a, false)
	for i in 2:
		_uppers[i].scale.y = 1.0
		_uppers[i].position.y = -0.17
	a.plain_legs()
	a._head_mult = Vector3.ONE
	a._apply_head_scale()
	if free_nodes:
		for node in _extras:
			if is_instance_valid(node):
				node.free()
		_extras.clear()
		_uppers.clear()
		_elbows.clear()
		_hands.clear()
		_knees.clear()
		_ankles.clear()
		_skin_parts.clear()
		_forearms.clear()
		_shins.clear()
		_feet.clear()
		_shoulders.clear()
		_hand_nodes.clear()
		_pelvis = null
		_belt = null
		_hem = null
		built = false
	else:
		for node in _extras:
			node.visible = false


## Pele da pessoa nas partes que a mostram (antebraço, mão); a doença escurece junto com a cabeça. Manga comprida cobre o antebraço.
func set_skin(material: Material) -> void:
	for part in _skin_parts:
		part.material_override = material
	for part in _forearms:
		part.material_override = _forearm_sleeve if _sleeve_long else material


var _forearm_sleeve: Material = null


## Roupa e proporções pelo estado (ADR-0047) e pelo estilo do período (#254): túnica/vestido/saia, cinto, manga, calça, sapato e a
## espessura dos membros pelo sexo e idade; cabeça por idade.
func refit(a) -> void:
	if not built:
		return
	var stage := String(a.spec.get("stage", "adult"))
	var female := bool(a.spec.get("female", false))
	var shape: Dictionary = a.form if not a.form.is_empty() else Look.body_shape(stage, female, float(a.spec.get("age", 30)))
	var head := Pose.head_factor(stage) * float(shape.head)
	a._head_mult = Vector3.ONE * head
	_fit_legs(a)
	a._apply_head_scale()
	var style: Dictionary = a._style
	var skirt: bool = bool(style.get("skirt", female)) and stage != "baby"
	_hem.visible = active and skirt
	if skirt:
		_hem_len = _waist_y - Pose.fit_y(WAIST_Y - hem_length(String(style.get("outfit", "tunic")), stage, female), a.hip_y)
		var waist := 0.168 if female and stage != "child" else 0.15
		_hem_r = waist + (0.07 if female else 0.05)
		_hem_waist = waist
		_hem.mesh = NpcMesh.skirt(_hem_len, 0.07 if female else 0.05, waist)
		_hem_open = 0
		_hem.scale = Vector3(a._torso_base.x, 1.0, a._torso_base.z) # o porte (largura do tronco) alarga a saia junto
		_hem_free = _hem.scale
	_pelvis.scale = Vector3(float(shape.hip), 1.0, 1.0)
	_leg_x = float(shape.leg_x)
	_hand_size = float(shape.hand)
	torso_front = a._torso.mesh.get_aabb().end.z
	for i in 2:
		_hand_nodes[i].mesh = NpcMesh.fist(_hand_size) if _closed[i] else NpcMesh.hand(_hand_size)
	_belt.visible = active and bool(style.get("belt", true))
	_belt.scale = Vector3(a._torso.scale.x, 1.0, a._torso.scale.z * 0.78)
	var pants: Material = a._shared_mat(a._pants_color)
	_pelvis.material_override = pants
	var girth: float = a._arms[0].get_child(0).scale.x
	var leg_girth: float = a._legs[0].get_child(0).scale.x
	for i in 2:
		_shins[i].material_override = pants
		_shins[i].scale = Vector3(leg_girth, a.shin / Pose.CHILD_SHIN, leg_girth)
		_forearms[i].scale = Vector3(girth, 1.0, girth)
		var boot := bool(style.get("boot", true))
		_feet[i].mesh = NpcMesh.shoe(boot)
		_feet[i].material_override = a._shared_mat(Color(style.get("shoe", SHOE)))
	dress_sleeves(a)


## #592: a coxa, a canela e a cintura de quem o corpo é (`npc_actor.hip_y`, `thigh`, `shin`): só escala e lugar dos nós, a malha é a comum.
func _fit_legs(a) -> void:
	_hip = a.hip_y
	_thigh = a.thigh
	_shin = a.shin
	_pace.x = -1.0
	_waist_y = Pose.fit_y(WAIST_Y, a.hip_y)
	_belt.position.y = _waist_y
	for i in 2:
		_uppers[2 + i].scale.y = a.thigh / a.LEG_MESH
		_uppers[2 + i].position.y = -a.thigh / 2.0
		_knees[i].position.y = -a.thigh
		_shins[i].position.y = -a.shin / 2.0
		_ankles[i].position.y = -a.shin


## #454: a barra da roupa: no medieval a mulher usa vestido até a canela e o homem túnica até o joelho (o que o período vestia); o vestido
## moderno fica no joelho; criança, mais curto.
static func hem_length(outfit: String, stage: String, female: bool) -> float:
	if stage == "child":
		return 0.2 if female else 0.16
	if outfit == "dress":
		return 0.22
	return 0.3 if female else 0.19


## #361: as mangas são da camada de fora: com agasalho, ombro e antebraço na cor dele (manga comprida, cobre o antebraço); sem, a camisa e a
## manga do estilo do período (#254).
func dress_sleeves(a) -> void:
	if not built:
		return
	_sleeve_long = bool(a._style.get("long_sleeves", false)) or not a.worn_outer.is_empty()
	_forearm_sleeve = a.sleeve_material()
	for shoulder in _shoulders:
		shoulder.material_override = _forearm_sleeve
	set_skin(a._skin_mesh.material_override)


func reset_joints() -> void:
	if not built:
		return
	for i in 2:
		_elbows[i].basis = Basis.IDENTITY
		_knees[i].basis = Basis.IDENTITY
		_ankles[i].basis = Basis.IDENTITY
		_ik_w[i] = 0.0
		_ik_target[i] = null
		_foot_dy[i] = 0.0
		_foot_dz[i] = 0.0
	_pelvis.rotation = Vector3.ZERO
	_sit_on = false
	_drop = 0.0
	_squat_floor = -INF
	hip_z = 0.0
	floor_lift = 0.0
	drape_floor = NAN
	hem_room = INF
	_air = 0.0
	_tuck = 0.0


func _build(a) -> void:
	var skin_mat: Material = a._skin_mesh.material_override
	var pants: Material = a._shared_mat(a._pants_color)
	var fore_mesh: Mesh = NpcMesh.limb(Pose.FOREARM, 0.042, 0.03)
	var shin_mesh: Mesh = NpcMesh.limb(Pose.CHILD_SHIN, 0.05, 0.034) # a escala dá o comprimento (`_fit_legs`)
	for i in 2:
		var arm: Node3D = a._arms[i]
		_uppers.append(arm.get_child(0))
		var elbow := Node3D.new()
		elbow.position = Vector3(0, -Pose.UPPER_ARM, 0)
		arm.add_child(elbow)
		_elbows.append(elbow)
		_extras.append(elbow)
		_forearms.append(_part(a, elbow, fore_mesh, skin_mat, Vector3(0, -Pose.FOREARM / 2.0, 0), false))
		var hand := Node3D.new()
		hand.position = Vector3(0, -Pose.FOREARM, 0)
		elbow.add_child(hand)
		_hands.append(hand)
		_hand_nodes.append(_part(a, hand, NpcMesh.hand(), skin_mat, Vector3.ZERO, true))
		_shoulders.append(_part(a, arm, NpcMesh.shoulder(), a.sleeve_material(), Vector3.ZERO, false))
		_extras.append(_shoulders[i])
	for i in 2:
		var leg: Node3D = a._legs[i]
		_uppers.append(leg.get_child(0))
		var knee := Node3D.new()
		knee.position = Vector3(0, -a.thigh, 0)
		leg.add_child(knee)
		_knees.append(knee)
		_extras.append(knee)
		_shins.append(_part(a, knee, shin_mesh, pants, Vector3(0, -a.shin / 2.0, 0), false))
		var ankle := Node3D.new()
		ankle.position = Vector3(0, -a.shin, 0)
		knee.add_child(ankle)
		_ankles.append(ankle)
		_feet.append(_part(a, ankle, NpcMesh.shoe(true), a._shared_mat(SHOE), Vector3.ZERO, false))
	_pelvis = _part(a, a, NpcMesh.pelvis(), pants, Vector3(0, a.hip_y, 0), false)
	_belt = _part(a, a._body, a._shared_mesh("rig_belt", func():
		var m := CylinderMesh.new()
		m.top_radius = 0.156
		m.bottom_radius = 0.156
		m.height = 0.03
		m.radial_segments = 12
		return m), a._shared_mat(BELT), Vector3(0, _waist_y, 0), false)
	_hem = _part(a, a._body, NpcMesh.skirt(0.19, 0.05), a._shirt, Vector3(0, _waist_y, 0), false)
	_hem.visible = false
	_extras.append_array([_pelvis, _belt, _hem])
	built = true


func _part(a, parent: Node3D, mesh: Mesh, material: Material, at: Vector3, is_skin: bool) -> MeshInstance3D:
	var node: MeshInstance3D = a._part(parent, mesh, material, at)
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	if is_skin:
		_skin_parts.append(node)
	return node


## O recipiente vai com o tronco e a mão quando o rig está ligado; sem ele, pende do braço.
func _attach_props(a, to_hands: bool) -> void:
	if a._load != null: # #1273: a carga à frente do corpo; o recipiente vai nele
		if not to_hands:
			a._load.transform = Transform3D(a._load.get_meta("turn"), a.LOAD_AT)
	elif a._held != null and not a.load_shape.is_empty(): # #47: a peça nas costas ou puxada não vai na mão
		_move(a._held, a._body if to_hands else a._arms[0], Vector3.ZERO if to_hands else Vector3(0, -0.4, 0.06) + a._held.get_meta("grip", Vector3.ZERO))


## #1188: a peça na mão é do tronco, e a mão vai até ela (`npc_holding.gd`).
func attach_new_prop(a, node: Node3D) -> void:
	if active:
		_move(node, a._body, Vector3.ZERO)


func _move(node: Node3D, parent: Node3D, at: Vector3) -> void:
	if node.get_parent() != null:
		node.get_parent().remove_child(node)
	parent.add_child(node)
	node.position = at


## ---- passada (parte de baixo) e parte de cima ----------------------------------------------------------------------

## #1419: o jeito de cada um balançar os braços, sempre o mesmo (do id): uns mais, uns menos, um braço um pouco mais que o outro.
static func own_swing(id: int) -> Vector4:
	var part := func(salt: int) -> float: return float(Look.pick(id, salt) % 1000) / 499.5 - 1.0
	var much: float = 1.0 + 0.14 * part.call(171)
	var apart: float = 0.07 * part.call(172)
	return Vector4(much + apart, much - apart, 0.04 * part.call(173), 0.015 * part.call(174))


## Onde o braço está no vaivém (−1 atrás .. 1 à frente) quando o pé do outro lado está em `u` do ciclo: vira nos mesmos instantes que o pé, mas para
## e volta macio, como um pêndulo (o pé muda de sentido de uma vez quando pisa, e o braço dava um tranco a cada passo).
static func arm_wave(u: float, duty: float) -> float:
	return cos(PI * u / duty) if u < duty else -cos(PI * (u - duty) / (1.0 - duty))


const FASTEST_LEGS := 14.0 ## unidades/s
const MOST_CYCLES := 10.0 ## por segundo: daí em diante a perna é borrão, e mais que isto parecia girar para trás
## Mede a velocidade desenhada e avança pesos e fase. Chamada a cada pose, com `dt` o tempo acumulado desde a anterior.
func locomotion(a, dt: float, moving: bool, lying: bool = false) -> void:
	sit_w = Pose.approach(sit_w, 1.0 if _sit_on else 0.0, 8.0, maxf(dt, 0.0))
	if sit_w < 0.002:
		sit_w = 0.0
	if dt > 0.0001:
		var v := 0.0
		if _last != Vector3.INF:
			v = minf(Vector2(a.position.x - _last.x, a.position.z - _last.z).length() / dt, FASTEST_LEGS if a.running else 3.0) # #1164: quem corre muito mexe as pernas mais depressa; #592: no plano: o corpo que sobe o degrau não alonga o passo com o pé já no chão
		speed = Pose.approach(speed, v if moving else 0.0, 24.0 if a.running else 8.0, dt) # #1361: a perna não chega atrasada à arrancada
		gait = Pose.approach(gait, 1.0 if moving else 0.0, 10.0 if moving else 7.0, dt)
		run = Pose.approach(run, 1.0 if (moving and a.running) else 0.0, 5.0, dt)
	_last = a.position
	var size: float = a.scale.x
	var roof: bool = a.probe_now and a.power != null and a.power.climb != null
	var short: float = a.power.climb.short_step() if roof else 1.0 # #953: no telhado inclinado o passo encurta e apressa
	var open := maxf(rush, 0.0)
	if absf(speed - _pace.x) > 0.02 * speed or size != _pace.y or run != _pace.z or short != _short or absf(open - _open) > 0.02:
		var gait_now := Pose.gait_params(speed, size, String(a.spec.get("stage", "adult")), run, Grid.cell_meters, _thigh + _shin) # #256: cadência e passada pela velocidade real e pela altura
		_pace = Vector3(speed, size, run)
		_short = short
		_open = open
		_stride = float(gait_now.stride) * short * (1.0 + 0.28 * open)
		_lift = lerpf(0.05, 0.11, run)
		_duty = float(gait_now.duty)
	if gait > 0.004:
		phase = fmod(phase + TAU * minf(speed / maxf(size, 0.01) * _duty * sqrt(_short) / maxf(_stride, 0.0001), MOST_CYCLES) * maxf(dt, 0.0), TAU * 64.0) # #1361: o pé no chão anda com o chão: mais depressa que ele, patinava
	else:
		gait = 0.0
	if not lying and not a._lies(a._last_effective): # #592, #611: deitado, as costas ficam retas (a curva do idoso erguia o corpo do colchão e do chão)
		a._body.rotation.x += float(a.form.get("stoop", 0.0)) # #454: as costas curvam com a idade e a cabeça vai à frente, olhando reto
		a._head.rotation.x -= float(a.form.get("head_forward", 0.0))
	free_arm[0] = 0.0
	free_arm[1] = 0.0
	if gait <= 0.0:
		if a.probe_now: # #589: parado no chão medido (a margem): o quadril desce até o pé que pisa mais baixo (o corpo fica no mais alto)
			var low := 0.0
			for i in 2:
				low = maxf(low, -a.foot_ground(0.0, (-1.0 if i == 0 else 1.0) * _leg_x))
			_drop += low * (1.0 - sit_w if _sit_toe != 0.0 else 1.0) # #592: ajoelhado é o joelho que apoia: descer mais o enterrava
		return
	var most := (1.0 - 0.4 * absf(rush)) # #1361: a toda, o braço bate mais curto e mais depressa
	var wide := clampf(_stride / (Pose.WALK_REACH * (_thigh + _shin)), 0.4, 1.0) # passo curto, braço curto
	var beside: bool = a.driven and not a.near_pieces.is_empty()
	for i in 2:
		var other := 1 - i # o braço vai à frente com a perna do outro lado
		var zn := arm_wave(fposmod(phase / TAU + (0.0 if other == 0 else 0.5) - _own.w * (1.0 - run), 1.0), _duty)
		var walked := SWING * wide * _own[i] * zn - SWING_BACK
		if beside: # junto do móvel a mão não vai à frente até ele, como o pé (`foot_room`); ao afastar-se, volta aos poucos
			var room := asin(clampf(a.foot_room((-1.0 if i == 0 else 1.0) * absf(a._arms[i].position.x)) / (Pose.UPPER_ARM + Pose.FOREARM), 0.0, 1.0)) - 0.25
			_arm_room[i] = minf(room, _arm_room[i] + 3.0 * maxf(dt, 0.0))
			walked = minf(walked, _arm_room[i])
		var ahead_by := lerpf(walked, PUMP_MID + PUMP * zn * most, run) # andando, o braço balança solto; correndo, o cotovelo dobrado vai e vem junto ao corpo
		a._arms[i].rotation.x = lerpf(a._arms[i].rotation.x, -ahead_by, gait)
		_bend[i] = PUMP_FLEX + PUMP_CLOSE * zn * most
		a._arms[i].rotation.z = lerpf(a._arms[i].rotation.z, 0.0, gait * 0.5)
		_swung[i] = Vector3(a._arms[i].rotation.x, a._arms[i].rotation.z, LOOSE_FLEX + _own.z + SWING_FLEX * wide * (0.5 + 0.5 * zn))
		free_arm[i] = gait * (1.0 - run)
	var lean := (lerpf(0.05, 0.26, run) + (0.56 if rush > 0.0 else 0.42) * rush) * gait
	a._body.rotation.x += lean
	var twist := 0.12 * sin(phase) * gait * (1.0 + run)
	a._body.rotation.y += twist
	a._body.rotation.z += 0.045 * sin(phase) * gait * (1.0 + 0.5 * run) + bank * gait # balanço dos ombros contra o quadril
	_pelvis.rotation.z = -0.07 * sin(phase) * gait
	_pelvis.rotation.y = -twist * 0.6
	a._head.rotation.y -= twist * 0.6
	a._head.rotation.x -= lean * 0.6
	var reach_need := 0.0 # #256: o quadril desce o que a abertura das pernas pede (o pé de apoio alcança o chão, sem escorregar)
	var flat: bool = a.flat_now
	var ground_need := 0.0
	for i in 2:
		var fp_need := Pose.foot_path(fposmod(phase / TAU + (0.0 if i == 0 else 0.5), 1.0), _stride, _lift, _duty)
		var stance := fposmod(phase / TAU + (0.0 if i == 0 else 0.5), 1.0) < _duty
		var ahead: float = _plant(a, i, fp_need.x * gait, stance) if a.probe_now else fp_need.x * gait
		reach_need = maxf(reach_need, Pose.drop_for_reach(ahead, fp_need.y * gait + _kick(ahead), _thigh + _shin))
		if a.probe_now and (stance or gait < 0.5): # #589: o chão medido (a margem): o quadril desce até o pé que pisa mais baixo, parado
			# também (o corpo fica no chão mais alto sob ele); soma com a abertura das pernas, que é medida no chão plano
			ground_need = maxf(ground_need, -a.foot_ground(ahead, (-1.0 if i == 0 else 1.0) * _leg_x))
		elif not flat and stance: # #589: o pé de apoio no chão mais baixo (o de trás no degrau)
			reach_need = maxf(reach_need, -a.foot_ground(ahead) * gait)
	var need: float = lerpf(0.012, 0.035, run) * gait + reach_need + ground_need
	if roof: # #953: o pé de baixo pisa quando o corpo chega a ele; agachar até lá poria o joelho de trás na água
		need = minf(need, a.power.climb.most_drop())
	_drop += need * (1.0 - stretch * gather) # #1361: no ar não há passada a alcançar: o quadril baixo da corrida o deixava sentado


## #1361: quem corre por poder quase não pisa: aberta a passada, o pé da frente e o de trás estão no ar (unidades acima do chão).
func _kick(ahead: float) -> float:
	if _open <= 0.0:
		return 0.0
	var wide := clampf(absf(ahead) / maxf(_stride * 0.5, 0.001), 0.0, 1.0)
	return 0.46 * (_thigh + _shin) * wide * wide * _open * gait


## #592: no chão medido, o pé que pisou fica onde pisou até sair (a velocidade que muda no meio do apoio o arrastava milímetros, e na quina do
## degrau ele perdia o chão): o `tz` do corpo de hoje que dá o mesmo ponto do mundo. Longe demais do passo (parou, virou), larga.
const PLANT_SLACK := 0.06
const OFF_EDGE := 0.03
const EDGE_RISE := 0.015
func _plant(a, i: int, tz: float, stance: bool) -> float:
	if not stance or gait < 0.9 or sit_w > 0.0 or (a.power != null and a.power.climb != null): # #953: no telhado o corpo desenhado não está onde o motor o tem
		_planted[i] = Vector2.INF
		return tz
	var fwd: Vector2 = Vector2(sin(a.rotation.y), cos(a.rotation.y)) * a.scale.x
	var here := Vector2(a.position.x, a.position.z)
	if _planted[i] != Vector2.INF:
		var held: float = (_planted[i] - here).dot(fwd) / fwd.length_squared()
		if absf(held - tz) < PLANT_SLACK:
			return held
	var across := (-1.0 if i == 0 else 1.0) * _leg_x
	var on: float = a.foot_ground(tz, across)
	for by: float in [-OFF_EDGE, OFF_EDGE]: # só o bico (ou o calcanhar) na quina não apoia, a sola ficava no ar: pisa antes ou depois dela
		if on - a.foot_ground(tz + by, across) > EDGE_RISE:
			tz += by
			break
	_planted[i] = here + fwd * tz
	return tz


## #315: sentado neste quadro: o tornozelo vai a `foot_y` (acima do chão) e `foot_z` à frente do quadril; o joelho dobra pelo IK.
func seat(foot_y: float, foot_z: float, toe: float = 0.0) -> void:
	_sit_on = true
	_sit_foot = Vector2(foot_y, foot_z)
	_sit_toe = toe
	splay = Vector2.ZERO


## `tuck`: quanto o pé sobe além do corpo (unidades do boneco).
func air(lift: float, tuck: float) -> void:
	_air = lift
	_tuck = tuck


## O quadril desce e os pés ficam: o impulso e o pouso do pulo.
func dip(much: float) -> void:
	_drop += much


## Gesto por cima da pose, com envelope de platô: a pose do FK antigo (amplitude cheia) entra e sai misturada com o que o corpo já
## fazia (a caminhada continua nas pernas); as pernas e as mãos vêm do IK (agachar, apoiar, alcançar o objeto).
func gesture(a) -> void:
	var t: float = (a._clock - a._gesture_from) / a._gesture_len
	var w := Pose.loop_weight(a._clock - a._gesture_from, a._gesture_len) if a._gesture_loop else Pose.plateau(t)
	var nodes: Array[Node3D] = [a._arms[0], a._arms[1], a._body, a._head]
	var rot: Array[Vector3] = []
	var pos: Array[Vector3] = []
	for node in nodes:
		rot.append(node.rotation)
		pos.append(node.position)
	crouch_floor(a)
	a._apply_gesture(1.0)
	for i in nodes.size():
		nodes[i].rotation = rot[i].lerp(nodes[i].rotation, w)
		nodes[i].position = pos[i].lerp(nodes[i].position, w)
	var kind: String = a._gesture
	var aim: Variant = a._gesture_target if a._gesture_target != Vector3.INF else null
	match kind:
		"reach": # agacha de verdade: quadril desce e as mãos descem ao alvo (chão/prateleira)
			_drop += 0.17 * w
			a._body.rotation.x += 0.3 * w
			var p: Vector3 = aim if aim != null else Vector3(0, 0.12, 0.36)
			_aim(0, p + Vector3(-0.07, 0, 0), w)
			_aim(1, p + Vector3(0.07, 0, 0), w)
		"give":
			_aim(1, aim if aim != null else Vector3(0.12, 0.80, 0.46), w)
		"drink", "eat":
			_aim(1, Vector3(0.035, 0.93, 0.115), w)
		"push":
			_foot_dz[1] += 0.07 * w
			var p: Vector3 = aim if aim != null else Vector3(0, 0.86, 0.42)
			_aim(0, p + Vector3(-0.12, 0, 0), w)
			_aim(1, p + Vector3(0.12, 0, 0), w)
		"work":
			var p: Vector3 = aim if aim != null else Vector3(0.1, 0.62, 0.42)
			_aim(1, p + Vector3(0, 0.2 * sin(t * TAU * 2.0), 0), w)
			_aim(0, p + Vector3(-0.16, -0.02, -0.04), w * 0.8)
		"climb":
			for i in 2:
				var s := sin(t * TAU * 2.0) * (1.0 if i == 0 else -1.0)
				_foot_dy[i] += 0.14 * maxf(0.0, s) * w
				_foot_dz[i] += 0.08 * maxf(0.0, s) * w
				_aim(i, Vector3((-1 if i == 0 else 1) * 0.15, 0.95 + 0.09 * s * (1.0 if i == 0 else 1.0), 0.3), w * 0.9)
		"rest":
			_drop += 0.12 * w
		"lift", "putdown": # #1361: de joelhos dobrados as mãos vão por baixo da pessoa no chão; de pé, ela fica no colo
			var low := (1.0 - smoothstep(0.35, 0.85, t) if kind == "lift" else smoothstep(0.1, 0.6, t)) * w
			_drop += 0.2 * low
			for i in 2:
				_aim(i, LAP[i].lerp(Vector3(LAP[i].x, 0.14, 0.38), low), w)
		"chop": # #241: machado em laço: as mãos juntas sobem atrás da cabeça e descem num golpe à frente, o quadril acompanha
			var swing := Pose.chop_swing(a._clock / Pose.CHOP_PERIOD)
			var p := Vector3(0, lerpf(0.5, 1.28, swing), lerpf(0.46, -0.06, swing))
			_drop += 0.05 * (1.0 - swing) * w
			a._body.rotation.x += lerpf(0.3, -0.12, swing) * w
			_aim(0, p + Vector3(-0.05, 0, 0), w)
			_aim(1, p + Vector3(0.05, 0, 0), w)


const LAP: Array[Vector3] = [Vector3(-0.17, 0.57, 0.31), Vector3(0.17, 0.63, 0.29)] ## as mãos sob os joelhos e nas costas de quem vai no colo


## #1369: as duas mãos espalmadas para o alto, por baixo do que se ergue.
func raise() -> void:
	for i in 2:
		_aim(i, Vector3((-1 if i == 0 else 1) * 0.24, 1.62, 0.04), 1.0)


func cradle() -> void:
	for i in 2:
		_aim(i, LAP[i], 1.0)


## Andando, o agachar é raso (ninguém anda de cócoras): o joelho dobrado com o pé atrás levava a canela ao chão. Vale para o gesto e,
## #612, para a esquiva (o corpo desce 10 cm no meio do passo): chamado antes do agachar, o quadril não desce abaixo do que o passo admite.
func crouch_floor(a) -> void:
	_squat_floor = maxf(_squat_floor, minf(_hip + a._body.position.y, lerpf(SQUAT_ROOM + _shin, _hip - 0.08, clampf(gait, 0.0, 1.0))))


func _aim(i: int, target: Vector3, weight: float) -> void:
	_ik_target[i] = target
	_ik_w[i] = weight


## ---- finalização: tudo que depende do FK já escrito (quadril, pivô da coluna, pernas por IK, braços por IK, cotovelo) ----------

func finalize(a, lying: bool) -> void:
	if lying:
		_drop = 0.0
	_pelvis.visible = not lying and not a.blurred
	a._body.position.y -= _drop
	if _squat_floor > -INF and not lying and _hip + a._body.position.y < _squat_floor:
		a._body.position.y = _squat_floor - _hip
	var hip_y: float = _hip + a._body.position.y
	# a coluna gira em torno do quadril, não do chão: a inclinação (passada, reverência, agachar) mantém o tronco sobre as pernas
	if not lying:
		var lean := Basis.from_euler(Vector3(a._body.rotation.x, a._body.rotation.y, 0.0)) # #1188: inclinado e virado de lado, sem sair de cima das pernas
		var pivot := Vector3(0, _hip, 0)
		a._body.position += pivot - lean * pivot
	var sd := side_x + step_x
	_pelvis.position = Vector3(sd, hip_y, hip_z)
	_pelvis.rotation.x = 0.0
	_hem.position.y = _waist_y
	var flat: bool = a.flat_now
	if not lying and a.has_use_boxes: # antes da saia: ela assenta já com o tronco inclinado
		_reach_lean(a)
	if _hem.visible: # sem saia (a calça) nada a assentar
		_open_hem(a, 0.0 if lying else _stride * gait)
		_drape_hem(a, lying, flat)
	_finalize_arms(a)
	if Holding.needed(a, self): # de mãos vazias, nada a fazer
		if holding == null:
			holding = Holding.new()
		holding.hold(a, self, lying)
	if lying:
		return
	var g := gait
	for i in 2:
		var u := fposmod(phase / TAU + (0.0 if i == 0 else 0.5), 1.0)
		var fp := Pose.foot_path(u, _stride, _lift, _duty)
		if sit_w > 0.0: # #315: sentado, o pé sai do chão sob o quadril para a frente do assento
			_foot_dy[i] += (_sit_foot.x - Pose.ANKLE_H) * sit_w
			_foot_dz[i] += _sit_foot.y * sit_w
		var tz: float = (_plant(a, i, fp.x * g, u < _duty) if a.probe_now else fp.x * g) + _foot_dz[i]
		if gather > 0.0:
			tz = lerpf(tz * (1.0 - gather), HOP_FEET[i] * _hip, gather * feet_ahead)
		if tz > 0.0 and not a.near_pieces.is_empty() and a.driven and sit_w == 0.0 and g > 0.0: # #592: junto do móvel o último passo sai mais curto
			tz = minf(tz, a.foot_room((-1.0 if i == 0 else 1.0) * _leg_x))
		var across := (-1.0 if i == 0 else 1.0) * _leg_x if a.probe_now else 0.0 # no chão medido, o chão sob o próprio pé
		var ground: float = 0.0 if flat else a.foot_ground(tz, across)
		if u >= _duty and not flat: # #589: no balanço o pé já vai na altura de onde vai pisar (o degrau à frente): a canela não raspa a quina
			ground = maxf(ground, a.foot_ground(_stride * 0.5, across))
		if not a.probe_now: # a rota só vale andando; o chão medido vale parado também (o pé na margem)
			ground *= g
		var swing: float = fp.y * g * (1.0 - gather) # no ar a passada não soma ao encolher: as duas juntas dobravam o joelho até a malha rasgar
		var y := Pose.ANKLE_H + ground + floor_lift + swing + _foot_dy[i] + _air * 0.9 + _tuck
		if _open > 0.0:
			y += _kick(fp.x * g) * (1.0 - gather)
		if stretch > 0.0 and gather > 0.0:
			y = maxf(Pose.ANKLE_H + ground, lerpf(y, minf(y, hip_y - (_thigh + _shin) * 0.94 + _tuck), stretch * gather))
		# pé chato no plano do chão (a sola acompanha o terreno, sem herdar a inclinação da perna); dedão sobe um pouco no balanço
		var foot_pitch := -0.35 * swing / _lift if _lift > 0.0 else 0.0
		foot_pitch += _sit_toe * sit_w
		if _sit_toe != 0.0 and sit_w > 0.0: # #589: ao ajoelhar, o pé que já gira (a ponta para baixo) sobe o que a malha dele pede
			y = maxf(y, ground + floor_lift + _ankle_for(foot_pitch))
		a._legs[i].position = Vector3((-1 if i == 0 else 1) * _leg_x + sd, hip_y, hip_z) # a altura do pulo já está no corpo: somada de novo, a coxa nascia no peito
		var sol := Pose.limb(Vector3(0, y - hip_y, tz), _thigh, _shin, Vector3(0, 0, 1))
		var knee := Basis(Vector3.RIGHT, sol.origin.x)
		if splay != Vector2.ZERO and sit_w > 0.0:
			sol.basis = Basis.from_euler(Vector3(0.0, splay.x, splay.y) * (-sit_w if i == 0 else sit_w)) * sol.basis
		a._legs[i].basis = sol.basis
		_knees[i].basis = knee
		_ankles[i].basis = (sol.basis * knee).inverse() * Basis(Vector3.RIGHT, foot_pitch)


## #1213: andando, a roda da saia abre para a frente e para trás com o tamanho da passada, em degraus: a coxa e o joelho da frente ficam dentro
## dela. Muda quando a passada muda, não a cada fase do passo; parado, nada. As malhas são de todos (`NpcMesh.skirt`).
const HEM_STEP := 0.1
var _hem_open := 0 ## o degrau de agora (0 = a roda de quem está parado)
func _open_hem(a, reach: float) -> void:
	var need := 0.44 * minf(reach / 0.2, 1.0) + 6.6 * maxf(reach - 0.28, 0.0) ** 2 # medido: o joelho vai à frente mais que a passada
	var step := clampi(ceili(need / HEM_STEP), 0, 12)
	if step > 0 and a.driven and not a.near_pieces.is_empty(): # junto do móvel a passada já encurta (`foot_room`): a roda não entra nele
		var room: float = minf(a.foot_room(-_leg_x), a.foot_room(_leg_x)) + a.TOE
		step = clampi(floori((room / (0.8 * _hem_r) - 1.0) / HEM_STEP), 0, step) if room < INF else step
	if step != _hem_open:
		_hem_open = step
		_hem.mesh = NpcMesh.skirt(_hem_len, _hem_r - _hem_waist, _hem_waist, 1.0 + step * HEM_STEP)


## #589: a barra cai até o apoio (o chão em pé; o assento sob a pelve sentado) e o pano dobra sobre o colo em vez de atravessá-lo
## (o ponto mais baixo da barra com o tronco inclinado: a roda da frente desce quando o corpo se curva).
func _drape_hem(a, lying: bool, flat: bool) -> void:
	if not lying and flat and floor_lift == 0.0 and hem_room == INF and is_nan(drape_floor): # #612: em pé ou andando no plano
		# a barra solta cabe acima do chão (a roda inclinada com o tronco não desce até ele): fica solta, sem conta nem escrita no nó
		var byy: float = a._body.transform.basis.y.y
		var tb: Vector3 = a._torso_base
		if a._body.position.y + byy * (_waist_y - _hem_len) - _hem_r * maxf(tb.x, 0.8 * tb.z * (1.0 + _hem_open * HEM_STEP)) * sqrt(maxf(0.0, 1.0 - byy * byy)) >= 0.02:
			var free := Vector3(tb.x, 1.0, tb.z)
			if _hem_free != free:
				_hem.scale = free
				_hem.rotation.x = 0.0
				_hem_free = free
			return
	_hem_free = Vector3.ZERO
	if not lying and _hem.rotation.x != 0.0:
		_hem.rotation.x = 0.0
	# #612: a conta é feita em números e a escala vai ao nó uma vez, só se mudou (em pé e andando ela não muda: a multidão não reenvia
	# o transform da saia a cada quadro)
	var now: Vector3 = _hem.scale
	var sy := 1.0
	if not lying or not is_nan(drape_floor):
		var b: Basis = a._body.transform.basis
		var tx: float = b.x.y * now.x
		var tz: float = 0.8 * b.z.y * now.z * (1.0 + _hem_open * HEM_STEP)
		var ring: float = _hem_r * sqrt(tx * tx + tz * tz)
		var support: float = drape_floor if not is_nan(drape_floor) else floor_lift
		if is_nan(drape_floor) and not lying and not flat: # o chão medido sob a roda da barra (o degrau à frente): a barra sobe com ele
			var reach_r := _hem_r * maxf(now.x, now.z)
			support = maxf(support, maxf(a.foot_ground(reach_r), a.foot_ground(-reach_r)))
			if a.probe_now: # #611: e dos lados (quem anda rente à água tem a margem subindo de um lado só)
				support = maxf(support, maxf(a.foot_ground(0.0, reach_r), a.foot_ground(0.0, -reach_r)))
		var room: float = (a._body.position.y + b.y.y * _waist_y - ring - support - 0.02) / maxf(b.y.y * _hem_len, 0.01)
		sy = clampf(room, 0.05, 1.0)
	# dobrada, a roda também fecha (o pano cai rente ao colo, não fica armado sobre o braço da poltrona); deitada, assenta rente às costas
	var fold := lerpf(_hem_waist / _hem_r, 1.0, sy)
	var sx: float = minf(a._torso_base.x * fold, maxf(hem_room, _hem_waist) / _hem_r)
	if not lying:
		var want := Vector3(sx, sy, a._torso_base.z * fold)
		if want != now:
			_hem.scale = want
		return
	var torso_back: float = -(a._torso.transform * a._torso.mesh.get_aabb()).position.z
	var bed: Vector2 = a.hem_on_bed()
	_hem.rotation.x = bed.x # #1249: na cama a barra acompanha as pernas; o tronco se ergue no travesseiro
	_hem.scale = Vector3(sx, sy, minf(bed.y, torso_back / (_hem_r * 0.8)))
	var side_down := absf(a._body.transform.basis.x.y)
	if side_down > 0.01: # #612: de lado (caído) a roda desce pela lateral: o pano assenta no apoio do tronco, não abaixo dele
		var inv: Transform3D = a.global_transform.affine_inverse()
		var support := _low_of(inv, a._torso)
		for i in 3:
			var below := support - _low_of(inv, _hem)
			if below <= 0.0:
				break
			_hem.scale.x = maxf(0.05, _hem.scale.x - below / (_hem_r * side_down))


## O ponto mais baixo (referencial do ator) dos vértices da malha `part` (cache por malha em `ClipProbe`).
static func _low_of(inv: Transform3D, part: MeshInstance3D) -> float:
	var xf: Transform3D = inv * part.global_transform
	var low := INF
	for p in ClipProbe.mesh_points(part.mesh):
		low = minf(low, (xf * p).y)
	return low


## O passo de lado do corpo no lugar do uso (unidades): o do uso e o que afasta o braço das peças dos lados.
func side() -> float:
	return side_x + step_x


## #589: o corpo que recuou da peça (a cama, a mesa, o abajur) para não entrar nela inclina o tronco no quadril até as mãos do uso
## alcançarem o alvo (o braço não estica além do comprimento), sem a cabeça nem o peito entrarem na peça; no máximo REACH_LEAN rad. É a
## dobra do quadril: o que da frente do tronco inclinado entraria na lateral da peça leva o quadril para trás (a barriga não atravessa a
## borda do colchão), e o que fica acima do tampo passa por cima dele.
const REACH_LEAN := 0.6
const REACH_STEP := 0.05
const REACH_SLACK := 0.02 ## os últimos 2 cm o ombro dá (encolhe/estica) sem o corpo se mexer
func _reach_lean(a) -> void:
	var reach := Pose.UPPER_ARM + Pose.FOREARM + 0.03 # o braço inteiro (o IK estica até aí)
	var need := false
	for i in 2:
		if _ik_w[i] > 0.5 and _ik_target[i] != null and (a._body.transform * a._arms[i].position).distance_to(_ik_target[i]) > reach + REACH_SLACK:
			need = true
	if not need or (hip_z >= 0.0 and sit_w < 0.5): # em pé, só quem recuou da peça (o corpo no lugar dele já está onde a pose o pôs);
		return # sentado, quem come à mesa se debruça sobre o prato
	var k := Grid.cell_meters * maxf(a.scale.y, 0.01)
	var pivot := Vector3(0, _hip, 0)
	var start: float = a._body.rotation.x
	var hip: Vector3 = a._body.position + Basis(Vector3.RIGHT, start) * pivot
	var probes := _reach_probes(a)
	var best := start
	var best_back := 0.0
	var extra := REACH_STEP
	var short := true
	while extra <= REACH_LEAN + 0.001:
		var lean := Basis(Vector3.RIGHT, start + extra)
		var xf := Transform3D(lean, hip - lean * pivot)
		# o quadril vai para trás o que a frente do tronco inclinado entraria na lateral da peça (a dobra do quadril de quem arruma a
		# cama: a barriga não atravessa a borda do colchão; o que fica acima do tampo passa por cima dele)
		var back := 0.0
		for p in probes:
			var q: Vector3 = (xf * p) * k
			var face := UseAnchor.face_at(a.use_boxes, q.y, q.z, 0.17, -0.35, -INF, side() * k)
			if face < INF:
				back = minf(back, face - UseAnchor.CLEAR_M - q.z)
		xf.origin.z += back / k
		if _probes_hit(a, probes, xf, k) or _arm_path_hits(a, xf, k):
			break
		best = start + extra
		best_back = back / k
		short = false
		for i in 2:
			if _ik_w[i] > 0.5 and _ik_target[i] != null and (xf * a._arms[i].position).distance_to(_ik_target[i]) > reach:
				short = true
		if not short:
			break
		extra += REACH_STEP
	if best != start:
		a._body.rotation.x = best
		a._body.position = hip - Basis(Vector3.RIGHT, best) * pivot + Vector3(0, 0, best_back)
		hip_z += best_back
		_pelvis.position.z = hip_z


## Os pontos (referencial do corpo) que não podem entrar na peça quando o tronco inclina para alcançar: a frente do tronco e a esfera da
## cabeça com o cabelo.
func _reach_probes(a) -> Array[Vector3]:
	var torso: AABB = a._torso.transform * a._torso.mesh.get_aabb()
	var probes: Array[Vector3] = []
	var y := torso.position.y + 0.02
	while y < torso.end.y + 0.001: # a frente do tronco a cada 2 cm, no meio e a meio caminho dos lados (o tronco é arredondado: o canto
		# da caixa dele não é corpo)
		for x in [torso.position.x * 0.5, 0.0, torso.end.x * 0.5]:
			probes.append(Vector3(x, y, torso.end.z))
		y += 0.02
	for part in a._head.get_children(): # a esfera da cabeça com o cabelo: frente, diagonal, topo e lados
		var mesh := part as MeshInstance3D
		if mesh != null and mesh.mesh != null and mesh.visible:
			var box: AABB = (a._head.transform * mesh.transform) * mesh.mesh.get_aabb()
			var c := box.get_center()
			var r := box.size.length() * 0.5
			for dir in [Vector3(0, 0, 1), Vector3(0, 0.7, 0.7), Vector3(0, 1, 0), Vector3(0.7, 0, 0.7), Vector3(-0.7, 0, 0.7)]:
				probes.append(c + dir * r)
	return probes


## O braço do corpo inclinado (do ombro ao alvo da mão) atravessaria a peça (o vidro do box à frente de quem se dobra demais).
func _arm_path_hits(a, xf: Transform3D, k: float) -> bool:
	for i in 2:
		if _ik_w[i] <= 0.5 or _ik_target[i] == null:
			continue
		var shoulder: Vector3 = xf * a._arms[i].position
		for f in [0.25, 0.5, 0.75]:
			if UseAnchor.inside_any(a.use_boxes, shoulder.lerp(Vector3(_ik_target[i]), f) * k, 0.0):
				return true
	return false


func _probes_hit(a, probes: Array[Vector3], xf: Transform3D, k: float) -> bool:
	for p in probes:
		if UseAnchor.inside_any(a.use_boxes, (xf * p) * k, 0.0):
			return true
	return false


## #589: a altura do tornozelo (unidades) para o pé girado `pitch` (referencial do ator) encostar a parte mais baixa do sapato no chão.
func _ankle_for(pitch: float) -> float:
	var box: AABB = _feet[0].transform * _feet[0].mesh.get_aabb()
	var turn := Basis(Vector3.RIGHT, pitch)
	var low := INF
	for c in 8:
		low = minf(low, (turn * box.get_endpoint(c)).y)
	return maxf(Pose.ANKLE_H, -low + 0.004)


## #589: o cotovelo do IK fica abaixo da mão; o braço e o antebraço que sobem até a panela cruzaria a borda do fogão. Primeiro o cotovelo abre para o
## lado (o de quem mexe a panela) ou vem à frente (o vidro do box ao lado); se não basta, a mão sobe 1 cm por vez (até 12 cm) até o antebraço inteiro, com o raio dele, passar por
## cima das peças medidas do uso (`use_boxes`).
func _forearm_over(a, i: int, local: Vector3, sol: Dictionary, weight: float, fk_flex: float) -> Dictionary:
	var k := Grid.cell_meters * maxf(a.scale.y, 0.01)
	var skin: float = _forearms[i].mesh.get_aabb().size.x * 0.5 * k
	var shoulder: Vector3 = a._arms[i].position
	var side := -1.0 if i == 0 else 1.0
	var poles := [Vector3(side * 0.55, -0.7, -0.45), Vector3(side * 0.9, -0.25, -0.3), Vector3(side * 1.0, 0.1, -0.2), Vector3(side * 0.2, -0.3, 1.0)]
	var tries: Array = [Vector2i.ZERO, _arm_fit[i]] # o cotovelo de sempre, depois o encaixe do quadro anterior (o comum: 1 ou 2 contas)
	if _arm_wait[i] <= 0:
		for n in 13:
			for p in poles.size():
				tries.append(Vector2i(p, n))
	else: # a busca inteira falhou várias vezes seguidas: não a refaz a cada quadro (custo), tenta de novo em alguns quadros
		_arm_wait[i] -= 1
	for fit: Vector2i in tries:
		var out := Pose.solve_limb(local + Vector3(0, float(fit.y) * 0.01 / k, 0) - shoulder, Pose.UPPER_ARM, Pose.FOREARM + 0.03, poles[fit.x])
		var shown := {"basis": Pose.blend_basis(a._arms[i].basis, out.basis, weight), "flex": lerpf(fk_flex, float(out.flex), weight)}
		if _forearm_clear(a, i, shown, k, skin): # o braço como será desenhado (a mistura com o gesto, enquanto o peso sobe)
			_arm_fit[i] = fit
			_arm_misses[i] = 0
			if fit.y > 0: # a mão vai onde o antebraço passa por cima da borda: esse é o alvo dela neste quadro (pousada na peça, acima)
				_ik_target[i] = Vector3(_ik_target[i]) + a._body.transform.basis * Vector3(0, float(fit.y) * 0.01 / k, 0)
			return out
	if _arm_wait[i] <= 0:
		_arm_misses[i] += 1
		if _arm_misses[i] >= 3:
			_arm_wait[i] = 10
			_arm_misses[i] = 0
	return sol


func _forearm_clear(a, i: int, sol: Dictionary, k: float, skin: float) -> bool:
	var shoulder: Vector3 = a._arms[i].position
	var elbow: Vector3 = shoulder + (sol.basis as Basis) * Vector3(0, -Pose.UPPER_ARM, 0)
	var hand: Vector3 = shoulder + Pose.limb_end(sol, Pose.UPPER_ARM, Pose.FOREARM)
	for f in [0.0, 0.2, 0.4, 0.6, 0.8, 1.0]:
		if UseAnchor.inside_hard(a.use_boxes, (a._body.transform * elbow.lerp(hand, f)) * k, skin):
			return false
	var arm_xf: Transform3D = a._body.transform * Transform3D(sol.basis as Basis, shoulder)
	for part in a._arms[i].get_children(): # o braço (ombro ao cotovelo, a manga): a malha dele pelos extremos e cantos
		var mesh := part as MeshInstance3D
		if mesh == null or mesh.mesh == null or not mesh.visible:
			continue
		var box := mesh.mesh.get_aabb()
		var xf: Transform3D = arm_xf * mesh.transform
		var half := box.size * 0.5
		var points: Array[Vector3] = [Vector3(half.x, 0, 0), Vector3(-half.x, 0, 0), Vector3(0, half.y, 0), Vector3(0, -half.y, 0), Vector3(0, 0, half.z), Vector3(0, 0, -half.z)]
		for c in 8: # os extremos de cada eixo (a superfície do cilindro) e os cantos recolhidos (a borda dele)
			points.append((box.get_endpoint(c) - box.get_center()) * 0.7)
		for p in points:
			if UseAnchor.inside_hard(a.use_boxes, (xf * (box.get_center() + p)) * k, 0.0):
				return false
	return true


## #1249: o cotovelo do braço solto, para medir onde a mão pousa.
func rest_elbow(i: int) -> void:
	_elbows[i].basis = Basis(Vector3.RIGHT, LOOSE_FLEX)


func close_hand(i: int, on: bool) -> void:
	if _closed[i] != on:
		_closed[i] = on
		_hand_nodes[i].mesh = NpcMesh.fist(_hand_size) if on else NpcMesh.hand(_hand_size)


## #1188: a mão `i` tem algo nela?
func holds(i: int) -> bool:
	return holding != null and holding.holds(i)


## #1188: os braços ou o tronco mudaram depois da pose (cambalear, poder, corpo solto): o que se segura vai com a mão.
func settle_held(a) -> void:
	if holding != null and active:
		holding.settle(a, self)


func _finalize_arms(a) -> void:
	var inverse: Transform3D = a._body.transform.affine_inverse()
	swing = a._arms[1].rotation.x
	for i in 2:
		var arm: Node3D = a._arms[i]
		var rx := -arm.rotation.x
		var weight: float = _ik_w[i]
		if free_arm[i] > 0.0: # um gesto, um golpe ou o colo levou o braço para longe do balanço: aos poucos ele deixa de ser o do passo
			free_arm[i] *= (1.0 - weight) * (1.0 - smoothstep(0.0, SWING_OFF, absf(arm.rotation.x - _swung[i].x) + absf(arm.rotation.z - _swung[i].y)))
		var flex: float = lerpf(clampf(LOOSE_FLEX + 0.32 * maxf(0.0, rx), 0.0, 2.3), -_swung[i].z, free_arm[i]) * (1.0 - run * gait) - _bend[i] * run * gait # o antebraço dobra para a frente
		if weight > 0.001 and _ik_target[i] != null:
			var side := -1.0 if i == 0 else 1.0
			var local: Vector3 = inverse * Vector3(_ik_target[i])
			var sol := Pose.solve_limb(local - arm.position, Pose.UPPER_ARM, Pose.FOREARM + 0.03, Vector3(side * 0.55, -0.7, -0.45))
			if a.has_use_boxes:
				sol = _forearm_over(a, i, local, sol, weight, flex)
			arm.basis = Pose.blend_basis(arm.basis, sol.basis, weight)
			flex = lerpf(flex, float(sol.flex), weight)
		_elbows[i].basis = Basis(Vector3.RIGHT, flex)
		if holding == null or not holding.holds(i):
			close_hand(i, run * gait > 0.6)
