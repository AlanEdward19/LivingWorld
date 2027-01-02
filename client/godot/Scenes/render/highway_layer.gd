extends "res://Scenes/render/avenue_layer.gd"
## #1369: a rodovia entre as cidades (`Presentation.highways`): uma fita de asfalto que acompanha a curva, com duas pistas, canteiro, acostamento, defensa, postes e as placas do dado.
## Só imagem: quem anda e quem dirige segue as células de rua do motor, que têm o mesmo traçado; a `avenue_layer.gd` deixa de desenhar as células que a fita cobre.

const Keep := preload("res://Scenes/render/scenery_keep.gd")
const ROAD_PAINT := preload("res://shaders/world/highway.gdshader")
const STEP := 1.0 ## células entre uma travessa e outra da fita
const TAPER := 36.0 ## células em que a pista abre ou fecha na ponta
const VERGE := 1.4
const PIECE := 64 ## travessas por malha: o que sai da vista não é desenhado
const RAIL := Color("a9b0b3")
const WOOD := Color("6b5644")
const BOARD := {"guide": Color("14633c"), "gantry": Color("14633c"), "service": Color("1d4f9e"), "warning": Color("f0b41c"), "welcome": Color("6d4a2c"), "billboard": Color("1f3350")}

static var covered: Dictionary = {} ## células que a fita cobre
static var version := 0 ## muda quando `covered` muda
static var _lamp: StandardMaterial3D

const FIELD_PAINT := preload("res://shaders/world/airfield.gdshader")
const GROUNDS := {"runway": 0, "taxiway": 1, "track": 2} ## os estilos que não são rua
var view ## `world_view.gd`
var ways: Array = []
var _asphalt: ShaderMaterial
var _fields: Array = [] ## a tinta das pistas que não são rua, na ordem de `GROUNDS`


func _init() -> void:
	name = "Highways"


## As rodovias do bloco `Presentation`. As que não servem ficam de fora (o servidor já as recusa com o motivo).
static func parse(raw: Variant) -> Array:
	var out: Array = []
	for one in raw.get("highways", []) if raw is Dictionary and raw.get("highways") is Array else []:
		if not (one is Dictionary and one.get("path") is Array and one.path.size() >= 2):
			continue
		var points := PackedVector2Array()
		for p in one.path:
			if p is Array and p.size() == 2:
				points.append(Vector2(float(p[0]), float(p[1])))
		if points.size() != one.path.size():
			continue
		var width := clampf(float(one.get("width", 10)), 3.0, 24.0)
		out.append({"points": points, "width": width, "from": float(one.get("from", width)), "to": float(one.get("to", width)), "town": String(one.get("style", "")) == "boulevard", "ground": GROUNDS.get(String(one.get("style", "")), -1),
			"speed": int(one.get("speed", 80)), "name": String(one.get("name", "")), "signs": one.get("signs", [])})
	return out


## Põe as rodovias no mundo (`app`), no lugar das que havia.
static func open(app, raw: Variant) -> void:
	if Keep.same(app, "Highways", Keep.part(raw, "highways")) != null:
		return
	var found := parse(raw)
	if found.is_empty():
		cover(found)
		return
	var layer: Node3D = new()
	layer.view = app.world_view
	layer.set_meta("drawn", Keep.part(raw, "highways"))
	app.world_view.add_child(layer)
	if not FrameCost.unbounded_slices:
		layer._until = _slice()
	layer._busy = true
	await cover(found, layer._breathe)
	if is_instance_valid(layer):
		layer.ways = found
		layer._busy = false


## As células embaixo das fitas; `rest` larga o quadro de tempos em tempos (sem ele, de uma vez).
static func cover(found: Array, rest := Callable()) -> void:
	var under := {}
	for way in found:
		var line := trace(way.points, 0.5)
		for spot in line:
			if rest.is_valid():
				await rest.call()
			var h: float = way.width / 2.0
			for x in range(floori(spot[0].x - h), ceili(spot[0].x + h)):
				for y in range(floori(spot[0].y - h), ceili(spot[0].y + h)):
					var at := Vector2(x + 0.5, y + 0.5)
					# a ponta da fita é reta: o que passa dela continua sendo da rua em que ela chega
					var past: bool = (at - line[-1][0]).dot(line[-1][1]) > 0.0 or (line[0][0] - at).dot(line[0][1]) > 0.0
					if at.distance_to(spot[0]) <= h + 0.3 and (not past or spot[2] > h * 2.0 and line[-1][2] - spot[2] > h * 2.0):
						under[Vector2i(x, y)] = true
	covered = under
	version += 1


