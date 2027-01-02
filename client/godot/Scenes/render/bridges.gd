extends Node3D
## #1369: a ponte. Onde a avenida (`road.avenue`) atravessa a água, o motor só diz "aqui há rua": o trecho com rio dos dois lados vira tabuleiro em arco sobre pilares, com a
## água passando por baixo. A subida entra em `Grid.spans`, a mesma conta de altura de quem anda, dirige ou voa. Só desenho: a célula, o caminho e a colisão são os do motor.

const Grid := preload("res://Scenes/grid.gd")
const LONGEST := 12 ## a rua mais larga que ainda é uma ponte: acima disso é aterro
const RAMP := 8 ## a rampa de acesso, onde a rua segue reta sem esquina
const THICK := 0.2
const STEEL := Color("4d6f78")
const STONE := Color("b9b2a3")

static var _paint: StandardMaterial3D
static var _light: StandardMaterial3D
static var _known: Dictionary = {} ## as pontes já achadas neste mundo: a cidade em foco só conhece as ruas dela
static var _world = null
static var _wet: Dictionary = {} ## a água já somada à das pontes, para estes rios e estas pontes
static var _wet_from = null
static var _wet_spans = null
static var _learned = null ## as ruas e o rio da última procura
static var _learned_rivers = null

var _drawn := -1


func _init() -> void:
	name = "Bridges"


## As pontes de um mapa: [{axis (0 = leste-oeste, 1 = norte-sul), from, to, wet_from, wet_to (ao longo), low, high (na largura)}]. Pura.
static func find(roads: Dictionary, rivers: Dictionary) -> Array:
	var rows := {} # [eixo, menor, maior] -> [posições ao longo]
	if rivers.is_empty():
		return []
	for cell: Vector2i in roads:
		if String(roads[cell].get("avenue", "")) == "":
			continue
		for dir: Vector2i in [Vector2i.UP, Vector2i.LEFT]:
			if not rivers.has(cell + dir):
				continue
			var wide := 1
			while wide <= LONGEST and String(roads.get(cell - dir * wide, {}).get("avenue", "")) != "":
				wide += 1
			if wide > LONGEST or not rivers.has(cell - dir * wide):
				continue
			var axis := 0 if dir == Vector2i.UP else 1
			(rows.get_or_add([axis, cell[1 - axis], cell[1 - axis] + wide - 1], []) as Array).append(cell[axis])
	var out: Array = []
	for key in rows:
		var line: Array = rows[key]
		line.sort()
		var from: int = line[0]
		for i in line.size():
			if i + 1 < line.size() and line[i + 1] == line[i] + 1:
				continue
			if line[i] - from >= 2:
				out.append(_span(roads, key, from, line[i]))
			if i + 1 < line.size():
				from = line[i + 1]
	return out


static func _span(roads: Dictionary, key: Array, from: int, to: int) -> Dictionary:
	var axis: int = key[0]
	var at := func(along: int, across: int) -> String: return String(roads.get(Vector2i(along, across) if axis == 0 else Vector2i(across, along), {}).get("avenue", ""))
	var ends := [from, to]
	for side in 2:
		var way := -1 if side == 0 else 1
		for _step in RAMP:
			var next: int = ends[side] + way
			var straight: bool = at.call(next, key[1] - 1) == "" and at.call(next, key[2] + 1) == ""
			for across in range(key[1], key[2] + 1):
				straight = straight and at.call(next, across) != ""
			if not straight:
				break
			ends[side] = next
	return {"axis": axis, "from": ends[0], "to": ends[1] + 1, "wet_from": from, "wet_to": to + 1, "low": key[1], "high": key[2] + 1}


static func _size(span: Dictionary) -> int:
	return (span.to - span.from) * (span.high - span.low)


static func rise_of(span: Dictionary) -> float:
	return clampf((span.to - span.from) * 0.075, 0.4, 1.7)


## Acha as pontes do escopo, soma às já conhecidas do mundo e diz à grade a altura delas.
static func learn(store) -> void:
	var first = null
	for cell in store.rivers:
		first = cell
		break
	var world = [store.map_size, store.rivers.size(), first]
	var roads = store.get("roads") # o chão desenhado sem ruas não tem ponte
	var world_changed: bool = world != _world
	if world_changed:
		_world = world
		_known = {}
	elif roads != null and is_same(roads, _learned) and is_same(store.rivers, _learned_rivers) and Grid.spans.is_empty() == _known.is_empty():
		return # as mesmas ruas e o mesmo rio: nada a achar de novo
	_learned = roads
	_learned_rivers = store.rivers
	var ready: Dictionary = store.bridges if "bridges" in store else {} # #1616: achadas fora do quadro, com a leitura do retrato
	var grew := world_changed or Grid.spans.is_empty() != _known.is_empty()
	for span in ready.found if is_same(ready.get("roads"), roads) and is_same(ready.get("rivers"), store.rivers) else find(roads if roads != null else {}, store.rivers):
		var key := [span.axis, span.wet_from, span.low]
		if not _known.has(key) or _size(span) > _size(_known[key]): # a cidade em foco pode só conhecer a metade dela: o mundo já disse inteira, e o terreno não é refeito
			_known[key] = span
			grew = true
	if not grew:
		return
	var spans := {}
	for span in _known.values():
		var entry := [int(span.axis), float(span.from), float(span.to), rise_of(span), span]
		for along in range(span.from, span.to):
			for across in range(span.low, span.high):
				spans[Vector2i(along, across) if span.axis == 0 else Vector2i(across, along)] = entry
	Grid.spans = spans


