extends RefCounted
## #1188: o que o boneco segura, no fim de cada pose (`npc_rig.finalize`): a peça manda e a mão vai até ela; o que mexe nos braços depois (cambalear,
## poder, corpo solto) chama `settle`, e a peça segue a mão. A carga nunca some nem flutua: quem precisa das duas mãos (cabo comprido, sentar,
## vestir, passar mal) a pousa no chão ao lado; sem lugar para pousar, ela fica numa mão e a outra trabalha. Só desenho: no motor ela segue com ele.
## Só existe para quem tem ferramenta ou carga; os pontos são do corpo (unidades do boneco), salvo dito.

const Pose := preload("res://Scenes/body_pose.gd")
const Grips := preload("res://Scenes/npc_grips.gd")
const Grid := preload("res://Scenes/grid.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const UseAnchor := preload("res://Scenes/use_anchor.gd")

const PALM := 0.04 ## do punho ao meio da palma (`NpcMesh.hand`)
const REACH := Pose.UPPER_ARM + Pose.FOREARM + PALM - 0.001
const DEEP := 0.10 ## as mãos pegam os lados até esta distância da face de trás da peça: mais longe o braço não chega
const WIDE := 0.22 ## meia largura até onde as mãos vão pelos lados; a peça mais larga se segura por baixo
const EASE_S := 0.3 ## da mão ao chão, de uma mão à outra e de volta
const ASIDE := 0.32 ## do meio do corpo à beira da carga pousada
const GROUND := 2 ## `_seat`: 0 e 1 são as mãos

var _busy: Array[bool] = [false, false] ## a mão tem algo neste quadro
var held_by: Array = [null, null] ## #1188: o que cada mão segura, para o corpo novo pôr a palma dele ali: {palm, axis, first, wide, hang, prop, at} no corpo
var _tool_hand := -1
var _tool_rel := Transform3D() ## a peça vista da mão
var _seat := -1 ## onde a carga está: 0 ou 1 (a mão), GROUND, −1 em lugar nenhum
var _rel := Transform3D()
var _down := Transform3D() ## a carga pousada, no mundo
var _down_key: Array = []
var _spot_free := false
var _was := Transform3D() ## a carga no último desenho, vista do ator
var _from := Transform3D() ## de onde ela sai na troca de lugar
var _from_at := -INF
var _palm_y := 0.0


## Tem o que segurar (ou a mão ainda fechada, a abrir)? Quem anda de mãos vazias para aqui.
static func needed(a, rig) -> bool:
	return a._tool != null and a._tool.visible or a._held != null and not a.load_shape.is_empty() or rig._closed[0] or rig._closed[1]


func holds(i: int) -> bool:
	return _busy[i]


func hold(a, rig, lying: bool) -> void:
	_busy[0] = false; _busy[1] = false
	held_by[0] = null; held_by[1] = null
	_tool_hand = -1
	var m: int = a.main_hand()
	var tool: bool = a._tool != null and a._tool.visible
	if tool and m < 0: # sem mão nenhuma não segura nada
		a._tool.visible = false
		tool = false
	var load: bool = a._held != null and not a.load_shape.is_empty() and a.wants_held()
	var seat := -1
	if load:
		seat = _seat_for(a, rig, m, tool, lying)
		a._held.visible = seat >= 0 # na cama, só guardada por ora
	if tool:
		_hold_tool(a, rig, m, load and seat == 1 - m)
	if load and seat >= 0:
		_hold_load(a, rig, seat)
	else:
		_seat = -1
	for i in 2:
		if not _busy[i]:
			rig.close_hand(i, false)


## A mão que os gestos deixam livre (a direita), a outra se a ferramenta está nela, ou o chão.
func _seat_for(a, rig, m: int, tool: bool, lying: bool) -> int:
	if m < 0:
		return -1
	if lying and a._last_effective != "fallen":
		return -1
	var hand := 0 if a.has_hand(0) else 1
	if tool and hand == m:
		hand = 1 - m if a.has_hand(1 - m) else -1
	var both: bool = tool and (hand < 0 or float(Grips.of(a._tool_kind).get("second", 0.0)) != 0.0 or a.load_shape.way == Grips.SIDES)
	var taken: bool = a.load_shape.way == Grips.SIDES and rig._ik_target[0] != null and rig._ik_target[1] != null # o gesto quer as duas mãos (apanhar, empurrar)
	if lying or not a.is_moving() and (both or taken or UseMotion.drawn_here(a._last_effective)):
		if _find_spot(a, tool) or hand < 0:
			return GROUND
	return maxi(hand, 0) if hand >= 0 or not tool else GROUND


## Onde pousar a carga: dos lados, atrás ou à frente, fora do golpe, das paredes, das cercas e dos móveis. O lugar fica no mundo até a pessoa sair dele.
func _find_spot(a, tool: bool) -> bool:
	var key := [a.position.snappedf(0.05), snappedf(a.rotation.y, 0.2), a._held.mesh, tool, a._tool_kind if tool else "", a.use_boxes.size(), a._last_effective]
	if key == _down_key:
		return _spot_free
	_down_key = key
	var box: AABB = a.load_shape.box
	var half := box.size * 0.5
	var out := ASIDE + half.x
	var back := 0.26 + half.z
	var s := 1.0 if a.main_hand() == 0 else -1.0
	var rects: Array[Rect2] = a.around()
	var k: float = Grid.cell_meters * maxf(a.scale.y, 0.01)
	var lies: bool = UseMotion.lying(a._last_effective)
	var places: Array[Vector2] = [Vector2(s * out, 0.0), Vector2(-s * out, 0.0), Vector2(s * out, -back), Vector2(-s * out, -back), Vector2(0.0, -back), Vector2(s * out, back), Vector2(-s * out, back)]
	_spot_free = false
	var at := places[0]
	for place in places:
		var part := Rect2(place - Vector2(half.x, half.z), Vector2(box.size.x, box.size.z))
		if lies and absf(place.x) < 0.1 or tool and part.intersects(a.swing().full) or a.SwingRoom.hits(part, Vector2(a.position.x, a.position.z), a.rotation.y, a.scale.x, rects):
			continue
		var solid := AABB(Vector3(part.position.x, 0.02, part.position.y) * k, Vector3(part.size.x, box.size.y, part.size.y) * k)
		if a.use_boxes.any(func(entry) -> bool: return (entry.box as AABB).intersects(solid)):
			continue
		at = place
		_spot_free = true
		break
	var up := Vector3(at.x - box.get_center().x, a.floor_under(Vector3(at.x, 0.0, at.y)) - box.position.y, at.y - box.get_center().z)
	_down = a.transform * Transform3D(a.load_shape.turn, up)
	return _spot_free


func _hold_tool(a, rig, m: int, single: bool) -> void:
	var s := -1.0 if m == 0 else 1.0
	var kind: String = a._tool_kind
	var arm: Node3D = a._arms[m]
	if not Grips.stands(kind): # o quadril vai com o tronco no golpe: parado, ele furava a saia
		rig._pelvis.rotation = Vector3(a._body.rotation.x, a._body.rotation.y, 0.0)
	var way := Grips.place(kind, rig.swing, s, arm.position.y, a.work_arc == a.SwingRoom.BRIEF)
	var grip := 0.0 # onde a mão pega, ao longo do cabo
	if Grips.stands(kind): # em pé, a ponta no chão: não se inclina com o corpo; a mão pega na altura dela
		grip = clampf((a._body.transform * arm.position).y - Grips.STAND_HAND - way.origin.y, 0.1, 1.0)
		way = a._body.transform.affine_inverse() * way
	if m == 0: # a outra mão, se a peça não a pede: solta (o braço do golpe era o dela)
		a._arms[1].rotation = Vector3(-0.08 if Grips.stands(kind) else -0.5, 0, 0)
		rig._elbows[1].basis = Basis(Vector3.RIGHT, rig.LOOSE_FLEX + 0.16)
	var to := way * Vector3(0, grip, 0)
	way.origin += _palm_to(a, rig, m, to) - to
	a._tool.transform = way
	_tool_hand = m
	_tool_rel = _hand(a, rig, m).affine_inverse() * way
	held_by[m] = {"palm": way * Vector3(0, grip, 0), "axis": way.basis.y, "first": true, "prop": a._tool, "at": way}
	if rig._hem.visible and a._body.rotation.x > 0.08: # curvado no golpe, a saia cai reta da cintura em vez de deixar as pernas de fora
		rig._hem.rotation.x = -a._body.rotation.x
		rig._hem.scale *= Vector3(1.07, 1.0, 1.10) # e folga um pouco, com as pernas para dentro dela
		rig._hem_free = Vector3.ZERO
		rig.hip_z += 0.075 * sin(a._body.rotation.x)
		rig._pelvis.position.z = rig.hip_z
	var second := float(Grips.of(kind).get("second", 0.0))
	if second != 0.0 and not single and a.has_hand(1 - m):
		var from: Vector3 = a._arms[1 - m].position
		for k in 6: # o braço não chega até lá: a segunda mão pega mais perto da primeira
			if from.distance_to(way * Vector3(0, second, 0)) <= REACH:
				break
			second = move_toward(second, -0.065, 0.015)
		held_by[1 - m] = {"palm": _palm_to(a, rig, 1 - m, way * Vector3(0, second, 0)), "axis": way.basis.y}


## A carga pela forma dela: pela alça, com o braço caído; fina, fechada na mão; larga, com as duas mãos à frente da barriga (uma só, apoiada por
## baixo). Sempre de pé, sem girar com o braço. A mão que o gesto pede leva a carga com ela, na medida em que o gesto entra.
func _hold_load(a, rig, seat: int) -> void:
	var load: MeshInstance3D = a._held
	if seat != _seat:
		_from_at = a._clock if _seat >= 0 and not a.frozen else -INF
		_from = _was
		_seat = seat
	var goal: Transform3D ## visto do ator
	if seat == GROUND:
		goal = a.transform.affine_inverse() * _down
	else:
		goal = a._body.transform * _in_hand(a, rig, seat)
	var w := smoothstep(0.0, 1.0, (a._clock - _from_at) / EASE_S)
	_was = goal
	if w < 1.0:
		var turn := _from.basis.orthonormalized().get_rotation_quaternion().slerp(goal.basis.orthonormalized().get_rotation_quaternion(), w)
		var t: float = (a._clock - _from_at) / EASE_S # primeiro para o lado e só então para trás (e o contrário na volta): em linha reta cortava o quadril
		var early := smoothstep(0.0, 0.6, t)
		var late := smoothstep(0.4, 1.0, t)
		var across := early if seat == GROUND else late
		_was = Transform3D(Basis(turn).scaled_local(goal.basis.get_scale()), Vector3(lerpf(_from.origin.x, goal.origin.x, across), lerpf(_from.origin.y, goal.origin.y, w), lerpf(_from.origin.z, goal.origin.z, late if seat == GROUND else early)))
	load.transform = a._body.transform.affine_inverse() * _was
	if seat != GROUND:
		_rel = _hand(a, rig, seat).affine_inverse() * load.transform
		_note(a, rig, seat)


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
	held_by[h] = {"palm": _palm_at(a, rig, h), "axis": up * axis, "first": true, "prop": a._held, "at": a._held.transform}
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
		return _palm_at(a, rig, i)
	var arm: Node3D = a._arms[i]
	var sol := Pose.solve_limb(to - arm.position, Pose.UPPER_ARM, Pose.FOREARM + PALM, Vector3(-0.7 if i == 0 else 0.7, -0.8, -0.35))
	arm.basis = Pose.blend_basis(sol.basis, arm.basis, own) if own > 0.0 else sol.basis
	rig._elbows[i].basis = Basis(Vector3.RIGHT, lerpf(float(sol.flex), rig._elbows[i].rotation.x, own))
	return _palm_at(a, rig, i)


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
	if _seat < 0 or a._held == null or a.load_shape.is_empty() or not a._held.visible:
		return
	if _seat == GROUND:
		a._held.transform = a._body.transform.affine_inverse() * a.transform.affine_inverse() * _down
	else:
		a._held.transform = _hand(a, rig, _seat) * _rel
		_moved(a, rig, _seat, a._held)
	_was = a._body.transform * a._held.transform


func _moved(a, rig, h: int, prop: Node3D) -> void:
	if held_by[h] == null:
		return
	held_by[h].at = prop.transform
	for i in 2:
		if held_by[i] != null and (i == h or not held_by[i].has("first")):
			held_by[i].palm = _palm_at(a, rig, i)