## A linha em passos iguais: [[ponto, rumo, células desde o começo, curvatura]]. Pura.
static func trace(points: PackedVector2Array, step := STEP) -> Array:
	var out: Array = []
	var gone := 0.0
	var next := 0.0
	for i in range(1, points.size()):
		var a := points[i - 1]
		var b := points[i]
		var long := a.distance_to(b)
		while next <= gone + long and long > 0.0:
			out.append([a.lerp(b, (next - gone) / long), (b - a) / long, next, 0.0])
			next += step
		gone += long
	if not out.is_empty() and out[-1][0].distance_to(points[-1]) > step * 0.05:
		out.append([points[-1], out[-1][1], gone, 0.0])
	var straight: Array = out.map(func(s): return s[1])
	for i in out.size(): # o rumo suave: a média dos vizinhos
		var sum := Vector2.ZERO
		for k in range(maxi(i - 4, 0), mini(i + 5, out.size())):
			sum += straight[k]
		out[i][1] = sum.normalized()
	for i in range(1, out.size() - 1):
		out[i][3] = out[i - 1][1].angle_to(out[i + 1][1]) / (step * 2.0)
	return out


static func half_of(way: Dictionary, at: float, whole: float) -> float:
	var ends := minf(lerpf(way.from, way.width, smoothstep(0.0, TAPER, at)), lerpf(way.to, way.width, smoothstep(0.0, TAPER, whole - at)))
	return ends / 2.0


static func night(glow: float) -> void:
	if _lamp != null:
		_lamp.emission_energy_multiplier = 0.25 + glow * 2.4


var _lines: Array = [] ## o traçado de cada rodovia e os lugares em que se olha se outra rua encosta
var _met: Array[PackedByteArray] = [] ## onde encosta: a rua que já se viu fica, mesmo quando a vista passa a trazer só uma cidade


var _drawn := false ## a primeira fita já está no chão


## Entre contar as células e a primeira fita há um quadro sem trabalho: a tela de entrada não pode sair nele.
func drawing() -> bool:
	return _busy or not _drawn and not FrameCost.unbounded_slices


func _process(_delta: float) -> void:
	_veil_near()
	if view == null or view.store == null or ways.is_empty():
		return
	var store = view.store
	if not _busy and (not is_same(store.roads, _roads) or _spans != Grid.spans.size()):
		var bridged: bool = _spans != Grid.spans.size()
		_roads = store.roads
		_spans = Grid.spans.size()
		if FrameCost.unbounded_slices:
			if meet(store.roads) or bridged:
				draw(store.roads, store.rivers)
		else:
			_renew_ways(store.roads, store.rivers, bridged)
	_weather(store.climate)


func _weather(climate: Dictionary) -> void:
	if _asphalt == null:
		return
	var weather: Dictionary = Season.weather_of(climate) if not climate.is_empty() else {}
	for paint in [_asphalt] + _fields:
		paint.set_shader_parameter("wet", 1.0 if String(weather.get("ground", "dry")) in ["wet", "mud", "heavy-mud"] else 0.0)
		paint.set_shader_parameter("snow", clampf(float(weather.get("snow_cm", 0.0)) / 6.0, 0.0, 0.85))


## #1505: a mesma conta aos poucos; a rodovia de antes fica à vista até a nova estar pronta.
func _renew_ways(roads: Dictionary, rivers: Dictionary, bridged: bool) -> void:
	_busy = true
	_until = _slice()
	var found := bridged
	for w in ways.size():
		found = _meet_one(w, roads) or found
		await _breathe()
	if found:
		await draw(roads, rivers)
	_drawn = true
	_busy = false


