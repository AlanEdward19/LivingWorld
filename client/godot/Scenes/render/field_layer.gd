extends Node3D
## #1369: as plantações do campo (`Presentation.fields`): talhões inteiros de milho, trigo, soja, girassol ou feno, desenhados pé a pé de perto e em fileiras de longe. Só imagem:
## a lavoura que o motor planta e colhe (`crop_renderer.gd`) continua sendo a dele, por cima. O talhão respeita o que já está ali: rua, água, casa e terra de outro tipo ficam limpos.

const Keep := preload("res://Scenes/render/scenery_keep.gd")
const Grid := preload("res://Scenes/grid.gd")
const Country := preload("res://Scenes/render/country_front.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Hash := preload("res://Scenes/scenery.gd")

const CHUNK := 24 ## células de lado de cada pedaço: o que sai da vista nem é desenhado
const NEAR := 70.0 ## daqui para longe, fileiras inteiriças
const FAR := 900.0
const SLICE_MS := 4.0
const LOOK_MS := 1.0 ## quanto de um quadro gasta para ver se alguém construiu sobre um talhão
const LOOK_EVERY_MS := 2000
## cultura -> [passo entre os pés na fileira, altura da fileira de longe, cor dela, quantos em cada cem lugares têm planta, quanto saem da linha]
const CROPS := {"corn": [0.62, 1.25, Color("6f8a34"), 96, 0.18], "grain": [0.3, 0.5, Color("cfa84c"), 100, 0.8], "soy": [0.6, 0.42, Color("4f7d36"), 97, 0.18], "sunflower": [0.8, 1.1, Color("8f9a35"), 95, 0.2],
	"hay": [1.0, 0.09, Color("c2a65e"), 1, 0.2]}
const WINTER := Color(1.25, 1.02, 0.62) ## no inverno a palha fica em pé, seca

static var _plants: Dictionary = {}

var view ## `world_view.gd`
var _todo: Array = [] ## [talhão, pedaço]
var _grown: Array = [] ## [[talhão, pedaço], as células com planta, os nós]
var _look := 0 ## o próximo de `_grown` que se confere
var _looked_ms := 0
var _seen: Array = [] ## as casas e as ruas da última conferida
var _paints: Dictionary = {}
var _colors: Dictionary = {}
var _season := "?"


## Os talhões do bloco `Presentation`. Os que não servem ficam de fora (o servidor já os recusa com o motivo).
static func parse(raw: Variant) -> Array:
	var out: Array = []
	for one in raw.get("fields", []) if raw is Dictionary and raw.get("fields") is Array else []:
		if one is Dictionary and CROPS.has(one.get("crop", "")):
			out.append({"crop": String(one.crop), "rect": Rect2i(int(one.get("x", 0)), int(one.get("y", 0)), clampi(int(one.get("width", 1)), 1, 400), clampi(int(one.get("depth", 1)), 1, 400)),
				"across": String(one.get("along", "x")) == "y", "soil": int(one.get("soil", -1))})
	return out


## Põe as plantações no mundo (`app`), no lugar das que havia.
static func plant(app, raw: Variant) -> void:
	if Keep.same(app, "Fields", Keep.part(raw, "fields")) != null:
		return
	var fields := parse(raw)
	if fields.is_empty():
		return
	var layer: Node3D = new()
	layer.name = "Fields"
	layer.view = app.world_view
	layer.set_meta("drawn", Keep.part(raw, "fields"))
	layer.sow(fields)
	app.world_view.add_child(layer)


func sow(fields: Array) -> void:
	for field in fields:
		var r: Rect2i = field.rect
		for x in range(r.position.x, r.end.x, CHUNK):
			for y in range(r.position.y, r.end.y, CHUNK):
				_todo.append([field, Rect2i(x, y, CHUNK, CHUNK).intersection(r)])


func _process(_delta: float) -> void:
	if view == null or view.store == null or view.store.terrain.is_empty():
		return
	var season := Season.season_key(view.store.climate)
	if season != _season:
		_season = season
		for key in _paints:
			_paints[key].albedo_color = _colors[key] * _tint()
	var houses: Dictionary = view._house_cells()
	if _todo.is_empty() and _look >= _grown.size():
		if not _built(houses, view.ground.drawn_roads):
			return
		_look = 0
	var until := Time.get_ticks_usec() + int((LOOK_MS if _todo.is_empty() else SLICE_MS) * 1000.0)
	var free := func(cell: Vector2i, soil: int) -> bool:
		return (soil < 0 or int(view.store.terrain.get(cell, -1)) == soil) and not view.store.rivers.has(cell) and not view.ground.drawn_roads.has(cell) and not houses.has(cell)
	while not _todo.is_empty() and Time.get_ticks_usec() < until:
		grow(_todo.pop_back(), free)
	while _todo.is_empty() and _look < _grown.size() and Time.get_ticks_usec() < until:
		_clear(_look, free)
		_look += 1


## Casa ou rua mudou desde a última conferida? No máximo uma vez a cada dois segundos.
func _built(houses: Dictionary, roads: Dictionary) -> bool:
	if Time.get_ticks_msec() - _looked_ms < LOOK_EVERY_MS and not _seen.is_empty():
		return false
	var changed := _seen.is_empty() or not is_same(_seen[0], houses) or not is_same(_seen[1], roads)
	_looked_ms = Time.get_ticks_msec()
	_seen = [houses, roads]
	return changed


## #1505: o que se construiu sobre o talhão tira as plantas dali. A planta não volta: a vista de uma cidade só não traz as casas das outras.
func _clear(index: int, free: Callable) -> void:
	var was: Dictionary = _grown[index][1]
	var soil: int = _grown[index][0][0].soil
	if was.keys().all(func(cell: Vector2i) -> bool: return free.call(cell, soil)):
		return
	for node in _grown[index][2]:
		node.queue_free()
	grow(_grown[index][0], func(cell: Vector2i, of: int) -> bool: return was.has(cell) and free.call(cell, of), index)


func _tint() -> Color:
	return WINTER if _season == "winter" else Color.WHITE


## Um pedaço: os pés de perto e as fileiras de longe.
func grow(piece: Array, free: Callable, index := -1) -> void:
	var first := get_child_count()
	var planted := {}
	var field: Dictionary = piece[0]
	var r: Rect2i = piece[1]
	var crop: Array = CROPS[field.crop]
	var axis := 1 if field.across else 0 # a direção da fileira
	var near: Array[Transform3D] = []
	var far: Array[Transform3D] = []
	for line in range(r.position[1 - axis], r.end[1 - axis]):
		var from := -1
		for at in range(r.position[axis], r.end[axis] + 1):
			var cell := Vector2i(at, line) if axis == 0 else Vector2i(line, at)
			if at < r.end[axis] and free.call(cell, field.soil):
				planted[cell] = true
				if from < 0:
					from = at
				continue
			if from >= 0:
				_row(near, far, crop, axis, line, from, at)
				from = -1
	_multi(near, plant_mesh(field.crop), field.crop, Color.WHITE, 0.0, NEAR)
	var ridge := BoxMesh.new()
	_multi(far, ridge, "", crop[2], 0.0 if field.crop == "hay" else NEAR, FAR) # a palha cortada forra o chão também de perto
	var grown := [piece, planted, get_children().slice(first)]
	if index < 0:
		_grown.append(grown)
	else:
		_grown[index] = grown


func _row(near: Array[Transform3D], far: Array[Transform3D], crop: Array, axis: int, line: int, from: int, to: int) -> void:
	var middle := (from + to) / 2.0
	var center := Grid.on_ground(Vector3(middle, 0, line + 0.5) if axis == 0 else Vector3(line + 0.5, 0, middle), float(crop[1]) / 2.0)
	var long := float(to - from)
	far.append(Transform3D(Basis().scaled(Vector3(long, crop[1], 0.7) if axis == 0 else Vector3(0.7, crop[1], long)), center))
	for i in int(long / float(crop[0])):
		var seed := Vector2i(line * 131 + axis, from * 97 + i)
		if Hash.cell_hash(seed, 1) * 100.0 >= float(crop[3]):
			continue
		var along: float = from + (i + 0.5 + (Hash.cell_hash(seed, 2) - 0.5) * 0.4) * float(crop[0])
		var side: float = line + 0.5 + (Hash.cell_hash(seed, 3) - 0.5) * float(crop[4])
		var size: float = 0.88 + Hash.cell_hash(seed, 4) * 0.28
		near.append(Transform3D(Basis(Vector3.UP, Hash.cell_hash(seed, 5) * TAU).scaled(Vector3.ONE * size), Grid.on_ground(Vector3(along, 0, side) if axis == 0 else Vector3(side, 0, along))))


func _multi(places: Array[Transform3D], mesh: Mesh, crop: String, color: Color, from: float, to: float) -> void:
	if places.is_empty():
		return
	var middle := places[places.size() / 2].origin # a distância da vista conta daqui, e não da origem do mapa
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.mesh = mesh
	multi.instance_count = places.size()
	for i in places.size():
		multi.set_instance_transform(i, places[i].translated(-middle))
	var node := MultiMeshInstance3D.new()
	node.multimesh = multi
	node.position = middle
	node.material_override = _paint(crop, color)
	node.visibility_range_begin = from
	node.visibility_range_end = to
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if crop in ["corn", "sunflower", "hay"] else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(node)


func _paint(crop: String, color: Color) -> StandardMaterial3D:
	var key := crop + color.to_html()
	if not _paints.has(key):
		var paint := StandardMaterial3D.new()
		paint.vertex_color_use_as_albedo = crop != ""
		paint.albedo_color = color * _tint()
		paint.roughness = 0.95
		paint.cull_mode = BaseMaterial3D.CULL_DISABLED if crop != "" else BaseMaterial3D.CULL_BACK
		_paints[key] = paint
		_colors[key] = color
	return _paints[key]


## O pé de cada cultura, uma malha só com a cor no vértice.
static func plant_mesh(crop: String) -> Mesh:
	if crop == "corn":
		return Country.mesh_of("corn")
	if not _plants.has(crop):
		var tool := SurfaceTool.new()
		tool.begin(Mesh.PRIMITIVE_TRIANGLES)
		match crop:
			"grain":
				for i in 9:
					var turn := i * 2.4
					var out := Vector3(cos(turn), 0, sin(turn))
					_blade(tool, out * 0.08, out * 0.2 + Vector3.UP * 0.5, 0.035, Color("a98a3c"), Color("cfa044"))
					_ball(tool, out * 0.21 + Vector3.UP * 0.55, Vector3(0.03, 0.1, 0.03), Color("d9a83f"))
			"soy":
				for i in 7:
					var turn := i * 2.4
					var out := Vector3(cos(turn), 0, sin(turn))
					_ball(tool, out * (0.1 + 0.02 * i) + Vector3.UP * (0.16 + 0.05 * (i % 4)), Vector3(0.13, 0.09, 0.13), Color("4b7a35").lerp(Color("76a044"), i / 7.0))
			"sunflower":
				_blade(tool, Vector3.ZERO, Vector3(0, 1.15, 0.05), 0.05, Color("5e7f35"), Color("6d8f3c"))
				for i in 6:
					var turn := i * 2.4
					_blade(tool, Vector3(0, 0.25 + i * 0.13, 0), Vector3(cos(turn) * 0.34, 0.3 + i * 0.13, sin(turn) * 0.34), 0.13, Color("4f7a34"), Color("6d9640"))
				for i in 12:
					var turn := i * TAU / 12.0
					var out := Vector3(cos(turn), sin(turn), 0)
					_blade(tool, Vector3(0, 1.2, 0.1) + out * 0.08, Vector3(0, 1.2, 0.08) + out * 0.25, 0.08, Color("e9a81e"), Color("f5c933"))
				_ball(tool, Vector3(0, 1.2, 0.1), Vector3(0.11, 0.11, 0.04), Color("4a3320"))
			_: # o rolo de feno
				for i in 14:
					var a := i * TAU / 14.0
					var b := (i + 1) * TAU / 14.0
					var p := Vector3(0, 0.5 + sin(a) * 0.5, cos(a) * 0.5)
					var q := Vector3(0, 0.5 + sin(b) * 0.5, cos(b) * 0.5)
					var side := Vector3(0.45, 0, 0)
					var tone := Color("cbaa58") if i % 2 == 0 else Color("bd9a48")
					_quad(tool, [p - side, q - side, q + side, p + side], tone, tone)
					for s: float in [-1.0, 1.0]:
						_quad(tool, [Vector3(s * 0.45, 0.5, 0), p + side * s, q + side * s, Vector3(s * 0.45, 0.5, 0)], Color("a58438"), Color("d9bd70"))
		tool.generate_normals()
		_plants[crop] = tool.commit()
	return _plants[crop]


static func _blade(tool: SurfaceTool, from: Vector3, to: Vector3, wide: float, low: Color, high: Color) -> void:
	var side := (to - from).cross(Vector3(0.3, 0.2, 1)).normalized() * wide / 2.0
	_quad(tool, [from - side, from + side, to + side * 0.5, to - side * 0.5], low, high)


static func _ball(tool: SurfaceTool, at: Vector3, size: Vector3, color: Color) -> void:
	for up: float in [1.0, -1.0]:
		for i in 5:
			var a := i * TAU / 5.0
			var b := (i + 1) * TAU / 5.0
			var shade := color if up > 0.0 else color.darkened(0.3)
			_quad(tool, [at + Vector3(cos(a), 0, sin(a)) * size, at + Vector3(cos(b), 0, sin(b)) * size, at + Vector3(0, up, 0) * size, at + Vector3(0, up, 0) * size], color.darkened(0.12), shade)


static func _quad(tool: SurfaceTool, p: Array, low: Color, high: Color) -> void:
	for i: int in [0, 1, 2, 0, 2, 3]:
		tool.set_color(low if i < 2 else high)
		tool.add_vertex(p[i])
