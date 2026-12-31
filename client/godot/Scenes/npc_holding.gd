extends RefCounted
## #1188: o que o boneco segura, no fim de cada pose (`npc_rig.finalize`): a peça manda e a mão vai até ela; o que mexe nos braços depois (cambalear,
## poder, corpo solto) chama `settle`, e a peça segue a mão. A carga nunca some nem flutua: quem precisa das duas mãos (cabo comprido, sentar,
## vestir, passar mal, deitar) a pousa no chão ao lado (`load_spot.gd`); sem lugar para pousar, ela fica numa mão e a outra trabalha. Só desenho: no motor ela segue com ele.
## Só existe para quem tem ferramenta ou carga; os pontos são do corpo (unidades do boneco), salvo dito.

const Pose := preload("res://Scenes/body_pose.gd")
const Grips := preload("res://Scenes/npc_grips.gd")
const Grid := preload("res://Scenes/grid.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const LoadSpot := preload("res://Scenes/load_spot.gd")

const PALM := 0.04 ## do punho ao meio da palma (`NpcMesh.hand`)
const REACH := Pose.UPPER_ARM + Pose.FOREARM + PALM - 0.001
const DEEP := 0.10 ## as mãos pegam os lados até esta distância da face de trás da peça: mais longe o braço não chega
const WIDE := 0.22 ## meia largura até onde as mãos vão pelos lados; a peça mais larga se segura por baixo
const EASE_S := 0.3 ## da mão ao chão, de uma mão à outra e de volta
const GROUND := 2 ## `_seat`: 0 e 1 são as mãos

var _busy: Array[bool] = [false, false] ## a mão tem algo neste quadro
var held_by: Array = [null, null] ## #1188: o que cada mão segura, para o corpo novo pôr a palma dele ali: {palm, axis, first, wide, hang, prop, at} no corpo
var _tool_hand := -1
var _kind := "" ## a ferramenta de `_stands` e `_second` (`Grips`)
var _stands := false
var _second := 0.0
var _wrist := Transform3D() ## a mão que `_palm_to` pôs por último, no corpo
var _tool_rel := Transform3D() ## a peça vista da mão
var _seat := -1 ## onde a carga está: 0 ou 1 (a mão), GROUND, −1 em lugar nenhum
var _rel := Transform3D()
var _spot := LoadSpot.new() ## onde ela pousa
var _was := Transform3D() ## a carga no último desenho, vista do ator
var _from := Transform3D() ## de onde ela sai na troca de lugar
var _from_at := -INF
var _palm_y := 0.0


## Tem o que segurar (ou a mão ainda fechada, a abrir)? Quem anda de mãos vazias para aqui.
static func needed(a, rig) -> bool:
	return a._tool != null and a._tool.visible or a.in_hands != null and not a.load_shape.is_empty() or rig._closed[0] or rig._closed[1]


func holds(i: int) -> bool:
	return _busy[i]


## A carga está pousada? `drawn`: onde, vista do ator.
func on_ground() -> bool:
	return _seat == GROUND


func drawn() -> Transform3D:
	return _was


func hold(a, rig, lying: bool) -> void:
	_busy[0] = false; _busy[1] = false
	held_by[0] = null; held_by[1] = null
	_tool_hand = -1
	var m: int = a.main_hand()
	var tool: bool = a._tool != null and a._tool.visible
	if tool and m < 0: # sem mão nenhuma não segura nada
		a._tool.visible = false
		tool = false
	var load: bool = a.in_hands != null and not a.load_shape.is_empty() and (a._load != null or a.wants_held())
	var seat := -1
	if load:
		seat = _seat_for(a, rig, m, tool, lying)
		a.in_hands.visible = seat >= 0
	if seat != GROUND and _spot.free: # voltou à mão (ou a pessoa anda): da próxima vez procura de novo
		_spot.forget()
	if tool:
		_hold_tool(a, rig, m, load and seat == 1 - m)
	if load and seat >= 0:
		_hold_load(a, rig, seat)
	else:
		_seat = -1
	for i in 2:
		if not _busy[i]:
			rig.close_hand(i, rig.run * rig.gait > 0.6) # #1361: quem corre fecha a mão


## A mão que os gestos deixam livre (a direita), a outra se a ferramenta está nela, ou o chão.
func _seat_for(a, rig, m: int, tool: bool, lying: bool) -> int:
	if m < 0:
		return -1
	if lying:
		_spot.find(a, false, true)
		return GROUND
	var hand := 0 if a.has_hand(0) else 1
	if tool and hand == m:
		hand = 1 - m if a.has_hand(1 - m) else -1
	elif a.power != null and a.power.acting_hand() == hand and a.has_hand(1 - hand): # a que lança, ou segura o fio, fica livre
		hand = 1 - hand
	var both: bool = tool and (hand < 0 or float(Grips.of(a._tool_kind).get("second", 0.0)) != 0.0 or a.load_shape.way == Grips.SIDES)
	var taken: bool = a.load_shape.way == Grips.SIDES and rig._ik_target[0] != null and rig._ik_target[1] != null # o gesto quer as duas mãos (apanhar, empurrar)
	if not a.is_moving() and (both or taken or UseMotion.drawn_here(a._last_effective)):
		if _spot.find(a, tool, hand < 0) or hand < 0:
			return GROUND
	return maxi(hand, 0) if hand >= 0 or not tool else GROUND


func _hold_tool(a, rig, m: int, single: bool) -> void:
	var s := -1.0 if m == 0 else 1.0
	var kind: String = a._tool_kind
	var arm: Node3D = a._arms[m]
	if kind != _kind:
		_kind = kind
		_stands = Grips.stands(kind)
		_second = float(Grips.of(kind).get("second", 0.0))
	var lean: Transform3D = a._body.transform
	if not _stands: # o quadril vai com o tronco no golpe: parado, ele furava a saia
		var bow: Vector3 = a._body.rotation
		rig._pelvis.rotation = Vector3(bow.x, bow.y, 0.0)
	var arc: float = lerpf(rig.swing, Grips.LOW, rig.free_arm[1]) # #1419: quem anda leva a peça firme: ela não sobe e desce com o balanço do outro braço
	var way := Grips.place(kind, arc, s, arm.position.y, a.work_arc == a.SwingRoom.BRIEF)
	var grip := 0.0 # onde a mão pega, ao longo do cabo
	if _stands: # em pé, a ponta no chão: não se inclina com o corpo; a mão pega na altura dela
		grip = clampf((lean * arm.position).y - Grips.STAND_HAND - way.origin.y, 0.1, 1.0)
		way = lean.affine_inverse() * way
	if m == 0 and rig.run * rig.gait <= 0.6: # a outra mão, se a peça não a pede: solta (o braço do golpe era o dela); correndo, ela segue a passada
		var free: float = rig.free_arm[1] # #1419: andando, ela balança com o passo em vez de ir dura à frente
		if free < 1.0:
			a._arms[1].rotation = Vector3(-0.08 if _stands else -0.5, 0, 0).lerp(a._arms[1].rotation, free)
			rig._elbows[1].basis = Basis(Vector3.RIGHT, lerpf(rig.LOOSE_FLEX + 0.16, rig._elbows[1].rotation.x, free))
	var second := _second
	if second != 0.0 and not single and a.has_hand(1 - m):
		var from: Vector3 = a._arms[1 - m].position
		var far := way * Vector3(0, second, 0) - from
		if far.length() > REACH: # o braço não chega até lá: a segunda mão pega mais perto da primeira
			for k in 6:
				if far.length() <= REACH:
					break
				second = move_toward(second, -0.065, 0.015)
				far = way * Vector3(0, second, 0) - from
			way.origin -= far.normalized() * maxf(far.length() - REACH, 0.0) # nem assim: a ferramenta vem para junto do corpo
		held_by[1 - m] = {"palm": _palm_to(a, rig, 1 - m, way * Vector3(0, second, 0)), "axis": way.basis.y}
	var palm := way * Vector3(0, grip, 0)
	_palm_to(a, rig, m, palm)
	a._tool.transform = way
	_tool_hand = m
	_tool_rel = _wrist.affine_inverse() * way
	held_by[m] = {"palm": palm, "axis": way.basis.y, "first": true, "prop": a._tool, "at": way}
	if rig._hem.visible and lean.basis.z.y < -0.079 and a._body.rotation.x > 0.08: # curvado no golpe, a saia cai reta da cintura em vez de deixar as pernas de fora
		rig._hem.rotation.x = -a._body.rotation.x
		rig._hem.scale *= Vector3(1.07, 1.0, 1.10) # e folga um pouco, com as pernas para dentro dela
		rig._hem_free = Vector3.ZERO
		rig.hip_z += 0.075 * sin(a._body.rotation.x)
		rig._pelvis.position.z = rig.hip_z


## A carga pela forma dela: pela alça, com o braço caído; fina, fechada na mão; larga, com as duas mãos à frente da barriga (uma só, apoiada por
## baixo). Sempre de pé, sem girar com o braço. A mão que o gesto pede leva a carga com ela, na medida em que o gesto entra.
func _hold_load(a, rig, seat: int) -> void:
	if seat != _seat:
		_from_at = a._clock if _seat >= 0 and not a.frozen else -INF
		_from = _was
		_seat = seat
	elif seat == GROUND and _spot.moved: # saiu do caminho do golpe
		_from_at = a._clock if not a.frozen else -INF
		_from = _was
	var goal: Transform3D ## visto do ator
	if seat == GROUND:
		goal = a.transform.affine_inverse() * _spot.down
	else:
		goal = a._body.transform * _in_hand(a, rig, seat)
	if seat != GROUND:
		_rel = _hand(a, rig, seat).affine_inverse() * a._body.transform.affine_inverse() * goal
	_ease_to(a, goal)
	if seat != GROUND:
		_note(a, rig, seat)


## A caminho de `goal` (visto do ator) na troca de lugar, ou já nele.
func _ease_to(a, goal: Transform3D) -> void:
	var t: float = (a._clock - _from_at) / EASE_S
	_was = goal
	if t < 1.0:
		var w := smoothstep(0.0, 1.0, t)
		var turn := _from.basis.orthonormalized().get_rotation_quaternion().slerp(goal.basis.orthonormalized().get_rotation_quaternion(), w)
		var early := smoothstep(0.0, 0.6, t) # primeiro para o lado e só então para trás (e o contrário na volta): em linha reta cortava o quadril
		var late := smoothstep(0.4, 1.0, t)
		var grounded := _seat == GROUND
		var across := early if grounded else late
		_was = Transform3D(Basis(turn).scaled_local(goal.basis.get_scale()), Vector3(lerpf(_from.origin.x, goal.origin.x, across), lerpf(_from.origin.y, goal.origin.y, w), lerpf(_from.origin.z, goal.origin.z, late if grounded else early)))
	a.in_hands.transform = a._body.transform.affine_inverse() * _was
	if t < 1.0:
		a.in_hands.transform.origin += _way_out(a.in_hands.transform, a.in_hands.mesh.get_aabb(), _solids(a)) # por fora do corpo
		_was = a._body.transform * a.in_hands.transform


## O que as mãos fazem com a carga, para o corpo novo.
func _note(a, rig, h: int) -> void:
	var up: Basis = a._body.transform.basis.inverse()
	var o := 1 - h
	var axis := Vector3.RIGHT
	match int(a.load_shape.way):
		Grips.HANDLE:
			axis = a.load_shape.turn * (a.load_shape.handle.axis as Vector3)
		Grips.FIST:
			axis = Vector3.UP
	held_by[h] = {"palm": _palm_at(a, rig, h), "axis": up * axis, "first": true, "prop": a.in_hands, "at": a.in_hands.transform}
	if int(a.load_shape.way) == Grips.HANDLE:
		held_by[h].hang = true
	elif _busy[o] and held_by[o] == null:
		held_by[h].axis = up * Vector3.BACK
		held_by[h].wide = true
		held_by[o] = {"palm": _palm_at(a, rig, o), "axis": up * Vector3.BACK, "wide_too": true}


func _in_hand(a, rig, h: int) -> Transform3D:
	var up: Basis = a._body.transform.basis.inverse() # de pé no corpo, com o tronco inclinado
	var turn: Basis = a.load_shape.turn
	var box: AABB = a.load_shape.box
	var s := -1.0 if h == 0 else 1.0
	var y: float = a._arms[h].position.y
	var front: float = rig.torso_front * a._torso.scale.z
	var mine: float = rig._ik_w[h] if rig._ik_target[h] != null else 0.0
	var palm: Vector3
	var off: Vector3 ## da palma à origem da peça, no espaço dela
	match int(a.load_shape.way):
		Grips.HANDLE:
			off = turn * -(a.load_shape.handle.at as Vector3)
			var below := -(box.position.y + off.y)
			palm = Vector3(s * maxf(absf(a._arms[h].position.x), 0.16 + box.size.x * 0.5), maxf(y - 0.335, below + 0.03), 0.02 - 0.12 * a._arms[h].rotation.x)
		Grips.FIST:
			off = -box.get_center()
			palm = Vector3(s * 0.17, y - 0.17, front + 0.12)
		_:
			var o := 1 - h
			off = Vector3(0, box.size.y * 0.5 + 0.012, 0) - box.get_center() # uma mão só, por baixo
			palm = Vector3(s * 0.18, y - 0.24, front + 0.06 + box.size.z * 0.5)
			if not _busy[o] and a.has_hand(o):
				var lone := clampf(maxf(mine, rig._ik_w[o] if rig._ik_target[o] != null else 0.0), 0.0, 1.0) # quanto o gesto já tirou uma das mãos
				var middle := Vector3(0.0, y - 0.22, front + 0.03 + box.size.z * 0.5)
				var at := Vector3(s * box.size.x * 0.5, middle.y - box.size.y * 0.15, front + 0.03 + minf(box.size.z * 0.5, DEEP))
				if box.size.x * 0.5 > WIDE: # larga demais para os lados: por baixo
					at = Vector3(s * 0.2, y - 0.22, front + 0.03 + minf(box.size.z * 0.5, 0.08))
					middle.y = at.y + box.size.y * 0.5
				if lone < 1.0:
					_palm_to(a, rig, o, at * Vector3(-1, 1, 1), lone)
					var here := _palm_to(a, rig, h, at.lerp(palm, lone), mine)
					var hold := at - middle # onde a mão pega, visto do meio da peça: desce pelo lado até a quina e só então vai para baixo do meio
					var edge := Vector3(hold.x, -box.size.y * 0.5 - 0.012, hold.z)
					var under := Vector3(0.0, edge.y, 0.0)
					hold = hold.lerp(edge, lone / 0.3) if lone < 0.3 else edge.lerp(under, (lone - 0.3) / 0.7)
					return Transform3D(up * turn, at.lerp(here, minf(lone / 0.3, 1.0)) - up * (hold + box.get_center()))
	return Transform3D(up * turn, _palm_to(a, rig, h, palm, mine) + up * off)


## Leva a palma `i` a `to`; devolve onde ela ficou. `own`: quanto do braço o gesto já decidiu (1 = fica como está).
func _palm_to(a, rig, i: int, to: Vector3, own := 0.0) -> Vector3:
	_busy[i] = true
	rig.close_hand(i, true)
	if own >= 1.0:
		_wrist = _hand(a, rig, i)
		return _wrist * Vector3(0, -PALM, 0)
	var arm: Node3D = a._arms[i]
	var from := arm.position
	var sol := Pose.limb(to - from, Pose.UPPER_ARM, Pose.FOREARM + PALM, Vector3(-0.7 if i == 0 else 0.7, -0.8, -0.35))
	var elbow: Node3D = rig._elbows[i]
	var fore := Basis(Vector3.RIGHT, sol.origin.x)
	var upper := sol.basis
	if own > 0.0:
		upper = Pose.blend_basis(upper, arm.basis, own)
		fore = Basis(Vector3.RIGHT, lerpf(sol.origin.x, elbow.rotation.x, own))
	arm.basis = upper
	elbow.basis = fore
	var turn := upper * fore
	_wrist = Transform3D(turn, from + upper * elbow.position - turn.y * Pose.FOREARM) # o mesmo que `_hand`, sem reler os nós
	return _wrist.origin - turn.y * PALM


func _palm_at(a, rig, i: int) -> Vector3:
	return _hand(a, rig, i) * Vector3(0, -PALM, 0)


## A mão no corpo.
func _hand(a, rig, i: int) -> Transform3D:
	return a._arms[i].transform * rig._elbows[i].transform * Transform3D(Basis(), Vector3(0, -Pose.FOREARM, 0))


## O último passo do quadro de quem mexeu nos braços ou no tronco depois da pose: a peça vai com a mão; a pousada fica onde está.
func settle(a, rig) -> void:
	if _tool_hand >= 0 and a._tool != null and a._tool.visible:
		a._tool.transform = _hand(a, rig, _tool_hand) * _tool_rel
		_moved(a, rig, _tool_hand, a._tool)
	if _seat < 0 or a.in_hands == null or a.load_shape.is_empty() or not a.in_hands.visible:
		return
	if _seat == GROUND:
		_ease_to(a, a.transform.affine_inverse() * _spot.down) # o mesmo caminho da pose, sem salto
		return
	else:
		var hand := _hand(a, rig, _seat)
		a.in_hands.transform = hand * _rel
		if a.load_shape.way == Grips.HANDLE: # pende da alça, qualquer que seja o giro da mão
			var up: Basis = a._body.transform.basis.inverse() * (a.load_shape.turn as Basis)
			a.in_hands.transform = Transform3D(up, hand * Vector3(0, -PALM, 0) - up * (a.load_shape.handle.at as Vector3))
		_clear_body(a, rig)
		if a._clock - _from_at < EASE_S:
			_ease_to(a, a._body.transform * a.in_hands.transform)
		_moved(a, rig, _seat, a.in_hands)
	_was = a._body.transform * a.in_hands.transform


const SKIN := 0.96 ## do tamanho do tronco e da cabeça: a roupa cede este pouco

## A pose de poder (ou o tranco) levou a mão para junto do corpo: a carga sai dele pelo caminho mais curto, e a palma vai com ela.
func _clear_body(a, rig) -> void:
	var load: MeshInstance3D = a.in_hands
	var box := load.mesh.get_aabb()
	var solids := _solids(a)
	var palm := _palm_at(a, rig, _seat)
	for turn in 8:
		var out := _way_out(load.transform, box, solids)
		if out == Vector3.ZERO:
			return
		load.transform.origin += out
		palm += out
		var reach: Vector3 = palm - a._arms[_seat].position
		if reach.length() > REACH: # o braço não chega: a mão desliza na peça; se nem assim, a peça volta com ela e sai por outro lado
			var near: Vector3 = a._arms[_seat].position + reach.normalized() * REACH
			if a.load_shape.way != Grips.HANDLE:
				palm = load.transform * (load.transform.affine_inverse() * near).clamp(box.position, box.end)
				reach = palm - a._arms[_seat].position
				near = a._arms[_seat].position + reach.limit_length(REACH)
			load.transform.origin += near - palm
			palm = near
		_palm_to(a, rig, _seat, palm)


## O tronco e a cabeça, como a esfera de raio 1 esticada até eles (no espaço do corpo).
static func _solids(a) -> Array[Transform3D]:
	var trunk: AABB = a._torso.mesh.get_aabb()
	return [a._torso.transform * Transform3D(Basis.from_scale(trunk.size * 0.5 * SKIN), trunk.get_center()),
		Transform3D(a._head.basis * Basis.from_scale(Vector3(0.115, 0.135, 0.115)), a._head.position)]


## Quanto a caixa `box` em `place` precisa andar para sair dos elipsoides `solids`.
static func _way_out(place: Transform3D, box: AABB, solids: Array[Transform3D]) -> Vector3:
	var out := Vector3.ZERO
	for turn in 4:
		var hit := false
		for solid in solids:
			var seen := solid.affine_inverse() * Transform3D(place.basis, place.origin + out)
			var q := _nearest(seen, box)
			var deep := 1.0 - q.length()
			if deep <= 0.001:
				continue
			hit = true
			var way := q.normalized() if q.length() > 0.05 else Vector3(0, 0, 1)
			out += solid.basis * (way * (deep + 0.002))
		if not hit:
			break
	return out


## O ponto da caixa mais perto da origem (a esfera de raio 1 em que o elipsoide virou).
static func _nearest(seen: Transform3D, box: AABB) -> Vector3:
	var half := box.size * 0.5
	var p := seen * box.get_center()
	var at := Vector3.ZERO
	for turn in 6:
		for i in 3:
			var axis := seen.basis[i]
			var to := clampf(at[i] - p.dot(axis) / maxf(axis.length_squared(), 0.000001), -half[i], half[i])
			p += axis * (to - at[i])
			at[i] = to
	return p


func _moved(a, rig, h: int, prop: Node3D) -> void:
	if held_by[h] == null:
		return
	held_by[h].at = prop.transform
	for i in 2:
		if held_by[i] != null and (i == h or not held_by[i].has("first")):
			held_by[i].palm = _palm_at(a, rig, i)
