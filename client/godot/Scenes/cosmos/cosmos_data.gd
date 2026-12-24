extends RefCounted
## #689: o que o servidor diz do cosmos, lido uma vez e guardado. `fetch` recebe o caminho e devolve {status, body} (o transporte do
## jogo, ou o exemplo dos testes e dos passos). Sem a rota `/cosmos/universe`, `available` fica falso e a visão não existe: em silêncio.

signal changed(what: String)

const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const Textures := preload("res://Scenes/cosmos/cosmos_textures.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")
const Terrain := preload("res://Scenes/cosmos/cosmos_terrain.gd")
const Voyage := preload("res://Scenes/cosmos/cosmos_voyage.gd")
const NEIGHBOUR_LY := 70.0
const MIN_LUMINOSITY := 0.01 ## anãs mais fracas que isto não se veem nesta escala
const MAX_SYSTEMS_KEPT := 8
const EVENT_WINDOW_MS := 3.15576e10 ## um ano para cada lado
const EVENT_LAST_MS := 3.15576e15 ## o motor não aceita instante além do ano 100 mil
const RETRY_MS := 60000 ## rota que o servidor não tem: só pergunta de novo depois disto
const RETRY_SOON_MS := 5000 ## e a que só falhou (servidor ocupado, sem resposta)
const ABSENT := [400, 404, 410] ## respostas que perguntar de novo não muda; as outras são falha passageira
const TIMEOUT_MS := 20000
const HOME_ALIAS := "home" ## como as rotas do planeta também chamam o do mundo

var fetch: Callable
var stamp: Callable ## o tique do jogo agora
var read_tick := 0.0 ## o tique no momento em que o servidor disse `universe.time_ms`
var timeout_ms := TIMEOUT_MS
var asked_ms := -RETRY_MS
var refused := false ## a última pergunta de abertura teve resposta, e foi não
var available := false
var loading := false
var universe := {}
var neighbours: Array = []
var neighbour_at := {} ## id -> posição em `neighbours`: são milhares, ninguém varre a lista por quadro
var systems := {} ## id -> sistema lido
var missing := {} ## id -> true: sistema que o servidor não tem
var unreachable := {} ## id -> true: sistema que não veio agora; um novo clique pergunta de novo
var revision := 0 ## muda quando chega outra lista de universos ou de incursões
var events: Array = []
var universes: Array = []
var incursions: Array = []
var crafts: Array = [] ## #1181: as naves a caminho que quem olha pode ver (`cosmos_voyage.gd`)
var hazards: Array = [] ## [{id, name}]: o que quem administra pode causar
var give: Callable ## `give.call(caminho, corpo)`: manda uma ordem de administrador; vazia = quem joga não administra
var overseeing := false ## o painel de administrador está aberto: `crafts` diz tudo, e não só o que se vê daqui
var underway := 0 ## quantas naves vêm a caminho; só o servidor de quem administra diz
var overseen: Array = [] ## as viagens que quem administra tem à mão
var lights: Array = []
var _aloft := false ## havia nave no céu na última leitura
var surfaces := {} ## corpo -> {land: Texture2D, relief: Texture2D, size, bytes}; no máximo Textures.MAX_PLANETS
var weathers := {} ## corpo -> {texture, storms}
var errors: Array[String] = []
var closed := false
var home_site: Variant = null ## (lat, lon) do mapa no planeta da casa, para o relevo sorteado: lá é terra firme
var busy := 0 ## leituras de `load_rest` em curso
var _recent: Array[String] = []
var _showing := 0 ## muda a cada vista fechada: a leitura que chega depois não guarda textura para ninguém
var _asked := {}
var _tasks: Array[int] = []
var _gone := {} ## rota -> true: o servidor disse que não a tem
var _planet_name := {} ## corpo -> o nome que as rotas do planeta aceitaram
var _alias := {} ## id do universo aberto nas rotas do multiverso -> o do cosmos


func _init(p_fetch: Callable, p_stamp := func() -> float: return 0.0) -> void:
	fetch = p_fetch
	stamp = p_stamp


