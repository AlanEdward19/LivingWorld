extends RefCounted
## #1192: o corpo solto de quem um impacto derrubou: 13 pontos com peso, presos por ossos de tamanho fixo e limites de junta (integração de Verlet).
## O MEIO do tronco está sempre onde o motor diz (`loose_path.gd`): o que se solta é o resto. Parede e chão seguram cada ponto e cada osso. Só
## desenho e sem sorteio: os mesmos quadros dão a mesma queda.

const Pose := preload("res://Scenes/body_pose.gd")

enum {HIP_L, HIP_R, SHO_L, SHO_R, HEAD, ELB_L, ELB_R, HAN_L, HAN_R, KNE_L, KNE_R, ANK_L, ANK_R}
const COUNT := 13
const TRUNK: Array[int] = [HIP_L, HIP_R, SHO_L, SHO_R]
## O quanto cada parte cede num osso (o inverso do peso): o tronco pesa, a mão não.
const EASE: Array[float] = [0.35, 0.35, 0.35, 0.35, 0.8, 1.2, 1.2, 1.6, 1.6, 0.9, 0.9, 1.3, 1.3]
const THICK: Array[float] = [0.10, 0.10, 0.085, 0.085, 0.125, 0.05, 0.05, 0.04, 0.04, 0.06, 0.06, 0.05, 0.05] ## raio de cada ponto (unidades do boneco)
const PASSES := 3
const GRAVITY_M := 9.81
const FASTEST := 16.0 ## u/s: nenhum membro chicoteia mais que isto
const DRAG := 1.2 ## 1/s
const RUB := 14.0 ## 1/s: o atrito do ponto no chão
const LIMP_S := 0.35 ## parado por isto, descansa: nenhuma conta até se levantar
const REST_U := 0.06 ## u/s
const RISE_MS := 1300.0 ## o que o corpo leva para se pôr de pé, antes do instante do motor
const RISE_S := 0.3 ## a mistura com a pose de sempre
const MAX_DT := 1.0 / 30.0
const MOST_PARTS := 15 ## meio segundo: mais que isso o corpo já está no chão

var actor
var pts := PackedVector3Array() ## no mundo
var old := PackedVector3Array()
var bones: Array = [] ## [a, b, tamanho, só mínimo]
var ground_of := Callable() ## (Vector3) -> altura do chão
var solids: Array[AABB] = [] ## o que está de pé em volta
var out := false ## desacordado: não protege nada
var guard := 0.0 ## 0..1: o quanto os braços protegem a cabeça
var resting := false
var weight := 1.0 ## 1 = o corpo é o solto; 0 = a pose de sempre
var size := 1.0
var _still := 0.0
var _rise_from := PackedVector3Array()
var _face_down := false
var _yaw := 0.0
var _last_dt := 1.0 / 60.0


func _init(who) -> void:
	actor = who
	_read()


