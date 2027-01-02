extends Node3D
## Mundo e cidade em 3D isométrico: coordena um renderizador por tipo de entidade (terreno, cidade, prédio, NPC,
## processo, lavoura, fauna, espólio/objeto, marcador de evento). Lê a WorldStore e reage aos sinais dela; nunca fala
## com o servidor. LOD em três níveis (ADR-0047 etapa 3): MUNDO (densidade das cidades, bandos e eventos), CIDADE
## (corpos, prédios, lavoura, animais, objetos) e PERTO (ferramenta, objeto em uso e rosto dos NPCs perto do centro).

const TerrainRenderer := preload("res://Scenes/render/terrain_renderer.gd")
const CityRenderer := preload("res://Scenes/render/city_renderer.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const ProcessRenderer := preload("res://Scenes/render/process_renderer.gd")
const EventMarkers := preload("res://Scenes/render/event_markers.gd")
const CropRenderer := preload("res://Scenes/render/crop_renderer.gd")
const FaunaRenderer := preload("res://Scenes/render/fauna_renderer.gd")
const MineRenderer := preload("res://Scenes/render/mine_renderer.gd")
const ItemRenderer := preload("res://Scenes/render/item_renderer.gd")
const WellRenderer := preload("res://Scenes/render/well_renderer.gd")
const GroundMarks := preload("res://Scenes/render/ground_marks.gd")
const FireRenderer := preload("res://Scenes/render/fire_renderer.gd")
const GroundRenderer := preload("res://Scenes/render/ground_renderer.gd")
const RouteLine := preload("res://Scenes/render/route_line.gd")
const BuildingLabels := preload("res://Scenes/render/building_labels.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const WeatherRenderer := preload("res://Scenes/render/weather_renderer.gd")
const GroundLife := preload("res://Scenes/render/ground_life.gd")
const AirLight := preload("res://Scenes/render/air_light.gd")
const DawnMist := preload("res://Scenes/render/dawn_mist.gd")
const WeatherLook := preload("res://Scenes/render/weather_look.gd")
const MaterialDetail := preload("res://Scenes/render/material_detail.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const Grid := preload("res://Scenes/grid.gd")
const Works := preload("res://Store/work_book.gd")
const FairStalls := preload("res://Scenes/render/fair_stalls.gd")
const CarLayer := preload("res://Scenes/render/car_layer.gd")

signal weather_changed(weather: Dictionary) ## tempo sob a câmera mudou (o app atualiza o sol e o indicador)

const TERRAIN_COLORS := TerrainRenderer.TERRAIN_COLORS
const STEP_SECONDS := NpcRenderer.STEP_SECONDS

var store
var labels
var terrain: TerrainRenderer
var cities: CityRenderer
var buildings: BuildingRenderer
var npcs: NpcRenderer
var processes: ProcessRenderer
var events: EventMarkers
var crops: CropRenderer
var fauna: FaunaRenderer
var mines ## MineRenderer (#308)
var items: ItemRenderer
var wells: WellRenderer ## poços e chafarizes (#194)
var fairs: FairStalls ## #788
var cars: CarLayer ## #296
var ground: GroundRenderer ## ruas e lotes que o motor expõe (AD-177)
var building_labels: BuildingLabels ## função/nome dos prédios, só de perto
var route_line: RouteLine ## rota restante de quem está selecionado ou sendo seguido (AD-181)
var followed_npc := -1 ## o app informa: pessoa seguida (F) — a rota dela também aparece
var registry ## EntityRegistry (nomes dos tipos de prédio para os rótulos)
var zoom_size := 20.0 ## o app informa: rótulos só aparecem perto
var _ground_dirty := false
var ground_life: GroundLife ## #1320: capim, pegada, folha ao vento
var air_light: AirLight ## #1320: a luz que se vê no ar
var mist: DawnMist ## #926: a névoa baixa do amanhecer e do anoitecer
var marks: GroundMarks ## #1369: o gelo e a queimadura de um poder no chão
var fires: FireRenderer ## #210: chamas, fumaça e fuligem do incêndio que o motor diz
var weather: WeatherRenderer ## chuva, neve e granizo do tempo do motor (AD-180)
var snow: GPUParticles3D:
	get:
		return weather.snow
var _ground_signature := ""
var _weather_poll := 0.0
var lod := "city" ## "world" | "city" | "near" (o app calcula pelo zoom e pelo escopo)
const NEAR_ZOOM := 7.5 ## abaixo deste tamanho de zoom, os NPCs perto do centro mostram ferramenta, objeto e rosto

var view_center := Vector3(15, 0, 15) ## o app informa o ponto de vista
var view_radius := 40.0 ## raio (em células) dentro do qual NPCs animam por inteiro
var bubble_zoom := false ## mapa-múndi muito afastado: NPCs viram bolhas
var far_zoom := false ## câmera longe: NPCs em versão simples

var npc_nodes: Dictionary:
	get:
		return npcs.nodes
var city_nodes: Dictionary:
	get:
		return cities.nodes
var building_nodes: Dictionary:
	get:
		return buildings.nodes
var terrain_root: Node3D:
	get:
		return terrain.terrain_root
var window_material: StandardMaterial3D:
	get:
		return buildings.window_material
var lamp_material: StandardMaterial3D:
	get:
		return buildings.lamp_material


## `staged`: nasce vazio e o jogo chama `build_next()` um por quadro (#561: as camadas juntas eram 35–110 ms num quadro só da tela de
## entrada; cada uma compila o seu material). Sem ele (testes, ferramentas), tudo já no construtor.
func _init(staged := false) -> void:
	if not staged:
		while build_next():
			pass


## Monta a próxima camada; false quando não falta nenhuma.
func build_next() -> bool:
	match _built:
		0:
			terrain = TerrainRenderer.new()
			terrain.name = "TerrainRenderer"
			add_child(terrain)
			ground = GroundRenderer.new()
			ground.name = "GroundRenderer"
			ground.under_water = terrain.under_water
			add_child(preload("res://Scenes/render/bridges.gd").new()) # #1369
			terrain.attached.connect(_on_terrain)
			add_child(ground)
			ground.add_child(preload("res://Scenes/render/avenue_layer.gd").new()) # #1369: asfalto, faixa, calçada, placa e semáforo
		1:
			building_labels = BuildingLabels.new()
			building_labels.name = "BuildingLabels"
			add_child(building_labels)
			cities = CityRenderer.new()
			cities.name = "CityRenderer"
			add_child(cities)
		2:
			buildings = BuildingRenderer.new()
			buildings.name = "BuildingRenderer"
			add_child(buildings)
			npcs = NpcRenderer.new()
			npcs.name = "NpcRenderer"
			npcs.ground_probe = ground_at # #611: os pés no chão desenhado, onde ele não é plano (o leito e a margem do rio)
			npcs.ground_zone = terrain.relief
			npcs.posts = buildings.posts # #636: quem anda ou é espalhado numa célula cheia não atravessa o poste de lampião
			npcs.nature = terrain.solid_near # #1188: a carga não pousa dentro do tronco nem da pedra
			npcs.room.water = terrain.under_water # #653: ninguém se desvia para dentro do rio
			add_child(npcs)
		3:
			processes = ProcessRenderer.new()
			processes.name = "ProcessRenderer"
			add_child(processes)
			events = EventMarkers.new()
			events.name = "EventMarkers"
			add_child(events)
			crops = CropRenderer.new()
			crops.name = "CropRenderer"
			add_child(crops)
			fauna = FaunaRenderer.new()
			fauna.name = "FaunaRenderer"
			fauna.ground_at = ground_at
			fauna.blocked = func(cell: Vector2i) -> bool: return _house_cells().has(cell) # #1427
			fauna.roof_at = _roof_at
			add_child(fauna)
		4:
			items = ItemRenderer.new()
			items.name = "ItemRenderer"
			items.ground_at = ground_at
			add_child(items)
			mines = MineRenderer.new() # #308: as bocas de gruta e de mina na encosta
			add_child(mines)
			wells = WellRenderer.new()
			wells.name = "WellRenderer"
			add_child(wells)
			fairs = FairStalls.new() # #788
			fairs.name = "FairStalls"
			fairs.posts = buildings.posts
			add_child(fairs)
			cars = CarLayer.new() # #296
			cars.name = "CarLayer"
			cars.people = npcs.nodes
			cars.indoors = func(at: Vector3) -> bool: return _house_cells().has(Grid.to_cell(at)) # #1418
			add_child(cars)
			route_line = RouteLine.new()
			route_line.name = "RouteLineRenderer"
			add_child(route_line)
			mist = DawnMist.new()
			terrain.land_drawn.connect(mist.set_land)
			add_child(mist)
			fires = FireRenderer.new()
			fires.name = "FireRenderer"
			add_child(fires)
			marks = GroundMarks.new()
			add_child(marks)
			air_light = AirLight.new()
			add_child(air_light)
			ground_life = GroundLife.new()
			ground_life.world = self
			add_child(ground_life)
			weather = WeatherRenderer.new()
			weather.name = "Weather"
			add_child(weather)
		_:
			return false
	_built += 1
	return true


var _built := 0

func bind(p_store, p_labels) -> void:
	store = p_store
	labels = p_labels
	npcs.store = store
	npcs.labels = labels
	processes.store = store
	crops.store = store
	fauna.store = store
	items.store = store
	wells.store = store
	fires.store = store
	marks.store = store
	ground.store = store
	store.roads_changed.connect(_mark_ground)
	store.building_removed.connect(_on_building_gone)
	npcs.building_point = building_center
	ground.edges_changed.connect(npcs.use_edges.bind(ground)) # #673: a ferramenta de quem trabalha não atravessa cerca nem parede; #653: nem quem desvia de alguém
	route_line.target_of = npcs.goal_point
	store.reloaded.connect(_on_reloaded)
	store.npc_observed.connect(npcs.apply_observable)
	store.building_states_changed.connect(_on_building_states)
	store.crops_changed.connect(_rebuild_crops)
	store.fauna_changed.connect(_rebuild_fauna)
	store.items_changed.connect(_rebuild_items)
	store.wells_changed.connect(_refresh_wells)
	fires.building_nodes = func(id: int): return buildings.nodes.get(id) # #869: as janelas de onde sai o clarão
	fires.veil_at = buildings.opacity_at # #1338: o fogo da casa que esmaece esmaece com ela
	buildings.veiled.connect(fires.veil)
	store.fairs_changed.connect(_rebuild_fairs)
	store.cars_changed.connect(_rebuild_cars)
	store.fires_changed.connect(fires.rebuild)
	store.marks_changed.connect(marks.rebuild)
	store.climate_changed.connect(_apply_climate)
	store.npc_changed.connect(npcs.on_changed)
	store.npc_removed.connect(npcs.on_removed)
	store.lying_changed.connect(npcs.sync_lying)
	store.cities_changed.connect(func(): # #536: o retrato do mundo já refez as cidades no redesenho; só o que mudou de lá para cá
		if not staging and _layer_changed("cities", [store.kind, store.cities]): # na troca de escopo, a etapa das cidades refaz
			_rebuild_cities())
	store.buildings_changed.connect(_on_buildings_changed)
	store.building_removed.connect(buildings.remove)
	buildings.all_drawn.connect(func(): # #695
		if building_labels.labels.size() != buildings.nodes.size():
			_relabel()
		else:
			building_labels.settle(buildings.nodes))
	store.works_changed.connect(_on_works_changed)
	buildings.work_of = func(id: int) -> Dictionary: return Works.of_building(store, id)
	store.processes_changed.connect(_rebuild_processes)


## #249: snapshot novo (troca de escopo, volta de outra cidade, reenvio do canal no abrir): aplica a DIFERENÇA, não refaz tudo. Cada
## camada guarda a assinatura do que está desenhado; igual = fica como está (mesma instância, sem quadro caro); o que mudou refaz só
## aquilo. O terreno e os rios são os mesmos entre escopos (`terrain_rev`); prédio e boneco comparam um a um.
var _layer_signatures: Dictionary = {}


## true quando `value` (o que a camada vai desenhar) difere do último desenhado; guarda a assinatura nova.
## `fresh`: a troca de escopo redesenha a camada de qualquer jeito: sem a assinatura (o hash fundo das ruas e prédios da metrópole custava
## 30–40 ms no quadro), que fica "desconhecida" até o próximo retrato do mesmo escopo (#536).
func _layer_changed(layer: String, value: Variant, fresh := false) -> bool:
	if fresh:
		_layer_signatures[layer] = null
		return true
	var signature: int = hash(value)
	if _layer_signatures.get(layer, -1) == signature:
		return false
	_layer_signatures[layer] = signature
	return true


func _on_reloaded(kind: String) -> void:
	if kind == "Interior":
		return
	var city_id: String = String(store.city.get("id", "")) if kind == "City" else ""
	var scope_key := "%s|%s" % [kind, city_id]
	var scope_changed: bool = scope_key != _drawn_scope
	_drawn_scope = scope_key
	var bounds := _scope_bounds()
	_reload_generation += 1
	_houses = store.house_cells if not store.house_cells.is_empty() else null
	var generation := _reload_generation
	# #536: trocar de escopo (mundo ↔ cidade) redesenha quase tudo: cada camada vai num quadro (antes, tudo num só: 250–600 ms parados).
	# Um retrato novo chegando no meio abandona o resto deste: o dele refaz o que mudou. Nos testes (fatias sem limite), tudo junto.
	var staged: bool = scope_changed and not FrameCost.unbounded_slices and is_inside_tree()
	staging = staged
	if scope_changed:
		events.clear()
	var started := Time.get_ticks_usec()
	terrain.rebuild(store) # termina sozinho se o terreno é o mesmo
	FrameCost.add("reload.terrain", started)
	if staged and not await _next_stage(generation): # o quadro do retrato já tem a adoção do Store: as cidades vão no seguinte
		return
	started = Time.get_ticks_usec()
	if _layer_changed("cities", [kind, store.cities], scope_changed):
		_rebuild_cities()
	FrameCost.add("reload.cities", started)
	if staged and not await _next_stage(generation):
		return
	started = Time.get_ticks_usec()
	buildings.rebuild(store, view_center if buildings.focus == Vector2.INF or not store.keeps_behind else Vector3(buildings.focus.x, 0, buildings.focus.y)) # diferença por prédio (o que falta entra por fatias, do mais perto)
	FrameCost.add("reload.buildings", started)
	if staged and not await _next_stage(generation):
		return
	started = Time.get_ticks_usec()
	npcs.sync(view_center)
	FrameCost.add("reload.npcs", started)
	if staged and not await _next_stage(generation):
		return
	started = Time.get_ticks_usec()
	if _layer_changed("crops", [scope_key, store.crops, bounds], scope_changed):
		_rebuild_crops()
	if _layer_changed("processes", [scope_key, store.processes, store.crops, bounds], scope_changed):
		_rebuild_processes()
	if _layer_changed("fauna", [scope_key, store.animals, store.fauna_groups, bounds], scope_changed):
		_rebuild_fauna()
	if _layer_changed("items", [scope_key, store.leavings, store.objects, bounds], scope_changed):
		_rebuild_items()
	FrameCost.add("reload.layers", started)
	if staged and not await _next_stage(generation):
		return
	started = Time.get_ticks_usec()
	_refresh_wells()
	if _layer_changed("fairs", [scope_key, store.fairs], scope_changed):
		_rebuild_fairs()
	if _layer_changed("cars", [scope_key, store.cars], scope_changed):
		_rebuild_cars()
	FrameCost.add("reload.layers", started)
	started = Time.get_ticks_usec()
	fires.rebuild()
	marks.rebuild()
	_apply_climate()
	FrameCost.add("reload.climate", started)
	if staged and not await _next_stage(generation):
		return
	_ground_dirty = false # antes de separar as ruas: a que mudar enquanto isso avisa de novo, e o quadro seguinte a desenha
	if staged:
		await ground.prepare()
		if generation != _reload_generation or not is_inside_tree():
			return
	started = Time.get_ticks_usec()
	if _layer_changed("ground", [scope_key, store.ground_hash], scope_changed):
		ground.rebuild()
		_fit_shore()
	FrameCost.add("reload.ground", started)
	if staged and not await _next_stage(generation):
		return
	started = Time.get_ticks_usec()
	_relabel()
	FrameCost.add("reload.labels", started)
	staging = false


## #308: as alturas do chão mudaram com o mundo aberto: o terreno monta de novo em segundo plano e o que pousa nele é reassentado.
func relief_changed() -> void:
	terrain.rebuild(store)
	buildings.settle(store)
	buildings.posts.lamps_moved = true # a luz do lampião acompanha o chão
	_rebuild_crops()
	_rebuild_fauna()
	_rebuild_items()
	_rebuild_fairs()
	_rebuild_cars()
	mines.redraw()
	fires.relift()
	marks.rebuild()
	wells.rebuild() # #194: a assinatura do desenho não olha a altura
	npcs.reseat()
	cities.relift(store)
	_mark_ground()


var _drawn_scope := ""
var _reload_generation := 0
var staging := false ## #536: ainda desenhando as camadas de uma troca de escopo, quadro a quadro (testável)


## Espera o próximo quadro; false se outro retrato chegou enquanto isso (este redesenho para: o novo manda).
func _next_stage(generation: int) -> bool:
	await get_tree().process_frame
	return generation == _reload_generation and is_inside_tree()


## #589: a altura do chão desenhado no ponto onde ele não é plano (o leito e a margem do rio); NAN no resto (o plano da rota do motor).
## Rua, lote e prédio ficam sempre no plano: a quina de margem que toca um deles sobe até ele (#611, `_fit_shore`). É o chão do detector
## (`clipwatch`) e a sonda dos bonecos (`npcs.ground_probe`).
func ground_at(point: Vector3) -> float:
	return terrain.height_at(point)


## #1361: o ponto está sobre o rio ou o lago desenhado?
func over_water(point: Vector3) -> bool:
	return terrain.under_water(Grid.to_cell(point))


## #611: o terreno monta em segundo plano: quando entra, a trilha que cruza a água dele some sob ela e a margem se acerta às ruas.
func _on_terrain() -> void:
	if ground.crosses_water():
		_mark_ground()
	_fit_shore()
	_reground()
	if store != null and items != null and not (store.leavings.is_empty() and store.objects.is_empty()):
		_rebuild_items()
	if store != null and fauna != null and not (store.animals.is_empty() and store.fauna_groups.is_empty()):
		_rebuild_fauna()


var _houses = null ## #611: célula -> prédio (para a margem e a névoa); null = mudaram, refaz na próxima


## #1427: a natureza que o motor descreve (`nature` de `GET /world/info`).
func use_nature(nature: Dictionary) -> void:
	fauna.use_nature(nature.get("animals", []))
	ground_life.flora.use(nature.get("plants", []))


func _house_cells() -> Dictionary:
	if _houses == null:
		_houses = {}
		for building in store.seen_buildings().values():
			for entry in building.footprint:
				_houses[building.cell + entry.cell] = int(building.id)
	return _houses


## #1427: a altura do telhado sobre a célula, para a ave passar por cima; sem prédio, -INF.
func _roof_at(cell: Vector2i) -> float:
	var id = _house_cells().get(cell)
	if id == null:
		return -INF
	var node = buildings.nodes.get(id)
	var box: AABB = node.get_meta("box", AABB()) if node != null and is_instance_valid(node) else AABB()
	return box.end.y if box.size.y > 0.0 else Grid.lift_of(cell) + Grid.units(6.0) # ainda não está de pé no desenho


## #926: a caixa do prédio em volta do ponto (o olho de quem está dentro de casa); vazia na rua.
func house_box_at(point: Vector3) -> AABB:
	var node = buildings.nodes.get(_house_cells().get(Grid.to_cell(point), -1))
	var box: AABB = node.get_meta("box", AABB()) if node != null and is_instance_valid(node) else AABB()
	return box if box.has_point(point) else AABB()


## #611: a margem se acerta ao que é construído na beira dela (as ruas, os lotes e os prédios de agora).
func _fit_shore() -> void:
	if store == null or terrain.quoin_count() == 0:
		return
	var houses := _house_cells()
	terrain.fit_shore(func(cell: Vector2i) -> bool: return ground.drawn_roads.has(cell) or ground.lot_cells.has(cell) or houses.has(cell))
	_reground()


## #611: o chão mudou sob quem está parado com o mundo em pausa: cada um o acha de novo no próximo quadro.
func _reground() -> void:
	if npcs != null:
		for actor in npcs.nodes.values():
			actor._frozen_at = Vector3.INF


func _rebuild_cities() -> void:
	cities.labels = labels
	cities.rebuild(store)


func _scope_bounds() -> Rect2i:
	return store.city.get("bounds", Rect2i()) if store.kind == "City" else Rect2i()


## #956: na cidade o motor manda só o que está no limite dela ou perto do corpo do jogador: o filtro vai até esse alcance.
func _reach_bounds() -> Rect2i:
	var bounds := _scope_bounds()
	return bounds.grow(store.body_reach) if bounds.size != Vector2i.ZERO else bounds


func _rebuild_crops() -> void:
	crops.bounds_filter = _reach_bounds()
	crops.rebuild()
	_rebuild_processes() # trabalho na lavoura desenhada vira barra


func _rebuild_fauna() -> void:
	fauna.bounds_filter = Rect2i() # #1427: o motor já manda só os bichos em volta da cidade, mais longe que a borda dela
	fauna.rebuild()


func _rebuild_items() -> void:
	items.bounds_filter = _reach_bounds()
	items.rebuild()


## Poço novo, secando, gasto ou em obra (#194): o desenho compara o que mostra e só refaz se mudou.
func _refresh_wells() -> void:
	wells.bounds_filter = _scope_bounds()
	wells.refresh()


## #788: as barracas da feira que abriu, fechou ou esgotou (só no escopo Cidade).
func _rebuild_fairs() -> void:
	fairs.rebuild(store.fairs if store.kind == "City" else {})


## #296: um carro saiu, voltou ou entrou na cena (só no escopo Cidade).
func _rebuild_cars() -> void:
	cars.rebuild(store.cars if store.kind == "City" else {}, npcs.clock.tick)


## Estado novo de prédio: só redesenha os que mudaram de aparência (função, placa, fechado).
func _on_building_states(ids: Array) -> void:
	if store.kind != "City" and store.near_buildings.is_empty():
		return
	for id in ids:
		if store.buildings.has(id) or store.near_buildings.has(id) and buildings.nodes.has(id):
			buildings.restyle(store.plan_of(id), store.building_states.get(id, {}))
	fires.scorch(ids)
	_relabel()


## Chão (rua ou lote) mudou: redesenha uma vez no próximo quadro, por mais deltas que cheguem juntos.
func _mark_ground() -> void:
	_ground_dirty = true


func _on_building_gone(_id: int) -> void:
	_houses = null
	_mark_ground()
	_relabel()


func _relabel() -> void:
	building_labels.rebuild(store, registry, buildings.nodes)


## Estação e tempo: paleta do chão e das copas, chão das ruas e o que cai do céu, tudo como o motor diz.
func _apply_climate() -> void:
	terrain.apply_season(store.climate)
	var signature := TerrainRenderer.season_signature(store.climate)
	if signature != _ground_signature: # rua, caminho e quintal só redesenham quando o chão do tempo muda (não a cada hora)
		_ground_signature = signature
		_mark_ground()
	_set_weather(store.weather_at(Vector2i(int(view_center.x), int(view_center.z))))


## #1466: o tempo corrido: janelas e chaminés paradas e a rua na cor da estação, como o resto do chão (`Store/time_lapse.gd`).
func set_steady(on: bool) -> void:
	if ground.steady == on:
		return
	ground.steady = on
	buildings.set_steady(on, store.building_states)
	_mark_ground()


## #1320: o molhado e a neve são deste mundo: o título e o mundo seguinte começam secos.
func _exit_tree() -> void:
	MaterialDetail.weather(0.0, 0.0)


func _set_weather(here: Dictionary) -> void:
	weather.apply(here)
	fires.apply_wind(here)
	MaterialDetail.weather(MaterialDetail.wetness(here), Season.snow_cover(store.climate) if store != null else 0.0) # #1320
	weather_changed.emit(here)


func _rebuild_npcs() -> void:
	npcs.rebuild()


func _rebuild_processes() -> void:
	var started := Time.get_ticks_usec()
	processes.bounds_filter = store.city.get("bounds", Rect2i()) if store.kind == "City" else Rect2i()
	processes.power_filter = _reach_bounds()
	processes.rebuild()
	FrameCost.add("processes", started) # AD-189: diagnóstico do bench


func _on_buildings_changed(ids: Array) -> void:
	for id in ids if _houses != null else []: # #1616: só as que mudaram: todas de novo custavam 80 ms
		for entry in store.plan_of(id).get("footprint", []):
			_houses[store.plan_of(id).cell + entry.cell] = int(id)
	if store.kind != "City" and store.near_buildings.is_empty():
		return
	for id in ids:
		if store.buildings.has(id) or store.near_buildings.has(id):
			buildings.redraw(store.plan_of(id), store.building_states.get(id, {}))
	_mark_ground()
	_relabel()


## #1616: chegaram os prédios de uma cidade a caminho: entram na fila, pela distância e pelo rumo, e os quintais deles com o chão.
func took_ahead() -> void:
	_houses = null
	buildings.rebuild(store, Vector3(buildings.focus.x, 0, buildings.focus.y) if buildings.focus != Vector2.INF else view_center)
	_mark_ground()


## AD-193: a obra andou, parou ou acabou: o canteiro dela redesenha só se a forma mudou (décimo feito, material no lote).
func _on_works_changed(ids: Array) -> void:
	if store.kind != "City":
		return
	_refresh_wells()
	var missing := {}
	for id in ids:
		var work = store.works.get(int(id))
		var building_id := int(work.building_id) if work != null else -1
		if store.buildings.has(building_id):
			buildings.rework(store.buildings[building_id], store.building_states.get(building_id, {}))
		else:
			missing[int(id)] = true # a obra saiu (ou o servidor não diz o canteiro): o prédio que a tinha
	if missing.is_empty():
		return
	for building_id in store.buildings:
		if missing.has(int(store.buildings[building_id].get("work", {}).get("id", -1))):
			buildings.rework(store.buildings[building_id], store.building_states.get(building_id, {}))


func _on_npc_removed(id: int) -> void:
	npcs.on_removed(id)


## Usado pelos testes e pela vista de prédio: mesmo desenho do renderizador.
func _make_building(info: Dictionary) -> Node3D:
	return buildings.make_building(info)


func highlight_npc(id: int) -> void:
	npcs.highlight(id)


func hover_npc(id: int) -> void:
	npcs.hover(id)


func apply_names() -> void:
	npcs.apply_names()


func city_at(point: Vector3) -> String:
	var cell := Grid.to_cell(point)
	for id in store.cities:
		if (store.cities[id].bounds as Rect2i).has_point(cell):
			return id
	return ""


## Centro de um prédio desenhado (para câmera, seguir e marcadores); Vector3.INF se não está na cena.
func building_center(id: int) -> Vector3:
	var info: Dictionary = store.plan_of(id) if store != null else {}
	if info.is_empty():
		return Vector3.INF
	var lo := Vector2i(1 << 20, 1 << 20)
	var hi := Vector2i(-(1 << 20), -(1 << 20))
	for entry in info.footprint:
		var cell: Vector2i = info.cell + entry.cell
		lo = Vector2i(mini(lo.x, cell.x), mini(lo.y, cell.y))
		hi = Vector2i(maxi(hi.x, cell.x), maxi(hi.y, cell.y))
	if info.footprint.is_empty():
		return Grid.to_world(info.cell) + Vector3(0.5, 0, 0.5)
	return Vector3((lo.x + hi.x + 1) / 2.0, Grid.lift_of(lo), (lo.y + hi.y + 1) / 2.0)


## Nível de LOD pelo escopo e pelo zoom: mundo, cidade ou perto.
## #228: no modo jogador (3ª/1ª pessoa) a câmera é de gente (o zoom da isométrica não vale): o detalhe do corpo vale ao redor do corpo.
static func lod_for(scope_kind: String, zoom_size: float, player_view: bool = false) -> String:
	if player_view or zoom_size <= NEAR_ZOOM:
		return "near" # bem perto, também no mapa-múndi (quem está no campo, fora das cidades)
	return "world" if scope_kind == "World" else "city"


func set_lod(level: String) -> void:
	lod = level
	npcs.detail_zoom = level == "near"
	if terrain.water_far != (level == "world"):
		terrain.set_far(level == "world") # #537: a fonte de 1,5 m some no mapa-múndi (de perto, também no mundo, ela aparece)


func _process(delta: float) -> void:
	var started := Time.get_ticks_usec()
	if store != null:
		cars.step(store.cars, npcs.clock.tick, delta) # antes das pessoas: quem dirige já está no banco ao posar
	npcs.advance(delta, view_center, view_radius, far_zoom, bubble_zoom)
	if store != null:
		cars.carry(delta) # #1369: o carro erguido vai no corpo de agora
	FrameCost.add("npcs", started)
	route_line.step(delta, [npcs.selected, followed_npc], npcs.nodes)
	started = Time.get_ticks_usec()
	if _ground_dirty and not staging: # #536: na troca de escopo a camada do chão é desenhada pela etapa dela (sem transição de tudo)
		_ground_dirty = false
		ground.rebuild(true) # rua por delta: nasce, muda e some em transição
		_fit_shore()
	ground.step(delta)
	FrameCost.add("ground", started)
	fauna.step(delta) # animais deslizam entre os deltas (AD-188)
	building_labels.set_zoom(zoom_size, lod != "world")
	if cities.visible:
		cities.set_zoom(zoom_size) # #537: o marco da cidade no mesmo tamanho de tela a qualquer zoom
	events.advance(delta)
	_weather_poll -= delta
	if _weather_poll <= 0.0 and store != null and store.kind == "World": # no mapa-múndi, o tempo é o da região sob a câmera
		_weather_poll = 0.5
		var here: Dictionary = store.weather_at(Vector2i(int(view_center.x), int(view_center.z)))
		if here != weather.weather:
			_set_weather(here)
	weather.follow(view_center, view_radius, WeatherLook.lod_ratio(lod, far_zoom, bubble_zoom))