## Vale perguntar agora? (já lido, em curso ou ausente há pouco: não)
func can_ask() -> bool:
	return not available and not loading and Time.get_ticks_msec() - asked_ms >= (RETRY_MS if refused else RETRY_SOON_MS)


## {body, gone}: `gone` = o servidor respondeu que não há; sem corpo e sem `gone` = não respondeu (a tempo), e vale perguntar de novo.
func _ask(path: String) -> Dictionary:
	var box: Array = [null]
	_fill(box, path)
	var tree := Engine.get_main_loop() as SceneTree
	var limit := Time.get_ticks_msec() + timeout_ms
	while box[0] == null and not closed and Time.get_ticks_msec() < limit:
		await tree.process_frame
	var response: Dictionary = box[0] if box[0] is Dictionary else {}
	var status := int(response.get("status", 0))
	var body: Variant = response.get("body") if status == 200 else null
	return {"body": body, "gone": body == null and status in ABSENT}


func _fill(box: Array, path: String) -> void:
	box[0] = await fetch.call(path) if fetch.is_valid() else {}


## O corpo da resposta de uma rota que pode não existir: a que não existe é perguntada uma vez só.
func _route(path: String) -> Variant:
	var name := path.get_slice("?", 0)
	if _gone.has(name):
		return null
	var got := await _ask(path)
	if got.gone:
		_gone[name] = true
	return got.body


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
	var got := await _ask("/cosmos/universe")
	var raw: Variant = got.body
	refused = got.gone
	var read := Read.new()
	if raw != null and not closed:
		universe = read.universe(raw)
		read_tick = stamp.call() if stamp.is_valid() else 0.0
	_note(read)
	if not universe.is_empty():
		var home := await system(universe.system)
		available = not closed and not home.is_empty() and home.bodies.has(universe.body)
		if not home.is_empty() and not available and not closed:
			errors.append("/cosmos/universe.home: campo 'bodyId' não existe no sistema (%s)" % universe.body)
	loading = false
	return available


func load_rest(now_ms: float) -> void:
	for job in [_load_neighbours, _load_multiverse, _load_events.bind(now_ms), load_crafts, load_planet.bind(universe.body, now_ms)]:
		_count(job)


## Com a vista aberta o mundo anda: relê o tempo do corpo em foco, os acontecimentos, os universos e as incursões, e insiste no que falhou.
func refresh(body: String, now_ms: float) -> void:
	if busy > 0:
		return
	if neighbours.is_empty():
		_count(_load_neighbours)
	_count(_load_multiverse)
	_count(_load_events.bind(now_ms))
	_count(load_crafts)
	if not _asked.has(universe.body):
		_count(load_planet.bind(universe.body, now_ms))
	if body != universe.body and body != "" and not _asked.has(body):
		_count(load_planet.bind(body, now_ms))
	elif weathers.has(body):
		_count(_load_weather.bind(body, now_ms))


func _count(job: Callable) -> void:
	busy += 1
	await job.call()
	busy -= 1


func _load_neighbours() -> void:
	var reach := mini(universe.max_r, ceili(NEIGHBOUR_LY / universe.sector_ly))
	var raw: Variant = await _route("/cosmos/systems?r=%d&minLuminosity=%s" % [reach, str(MIN_LUMINOSITY)]) # sem setor = em volta da casa
	if raw == null or closed:
		return
	var home: PackedFloat64Array = universe.home_ly
	var axes := Model.tilted()
	var box: Array = [null, []]
	await _off_frame(func() -> void:
		var read := Read.new()
		box[1] = read.systems(raw, home)
		for s in box[1]:
			s.pos = _to_ecliptic(s.pos, axes)
		box[0] = read)
	if closed or box[0] == null:
		return
	neighbours = box[1]
	neighbour_at.clear()
	for i in neighbours.size():
		neighbour_at[neighbours[i].id] = i
	_note(box[0])
	changed.emit("neighbours")


## Dos eixos da galáxia para os da eclíptica, em precisão dupla.
static func _to_ecliptic(p: PackedFloat64Array, axes: Basis) -> PackedFloat64Array:
	return PackedFloat64Array([axes.x.x * p[0] + axes.y.x * p[1] + axes.z.x * p[2], axes.x.y * p[0] + axes.y.y * p[1] + axes.z.y * p[2], axes.x.z * p[0] + axes.y.z * p[1] + axes.z.z * p[2]])