## Os pontos do corpo como está desenhado agora: a queda sai da pose em curso, sem salto.
func _read() -> void:
	var a = actor
	size = a.scale.y
	var at: Transform3D = a.global_transform
	var body: Transform3D = at * a._body.transform
	pts.resize(COUNT)
	for i in 2:
		var leg: Transform3D = at * a._legs[i].transform
		var arm: Transform3D = body * a._arms[i].transform
		pts[HIP_L + i] = leg.origin
		pts[SHO_L + i] = arm.origin
		pts[ELB_L + i] = arm * Vector3(0, -Pose.UPPER_ARM, 0)
		pts[HAN_L + i] = arm * (Vector3(0, -Pose.UPPER_ARM, 0) + a._rig._elbows[i].basis * Vector3(0, -Pose.FOREARM, 0))
		pts[KNE_L + i] = leg * Vector3(0, -a.thigh, 0)
		pts[ANK_L + i] = leg * (Vector3(0, -a.thigh, 0) + a._rig._knees[i].basis * Vector3(0, -a.shin, 0))
	pts[HEAD] = body * a._head.transform * Vector3(0, 0.1, 0)
	old = pts.duplicate()
	var wide: float = 2.0 * a.LEG_X * size
	var broad: float = absf(a._arms[1].position.x - a._arms[0].position.x) * size
	var tall: float = (a._arms[0].position.y - a.hip_y) * size
	var cross := sqrt(tall * tall + pow((wide + broad) / 2.0, 2))
	var side := sqrt(tall * tall + pow((broad - wide) / 2.0, 2))
	var crown: float = (a._head.position.y + 0.1 - a._arms[0].position.y) * size
	var neck := sqrt(crown * crown + pow(broad / 2.0, 2))
	bones = [[HIP_L, HIP_R, wide, false], [SHO_L, SHO_R, broad, false], [HIP_L, SHO_L, side, false], [HIP_R, SHO_R, side, false],
		[HIP_L, SHO_R, cross, false], [HIP_R, SHO_L, cross, false], [HEAD, SHO_L, neck, false], [HEAD, SHO_R, neck, false],
		[HEAD, HIP_L, (tall + crown) * 0.88, true], [HEAD, HIP_R, (tall + crown) * 0.88, true]] # o pescoço dobra até aqui
	for i in 2:
		bones.append_array([[SHO_L + i, ELB_L + i, Pose.UPPER_ARM * size, false], [ELB_L + i, HAN_L + i, Pose.FOREARM * size, false],
			[HIP_L + i, KNE_L + i, a.thigh * size, false], [KNE_L + i, ANK_L + i, a.shin * size, false],
			[SHO_L + i, HAN_L + i, (Pose.UPPER_ARM + Pose.FOREARM) * 0.45 * size, true], # cotovelo e joelho não fecham de todo
			[HIP_L + i, ANK_L + i, (a.thigh + a.shin) * 0.42 * size, true],
			[SHO_L + 1 - i, KNE_L + i, tall * 0.75, true]]) # nem a coxa entra na barriga
	bones.append([KNE_L, KNE_R, wide * 0.8, true])


func middle() -> Vector3:
	return (pts[HIP_L] + pts[HIP_R] + pts[SHO_L] + pts[SHO_R]) / 4.0


## Um quadro da queda. `root` = onde o motor tem o corpo (mundo, no plano do chão); `height` = a altura dele (u) acima do chão; `air` = no ar.
## Num quadro comprido a conta anda em partes: o corpo cai no tempo do mundo, e não no dos quadros.
func fall(dt: float, root: Vector3, height: float, air: bool, gravity: float) -> void:
	var parts := clampi(ceili(dt / MAX_DT), 1, MOST_PARTS)
	for i in parts:
		_fall(minf(dt / parts, MAX_DT), root, height, air, gravity)


func _fall(step: float, root: Vector3, height: float, air: bool, gravity: float) -> void:
	if resting or step <= 0.0:
		return
	var keep := exp(-DRAG * step) * step / _last_dt
	_last_dt = step
	var pull := Vector3(0, -gravity * step * step, 0)
	for i in COUNT:
		var now := pts[i]
		pts[i] = now + ((now - old[i]) * keep).limit_length(FASTEST * step) + pull
		old[i] = now
	_hold(root, height, air)
	if guard > 0.0 and not out:
		_shield()
	for turn in PASSES:
		for bone: Array in bones:
			var a: int = bone[0]
			var b: int = bone[1]
			var gap := pts[b] - pts[a]
			var length := gap.length()
			if length < 0.0001 or (bone[3] and length >= bone[2]):
				continue
			gap *= (length - bone[2]) / length / (EASE[a] + EASE[b])
			pts[a] += gap * EASE[a]
			pts[b] -= gap * EASE[b]
		_hold(root, height, air)
		_stop(step, root, turn == PASSES - 1)
	var fastest := 0.0
	for i in COUNT:
		fastest = maxf(fastest, pts[i].distance_squared_to(old[i]))
	_still = _still + step if sqrt(fastest) < REST_U * step and not air else 0.0
	resting = _still >= LIMP_S


