extends Node3D
## Chão da cidade que o motor expõe (AD-177, AD-181): ruas do escopo (largura pela faixa de uso, chão gasto pelo pisoteio,
## acabamento pela superfície, calçamento estragado pela condição, obra com o trecho assentado e a pilha do material) e o lote
## de cada prédio (quintal cercado, caminho da porta, viela/escada/passarela do acesso). Reserva do traçado sem uso não é rua.
## Nada inventado: sem rua do motor não há rua; sem `lot.croft` não há quintal. Duas MultiMesh (ruas, lotes) com uma caixa
## unitária e UM material compartilhado. Rua que nasce, alarga, muda de superfície ou some faz isso em TRANSITION segundos
## (só nesses quadros a malha de ruas é refeita). H: mapa de calor do pisoteio (`wear`).

const Grid := preload("res://Scenes/grid.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const LateFree := preload("res://Contract/late_free.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Style := preload("res://Scenes/render/street_style.gd")
const Pieces := preload("res://Scenes/render/street_pieces.gd")
const Ground := preload("res://Store/city_ground.gd")
const Roads := preload("res://Store/road_book.gd")
const Registry := preload("res://Store/entity_registry.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const WeatherLook := preload("res://Scenes/render/weather_look.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")

const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]
const ROAD_Y := 0.014
const PATH_Y := 0.018
const CROFT_Y := 0.008
const FENCE_COLOR := Color("6b5236")
const GATE_COLOR := Color(0.62, 0.46, 0.28) ## #684: a folha do portão, mais clara que a cerca: a entrada se acha de longe
const TRANSITION := 0.8 ## segundos de uma rua nascendo, mudando ou sumindo

var store
var roads_instance: MultiMeshInstance3D
var lots_instance: MultiMeshInstance3D
var lot_cells: Dictionary = {} ## célula -> {kind: croft|path, building}
var drawn_roads: Dictionary = {} ## célula -> rua desenhada agora (escopo filtrado, sem reserva do traçado)
var fords: Dictionary = {} ## #611: célula de rio ou lago que a trilha atravessa a vau -> rua: a trilha chega à água e segue do outro lado
var under_water := Callable() ## #611: (célula) -> bool, o leito desenhado (`TerrainRenderer.under_water`)
var reserved: Dictionary = {} ## célula -> rua do traçado reservado sem uso (só a planta mostra, como traço)
var road_pieces := 0 ## testável: quantas peças a malha de ruas tem
var lot_pieces := 0
var steady := false ## #1466: tempo corrido: a rua não segue a lama e a neve de cada dia
var heat := false ## mapa de calor do pisoteio
var top_wear := 0 ## o mais pisado do escopo (escala do mapa de calor)
var anims: Dictionary = {} ## célula -> {t, w0, c0, road (só de quem some), leaving}
var _shown: Dictionary = {} ## célula -> [largura, cor] desenhadas no último quadro (ponto de partida da transição)
var _box := BoxMesh.new()
var _material := preload("res://Scenes/render/solid_material.gd").make() ## #1320: terra, cascalho e tábua com relevo
var _pieces: Array = [] ## [Transform3D, Color] em construção
var _add: Callable ## `_piece_flat`, para as peças de `street_pieces.gd`


func _init() -> void:
	_add = _piece_flat
	_box.size = Vector3.ONE
	_material.set_shader_parameter("linear_colors", 1.0)
	_material.set_shader_parameter("by_colour", 1.0)
	roads_instance = _instance("Roads")
	lots_instance = _instance("Lots")


func _instance(label: String) -> MultiMeshInstance3D:
	var node := MultiMeshInstance3D.new()
	node.name = label
	node.material_override = _material
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.layers = preload("res://Scenes/render/planar_mirror.gd").HIDDEN_LAYER # #1320: por baixo, taparia o reflexo
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.use_colors = true
	multi.mesh = _box
	node.multimesh = multi
	add_child(node)
	return node


## Redesenha ruas e lotes (os dois se ligam: o caminho da porta encosta na rua). `animate`: o que mudou em relação ao que
## estava desenhado entra/sai em transição (delta); sem ele (retrato novo), troca na hora.
func rebuild(animate := false) -> void:
	var before := drawn_roads
	var ready_for = _prepared
	_prepared = null
	if ready_for == null or not is_same(ready_for.roads, store.roads if store != null else null):
		ready_for = await _sort_roads()
	LateFree.drop([before if not animate else null, reserved, fords, _shown if not animate else null, lot_cells]) # #1616: soltar 90 mil ruas no quadro parava a tela
	drawn_roads = ready_for.drawn
	reserved = ready_for.reserved
	fords = ready_for.fords
	top_wear = ready_for.top_wear
	if animate:
		_start_transitions(before)
	else:
		anims = {}
		_shown = {}
	rebuild_lots()
	_draw_roads(_lots_pass.is_empty()) # #536: com os quintais ainda montando, as ruas começam depois deles (uma fatia por quadro)


## Ruas do escopo: na cidade, as dela (pelo id ou dentro dos limites); no mapa-múndi, todas. Reserva sem uso fica de fora.
func _sort_roads(slice_us := 0) -> Dictionary:
	var out := {"roads": store.roads if store != null else null, "drawn": {}, "reserved": {}, "fords": {}, "top_wear": 0}
	var until := Time.get_ticks_usec() + slice_us
	var done := 0
	if store != null and store.kind in ["World", "City"]:
		var bounds: Rect2i = store.city.get("bounds", Rect2i()) if store.kind == "City" else Rect2i()
		var city_id := String(store.city.get("id", "")) if store.kind == "City" else ""
		var all: Dictionary = store.roads
		for cell in all.keys() if slice_us > 0 else all: # entre um quadro e outro uma rua pode mudar
			done += 1
			if slice_us > 0 and done & 127 == 0 and Time.get_ticks_usec() > until:
				await get_tree().process_frame
				until = Time.get_ticks_usec() + slice_us
			if not all.has(cell):
				continue
			var road: Dictionary = all[cell]
			if city_id == "" or String(road.city) == city_id or bounds.has_point(cell) or store.near_cities.has(String(road.city)): # #1616: a rua da cidade à vista também
				if Roads.is_reserve(road):
					out.reserved[cell] = road
				elif under_water.is_valid() and under_water.call(cell): # #611: chão batido não fica boiando sobre a água
					out.fords[cell] = road
				else:
					out.drawn[cell] = road
					out.top_wear = maxi(out.top_wear, int(road.get("wear", 0)))
	return out


var _prepared = null


## #1505: separa as ruas aos poucos, antes do `rebuild` da troca de escopo: numa cidade grande são 160 mil células, e de uma vez o jogo parava.
func prepare() -> void:
	_prepared = null
	_prepared = await _sort_roads(4000)


## #611: há trilha desenhada sobre a água, ou trilha a vau guardada de um terreno que saiu (o terreno novo entrou depois das ruas).
func crosses_water() -> bool:
	if not fords.is_empty():
		return true
	for cell in drawn_roads:
		if under_water.call(cell):
			return true
	if _yard_fords:
		return true
	for cell in lot_cells:
		if under_water.call(cell):
			return true
	return false


## #611: o motor aceita vau, poça e regato no quintal e no caminho da porta (só a casa pede chão seco): ali não há chão batido, vê-se a água e
## pisa-se no leito. A cerca, a escada e a estaca descem até ele; o que é rente ao chão não se desenha.
var _yard_fords := false ## os quintais desenhados agora têm célula na água
func _add_in_yard(at: Vector3, size: Vector3, color: Color) -> void:
	var bottom := at.y - size.y / 2.0
	if bottom < 0.03 and _in_water(Grid.to_cell(at)):
		if size.y < 0.05:
			return
		at.y -= (bottom + Water.BED) / 2.0
		size.y += bottom + Water.BED
	_piece_flat(at, size, color)


func _in_water(cell: Vector2i) -> bool:
	return under_water.is_valid() and under_water.call(cell)


func _start_transitions(before: Dictionary) -> void:
	for cell in drawn_roads:
		var style := Style.style_of(drawn_roads[cell])
		var shown: Array = _shown.get(cell, [0.0, style.color])
		if not before.has(cell):
			anims[cell] = {"t": 0.0, "w0": 0.0 if not anims.has(cell) else float(shown[0]), "c0": shown[1], "leaving": false}
		elif not is_equal_approx(float(shown[0]), float(style.width)) or not Color(shown[1]).is_equal_approx(style.color):
			anims[cell] = {"t": 0.0, "w0": float(shown[0]), "c0": shown[1], "leaving": false}
	for cell in before:
		if not drawn_roads.has(cell) and _shown.has(cell):
			anims[cell] = {"t": 0.0, "w0": float(_shown[cell][0]), "c0": _shown[cell][1], "road": before[cell], "leaving": true}


## Um quadro da transição: só quando há rua mudando a malha de ruas é refeita.
const ANIM_REDRAW := 0.05
var _anim_clock := 0.0


func step(delta: float) -> void:
	if not _lots_pass.is_empty():
		_continue_lots() # #536: os quintais da cidade nova montando, uma fatia por quadro
		return
	if not _pass.is_empty():
		_continue_pass() # #536: a malha nova ainda montando, uma fatia por quadro; a transição espera ela terminar
		return
	if anims.is_empty():
		_anim_clock = 0.0
		return
	# AD-189: a transição redesenha a malha das ruas inteira; a 20 por segundo basta (antes, todo quadro: picos com o mundo rodando)
	_anim_clock += delta
	if _anim_clock < ANIM_REDRAW:
		return
	delta = _anim_clock
	_anim_clock = 0.0
	for cell in anims.keys():
		anims[cell].t += delta / TRANSITION
		if float(anims[cell].t) >= 1.0:
			anims.erase(cell)
			if not drawn_roads.has(cell):
				_shown.erase(cell)
	_draw_roads()


func set_heat(on: bool) -> void:
	heat = on
	_draw_roads(_lots_pass.is_empty()) # #1002: as ruas leem `walls`: com os quintais ainda montando, depois deles


## #536: as peças de cada célula de rua ficam guardadas (já no formato do buffer da MultiMesh) e só são refeitas quando o que a célula
## desenha muda: a rua dela (comparada por valor: o retrato novo traz dicionários novos iguais), o chão do tempo/estação, o mapa de calor
## ou, na rua estreita (braços até a vizinha), o que há nas quatro vizinhas. Trocar de escopo (mundo ↔ cidade) e a transição de uma
## rua (20×/s, AD-189) deixam de refazer a malha inteira célula a célula (100–160 ms na metrópole, num quadro); a malha sobe com UM
## `buffer` em vez de duas chamadas por peça. Célula em transição não é guardada (muda a cada passo).
var _cell_cache: Dictionary = {} ## célula -> {road, w, near, shown, data: PackedFloat32Array, n}
var _cache_key := ""
var cache_hits := 0 ## testável: células reaproveitadas no último desenho


## #536: a malha de ruas é montada em fatias de ROAD_SLICE_MS por quadro (a metrópole tem milhares de células: 100–180 ms de uma vez),
## na MESMA ordem (a rua estreita lê o que a vizinha já desenhou); a malha antiga fica à vista até a nova estar completa e a transição
## das ruas espera a montagem. Nos testes (fatias sem limite), tudo num quadro.
const ROAD_SLICE_MS := 8.0
var _pass: Dictionary = {} ## a malha em montagem: {cells, i, buffer, count}


func _draw_roads(start := true) -> void:
	var key := "%s|%d|%s" % [heat, top_wear if heat else 0, _ground_key()]
	if key != _cache_key:
		_cache_key = key
		_cell_cache = {}
	cache_hits = 0
	_pass = {"cells": drawn_roads.keys(), "i": 0, "buffer": PackedFloat32Array(), "count": 0}
	if start:
		_continue_pass()


## A malha de ruas (ou a dos quintais) ainda montando em fatias (testável).
func drawing() -> bool:
	return not _pass.is_empty() or not _lots_pass.is_empty()


func _continue_pass() -> void:
	var cells: Array = _pass.cells
	var buffer: PackedFloat32Array = _pass.buffer
	var count: int = _pass.count
	var i: int = _pass.i
	var started := Time.get_ticks_usec()
	var budget_us := FrameCost.slice_ms(ROAD_SLICE_MS) * 1000.0 # #561: com o que as outras fatias já gastaram no quadro
	while i < cells.size():
		var cell: Vector2i = cells[i]
		i += 1
		if not drawn_roads.has(cell):
			continue
		var road: Dictionary = drawn_roads[cell]
		var entry = _cell_cache.get(cell)
		if entry != null and not anims.has(cell) and entry.road == road and entry.covered == walls.has(cell) and entry.near == (_near(cell) if float(entry.w) < 1.0 else _block_mask(cell)):
			cache_hits += 1
			_shown[cell] = entry.shown
		else:
			_pieces = []
			var style := _animated(cell, Style.style_of(road))
			_road_cell(cell, style)
			# cópia: a célula da rua pode mudar no lugar (chão, umidade) e o mesmo dicionário não diria que mudou
			entry = {"road": road.duplicate(), "covered": walls.has(cell), "w": float(style.width), "near": _near(cell) if float(style.width) < 1.0 else _block_mask(cell),
				"shown": _shown[cell], "data": _packed(_pieces), "n": _pieces.size()}
			if anims.has(cell):
				_cell_cache.erase(cell)
			else:
				_cell_cache[cell] = entry
		buffer.append_array(entry.data)
		count += int(entry.n)
		if not FrameCost.unbounded_slices and (i & 63) == 0 and Time.get_ticks_usec() - started >= budget_us and i < cells.size():
			_pass.i = i
			_pass.buffer = buffer
			_pass.count = count
			return
	_pass = {}
	_pieces = []
	for cell in anims:
		if bool(anims[cell].leaving):
			_road_cell(cell, _animated(cell, Style.style_of(anims[cell].road)))
	buffer.append_array(_packed(_pieces))
	count += _pieces.size()
	_pieces = []
	road_pieces = _upload(roads_instance, buffer, count)


## O que a rua estreita lê das quatro vizinhas para desenhar os braços: rua (e a largura mostrada) ou caminho de lote.
func _near(cell: Vector2i) -> Array:
	var out := []
	for dir in DIRS:
		var next := cell + dir
		out.append(float(_shown.get(next, [-1.0])[0]) if drawn_roads.has(next) else (1.0 if fords.has(next) or lot_cells.get(next, {}).get("kind", "") == "path" else 0.0))
	var mask := _block_mask(cell)
	for k in DIRS.size():
		if walls.has(cell + DIRS[k]): # #1002: o braço acaba na parede da casa que nasceu ali
			mask |= 16 << k
	out.append(float(mask))
	return out


## O chão do tempo e a estação que `Season.ground` lê (cor da rua, do caminho e do quintal).
func _ground_key() -> String:
	if store == null or store.climate.is_empty():
		return ""
	var weather: Dictionary = Season.weather_of(store.climate)
	return "%s|%s|%s|%s|%s" % [Season.season_key(store.climate), Season.drought(store.climate), weather.get("ground", "dry"),
		weather.get("snow_cm", 0.0), weather.get("frost", false)]


## Estilo no ponto da transição (largura e cor entre o desenhado antes e o novo; quem some encolhe até nada).
func _animated(cell: Vector2i, style: Dictionary) -> Dictionary:
	if heat:
		style.color = Style.heat_color(int(drawn_roads.get(cell, {}).get("wear", 0)), top_wear)
		style.detail = ""
		style.tufts = 0
		style.work = {}
	var anim = anims.get(cell)
	if anim != null:
		var k := smoothstep(0.0, 1.0, clampf(float(anim.t), 0.0, 1.0))
		style.width = lerpf(float(anim.w0), 0.0 if bool(anim.leaving) else float(style.width), k)
		style.color = Color(anim.c0).lerp(style.color, k)
	_shown[cell] = [float(style.width), style.color]
	return style


func _road_cell(cell: Vector2i, style: Dictionary) -> void:
	var w := float(style.width)
	if w <= 0.01 or (style.road.has("avenue") and not heat and style.work.is_empty()): # #1369: a avenida é da `avenue_layer.gd`
		return
	var jitter := float(style.jitter)
	var shade := 0.93 + Scenery.cell_hash(cell, 5) * 0.12
	var ground := "" if heat or steady else WeatherLook.road_ground(style.road)
	var color: Color = _season(Color(style.color) * shade, true) if ground == "" \
		else WeatherLook.ground_tint(Color(style.color) * shade, ground, float(style.road.get("snow_cm", 0.0)))
	color.a = 1.0
	var center := Grid.flat(cell, ROAD_Y)
	center += Vector3(Scenery.cell_hash(cell, 1) - 0.5, 0, Scenery.cell_hash(cell, 2) - 0.5) * 2.0 * jitter
	var turn := (Scenery.cell_hash(cell, 3) - 0.5) * jitter * 4.0
	var covered := walls.has(cell) # #1002: sob a casa o chão é o piso dela
	if not covered:
		_piece(center, Vector3(w, 0.02, w), color, turn)
	if w < 1.0:
		for dir in DIRS:
			if covered:
				break
			var next := cell + dir
			if not drawn_roads.has(next) and not fords.has(next) and not (lot_cells.get(next, {}).get("kind", "") == "path"):
				continue
			var other := w if not drawn_roads.has(next) else minf(w, float(_shown.get(next, [w])[0]))
			_arm(center, cell, dir, other, color, ROAD_Y, walls.has(next))
	var open := _block_mask(cell) # #673/#1409: o miolo entre quatro células de rua também é chão, não um ladrilho de capim
	if open == 15:
		_piece(Grid.flat(cell, ROAD_Y - 0.003) + Vector3(0.5, 0, 0.5), Vector3(1.0, 0.02, 1.0), color)
	elif open > 0: # #1002: na quina da casa, só os quartos do bloco que ficam fora dela
		for k in BLOCK.size():
			if open & (1 << k):
				_piece(Grid.flat(cell, ROAD_Y - 0.003) + Vector3(0.25 + 0.5 * BLOCK[k].x, 0, 0.25 + 0.5 * BLOCK[k].y), Vector3(0.5, 0.02, 0.5), color)
	if covered:
		return
	Pieces.surface_detail(_add, cell, center, style)
	Pieces.puddles(_add, cell, center, w, WeatherLook.puddles(ground))
	if not style.work.is_empty():
		Pieces.work(_add, cell, center, style)
	if bool(style.main) and not bool(style.square):
		_piece(center + Vector3(0, 0.008, 0), Vector3(0.08, 0.022, 0.08), Color("5e5348")) # marco da rua principal


## #673/#1409: a célula e as três do canto dela (leste, sul e sudeste) são todas de rua, de qualquer superfície. Antes, fora o chão de
## terra, só o centro e os braços se desenhavam: a rua larga virava uma grade com um buraco quadrado de capim em cada canto.
const BLOCK: Array[Vector2i] = [Vector2i(0, 0), Vector2i(1, 0), Vector2i(0, 1), Vector2i(1, 1)]
## #1002: as células de `BLOCK` a pintar (bits): 0 se não é um bloco de rua; a coberta por prédio fica de fora.
func _block_mask(cell: Vector2i) -> int:
	var out := 0
	for k in BLOCK.size():
		if not drawn_roads.has(cell + BLOCK[k]):
			return 0
		if not walls.has(cell + BLOCK[k]):
			out |= 1 << k
	return out


## Braço do centro da célula até a borda na direção `dir` (rua ou caminho contínuo de uma célula à outra).
## `to_wall`: do outro lado há casa.
func _arm(center: Vector3, cell: Vector2i, dir: Vector2i, width: float, color: Color, y: float, to_wall: bool) -> void:
	var edge := Grid.flat(cell, y) + Vector3(dir.x, 0, dir.y) * 0.5
	var mid := (center + edge) / 2.0
	var length := maxf(absf(edge.x - center.x) if dir.x != 0 else absf(edge.z - center.z), 0.05) + width * 0.25
	if to_wall: # #1002: acaba na parede, sem a sobra de `width / 8` que emenda com a rua seguinte (saía por cima do piso)
		length -= width * 0.125
		mid -= Vector3(dir.x, 0, dir.y) * width * 0.0625
	var size := Vector3(length, 0.02, width) if dir.x != 0 else Vector3(width, 0.02, length)
	_piece(Vector3(mid.x, y, mid.z), size, color)


## Lotes do escopo cidade: quintal (chão + cerca em volta, com o portão onde o motor deixa passar, #684), caminho da porta à rua e o acesso.
## #536: os quintais (canteiro, cerca, caminho e acesso de cada lote: 600 prédios na metrópole, 20–30 ms) montam em fatias de
## ROAD_SLICE_MS, com os de antes à vista até os novos estarem completos. Nos testes (fatias sem limite), na hora.
var _lots_pass: Dictionary = {} ## {ids, i, pieces, fences, gates, walls}
## #673: o que a ferramenta de quem trabalha não atravessa: os lados cercados de cada célula de quintal (bits de DIRS) e as células
## cobertas por prédio. Montados com os quintais e trocados juntos no fim; `edges_changed` só quando mudaram.
signal edges_changed
var fences: Dictionary = {}
var gates: Dictionary = {} ## #684: célula do quintal -> [Rect2] dos postes e da folha aberta do portão, no chão
var walls: Dictionary = {}


func rebuild_lots() -> void:
	lot_cells = {}
	_lots_pass = {"ids": [], "i": 0, "pieces": [], "fences": {}, "gates": {}, "walls": {}, "fords": false}
	if store != null and (store.kind == "City" or not store.near_buildings.is_empty()):
		var all: Dictionary = store.seen_buildings() # #1616: os quintais de perto não somem na troca de cidade
		lot_cells = Ground.lot_cells(all)
		_lots_pass.ids = all.keys()
	_continue_lots()


func _continue_lots() -> void:
	var ids: Array = _lots_pass.ids
	var i: int = _lots_pass.i
	var saved := _pieces # a malha de ruas tem a sua lista: os quintais montam na deles
	_pieces = _lots_pass.pieces
	var started := Time.get_ticks_usec()
	var budget_us := FrameCost.slice_ms(ROAD_SLICE_MS) * 1000.0 # #561: com o que as outras fatias já gastaram no quadro
	while i < ids.size():
		var building: Dictionary = store.plan_of(ids[i]) if store != null else {}
		i += 1
		if not building.is_empty():
			_lot(building)
		if not FrameCost.unbounded_slices and (i & 7) == 0 and Time.get_ticks_usec() - started >= budget_us and i < ids.size():
			_lots_pass.i = i
			_lots_pass.pieces = _pieces
			_pieces = saved
			return
	var changed: bool = fences != _lots_pass.fences or gates != _lots_pass.gates or walls != _lots_pass.walls
	fences = _lots_pass.fences
	gates = _lots_pass.gates
	walls = _lots_pass.walls
	_yard_fords = _lots_pass.fords
	_lots_pass = {}
	lot_pieces = _flush(lots_instance)
	_pieces = saved
	if changed:
		edges_changed.emit()


func _lot(building: Dictionary) -> void:
	var footprint := {}
	for entry in building.footprint:
		footprint[building.cell + entry.cell] = true
		_lots_pass.walls[building.cell + entry.cell] = int(building.id)
	var parcel: Dictionary = building.get("lot", {})
	if parcel.is_empty():
		return
	var croft := {}
	for cell in parcel.croft:
		croft[cell] = true
	var path := {}
	for cell in parcel.front_path:
		path[cell] = true
	var openings: Array = parcel.get("gates", [])
	for cell in croft:
		if _in_water(cell):
			_lots_pass.fords = true
		else:
			_piece(Grid.flat(cell, CROFT_Y), Vector3(0.98, 0.016, 0.98), _season(Style.CROFT_COLOR * (0.92 + Scenery.cell_hash(cell, 7) * 0.14), false))
		for dir in DIRS:
			var next: Vector2i = cell + dir
			if croft.has(next) or footprint.has(next):
				continue
			if openings.has([cell, dir]):
				_gate(cell, dir, croft)
			elif not openings.is_empty() or not path.has(next): # sem portão do motor (servidor antigo), a porteira é o caminho
				_fence(cell, dir)
	var street = parcel.street
	for cell in path:
		if _in_water(cell):
			_lots_pass.fords = true
			continue
		var center := Grid.flat(cell, PATH_Y)
		_piece(center, Vector3(0.34, 0.02, 0.34), _season(Style.PATH_COLOR, true))
		for dir in DIRS:
			var next: Vector2i = cell + dir
			if path.has(next) or footprint.has(next) or (street != null and next == street) or drawn_roads.has(next):
				_arm(center, cell, dir, 0.34, Style.PATH_COLOR, PATH_Y, _lots_pass.walls.has(next))
	Pieces.access(_add_in_yard, building, store.plan_of(int(parcel.get("access_via", -1))))


## Cerca de varas no lado `dir` da célula: dois postes e duas travessas.
func _fence(cell: Vector2i, dir: Vector2i) -> void:
	_lots_pass.fences[cell] = int(_lots_pass.fences.get(cell, 0)) | (1 << DIRS.find(dir))
	var edge := Grid.flat(cell) + Vector3(dir.x, 0, dir.y) * SwingRoom.FENCE_AT
	var along := Vector3(absf(dir.y), 0, absf(dir.x))
	for rail in [0.16, 0.32]:
		_piece(edge + Vector3(0, rail, 0), along * 0.94 + Vector3(0.035, 0.035, 0.035) * (Vector3.ONE - along), FENCE_COLOR)
	for side in [-0.45, 0.45]:
		_add_in_yard(edge + along * side + Vector3(0, 0.2, 0), Vector3(0.06, 0.4, 0.06), FENCE_COLOR * 0.85)


## #684: o portão, no lado `dir` da célula: dois mourões altos e a folha aberta para dentro do quintal, encostada na cerca ou na parede do lado.
func _gate(cell: Vector2i, dir: Vector2i, croft: Dictionary) -> void:
	var out := Vector3(dir.x, 0, dir.y)
	var along := Vector3(absi(dir.y), 0, absi(dir.x))
	if croft.has(cell - Vector2i(int(along.x), int(along.z))) == false and croft.has(cell + Vector2i(int(along.x), int(along.z))):
		along = -along # a dobradiça fica do lado em que o quintal acaba
	var edge := Grid.flat(cell) + out * SwingRoom.FENCE_AT
	var rects: Array[Rect2] = []
	for side in [-0.45, 0.45]:
		_solid(rects, edge + along * side + Vector3(0, 0.29, 0), Vector3(0.08, 0.58, 0.08), FENCE_COLOR * 0.75)
	var leaf := edge + along * 0.45 - out * 0.42
	_solid(rects, leaf + Vector3(0, 0.38, 0), out.abs() * 0.74 + Vector3(0.03, 0.05, 0.03), GATE_COLOR)
	_piece(leaf + Vector3(0, 0.14, 0), out.abs() * 0.74 + Vector3(0.03, 0.05, 0.03), GATE_COLOR)
	for at in [-0.34, -0.17, 0.0, 0.17, 0.34]:
		_piece(leaf + out * at + Vector3(0, 0.27, 0), Vector3(0.04, 0.42, 0.04), GATE_COLOR * 0.92)
	_lots_pass.gates[cell] = _lots_pass.gates.get(cell, []) + rects


func _solid(rects: Array[Rect2], at: Vector3, size: Vector3, color: Color) -> void:
	_add_in_yard(at, size, color)
	rects.append(Rect2(at.x - size.x / 2.0, at.z - size.z / 2.0, size.x, size.z))


## #684: a cerca e o portão em volta de `cell` (ela e as vizinhas), na planta: o corpo do jogador desvia deles como do móvel.
## #1441: `steps`, o que o motor deixa passar agora: a cerca que ele deixa cruzar (no meio de um pulo) não desvia ninguém; mourão e folha do portão, sempre.
func fence_rects(cell: Vector2i, steps = null) -> Array[Rect2]:
	var out: Array[Rect2] = []
	if fences.is_empty():
		return out
	for dy: int in [-1, 0, 1]:
		for dx: int in [-1, 0, 1]:
			SwingRoom.add_fences(out, cell + Vector2i(dx, dy), fences, gates, steps)
	return out


## Estação no chão da cidade (09b item 12): neve cobre rua e caminho; o quintal muda como o terreno (verde, seco, outono).
func _season(color: Color, paved: bool) -> Color:
	return Season.ground(color, store.climate, paved) if store != null and not heat else color


## `at` com a altura ACIMA do chão: com relevo (#308), a peça sobe com ele e se deita na encosta (o cisalhamento mantém a planta na grade).
func _piece(at: Vector3, size: Vector3, color: Color, turn := 0.0) -> void:
	var basis := Basis(Vector3.UP, turn) * Basis.from_scale(size) if turn != 0.0 else Basis.from_scale(size)
	_pieces.append([_laid(basis, at), color])


func _piece_flat(at: Vector3, size: Vector3, color: Color) -> void:
	_pieces.append([_laid(Basis.from_scale(size), at), color])


func _laid(basis: Basis, at: Vector3) -> Transform3D:
	if not Grid.hilly():
		return Transform3D(basis, at)
	return Transform3D(Grid.laid(basis, at), Grid.on_ground(at, at.y + Grid.tilt_at(at.x, at.z).y))


func _flush(node: MultiMeshInstance3D) -> int:
	var count := _pieces.size()
	var buffer := _packed(_pieces)
	_pieces = []
	return _upload(node, buffer, count)


## #536: as peças [Transform3D, Color] no formato do `MultiMesh.buffer` (12 floats da base e da origem por linha, depois a cor).
static func _packed(pieces: Array) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	out.resize(pieces.size() * 16)
	var i := 0
	for piece in pieces:
		var xf: Transform3D = piece[0]
		var color: Color = piece[1]
		var b := xf.basis
		out[i] = b.x.x; out[i + 1] = b.y.x; out[i + 2] = b.z.x; out[i + 3] = xf.origin.x
		out[i + 4] = b.x.y; out[i + 5] = b.y.y; out[i + 6] = b.z.y; out[i + 7] = xf.origin.y
		out[i + 8] = b.x.z; out[i + 9] = b.y.z; out[i + 10] = b.z.z; out[i + 11] = xf.origin.z
		out[i + 12] = color.r; out[i + 13] = color.g; out[i + 14] = color.b; out[i + 15] = color.a
		i += 16
	return out


func _upload(node: MultiMeshInstance3D, buffer: PackedFloat32Array, count: int) -> int:
	var multi := node.multimesh
	multi.instance_count = count
	if count > 0:
		multi.buffer = buffer
	node.visible = count > 0
	return count


## O que o chão diz nesta célula: rua (ficha da rua) ou lote (ficha do prédio dono); {} = terreno comum.
func entity_at(cell: Vector2i) -> Dictionary:
	if drawn_roads.has(cell):
		return Registry.ref(Registry.STREET, "%d,%d" % [cell.x, cell.y])
	if lot_cells.has(cell):
		return Registry.ref(Registry.BUILDING, int(lot_cells[cell].building))
	return {}
