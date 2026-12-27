extends RefCounted
## #904: quem olha o céu por quem está no chão. Sem nó e sem quadro: a cada hora que o servidor diz, vê se é preciso ler os acontecimentos
## (`GET /cosmos/events`: chuva, impacto, pedra e chegada) e se algum está na hora. Só então nasce o que se vê: a queda (`fall_show.gd`), os riscos
## (`meteor_show.gd`) e o que ficou no chão (`sky_marks.gd`). Mundo sem cosmos: uma pergunta e silêncio.

const S := preload("res://Scenes/sky/sky_math.gd")
const Host := preload("res://Scenes/sky/sky_host.gd")
const Fall := preload("res://Scenes/sky/fall_show.gd")
const Meteors := preload("res://Scenes/sky/meteor_show.gd")
const Marks := preload("res://Scenes/sky/sky_marks.gd")
const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const CosmosMath := preload("res://Scenes/cosmos/cosmos_math.gd")
const Grid := preload("res://Scenes/grid.gd")
const KINDS := "meteorShower,impact,fall,arrival"
const FALLS := ["impact", "fall", "arrival"]
const DAY_MS := 8.64e7
const BACK_MS := 365.0 * DAY_MS ## a cova de um ano atrás ainda se vê
const AHEAD_MS := 2.0 * DAY_MS ## o motor escolhe o lugar ao menos um dia antes
const EVERY_MS := 0.5 * DAY_MS ## relê a cada meio dia do mundo
const EVERY_S := 120.0 ## e de tempo em tempo de quem joga: uma ordem ou outra linha do tempo muda o céu
const SOONEST_S := 3.0
const SKIPPING := 4.0 ## horas do mundo por segundo a partir das quais nada se encena: só fica a marca
const READY_S := 2.0 ## nasce este tanto antes da hora de aparecer
const ASKS_S := 20.0 ## a que cai fora do mapa pergunta com esta folga onde o mapa fica no planeta
const JUST_S := 2.0 ## caiu há menos que isto: ainda se vê o clarão
const NEWS_H := 1.5 ## a chegada que ninguém esperava (#1181) só se conhece depois da queda: até aqui ainda é notícia, e a descida se vê agora
const NEWS_S := 8.0
const WAITS_S := 40.0 ## quem ainda está no espaço, sem descer para ela, tem isto para chegar ao chão
const FAR_M := 700000.0 ## além do horizonte do que estoura a 26 km
const DARK := 0.12

var app
var host
var fetch: Callable
var cosmos ## `cosmos_data.gd`: onde o mapa está no planeta e para onde o planeta está virado; só é lido quando há chuva ou queda fora do mapa
var events := {} ## id -> acontecimento lido
var falls := {} ## id -> a queda em cena
var meteors = null
var marks = null
var errors: Array[String] = []
var _done := {} ## id -> a hora da queda que já foi mostrada, ou que não se mostra mais
var _foreseen := {} ## id -> já se sabia antes de cair
var _waiting := {} ## id -> desde quando (ms de tela) espera a câmera descer do espaço: quem segue a nave vê o fim ao pousar (#1181)
var _held := {} ## leaving id -> já houve leitura depois de ele aparecer: até lá não se mostra, a queda dele ainda pode vir
var _read_ms := NAN
var _read_at := -INF
var _reading := false
var _absent := false
var _told := false ## o servidor já disse a hora: antes disso o relógio da tela é zero
var _closed := false


func _init(p_app, p_host = null) -> void:
	app = p_app
	host = p_host if p_host != null else Host.new(p_app)
	if p_app != null:
		fetch = func(path: String) -> Dictionary: return await app.transport.request("GET", path)
		cosmos = app.cosmos.data if app.cosmos != null else null


## A hora que o servidor acaba de dizer: `rate` em horas do mundo por segundo.
func tick(rate: float, paused: bool) -> void:
	host.rate = 0.0 if paused else rate
	host.paused = paused
	_told = true
	look()