## O meio do tronco no lugar do motor: o tronco vai com ele e os membros vêm atrás pelos ossos.
func _hold(root: Vector3, height: float, air: bool) -> void:
	var off := root - middle()
	off.y = 0.0
	if air:
		off.y = root.y + height + _core() - middle().y
	for i: int in TRUNK:
		pts[i] += off
		old[i] += off


## A altura do meio do tronco sobre os pés de quem o motor mede no ar: a do corpo como ele está virado agora.
func _core() -> float:
	var low := INF
	for i in COUNT:
		low = minf(low, pts[i].y - THICK[i] * size)
	return clampf(middle().y - low, 0.1 * size, 0.75 * size)


## Chão e paredes: cada ponto fica do lado de fora, do lado em que o corpo está.
func _stop(step: float, root: Vector3, last: bool) -> void:
	var hub := Vector3(root.x, 0.0, root.z)
	for i in COUNT:
		var p := pts[i]
		var thick := THICK[i] * size
		for box: AABB in solids:
			var fat := box.grow(thick)
			if p.y > fat.end.y or p.x < fat.position.x and hub.x < fat.position.x or p.x > fat.end.x and hub.x > fat.end.x \
					or p.z < fat.position.z and hub.z < fat.position.z or p.z > fat.end.z and hub.z > fat.end.z:
				continue
			hub.y = p.y
			var hit: Variant = fat.intersects_segment(hub, p)
			if hit != null and not fat.has_point(hub):
				p = hit
				old[i] = old[i].lerp(p, 0.8) # bateu: perde o embalo
		var floor_y: float = ground_of.call(p) + thick
		if p.y < floor_y:
			p.y = floor_y
			if last:
				var rub := 1.0 - exp(-RUB * step)
				old[i] = Vector3(lerpf(old[i].x, p.x, rub), maxf(old[i].y, p.y), lerpf(old[i].z, p.z, rub))
		pts[i] = p


## Acordado, no ar: as mãos procuram a cabeça e os joelhos sobem.
func _shield() -> void:
	var front := front_of()
	for i in 2:
		pts[HAN_L + i] = pts[HAN_L + i].lerp(pts[HEAD] + front * 0.1 * size, 0.12 * guard)
		pts[KNE_L + i] = pts[KNE_L + i].lerp(pts[HIP_L + i] + (front * 0.8 - spine() * 0.6) * actor.thigh * size, 0.05 * guard)


func spine() -> Vector3:
	return (pts[SHO_L] + pts[SHO_R] - pts[HIP_L] - pts[HIP_R]).normalized()


func front_of() -> Vector3:
	return (pts[SHO_R] - pts[SHO_L]).cross(spine()).normalized()


## O impulso no corpo: quem o recebe começa a girar em torno do meio (o golpe pega acima dele): `spin` diz quanto.
func kick(way: Vector3, speed_u: float, spin := 0.6) -> void:
	for i in COUNT:
		var up := clampf((pts[i].y - actor.global_position.y) / (0.9 * size), 0.0, 1.2)
		old[i] -= way * speed_u * _last_dt * (1.15 - spin * (1.2 - up))


## ---- levantar --------------------------------------------------------------------------------------------------------

## Os pontos de quem se levanta: de bruços empurra o chão e ajoelha; de costas senta e ajoelha. Em volta de `x` à direita, `y` acima, `z` à frente.
const PUSH := [[-0.08, 0.16, 0.0], [0.08, 0.16, 0.0], [-0.2, 0.34, 0.33], [0.2, 0.34, 0.33], [0.0, 0.46, 0.45], [-0.25, 0.2, 0.36], [0.25, 0.2, 0.36],
	[-0.23, 0.04, 0.42], [0.23, 0.04, 0.42], [-0.09, 0.06, -0.2], [0.09, 0.06, -0.2], [-0.09, 0.06, -0.45], [0.09, 0.06, -0.45]]
