extends Node3D
## Fauna (AD-170): na cidade, cada animal que o motor conta é um animal desenhado, na célula em que ele está nesta hora; no mapa-múndi, cada bando
## agregado vira um grupinho com o número. #1427: a malha de cada espécie sai das medidas que o motor manda (`animal_mesh.gd`), uma MultiMesh por
## espécie. O bicho de terra anda até o lugar novo no passo dele, desviando de casa, e dá uns passos em volta enquanto pasta; a ave e o peixe
## circulam em volta do seu lugar pelo shader, sem custo por quadro. Só as instâncias de quem se move são reescritas.
## `positions` (animal) e `group_positions` (bando) servem à seleção. #167: porte e atividade vêm do motor.

const Palette := preload("res://Scenes/render/palette.gd")
const Grid := preload("res://Scenes/grid.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const AnimalMesh := preload("res://Scenes/render/animal_mesh.gd")

const GROUP_SHOWN := 5
const GLIDE := 0.9 ## segundos entre a célula de antes e a nova, quando o motor não diz o que o bicho faz (servidor antigo)
const JUMP := 3.0 ## acima disso (em células), sem atividade do motor, não desliza: aparece no lugar
const WALKS := 45.0 ## com atividade, anda até esta distância; mais longe (entrou no escopo), aparece no lugar
const HURRY := 14.0 ## segundos: longe do lugar novo, aperta o passo para chegar neste tempo
const LOOK_S := 0.3 ## de quanto em quanto se vê quem vai dar uns passos
const SHADOW_NEAR := 20.0 ## da câmera: só a espécie que tem alguém até aqui faz sombra e usa a malha inteira
const DEEP := 0.5 ## metros: dali em diante o bicho de terra não entra no mar
const CLEAR := 1.2 ## unidades de folga entre a ave e o que está embaixo dela
const LOOKS := 4 ## bichos que veem o que há em volta, por quadro
const STROLL := 1.3 ## até onde, em unidades, quem pasta se afasta do seu lugar

var store
var bounds_filter := Rect2i()
var ground_at := Callable() ## #611: (ponto do mundo) -> altura do chão desenhado ou NAN (o plano); o world_view liga
var blocked := Callable() ## #1427: (célula) -> bool: casa no caminho
var roof_at := Callable() ## (célula) -> altura do telhado dali, ou -INF
var positions: Dictionary = {} ## id do animal -> Vector3
var group_positions: Dictionary = {} ## "espécie:região" -> Vector3
var drawn: Dictionary = {} ## id do animal -> posição desenhada agora (testável)
var moving: Dictionary = {} ## id -> {path, t, span, gait}: quem está andando
var pose: Dictionary = {} ## id -> [passo, fase, deitado, cabeça baixa (-1: no ar)] como a placa o recebe (testável)
var _kinds: Dictionary = {} ## espécie -> {look, medium, node, multi, body}
var _slots: Dictionary = {} ## id -> [espécie, índice na MultiMesh, Basis]
var _yaw: Dictionary = {} ## id -> rumo do último passo
var _place: Dictionary = {} ## id -> o lugar que o motor deu
var _air: Dictionary = {} ## id -> quanto já está no ar (0..1)
var _rising: Dictionary = {} ## id -> para onde vai (0 ou 1)
var _next: Dictionary = {} ## id -> quando dá os próximos passos
var _orbit: Dictionary = {} ## id -> [raio do círculo, altura do voo] agora
var _aim: Dictionary = {} ## id -> o círculo para onde vai, sem salto
var _unseen: Dictionary = {} ## id -> true: mudou de lugar, falta ver o que há em volta
var _lost: Dictionary = {} ## id -> true: sem caminho simples; um por quadro procura a volta
var _clock := 0.0
var _wait := 0.0
var _labels: Node3D


func _init() -> void:
	_labels = Node3D.new()
	_labels.name = "FaunaLabels"
	add_child(_labels)


## #1427: a aparência das espécies deste mundo (`GET /world/info`, `nature.animals`: species, medium, look).
func use_nature(animals: Array) -> void:
	for kind: Dictionary in _kinds.values():
		kind.node.queue_free()
	_kinds.clear()
	for known: Dictionary in animals:
		_make(String(known.species), String(known.get("medium", "Land")), known.look)
	if store != null:
		rebuild()


func _make(species: String, medium: String, given: Dictionary) -> Dictionary:
	var look := AnimalMesh.whole(given)
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.use_colors = true
	multi.use_custom_data = true
	var full := AnimalMesh.build(look)
	multi.mesh = full
	var node := MultiMeshInstance3D.new()
	node.name = "Fauna_%s" % species.validate_node_name()
	node.multimesh = multi
	node.material_override = AnimalMesh.material(look)
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF # quem está perto liga (`_look_near`)
	if medium != "Land": # o círculo é do shader: a caixa da malha não o conhece
		node.extra_cull_margin = Grid.units(float(look.flightM)) + 20.0
	add_child(node)
	_kinds[species] = {"look": look, "medium": medium, "node": node, "multi": multi, "body": full.get_aabb(), "full": full, "coarse": AnimalMesh.build(look, true)}
	return _kinds[species]


## O desenho da espécie; a que o motor não descreveu é um quadrúpede comum.
func kind_of(species: String) -> Dictionary:
	return _kinds[species] if _kinds.has(species) else _make(species, "Land", {})


## O comprimento de quem tem aquela parte do peso do adulto: o peso cresce com o cubo do tamanho.
static func length_of(animal: Dictionary) -> float:
	return clampf(pow(float(animal.get("size", 1.0)), 1.0 / 3.0), 0.35, 1.3)


## #611: o ponto onde o bicho pisa: no rio, o leito; onde a água passaria do meio do corpo dele, ele nada. O peixe fica entre o fundo e a tona.
func _grounded(at: Vector3, kind: Dictionary, size: float) -> Vector3:
	var lift := Grid.lift_at(at.x, at.z) # #308: a encosta; o leito e a água do rio contam a partir dela
	if kind.medium == "Water":
		var tall: float = kind.body.size.y * size
		if Grid.is_sea(Grid.to_cell(at)):
			return Vector3(at.x, maxf(Grid.sea_level - tall - 0.12, Grid.bed_at(at.x, at.z) + 0.03), at.z)
		return Vector3(at.x, lift + Water.LEVEL - tall * 0.9, at.z)
	var y: float = ground_at.call(at) if ground_at.is_valid() else NAN
	if Grid.is_sea(Grid.to_cell(at)): # no mar, boia na tona: a gaivota pousada na água; no raso, pisa
		return Vector3(at.x, maxf(lift if is_nan(y) else y, Grid.sea_level - kind.body.get_center().y * size), at.z)
	if is_nan(y):
		return Vector3(at.x, lift, at.z)
	y -= lift
	if y < Water.LEVEL:
		y = maxf(y, Water.LEVEL - kind.body.get_center().y * size)
	return Vector3(at.x, lift + y, at.z)


static func _roll(id: int, salt: int) -> float:
	return float(absi(hash(Vector2i(id, salt))) % 10007) / 10007.0


## [passo, fase, deitado, cabeça baixa]: a postura parada da atividade.
static func rest_pose(animal: Dictionary, phase: float) -> Array:
	match String(animal.get("activity", "")):
		"Sleep": return [0.0, phase, 1.0, 0.3]
		"Hide": return [0.0, phase, 1.0, 0.0]
		"Rest": return [0.0, phase, 1.0 if phase > 0.55 else 0.0, 0.0]
		"Graze": return [0.0, phase, 0.0, 0.85]
		"Fly": return [0.45, phase, 0.0, -1.0]
		"Swim": return [0.5, phase, 0.0, 0.0]
	return [0.0, phase, 0.0, 0.0]


func rebuild() -> void:
	for id in drawn.keys():
		if not store.animals.has(id):
			for bag: Dictionary in [drawn, moving, pose, _yaw, _place, _air, _rising, _next, _orbit, _aim, _unseen, _lost]:
				bag.erase(id)
	_slots.clear()
	positions.clear()
	group_positions.clear()
	var by_kind: Dictionary = {}
	for id in store.animals:
		var animal: Dictionary = store.animals[id]
		if bounds_filter.size != Vector2i.ZERO and not bounds_filter.has_point(animal.cell):
			continue
		var species := String(animal.species)
		_settle(int(id), animal, kind_of(species))
		if not by_kind.has(species):
			by_kind[species] = []
		by_kind[species].append(int(id))
	var herds: Dictionary = {}
	for key in store.fauna_groups:
		var group: Dictionary = store.fauna_groups[key]
		kind_of(String(group.species))
		group_positions[key] = Grid.to_world(group.cell) + Vector3(0, 0.5, 0)
		if not herds.has(String(group.species)):
			herds[String(group.species)] = []
		herds[String(group.species)].append(key)
	for species: String in _kinds:
		var kind: Dictionary = _kinds[species]
		var ids: Array = by_kind.get(species, [])
		var extra: Array = []
		for key in herds.get(species, []):
			extra.append_array(_herd(key, kind))
		var multi: MultiMesh = kind.multi
		if multi.instance_count != ids.size() + extra.size():
			multi.instance_count = ids.size() + extra.size()
		kind.node.visible = multi.instance_count > 0
		for i in ids.size():
			var animal: Dictionary = store.animals[ids[i]]
			_slots[ids[i]] = [species, i, Basis.from_scale(Vector3(0.88 if int(animal.energy) < 30 else 1.0, 1, 1) * length_of(animal))]
			_write(ids[i])
		for k in extra.size():
			multi.set_instance_transform(ids.size() + k, extra[k])
			multi.set_instance_custom_data(ids.size() + k, Color(0, k * 0.17, 0, 0))
			multi.set_instance_color(ids.size() + k, Color(0, 0, 1, 0))
	_name_groups()


## O que o motor disse agora deste animal: o lugar da hora e a atividade. Quem já estava desenhado vai andando; quem chegou aparece.
func _settle(id: int, animal: Dictionary, kind: Dictionary) -> void:
	var size := length_of(animal)
	var jitter := Vector3(fmod(float(id) * 0.37, 1.0) - 0.5, 0, fmod(float(id) * 0.61, 1.0) - 0.5) * 0.5
	var at := _grounded(Grid.to_world(animal.cell) + jitter, kind, size)
	var phase := _roll(id, 1)
	var doing := String(animal.get("activity", ""))
	pose[id] = rest_pose(animal, phase)
	if Grid.is_sea(Grid.to_cell(at)): # quem boia não deita: deitar baixa o corpo
		pose[id][2] = 0.0
	if not _yaw.has(id):
		_yaw[id] = phase * TAU
	var up := 1.0 if doing in ["Fly", "Swim"] else 0.0
	if not drawn.has(id):
		_air[id] = up
	elif _air.get(id, 0.0) != up:
		_rising[id] = up
	var before: Vector3 = _place.get(id, Vector3.INF)
	_place[id] = at
	if kind.medium != "Land" and (before == Vector3.INF or before.distance_squared_to(at) > 0.0001):
		_unseen[id] = true
	if before != Vector3.INF and Vector2(at.x - before.x, at.z - before.z).length() < 0.01:
		if doing in ["Sleep", "Hide"] and not moving.has(id): # volta ao lugar para deitar
			_go(id, at, animal, kind)
		positions[id] = drawn[id] + Vector3(0, 0.3, 0)
		return
	var gone := Vector2(at.x - before.x, at.z - before.z).length() if before != Vector3.INF else INF
	if gone > (JUMP if doing == "" else WALKS):
		moving.erase(id)
		drawn[id] = at
	else:
		_go(id, at, animal, kind)
	positions[id] = drawn[id] + Vector3(0, 0.3, 0)


## Começa a andar de onde está até `to`, no passo da espécie; correndo se foge. Sem caminho simples, fica na fila de quem procura a volta.
func _go(id: int, to: Vector3, animal: Dictionary, kind: Dictionary, search := false) -> void:
	var from: Vector3 = drawn[id]
	var path := route(from, to, kind)
	if path.is_empty() and search:
		path = _around(from, to, kind)
		if path.is_empty(): # não há volta por perto: aparece no lugar que o motor deu
			moving.erase(id)
			drawn[id] = to
			_write(id)
			return
	elif path.is_empty():
		_lost[id] = true
		return
	_lost.erase(id)
	var far := 0.0
	for k in path.size() - 1:
		far += Vector2(path[k + 1].x - path[k].x, path[k + 1].z - path[k].z).length()
	if far < 0.05:
		return
	var walk := Grid.units(float(kind.look.walkMps))
	var run := Grid.units(float(kind.look.runMps))
	var speed := run if String(animal.get("activity", "")) == "Flee" else clampf(far / HURRY, walk, run)
	moving[id] = {"path": path, "far": far, "t": 0.0, "span": GLIDE if String(animal.get("activity", "")) == "" else maxf(far / speed, 0.15),
		"gait": clampf(0.7 + speed / maxf(run, 0.01), 0.7, 1.7), "hops": bool(kind.look.hops)}


## O caminho em linha reta; com casa, água ou terra no meio (o que não é do meio do bicho), por um ponto ao lado. Vazio: não há caminho simples.
func route(from: Vector3, to: Vector3, kind := {}) -> PackedVector3Array:
	if _open(from, to, kind):
		return PackedVector3Array([from, to])
	var side := (to - from).cross(Vector3.UP).normalized()
	for off: float in [3.0, -3.0, 6.0, -6.0, 10.0, -10.0, 15.0, -15.0]:
		var via := from.lerp(to, 0.5) + side * off
		if _passes(Grid.to_cell(via), kind) and _open(from, via, kind) and _open(via, to, kind):
			return PackedVector3Array([from, via, to])
	return PackedVector3Array()


func _open(from: Vector3, to: Vector3, kind: Dictionary) -> bool:
	if kind.get("medium", "Land") == "Air":
		return true
	var steps := ceili(Vector2(to.x - from.x, to.z - from.z).length() / 0.45)
	var ends := [Grid.to_cell(from), Grid.to_cell(to)]
	for k in range(1, steps):
		var cell := Grid.to_cell(from.lerp(to, float(k) / steps))
		if cell not in ends and not _passes(cell, kind):
			return false
	return true


## O bicho passa nesta célula? O da água, onde o corpo cabe embaixo dela; o de terra, fora do rio, do mar fundo e das casas.
func _passes(cell: Vector2i, kind: Dictionary) -> bool:
	if kind.get("medium", "Land") == "Water":
		if Grid.is_sea(cell):
			var middle := Grid.to_world(cell)
			return Grid.sea_level - Grid.bed_at(middle.x, middle.z) > float(kind.body.size.y) * 1.3 + 0.15
		return store != null and store.rivers.has(cell)
	if Grid.is_sea(cell):
		var middle := Grid.to_world(cell)
		return Grid.sea_level - Grid.bed_at(middle.x, middle.z) <= Grid.units(DEEP)
	return not (store != null and store.rivers.has(cell)) and not (blocked.is_valid() and blocked.call(cell))


## A volta de verdade, célula a célula, na caixa em volta dos dois pontos; vazia se não há.
func _around(from: Vector3, to: Vector3, kind: Dictionary) -> PackedVector3Array:
	var a := Grid.to_cell(from)
	var b := Grid.to_cell(to)
	var grid := AStarGrid2D.new()
	grid.region = Rect2i(a, Vector2i.ONE).merge(Rect2i(b, Vector2i.ONE)).grow(12)
	grid.diagonal_mode = AStarGrid2D.DIAGONAL_MODE_ONLY_IF_NO_OBSTACLES
	grid.update()
	for y in range(grid.region.position.y, grid.region.end.y):
		for x in range(grid.region.position.x, grid.region.end.x):
			var cell := Vector2i(x, y)
			if cell != a and cell != b and not _passes(cell, kind):
				grid.set_point_solid(cell)
	var cells := grid.get_id_path(a, b)
	if cells.is_empty():
		return PackedVector3Array()
	var out := PackedVector3Array([from])
	for k in range(1, cells.size()): # estica: só ficam os pontos em que ele vira
		var ahead: Vector3 = to if k == cells.size() - 1 else Grid.to_world(cells[k])
		if not _open(out[-1], ahead, kind):
			out.append(Grid.to_world(cells[k - 1]))
	out.append(to)
	return out


## O círculo que cabe no lugar: o do peixe não sai da água funda; a ave sobe até passar por cima da encosta e do telhado.
func _circle_at(id: int, kind: Dictionary) -> Array:
	var look: Dictionary = kind.look
	var at: Vector3 = _place[id]
	if kind.medium == "Water":
		var wide := Grid.units(float(look.lengthM)) * (1.6 + 1.2 * _roll(id, 2))
		while wide > 0.25 and not _ring(at, wide * 1.3, func(p: Vector3) -> bool: return _passes(Grid.to_cell(p), kind)):
			wide *= 0.7
		return [wide if wide > 0.25 else 0.0, 0.0]
	var wide := AnimalMesh.circle_of(look) * (0.7 + 0.7 * _roll(id, 2))
	var spots: Array = [at]
	for k in 24: # a volta vai de 0,75 a 1,25 do raio
		spots.append(at + Vector3(cos(TAU * k / 24.0), 0, sin(TAU * k / 24.0)) * wide * (1.25 if k % 2 == 0 else 0.8))
	var over := -INF
	for p: Vector3 in spots:
		over = maxf(over, _top(p) - at.y)
	if moving.has(id): # no caminho, a altura conta do chão de cada ponto
		var path: PackedVector3Array = moving[id].path
		for k in range(1, 6):
			var p := path[0].lerp(path[-1], k / 6.0)
			for off in [Vector3.ZERO, Vector3(wide, 0, 0), Vector3(-wide, 0, 0), Vector3(0, 0, wide), Vector3(0, 0, -wide)]:
				over = maxf(over, _top(p + off) - Grid.lift_at(p.x, p.z))
	return [wide, maxf(Grid.units(float(look.flightM)) * (0.75 + 0.5 * _roll(id, 3)), over / 0.9 + CLEAR)] # o shader desce até 10% abaixo


static func _ring(at: Vector3, wide: float, good: Callable) -> bool:
	for k in 12:
		if not good.call(at + Vector3(cos(TAU * k / 12.0), 0, sin(TAU * k / 12.0)) * wide):
			return false
	return good.call(at)


func _top(at: Vector3) -> float:
	var ground := Grid.lift_at(at.x, at.z)
	return maxf(ground, float(roof_at.call(Grid.to_cell(at)))) if roof_at.is_valid() else ground


func _herd(key: String, kind: Dictionary) -> Array:
	var group: Dictionary = store.fauna_groups[key]
	var center := Grid.to_world(group.cell)
	var out: Array = []
	for n in mini(int(group.count), GROUP_SHOWN):
		var angle := float(n) * TAU / GROUP_SHOWN + float(absi(hash(key)) % 10)
		var at := _grounded(center + Vector3(cos(angle), 0, sin(angle)) * (0.0 if n == 0 else 0.55), kind, 1.4)
		out.append(Transform3D(Basis(Vector3.UP, angle).scaled(Vector3.ONE * 1.4), at))
	return out


func _name_groups() -> void:
	for child in _labels.get_children():
		if child.is_inside_tree():
			_labels.remove_child(child)
		child.free()
	for key in group_positions:
		var label := Label3D.new()
		label.text = "%d" % int(store.fauna_groups[key].count)
		label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
		label.pixel_size = 0.01
		label.font_size = 28
		label.outline_size = 8
		Palette.legible(label)
		label.position = group_positions[key] + Vector3(0, 0.6, 0)
		_labels.add_child(label)


func instance_count() -> int:
	var total := 0
	for kind: Dictionary in _kinds.values():
		total += (kind.multi as MultiMesh).instance_count
	return total


## A altura do dorso como se vê agora: o porte do bicho, menos o que o shader baixa em quem está deitado (`pose[2]`).
func back_height(id: int) -> float:
	var look: Dictionary = _kinds[_slots[id][0]].look
	var low: float = pose[id][2] if not moving.has(id) else 0.0
	return (Grid.units(float(look.heightM)) - low * AnimalMesh.drop_of(look)) * (_slots[id][2] as Basis).y.length()


## A instância inteira do animal: onde, a postura e, na cor, o círculo do shader (raio, altura), o tom e o salto.
func _write(id: int) -> void:
	var slot: Array = _slots.get(id, [])
	if slot.is_empty():
		return
	var kind: Dictionary = _kinds[slot[0]]
	var multi: MultiMesh = kind.multi
	var air: float = _air.get(id, 0.0)
	var scale_of: Basis = slot[2]
	var basis := scale_of if air > 0.0 else Basis(Vector3.UP, _yaw[id]) * scale_of
	var at: Vector3 = drawn[id]
	var animal: Dictionary = store.animals.get(id, {}) # saiu do escopo entre um retrato e o desenho dele
	var hidden := String(animal.get("activity", "")) == "Hide"
	if hidden:
		at.y -= kind.body.size.y * scale_of.y.y * 0.3 # agachado na moita, quase sumido
	multi.set_instance_transform(slot[1], Transform3D(basis, at))
	var now: Array = pose[id]
	var going: Dictionary = moving.get(id, {})
	var dip: float = now[3] if going.is_empty() else 0.0
	if air > 0.0: # subindo ou pousando a asa também está aberta
		dip = -1.0 if kind.medium == "Air" else 0.0
	multi.set_instance_custom_data(slot[1], Color(maxf(now[0], 0.8 if _rising.has(id) else 0.0) if going.is_empty() or air > 0.0 else going.gait, now[1],
		now[2] if going.is_empty() else 0.0, dip))
	var look: Dictionary = kind.look
	var circle := 0.0
	var high := 0.0
	var leap := 0.0
	if air > 0.0:
		if not _orbit.has(id): # recém-chegado: o peixe parado, a ave na altura da espécie, até ver o que há em volta
			_orbit[id] = [0.0, 0.0] if kind.medium == "Water" else [AnimalMesh.circle_of(look) * 0.7, Grid.units(float(look.flightM))]
			_unseen[id] = true
		var orbit: Array = _orbit[id]
		var by := 1.0 / maxf(scale_of.y.y, 0.01)
		if kind.medium == "Water":
			circle = float(orbit[0]) * by
			leap = by * 0.55 if float(look.lengthM) > 1.2 else 0.0
		else:
			circle = float(orbit[0]) * air * by
			high = float(orbit[1]) * smoothstep(0.0, 1.0, air) * by
	multi.set_instance_color(slot[1], Color(circle * (1.0 if _roll(id, 4) > 0.5 else -1.0), high, 0.75 if bool(animal.get("disease", false)) else 1.0, leap))
	positions[id] = drawn[id] + Vector3(0, 0.3 + (high * scale_of.y.y), 0)


## Um quadro: só quem anda ou levanta voo; de vez em quando, quem está pastando dá uns passos.
func step(delta: float) -> void:
	_clock += delta
	for id in _rising.keys():
		_air[id] = move_toward(float(_air.get(id, 0.0)), float(_rising[id]), delta * 0.45)
		if _air[id] == _rising[id]:
			_rising.erase(id)
		if not moving.has(id):
			_write(id)
	_look_around(delta)
	for id in moving.keys():
		var trip: Dictionary = moving[id]
		if not _slots.has(id) or not store.animals.has(id):
			moving.erase(id)
			continue
		trip.t = minf(1.0, float(trip.t) + delta / float(trip.span))
		var ease: float = trip.t if float(trip.span) > 2.0 else smoothstep(0.0, 1.0, trip.t)
		var path: PackedVector3Array = trip.path
		var left: float = float(trip.far) * ease
		var flat := path[path.size() - 1]
		for k in path.size() - 1:
			var piece := Vector2(path[k + 1].x - path[k].x, path[k + 1].z - path[k].z)
			if left <= piece.length() or k == path.size() - 2:
				flat = path[k].lerp(path[k + 1], minf(left / maxf(piece.length(), 0.001), 1.0))
				_yaw[id] = lerp_angle(_yaw[id], atan2(piece.x, piece.y), minf(1.0, delta * 9.0))
				break
			left -= piece.length()
		var kind: Dictionary = _kinds[_slots[id][0]]
		var at := _grounded(flat, kind, length_of(store.animals[id]))
		if trip.t >= 1.0:
			moving.erase(id)
			if kind.medium == "Air":
				_unseen[id] = true # a altura do caminho já não vale
		elif trip.hops:
			at.y += absf(sin(_clock * 7.0 + float(id))) * kind.body.size.y * 0.35
		drawn[id] = at
		_write(id)
	_wait -= delta
	if _wait <= 0.0:
		_wait = LOOK_S
		_look_near()
		_stroll()


## Um pouco por quadro: quem mudou de lugar vê o que há em volta, quem não achou caminho procura a volta, e o círculo muda sem salto.
func _look_around(delta: float) -> void:
	for id in _unseen.keys().slice(0, LOOKS):
		_unseen.erase(id)
		if _slots.has(id) and _place.has(id) and _kinds[_slots[id][0]].medium != "Land":
			_aim[id] = _circle_at(id, _kinds[_slots[id][0]])
	for id in _aim.keys():
		var now: Array = _orbit.get(id, _aim[id])
		now = [move_toward(now[0], _aim[id][0], delta * 3.0), move_toward(now[1], _aim[id][1], delta * 4.0)]
		_orbit[id] = now
		if now == _aim[id]:
			_aim.erase(id)
		if not moving.has(id):
			_write(id)
	if not _lost.is_empty():
		var id: int = _lost.keys()[0]
		_lost.erase(id)
		if _slots.has(id) and store.animals.has(id):
			_go(id, _place[id], store.animals[id], _kinds[_slots[id][0]], true)


## Longe da câmera, a espécie inteira usa a malha simples e não faz sombra.
func _look_near() -> void:
	var camera := get_viewport().get_camera_3d() if is_inside_tree() else null
	if camera == null:
		return
	var close := {}
	for id: int in _slots:
		if not close.has(_slots[id][0]) and camera.global_position.distance_squared_to(drawn[id]) < SHADOW_NEAR * SHADOW_NEAR:
			close[_slots[id][0]] = true
	for species: String in _kinds:
		var kind: Dictionary = _kinds[species]
		var mesh: Mesh = kind.full if close.has(species) or kind.medium != "Land" else kind.coarse
		if kind.multi.mesh != mesh:
			kind.multi.mesh = mesh
			kind.node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if close.has(species) else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF


## Quem pasta ou caça dá uns passos em volta do lugar que o motor deu, um de cada vez; quem dorme, descansa ou se esconde fica.
func _stroll() -> void:
	for id: int in _slots:
		if moving.has(id) or not store.animals.has(id):
			continue
		var animal: Dictionary = store.animals[id]
		if String(animal.get("activity", "")) not in ["Graze", "Hunt", "Rest"] or pose[id][2] > 0.0 or float(_air.get(id, 0.0)) > 0.0:
			continue
		if not _next.has(id):
			_next[id] = _clock + 8.0 * _roll(id, 5)
		if _clock < _next[id]:
			continue
		var turn := int(_clock * 3.0)
		_next[id] = _clock + 3.0 + 9.0 * _roll(id, turn)
		var angle := _roll(id, turn + 1) * TAU
		var to: Vector3 = _place[id] + Vector3(cos(angle), 0, sin(angle)) * STROLL * (0.3 + 0.7 * _roll(id, turn + 2))
		var cell := Grid.to_cell(to)
		if not _passes(cell, _kinds[_slots[id][0]]):
			continue
		_go(id, to, animal, _kinds[_slots[id][0]])