## O céu de agora, pela hora que a tela já mostra: o servidor pode levar um minuto entre uma hora dita e a outra, e a queda não espera. O jogo chama
## a cada segundo, junto do som ambiente; sem nada no céu são duas voltas em listas vazias.
func look() -> void:
	if _closed or _absent or not _told or app != null and str(app.store.get("kind")) == "": # sem o mundo na tela ainda não há onde cair
		return
	var rate: float = host.rate
	var paused: bool = host.paused
	var now: float = host.now_ms()
	_notice(now, rate)
	if _due(now):
		read(now)
	_stage(now, rate if not paused else 0.0)
	_rain(now)
	_leave_marks(now)


## Um objeto do céu acaba de aparecer no chão e ninguém o esperava: pergunta já o que caiu.
func _notice(now: float, rate: float) -> void:
	if is_nan(_read_ms):
		return # abriu o mundo agora: o que está no chão já estava
	for id in host.leavings():
		var left: Dictionary = host.leavings()[id]
		if _held.has(id) or not from_the_sky(left) or _known(id):
			continue
		var fresh := _is_news(float(left.fell_ms), now, rate)
		_held[id] = not fresh
		if fresh:
			_read_at = -INF


func _known(leaving: int) -> bool:
	for id in events:
		var of: Variant = events[id].data.get("leavingId")
		if of != null and int(of) == leaving:
			return true
	return false


## O objeto chega com a hora inteira que o motor já andou, e o relógio da tela ainda vai alcançá-la: caiu «daqui a pouco» também é notícia.
static func _is_news(at_ms: float, now: float, rate: float) -> bool:
	return now - at_ms <= maxf(NEWS_H, NEWS_S * rate) * S.HOUR_MS and rate < SKIPPING


func _due(now: float) -> bool:
	var since := Time.get_ticks_msec() / 1000.0 - _read_at
	if _reading or since < SOONEST_S:
		return false
	return is_nan(_read_ms) or absf(now - _read_ms) >= EVERY_MS or since >= EVERY_S


func read(now: float) -> void:
	_reading = true
	var whole := is_nan(_read_ms) or absf(now - _read_ms) > BACK_MS or now < _read_ms
	var from := maxf(now - (BACK_MS if whole else maxf(DAY_MS, now - _read_ms + DAY_MS)), 0.0)
	_read_at = Time.get_ticks_msec() / 1000.0
	var got: Dictionary = await fetch.call("/cosmos/events?fromMs=%d&toMs=%d&kinds=%s" % [int(from), int(now + AHEAD_MS), KINDS])
	_reading = false
	if _closed:
		return
	for id in _held:
		_held[id] = true
	var status := int(got.get("status", 0))
	if status in [400, 404, 410]: # sem o bloco Cosmos, ou servidor antigo: não se pergunta mais neste mundo
		_absent = true
		return
	if status != 200:
		return
	var first := is_nan(_read_ms)
	_read_ms = now
	take(got.get("body"), from, now + AHEAD_MS)
	if first: # este mundo tem céu: o que a queda desenha fica pronto agora, e não no quadro dela
		host.warm()
	for id in events:
		if events[id].start_ms > now:
			_foreseen[id] = true
		elif first: # ao abrir o mundo, o que já caiu já caiu
			_done[id] = events[id].start_ms


## Troca o que se sabia da janela lida pelo que veio: uma chegada que uma ordem desfez some.
func take(body: Variant, from: float, to: float) -> void:
	var reader := Read.new()
	var list: Array = reader.events(body)
	for e in reader.errors:
		if not errors.has(e):
			errors.append(e)
			push_warning("céu: " + e)
	for id in events.keys():
		if events[id].end_ms >= from and events[id].start_ms < to or events[id].end_ms < to - BACK_MS - AHEAD_MS * 2.0:
			events.erase(id)
	for e in list:
		events[e.id] = e


static func cell_of(e: Dictionary) -> Vector2i:
	var cell: Variant = e.data.get("cell")
	return Vector2i(int(cell[0]), int(cell[1])) if cell is Array and cell.size() == 2 else Vector2i(-1, -1)


# ---- o que cai ----

