extends RefCounted
## Estado local do cliente: espelho do que o servidor projeta, reconstruível por snapshot + replay.
## Nenhuma regra de simulação aqui; só aplicar snapshot/deltas e avisar a cena.
const Bridges := preload("res://Scenes/render/bridges.gd")
const MapRows := preload("res://Store/map_rows.gd")
const LateFree := preload("res://Contract/late_free.gd")
const Lang := preload("res://lang/lang.gd")
const WorldTime := preload("res://Contract/world_time.gd")

signal reloaded(kind: String)
signal npc_changed(id: int, from_cell: Vector2i, to_cell: Vector2i, action: int)
signal npc_removed(id: int)
signal cities_changed()
signal interior_changed()
signal buildings_changed(ids: Array) ## prédios novos ou movidos por delta: o renderizador redesenha só esses
signal building_removed(id: int)
signal processes_changed() ## processos em andamento (descanso, comida, recurso, lavoura, carga, obra) mudaram
signal indicators_changed() ## indicadores da cidade em foco vieram no delta
signal events_arrived(events: Array) ## eventos notáveis do delta, com `location` quando o servidor sabe onde
signal npc_observed(id: int) ## sinais visíveis do NPC (corpo, roupa, carga, emoção, alvo) mudaram
signal building_states_changed(ids: Array) ## função, dono, moradores, estoque
signal crops_changed()
signal fauna_changed() ## animais (cidade) ou bandos (mundo)
signal lying_changed() ## #1188: um corpo caiu ou foi levado
signal marks_changed() ## #1369: gelo ou queimadura no chão (surgiu, sumiu)
signal fires_changed() ## #210: focos de incêndio (nasceu, mudou de força, apagou)
signal items_changed() ## espólio no chão e objetos inventados
signal climate_changed()
signal cars_changed ## #296: um carro saiu, voltou ou mudou de vaga
signal fairs_changed ## #788: uma feira de rua abriu, fechou ou esgotou
signal works_changed(ids: Array) ## AD-193: obras em andamento (fração, turma, quem está no lote, parada) mudaram
signal wells_changed() ## #194: poços e chafarizes (água, acesso, estado, novo, abandonado) mudaram
signal roads_changed() ## ruas mudaram (retrato, delta `roadUpserts`/`roadRemoved` ou releitura da camada): só o chão redesenha

const FrameCost := preload("res://Contract/frame_cost.gd")
const NO_ACTION := -1
const Parse := preload("res://Store/observable_parse.gd")
const Ground := preload("res://Store/city_ground.gd")
const Roads := preload("res://Store/road_book.gd")
const ScopeDelta := preload("res://Store/scope_delta.gd")
const Works := preload("res://Store/work_book.gd")
const Wells := preload("res://Store/well_book.gd")
const Fairs := preload("res://Store/fair_book.gd")
const Emergencies := preload("res://Store/emergency_book.gd")
const Cars := preload("res://Store/car_book.gd")
const Burst := preload("res://Store/delta_burst.gd")