## Olha de novo onde as ruas encostam; verdadeiro se apareceu alguma (só então a rodovia se redesenha).
func meet(roads: Dictionary) -> bool:
	var found := false
	for w in ways.size():
		found = _meet_one(w, roads) or found
	return found


func _meet_one(w: int, roads: Dictionary) -> bool:
	if _lines.size() <= w:
		var line := trace(ways[w].points)
		for spot in line:
			var h := half_of(ways[w], spot[2], line[-1][2])
			var right := Vector2(-spot[1].y, spot[1].x)
			spot.append_array([h, spot[0] - right * (h + 1.5), spot[0] + right * (h + 1.5)])
		_lines.append(line)
		var none := PackedByteArray()
		none.resize(line.size() * 2)
		_met.append(none)
	var found := false
	var met := _met[w]
	for i in _lines[w].size():
		for side in 2:
			if met[i * 2 + side] == 0 and _joins(roads, _lines[w][i][5 + side]):
				met[i * 2 + side] = 1
				found = true
	_met[w] = met
	return found


func draw(roads: Dictionary, rivers: Dictionary) -> void:
	if _until == 0:
		meet(roads)
	var before := get_children()
	if _asphalt == null:
		_asphalt = ShaderMaterial.new()
		_asphalt.shader = ROAD_PAINT
		for kind in 3:
			_fields.append(ShaderMaterial.new())
			_fields[kind].shader = FIELD_PAINT
			_fields[kind].set_shader_parameter("kind", kind)
	if _lamp == null:
		_lamp = StandardMaterial3D.new()
		_lamp.albedo_color = Color("f3e6c2")
		_lamp.emission_enabled = true
		_lamp.emission = Color("ffd793")
	var boxes: Array = []
	var plates := {"stop": [], "word": [], "round": [], "speed": [], "red": [], "crown": [], "trunk": [], "lamp": []}
	for w in ways.size():
		var way: Dictionary = ways[w]
		var line: Array = []
		for i in _lines[w].size(): # [ponto, rumo, ao longo, curvatura, meia largura, aberto à esquerda, aberto à direita, ponte]
			var spot: Array = _lines[w][i]
			line.append(spot.slice(0, 5) + [_met[w][i * 2] == 1, _met[w][i * 2 + 1] == 1, Grid.spans.has(Vector2i(spot[0].floor()))])
		await _ribbon(way, line)
		if way.ground >= 0:
			_marks(way, line, boxes, plates)
		else:
			await _sides(way, line, boxes, plates, rivers)
		for sign_ in way.signs:
			await _breathe()
			_sign(way, line, sign_)
	var cube := BoxMesh.new()
	await _scatter("Poles", cube, boxes)
	await _scatter("Trunks", _tube(), plates.trunk)
	await _scatter("Crowns", _crown(), plates.crown)
	await _scatter("Lamps", cube, plates.lamp, true)
	for node in before:
		node.queue_free()
	for node in get_children():
		if node is MultiMeshInstance3D:
			if String(node.name).begins_with("Lamps"):
				node.material_override = _lamp
				if node.has_meta("spots"):
					_open_pieces(node, PackedInt32Array())
				node.remove_meta("spots") # fica com esta luz: `_veil_near` não a tira do bloco
			if String(node.name).begins_with("Poles") or String(node.name).begins_with("Lamps"):
				node.visibility_range_end = 150.0


## Onde outra rua encosta na beira.
func _joins(roads: Dictionary, at: Vector2) -> bool:
	var cell := Vector2i(at.floor())
	return not covered.has(cell) and String(roads.get(cell, {}).get("avenue", "")) == "a" or (not covered.has(cell) and roads.has(cell) and not roads[cell].has("avenue"))


## O lugar no mundo: `across` células para a direita do rumo.
static func _on(spot: Array, across: float, high := 0.0) -> Vector3:
	var at: Vector2 = spot[0] + Vector2(-spot[1].y, spot[1].x) * across
	var h: float = spot[4] - 0.05
	var firm: Vector2 = spot[0] + Vector2(-spot[1].y, spot[1].x) * clampf(across, -h, h) if spot[7] else at # na ponte, a altura é a do tabuleiro
	return Vector3(at.x * Grid.CELL, Grid.lift_at(firm.x * Grid.CELL, firm.y * Grid.CELL) + high, at.y * Grid.CELL)