func _stage(now: float, rate: float) -> void:
	if rate <= 0.0:
		return # parado, ela ainda não vem
	for id in events:
		var e: Dictionary = events[id]
		if not e.kind in FALLS or _done.get(id) == e.start_ms or falls.has(id):
			continue
		var left: float = (e.start_ms - now) / S.HOUR_MS / rate
		var soon: float = S.lead_s(rate * 3600.0) + READY_S
		if cell_of(e).x < 0 and left > 0.0 and left < soon + ASKS_S:
			_knows_sky()
		if left > soon or rate >= SKIPPING and left > 0.0:
			continue
		var news := false
		if rate < SKIPPING:
			if not host.on_the_ground():
				if left <= 0.0 and (not _waiting.has(id) or cell_of(e).x >= 0 and host.coming_down() == cell_of(e)): # descendo para ela, a espera não corre
					_waiting[id] = Time.get_ticks_msec()
				continue
			if _waiting.has(id):
				news = Time.get_ticks_msec() - _waiting[id] < WAITS_S * 1000.0
			elif left <= 0.0 and not _foreseen.has(id):
				news = _is_news(e.start_ms, now, rate)
		var place: Variant = null # no pulo, ou tarde demais: ficou a marca
		if rate < SKIPPING and (left >= -JUST_S or news):
			place = place_of(e, now)
			if place == null and cosmos != null and not cosmos.available:
				continue # ainda não se sabe onde o mapa fica: a próxima olhada tenta de novo
		_waiting.erase(id)
		_done[id] = e.start_ms
		if place != null:
			show_fall(e, place, -1.0 if left > 0.0 or news else -left, news)


## Onde ela cai, na cena; nulo = daqui ninguém a vê (ou o motor não diz onde).
func place_of(e: Dictionary, now: float) -> Variant:
	var cell := cell_of(e)
	if cell.x >= 0:
		return host.ground(Grid.to_world(cell))
	if not e.placed or not _knows_sky() or not e.body in ["", cosmos.universe.body]: # a viagem pode ir para outro planeta
		return null
	var home: Dictionary = _home()
	var off := CosmosMath.ground_basis(cosmos.universe.lat, cosmos.universe.lon).inverse() * CosmosMath.to3(CosmosMath.surface_dir(e.lat, e.lon))
	var away := acos(clampf(off.y, -1.0, 1.0)) * float(home.radius)
	if away > FAR_M:
		return null
	var way := Vector2(off.x, off.z).normalized() * Grid.units(away)
	return Vector3(way.x, 0.0, way.y) + Vector3(app.store.map_size.x * 0.5, 0.0, app.store.map_size.y * 0.5)


func show_fall(e: Dictionary, place: Vector3, late := -1.0, news := false) -> Node3D:
	var show := Fall.new()
	var shade: bool = not falls.values().any(func(other) -> bool: return other.shades())
	falls[e.id] = show
	show.over.connect(func(id: String) -> void:
		if falls.has(id):
			if falls[id].age < 0.0: # saiu do céu antes de tocar: ainda vai cair
				_done.erase(id)
			falls[id].queue_free()
			falls.erase(id))
	show.touched.connect(func(_id: String) -> void:
		_read_at = -INF # o que ficou no chão só se sabe agora
		_read_ms = NAN if is_nan(_read_ms) else _read_ms - EVERY_MS)
	app.add_child(show)
	show.setup(e, host, place, late, news, shade)
	return show


# ---- a chuva ----

func _rain(now: float) -> void:
	var best := {}
	for id in events:
		var e: Dictionary = events[id]
		if e.kind == "meteorShower" and now >= e.start_ms and now <= e.end_ms and (best.is_empty() or e.magnitude > best.magnitude):
			best = e
	var seen: bool = not best.is_empty() and host.daylight() < DARK and host.clear_sky() > 0.05 and not host.looks_down() and not host.indoors() and _knows_sky()
	if meteors != null and (not seen or meteors.event.id != best.id):
		meteors.queue_free()
		meteors = null
	if not seen:
		return
	if meteors == null:
		meteors = Meteors.new()
		app.add_child(meteors)
		meteors.setup(best, host)
	meteors.radiant = radiant_of(best, now)