var kind := ""
var bridge_candidates: Variant = null ## montado com as ruas do snapshot, fora do quadro
var terrain_rev := 0 ## #249: sobe quando o terreno ou os rios mudam de verdade (o desenho do chão só refaz nesse caso)
var map_size := Vector2i.ZERO
var rivers: Dictionary = {} ## Vector2i -> true
var roads: Dictionary = {} ## Vector2i -> rua do motor (Ground.road: cidade, superfície, uso, pisoteio, obra, extra)
var roads_live := false ## o escopo manda `livingState.roads` e delta de rua (AD-181): a releitura de 30 s não roda
var finished_works: Dictionary = {} ## cidade -> células onde a última obra de rua acabou (lugar do `StreetWorkDone`)
var terrain: Dictionary = {} ## Vector2i -> int (id de terreno), vem do mundo e persiste entre escopos
var names: Dictionary = {} ## npc id -> nome (vem do escopo: `observable.name`)
var cities: Dictionary = {} ## id (String) -> {id,name,location,population,bounds:Rect2i,density}
var npcs: Dictionary = {} ## id (int) -> {id,cell,action,city,look,relocation,obs,target,intent,intent_target,started}
var buildings: Dictionary = {} ## id (int) -> {id,type,cell,orientation,floors,footprint:Array,value:int,lodging:{units,occupied,rentPerMonth,nightlyRate}|null}
var city: Dictionary = {} ## CitySnapshot do escopo cidade: {id,name,location,bounds,indicators}
var interior: Dictionary = {} ## {building,city,floors,layout:Array[{level,cells}],occupants:Array}
var processes: Dictionary = {} ## id (int) -> {id,kind,target,progress,descriptor,quality,remaining,cell:Vector2i,has_cell}
var pending_footprints: Dictionary = {} ## id de prédio vindo por delta sem planta -> true (servidor antigo: canteiro)
var building_states: Dictionary = {} ## id do prédio -> {function, type_name, owner_id, residents, workers, stock, ...}
var crops: Dictionary = {} ## id -> lavoura (Parse.crop)
var animals: Dictionary = {} ## id -> animal (escopo Cidade)
var fauna_groups: Dictionary = {} ## "espécie:região" -> bando (escopo Mundo)
var lying: Dictionary = {} ## #1188: id -> o corpo de quem morreu, no chão
var fires: Dictionary = {} ## #210: id do foco -> Parse.fire
var marks: Dictionary = {} ## #1369: id -> gelo (`ice`) ou queimadura (`scorch`) que um poder deixou no chão (Parse.fire)
var leavings: Dictionary = {} ## id -> espólio no chão
var objects: Dictionary = {} ## id -> peça inventada
var cars: Dictionary = {} ## #296: casa -> o carro dela (Cars.parse), só no escopo Cidade
var emergencies: Dictionary = {} ## #1369: id -> emergência de agora (Emergencies.parse), só no escopo Cidade
var fairs: Dictionary = {} ## #788: id do local -> feira de rua aberta agora (Fairs.parse), só no escopo Cidade
var works: Dictionary = {} ## AD-193: id da obra -> obra em andamento (Works.parse), só no escopo Cidade
var wells: Dictionary = {} ## #194: id -> poço ou chafariz (Wells.parse), só no escopo Cidade
var climate: Dictionary = {} ## estação e clima do escopo (Parse.climate); vazio = não modelado
var burst := Burst.new() ## #838: numa fatia de deltas, junta os avisos: cada pessoa e cada camada redesenha uma vez
var lapse := preload("res://Store/time_lapse.gd").new() ## #1466: com o tempo corrido, o clima e a lavoura mudam na tela devagar
var last_tick := -1 ## tick do último snapshot ou delta aplicado (AD-172: processos rest/food avançam sozinhos)
var climate_regions: Array = [] ## camada Climate do mundo (Parse.climate_regions): [{region, cell, temperature, drought, weather}]


static func scope_name(value: Variant) -> String:
	if value is String:
		return value
	return ["World", "City", "Interior"][clampi(int(value), 0, 2)]


static func cell_of(value: Variant) -> Vector2i:
	return Vector2i(int(value.x), int(value.y)) if value is Dictionary else Vector2i.ZERO


static func id_of(value: Variant) -> Variant:
	if value is Dictionary and value.has("value"):
		return value.value if value.value is String else int(value.value)
	return value


static func rect_of(value: Dictionary) -> Rect2i:
	return Rect2i(int(value.x), int(value.y), int(value.width), int(value.height))


## Tempo do dia (AD-180) num ponto do mapa: no mapa-múndi, o da região de centro mais perto (camada `Climate`); senão, o do
## escopo. {} = o motor não mandou tempo.
func weather_at(cell: Vector2i) -> Dictionary:
	if kind == "World":
		var best: Dictionary = {}
		var best_d := INF
		for region in climate_regions:
			var d := Vector2(cell).distance_squared_to(Vector2(region.cell))
			if not region.weather.is_empty() and d < best_d:
				best_d = d
				best = region.weather
		if not best.is_empty():
			return lapse.calm(best) if lapse.on else best
	return climate.get("weather", {})


## #249: o snapshot de interior (a casa em foco, assinatura à parte) não troca o escopo desenhado: `kind` segue o do mundo/cidade
## que continua carregado e vivo; só `interior` muda.
func apply_snapshot(envelope: Dictionary) -> void:
	var scope := scope_name(envelope.scope.kind)
	var cursor = envelope.get("cursor")
	var payload = envelope.get("payload")
	if scope == "Interior" or payload == null:
		if scope != "Interior":
			kind = scope
			last_tick = WorldTime.hours_of(cursor, "atMs", -1) if cursor is Dictionary else -1
		if payload == null:
			if scope != "Interior":
				npcs.clear()
				buildings.clear()
				processes.clear()
				_clear_observable()
		else:
			_load_interior(payload)
		reloaded.emit(scope)
		return
	var started := Time.get_ticks_usec()
	var draft = envelope.get(DRAFT_KEY)
	if draft == null or draft.get_script() != get_script():
		draft = prepare_snapshot(envelope).call()
	_adopt(draft, scope)
	FrameCost.add("store.adopt", started)
	reloaded.emit(scope)
	if scope == "World":
		cities_changed.emit() # #536: depois do redesenho (que já refez as cidades): quem só ouve as cidades (minimapa) é avisado