const SIT := [[-0.08, 0.11, -0.05], [0.08, 0.11, -0.05], [-0.2, 0.39, -0.17], [0.2, 0.39, -0.17], [0.0, 0.56, -0.13], [-0.27, 0.24, -0.25], [0.27, 0.24, -0.25],
	[-0.26, 0.06, -0.3], [0.26, 0.06, -0.3], [-0.1, 0.24, 0.16], [0.12, 0.1, 0.2], [-0.1, 0.05, 0.33], [0.12, 0.05, 0.44]]
const KNEEL := [[-0.08, 0.3, 0.0], [0.08, 0.3, 0.0], [-0.21, 0.58, 0.1], [0.21, 0.58, 0.1], [0.0, 0.76, 0.14], [-0.24, 0.43, 0.17], [0.26, 0.42, 0.08],
	[-0.12, 0.34, 0.24], [0.22, 0.3, 0.12], [-0.09, 0.3, 0.24], [0.09, 0.06, 0.02], [-0.09, 0.05, 0.22], [0.09, 0.06, -0.23]]
const STAND := [[-0.08, 0.52, 0.0], [0.08, 0.52, 0.0], [-0.22, 0.82, 0.0], [0.22, 0.82, 0.0], [0.0, 1.0, 0.02], [-0.23, 0.65, 0.0], [0.23, 0.65, 0.0],
	[-0.23, 0.51, 0.02], [0.23, 0.51, 0.02], [-0.08, 0.27, 0.01], [0.08, 0.27, 0.01], [-0.08, 0.02, 0.0], [0.08, 0.02, 0.0]]


## O rumo com que ele fica de pé: o do corpo caído, para a cabeça se está de bruços, para os pés se está de costas.
func rise_yaw() -> float:
	return _yaw


func rising() -> bool:
	return not _rise_from.is_empty()


## `k` 0..1: do chão a de pé, no ponto `root`.
func rise(k: float, root: Vector3) -> void:
	if _rise_from.is_empty():
		_rise_from = pts.duplicate()
		_face_down = front_of().y < 0.0
		var along := spine() * (1.0 if _face_down else -1.0)
		_yaw = atan2(along.x, along.z)
	var first := smoothstep(0.0, 0.35, k)
	var second := smoothstep(0.35, 0.7, k)
	var third := smoothstep(0.7, 1.0, k)
	var turn := Basis(Vector3.UP, _yaw).scaled(Vector3.ONE * size)
	var low: Array = PUSH if _face_down else SIT
	var legs: float = actor.hip_y / 0.52
	for i in COUNT:
		var goal := _key(low[i], 1.0).lerp(_key(KNEEL[i], legs), second).lerp(_key(STAND[i], legs), third)
		var at := root + turn * goal
		at.y += ground_of.call(at) - root.y
		pts[i] = _rise_from[i].lerp(at, first)
	for turn_i in 2: # a mistura entre as chaves não estica o osso
		for bone: Array in bones:
			var gap := pts[bone[1]] - pts[bone[0]]
			var length := gap.length()
			if length < 0.0001 or (bone[3] and length >= bone[2]):
				continue
			gap *= (length - bone[2]) / length * 0.5
			pts[bone[0]] += gap
			pts[bone[1]] -= gap
	for i in COUNT:
		pts[i].y = maxf(pts[i].y, ground_of.call(pts[i]) + minf(THICK[i], 0.05) * size)
	old = pts.duplicate()


static func _key(at: Array, legs: float) -> Vector3:
	return Vector3(at[0], at[1] * legs, at[2])


## ---- os pontos viram o boneco ----------------------------------------------------------------------------------------

