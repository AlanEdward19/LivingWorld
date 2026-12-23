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
const WIDEST_HALF := 1.25 ## a mesma tangente numa tela de 32:9: mais para o lado que isto nada se vê
const CROWN_ROOM := 7.0 ## a maior copa (unidades), que entra na vista antes do tronco
const LENS_HALF := 0.72 ## tangente da meia largura da vista (16:9): o que está dentro dela, entre a câmera e a vila, é campina
const GLADE := 0.3 ## a campina começa a esta fração do raio da vila, para o lado da câmera
const LENS_ROOM := 3.0 ## células entre a copa e a câmera
const BLOCK := 8 ## células do quadrado em que se procuram copas vizinhas (duas copas somam menos que isto)
const CROSSED := 0.8 ## duas copas mais juntas que esta fração da soma dos raios se atravessam
const CLOSE := 60.0 ## células até a câmera em que duas árvores enfiadas uma na outra ainda se veem
const SWAY := 0.09 ## radianos para cada lado: a câmera passa devagar diante da vila e volta, sempre com o sol e o primeiro plano na vista
const DUSK_HOURS := 1.2 ## horas antes do pôr do sol em que a luz fica presa
const SUN_SIDE := 0.36 ## radianos entre o rumo da câmera e o do sol, que entra na vista, à direita dos botões
const SUN_GAP := 0.17 ## meia abertura (radianos) da clareira na mata por onde o sol se põe
const SIDES := 16 ## rumos provados para achar o melhor lado da vila
const LIT := 0.8 ## fração das casas com lume nas janelas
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
		states[id] = city.building_states.get(id, {}).duplicate() # o retrato do mundo pode seguir para o jogo: não se mexe nele
		states[id]["lit"] = Scenery.cell_hash(buildings[id].cell, 575) < LIT # a tarde do título é uma cena: o lume aceso não vem do motor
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
	return {"angle": view_angle(buildings, roads, focus, reach), "map_size": hi + Vector2i.ONE, "terrain": shown, "rivers": water, "roads": roads, "city": city.city, "buildings": buildings,
		"building_states": states, "climate": city.climate, "clear": clear,
		"focus": focus, "reach": reach, "scale": scale}


## A que distância da vila a câmera fica (no chão) e a que altura, em células, para uma vila de raio `reach`: rente aos telhados.
static func eye(reach: float) -> Vector3:
	return Vector3(0.0, reach * 0.13 + 3.0, reach * 1.2 + 10.0)


## A hora em que a luz do lugar fica presa: o fim da tarde de lá.
static func dusk(climate: Dictionary) -> float:
	var weather: Dictionary = climate.get("weather", {}) if climate.get("weather") is Dictionary else {}
	var rise := float(weather.get("sunrise", -1.0))
	var down := float(weather.get("sunset", -1.0))
	return (down if rise >= 0.0 and down > rise else 19.0) - DUSK_HOURS # sem o tempo do motor, as 19 h de `day_cycle.gd`


## De que lado da vila a câmera olha (0 = sul): o que mostra mais rua à frente e menos parede em cima da câmera.
static func view_angle(buildings: Dictionary, roads: Dictionary, focus: Vector2, reach: float) -> float:
	var best := 0.9
	var top := -INF
	for i in SIDES:
		var angle := TAU * i / SIDES
		var toward := Vector2(sin(angle), cos(angle))
		var score := 0.0
		for cell: Vector2i in roads:
			var away := Vector2(cell) - focus
			var along := away.dot(toward)
			if along > 0.0 and absf(away.cross(toward)) < reach * 0.6:
				score += 1.0
		for id in buildings:
			var away := _middle(buildings[id]) - focus
			var along := away.dot(toward)
			if along > reach * 0.35:
				score -= (along / reach) * buildings[id].footprint.size() * (1.5 if absf(away.cross(toward)) < reach * 0.5 else 0.3)
		if score > top:
			top = score
			best = angle
	return best