## #536: o retrato do mundo ou da cidade é lido FORA do quadro (4 MB no mundo da metrópole: ~160 ms no fio principal). No fio principal,
## `prepare_snapshot` devolve o trabalho: um Store de rascunho que só guarda REFERÊNCIAS do que o carregamento compara ou mantém
## (terreno, rios, ruas), nunca um dicionário que ele mexe no lugar. O trabalho (qualquer fio) lê o envelope no rascunho, sem avisar
## ninguém; `apply_snapshot` adota o rascunho que veio no envelope (`DRAFT_KEY`, posto pelo `CursorStream`) trocando referências.
## Sem rascunho (testes, retrato reenviado pelo canal) faz o mesmo caminho na hora: o resultado é um só.
const DRAFT_KEY := "_prepared" ## o `CursorStream.PREPARED_KEY`


func prepare_snapshot(envelope: Dictionary) -> Callable:
	var draft = get_script().new()
	draft.kind = kind
	draft.terrain = terrain
	draft.terrain_rev = terrain_rev
	draft.rivers = rivers
	draft.roads = roads
	draft.roads_live = roads_live
	draft.finished_works = finished_works
	draft.map_size = map_size
	draft.climate_regions = climate_regions
	return func() -> Variant:
		draft._read(envelope)
		return draft


func _read(envelope: Dictionary) -> void:
	var scope := scope_name(envelope.scope.kind)
	var cursor = envelope.get("cursor")
	kind = scope
	last_tick = WorldTime.hours_of(cursor, "atMs", -1) if cursor is Dictionary else -1
	match scope:
		"World":
			_load_world(envelope.payload)
		"City":
			_load_city(envelope.payload)


## Traz para cá o que o rascunho leu (só referências: O(1) por campo) e avisa como o carregamento na hora avisava.
func _adopt(draft, scope: String) -> void:
	# #536: o que o retrato novo substitui é solto fora do fio principal (o mundo inteiro da metrópole, ~40 ms aqui)
	LateFree.drop([npcs, buildings, processes, building_states, crops, animals, fauna_groups, fires, marks, leavings, objects, works, wells,
		null if is_same(roads, draft.roads) else roads, terrain if scope == "World" and not is_same(terrain, draft.terrain) else null])
	kind = draft.kind
	last_tick = draft.last_tick
	names.merge(draft.names, true)
	roads = draft.roads
	bridge_candidates = draft.bridge_candidates
	roads_live = draft.roads_live
	finished_works = draft.finished_works
	npcs = draft.npcs
	buildings = draft.buildings
	processes = draft.processes
	building_states = draft.building_states
	crops = draft.crops
	animals = draft.animals
	fauna_groups = draft.fauna_groups
	fires = draft.fires
	marks = draft.marks
	leavings = draft.leavings
	lying = draft.lying
	objects = draft.objects
	works = draft.works
	wells = draft.wells
	fairs = draft.fairs
	emergencies = draft.emergencies
	cars = draft.cars
	lapse.climate(self, draft.climate)
	body_reach = draft.body_reach
	if scope == "City":
		city = draft.city
		pending_footprints = draft.pending_footprints
		return
	map_size = draft.map_size
	terrain = draft.terrain
	terrain_rev = draft.terrain_rev
	rivers = draft.rivers
	climate_regions = draft.climate_regions
	cities = draft.cities


## #956: até quantas células além da borda o corpo do jogador segue no retrato da cidade, com a vila desenhada (o motor diz; 0 = servidor antigo).
var body_reach := 0


func _load_world(payload: Dictionary) -> void:
	map_size = Vector2i(int(payload.width), int(payload.height))
	var layer = payload.get("layers", {}).get("Terrain")
	var fresh_terrain: Dictionary = terrain
	if layer != null and layer.get("isModeled", false):
		fresh_terrain = MapRows.cells(layer.rows) if layer.get("rows") is Array else {}
		for entry in layer.payload:
			fresh_terrain[cell_of(entry.key)] = int(entry.value.id)
	var river_layer = payload.get("layers", {}).get("Rivers")
	var fresh_rivers := {}
	if river_layer != null and river_layer.get("isModeled", false):
		if river_layer.get("rows") is Array:
			fresh_rivers = MapRows.wet(river_layer.rows)
		for entry in river_layer.payload:
			fresh_rivers[cell_of(entry)] = true
	var land_changed := fresh_terrain != terrain
	var water_changed := fresh_rivers != rivers
	if land_changed or water_changed:
		terrain_rev += 1
	if land_changed:
		terrain = fresh_terrain
	if water_changed:
		rivers = fresh_rivers
	_load_roads(payload.get("livingState"), payload.get("layers", {}).get("Roads"))
	var climate_layer = payload.get("layers", {}).get("Climate")
	climate_regions = Parse.climate_regions(climate_layer.payload.get("regions", [])) if climate_layer is Dictionary \
		and climate_layer.get("isModeled", false) and climate_layer.get("payload") is Dictionary else []
	var state: Dictionary = payload.get("livingState", {}) if payload.get("livingState") is Dictionary else {}
	var densities: Dictionary = {}
	for living_city in _list(state, "cities"):
		densities[String(id_of(living_city.id))] = Parse.density(living_city.get("density"))
	cities.clear()
	for marker in payload.cities:
		var id: String = id_of(marker.id)
		cities[id] = {
			"id": id, "name": marker.name, "location": cell_of(marker.location),
			"population": int(marker.population), "bounds": rect_of(marker.bounds), "density": densities.get(id, {}),
		}
		Lang.place(str(marker.name)) # #1373
	npcs.clear()
	buildings.clear()
	var living: Dictionary = {}
	for visual in _list(state, "npcs"):
		living[id_of(visual.id)] = visual
	for marker in payload.externalNpcs:
		var npc_id: int = id_of(marker.id)
		var visual: Dictionary = living.get(npc_id, {})
		npcs[npc_id] = _npc(npc_id, cell_of(marker.location), visual.get("currentAction"), "", look_of(marker.get("appearance")),
			visual.get("relocationDestination"))
		_observe(npcs[npc_id], visual)
	for npc_id in living: # #956: o corpo conduzido e quem está perto dele vêm mesmo dentro do limite de uma cidade (não são "externos")
		if not npcs.has(npc_id):
			var near: Dictionary = living[npc_id]
			npcs[npc_id] = _npc(npc_id, cell_of(near.location), near.get("currentAction"), "", look_of(near.get("appearance")),
				near.get("relocationDestination"))
			_observe(npcs[npc_id], near)
	_load_processes(state)
	_load_observable(state)
	cities_changed.emit()


func _load_city(payload: Dictionary) -> void:
	var bounds := rect_of(payload.bounds)
	city = {
		"id": id_of(payload.id), "name": payload.name, "location": cell_of(payload.location),
		"bounds": bounds, "indicators": payload.indicators,
	}
	Lang.place(str(payload.name)) # #1373
	npcs.clear()
	# Os deltas do servidor descrevem o estado "vivo" do escopo (NPC fora dos limites ou dentro de um prédio
	# sai da cidade); o snapshot usa a mesma fonte para o cliente e o servidor concordarem sobre quem é visível.
	var living = payload.get("livingState")
	var visible: Array = living.npcs if living != null and living.get("npcs") != null else payload.residents
	for marker in visible:
		var id: int = id_of(marker.id)
		npcs[id] = _npc(id, cell_of(marker.location), marker.get("currentAction"), city.id, look_of(marker.get("appearance")),
			marker.get("relocationDestination"))
		_observe(npcs[id], marker)
	buildings.clear()
	pending_footprints.clear()
	for marker in payload.buildings:
		var id: int = id_of(marker.id)
		buildings[id] = read_building(id, marker)
	for raw in _list(living, "buildings") if living is Dictionary else []: # #692: o marcador da cidade não traz a ferida; o estado vivo, sim
		if buildings.has(id_of(raw.get("id"))):
			buildings[id_of(raw.id)].damage_pm = Parse._i(raw, "damagePm", 0)
			if raw.get("lot") != null: # #1448: nem o lote: sem isto a cerca que barra o corpo não aparece na tela
				buildings[id_of(raw.id)].lot = Ground.lot(raw.lot)
	_load_processes(living if living != null else {})
	_load_observable(living if living is Dictionary else {})
	if living is Dictionary and living.get("roads") is Array: # servidor antigo: ficam as ruas do retrato do mundo
		_load_roads(living)


func _load_processes(living: Variant) -> void:
	processes.clear()
	if living is Dictionary:
		for visual in living.get("processes", []) if living.get("processes") != null else []:
			var process := Parse.process(visual)
			processes[process.id] = process


func _clear_observable() -> void:
	for bag in [building_states, crops, animals, fauna_groups, fires, marks, leavings, lying, objects, works, wells, fairs, emergencies, cars]:
		bag.clear()
	climate = {}


## Prédio, lavoura, fauna, espólio, objetos e clima do snapshot (`livingState`); ausente = vazio.
func _load_observable(state: Dictionary) -> void:
	_clear_observable()
	body_reach = Parse._i(state, "bodyReach", 0)
	for raw in _list(state, "buildingStates"):
		var parsed := Parse.building_state(raw)
		building_states[parsed.building_id] = parsed
	for raw in _list(state, "crops"):
		crops[int(raw.id)] = Parse.crop(raw)
	for raw in _list(state, "animals"):
		animals[int(raw.id)] = Parse.animal(raw)
	for raw in _list(state, "faunaGroups"):
		var group := Parse.fauna_group(raw)
		fauna_groups[group.key] = group
	for raw in _list(state, "fires"):
		(marks if Parse.is_mark(raw) else fires)[int(raw.id)] = Parse.fire(raw)
	for raw in _list(state, "leavings"):
		leavings[int(raw.id)] = Parse.leaving(raw)
	for raw in _list(state, "lying"):
		lying[int(raw.id)] = ScopeDelta.lying(self, raw)
	for raw in _list(state, "objects"):
		objects[int(raw.id)] = Parse.object(raw)
	climate = Parse.climate(state.get("climate"))
	Works.load_snapshot(self, state)
	Wells.load_snapshot(self, state)
	Fairs.load_snapshot(self, state)
	Emergencies.load_snapshot(self, state)
	Cars.load_snapshot(self, state)


func _load_roads(state: Variant, layer: Variant = null) -> void:
	var loaded := Roads.from_snapshot(state, layer)
	roads = loaded.roads
	bridge_candidates = Bridges.find(roads, rivers)
	roads_live = loaded.live
	finished_works = {}


## Camada `Roads` (releitura periódica, servidor sem delta de rua): troca as ruas e avisa só se mudaram.
func refresh_roads(layer: Variant, notify := true) -> bool:
	var parsed := Ground.roads(layer)
	if parsed == roads:
		return false
	roads = parsed
	bridge_candidates = null
	if notify:
		roads_changed.emit()
	return true


static func _list(source: Variant, key: String) -> Array:
	return source.get(key) if source is Dictionary and source.get(key) is Array else []


## Lê `observable`, alvo, intenção e início da ação de um NpcVisual; `observable` omitido = não mudou (o NPC que só andou).
## Devolve true se os sinais visíveis ou o alvo mudaram.
func _observe(npc: Dictionary, visual: Dictionary, previous: Variant = null) -> bool:
	var before: Dictionary = previous.get("obs", {}) if previous is Dictionary else {}
	var before_target: Dictionary = previous.get("target", {}) if previous is Dictionary else {}
	npc.obs = before
	if visual.get("observable") is Dictionary:
		npc.obs = visual[Ground.READY] if visual.has(Ground.READY) else Parse.observable(visual.observable)
	if previous is Dictionary and visual.get("actionStartedAtMs") == null:
		# AD-172: sem `actionStartedAtTick` o grupo (início, alvo, intenção) é o de antes
		npc.target = previous.get("target", {})
		npc.intent = int(previous.get("intent", -1))
		npc.intent_target = String(previous.get("intent_target", ""))
		npc.started = int(previous.get("started", -1))
	else: # grupo inteiro novo: ausência de alvo/intenção = nulo
		npc.target = Parse.target(visual.get("actionTarget"))
		npc.intent = int(visual.intent) if visual.get("intent") != null else -1
		npc.intent_target = String(visual.intentTarget) if visual.get("intentTarget") != null else ""
		npc.started = WorldTime.hours_of(visual, "actionStartedAtMs", -1)
	npc.aloft = visual.get("power") is Dictionary and visual.power.get("air") is Dictionary # #653: voa, salta ou balança (ADR-0073): não pisa no chão e está fora das regras de quem anda na rua
	var before_power: Dictionary = previous.get("power", {}) if previous is Dictionary else {}
	if visual.get("power") is Dictionary: # #692: o poder à vista; quem não porta poder não tem a chave
		npc["power"] = Parse.power(visual.power)
	else:
		npc.erase("power")
	npc.route = Parse.route(visual.get("route")) # AD-176: rota de quem viaja (ausente = não viaja)
	# #597 (AD-406): chegada e saída com a fração da hora (o motor manda o ms da perna): no piso da hora, a ida de um minuto era
	# desenhada numa hora inteira e o boneco cruzava o resto da rota correndo na chegada de verdade
	npc.arrival = WorldTime.hours_f(visual.get("routeArrivalAtMs"), -1.0) if not npc.route.is_empty() else -1.0
	# AD-185: saída explícita da viagem e os índices da rota que passam por cima (escada, laje, telhado)
	npc.departed = WorldTime.hours_f(visual.get("routeDepartedAtMs"), -1.0) if not npc.route.is_empty() else -1.0
	npc.route_over = Parse.route_over(visual.get("routeOver"), npc.route.size())
	npc.post_route = Parse.post_route(visual.get("postRoute")) # #653: da entrada do trabalho ao posto
	if npc.obs.has("name") and String(npc.obs.name) != "":
		names[int(npc.id)] = String(npc.obs.name)
		Lang.person(npc.obs.name) # #1373
	return npc.obs != before or npc.target != before_target or npc.get("power", {}) != before_power

