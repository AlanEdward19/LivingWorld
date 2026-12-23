extends RefCounted
## #689: o que o servidor diz do cosmos, lido uma vez e guardado. `fetch` recebe o caminho e devolve {status, body} (o transporte do
## jogo, ou o exemplo dos testes e dos passos). Sem a rota `/cosmos/universe`, `available` fica falso e a visão não existe: em silêncio.

signal changed(what: String)

const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const Textures := preload("res://Scenes/cosmos/cosmos_textures.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")
const Terrain := preload("res://Scenes/cosmos/cosmos_terrain.gd")
const NEIGHBOUR_LY := 70.0
const MIN_LUMINOSITY := 0.01 ## anãs mais fracas que isto não se veem nesta escala
const MAX_SYSTEMS_KEPT := 8
const EVENT_WINDOW_MS := 3.15576e10 ## um ano para cada lado
const RETRY_MS := 60000 ## rota ausente: só pergunta de novo depois disto

var fetch: Callable
var asked_ms := -RETRY_MS
var available := false
var loading := false
var universe := {}
var neighbours: Array = []
var neighbour_at := {} ## id -> posição em `neighbours`: são milhares, ninguém varre a lista por quadro
var systems := {} ## id -> sistema lido
var missing := {} ## id -> true: sistema que o servidor não tem
var events: Array = []
var universes: Array = []
var incursions: Array = []
var surfaces := {} ## corpo -> {land: Texture2D, relief: Texture2D, size, bytes}; no máximo Textures.MAX_PLANETS
var weathers := {} ## corpo -> {texture, storms}
var errors: Array[String] = []
var closed := false
var home_site: Variant = null ## (lat, lon) do mapa no planeta da casa, para o relevo sorteado: lá é terra firme
var busy := 0 ## leituras de `load_rest` em curso
var _recent: Array[String] = []
var _asked := {}
var _tasks: Array[int] = []
var _alias := {} ## id do universo aberto nas rotas do multiverso -> o do cosmos


func _init(p_fetch: Callable) -> void:
	fetch = p_fetch


## Vale perguntar agora? (já lido, em curso ou ausente há pouco: não)
func can_ask() -> bool:
	return not available and not loading and Time.get_ticks_msec() - asked_ms >= RETRY_MS


func _ask(path: String) -> Variant:
	var response: Dictionary = await fetch.call(path)
	return response.get("body") if int(response.get("status", 0)) == 200 else null


func _note(read) -> void:
	for e in read.errors:
		if not errors.has(e):
			errors.append(e)
			push_warning("cosmos: " + e)


## O essencial para abrir: o universo e o sistema da casa. O resto chega depois e entra sem travar.
func open() -> bool:
	if available:
		return true
	loading = true
	asked_ms = Time.get_ticks_msec()
	var raw: Variant = await _ask("/cosmos/universe")
	var read := Read.new()
	if raw != null and not closed:
		universe = read.universe(raw)
	_note(read)
	if not universe.is_empty():
		var home := await system(universe.system)
		available = not closed and not home.is_empty() and home.bodies.has(universe.body)
		if not home.is_empty() and not available and not closed:
			errors.append("/cosmos/universe.home: campo 'bodyId' não existe no sistema (%s)" % universe.body)
	loading = false
	return available


func load_rest(now_ms: float) -> void:
	for job in [_load_neighbours, _load_multiverse, _load_events.bind(now_ms), load_planet.bind(universe.body, now_ms)]:
		_count(job)


func _count(job: Callable) -> void:
	busy += 1
	await job.call()
	busy -= 1


func _load_neighbours() -> void:
	var reach := mini(universe.max_r, ceili(NEIGHBOUR_LY / universe.sector_ly))
	var raw: Variant = await _ask("/cosmos/systems?r=%d&minLuminosity=%s" % [reach, str(MIN_LUMINOSITY)]) # sem setor = em volta da casa
	if raw == null or closed:
		return
	var home: PackedFloat64Array = universe.home_ly
	var box: Array = [null, []]
	await _off_frame(func() -> void:
		var read := Read.new()
		var axes := Model.tilted()
		box[1] = read.systems(raw, home)
		for s in box[1]: # dos eixos da galáxia para os da eclíptica, em precisão dupla
			var p: PackedFloat64Array = s.pos
			s.pos = PackedFloat64Array([axes.x.x * p[0] + axes.y.x * p[1] + axes.z.x * p[2], axes.x.y * p[0] + axes.y.y * p[1] + axes.z.y * p[2], axes.x.z * p[0] + axes.y.z * p[1] + axes.z.z * p[2]])
		box[0] = read)
	if closed or box[0] == null:
		return
	neighbours = box[1]
	neighbour_at.clear()
	for i in neighbours.size():
		neighbour_at[neighbours[i].id] = i
	_note(box[0])
	changed.emit("neighbours")


## A estrela `id` da lista em volta da casa; vazio se não está nela.
func neighbour(id: String) -> Dictionary:
	return neighbours[neighbour_at[id]] if neighbour_at.has(id) else {}


