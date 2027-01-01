extends Node3D
## #1369: a rua asfaltada (`road.avenue`, `avenue_book.gd`): a pista com faixa, seta e faixa de pedestre, a calçada com guia e o mobiliário (semáforo, placa de PARE, placa de
## velocidade, árvore e lixeira). O traçado sai das células do motor: nada aqui decide rua. O chão inteiro é uma malha só, pintada no shader por uma imagem de um ponto por
## célula; o mobiliário são poucas `MultiMesh`. Filho do `ground_renderer.gd`, que diz a loja e onde há prédio.

const Grid := preload("res://Scenes/grid.gd")
const Country := preload("res://Scenes/render/country_front.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const PAINT := preload("res://shaders/world/avenue.gdshader")
const Y := 0.026
const BROAD := 8 ## mais larga que isto nos dois rumos, a célula é um cruzamento
const APRON := 2 ## células de chão livre depois da calçada que também são cimento, no meio da quadra
const FAR := 90.0 ## o mobiliário some a esta distância
const KIND := {"": 0, "a": 1, "c": 2, "+": 3}

var kinds: Dictionary = {} ## célula -> "a" | "c" | "+" (cimento de dentro da quadra)
var plan: Dictionary = {} ## testável: célula da pista -> {down, side, wide, ahead, behind}
var _roads: Dictionary = {}
var _taken := -1
var _spans := -1
var _highways := 0
var _paint: ShaderMaterial
var _floor: MeshInstance3D


func _init() -> void:
	name = "Avenues"


var _highway # o roteiro da rodovia, lido uma vez


func _process(_delta: float) -> void:
	var ground = get_parent()
	var store = ground.get("store")
	if store == null:
		return
	if _highway == null:
		_highway = load("res://Scenes/render/highway_layer.gd") # `load`: ela estende esta
	if not is_same(store.roads, _roads) or _highway.version != _highways or _taken != ground.walls.size() or _spans != Grid.spans.size():
		_roads = store.roads
		_highways = _highway.version
		_taken = ground.walls.size()
		_spans = Grid.spans.size()
		rebuild(store.roads, ground.walls, func(cell: Vector2i) -> bool: return store.rivers.has(cell))
	if _floor != null:
		var weather: Dictionary = Season.weather_of(store.climate) if not store.climate.is_empty() else {}
		var chao := String(weather.get("ground", "dry"))
		_paint.set_shader_parameter("wet", 1.0 if chao in ["wet", "mud", "heavy-mud"] else 0.0)
		_paint.set_shader_parameter("snow", clampf(float(weather.get("snow_cm", 0.0)) / 6.0, 0.0, 0.85))


func rebuild(roads: Dictionary, walls: Dictionary, wet := Callable()) -> void:
	for child in get_children():
		child.queue_free()
	_floor = null
	kinds = {}
	var highway: Dictionary = load("res://Scenes/render/highway_layer.gd").covered
	for cell in roads:
		var kind := String(roads[cell].get("avenue", ""))
		if kind != "" and not highway.has(cell):
			kinds[cell] = kind
	if kinds.is_empty():
		return
	_fill(walls, wet)
	plan = plan_of(kinds)
	_lay()
	_furnish(walls)


## O miolo da quadra: o chão livre até `APRON` células depois da calçada é cimento também, e não capim na porta da loja.
func _fill(walls: Dictionary, wet: Callable) -> void:
	var highway: Dictionary = load("res://Scenes/render/highway_layer.gd").covered
	var edge: Array = kinds.keys().filter(func(cell: Vector2i) -> bool: return kinds[cell] == "c")
	for _step in APRON:
		var next: Array = []
		for cell: Vector2i in edge:
			for dir in [Vector2i.RIGHT, Vector2i.LEFT, Vector2i.DOWN, Vector2i.UP]:
				var near: Vector2i = cell + dir
				if not kinds.has(near) and not highway.has(near) and not walls.has(near) and not (wet.is_valid() and wet.call(near)):
					kinds[near] = "+"
					next.append(near)
		edge = next


## Cada célula da pista: o rumo da rua (`down` = norte-sul), a posição na largura, a largura, e a quantas células está o cruzamento à frente e atrás
## (15 = longe). No cruzamento, `wide` é 0. Pura.
static func plan_of(cells: Dictionary) -> Dictionary:
	var across := _runs(cells, Vector2i.RIGHT)
	var along := _runs(cells, Vector2i.DOWN)
	var out := {}
	for cell in across:
		var row: Vector2i = across[cell] # x = posição no trecho, y = comprimento
		var column: Vector2i = along[cell]
		if row.y > BROAD and column.y > BROAD:
			out[cell] = {"down": false, "side": 0, "wide": 0, "ahead": 0, "behind": 0}
		elif row.y <= column.y:
			out[cell] = {"down": true, "side": row.x, "wide": row.y, "ahead": 15, "behind": 15}
		else:
			out[cell] = {"down": false, "side": column.x, "wide": column.y, "ahead": 15, "behind": 15}
	for cell: Vector2i in out:
		if out[cell].wide != 0:
			continue
		for dir in [Vector2i.RIGHT, Vector2i.LEFT, Vector2i.DOWN, Vector2i.UP]:
			for far in range(1, 15):
				var near: Dictionary = out.get(cell + dir * far, {})
				if near.is_empty() or near.wide == 0 or near.down != (dir.x == 0):
					break
				var key := "behind" if dir.x + dir.y > 0 else "ahead"
				near[key] = mini(near[key], far)
	return out


static func _runs(cells: Dictionary, dir: Vector2i) -> Dictionary:
	var out := {}
	for cell: Vector2i in cells:
		if cells[cell] != "a" or cells.get(cell - dir, "") == "a":
			continue
		var length := 1
		while cells.get(cell + dir * length, "") == "a":
			length += 1
		for i in length:
			out[cell + dir * i] = Vector2i(i, length)
	return out


func _lay() -> void:
	var box := Rect2i(kinds.keys()[0], Vector2i.ONE)
	for cell: Vector2i in kinds:
		box = box.expand(cell).expand(cell + Vector2i.ONE)
	box = box.grow(1)
	var data := PackedByteArray()
	data.resize(box.size.x * box.size.y * 4)
	for cell: Vector2i in kinds:
		var at := ((cell.y - box.position.y) * box.size.x + cell.x - box.position.x) * 4
		var street: Dictionary = plan.get(cell, {})
		data[at] = int(KIND[kinds[cell]]) + (8 if street.get("down", false) else 0)
		if not street.is_empty():
			data[at + 1] = mini(street.side, 15) * 16 + mini(street.wide, 15)
			data[at + 2] = street.ahead * 16 + street.behind
		data[at + 3] = 255
	_paint = ShaderMaterial.new()
	_paint.shader = PAINT
	_paint.set_shader_parameter("cells", ImageTexture.create_from_image(Image.create_from_data(box.size.x, box.size.y, false, Image.FORMAT_RGBA8, data)))
	_paint.set_shader_parameter("origin", Vector2(box.position))
	_paint.set_shader_parameter("cell_size", Grid.CELL)
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	tool.set_normal(Vector3.UP)
	for run: Rect2i in _strips(box):
		var a := Vector2(run.position) * Grid.CELL
		var b := Vector2(run.end) * Grid.CELL
		var corners := [_at(a.x, a.y), _at(b.x, a.y), _at(b.x, b.y), _at(a.x, b.y)]
		for i in [0, 1, 2, 0, 2, 3]:
			tool.add_vertex(corners[i])
	_floor = MeshInstance3D.new()
	_floor.name = "Asphalt"
	_floor.mesh = tool.commit()
	_floor.material_override = _paint
	_floor.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_floor.layers = preload("res://Scenes/render/planar_mirror.gd").HIDDEN_LAYER
	add_child(_floor)


## As células em faixas de uma linha; onde o mundo é plano, a faixa igual da linha de baixo se junta à de cima.
func _strips(box: Rect2i) -> Array[Rect2i]:
	var out: Array[Rect2i] = []
	var open := {}
	var most := 8 if Grid.hill_nx > 0 else 1 << 20
	for y in range(box.position.y, box.end.y):
		var now := {}
		var x := box.position.x
		while x < box.end.x:
			if not kinds.has(Vector2i(x, y)):
				x += 1
				continue
			var from := x
			var arched := Grid.spans.has(Vector2i(x, y)) # a ponte sobe: célula a célula
			while kinds.has(Vector2i(x, y)) and x - from < (1 if arched else most) and (arched or not Grid.spans.has(Vector2i(x, y))):
				x += 1
			var key := Vector2i(from, x)
			if open.has(key) and Grid.hill_nx == 0 and not arched:
				out[open[key]].size.y += 1
				now[key] = open[key]
			else:
				now[key] = out.size()
				out.append(Rect2i(from, y, x - from, 1))
		open = now
	return out


static func _at(x: float, z: float) -> Vector3:
	return Vector3(x, Grid.lift_at(x, z) + Y, z)


# --- mobiliário ---------------------------------------------------------------

const POLE := Color("4a4f54")
const LEAF := [Color("5d7f3f"), Color("6d8c46"), Color("4f7239")]


func _furnish(walls: Dictionary) -> void:
	var boxes: Array = [] # [Transform3D, Color]
	var plates := {"stop": [], "word": [], "round": [], "speed": [], "red": [], "crown": [], "trunk": []}
	var corners := _corners()
	for spot in corners:
		if int(spot.street.wide) >= 4 and int(spot.cross) >= 4 and Scenery.cell_hash(spot.block, 71) < (0.12 if Country.small else 0.45):
			_signal(boxes, plates, spot)
		else:
			_stop(boxes, plates, spot)
	for cell: Vector2i in kinds:
		if kinds[cell] != "c" or walls.has(cell) or Grid.spans.has(cell):
			continue
		var curb := _curb_of(cell)
		if curb == Vector2i.ZERO or _near_corner(cell):
			continue
		var at := _at((cell.x + 0.5 + curb.x * 0.28) * Grid.CELL, (cell.y + 0.5 + curb.y * 0.28) * Grid.CELL)
		var step := cell.y if curb.x != 0 else cell.x
		var luck := Scenery.cell_hash(cell, 72)
		if step % 6 == 0 and luck < 0.8:
			var tall := 1.35 + luck * 0.6
			boxes.append([Transform3D(Basis.from_scale(Vector3(0.62, 0.03, 0.62)), at + Vector3(0, 0.005, 0)), Color("5b4a38")])
			plates.trunk.append([Transform3D(Basis.from_scale(Vector3(0.09, tall * 1.3, 0.09)), at + Vector3(0, tall * 0.65, 0)), Color("5e4b3a")])
			var wide := 0.75 + luck * 0.35
			plates.crown.append([Transform3D(Basis.from_scale(Vector3(wide, wide * 1.15, wide)), at + Vector3(0, tall * 1.3 + wide * 0.8, 0)), LEAF[int(luck * 97.0) % 3]])
		elif step % 23 == 11:
			boxes.append([Transform3D(Basis.from_scale(Vector3(0.24, 0.52, 0.24)), at + Vector3(0, 0.26, 0)), Color("3f6b52")])
		elif step % 41 == 9 and int(plan.get(cell + curb, {}).get("wide", 0)) >= 4: # a placa de velocidade
			_pole(boxes, at, 1.55)
			var face := Vector3(0, 0, 1) if curb.x != 0 else Vector3(1, 0, 0)
			plates.round.append([_facing(at + Vector3(0, 1.5, 0), face, Vector3(0.25, 0.25, 0.03)), Color("c22a22")])
			plates.round.append([_facing(at + Vector3(0, 1.5, 0) + face * 0.012, face, Vector3(0.20, 0.20, 0.03)), Color("f2f2ee")])
			plates.speed.append([_facing(at + Vector3(0, 1.5, 0) + face * 0.032, face, Vector3.ONE), Color("15181b")])
	var cube := BoxMesh.new()
	_scatter("Poles", cube, boxes)
	_scatter("StopPlates", _disc(8), plates.stop)
	_scatter("StopWords", _word("PARE", 0.13), plates.word)
	_scatter("RoundPlates", _disc(24), plates.round)
	_scatter("SpeedWords", _word("40", 0.16), plates.speed)
	_scatter("Trunks", _tube(), plates.trunk)
	_scatter("Crowns", _crown(), plates.crown)
	_scatter("Lamps", cube, plates.red, true)


## Os cantos em que uma rua chega a um cruzamento, um por sentido de chegada: a célula de calçada à direita de quem chega.
func _corners() -> Array:
	var out: Array = []
	for cell: Vector2i in plan:
		var street: Dictionary = plan[cell]
		if street.wide < 3 or not (street.ahead == 1 or street.behind == 1):
			continue
		# quem anda para baixo (ou para a direita) tem o cruzamento em `ahead`; mão direita
		for way: int in [1, -1]:
			if (street.ahead if way > 0 else street.behind) != 1:
				continue
			var go := Vector2i(0, way) if street.down else Vector2i(way, 0)
			var right := Vector2i(-go.y, go.x)
			var beside := cell + right
			if kinds.get(beside, "") != "c":
				continue
			var cross: Dictionary = plan.get(cell + go * 6, {})
			out.append({"cell": beside, "go": go, "right": right, "street": street, "cross": 4 if cross.is_empty() or cross.wide == 0 else int(cross.wide), "block": (cell + go * 2) / 9})
	return out


func _curb_of(cell: Vector2i) -> Vector2i:
	for dir in [Vector2i.RIGHT, Vector2i.LEFT, Vector2i.DOWN, Vector2i.UP]:
		if kinds.get(cell + dir, "") == "a":
			return dir
	return Vector2i.ZERO


func _near_corner(cell: Vector2i) -> bool:
	var road: Dictionary = plan.get(cell + _curb_of(cell), {})
	return road.is_empty() or int(road.wide) == 0 or int(road.ahead) <= 2 or int(road.behind) <= 2


func _pole(boxes: Array, at: Vector3, tall: float) -> void:
	boxes.append([Transform3D(Basis.from_scale(Vector3(0.05, tall, 0.05)), at + Vector3(0, tall / 2.0, 0)), POLE])


static func _facing(at: Vector3, face: Vector3, size: Vector3) -> Transform3D:
	return Transform3D(Basis(Vector3.UP, atan2(face.x, face.z)) * Basis.from_scale(size), at)


func _spot(spot: Dictionary) -> Vector3:
	var cell: Vector2i = spot.cell
	return _at((cell.x + 0.5 - spot.right.x * 0.3 + spot.go.x * 0.2) * Grid.CELL, (cell.y + 0.5 - spot.right.y * 0.3 + spot.go.y * 0.2) * Grid.CELL)


func _stop(boxes: Array, plates: Dictionary, spot: Dictionary) -> void:
	var at := _spot(spot)
	var face := Vector3(-spot.go.x, 0, -spot.go.y)
	_pole(boxes, at, 1.6)
	plates.stop.append([_facing(at + Vector3(0, 1.55, 0), face, Vector3(0.30, 0.30, 0.03)), Color("f2f2ee")])
	plates.stop.append([_facing(at + Vector3(0, 1.55, 0) + face * 0.01, face, Vector3(0.265, 0.265, 0.03)), Color("b3221c")])
	plates.word.append([_facing(at + Vector3(0, 1.55, 0) + face * 0.03, face, Vector3.ONE), Color("ffffff")])


## O semáforo: o poste no canto, o braço sobre a pista e a caixa de três luzes virada para quem chega.
func _signal(boxes: Array, plates: Dictionary, spot: Dictionary) -> void:
	var at := _spot(spot)
	var face := Vector3(-spot.go.x, 0, -spot.go.y)
	var over := Vector3(-spot.right.x, 0, -spot.right.y)
	_pole(boxes, at, 3.1)
	var reach := 1.7
	boxes.append([Transform3D(Basis.from_scale(over.abs() * reach + Vector3(0.05, 0.05, 0.05)), at + Vector3(0, 3.05, 0) + over * reach / 2.0), POLE])
	for head in [at + over * reach + Vector3(0, 2.75, 0), at + Vector3(0, 1.9, 0) + face * 0.08]:
		boxes.append([_facing(head, face, Vector3(0.24, 0.62, 0.14)), Color("1d2023")])
		var stop: bool = spot.street.down
		for i in 3:
			var on: bool = i == (0 if stop else 2)
			var tone: Color = [Color("ff3524"), Color("ffb21e"), Color("2fe06b")][i]
			(plates.red if on else boxes).append([_facing(head + Vector3(0, 0.19 - i * 0.19, 0) + face * 0.075, face, Vector3(0.13, 0.13, 0.02)), tone if on else tone.darkened(0.75)])


func _scatter(label: String, mesh: Mesh, pieces: Array, glowing := false) -> void:
	if pieces.is_empty():
		return
	var chunks := {} # em quadrados de 32 células: cada um some sozinho ao longe e fora do quadro
	for piece in pieces:
		var key := Vector2i((Vector2(piece[0].origin.x, piece[0].origin.z) / 32.0).floor())
		(chunks.get_or_add(key, []) as Array).append(piece)
	var material := StandardMaterial3D.new()
	material.vertex_color_use_as_albedo = true
	material.vertex_color_is_srgb = true
	material.roughness = 0.75
	if glowing:
		material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	for key in chunks:
		var multi := MultiMesh.new()
		multi.transform_format = MultiMesh.TRANSFORM_3D
		multi.use_colors = true
		multi.mesh = mesh
		multi.instance_count = chunks[key].size()
		var middle := Vector3((key.x + 0.5) * 32.0, 0, (key.y + 0.5) * 32.0)
		for i in chunks[key].size():
			var at: Transform3D = chunks[key][i][0]
			at.origin -= middle
			multi.set_instance_transform(i, at)
			multi.set_instance_color(i, chunks[key][i][1])
		var node := MultiMeshInstance3D.new()
		node.name = label
		node.multimesh = multi
		node.material_override = material
		node.position = middle
		node.visibility_range_end = FAR if label != "Crowns" else FAR * 2.0
		if label not in ["Crowns", "Trunks"]:
			node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		add_child(node, true)


## Um disco (ou octógono) de pé, de raio 1, com a face para +Z.
static func _disc(sides: int) -> Mesh:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	for back in [1.0, -1.0]:
		tool.set_normal(Vector3(0, 0, back))
		for i in sides:
			var a := TAU * (i + 0.5) / sides
			var b := TAU * (i + 1.5) / sides
			var ring := [Vector3(cos(b), sin(b), 0.5 * back), Vector3(cos(a), sin(a), 0.5 * back)]
			if back < 0.0:
				ring.reverse()
			tool.add_vertex(Vector3(0, 0, 0.5 * back))
			tool.add_vertex(ring[0])
			tool.add_vertex(ring[1])
	return tool.commit()


static func _word(text: String, tall: float) -> Mesh:
	var mesh := TextMesh.new()
	mesh.text = text
	mesh.font_size = 32
	mesh.pixel_size = tall / 32.0
	mesh.depth = 0.004
	return mesh


static func _tube() -> Mesh:
	var mesh := CylinderMesh.new()
	mesh.top_radius = 0.38
	mesh.bottom_radius = 0.5
	mesh.height = 1.0
	mesh.radial_segments = 7
	mesh.rings = 1
	return mesh


## A copa: uma esfera de poucos lados com a superfície em gomos, para não parecer uma bola.
static func _crown() -> Mesh:
	var ball := SphereMesh.new()
	ball.radius = 1.0
	ball.height = 2.0
	ball.radial_segments = 14
	ball.rings = 8
	var arrays := ball.get_mesh_arrays()
	var points: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	for i in points.size():
		var p := points[i]
		points[i] = p * (0.88 + 0.13 * sin(p.x * 7.0 + p.y * 3.0) * cos(p.z * 6.0 - p.y * 4.0))
	arrays[Mesh.ARRAY_VERTEX] = points
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh
