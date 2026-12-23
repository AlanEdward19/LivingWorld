extends RefCounted
## #575: o lugar que o fundo do título mostra, só como dado (nenhum nó): terreno, rio, rua, prédios e estação no formato que os
## renderizadores do jogo leem da `WorldStore`. Três origens: a vila que vem com o jogo (`title_village.json`, retrato de um mundo de
## verdade tirado do motor), o mundo do Continuar (retratos do servidor) e a planta do Novo mundo (`/worlds/preview`). Tudo é recortado
## numa janela fixa em volta da vila: o fundo custa o mesmo numa vila de 40 e na metrópole. Fora do mapa a borda se repete até a névoa.
## Funções puras: rodam em qualquer fio.

const Parse := preload("res://Store/observable_parse.gd")
const Ground := preload("res://Store/city_ground.gd")
const WorldStore := preload("res://Store/world_store.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Grid := preload("res://Scenes/grid.gd")

const BUNDLED := "res://Scenes/menu/title_village.json"
const HALF := 36 ## metade da janela, em células, em volta do centro da vila
const MAX_BUILDINGS := 48 ## os mais perto do centro (a vila que cabe na vista)
const REACH := Vector2(11.0, 24.0) ## raio da vila enquadrado pela câmera: mínimo e máximo, em células
const CAMERA_ROOM := 6.0 ## células sem árvore além da volta da câmera
const SIGHT_FOOT := 0.6 ## a linha de visão que a árvore não corta chega ao chão a esta fração do raio da vila
const EDGE_TREES := 0.4 ## fração das árvores que fica longe da vila (mais de FAR_WOOD além dela), já meio na névoa: cada uma custa no mapa de sombra
const FAR_WOOD := 9.0
const LENS_ROOM := 3.0 ## folga entre a copa e a câmera que passa por cima dela
const HOUSE := Vector2i(4, 3) ## casa da planta (o servidor diz os locais de trabalho; as casas nascem na criação)
const CITY := "title" ## id da cidade do fundo (o chão filtra as ruas por ele)
const RIVER := "~"


## A vila que vem com o jogo. {} se o arquivo não abre (o fundo fica no céu; o menu segue).
static func bundled() -> Dictionary:
	var raw = JSON.parse_string(FileAccess.get_file_as_string(BUNDLED))
	if not raw is Dictionary:
		return {}
	var terrain := {}
	var rivers := {}
	var rows: Array = raw.rows
	for y in rows.size():
		var row := String(rows[y])
		for x in row.length():
			var cell := Vector2i(x, y)
			terrain[cell] = 1 if row[x] == RIVER else int(row[x])
			if row[x] == RIVER:
				rivers[cell] = true
	return _framed(terrain, rivers, _city_store(raw.city), raw.get("clear", []), raw.get("scale", {}))


## O mundo do Continuar: os retratos do mundo e da cidade como o servidor manda. `drafts` = [mundo, cidade] já lidos (`read_job`).
static func from_engine(drafts: Array, trees: Dictionary, scale: Dictionary) -> Dictionary:
	var world = drafts[0]
	return _framed(world.terrain, world.rivers, drafts[1], trees.get("clear", []) if trees.get("clear") is Array else [], scale)


static func _city_store(payload: Dictionary) -> RefCounted:
	var store = WorldStore.new()
	return store.prepare_snapshot({"scope": {"kind": "City"}, "payload": payload}).call()


## A planta do Novo mundo: o terreno e os locais de trabalho que a criação vai pôr, com casas em volta de cada vila.
static func from_preview(body: Dictionary) -> Dictionary:
	var terrain := {}
	var rivers := {}
	for cell in body.get("cells", []):
		var at := Vector2i(int(cell.x), int(cell.y))
		terrain[at] = int(cell.get("terrain", 1))
		if bool(cell.get("hasWater", false)):
			rivers[at] = true
	var store = WorldStore.new()
	store.city = {"id": CITY, "bounds": Rect2i()}
	var taken := {}
	for workplace in body.get("workplaces", []) if body.get("workplaces") is Array else []:
		var cells: Array[Vector2i] = []
		for spot in workplace.get("footprint", []) if workplace.get("footprint") is Array else []:
			cells.append(Vector2i(int(spot.x), int(spot.y)))
		if not cells.is_empty():
			_put(store, cells, int(workplace.get("locationTypeId", 0)), "workplace", taken)
	var first := Vector2i.MAX
	for settlement in body.get("settlements", []):
		var center := Vector2i(int(settlement.x), int(settlement.y))
		if first == Vector2i.MAX:
			first = center
		for spot in [Vector2i(-6, -5), Vector2i(1, -6), Vector2i(-7, 1), Vector2i(2, 2), Vector2i(-2, 6), Vector2i(7, -2), Vector2i(8, 4)]:
			var cells := _block(center + spot, HOUSE)
			if cells.all(func(c: Vector2i) -> bool: return terrain.has(c) and not rivers.has(c) and not taken.has(c)):
				_put(store, cells, -1, "dwelling", taken)
	var scene := _framed(terrain, rivers, store, [], {})
	if first != Vector2i.MAX and not scene.is_empty() and store.buildings.is_empty():
		scene.focus = Vector2(first)
	return scene


static func _block(at: Vector2i, size: Vector2i) -> Array[Vector2i]:
	var cells: Array[Vector2i] = []
	for y in size.y:
		for x in size.x:
			cells.append(at + Vector2i(x, y))
	return cells


## Um prédio da planta no formato do motor: parede em cada aresta de fora e a porta na aresta de baixo do meio.
static func _put(store, cells: Array[Vector2i], type: int, function: String, taken: Dictionary) -> void:
	var id: int = store.buildings.size()
	var origin := cells[0]
	var inside := {}
	var south := cells[0]
	for cell in cells:
		inside[cell] = true
		taken[cell] = true
		for dy in range(-1, 2): # um corredor em volta: a casa seguinte não encosta
			for dx in range(-1, 2):
				taken[cell + Vector2i(dx, dy)] = true
		if cell.y > south.y or (cell.y == south.y and cell.x < south.x):
			south = cell
	if inside.has(south + Vector2i(1, 0)):
		south += Vector2i(1, 0)
	var footprint: Array = []
	var walls: Array = []
	var doors: Array = []
	for cell in cells:
		footprint.append({"cell": cell - origin, "material": 3})
		for dir: Vector2i in [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]:
			if inside.has(cell + dir):
				continue
			var a := cell - origin
			var b := a + dir
			var edge := {"a": a if dir.x + dir.y > 0 else b, "b": b if dir.x + dir.y > 0 else a, "material": 1 if id % 3 != 0 else 0}
			if cell == south and dir == Vector2i(0, 1):
				doors.append(edge)
			else:
				walls.append(edge)
	store.buildings[id] = {"id": id, "type": type, "cell": origin, "orientation": 0, "floors": 1 if function == "workplace" else 1 + id % 2,
		"footprint": footprint, "value": 0, "lodging": null, "walls": walls, "doors": doors, "lot": {}, "work": {}}
	store.building_states[id] = Parse.building_state({"buildingId": id, "buildingTypeId": type, "function": function, "residentIds": [0]})


## A janela em volta da vila: o centro é o dos prédios (os mais perto do meio), o terreno é recortado e a borda do mapa se repete.
static func _framed(terrain: Dictionary, rivers: Dictionary, city, clear: Array, scale: Dictionary) -> Dictionary:
	if terrain.is_empty():
		return {}
	var hi := Vector2i.ZERO
	for cell: Vector2i in terrain:
		hi = Vector2i(maxi(hi.x, cell.x), maxi(hi.y, cell.y))
	var focus := Vector2(hi) / 2.0
	var bounds: Rect2i = city.city.get("bounds", Rect2i())
	if bounds.has_area():
		focus = Vector2(bounds.get_center())
	var middle := {}
	for id in city.buildings:
		middle[id] = {"cell": Vector2i(_middle(city.buildings[id]).round())}
	if not middle.is_empty():
		focus = _mean(middle, middle.keys())
	var near := Grid.nearest_first(middle.keys(), middle, focus).slice(0, MAX_BUILDINGS)
	var buildings := {}
	var states := {}
	var reach := 0.0
	if not near.is_empty():
		focus = _mean(middle, near)
	for id in near:
		var away: Vector2 = (Vector2(middle[id].cell) - focus).abs()
		if maxf(away.x, away.y) > HALF - 6:
			continue
		buildings[id] = city.buildings[id]
		states[id] = city.building_states.get(id, {})
		reach = maxf(reach, away.length() + 3.0)
	var center := Vector2i(focus.round())
	var window := Rect2i(center - Vector2i(HALF, HALF), Vector2i(HALF, HALF) * 2 + Vector2i.ONE)
	var shown := {}
	var water := {}
	for y in range(window.position.y, window.end.y):
		for x in range(window.position.x, window.end.x):
			var cell := Vector2i(x, y)
			var from := cell.clamp(Vector2i.ZERO, hi)
			shown[cell] = int(terrain.get(from, 1))
			if rivers.has(from):
				water[cell] = true
	var roads := {}
	for cell: Vector2i in city.roads:
		if window.has_point(cell):
			roads[cell] = city.roads[cell]
	reach = clampf(reach, REACH.x, REACH.y)
	return {"map_size": hi + Vector2i.ONE, "terrain": shown, "rivers": water, "roads": roads, "city": city.city, "buildings": buildings,
		"building_states": states, "climate": city.climate, "clear": clear,
		"focus": focus, "reach": reach, "scale": scale}


## A que distância da vila a câmera gira (no chão) e a que altura, em células, para uma vila de raio `reach`.
static func eye(reach: float) -> Vector3:
	return Vector3(0.0, reach * 0.85 + 7.0, reach * 1.45 + 9.0)


## As árvores que tapariam a vila saem (as do motor chegam a 25 m, mais altas que a câmera de uma vila pequena): fica a que está toda
## abaixo da linha entre a câmera e o miolo da vila, em qualquer ponto da volta. A mata alta fecha o fundo. Usa as medidas do motor em
## vigor (`Grid.use_scale`), as mesmas com que `scenery.gd` desenha a árvore.
static func clearing(focus: Vector2, reach: float) -> Array:
	var out: Array = []
	var from := eye(reach)
	var near := reach * SIGHT_FOOT
	var span := HALF + 1
	for y in range(-span, span + 1):
		for x in range(-span, span + 1):
			var cell := Vector2i(focus.round()) + Vector2i(x, y)
			var away := Vector2(x, y).length()
			if Scenery.cell_hash(cell) >= Scenery.TREE_CHANCE:
				continue
			var line := from.y * clampf((away - near) / (from.z - near), 0.0, 1.0)
			var lens := LENS_ROOM if absf(away - from.z) < CAMERA_ROOM else 0.0
			var thinned := away > reach + FAR_WOOD and Scenery.cell_hash(cell, 31) > EDGE_TREES
			if thinned or (away < from.z + CAMERA_ROOM and tree_top(cell) > line - lens):
				out.append({"x": cell.x, "y": cell.y, "w": 1, "h": 1})
	return out


## A altura da árvore da célula em unidades da cena (sem as medidas do motor, a da árvore de antes).
static func tree_top(cell: Vector2i) -> float:
	var meters := Scenery.tree_height_meters(cell)
	return Grid.units(meters) if meters > 0.0 else 2.0


static func _middle(info: Dictionary) -> Vector2:
	var sum := Vector2.ZERO
	for entry in info.footprint:
		sum += Vector2(info.cell + entry.cell)
	return sum / info.footprint.size() if not info.footprint.is_empty() else Vector2(info.cell)


static func _mean(points: Dictionary, ids: Array) -> Vector2:
	var sum := Vector2.ZERO
	for id in ids:
		sum += Vector2(points[id].cell)
	return sum / ids.size()