## A estrela `id` da lista em volta da casa; vazio se não está nela.
func neighbour(id: String) -> Dictionary:
	return neighbours[neighbour_at[id]] if neighbour_at.has(id) else {}


func _load_multiverse() -> void:
	var raw: Variant = await _route("/multiverse/universes")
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
	revision += 1
	changed.emit("universes")
	raw = await _route("/multiverse/incursions")
	if raw == null or closed:
		return
	read = Read.new()
	incursions = read.incursions(raw)
	for i in incursions:
		i.a = _alias.get(i.a, i.a)
		i.b = _alias.get(i.b, i.b)
	_note(read)
	revision += 1
	changed.emit("incursions")


func reload_events(now_ms: float) -> void:
	if busy == 0:
		_count(_load_events.bind(now_ms))


func _load_events(now_ms: float) -> void:
	var got := await _ask("/cosmos/events?fromMs=%d&toMs=%d" % [int(maxf(now_ms - EVENT_WINDOW_MS, 0.0)), int(clampf(now_ms + EVENT_WINDOW_MS, 1.0, EVENT_LAST_MS))])
	if got.gone and not closed: # o cenário pode aceitar uma janela menor: sem pedir janela, vem a dele
		got.body = await _route("/cosmos/events")
	if got.body == null or closed:
		return
	var read := Read.new()
	events = read.events(got.body, universe.home_ly)
	for e in events:
		if not e.at.is_empty():
			e.at = _to_ecliptic(e.at, Model.tilted())
	_note(read)
	changed.emit("events")


## #1181: a luz que se vê daqui e, para quem administra, as viagens inteiras.
func load_crafts() -> void:
	var raw: Variant = await _route("/cosmos/voyages")
	if closed:
		return
	var read := Read.new()
	if raw != null: # sem resposta desta vez: vale o que se sabia
		lights = Voyage.lights(read, raw)
		underway = int(read.num(raw, "underway", "/cosmos/voyages", 0.0, 1e6, underway)) if give.is_valid() else 0
	if overseeing: # com o painel fechado não se pede a conta das viagens, que é cara
		raw = await _route("/admin/cosmos/voyages")
		if closed:
			return
		if raw != null:
			overseen = Voyage.voyages(read, raw)
			hazards = read._list(raw, "hazards")
	_note(read)
	_pick_crafts()


func oversee(on: bool) -> void:
	overseeing = on and give.is_valid()
	_pick_crafts()
	if overseeing:
		_count(load_crafts)


func _pick_crafts() -> void:
	var before := _aloft
	_aloft = not lights.is_empty() or underway > 0
	if not _aloft and not before:
		return # nada no céu, nem antes: ninguém é avisado de nada
	if underway == 0:
		overseeing = false
		overseen = []
	crafts = overseen if overseeing and not overseen.is_empty() else lights
	changed.emit("crafts")


## Dá uma ordem a uma viagem. {ok, before, craft} ou {ok, why}: quem decide é o motor.
func order(id: String, body: Dictionary) -> Dictionary:
	var got: Dictionary = await give.call("/admin/cosmos/voyages/%s/orders" % id.uri_encode(), body)
	var answer: Dictionary = got.get("body") if got.get("body") is Dictionary else {}
	if closed or int(got.get("status", 0)) != 200:
		return {"ok": false, "why": str(answer.get("error", "o servidor não respondeu"))}
	var read := Read.new()
	var craft := Voyage.voyage(read, answer.get("voyage"), 0.0, "ordem")
	_note(read)
	for i in overseen.size():
		if overseen[i].id == id and not craft.is_empty():
			craft.read_ms = overseen[i].read_ms
			overseen[i] = craft
	_count(load_crafts) # a lista inteira, com a hora do motor
	return {"ok": true, "before": float(answer.get("chanceBefore", 0.0)), "craft": craft}