func draw() -> void:
	if weight <= 0.0 or actor._rig == null or not actor._rig.active:
		return
	var a = actor
	var inside: Transform3D = a.global_transform.affine_inverse()
	var p: Array[Vector3] = []
	for i in COUNT:
		p.append(inside * pts[i])
	var hip := (p[HIP_L] + p[HIP_R]) / 2.0
	var up := ((p[SHO_L] + p[SHO_R]) / 2.0 - hip).normalized()
	var trunk := _frame(up, p[SHO_R] - p[SHO_L] + p[HIP_R] - p[HIP_L])
	_blend(a._body, trunk, hip - trunk * Vector3(0, a.hip_y, 0))
	var back := trunk.inverse()
	var neck: Vector3 = a._body.position + a._body.basis * a._head.position
	var look := back * (p[HEAD] - neck)
	_blend(a._head, _toward(Vector3.UP, look.normalized()), a._head.position)
	for i in 2:
		var upper := (back * (p[ELB_L + i] - p[SHO_L + i])).normalized()
		var fore := (back * (p[HAN_L + i] - p[ELB_L + i])).normalized()
		var arm := _limb(upper, fore, -1.0)
		_blend(a._arms[i], arm, a._arms[i].position)
		_blend(a._rig._elbows[i], Basis(Vector3.RIGHT, -upper.angle_to(fore)), a._rig._elbows[i].position)
		var thigh := (p[KNE_L + i] - p[HIP_L + i]).normalized()
		var shin := (p[ANK_L + i] - p[KNE_L + i]).normalized()
		_blend(a._legs[i], _limb(thigh, shin, 1.0, trunk.x), p[HIP_L + i])
		_blend(a._rig._knees[i], Basis(Vector3.RIGHT, thigh.angle_to(shin)), a._rig._knees[i].position)
		var flat := clampf(1.0 - absf(shin.y), 0.0, 1.0)
		var down := clampf(-trunk.z.y, 0.0, 1.0) # de bruços a ponta do pé deita
		_blend(a._rig._ankles[i], Basis(Vector3.RIGHT, flat * lerpf(0.35, 1.35, down)), a._rig._ankles[i].position)
	_blend(a._rig._pelvis, trunk, hip)
	a._rig.settle_held(a)
	if weight >= 1.0 and a.skin != null: # #1188: solto, a pose de sempre não roda: o corpo novo segue daqui
		a.skin.follow()


func _blend(node: Node3D, basis: Basis, at: Vector3) -> void:
	if weight >= 1.0:
		node.transform = Transform3D(basis.scaled_local(node.scale), at)
		return
	var held := node.scale
	node.quaternion = node.basis.orthonormalized().get_rotation_quaternion().slerp(basis.get_rotation_quaternion(), weight)
	node.scale = held
	node.position = node.position.lerp(at, weight)


## Os eixos de um tronco: `up` ao longo dele, a direita o mais perto que dá de `right`.
static func _frame(up: Vector3, right: Vector3) -> Basis:
	var x := (right - up * right.dot(up)).normalized()
	return Basis(x, up, x.cross(up))


static func _toward(from: Vector3, to: Vector3) -> Basis:
	if from.dot(to) < -0.999:
		return Basis(Vector3.RIGHT, PI)
	return Basis(Quaternion(from, to))


## O osso de cima de um membro que pende em -Y e dobra no eixo X (`bend` +1 joelho, -1 cotovelo). Esticado, a dobra segue `side`.
static func _limb(upper: Vector3, lower: Vector3, bend: float, side := Vector3.RIGHT) -> Basis:
	var axis := upper.cross(lower) * bend
	var sure := clampf(axis.length() * 4.0, 0.0, 1.0)
	axis = (axis.normalized() * sure + side * (1.0 - sure)) if sure > 0.0 else side
	return _frame(-upper, axis if absf(axis.normalized().dot(upper)) < 0.98 else Vector3.BACK)