func _load_interior(payload: Dictionary) -> void:
	var layout: Dictionary = payload.layout
	interior = {
		"building": id_of(payload.id), "city": id_of(payload.city), "floors": int(layout.floors),
		"layout": layout.floorLayouts, "occupants": payload.occupants,
		"objects": payload.get("objects"), ## catálogo + mobília do servidor (ADR-0034); null = cai no assets.json
		"rooms": payload.get("rooms"), ## #226: cômodos, paredes e portas de dentro por andar (o motor diz); null = mundo sem cômodos
		"elevator": payload.get("elevator"), ## #1369: a caixa da escada é um elevador (o motor diz)
		"inUse": payload.get("inUse", []) if payload.get("inUse") is Array else [], ## #306: as peças em uso agora (índice e uso); vazio = nada em uso
	}


func _npc(id: int, cell: Vector2i, action: Variant, city_id: String, look: Dictionary = {}, relocation: Variant = null) -> Dictionary:
	return {"id": id, "cell": cell, "action": NO_ACTION if action == null else int(action), "city": city_id, "look": look,
		"relocation": cell_of(relocation) if relocation is Dictionary else null, "obs": {}, "target": {}, "intent": -1,
		"intent_target": "", "started": -1, "route": [], "arrival": -1.0, "departed": -1.0, "route_over": []}


## Genes de aparência do motor ({skinTone,...}) no formato do cliente; vazio quando o mundo não os tem.
static func look_of(appearance: Variant) -> Dictionary:
	if not appearance is Dictionary:
		return {}
	var look := {"skin_tone": int(appearance.skinTone), "hair_tone": int(appearance.hairTone),
		"hair_curl": int(appearance.hairCurl), "build": int(appearance.build)}
	# AD-197t: olhos, rosto e traje só existem em quem o jogador montou no criador (o motor omite nos demais)
	for pair in [["eyeTone", "eye_tone"], ["faceShape", "face_shape"], ["outfit", "outfit"]]:
		if appearance.get(pair[0]) != null:
			look[pair[1]] = int(appearance[pair[0]])
	return look


static func read_building(id: int, marker: Dictionary) -> Dictionary:
	var footprint: Array = []
	for entry in marker.get("groundFootprint", []) if marker.get("groundFootprint") != null else []:
		footprint.append({"cell": cell_of(entry.cell), "material": int(entry.material)})
	return _building_of(id, marker, footprint)


## #226: a parede é aresta: `walls` (trechos {a, b, material}) e `doors` (a abertura) do térreo, em células locais.
static func segments(raw: Variant) -> Array:
	var out: Array = []
	for entry in raw if raw is Array else []:
		out.append({"a": cell_of(entry.a), "b": cell_of(entry.b), "material": int(entry.material)})
	return out


static func _building_of(id: int, marker: Dictionary, footprint: Array) -> Dictionary:
	return {
		"id": id, "type": Parse._i(marker, "buildingTypeId", -1), "cell": cell_of(marker.get("location")),
		"orientation": Parse._i(marker, "orientation", 0), "floors": Parse._i(marker, "floors", 1),
		"footprint": footprint, "value": Parse._i(marker, "value", 0), "lodging": marker.get("lodging"),
		"walls": segments(marker.get("groundWalls")), "doors": segments(marker.get("groundDoors")), ## #226: paredes de fora nas arestas e a abertura da porta
		"damage_pm": Parse._i(marker, "damagePm", 0), ## #692: quanto da estrutura está destruído, em milésimos (só o prédio ferido o traz)
		"lot": Ground.lot(marker.get("lot")), ## AD-173: quintal, caminho da porta e rua da frente; {} = sem lote
		"founder": Parse._i(marker, "houseOfFounderId", -1), ## #195: a casa de quem fundou a cidade (id da pessoa); -1 = outra
		"work": _work_view(marker.get("work")), ## AD-184/193: canteiro (obra em curso no lote); {} = prédio pronto
	}