## O lugar do mapa em que esta nave caiu ou vai cair; (-1, -1) = ainda não se sabe, ou é fora dele.
func landing(craft: Dictionary) -> Vector2i:
	for e in events:
		if e.kind == "arrival" and (e.id == "arrival-" + craft.id or (not craft.known and not is_nan(craft.since_ms) and absf(e.warning_ms - craft.since_ms) < 2000.0)):
			var cell: Variant = e.data.get("cell")
			if cell is Array and cell.size() == 2:
				return Vector2i(int(cell[0]), int(cell[1]))
	return Vector2i(-1, -1)


func system(id: String) -> Dictionary:
	if systems.has(id):
		_recent.erase(id)
		_recent.append(id)
		return systems[id]
	unreachable.erase(id)
	var got := await _ask("/cosmos/systems/" + id.uri_encode())
	if closed:
		return {}
	if got.body == null and not got.gone:
		unreachable[id] = true
		return {}
	var read := Read.new()
	var out := read.system(got.body) if got.body != null else {}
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


## Não adianta esperar por este sistema: não existe, ou não veio.
func gave_up(id: String) -> bool:
	return missing.has(id) or unreachable.has(id)


## `surface` ou `weather` de um corpo. O planeta do mundo tem dois nomes nessas rotas, o id do cosmos e `home`: vale o que o servidor conhecer.
func _ask_planet(body: String, what: String) -> Dictionary:
	var got := await _ask("/planet/%s/%s" % [String(_planet_name.get(body, body)).uri_encode(), what])
	if got.gone and body == universe.body and body != HOME_ALIAS and not _planet_name.has(body):
		got = await _ask("/planet/%s/%s" % [HOME_ALIAS, what])
		if got.body != null:
			_planet_name[body] = HOME_ALIAS
	return got


## Pede a superfície e o tempo de um corpo, uma vez; sem rota o corpo fica com o desenho por tipo.
func load_planet(body: String, now_ms: float) -> void:
	if _asked.has(body):
		return
	_asked[body] = true
	_count(_load_weather.bind(body, now_ms))
	var mine := _showing
	var where := "/planet/%s/surface" % body
	var got := await _ask_planet(body, "surface")
	var raw: Variant = got.body
	if raw == null and not got.gone: # não respondeu: a próxima releitura pergunta de novo
		_asked.erase(body)
		if surfaces.has(body):
			return
	var stand_in := _wet_body(body) if raw == null else {} # sem a rota, um mundo com água líquida tem o relevo da própria semente
	if closed or (raw == null and stand_in.is_empty()):
		return
	var box: Array = [null, null]
	await _off_frame(func() -> void:
		var read := Read.new()
		var grid: Dictionary = read.surface(raw, where) if raw != null else Terrain.surface(Terrain.seeds_of(body), stand_in.temp_k - 273.15, home_site if body == universe.body else null, Terrain.SEAS)
		box[0] = read
		box[1] = Textures.surface_images(grid) if not grid.is_empty() else {})
	if closed or mine != _showing or box[1] == null:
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
	var mine := _showing
	var where := "/planet/%s/weather" % body
	var got := await _ask_planet(body, "weather?atMs=%d" % int(maxf(now_ms, 0.0)))
	var raw: Variant = got.body
	if closed or mine != _showing or (raw == null and (weathers.has(body) or _wet_body(body).is_empty())):
		return
	var read := Read.new()
	var grid: Dictionary = read.weather(raw, where) if raw != null else Terrain.weather(Terrain.seeds_of(body).x)
	_note(read)
	if grid.is_empty():
		return
	var sky: bool = not grid.cloud.is_empty()
	weathers[body] = {"texture": ImageTexture.create_from_image(Textures.weather_image(grid)) if sky else null, "storms": grid.storms, "bytes": int(grid.w) * int(grid.h) * 8 if sky else 0}
	changed.emit("weather")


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
	_showing += 1
	surfaces.clear()
	weathers.clear()
	_asked.clear()


func close() -> void:
	closed = true
	give = Callable()
	fetch = Callable() # quem abriu guarda este leitor, e a pergunta guardava quem abriu: um segurava o outro para sempre
	stamp = Callable()
	release_textures()
	for task in _tasks.duplicate():
		_tasks.erase(task)
		WorkerThreadPool.wait_for_task_completion(task)