func radiant_of(e: Dictionary, now: float) -> Vector3:
	var home := _home()
	var at: PackedFloat64Array = CosmosMath.orbit_position(home, now)
	var system: Dictionary = cosmos.systems[cosmos.universe.system]
	if home.parent != system.star and system.bodies.has(home.parent): # o mundo pode ser uma lua
		at = CosmosMath.add(CosmosMath.orbit_position(system.bodies[home.parent], now), at)
	return S.from_ground(e.radiant, home, at, Vector2(cosmos.universe.lat, cosmos.universe.lon), now, host.hour())


func _home() -> Dictionary:
	return cosmos.systems[cosmos.universe.system].bodies[cosmos.universe.body]


## O lugar do mapa no planeta e o giro dele: pedido uma vez, na primeira vez que faz falta.
func _knows_sky() -> bool:
	if cosmos == null:
		return false
	if cosmos.available:
		return cosmos.universe.has_site
	if cosmos.can_ask():
		cosmos.open()
	return false


# ---- o que fica ----

func _leave_marks(now: float) -> void:
	var wanted: Array = []
	var known := {}
	for id in events:
		var e: Dictionary = events[id]
		if not e.kind in FALLS:
			continue
		var cell := cell_of(e)
		var leaving := int(e.data.get("leavingId", -1)) if e.data.get("leavingId") != null else -1
		if leaving >= 0:
			known[leaving] = true
		if e.start_ms > now or _waiting.has(id) or falls.has(id) and falls[id].age < 0.0 or cell.x < 0 or e.type == "airburst": # o que estoura no ar não chega ao chão
			continue
		var left: Dictionary = host.leavings().get(leaving, {})
		wanted.append({"id": id, "cell": cell, "at_ms": e.start_ms, "crater_m": e.crater_m, "design_id": int(left.get("design_id", -1)), "leaving": leaving,
			"dir": S.entry_dir(float(e.data.get("entryAzimuthDeg", 0.0)), float(e.data.get("entryAltitudeDeg", 45.0)))})
	for id in host.leavings(): # o que caiu há mais de um ano: a cova já se foi, o objeto continua ali
		var left: Dictionary = host.leavings()[id]
		if from_the_sky(left) and not known.has(id) and _held.get(id, true):
			wanted.append({"id": "leaving-%d" % id, "cell": left.cell, "at_ms": float(left.fell_ms), "crater_m": 0.0, "design_id": int(left.design_id), "leaving": int(id), "dir": S.entry_dir(0.0, 60.0)})
	var landed := {}
	for w in wanted:
		if host.leavings().has(w.leaving):
			landed[w.leaving] = true
	host.landed(landed)
	if wanted.is_empty():
		if marks != null:
			marks.queue_free()
			marks = null
		return
	if marks == null:
		marks = Marks.new()
		marks.host = host
		host.hold().add_child(marks)
	marks.show_marks(wanted)


## Algo cai, ou ficou do que caiu, a até `reach` de `focus`: na vista de cima do mapa a copa que taparia aquele chão é recortada, como na cidade.
func near(focus: Vector3, reach: float) -> bool:
	for id in falls:
		if _within(falls[id].ground, focus, reach):
			return true
	if marks != null:
		for id in marks.marks:
			if _within(marks.marks[id].node.position, focus, reach):
				return true
	return false


static func _within(at: Vector3, focus: Vector3, reach: float) -> bool:
	return Vector2(at.x - focus.x, at.z - focus.z).length() <= reach


## O motor diz quais objetos do chão caíram do céu (`fellMs`): os outros sem dono são de quem os achar.
static func from_the_sky(left: Dictionary) -> bool:
	return float(left.get("fell_ms", -1.0)) >= 0.0


## #308: as alturas do chão mudaram (um lote nivelado ao lado): a cova e o casco se reassentam.
func relief_changed() -> void:
	if marks != null:
		marks.reseat()


func close() -> void:
	_closed = true
	fetch = Callable() # a pergunta guarda este vigia: sem soltá-la, ele e o leitor do cosmos ficavam na memória depois do mundo
	cosmos = null
	for id in falls:
		falls[id].queue_free()
	falls.clear()
	for node in [meteors, marks]:
		if node != null and is_instance_valid(node):
			node.queue_free()
	meteors = null
	marks = null