func _ribbon(way: Dictionary, line: Array) -> void:
	for start in range(0, line.size() - 1, PIECE):
		await _breathe()
		var tool := SurfaceTool.new()
		tool.begin(Mesh.PRIMITIVE_TRIANGLES)
		var many := 0
		var last := mini(start + PIECE, line.size() - 1)
		for i in range(start, last + 1):
			var spot: Array = line[i]
			var h: float = spot[4]
			var verge := 0.0 if spot[7] else VERGE
			var gap := false # o retorno: o canteiro abre onde uma rua chega
			for k in range(maxi(i - 3, 0), mini(i + 4, line.size())):
				gap = gap or line[k][5] or line[k][6]
			tool.set_color(Color(1.0 if spot[5] else 0.0, 1.0 if spot[6] else 0.0, 1.0 if gap else 0.0))
			tool.set_uv2(Vector2(h, line[-1][2] if way.ground >= 0 else 1.0 if way.town else 0.0))
			tool.set_normal(Vector3.UP)
			var row := [-h - verge, -h, -h / 2.0, 0.0, h / 2.0, h, h + verge]
			many = row.size()
			for k in many:
				tool.set_uv(Vector2(row[k], spot[2]))
				tool.add_vertex(_on(spot, row[k], 0.012 if k == 0 or k == many - 1 else 0.05))
			if i > start:
				for k in many - 1:
					var a := (i - start - 1) * many + k
					for corner in [a, a + many, a + 1, a + 1, a + many, a + many + 1]:
						tool.add_index(corner)
		var node := MeshInstance3D.new()
		node.name = "Highway"
		node.mesh = tool.commit()
		node.material_override = _asphalt if way.ground < 0 else _fields[way.ground]
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		node.layers = preload("res://Scenes/render/planar_mirror.gd").HIDDEN_LAYER
		add_child(node, true)


static func _turned(spot: Array, size: Vector3, at: Vector3) -> Transform3D: # z ao longo da pista
	return Transform3D(Basis(Vector3.UP, atan2(spot[1].x, spot[1].y)) * Basis.from_scale(size), at)


static func _between(a: Vector3, b: Vector3, thick: float) -> Transform3D:
	var way := (b - a)
	return Transform3D(Basis.looking_at(way.normalized(), Vector3.UP) * Basis.from_scale(Vector3(thick, thick, way.length())), (a + b) / 2.0)