## `BuildingVisual.work` (id, tipo, fração, parada, turma, ajudantes, oferta): o prédio ainda não existe, é obra.
static func _work_view(raw: Variant) -> Dictionary:
	if not raw is Dictionary or raw.get("id") == null:
		return {}
	return {"id": int(raw.id), "kind": String(raw.get("kind", "")), "progress": clampf(float(raw.get("progress", 0.0)), 0.0, 1.0),
		"stalled": bool(raw.get("stalled", false)), "building_id": -1, "halt": "", "materials": [], "haul_left": 0}


func apply_delta(envelope: Dictionary) -> void:
	burst.before(self, envelope.payload)
	var delta: Dictionary = envelope.payload
	if delta.has("entered"): # delta de interior
		_apply_interior_delta(delta)
		return
	ScopeDelta.apply_lying(self, delta) # #1188: antes de quem sai: o boneco de quem morreu passa a ser o corpo dele
	var upserted := {}
	# AD-172: id em `npcRemoved` e em `npcUpserts` no mesmo delta = recomeço; o que se sabia é descartado e o upsert vale inteiro
	var reset := {}
	for removed in delta.get("npcRemoved", []):
		reset[id_of(removed)] = true
	var started := Time.get_ticks_usec()
	for visual in delta.get("npcUpserts", []):
		var id: int = id_of(visual.id)
		var previous_known = null if reset.has(id) else npcs.get(id)
		# `location` sempre vem; se faltar (ou vier nula), fica a célula conhecida
		var cell: Vector2i = cell_of(visual.location) if visual.get("location") is Dictionary else (previous_known.cell if previous_known != null else Vector2i.ZERO)
		var action: int = NO_ACTION if visual.get("currentAction") == null else int(visual.currentAction)
		var previous = previous_known
		var from_cell: Vector2i = previous.cell if previous != null else cell
		var city_id: String = String(id_of(visual.city)) if visual.get("city") is Dictionary else (previous.city if previous != null else "")
		# AD-172 (delta enxuto): `city: null` = mesma cidade; `appearance` ausente = a anterior
		var look: Dictionary = look_of(visual.appearance) if visual.get("appearance") is Dictionary else (previous.look if previous != null else {})
		npcs[id] = _npc(id, cell, action, city_id, look, visual.get("relocationDestination"))
		var observed := _observe(npcs[id], visual, previous)
		upserted[id] = true
		burst.npc(self, id, from_cell, cell, action, observed)
	FrameCost.add("npc_upserts", started)
	# `moved` é a projeção de compatibilidade (só posição): vale para quem não veio inteiro em npcUpserts
	for entry in delta.get("moved", []):
		var id: int = id_of(entry.npcId)
		var known = npcs.get(id)
		if upserted.has(id) or known == null:
			continue
		var from_cell: Vector2i = known.cell
		if not entry.get("location") is Dictionary:
			continue
		known.cell = cell_of(entry.location)
		if known.cell != from_cell:
			burst.npc(self, id, from_cell, known.cell, int(known.action), false)
	for removed in delta.get("npcRemoved", []):
		var id: int = id_of(removed)
		if upserted.has(id):
			continue
		if npcs.erase(id):
			burst.forget_npc(id)
			npc_removed.emit(id)
	var changed_buildings: Array = []
	var work_only: Array = []
	var hurt_only: Array = []
	for upsert in delta.get("buildingUpserts", []):
		var id: int = id_of(upsert.id)
		var known = buildings.get(id)
		if kind == "City" and upsert.get("cityId") is Dictionary and String(id_of(upsert.cityId)) != String(city.get("id", "")):
			continue
		var fresh: Dictionary = upsert[Ground.READY] if upsert.has(Ground.READY) else read_building(id, upsert) # AD-170: o delta traz a planta completa (andares, planta, valor, hospedagem)
		if known != null and _same_but_work(known, fresh):
			known.work = fresh.work # AD-193: só a obra andou (fração, turma): a obra redesenha pelo `works_changed`
			work_only.append(int(fresh.work.id))
			continue
		if known != null and _same_but("damage_pm", known, fresh):
			known.damage_pm = fresh.damage_pm # #692: só a ferida mudou: ela se veste por cima, sem redesenhar a casa
			hurt_only.append(id)
			continue
		buildings[id] = fresh
		if buildings[id].footprint.is_empty() and known != null: # servidor antigo, só posição: vale o que o snapshot trouxe
			buildings[id].footprint = known.footprint
			buildings[id].walls = known.get("walls", [])
			buildings[id].doors = known.get("doors", [])
			buildings[id].floors = known.floors
			buildings[id].value = known.value
			buildings[id].lodging = known.lodging
			buildings[id].lot = known.get("lot", {})
		if buildings[id].footprint.is_empty():
			pending_footprints[id] = true # sem planta: canteiro até o próximo retrato (nenhuma leitura extra)
		else:
			pending_footprints.erase(id)
		changed_buildings.append(id)
	if not changed_buildings.is_empty():
		burst.tell(self, &"buildings_changed", changed_buildings)
	if not work_only.is_empty():
		burst.tell(self, &"works_changed", work_only)
	if not hurt_only.is_empty():
		burst.tell(self, &"building_states_changed", hurt_only)
	for removed in delta.get("buildingRemoved", []):
		var id: int = id_of(removed)
		if buildings.erase(id):
			pending_footprints.erase(id)
			building_removed.emit(id)
	var processes_touched := false
	var sent := {}
	for visual in delta.get("processUpserts", []):
		var process := Parse.process(visual)
		processes[process.id] = process
		sent[process.id] = true
		processes_touched = true
	for removed in delta.get("processRemoved", []):
		sent[int(id_of(removed))] = true
		processes_touched = processes.erase(int(id_of(removed))) or processes_touched
	var tick_now := WorldTime.hours_of(delta, "atMs", -1)
	if last_tick >= 0 and tick_now > last_tick:
		processes_touched = Parse.advance_processes(processes, tick_now - last_tick, sent) or processes_touched
	if tick_now >= 0:
		last_tick = tick_now
	if processes_touched:
		burst.tell(self, &"processes_changed")
	started = Time.get_ticks_usec()
	ScopeDelta.apply_observable(self, delta)
	FrameCost.add("observable", started)
	started = Time.get_ticks_usec()
	ScopeDelta.apply_roads(self, delta)
	FrameCost.add("roads", started)
	Works.apply_delta(self, delta)
	Wells.apply_delta(self, delta)
	Fairs.apply_delta(self, delta)
	Emergencies.apply_delta(self, delta)
	Cars.apply_delta(self, delta)
	if kind == "City" and not delta.get("indicators", []).is_empty() and city.has("indicators"):
		for update in delta.indicators:
			if update.get("key") != null and update.get("value") != null:
				city.indicators[String(update.key)] = float(update.value)
		burst.tell(self, &"indicators_changed")
	if not delta.get("events", []).is_empty():
		burst.flush(self) # o acontecimento aponta para gente e prédio que já têm de estar na cena
		events_arrived.emit(delta.events)
	if not _list(delta, "cityUpserts").is_empty() or not _list(delta, "cityRemoved").is_empty():
		for upsert in _list(delta, "cityUpserts"):
			var id: String = id_of(upsert.id)
			var known_density: Dictionary = cities[id].get("density", {}) if cities.has(id) else {}
			cities[id] = {
				"id": id, "name": Parse._s(upsert, "name"), "location": cell_of(upsert.get("location")),
				"population": Parse._i(upsert, "population", 0), "bounds": rect_of(upsert.bounds),
				"density": Parse.density(upsert.get("density")) if upsert.get("density") is Dictionary else known_density,
			}
			Lang.place(cities[id].name) # #1373
		for removed in _list(delta, "cityRemoved"):
			cities.erase(id_of(removed))
		burst.tell(self, &"cities_changed")


