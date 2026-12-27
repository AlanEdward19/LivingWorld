extends RefCounted
## #1249: o corpo deitado de costas numa peça MEDIDA (a cama, a esteira, o leito próprio): o quadril, os ombros, a nuca, a coxa e o pé
## encostam cada um no que está embaixo dele; o tronco fica no plano do colchão e quem dobra para o travesseiro é o pescoço, na malha que a pessoa tem (altura, idade, roupa). Quem é mais comprido que o colchão desce até a nuca
## livrar a cabeceira e passa o pé da beira; a cabeça não sobe nela. A conta é feita uma vez por corpo e peça (`npc_actor.bed_rest`), não por
## quadro. Unidades do boneco no referencial do ator, +z para os pés; as caixas (`UseAnchor.measure`) chegam em metros.

const ClipProbe := preload("res://Scenes/clip_probe.gd")
const UseAnchor := preload("res://Scenes/use_anchor.gd")

const PRESS_M := 0.005 ## o tecido cede isto sob o peso; a madeira, nada
const CELL := Vector2(0.04, 0.02) ## da malha só conta o ponto mais baixo de cada quadrinho destes (unidades), visto de baixo; ao comprido, menor que `EDGE`
const NAPE := 0.2 ## a cabeça de quem não tem peça medida embaixo olha isto (rad) para os pés
const NOD := Vector2(-0.15, 0.75) ## o quanto o pescoço dobra (rad): para trás e para a frente
const NECK_Y := -0.13 ## onde o pescoço dobra (na malha da cabeça, `NpcMesh.head`): dentro da gola
const PILLOW_M := 0.04 ## o travesseiro cede isto sob a cabeça
const TRUNK_MAX := 0.14 ## o tronco só se inclina até aqui (8 graus): o que as costas de cada um pedem para o quadril e os ombros encostarem
const SLIDE_M := 0.02 ## de quanto em quanto o corpo escorrega para os pés, até `SLIDES` vezes
const SLIDES := 10
const HOLLOW_M := 0.012 ## o ar aceito sob o quadril ou os ombros
const NOD_EASY := 0.43 ## além disto (25 graus) o queixo encosta no peito
const SINK_M := 0.013 ## de quanto em quanto o travesseiro cede mais, até `SINKS` vezes
const SINKS := 4
const CHEST := 0.6 ## acima disto (fração do quadril ao pescoço) as costas são os ombros; abaixo da metade, o quadril
const TILT_MAX := 0.6
const LEAN := 0.2 ## a cabeça dobrada no travesseiro encosta primeiro a ponta de baixo de cada malha
const PASSES := 5
const REACH_M := 1.2 ## o que tem o topo acima disto não é onde se deita (a prateleira, a parede)
const ARM_MAX := 0.9
const NEAR := 0.002 ## encostou
const LEVEL := 0.015 ## uma perna mais baixa que a outra por mais que isto passou da beira do colchão
const EDGE := 0.025 ## a beira de cada caixa conta esta folga (unidades): a respiração estica o tronco por cima dela


## {axis: altura do quadril, hip_z, tilt: o quanto o tronco se inclina, head: [posição no corpo, giro], legs: [[altura da junta, inclinação], ...],
## arms: [o quanto cada um desce do ombro], hem: ver `_hem`}.
static func solve(a, boxes: Array, hip_z: float, k: float) -> Dictionary:
	var pieces := _pieces(boxes, k)
	var tops := pieces.filter(func(piece): return piece[1] <= REACH_M / k)
	var hip := Vector3(0, a.hip_y, 0)
	var trunk: Array = a._body.get_children() # o tronco e o que ele veste (o agasalho, o cinto); a barra e a pelve têm conta própria
	if a._rig != null:
		trunk = trunk.filter(func(part): return part != a._rig._hem and part != a._rig._pelvis)
	var back := _points(trunk, a._body, Transform3D(Basis(), -hip))
	var heads: Array = a._head.find_children("*", "MeshInstance3D", true, false).filter(func(part): return a._hat == null or part != a._hat and not a._hat.is_ancestor_of(part)) # na cama, sem chapéu
	var facing := Transform3D(Basis(Vector3.RIGHT, NAPE - PI / 2.0) * Basis.from_scale(a._head.scale), Vector3.ZERO)
	var pivot := Vector3(0, NECK_Y * a._head.scale.y, 0)
	var nape := PackedVector3Array()
	for p in _points(heads, a._head, Transform3D(Basis.from_scale(a._head.scale), -pivot)):
		if p.y >= 0.0: # o cabelo comprido afunda no travesseiro: não é ele que segura a cabeça
			nape.append(p)
	var neck: Vector3 = a.HEAD_AT - hip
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
		if not piece[2] and box.end.z < head_z and box.end.y > axis and box.position.y < axis + neck.y * 0.5 and absf(box.get_center().x) < box.size.x * 0.5:
			tops.erase(piece) # nela ninguém se apoia
			hip_z = maxf(hip_z, box.end.z + UseAnchor.CLEAR_M / k - crown - (flat * neck).z)
	var hips := PackedVector3Array()
	var chest := PackedVector3Array()
	for p in back:
		if p.y < neck.y * 0.5:
			hips.append(p)
		elif p.y > neck.y * CHEST:
			chest.append(p)
	var pillows: Array = tops.map(func(top): return [top[0], float(top[1]) - (PILLOW_M / k if top[2] else 0.0)]) # o macio cede mais sob a cabeça que sob as costas
	pillows.sort_custom(func(one, other): return one[1] > other[1])
	var lain := [0.0, axis, INF, hip_z]
	for step in SLIDES: # os ombros no vão entre a dobra da coberta e o travesseiro, ou a nuca na beira dele: o corpo escorrega para os pés
		var z := hip_z + step * SLIDE_M / k
		var tried := _trunk(back, hips, chest, neck.y, z, tops)
		var nape_at := Vector3(0, tried[1], z) + Basis(Vector3.RIGHT, float(tried[0]) - PI / 2.0) * (neck + pivot)
		tried[2] = maxf(tried[2], _held(nape, Basis(Vector3.RIGHT, NOD.y - PI / 2.0), nape_at, pillows, -INF) - nape_at.y)
		if tried[2] < float(lain[2]) - NEAR:
			lain = tried + [z]
		if float(lain[2]) <= HOLLOW_M / k:
			break
	var tilt: float = lain[0]
	axis = lain[1]
	hip_z = lain[3]
	var trunk_at := Basis(Vector3.RIGHT, tilt - PI / 2.0)
	var mattress := axis - _depth(chest, trunk_at) # onde os ombros estão
	var nod := _easy_nod(nape, Vector3(0, axis, hip_z) + trunk_at * (neck + pivot), tops, pillows, mattress, k)
	var head := [a.HEAD_AT + pivot - Basis(Vector3.RIGHT, nod - tilt) * pivot, nod - tilt]
	var legs: Array = []
	for leg: Node3D in a._legs:
		legs.append(_leg(leg, a, Vector3(leg.position.x, axis, hip_z), tops))
	if absf(legs[0][0] - legs[1][0]) > LEVEL: # na beira, a perna de fora fica junto da outra em vez de cair pelo lado da cama
		var high := 0 if legs[0][0] > legs[1][0] else 1
		legs[1 - high] = legs[high].duplicate()
	var arms: Array = []
	for i in a._arms.size():
		arms.append(_arm(a, i, Vector3(0, axis, hip_z), tilt, tops))
	return {"axis": axis, "hip_z": hip_z, "tilt": tilt, "head": head, "legs": legs, "arms": arms, "hem": _hem(a, Vector3(0, axis, hip_z), tilt, legs, tops)}