## Defensa nas curvas e nas cabeceiras de ponte, balizas, postes de luz, e a rede elétrica de um lado.
func _sides(way: Dictionary, line: Array, boxes: Array, plates: Dictionary, rivers: Dictionary) -> void:
	var before := Vector3.INF
	for i in range(1, line.size() - 1):
		if i & 15 == 0:
			await _breathe()
		var spot: Array = line[i]
		var h: float = spot[4]
		var near_bridge := false
		for k in range(maxi(i - 12, 0), mini(i + 13, line.size()), 3):
			near_bridge = near_bridge or line[k][7]
		for side in [-1.0, 1.0]:
			var open := false
			for k in range(maxi(i - 2, 0), mini(i + 3, line.size())):
				open = open or line[k][5 if side < 0.0 else 6]
			if open or spot[7]:
				continue
			var bend: float = spot[3] * -side # positivo = o lado de fora da curva
			if not way.town and (near_bridge or bend > 0.004) and i % 2 == 0:
				for high in [0.36, 0.46]:
					boxes.append([_turned(spot, Vector3(0.05 if high < 0.4 else 0.07, 0.075, STEP * 2.02), _on(spot, side * (h + 0.3), high)), RAIL])
				boxes.append([_turned(spot, Vector3(0.07, 0.42, 0.09), _on(spot, side * (h + 0.37), 0.21)), RAIL.darkened(0.25)])
				if bend > 0.004 and i % 8 == 0: # a seta amarela de curva
					var face := Vector3(-spot[1].x, 0, -spot[1].y) if side > 0.0 else Vector3(spot[1].x, 0, spot[1].y)
					var at := _on(spot, side * (h + 0.75), 0.95)
					_pole(boxes, _on(spot, side * (h + 0.75)), 0.8)
					boxes.append([_facing(at, face, Vector3(0.42, 0.5, 0.03)), BOARD.warning])
					for arm in [-1.0, 1.0]:
						var tilt := Basis(Vector3.UP, atan2(face.x, face.z)) * Basis(Vector3.BACK, arm * 0.7) * Basis.from_scale(Vector3(0.09, 0.27, 0.02))
						boxes.append([Transform3D(tilt, at + face * 0.02 + Vector3(0, arm * 0.09, 0)), Color("17191b")])
			elif not way.town and i % 14 == 7:
				boxes.append([_turned(spot, Vector3(0.07, 0.5, 0.05), _on(spot, side * (h + 0.35), 0.25)), Color("e9e9e4")])
				boxes.append([_turned(spot, Vector3(0.08, 0.09, 0.06), _on(spot, side * (h + 0.35), 0.4)), Color("c22a22")])
			if way.town and i % 9 == 4 and h > 3.5: # as árvores da calçada
				_tree(plates, boxes, _on(spot, side * (h - 0.35)), Vector2i(spot[0]))
		var gap := false
		for k in range(maxi(i - 4, 0), mini(i + 5, line.size())):
			gap = gap or line[k][5] or line[k][6]
		if h > 4.0 and not gap and not spot[7]:
			if way.town and i % 16 == 8:
				_lamp_post(spot, 0.0, [-1.0, 1.0], boxes, plates)
			elif way.town and i % 16 == 0:
				_tree(plates, boxes, _on(spot, 0.0), Vector2i(spot[0]))
			elif not way.town and i % 5 == 0: # a moita baixa do canteiro
				var luck := Scenery.cell_hash(Vector2i(spot[0]), 31)
				if luck < 0.6:
					var size := 0.2 + luck * 0.3
					plates.crown.append([Transform3D(Basis.from_scale(Vector3(size, size * 0.75, size)), _on(spot, 0.0, size * 0.55)), LEAF[int(luck * 97.0) % 3]])
		if gap and i % 6 == 0 and not way.town: # luz nos trevos
			for side in [-1.0, 1.0]:
				if not (spot[5] if side < 0.0 else spot[6]):
					_lamp_post(spot, side * (h + 0.6), [-side], boxes, plates)
		if not way.town and i % 24 == 12:
			var foot := _on(spot, -(h + 4.6))
			var cell := Vector2i(floori(foot.x / Grid.CELL), floori(foot.z / Grid.CELL))
			if rivers.has(cell) or spot[7]:
				continue
			boxes.append([Transform3D(Basis.from_scale(Vector3(0.13, 4.6, 0.13)), foot + Vector3(0, 2.3, 0)), WOOD])
			boxes.append([_turned(spot, Vector3(1.3, 0.09, 0.09), foot + Vector3(0, 4.3, 0)), WOOD.darkened(0.15)])
			var across := Vector3(-spot[1].y, 0, spot[1].x)
			for k in [-0.55, 0.0, 0.55]:
				boxes.append([Transform3D(Basis.from_scale(Vector3(0.07, 0.14, 0.07)), foot + across * k + Vector3(0, 4.42, 0)), Color("cfd8d6")])
				if before != Vector3.INF and before.distance_to(foot) < 40.0:
					var middle: Vector3 = (before + foot) / 2.0 + across * k + Vector3(0, 4.05, 0)
					boxes.append([_between(before + across * k + Vector3(0, 4.48, 0), middle, 0.022), Color("22262a")])
					boxes.append([_between(middle, foot + across * k + Vector3(0, 4.48, 0), 0.022), Color("22262a")])
			before = foot