## O prédio que chegou é o mesmo de antes tirando a obra (o canteiro reenviado só porque a obra andou).
static func _same_but_work(known: Dictionary, fresh: Dictionary) -> bool:
	if known.get("work", {}).is_empty() or fresh.work.is_empty():
		return false
	return _same_but("work", known, fresh)


static func _same_but(what: String, known: Dictionary, fresh: Dictionary) -> bool:
	for key in fresh:
		if key != what and known.get(key) != fresh[key]:
			return false
	return true


## Delta de interior do servidor: `entered`, `moved` (célula OU ação mudou), `changedFloor` e `exited`.
## As três primeiras trazem o ocupante completo; `exited` traz só o id.
func _apply_interior_delta(delta: Dictionary) -> void:
	var occupants: Array = interior.get("occupants", [])
	var by_npc := {}
	for occupant in occupants:
		by_npc[int(id_of(occupant.npc))] = occupant
	for exited in delta.get("exited", []):
		by_npc.erase(int(id_of(exited)))
	for key in ["entered", "moved", "changedFloor"]:
		for occupant in delta.get(key, []):
			by_npc[int(id_of(occupant.npc))] = occupant
	interior["occupants"] = by_npc.values()
	if delta.get("lights") is Array: # #258: o conjunto de luzes ligadas, quando mudou
		interior["lights"] = delta.lights
	if delta.get("inUse") is Array: # #306: as peças em uso, quando o conjunto mudou (vazio = ninguém usa mais nada)
		interior["inUse"] = delta.inUse
	burst.tell(self, &"interior_changed")
