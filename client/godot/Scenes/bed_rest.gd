extends RefCounted
## #1249: o corpo deitado de costas numa peça MEDIDA (a cama, a esteira, o leito próprio): as costas, a nuca, a coxa e o pé encostam cada um
## no que está embaixo dele, na malha que a pessoa tem (altura, idade, roupa). Quem é mais comprido que o colchão desce até a nuca
## livrar a cabeceira e passa o pé da beira; a cabeça não sobe nela. A conta é feita uma vez por corpo e peça (`npc_actor.bed_rest`), não por
## quadro. Unidades do boneco no referencial do ator, +z para os pés; as caixas (`UseAnchor.measure`) chegam em metros.

const ClipProbe := preload("res://Scenes/clip_probe.gd")
const UseAnchor := preload("res://Scenes/use_anchor.gd")

const PRESS_M := 0.005 ## o tecido cede isto sob o peso; a madeira, nada
const CELL := Vector2(0.04, 0.02) ## da malha só conta o ponto mais baixo de cada quadrinho destes (unidades), visto de baixo; ao comprido, menor que `EDGE`
const NAPE := 0.2 ## a cabeça olha isto (rad) para os pés, deitada
const TILT_MAX := 0.6
const LEAN := 0.2 ## o corpo erguido no travesseiro encosta primeiro a ponta de baixo de cada malha
const PASSES := 5
const REACH_M := 1.2 ## o que tem o topo acima disto não é onde se deita (a prateleira, a parede)
const ARM_MAX := 0.9
const NEAR := 0.002 ## encostou
const LEVEL := 0.015 ## uma perna mais baixa que a outra por mais que isto passou da beira do colchão
const EDGE := 0.025 ## a beira de cada caixa conta esta folga (unidades): a respiração estica o tronco por cima dela


## {axis: altura do quadril, hip_z, tilt: o quanto o tronco se ergue no travesseiro, legs: [[altura da junta, inclinação], ...],
## arms: [o quanto cada um desce do ombro], hem: ver `_hem`}.
static func solve(a, boxes: Array, hip_z: float, k: float) -> Dictionary:
	var pieces := _pieces(boxes, k)
	var tops := pieces.filter(func(piece): return piece[1] <= REACH_M / k)
	var hip := Vector3(0, a.hip_y, 0)
	var trunk: Array = a._body.get_children() # o tronco e o que ele veste (o agasalho, o cinto); a barra e a pelve têm conta própria
	if a._rig != null:
		trunk = trunk.filter(func(part): return part != a._rig._hem and part != a._rig._pelvis)
	var back := _points(trunk, a._body, Transform3D(Basis(), -hip))
	var heads: Array = a._head.find_children("*", "MeshInstance3D", true, false)
	var facing := Transform3D(Basis(Vector3.RIGHT, NAPE - PI / 2.0) * Basis.from_scale(a._head.scale), Vector3.ZERO)
	var nape := _points(heads, a._head, facing)
	var neck: Vector3 = a._head.position - hip
	# a nuca livra a cabeceira (o que passa da altura dela e não cede) antes de medir o travesseiro: medido onde ela cairia, o alto subia na madeira
	var flat := Basis(Vector3.RIGHT, -PI / 2.0)
	var axis := _held(back, flat, Vector3(0, 0, hip_z), tops)
	var crown := 0.0
	for found in heads:
		var part := found as MeshInstance3D
		if part.mesh != null and part.visible:
			crown = minf(crown, (facing * _to_root(part, a._head) * part.mesh.get_aabb()).position.z)
	var head_z: float = hip_z + (flat * neck).z
	for piece in pieces:
		var box: AABB = piece[0]
		if not piece[2] and box.end.z < head_z and box.end.y > axis and box.position.y < axis + neck.y * sin(TILT_MAX) and absf(box.get_center().x) < box.size.x * 0.5:
			tops.erase(piece) # nela ninguém se apoia
			hip_z = maxf(hip_z, box.end.z + UseAnchor.CLEAR_M / k - crown - (flat * neck).z)
	var tilt := 0.0
	for _n in PASSES:
		var lean := Basis(Vector3.RIGHT, tilt - PI / 2.0)
		axis = _held(back, lean, Vector3(0, 0, hip_z), tops)
		var at := Vector3(0, axis, hip_z) + lean * neck
		var short := _held(nape, Basis(), Vector3(at.x, 0, at.z), tops) - at.y
		if short < NEAR:
			break
		tilt = minf(tilt + short / maxf(neck.y, 0.01), TILT_MAX)
	var legs: Array = []
	for leg: Node3D in a._legs:
		legs.append(_leg(leg, a, Vector3(leg.position.x, axis, hip_z), tops))
	if absf(legs[0][0] - legs[1][0]) > LEVEL: # na beira, a perna de fora fica junto da outra em vez de cair pelo lado da cama
		var high := 0 if legs[0][0] > legs[1][0] else 1
		legs[1 - high] = legs[high].duplicate()
	var arms: Array = []
	for i in a._arms.size():
		arms.append(_arm(a, i, Vector3(0, axis, hip_z), tilt, tops))
	return {"axis": axis, "hip_z": hip_z, "tilt": tilt, "legs": legs, "arms": arms, "hem": _hem(a, Vector3(0, axis, hip_z), tilt, legs, tops)}


## As caixas em unidades do boneco, [caixa, altura em que segura o corpo, cede], da mais alta à mais baixa (a primeira sob o ponto o segura).
static func _pieces(boxes: Array, k: float) -> Array:
	var out: Array = boxes.map(func(entry): return [AABB(entry.box.position / k, entry.box.size / k), entry.box.end.y / k - (PRESS_M / k if bool(entry.soft) else 0.0), bool(entry.soft)])
	out.sort_custom(func(one, other): return one[1] > other[1])
	return out