## #1505: o que fica na beira e em cima da pista de pouso, de manobra e de atletismo: luzes, número da cabeceira, blocos de largada e barreiras.
func _marks(way: Dictionary, line: Array, boxes: Array, plates: Dictionary) -> void:
	var gap := 5 if way.ground == 0 else 8
	for i in range(0, line.size(), gap):
		if way.ground == 2:
			break
		var spot: Array = line[i]
		for side in [-1.0, 1.0]:
			if spot[5 if side < 0.0 else 6]:
				continue
			var at := _on(spot, side * (spot[4] + 0.35))
			boxes.append([Transform3D(Basis.from_scale(Vector3(0.07, 0.3, 0.07)), at + Vector3(0, 0.15, 0)), Color("c98a1f")])
			plates.lamp.append([Transform3D(Basis.from_scale(Vector3(0.16, 0.13, 0.16)), at + Vector3(0, 0.34, 0)), Color("f3e6c2")])
	var last := line.size() - 1
	if way.ground == 0 and last > 40: # o número é o rumo de quem chega, em dezenas de grau
		for end in [[line[12], 1.0], [line[last - 12], -1.0]]:
			var go: Vector2 = end[0][1] * end[1]
			var course := posmod(roundi(rad_to_deg(atan2(go.x, -go.y)) / 10.0), 36)
			var flat := Basis(Vector3(-go.y, 0, go.x), Vector3(go.x, 0, go.y), Vector3.UP)
			_mesh(self, _word("%02d" % (36 if course == 0 else course), 5.2), Transform3D(flat, _on(end[0], 0.0, 0.07)), Color("c6c6bf"))
	elif way.ground == 2 and last > 40:
		var lane: float = (way.width - 0.5) / 8.0
		for k in 8:
			var across: float = -way.width / 2.0 + 0.25 + lane * (k + 0.5)
			boxes.append([_turned(line[1], Vector3(0.28, 0.12, 0.5), _on(line[1], across, 0.1)), Color("2b2f33")]) # o bloco de largada
			for n in 5: # as barreiras dos 110 m, na reta
				var spot: Array = line[mini(7 + n * 7, last)]
				if spot[2] > line[-1][2] * 0.2 or k > 5:
					continue
				boxes.append([_turned(spot, Vector3(0.95, 0.09, 0.03), _on(spot, across, 1.02)), Color("eef0ea")])
				for foot in [-0.42, 0.42]:
					boxes.append([_turned(spot, Vector3(0.04, 1.0, 0.04), _on(spot, across + foot / Grid.CELL, 0.5)), Color("3a4046")])


func _tree(plates: Dictionary, boxes: Array, at: Vector3, seed_: Vector2i) -> void:
	var luck := Scenery.cell_hash(seed_, 72)
	var tall := 1.35 + luck * 0.6
	boxes.append([Transform3D(Basis.from_scale(Vector3(0.62, 0.03, 0.62)), at + Vector3(0, 0.055, 0)), Color("5b4a38")])
	plates.trunk.append([Transform3D(Basis.from_scale(Vector3(0.09, tall * 1.3, 0.09)), at + Vector3(0, tall * 0.65, 0)), Color("5e4b3a")])
	var wide := 0.75 + luck * 0.35
	plates.crown.append([Transform3D(Basis.from_scale(Vector3(wide, wide * 1.15, wide)), at + Vector3(0, tall * 1.3 + wide * 0.8, 0)), LEAF[int(luck * 97.0) % 3]])


func _lamp_post(spot: Array, across: float, arms: Array, boxes: Array, plates: Dictionary) -> void:
	var foot := _on(spot, across)
	var side := Vector3(-spot[1].y, 0, spot[1].x)
	boxes.append([Transform3D(Basis.from_scale(Vector3(0.1, 4.4, 0.1)), foot + Vector3(0, 2.2, 0)), POLE])
	for arm in arms:
		boxes.append([_turned(spot, Vector3(1.1, 0.06, 0.06), foot + side * arm * 0.5 + Vector3(0, 4.38, 0)), POLE])
		boxes.append([_turned(spot, Vector3(0.5, 0.09, 0.2), foot + side * arm * 1.15 + Vector3(0, 4.38, 0)), POLE.lightened(0.15)])
		plates.lamp.append([_turned(spot, Vector3(0.42, 0.04, 0.15), foot + side * arm * 1.15 + Vector3(0, 4.33, 0)), Color("f3e6c2")])


# --- placas -------------------------------------------------------------------