## Os rios como se veem: a água também passa por baixo da ponte.
static func water_of(rivers: Dictionary) -> Dictionary:
	if Grid.spans.is_empty():
		return rivers
	if is_same(rivers, _wet_from) and is_same(Grid.spans, _wet_spans):
		return _wet
	_wet_from = rivers
	_wet_spans = Grid.spans
	var out := rivers.duplicate()
	_wet = out
	for cell: Vector2i in Grid.spans:
		var span: Dictionary = Grid.spans[cell][4]
		if cell[span.axis] >= span.wet_from and cell[span.axis] < span.wet_to and not out.has(cell):
			var side := Vector2i(cell.x, span.low - 1) if span.axis == 0 else Vector2i(span.low - 1, cell.y)
			out[cell] = rivers.get(side, true)
	return out


func _process(_delta: float) -> void:
	if _drawn != _known.hash():
		_drawn = _known.hash()
		for child in get_children():
			child.queue_free()
		for span in _known.values():
			add_child(draw(span))


static func night(glow: float) -> void:
	if _light != null:
		_light.emission_energy_multiplier = 0.25 + glow * 2.2


static func draw(span: Dictionary) -> Node3D:
	if _paint == null:
		_paint = StandardMaterial3D.new()
		_paint.vertex_color_use_as_albedo = true
		_paint.vertex_color_is_srgb = true
		_paint.roughness = 0.7
		_light = StandardMaterial3D.new()
		_light.albedo_color = Color("f3e6c2")
		_light.emission_enabled = true
		_light.emission = Color("ffd793")
	var root := Node3D.new()
	root.name = "Bridge"
	var body := SurfaceTool.new()
	body.begin(Mesh.PRIMITIVE_TRIANGLES)
	var globes := SurfaceTool.new()
	globes.begin(Mesh.PRIMITIVE_TRIANGLES)
	var long: int = span.to - span.from
	var wide: float = span.high - span.low
	var place := func(along: float, across: float, high: float) -> Vector3: # ao longo e na largura em células, a partir do canto; altura sobre o tabuleiro
		var a: float = (span.from + along) * Grid.CELL
		var b: float = (span.low + across) * Grid.CELL
		var x := a if span.axis == 0 else b
		var z := b if span.axis == 0 else a
		return Vector3(x, Grid.lift_at(clampf(x, 0.001, 1e9), clampf(z, 0.001, 1e9)) + high, z)
	var block := func(along: float, across: float, high: float, a: float, b: float, tall: float, color: Color) -> void:
		var size := Vector3(a, tall, b) if span.axis == 0 else Vector3(b, tall, a)
		_box(body, Transform3D(Basis.from_scale(size), place.call(along, across, high)), color)
	var edge := 0.06
	for i in long * 2: # o tabuleiro por baixo do asfalto, a viga de cada lado e o guarda-corpo
		var from := i / 2.0
		for side: float in [0.0, wide]:
			var inside := edge if side == 0.0 else side - edge
			var a: Vector3 = place.call(from + 0.001, inside, 0.0)
			var b: Vector3 = place.call(from + 0.499, inside, 0.0)
			_beam(body, a - Vector3(0, 0.17, 0), b - Vector3(0, 0.17, 0), 0.2, 0.42, STONE)
			_beam(body, a + Vector3(0, 0.62, 0), b + Vector3(0, 0.62, 0), 0.08, 0.07, STEEL)
			_beam(body, a + Vector3(0, 0.34, 0), b + Vector3(0, 0.34, 0), 0.03, 0.04, STEEL)
			var kerb := 0.34 if side == 0.0 else side - 0.34 # o passeio, um degrau acima da pista
			_beam(body, place.call(from + 0.001, kerb, 0.05), place.call(from + 0.499, kerb, 0.05), 0.46, 0.09, STONE.lightened(0.12))
			block.call(from + 0.01, inside, 0.3, 0.05, 0.05, 0.62, STEEL)
		var under: Vector3 = place.call(from + 0.001, wide / 2.0, -THICK / 2.0 - 0.02)
		_beam(body, under, place.call(from + 0.499, wide / 2.0, -THICK / 2.0 - 0.02), wide * Grid.CELL, THICK, STONE.darkened(0.25))
		var wet: bool = span.from + from >= span.wet_from and span.from + from < span.wet_to
		if not wet: # a cabeceira de pedra, até o chão
			for side: float in [0.05, wide - 0.05]:
				var top: Vector3 = place.call(from + 0.25, side, 0.0)
				var tall := top.y + 0.25
				block.call(from + 0.25, side, -tall / 2.0, 0.5, 0.12, tall, STONE.darkened(0.08))
	for end: float in [0.0, float(long)]: # os quatro pilares da entrada
		for side: float in [edge, wide - edge]:
			block.call(clampf(end, 0.15, long - 0.15), side, 0.4, 0.32, 0.32, 1.0, STONE)
			block.call(clampf(end, 0.15, long - 0.15), side, 0.94, 0.4, 0.4, 0.09, STONE.lightened(0.1))
	var first: float = span.wet_from - span.from
	var last: float = span.wet_to - span.from
	var gaps := maxi(roundi((last - first) / 4.5), 2)
	for i in range(1, gaps): # os pilares dentro da água, com a travessa e o quebra-corrente
		var along := lerpf(first, last, float(i) / gaps)
		var top: float = place.call(along, wide / 2.0, 0.0).y
		block.call(along, wide / 2.0, -0.34, 0.55, wide * 0.94, 0.26, STONE.darkened(0.1))
		for across: float in ([wide * 0.2, wide * 0.8] if wide < 8 else [wide * 0.14, wide * 0.5, wide * 0.86]):
			var tall := top + 0.35
			block.call(along, across, -tall / 2.0 - 0.3, 0.42, 0.5, tall, STONE)
			block.call(along, across, -top - 0.08, 0.7, 0.85, 0.22, STONE.darkened(0.18))
	if span.wet_to - span.wet_from >= 12: # a ponte longa: o arco de aço de cada lado, com os tirantes, por fora da calçada
		for side: float in [-0.02, wide + 0.02]:
			var before := Vector3.ZERO
			var steps := 20
			for i in steps + 1:
				var t := float(i) / steps
				var along := lerpf(0.3, long - 0.3, t)
				var deck: Vector3 = place.call(along, side, 0.0)
				var inner: Vector3 = place.call(along, clampf(side, 0.05, wide - 0.05), 0.0)
				var crest := Vector3(deck.x, inner.y - 0.1 + sin(PI * t) * long * 0.17, deck.z)
				if i > 0:
					_beam(body, before, crest, 0.16, 0.24, STEEL)
				before = crest
				if i % 2 == 0 and i > 1 and i < steps - 1:
					_beam(body, Vector3(deck.x, inner.y, deck.z), crest, 0.045, 0.045, STEEL.lightened(0.12))
	var lamps := maxi(long / 6, 2)
	for i in lamps: # os postes com globo
		for side: float in [0.22, wide - 0.22]:
			var along := (i + 0.5) / lamps * long
			block.call(along, side, 0.95, 0.06, 0.06, 1.9, Color("33393d"))
			block.call(along, side, 0.1, 0.16, 0.16, 0.2, Color("33393d"))
			_ball(globes, place.call(along, side, 2.0), 0.13)
	for made in [[body, _paint, true], [globes, _light, false]]:
		var node := MeshInstance3D.new()
		node.name = "Deck" if made[2] else "Globes"
		node.mesh = (made[0] as SurfaceTool).commit()
		node.material_override = made[1]
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if made[2] else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		root.add_child(node)
	return root