## As costas não são retas (o quadril da mulher, o ombro do homem): o tronco inclina o que falta para o quadril e os ombros encostarem.
## [inclinação, altura do quadril, o ar que sobra sob o que ficou mais alto].
static func _trunk(back: PackedVector3Array, hips: PackedVector3Array, chest: PackedVector3Array, reach: float, z: float, tops: Array) -> Array:
	var at := Vector3(0, 0, z)
	var tilt := 0.0
	for _n in PASSES:
		var lean := Basis(Vector3.RIGHT, tilt - PI / 2.0)
		var short := _held(chest, lean, at, tops) - _held(hips, lean, at, tops)
		if absf(short) < NEAR:
			break
		tilt = clampf(tilt + short / maxf(reach * 0.75, 0.01), -TRUNK_MAX, TRUNK_MAX)
	var turn := Basis(Vector3.RIGHT, tilt - PI / 2.0)
	var axis := _held(back, turn, at, tops)
	return [tilt, axis, axis - minf(_held(chest, turn, at, tops, 0.0, 0.0), _held(hips, turn, at, tops, 0.0, 0.0))]


## O dobrar do pescoço sem o queixo no peito: com a cabeça grande no corpo pequeno, ela afunda mais no travesseiro, nunca no colchão.
static func _easy_nod(nape: PackedVector3Array, at: Vector3, tops: Array, pillows: Array, mattress: float, k: float) -> float:
	var nod := _nod(nape, at, pillows)
	for more in SINKS:
		if nod <= NOD_EASY:
			break
		var deep: Array = tops.map(func(top):
			var above: float = maxf(0.0, float(top[1]) - mattress)
			return [top[0], float(top[1]) - (PILLOW_M / k + minf((more + 1) * SINK_M / k, above) if top[2] else 0.0)])
		deep.sort_custom(func(one, other): return one[1] > other[1])
		nod = _nod(nape, at, deep)
	return nod


## O quanto o pescoço (em `at`) dobra para a nuca encostar no que está sob ela.
static func _nod(nape: PackedVector3Array, at: Vector3, pillows: Array) -> float:
	var low := NOD.x
	var high := NOD.y
	for _n in 8:
		var nod := (low + high) / 2.0
		if _held(nape, Basis(Vector3.RIGHT, nod - PI / 2.0), at, pillows, -INF) > at.y:
			low = nod
		else:
			high = nod
	return high


## O quanto o mais baixo dos `points` fica abaixo da origem deles.
static func _depth(points: PackedVector3Array, turn: Basis) -> float:
	var out := 0.0
	for p in points:
		out = maxf(out, -(turn * p).y)
	return out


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
static func _held(points: PackedVector3Array, turn: Basis, at: Vector3, tops: Array, none: float = 0.0, edge := EDGE) -> float:
	var out := -INF
	for p in points:
		var q := turn * p
		var x := q.x + at.x
		var z := q.z + at.z
		for top in tops:
			if float(top[1]) - q.y <= out:
				break
			var box: AABB = top[0]
			if x > box.position.x - edge and x < box.end.x + edge and z > box.position.z - edge and z < box.end.z + edge:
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