func _sign(way: Dictionary, line: Array, data: Dictionary) -> void:
	var spot: Array = line[clampi(roundi(float(data.get("at", 0)) / STEP), 1, line.size() - 2)]
	var go := 1.0 if String(data.get("toward", "end")) == "end" else -1.0
	var kind := String(data.get("kind", "guide"))
	var face := Vector3(-spot[1].x, 0, -spot[1].y) * go
	var h: float = spot[4]
	var root := Node3D.new()
	root.name = "Sign"
	root.basis = Basis(Vector3.UP, atan2(face.x, face.z)) # a face para +z, a direita de quem lê em +x
	root.position = _on(spot, go * (h + 0.9))
	add_child(root, true)
	var text: Array = data.get("text", [])
	var arrow := String(data.get("arrow", "none"))
	match kind:
		"speed":
			_post(root, 0.0, 1.9)
			for ring in [[0.42, Color("c22a22"), 0.0], [0.33, Color("f4f4f0"), 0.012]]:
				_mesh(root, _disc(28), Transform3D(Basis.from_scale(Vector3(ring[0], ring[0], 0.03)), Vector3(0, 1.75, 0.04 + ring[2])), ring[1])
			_mesh(root, _word(String(text[0]) if not text.is_empty() else str(way.speed), 0.34), Transform3D(Basis(), Vector3(0, 1.75, 0.075)), Color("15181b"))
		"warning":
			_post(root, 0.0, 1.9)
			for ring in [[0.78, Color("17191b"), 0.0], [0.72, BOARD.warning, 0.012]]:
				_mesh(root, BoxMesh.new(), Transform3D(Basis(Vector3.BACK, PI / 4.0) * Basis.from_scale(Vector3(ring[0], ring[0], 0.03)), Vector3(0, 1.75, 0.04 + ring[2])), ring[1])
			if arrow != "none":
				_mesh(root, _arrow(arrow), Transform3D(Basis.from_scale(Vector3(0.6, 0.6, 1)), Vector3(0, 1.75, 0.075)), Color("17191b"))
			elif not text.is_empty():
				_mesh(root, _word(String(text[0]), 0.17), Transform3D(Basis(), Vector3(0, 1.75, 0.075)), Color("17191b"))
		_:
			_board(root, kind, text, arrow, h)
	for node in root.get_children():
		node.visibility_range_end = 220.0