## Uma viga de `a` a `b`.
static func _beam(tool: SurfaceTool, a: Vector3, b: Vector3, wide: float, tall: float, color: Color) -> void:
	var way := b - a
	var long := way.length()
	if long < 0.001:
		return
	var up := Vector3.UP if absf(way.y) < long * 0.98 else Vector3.RIGHT
	_box(tool, Transform3D(Basis.looking_at(way, up) * Basis.from_scale(Vector3(wide, tall, long * 1.02)), (a + b) / 2.0), color)


static func _box(tool: SurfaceTool, at: Transform3D, color: Color) -> void:
	tool.set_color(color)
	for axis in 3:
		for sign: float in [1.0, -1.0]:
			var out := Vector3.ZERO
			out[axis] = sign
			var u := Vector3.ZERO
			u[(axis + 1) % 3] = 0.5
			var v := out.cross(u)
			var middle := out * 0.5
			tool.set_normal((at.basis.inverse().transposed() * out).normalized())
			var ring := [middle - u - v, middle - u + v, middle + u + v, middle + u - v]
			for i in [0, 1, 2, 0, 2, 3]:
				tool.add_vertex(at * ring[i])


static func _ball(tool: SurfaceTool, at: Vector3, radius: float) -> void:
	for i in 8:
		for j in 4:
			var ring: Array = []
			for step in [[i, j], [i + 1, j], [i + 1, j + 1], [i, j + 1]]:
				var turn: float = TAU * step[0] / 8.0
				var fall: float = PI * step[1] / 4.0
				ring.append(Vector3(sin(fall) * cos(turn), cos(fall), sin(fall) * sin(turn)))
			for k in [0, 1, 2, 0, 2, 3]:
				tool.set_normal(ring[k])
				tool.add_vertex(at + ring[k] * radius)