## O pinheiro que atravessa a copa de uma folhosa: fica a maior das duas. `near`: [célula, raio da copa, conífera?].
static func _part_crowns(near: Array, out: Array) -> void:
	near.sort_custom(func(a: Array, b: Array) -> bool: return a[1] > b[1])
	var held: Array[Dictionary] = [{}, {}] # por espécie: quadrado de BLOCK células -> as que já ficaram
	for tree: Array in near:
		var cell: Vector2i = tree[0]
		var block := cell / BLOCK
		var inside := false
		for n in 9:
			for other: Array in held[0 if tree[2] else 1].get(block + Vector2i(n % 3 - 1, n / 3 - 1), []):
				inside = inside or Vector2(cell - other[0]).length() < (tree[1] + other[1]) * CROSSED
		if inside:
			out.append({"x": cell.x, "y": cell.y, "w": 1, "h": 1})
		else:
			held[1 if tree[2] else 0].get_or_add(block, []).append(tree)


## As árvores que tapariam a vila saem: as que estão dentro da vista, entre a câmera e a vila (a campina), e as que ficam atrás da câmera,
## que ninguém vê. As dos lados ficam e emolduram; a mata atrás da vila fecha o fundo contra o céu.
static func clearing(focus: Vector2, reach: float, angle: float) -> Array:
	var out: Array = []
	var lens := Vector2(sin(angle), cos(angle)) * eye(reach).z
	var near: Array = [] # as que ficam perto da câmera: [lugar, copa, conífera]
	var span := HALF + 1
	for y in range(-span, span + 1):
		for x in range(-span, span + 1):
			var cell := Vector2i(focus.round()) + Vector2i(x, y)
			if Scenery.cell_hash(cell) >= Scenery.TREE_CHANCE:
				continue
			var wide := crown_reach(cell)
			var kept := true
			for turn: float in [-SWAY, 0.0, SWAY]: # os dois cantos e o meio da passada da câmera
				if _covers(Vector2(cell) - focus, wide, angle + turn, reach):
					kept = false
					break
			if not kept:
				out.append({"x": cell.x, "y": cell.y, "w": 1, "h": 1})
			elif (Vector2(cell) - focus).distance_to(lens) < CLOSE:
				near.append([cell, wide, bool(Scenery.tree_species(Scenery.cell_hash(cell, 7)).get("conifer", false))])
	_part_crowns(near, out)
	return out


## A árvore em `away` (do meio da vila), de copa `wide`, tapa a vila, o sol ou a câmera que olha do rumo `angle`?
## O que fica em `away` (do centro da vila) entra na vista em algum ponto da passada da câmera? Folga para a copa e para telas de até 32:9.
static func in_view(away: Vector2, angle: float, reach: float) -> bool:
	for turn: float in [-SWAY, 0.0, SWAY]:
		var toward := Vector2(sin(angle + turn), cos(angle + turn))
		var ahead := eye(reach).z - away.dot(toward)
		if ahead > -CROWN_ROOM and absf(away.cross(toward)) < maxf(ahead, 0.0) * WIDEST_HALF + CROWN_ROOM:
			return true
	return false


static func _covers(away: Vector2, wide: float, angle: float, reach: float) -> bool:
	var from := eye(reach).z
	var toward := Vector2(sin(angle), cos(angle))
	var along := away.dot(toward)
	var aside := absf(away.cross(toward))
	if along > from + 1.0 or Vector2(along - from, aside).length() < wide + LENS_ROOM:
		return true
	if along > reach * GLADE:
		return aside - wide * 0.7 < (from - along) * LENS_HALF
	var bearing := atan2(-toward.cross(away - toward * from), from - along) # 0 = para onde a câmera olha, + = direita
	return along < 0.0 and absf(bearing - SUN_SIDE) < SUN_GAP


## O raio da copa da árvore da célula, em células (a conta de `Scenery.tree_transforms`).
static func crown_reach(cell: Vector2i) -> float:
	var conifer := bool(Scenery.tree_species(Scenery.cell_hash(cell, 7)).get("conifer", false))
	return tree_top(cell) * (Scenery.CONIFER_SPREAD if conifer else Scenery.BROADLEAF_SPREAD)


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