func _board(root: Node3D, kind: String, text: Array, arrow: String, h: float) -> void:
	var tall := 0.34 if kind == "gantry" else 0.5 if kind == "billboard" else 0.27
	var words: Array = text.map(func(t): return _word(String(t), tall))
	var wide := 0.0
	for word in words:
		wide = maxf(wide, word.get_aabb().size.x)
	var room := tall * 2.0 if arrow != "none" else 0.0
	var size := Vector2(wide + room + tall * 1.2, maxf(words.size() * tall * 1.55 + tall * 0.7, tall * 2.4 if arrow != "none" else 0.0))
	var middle := Vector3(size.x / 2.0 - 0.2, 1.05 + size.y / 2.0, 0)
	if kind == "gantry": # o pórtico, sobre as duas faixas de quem vem
		middle = Vector3(-(h / 2.0) - 0.9, 3.55 + size.y / 2.0, 0.1)
		for x in [0.0, -(h + 0.9)]:
			_mesh(root, BoxMesh.new(), Transform3D(Basis.from_scale(Vector3(0.18, 5.0, 0.18)), Vector3(x, 2.5, -0.05)), RAIL.darkened(0.2))
		for y in [4.35, 4.85]:
			_mesh(root, BoxMesh.new(), Transform3D(Basis.from_scale(Vector3(h + 0.9, 0.09, 0.09)), Vector3(-(h + 0.9) / 2.0, y, -0.05)), RAIL.darkened(0.1))
		for k in 8:
			_mesh(root, BoxMesh.new(), Transform3D(Basis(Vector3.BACK, 0.75 if k % 2 == 0 else -0.75) * Basis.from_scale(Vector3(0.05, 0.72, 0.05)), Vector3(-(h + 0.9) * (k + 0.5) / 8.0, 4.6, -0.05)), RAIL.darkened(0.1))
	else:
		if kind == "billboard": # o outdoor: alto e recuado, com a passarela embaixo
			size = Vector2(maxf(size.x, 6.4), maxf(size.y, 2.4))
			middle = Vector3(size.x / 2.0 + 1.6, 2.3 + size.y / 2.0, 0)
			_mesh(root, BoxMesh.new(), Transform3D(Basis.from_scale(Vector3(size.x, 0.06, 0.4)), middle + Vector3(0, -size.y / 2.0 - 0.12, 0.2)), RAIL.darkened(0.3))
			_mesh(root, BoxMesh.new(), Transform3D(Basis.from_scale(Vector3(size.x, size.y * 0.16, 0.03)), middle + Vector3(0, -size.y * 0.42, 0.085)), Color("d9a441"))
		for x in [middle.x - size.x * 0.32, middle.x + size.x * 0.32]:
			_post(root, x, middle.y + size.y * 0.3)
	_mesh(root, BoxMesh.new(), Transform3D(Basis.from_scale(Vector3(size.x + 0.08, size.y + 0.08, 0.04)), middle + Vector3(0, 0, 0.05)), Color("eef0ea"))
	_mesh(root, BoxMesh.new(), Transform3D(Basis.from_scale(Vector3(size.x, size.y, 0.04)), middle + Vector3(0, 0, 0.06)), BOARD.get(kind, BOARD.guide))
	var left := arrow in ["left", "curve-left"]
	for i in words.size():
		var y := middle.y + (words.size() / 2.0 - i - 0.5) * tall * 1.55
		_mesh(root, words[i], Transform3D(Basis(), Vector3(middle.x + (room / 2.0 if left else -room / 2.0), y, middle.z + 0.09)), Color("f6f7f2"))
	if arrow != "none":
		var x := middle.x + (size.x / 2.0 - room / 2.0 - tall * 0.2) * (-1.0 if left else 1.0)
		_mesh(root, _arrow(arrow), Transform3D(Basis.from_scale(Vector3(tall * 1.7, tall * 1.7, 1)), Vector3(x, middle.y, middle.z + 0.09)), Color("f6f7f2"))


func _post(root: Node3D, x: float, tall: float) -> void:
	_mesh(root, BoxMesh.new(), Transform3D(Basis.from_scale(Vector3(0.08, tall, 0.08)), Vector3(x, tall / 2.0, -0.02)), POLE.lightened(0.2))


static func _mesh(root: Node3D, mesh: Mesh, at: Transform3D, color: Color) -> void:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	node.transform = at
	var paint := StandardMaterial3D.new()
	paint.albedo_color = color
	paint.roughness = 0.55
	node.material_override = paint
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	root.add_child(node)


## A seta plana, de um de altura, com a face para +Z: reto, virar ou curva.
static func _arrow(kind: String) -> Mesh:
	var turn := 0.0
	match kind:
		"left": turn = PI / 2.0
		"right": turn = -PI / 2.0
		"curve-left": turn = 0.8
		"curve-right": turn = -0.8
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	tool.set_normal(Vector3.BACK)
	var bent := kind.begins_with("curve")
	var head := func(p: Vector2) -> Vector3:
		var q := p.rotated(turn)
		return Vector3(q.x, q.y, 0)
	var shapes := [[Vector2(-0.08, -0.5 if not bent else 0.0), Vector2(0.08, -0.5 if not bent else 0.0), Vector2(0.08, 0.15), Vector2(-0.08, 0.15)]]
	for quad in shapes:
		for i in [0, 2, 1, 0, 3, 2]:
			tool.add_vertex(head.call(quad[i]))
	for p in [Vector2(-0.26, 0.12), Vector2(0, 0.5), Vector2(0.26, 0.12)]:
		tool.add_vertex(head.call(p))
	if bent:
		var foot := [Vector3(-0.08, -0.5, 0), Vector3(0.08, -0.5, 0), Vector3(0.08, 0.05, 0), Vector3(-0.08, 0.05, 0)]
		for i in [0, 2, 1, 0, 3, 2]:
			tool.add_vertex(foot[i])
	return tool.commit()