## O quanto o corpo a meio caminho de deitar precisa subir para nada dele atravessar a cama `boxes` (as pernas em pé varriam o colchão).
static func lift_over(a, boxes: Array, k: float) -> float:
	var parts: Array = [a._torso] + a._head.find_children("*", "MeshInstance3D", true, false)
	for leg in a._legs:
		parts += leg.find_children("*", "MeshInstance3D", true, false)
	return maxf(0.0, _held(_points(parts, a, Transform3D()), Basis(), Vector3.ZERO, _pieces(boxes, k)))


## O braço estendido ao lado do corpo desce do ombro até a mão ou o antebraço encostar; fora da cama não há onde pousar.
static func _arm(a, i: int, hip: Vector3, tilt: float, tops: Array) -> float:
	var arm: Node3D = a._arms[i]
	if a._rig != null and a._rig.built:
		a._rig.rest_elbow(i)
	var points := _points(arm.find_children("*", "MeshInstance3D", true, false), arm, Transform3D())
	var trunk := Basis(Vector3.RIGHT, tilt - PI / 2.0)
	var at := hip + trunk * (arm.position - Vector3(0, a.hip_y, 0))
	var length := 0.1
	for p in points:
		length = maxf(length, -p.y)
	var down := 0.0
	for _n in PASSES:
		var room := at.y - _held(points, trunk * Basis(Vector3.RIGHT, down), at, tops, INF)
		if room < NEAR:
			break
		down = minf(down + room / length, ARM_MAX)
	return down


## A barra da roupa cai ao longo das pernas, não do tronco erguido no travesseiro: [giro no tronco, fundo que cabe acima da cama].
static func _hem(a, hip: Vector3, tilt: float, legs: Array, tops: Array) -> Vector2:
	if a._rig == null or a._rig._hem == null or not a._rig._hem.visible:
		return Vector2(0.0, 1.0)
	var pitch: float = (float(legs[0][1]) + float(legs[1][1])) / 2.0
	var at := hip + Basis(Vector3.RIGHT, tilt - PI / 2.0) * Vector3(0, a._rig._waist_y - a.hip_y, 0)
	var points := _under(a._rig._hem.mesh)
	var deep: float = a._torso_base.z
	while deep > 0.1 and _held(points, Basis(Vector3.RIGHT, pitch - PI / 2.0) * Basis.from_scale(Vector3(a._torso_base.x, 1.0, deep)), at, tops) > at.y:
		deep -= 0.05
	return Vector2(pitch - tilt, maxf(deep, 0.1))


## A junta do quadril desce até a coxa encostar, e a perna se inclina até o pé encostar também; o pé fora da cama segue a coxa.
static func _leg(leg: Node3D, a, joint: Vector3, tops: Array) -> Array:
	var thigh := PackedVector3Array()
	var foot := PackedVector3Array()
	for p in _points(leg.find_children("*", "MeshInstance3D", true, false), leg, Transform3D()):
		if p.y > -a.thigh:
			thigh.append(p)
		else:
			foot.append(p)
	var pitch := 0.0
	var high := joint.y
	for _n in PASSES:
		var lean := Basis(Vector3.RIGHT, pitch - PI / 2.0)
		high = _held(thigh, lean, joint, tops, joint.y)
		var needs := _held(foot, lean, joint, tops, -INF)
		if needs == -INF:
			break
		if absf(high - needs) < NEAR:
			break
		pitch = clampf(pitch + (high - needs) / a.hip_y, -TILT_MAX, TILT_MAX)
	return [high, pitch]


## A que altura a origem dos `points` (girados por `turn`, na planta de `at`) fica para o mais baixo deles encostar no que está sob ele;
## `none` se nenhum está em cima de nada.
static func _held(points: PackedVector3Array, turn: Basis, at: Vector3, tops: Array, none: float = 0.0) -> float:
	var out := -INF
	for p in points:
		var q := turn * p
		var x := q.x + at.x
		var z := q.z + at.z
		for top in tops:
			if float(top[1]) - q.y <= out:
				break
			var box: AABB = top[0]
			if x > box.position.x - EDGE and x < box.end.x + EDGE and z > box.position.z - EDGE and z < box.end.z + EDGE:
				out = float(top[1]) - q.y
				break
	return out if out > -INF else none


## Os pontos de baixo (de quem está de costas) das malhas visíveis `parts` no referencial de `root`, levados por `to`.
static func _points(parts: Array, root: Node3D, to: Transform3D) -> PackedVector3Array:
	var out := PackedVector3Array()
	for found in parts:
		var part := found as MeshInstance3D
		if part != null and part.mesh != null and part.visible:
			out.append_array(to * _to_root(part, root) * _under(part.mesh))
	return out


static func _to_root(part: Node3D, root: Node3D) -> Transform3D:
	var xf := part.transform
	var up := part.get_parent() as Node3D
	while up != null and up != root:
		xf = up.transform * xf
		up = up.get_parent() as Node3D
	return xf


## O lado das costas (-z) da malha, um ponto por quadrinho: uma vez por malha compartilhada.
static var _backs := {}
static func _under(mesh: Mesh) -> PackedVector3Array:
	if not _backs.has(mesh):
		var low := {}
		for p in ClipProbe.mesh_points(mesh):
			var cell := Vector2i(roundi(p.x / CELL.x), roundi(p.y / CELL.y))
			if not low.has(cell) or p.z + p.y * LEAN < low[cell].z + low[cell].y * LEAN:
				low[cell] = p
		_backs[mesh] = PackedVector3Array(low.values())
	return _backs[mesh]
