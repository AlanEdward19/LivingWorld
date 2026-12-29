extends Node3D
## #1188: veste um NpcActor com a pessoa nova. A pose continua sendo a do jogo (andar, trabalhar, sentar, deitar, gestos, mão no objeto): aqui
## só se lê onde ela pôs tronco, mãos e pés e se leva o corpo desta pessoa até lá, com o comprimento de braço e perna que ela tem.

const Mold := preload("res://Scenes/people/person_mold.gd")
const Figure := preload("res://Scenes/people/person_figure.gd")
const PersonMesh := preload("res://Scenes/people/person_mesh.gd")
const Form := preload("res://Scenes/people/person_form.gd")
const From := preload("res://Scenes/people/person_from_npc.gd")
const Poses := preload("res://Scenes/people/person_poses.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const Pose := preload("res://Scenes/body_pose.gd")
const Holding := preload("res://Scenes/npc_holding.gd")
const Grips := preload("res://Scenes/npc_grips.gd")
const NONE := [null, null]
const UNIT := 1.5 ## metros por unidade do jogo

const NEAR := 1.8 ## unidades do jogo: daqui para perto a malha é a cheia; de `FAR` para longe, a média (a mesma pessoa, sem salto visível)
const FAR := 2.4
const THIN := [6.0, 7.5] ## e da segunda para longe a leve
const LAST := [11.0, 13.0] ## e daqui para longe a mínima (na placa: a cheia perto de 0,8 MB, a média 0,15, a leve 0,06 e a mínima 0,03)

static var on := true ## #1188: o corpo novo; falso só nos testes que medem o boneco por baixo
static var paused := false ## só na medida pareada: o boneco volta e nada daqui roda

var a ## o NpcActor
var fig: Figure
var level := -1
var pinned := false ## no estúdio a câmera fica longe com lente de perto: a malha não segue a distância
var _key := 0
var _job := -1
var _next := {}
var _u := UNIT
var _open := 0.1
var _held: Array = NONE ## o que cada mão segura (`npc_holding.held_by`)
var _hidden: Array = [] ## peças do boneco antigo que não se desenham: [nó, camadas, sombra]


static func put_on(actor, now := true) -> Node3D:
	var node: Node3D = actor.skin # uma pele por pessoa
	if node == null:
		node = load("res://Scenes/people/person_skin.gd").new()
		node.a = actor
		node.set_process(false)
		actor.add_child(node)
	if now:
		node.refit(0, true)
	return node


## Refaz o corpo se o que se sabe da pessoa mudou. Fora do quadro; `now` monta na hora (fotos).
func refit(p_level: int, now := false) -> void:
	var data := From.of(a)
	var key := hash(data) * 4 + p_level
	if now and _job >= 0:
		WorkerThreadPool.wait_for_task_completion(_job)
		_job = -1
		_key = 0 # o que estava em montagem não serve mais: monta agora
	if key == _key or _job >= 0:
		return
	_key = key
	level = p_level
	if now:
		var form := Form.of(data)
		_wear(form, PersonMesh.build(form, level))
	else:
		_next = {}
		_job = WorkerThreadPool.add_task(_work.bind(data, level, _next))
		set_process(true)


static func _work(from: Dictionary, p_level: int, out: Dictionary) -> void:
	Mold.begin()
	var form := Form.of(from)
	out["built"] = PersonMesh.build(form, p_level)
	out["form"] = form
	Mold.end()


func _wear(form: Dictionary, built: Dictionary) -> void:
	if fig == null:
		fig = Figure.new()
		add_child(fig)
	fig.form = form
	fig.wear(built)
	_measure(built)
	_u = UNIT * a.scale.x
	scale = Vector3.ONE / _u
	Poses.arms_down(fig.rig, form)
	_open = absf(fig.rig.rot[Rig.ARM_L].get_euler().z)
	_state = []
	if is_inside_tree(): # sem mais ninguém para montar, o molde sai da memória; por tempo, que numa praça parada ninguém pergunta
		get_tree().create_timer(Mold.IDLE_MS / 1000.0 + 0.5).timeout.connect(Mold.rest_if_idle)
	follow()


## Quem se desenha: a pessoa nova; a multidão de longe, a bolha e a primeira pessoa ficam com as peças do jogo.
func sync() -> void:
	if fig == null:
		return
	bare()
	visible = not (a.far_lod or a.bubble or a._first_person)
	if visible:
		for root in [a._body, a._rig._pelvis if a._rig != null else null] + a._legs:
			if root != null:
				_mute(root)


## O boneco do jogo volta a se desenhar (o LOD dele mexe nas mesmas peças).
func bare() -> void:
	for h in _hidden:
		if is_instance_valid(h[0]):
			h[0].layers = h[1]
			h[0].cast_shadow = h[2]
			RenderingServer.instance_set_visible(h[0].get_instance(), h[0].is_visible_in_tree())
	_hidden.clear()


## O LOD do jogo vai trocar as peças: devolve as dele antes, e some se a pessoa passa a ser a figura de longe.
func step_back(away: bool) -> void:
	bare()
	visible = not away
	_state = []


func _mute(node: Node) -> void:
	if node == a._tool or node == a._held or node == a._sack or node == a._zzz or node is Label3D:
		return
	if node is MeshInstance3D:
		_hidden.append([node, node.layers, node.cast_shadow])
		node.layers = 0
		RenderingServer.instance_set_visible(node.get_instance(), false) # nem na lista de quem se desenha, sem mexer no `visible` do jogo
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	for child in node.get_children():
		_mute(child)


func _process(_dt: float) -> void:
	if _job >= 0 and WorkerThreadPool.is_task_completed(_job) and _my_turn():
		WorkerThreadPool.wait_for_task_completion(_job)
		_job = -1
		var ready := _next
		_next = {} # as listas já foram para a placa: guardá-las custava perto de 1 MB por pessoa
		_wear(ready.form, ready.built)
	if _late:
		follow()
	if _job < 0 and not _late:
		set_process(false)


## Um envio por vez para a placa, com folga para o anterior terminar: juntos, cada um abria a sua memória de envio, e ela não encolhe.
const REST := 4 ## quadros
static var _sent_at := -REST
static func _my_turn() -> bool:
	var frame := Engine.get_process_frames()
	if frame - _sent_at < REST:
		return false
	_sent_at = frame
	return true


func _exit_tree() -> void:
	if _job >= 0:
		WorkerThreadPool.wait_for_task_completion(_job)
		_job = -1


## Perto a malha cheia, mais longe a média; quem muda (roupa, idade, ferida) é refeito na primeira pose.
func check() -> void:
	var cam := get_viewport().get_camera_3d() if is_inside_tree() else null
	if cam == null or _job >= 0 or pinned:
		return
	var far: float = cam.global_position.distance_to(a.global_position)
	_pace = 0 if far < 7.0 else 33 if far < 16.0 else 66 if far < 30.0 else 120
	var want := level_for(far, level)
	if want != level or due:
		due = false
		refit(want)


## A malha pela distância, com folga na volta: quem fica na divisa não troca a cada passo.
static func level_for(far: float, now: int) -> int:
	if far < NEAR:
		return 0
	if far < FAR and now == 0:
		return 0
	if far > LAST[1] or (far > LAST[0] and now == 3):
		return 3
	if far > THIN[1] or (far > THIN[0] and now >= 2):
		return 2
	return 1

var due := false
var _pace := 0 ## milissegundos entre uma pose e a outra, pela distância
var _posed := -1000
var _late := false
var _state: Array = []


## O corpo ainda não desenharia uma pose nova agora? Então nem o boneco precisa dela. Peça trocada ou LOD novo não esperam.
func waits(now: int) -> bool:
	return _pace > 0 and now - _posed < _pace and fig != null and visible and not _late and not _state.is_empty() \
			and is_same(a._face, _state[5]) and is_same(a._beard, _state[6]) and is_same(a._hat, _state[7]) and is_same(a._rig, _state[4])


## Depois de cada pose do jogo.
func follow() -> void:
	if paused:
		return
	if fig == null:
		if on:
			check()
		return
	var now := [a.far_lod, a.bubble, a._first_person, a.near_detail, a._rig, a._face, a._beard, a._hat]
	if now != _state: # o LOD do jogo mudou de peças: esconde as de agora
		_state = now
		_posed = -1000
		sync()
	if not visible:
		return
	var tick := Time.get_ticks_msec()
	if tick - _posed < _pace: # mais longe, menos poses por segundo; a que ficou para trás sai no `_process`
		_props_back() # o que se segura fica com o corpo desenhado, não com a pose nova do boneco
		_late = true
		set_process(true)
		return
	_posed = tick
	_late = false
	if on:
		check()
	var r: Rig = fig.rig
	var body: Transform3D = a._body.transform
	var rig = a._rig
	var on: bool = rig != null and rig.active
	var lying: bool = on and not rig._pelvis.visible or a.lies_down()
	var lean: Basis = body.basis.orthonormalized()
	if fig.form.infant and not lying: # quem ainda não anda não fica de pé: sentado no chão, e de gatinhas se sai do lugar
		if on and rig.gait > 0.05:
			Poses.crawl(r, fig.form, rig.phase)
		else:
			Poses.baby_sit(r, fig.form, sin(float(tick) * 0.0021))
		if not r.coarse:
			_expression(r)
		fig.draw(true)
		_props.clear()
		return
	var stoop: float = fig.form.stoop
	var hip_old: Vector3 = body * Vector3(0, a.hip_y, 0)
	var walk := 0.0
	if lying:
		r.rot[Rig.PELVIS] = lean
		r.rot[Rig.WAIST] = Basis.IDENTITY
		r.rot[Rig.CHEST] = Basis.IDENTITY
		r.hip = hip_old * _u - Vector3(0, r.hip_y, 0)
	else:
		if on:
			hip_old = rig._pelvis.position
			walk = rig.gait
		var low := clampf((1.0 - hip_old.y / a.hip_y) / 0.35, 0.0, 1.0)
		r.hip = Vector3(hip_old.x * _u, lerpf(hip_old.y / a.hip_y * r.hip_y, hip_old.y * _u + 0.03, low) - r.hip_y - 0.006, hip_old.z * _u)
		if walk > 0.0: # a perna de apoio quase reta: a bacia fica na altura que as pernas desta pessoa alcançam, e não na do boneco
			var most := (r.thigh + r.shin) * 0.988
			var top := r.hip_y - 0.006
			for i in 2:
				var foot := _foot(r, i, rig, walk)
				var gap := foot.z - r.hip.z
				var lift := foot.y + sqrt(maxf(most * most - gap * gap, 0.04)) - r._off[Rig.THIGH_L].y
				var h := clampf(0.5 + 0.5 * (lift - top) / 0.03, 0.0, 1.0)
				top = lerpf(lift, top, h) - 0.03 * h * (1.0 - h)
			r.hip.y = lerpf(r.hip.y, top - r.hip_y, walk)
		var q := lean.get_rotation_quaternion()
		var sway := 0.0
		var twist := 0.0
		if walk > 0.0:
			sway = sin(rig.phase) * walk; twist = cos(rig.phase) * walk
		var still := 1.0 - walk
		var side := 1.0 if a.npc_id % 2 == 0 else -1.0
		r.rot[Rig.PELVIS] = Poses.e(0.02, -0.10 * twist + 0.04 * still * side, 0.035 * sway + 0.045 * still * side * (1.0 - low))
		r.rot[Rig.WAIST] = Basis(Quaternion.IDENTITY.slerp(q, 0.45)) * Poses.e(stoop * 0.30, 0.09 * twist, -0.03 * sway - 0.05 * still * side * (1.0 - low))
		r.rot[Rig.CHEST] = Basis(Quaternion.IDENTITY.slerp(q, 0.55)) * Poses.e(stoop * 0.45 - 0.03, 0.12 * twist - 0.03 * still * side, -0.03 * still * side * (1.0 - low))
	var nod: Basis = a._head.transform.basis.orthonormalized()
	r.rot[Rig.NECK] = Poses.e(0.03 - stoop * 0.30, 0, 0) * Basis(Quaternion.IDENTITY.slerp(nod.get_rotation_quaternion(), 0.35))
	r.rot[Rig.HEAD] = Poses.e(-0.03 - stoop * 0.30, 0, 0) * Basis(Quaternion.IDENTITY.slerp(nod.get_rotation_quaternion(), 0.65))
	r.apply(false)
	_held = rig.holding.held_by if on and rig.holding != null and rig.holding.needed(a, rig) else NONE
	var lead := 1 if _held[1] != null and _held[1].has("first") else 0 # a mão que manda vai primeiro: a outra segue a peça
	_first = null
	for i in 2:
		_arm(r, i if lead == 0 else 1 - i, rig if on else null, body, lean)
		_leg(r, i, rig if on else null, lying, walk)
	if not lying:
		Poses.crutch(r, fig.form, 0.10 + (0.22 * cos(rig.phase) * walk if on else 0.0))
	if not r.coarse:
		_expression(r)
	fig.draw(true)
	_props.clear()
	if on:
		_carry(rig, body)
	_props_back()


## O braço: a mão vai para onde a pose do jogo a pôs, na medida deste braço; o cotovelo cai para fora e para trás.
func _arm(r: Rig, i: int, rig, body: Transform3D, lean: Basis) -> void:
	var s := -1.0 if i == 0 else 1.0
	var root := Rig.ARM_R if i == 0 else Rig.ARM_L
	var arm: Node3D = a._arms[i]
	var b := arm.transform.basis.orthonormalized()
	var fore: Basis = rig._elbows[i].transform.basis if rig != null else Basis.IDENTITY
	var v: Vector3 = (b * Vector3(0, -Pose.UPPER_ARM, 0) + b * fore * Vector3(0, -Pose.FOREARM, 0)) / (Pose.UPPER_ARM + Pose.FOREARM)
	var reach := r.upper + r.fore
	var loose := smoothstep(0.80, 0.99, -v.y / maxf(v.length(), 0.01))
	var chest := r.turn[Rig.CHEST]
	var hand := chest * ((v + Vector3(s * sin(_open + 0.03), 0.0, 0.055) * loose) * reach * lerpf(0.97, 0.965, loose))
	var base := r.at[r.PARENT[root]] + r.turn[r.PARENT[root]] * r._off[root]
	hand += base
	var pole := lean * Vector3(s * lerpf(0.9, 0.45, loose), lerpf(-0.9, -0.1, loose), lerpf(-0.45, -1.0, loose))
	var grip := 0.14
	if rig != null and float(rig._ik_w[i]) > 0.001:
		var old: Vector3 = (body * (arm.position + (b * Vector3(0, -Pose.UPPER_ARM, 0) + b * fore * Vector3(0, -Pose.FOREARM, 0)))) * _u
		hand = hand.lerp(old, float(rig._ik_w[i]))
		grip = 0.35
	if _held[i] != null:
		_grasp(r, i, rig, body)
		return
	r.reach(root, hand, pole)
	r.rot[root + 2] = Poses.e(0, 0.16 * s, 0)
	Poses.grip(r, root + 2, grip)


## Onde a pose do jogo pôs o tornozelo, na medida desta pessoa.
func _foot(r: Rig, i: int, rig, walk: float) -> Vector3:
	var s := -1.0 if i == 0 else 1.0
	var leg: Node3D = a._legs[i]
	var b := leg.transform.basis.orthonormalized()
	var foot: Vector3 = leg.position + b * Vector3(0, -a.thigh, 0) + b * rig._knees[i].transform.basis * Vector3(0, -a.shin, 0)
	return Vector3(s * r._off[Rig.THIGH_L].x * lerpf(1.08, 0.80, walk) + rig._pelvis.position.x * _u, (foot.y - Pose.ANKLE_H) * _u + r.ankle, foot.z * _u + 0.035 * (1.0 - walk) * (s if a.npc_id % 2 == 0 else -s))


func _leg(r: Rig, i: int, rig, lying: bool, walk: float) -> void:
	var s := -1.0 if i == 0 else 1.0
	var root := Rig.THIGH_R if i == 0 else Rig.THIGH_L
	var leg: Node3D = a._legs[i]
	var b := leg.transform.basis.orthonormalized()
	if rig == null or lying:
		var knee: Basis = rig._knees[i].transform.basis if rig != null else Basis(Vector3.RIGHT, 0.06 + 0.35 * absf(leg.rotation.x))
		r.rot[root] = r.turn[Rig.PELVIS].inverse() * b * (Basis(Vector3.RIGHT, -0.03 - 0.17 * absf(leg.rotation.x)) if rig == null else Basis.IDENTITY)
		r.rot[root + 1] = knee
		r.rot[root + 2] = (r.rot[root] * knee).inverse() if not lying else Poses.e(0.5)
		return
	var knee: Basis = rig._knees[i].transform.basis
	var turn: Basis = (b * knee * rig._ankles[i].transform.basis).orthonormalized()
	var still := 1.0 - walk
	r.reach(root, _foot(r, i, rig, walk), Vector3(0.18 * s, 0, 1))
	r.rot[root + 2] = r.turn[root + 1].inverse() * turn * Poses.e(0, 0.14 * s * (0.5 + 0.5 * still), 0)


const PALM := Vector3(-0.026, -0.080, 0.004) ## do punho ao meio do punho fechado, na mão esquerda (a direita espelha x)
var _bend: Array[Vector3] = [Vector3.ZERO, Vector3.ZERO]
var _first: Variant = null ## a palma que manda neste quadro: {old, new} (metros, no corpo)
var _props: Array = [] ## [peça, onde está no ator]
var _front := 0.18 ## até onde vão a barriga e as costas desta pessoa (metros), do eixo do corpo
var _back := 0.16
const DOLL_FRONT := 0.18
const DOLL_BACK := 0.165


## Uma palma no referencial deste nó (metros).
func palm(i: int) -> Vector3:
	var r: Rig = fig.rig
	var h := Rig.HAND_R if i == 0 else Rig.HAND_L
	return r.at[h] + r.turn[h] * _palm_off(r, i)


static func _root_of(i: int) -> int:
	return Rig.ARM_R if i == 0 else Rig.ARM_L


func _palm_off(r: Rig, i: int) -> Vector3:
	return PALM * Vector3(-1.0 if i == 0 else 1.0, 1, 1) * r._scale[Rig.HAND_L].y.length()


## #1188: fecha a mão `i` no que ela segura: o cabo atravessa o punho, o polegar para o lado da cabeça da peça, e o pulso dobra o que um pulso dobra.
func _grasp(r: Rig, i: int, rig, body: Transform3D) -> void:
	var s := -1.0 if i == 0 else 1.0
	var root := Rig.ARM_R if i == 0 else Rig.ARM_L
	var hold: Dictionary = _held[i]
	var old: Vector3 = body * (hold.palm as Vector3) * _u
	var axis: Vector3 = (body.basis * (hold.axis as Vector3)).normalized()
	var fist := _palm_off(r, i)
	var most := r.upper + r.fore + absf(fist.y) - 0.012
	var ratio: float = most / ((Pose.UPPER_ARM + Pose.FOREARM + Holding.PALM) * _u)
	var from := r.at[r.PARENT[root]] + r.turn[r.PARENT[root]] * r._off[root]
	var to: Vector3
	var slid := Vector3.ZERO
	if _first != null and hold.has("wide_too"): # a outra mão da caixa: do lado dela, na mesma altura e profundidade
		to = _first.new + old - _first.old
	elif _first != null and not hold.has("first"): # a segunda mão: no mesmo lugar da peça que a do boneco, mais perto da primeira se o braço não chega
		var gap: Vector3 = old - _first.old
		for k in 8:
			to = _first.new + gap * (1.0 - 0.07 * k)
			if from.distance_to(to) <= most:
				break
	else:
		var middle := old
		var half := Vector3.ZERO
		if hold.has("wide"): # as duas mãos dos lados: o meio da peça à frente do corpo
			var other: Vector3 = body * (_held[1 - i].palm as Vector3) * _u
			middle = (old + other) * 0.5; half = (old - other) * 0.5
		var c_old: Vector3 = body * Vector3(0, a._arms[i].position.y, 0) * _u
		var c_new := (r.at[Rig.ARM_L] + r.at[Rig.ARM_R]) * 0.5
		var ahead := body.basis.z.normalized()
		to = c_new + (middle - c_old) * ratio + half
		if hold.has("hang"): # o braço caído: ao lado do quadril desta pessoa
			to.x = s * maxf(absf(to.x), _wide + 0.05)
		else:
			to += ahead * maxf(_front - DOLL_FRONT, 0.0)
		if hold.has("wide"): # o braço não chega: as mãos correm para trás pelos lados da caixa e, se ainda falta, ela sobe
			var from_2 := r.at[r.PARENT[_root_of(1 - i)]] + r.turn[r.PARENT[_root_of(1 - i)]] * r._off[_root_of(1 - i)]
			for k in 16:
				var at := to + slid
				if from.distance_to(at) <= most and from_2.distance_to(at - half * 2.0) <= most:
					break
				if k < 8:
					slid -= ahead * 0.015
				else:
					slid += Vector3.UP * 0.015
			to += slid
			slid = slid.dot(ahead) * ahead # a caixa não corre com as mãos, só sobe
	var pole := body.basis * Vector3(0.8 * s, -0.85, -0.35)
	var d := (to - from).normalized()
	var last: Vector3 = _bend[i] # do pulso à palma na pose anterior: quase sempre a de agora
	var wrist := to - (body.basis * last if last != Vector3.ZERO else d * absf(fist.y))
	var hand := Basis.IDENTITY
	var settled := false
	for k in 3: # o pulso depende do antebraço, e o antebraço do pulso
		r.reach(root, wrist, pole)
		var fore: Vector3 = (r.at[root + 2] - r.at[root + 1]).normalized()
		var along := axis if axis.dot(Vector3.UP) + 0.4 * axis.z > -0.2 or not hold.has("hang") else -axis
		var side := fore - along * fore.dot(along)
		if side.length() < 0.05:
			side = Vector3.DOWN - along * Vector3.DOWN.dot(along)
		side = side.normalized()
		var bent := clampf(acos(clampf(fore.dot(along), -1.0, 1.0)), 1.0, 2.15) # o cabo cruza a palma em diagonal antes de o pulso quebrar
		var out := along * cos(bent) + side * sin(bent)
		var z := (along - out * along.dot(out)).normalized()
		hand = Basis((-out).cross(z), -out, z)
		var was := wrist
		wrist = to - hand * fist
		if was.distance_squared_to(wrist) < 0.0000003: # meio milímetro: já está
			settled = true
			break
	_bend[i] = body.basis.inverse() * (to - wrist)
	if not settled:
		r.reach(root, wrist, pole)
	# o antebraço gira com a mão (como o osso de verdade), senão o pulso torce como pano
	var bone := r._off[root + 2].normalized()
	var q := (r.turn[root + 1].inverse() * hand).get_rotation_quaternion()
	var roll := wrapf(2.0 * atan2(Vector3(q.x, q.y, q.z).dot(bone), q.w), -PI, PI)
	r.rot[root + 1] = r.rot[root + 1] * Basis(bone, roll * 0.7)
	r.turn[root + 1] = r.turn[root + 1] * Basis(bone, roll * 0.7)
	r.rot[root + 2] = r.turn[root + 1].inverse() * hand
	r.turn[root + 2] = hand
	Poses.grip(r, root + 2, 0.22 if hold.has("wide") or _held[1 - i] != null and _held[1 - i].has("wide") else 0.95)
	if hold.has("first"):
		_first = {"old": old, "new": r.at[root + 2] + hand * fist}
		hold.move = _first.new - _first.old - slid


## O que se segura vai com a palma desta pessoa; o que vai nas costas, com as costas dela.
func _carry(rig, body: Transform3D) -> void:
	for i in 2:
		var hold: Variant = _held[i]
		if hold != null and hold.has("first"):
			var at: Transform3D = body * (hold.at as Transform3D)
			at.origin += (hold.move as Vector3) / _u
			if hold.prop == a._tool and Grips.stands(a._tool_kind):
				at.origin.y = 0.016 # a ponta no chão
			_props.append([hold.prop, at])
	var back := Vector3(0, 0, minf(DOLL_BACK - _back, 0.02) / _u)
	if a._sack != null:
		a._sack.position = back


func _props_back() -> void:
	var into: Transform3D = a._body.transform.affine_inverse()
	for p in _props:
		if is_instance_valid(p[0]):
			(p[0] as Node3D).transform = into * p[1]


## A cabeça e o tronco como elipsoides por dentro da malha (mundo), para o teste.
func solids() -> Array:
	var r: Rig = fig.rig
	var hs := r._scale[Rig.HEAD].x.x
	var waist := (r.at[Rig.CHEST] + r.at[Rig.PELVIS]) * 0.5
	return [global_transform * Transform3D(r.turn[Rig.HEAD] * Basis.from_scale(Vector3(0.068, 0.10, 0.085) * hs), r.at[Rig.HEAD] + r.turn[Rig.HEAD] * Vector3(0, 0.10, 0.01) * hs),
		global_transform * Transform3D(r.turn[Rig.CHEST] * Basis.from_scale(Vector3(_wide * 0.85, (r.at[Rig.CHEST] - r.at[Rig.PELVIS]).length() * 0.8, (_front + _back) * 0.42)), waist + r.turn[Rig.CHEST] * Vector3(0, 0, (_front - _back) * 0.5))]


var _wide := 0.17


## A largura e a grossura do tronco desta pessoa, da malha pronta (de pé).
func _measure(built: Dictionary) -> void:
	var r: Rig = fig.rig
	var size := r._scale[Rig.CHEST].get_scale() if r._scale.size() > 0 else Vector3.ONE
	var front := 0.0; var back := 0.0; var wide := 0.0
	var points: PackedVector3Array = built.body.p
	for k in range(0, points.size(), 3):
		var p := points[k]
		if p.y > 0.95 and p.y < 1.34 and absf(p.x) < 0.24:
			front = maxf(front, p.z)
			back = maxf(back, -p.z)
			if p.y < 1.08:
				wide = maxf(wide, absf(p.x))
	_front = front * size.z; _back = back * size.z; _wide = wide * size.x


const FEEL := {"joy": [0.85, 0.12, 0.25, 0.0, 0.0], "anger": [-0.55, 0.0, -0.35, 1.0, 0.0], "grief": [-0.75, 0.05, 0.35, 0.0, 1.0], "fear": [-0.30, 0.45, 0.9, 0.0, 0.7],
	"shame": [-0.35, 0.0, 0.1, 0.2, 0.6], "loneliness": [-0.40, 0.0, 0.2, 0.0, 0.7]}

func _expression(r: Rig) -> void:
	var f: Array = FEEL.get(String(a.spec.get("expression", "")), [0.0, 0.0, 0.0, 0.0, 0.0])
	r.face.smile = f[0]; r.face.jaw = f[1]; r.face.brow = f[2]; r.face.frown = f[3]; r.face.sad = f[4]
	if a._bubble != null and a._bubble.visible: # fala: a boca abre e fecha
		r.face.jaw = 0.25 + 0.30 * sin(a._clock * 11.0) * sin(a._clock * 4.3)
	r.face.blink = clampf(1.0 - a._blink, 0.0, 1.0)