func _load_multiverse() -> void:
	var raw: Variant = await _ask("/multiverse/universes")
	if raw == null or closed:
		return
	var read := Read.new()
	universes = read.universes(raw)
	# as rotas do multiverso dão outro nome ao universo aberto: aqui ele tem um só. Ramos têm o mesmo céu (`cosmosId`) que a origem: só com
	# um candidato o céu basta para dizer qual é o aberto
	var open_now := universes.filter(func(u: Dictionary) -> bool: return u.current)
	if open_now.is_empty():
		open_now = universes.filter(func(u: Dictionary) -> bool: return u.cosmos == universe.id)
	if open_now.size() == 1:
		_alias[open_now[0].id] = universe.id
	for u in universes:
		u.id = _alias.get(u.id, u.id)
		u.parent = _alias.get(u.parent, u.parent)
	_note(read)
	changed.emit("universes")
	raw = await _ask("/multiverse/incursions")
	if raw == null or closed:
		return
	read = Read.new()
	incursions = read.incursions(raw)
	for i in incursions:
		i.a = _alias.get(i.a, i.a)
		i.b = _alias.get(i.b, i.b)
	_note(read)
	changed.emit("incursions")


func _load_events(now_ms: float) -> void:
	var raw: Variant = await _ask("/cosmos/events?fromMs=%d&toMs=%d" % [int(now_ms - EVENT_WINDOW_MS), int(now_ms + EVENT_WINDOW_MS)])
	if raw == null or closed:
		return
	var read := Read.new()
	events = read.events(raw)
	_note(read)
	changed.emit("events")


func system(id: String) -> Dictionary:
	if systems.has(id):
		_recent.erase(id)
		_recent.append(id)
		return systems[id]
	var raw: Variant = await _ask("/cosmos/systems/" + id.uri_encode())
	if closed:
		return {}
	var read := Read.new()
	var out := read.system(raw) if raw != null else {}
	_note(read)
	if out.is_empty():
		missing[id] = true
		return {}
	systems[id] = out
	_recent.append(id)
	if _recent.size() > MAX_SYSTEMS_KEPT:
		for old in _recent:
			if old != universe.get("system", "") and old != id:
				systems.erase(old)
				_recent.erase(old)
				break
	changed.emit("system")
	return out


## Pede a superfície e o tempo de um corpo, uma vez; sem rota o corpo fica com o desenho por tipo.
func load_planet(body: String, now_ms: float) -> void:
	if _asked.has(body):
		return
	_asked[body] = true
	_count(_load_weather.bind(body, now_ms))
	var where := "/planet/%s/surface" % body
	var raw: Variant = await _ask("/planet/%s/surface" % body.uri_encode())
	var stand_in := _wet_body(body) if raw == null else {} # sem a rota, um mundo com água líquida tem o relevo da própria semente
	if closed or (raw == null and stand_in.is_empty()):
		return
	var box: Array = [null, null]
	await _off_frame(func() -> void:
		var read := Read.new()
		var grid: Dictionary = read.surface(raw, where) if raw != null else Terrain.surface(Terrain.seeds_of(body), stand_in.temp_k - 273.15, home_site if body == universe.body else null, Terrain.SEAS)
		box[0] = read
		box[1] = Textures.surface_images(grid) if not grid.is_empty() else {})
	if closed or box[1] == null:
		return
	_note(box[0])
	var images: Dictionary = box[1]
	if images.is_empty():
		return
	surfaces[body] = {"land": ImageTexture.create_from_image(images.land), "relief": ImageTexture.create_from_image(images.relief), "size": images.size, "drawn": raw == null,
		"bytes": images.land.get_data().size() + images.relief.get_data().size()}
	for old in surfaces.keys():
		if surfaces.size() > Textures.MAX_PLANETS and old != body and old != universe.body:
			drop_planet(old)
	changed.emit("surface")


## O corpo, se já lido e com água líquida possível; senão vazio.
func _wet_body(id: String) -> Dictionary:
	for system_id in systems:
		var b: Dictionary = systems[system_id].bodies.get(id, {})
		if not b.is_empty():
			return b if Terrain.wet(b) else {}
	return {}


func drop_planet(body: String) -> void:
	surfaces.erase(body)
	weathers.erase(body)
	_asked.erase(body)


func _load_weather(body: String, now_ms: float) -> void:
	var where := "/planet/%s/weather" % body
	var raw: Variant = await _ask("/planet/%s/weather?atMs=%d" % [body.uri_encode(), int(now_ms)])
	if closed or (raw == null and (weathers.has(body) or _wet_body(body).is_empty())):
		return
	var read := Read.new()
	var grid: Dictionary = read.weather(raw, where) if raw != null else Terrain.weather(Terrain.seeds_of(body).x)
	_note(read)
	if grid.is_empty():
		return
	weathers[body] = {"texture": ImageTexture.create_from_image(Textures.weather_image(grid)), "storms": grid.storms, "bytes": int(grid.w) * int(grid.h) * 4}
	changed.emit("weather")


## O tempo do planeta anda: relê sem apagar o que está na tela.
func refresh_weather(body: String, now_ms: float) -> void:
	if weathers.has(body):
		_load_weather(body, now_ms)


func _off_frame(job: Callable) -> void:
	var tree := Engine.get_main_loop() as SceneTree
	var task := WorkerThreadPool.add_task(job)
	_tasks.append(task)
	while _tasks.has(task) and not WorkerThreadPool.is_task_completed(task):
		await tree.process_frame
	if _tasks.has(task):
		_tasks.erase(task)
		WorkerThreadPool.wait_for_task_completion(task)


## Bytes de textura vivos por conta dos planetas.
func texture_bytes() -> int:
	var sum := 0
	for s in surfaces.values() + weathers.values():
		sum += int(s.bytes)
	return sum


## Solta as texturas (a vista fechou); o que é só dado fica, para reabrir na hora.
func release_textures() -> void:
	surfaces.clear()
	weathers.clear()
	_asked.clear()


func close() -> void:
	closed = true
	release_textures()
	for task in _tasks.duplicate():
		_tasks.erase(task)
		WorkerThreadPool.wait_for_task_completion(task)
