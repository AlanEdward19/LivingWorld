extends "res://tests/test_base.gd"
## #904: a queda, a chuva e o que fica no chão, vistos da rua: no lugar e na hora do motor, com o som depois do clarão, e nada quando nada acontece.

const S := preload("res://Scenes/sky/sky_math.gd")
const Watch := preload("res://Scenes/sky/sky_watch.gd")
const FakeHost := preload("res://tests/fake_sky_host.gd")
const Kit := preload("res://tests/cosmos_kit.gd")
const Grid := preload("res://Scenes/grid.gd")
const Items := preload("res://Scenes/render/item_renderer.gd")
const Host := preload("res://Scenes/sky/sky_host.gd")
const Steps := preload("res://Scenes/sky/sky_steps.gd")
const Warm := preload("res://Scenes/sky/sky_warm.gd")
const NOW := 1.0e10
const DT := 1.0 / 30.0
const CELL := Vector2i(40, 45)
const HULL := {"parts": [{"shape": "capsule", "size": [0.9, 3.0], "offset": [0, 0, 0], "axis": "x", "material": 1}], "materials": [{"id": 1, "color": "#a0a4aa", "conductivity": 0.5}]}

var _calls: Array = []
var _answer := {}


func _watch(list: Array, cosmos = null) -> Array:
	_calls = []
	_answer = {"status": 200, "body": {"events": list}}
	var game := FakeHost.new()
	game.time_ms = NOW
	tree.root.add_child(game)
	var watch := Watch.new(null, game)
	watch.app = game
	watch.cosmos = cosmos
	watch.fetch = func(path: String) -> Dictionary:
		_calls.append(path)
		return _answer
	return [game, watch]


func _end(game: Node, watch) -> void:
	watch.close()
	game.queue_free()
	await tree.process_frame


static func _event(id: String, kind: String, at: float, data := {}, magnitude := 1.0, lasts := 0.0) -> Dictionary:
	return {"id": id, "kind": kind, "bodyId": "home", "startMs": at, "endMs": at + lasts, "lat": 10.0, "lon": 20.0, "magnitude": magnitude, "data": data}


static func _landing(id: String, kind: String, at: float, leaving = null) -> Dictionary:
	return _event(id, kind, at, {"cell": [CELL.x, CELL.y], "entryAzimuthDeg": 90.0, "entryAltitudeDeg": 30.0, "diameterM": 2.0, "craterKm": 0.006, "leavingId": leaving})


## O relógio do mundo e o da tela andam juntos; o motor diz a hora a cada quadro, como no jogo com o mundo devagar.
func _run(game: Node, watch, seconds: float) -> void:
	for _i in int(ceilf(seconds / DT)):
		game.time_ms += DT * game.rate * S.HOUR_MS
		watch.tick(game.rate, false)
		for id in watch.falls.keys():
			watch.falls[id].set_process(false)
			watch.falls[id].step(DT)
		if watch.meteors != null:
			watch.meteors.set_process(false)
			watch.meteors.step(DT)


func test_nothing_happening_makes_no_node_and_one_question() -> void:
	var made := _watch([])
	var before := tree.get_node_count()
	_run(made[0], made[1], 10.0)
	eq(tree.get_node_count(), before, "nenhum nó a mais")
	eq(_calls.size(), 1, "uma pergunta só")
	await _end(made[0], made[1])


func test_a_world_without_cosmos_is_asked_once() -> void:
	var made := _watch([])
	_answer = {"status": 404, "body": null}
	_run(made[0], made[1], 2.0)
	made[1]._read_at = -INF
	made[0].time_ms += 1.0e12
	_run(made[0], made[1], 2.0)
	eq(_calls.size(), 1)
	await _end(made[0], made[1])


## Aceite: rastro, clarão, som atrasado e cratera, no lugar e na hora do motor.
func test_a_fall_comes_down_at_the_place_and_the_hour_of_the_engine() -> void:
	var at := NOW + 12.0 * 0.01 * S.HOUR_MS
	var made := _watch([_landing("rock", "fall", at)])
	var game = made[0]
	var watch = made[1]
	var place: Vector3 = Grid.to_world(CELL)
	game.eye_at = place + Vector3(Grid.units(686.0), 0.0, 0.0) # dois segundos de som
	_run(game, watch, 1.0)
	eq(watch.falls.size(), 0, "ainda não se vê")
	_run(game, watch, 8.0)
	eq(watch.falls.size(), 1)
	var fall = watch.falls["rock"]
	check(fall.ball.visible and fall.trail.visible, "a bola de fogo e o rastro")
	var seen: Vector3 = (fall.at() - place).normalized()
	check(seen.dot(S.entry_dir(90.0, 30.0)) > 0.999, "vem do leste, a 30°: %s" % seen)
	eq(watch.marks, null, "a cova ainda não existe")
	while fall.age < 0.0 and game.time_ms < at + S.HOUR_MS:
		_run(game, watch, DT)
	check(absf(game.time_ms - at) <= 2.0 * DT * game.rate * S.HOUR_MS, "toca na hora dele")
	check(fall.at().distance_to(place) < 0.01, "e no lugar dele")
	_run(game, watch, 0.2)
	check(not game.flashes.is_empty() and game.flashes.max() > 0.1, "o clarão")
	eq(fall.voice, null, "o som ainda não chegou")
	eq(game.shakes.size(), 0)
	_run(game, watch, 1.5)
	eq(fall.voice, null, "nem a 1,7 s")
	_run(game, watch, 0.5)
	check(fall.voice != null, "aos 2 s chega")
	eq(watch.marks.marks.size(), 1)
	var mark: Dictionary = watch.marks.marks["rock"]
	check(mark.node.position.distance_to(place) < 0.01, "a cova onde caiu")
	check(is_equal_approx(mark.crater.scale.x, Grid.units(3.0)), "do tamanho que o motor diz: %s" % mark.crater.scale.x)
	await _end(game, watch)


## #1181: ninguém daqui sabe de uma chegada antes dela: a rota só a diz depois, e a descida se vê então, antes da cova.
func test_an_arrival_nobody_knew_of_is_seen_coming_down() -> void:
	var made := _watch([])
	var game = made[0]
	var watch = made[1]
	game.projects = {7: HULL}
	_run(game, watch, 1.0)
	eq(_calls.size(), 1)
	var tick := int(NOW / S.HOUR_MS) + 1
	game.time_ms = tick * S.HOUR_MS + 1000.0
	_answer = {"status": 200, "body": {"events": [_landing("arrival-x", "arrival", game.time_ms - 1.0e6, 3)]}}
	game.left = {3: {"dead_id": -1, "design_id": 7, "fell_ms": game.time_ms - 1.0e6, "cell": CELL}}
	watch.tick(game.rate, false)
	eq(_calls.size(), 2, "o objeto novo faz perguntar já")
	eq(watch.marks, null, "e ele não aparece antes da queda")
	_run(game, watch, 1.0)
	eq(watch.falls.size(), 1, "a descida")
	eq(watch.marks, null)
	_run(game, watch, S.LEAD_S)
	check(watch.falls["arrival-x"].age >= 0.0, "tocou")
	eq(watch.marks.marks.size(), 1)
	check(watch.marks.marks["arrival-x"].hull != null, "o casco do projeto, na cova")
	await _end(game, watch)


## O pacote do servidor chega com a hora inteira já andada: o casco vem antes de o relógio da tela alcançar a queda, e ela é vista na hora dela.
func test_the_object_that_comes_ahead_of_the_clock_waits_for_the_fall() -> void:
	var made := _watch([])
	var game = made[0]
	var watch = made[1]
	game.projects = {7: HULL}
	_run(game, watch, 1.0)
	var at: float = game.time_ms + 20.0 * game.rate * S.HOUR_MS
	_answer = {"status": 200, "body": {"events": [_landing("arrival-x", "arrival", at, 3)]}}
	game.left = {3: {"dead_id": -1, "design_id": 7, "fell_ms": at, "cell": CELL}}
	_run(game, watch, 5.0)
	eq([watch.falls.size(), watch.marks], [0, null], "nem queda nem casco antes da hora")
	_run(game, watch, 12.0)
	check(watch.falls.has("arrival-x") and watch.falls["arrival-x"].age < 0.0, "vem descendo")
	eq(watch.marks, null)
	while watch.falls["arrival-x"].age < 0.0 and game.time_ms < at + S.HOUR_MS:
		_run(game, watch, DT)
	check(absf(game.time_ms - at) <= 2.0 * DT * game.rate * S.HOUR_MS, "toca na hora do motor")
	_run(game, watch, DT)
	check(watch.marks != null and watch.marks.marks["arrival-x"].hull != null)
	await _end(game, watch)


## No mapa, a mata que taparia a queda é recortada só em volta dela, e só quando a vista está ali.
func test_the_wood_opens_only_over_the_fall() -> void:
	var made := _watch([_landing("arrival-x", "arrival", NOW + 0.01 * S.HOUR_MS, 3)])
	var game = made[0]
	var watch = made[1]
	var at := Grid.to_world(CELL)
	check(not watch.near(at, 6.0), "nada no céu, nada muda na mata")
	_run(game, watch, 1.0)
	check(watch.near(at, 6.0))
	check(not watch.near(at + Vector3(20, 0, 0), 6.0), "longe dali a mata fica inteira")
	await _end(game, watch)


## O objeto no chão de verdade: enquanto a tela não o viu tocar, não há o que apontar nem clicar; depois há, e continua havendo.
func test_what_fell_can_be_pointed_at_only_after_it_touches() -> void:
	var items := Items.new()
	tree.root.add_child(items)
	items.store = {"leavings": {3: {"id": 3, "cell": CELL, "dead_id": -1, "design_id": 7, "fell_ms": NOW}}, "objects": {}, "buildings": {}}
	items.rebuild()
	check(items.positions.is_empty(), "ainda no ar")
	items.set_landed({3: true})
	check(items.positions.has("leaving:3"))
	items.rebuild()
	check(items.positions.has("leaving:3"), "o chão redesenhado não o esquece")
	items.set_landed({})
	check(items.positions.is_empty())
	items.queue_free()


## A descida pode demorar (a vila monta antes): enquanto ela é para esta queda, a espera não vence; quem ficou passeando no espaço acha só a marca.
func test_a_slow_descent_still_ends_in_the_fall() -> void:
	for coming in [true, false]:
		var made := _watch([_landing("arrival-x", "arrival", NOW + 0.01 * S.HOUR_MS, 3)])
		var game = made[0]
		var watch = made[1]
		game.in_space = true
		game.coming = CELL if coming else Vector2i(-1, -1)
		_run(game, watch, 3.0)
		watch._waiting["arrival-x"] -= int(Watch.WAITS_S * 1000.0) + 1
		_run(game, watch, 1.5)
		game.in_space = false
		_run(game, watch, 1.0)
		eq(watch.falls.has("arrival-x"), coming)
		await _end(game, watch)


## #1181: quem seguiu a nave pelo espaço desce com a câmera e vê a queda; a cova não aparece antes.
func test_who_comes_down_from_space_sees_the_end() -> void:
	var made := _watch([_landing("arrival-x", "arrival", NOW + 3.0 * 0.01 * S.HOUR_MS, 3)])
	var game = made[0]
	var watch = made[1]
	game.projects = {7: HULL}
	game.left = {3: {"dead_id": -1, "design_id": 7, "fell_ms": NOW + 3.0 * 0.01 * S.HOUR_MS, "cell": CELL}}
	game.in_space = true
	_run(game, watch, 8.0)
	eq([watch.falls.size(), watch.marks], [0, null], "lá de cima não se vê a rua")
	game.in_space = false
	_run(game, watch, 1.0)
	check(watch.falls.has("arrival-x") and watch.falls["arrival-x"].age < 0.0, "ela vem descendo")
	eq([watch.marks, game.on_land], [null, {}], "a dica não conta antes do toque")
	_run(game, watch, S.LEAD_S)
	eq(game.on_land, {3: true})
	check(watch.falls["arrival-x"].age >= 0.0 and watch.marks != null, "e toca")
	await _end(game, watch)


## Aceite: continua lá ao salvar e abrir, e a queda de ontem não se repete.
func test_what_fell_before_is_there_on_opening_without_the_show() -> void:
	var made := _watch([_landing("arrival-x", "arrival", NOW - 5.0e5, 3)])
	var game = made[0]
	var watch = made[1]
	game.projects = {7: HULL}
	game.left = {3: {"dead_id": -1, "design_id": 7, "fell_ms": NOW - 5.0e5, "cell": CELL}, 4: {"dead_id": -1, "design_id": 7, "fell_ms": 5.0, "cell": Vector2i(3, 3)}, 5: {"dead_id": -1, "design_id": 7, "fell_ms": -1.0, "cell": Vector2i(9, 9)}}
	_run(game, watch, 1.0)
	eq(watch.falls.size(), 0, "nada se repete")
	eq(watch.marks.marks.keys(), ["arrival-x", "leaving-4"], "a de agora com a cova, a antiga só o casco, e o que alguém largou não é do céu")
	check(watch.marks.marks["leaving-4"].crater == null and watch.marks.marks["leaving-4"].hull != null)
	game.left = {}
	_answer = {"status": 200, "body": {"events": []}}
	watch.read(game.time_ms)
	_run(game, watch, 0.1)
	eq(watch.marks, null, "sem nada no chão, nenhum nó")
	await _end(game, watch)


func test_a_jump_over_the_hour_leaves_only_the_mark() -> void:
	var made := _watch([_landing("rock", "fall", NOW + 5.0 * S.HOUR_MS)])
	var game = made[0]
	var watch = made[1]
	_run(game, watch, 0.2)
	game.rate = 20.0
	_run(game, watch, 1.0)
	eq(watch.falls.size(), 0)
	eq(watch.marks.marks.size(), 1)
	await _end(game, watch)


## Aceite: riscos à noite, nenhum de dia; e na taxa do motor.
func test_the_shower_draws_streaks_at_night_and_none_by_day() -> void:
	var d = Kit.data()
	await d.open()
	var made := _watch([], d)
	var game = made[0]
	var watch = made[1]
	var span := 8.64e8
	watch.take({"events": [_event("rain", "meteorShower", NOW - span, {"radiant": [0.0, 0.0, 1.0]}, 400.0, span * 2.0)]}, 0.0, NOW + span)
	watch._read_ms = NOW
	watch._read_at = Time.get_ticks_msec() / 1000.0
	var up := false
	for h in 24: # à noite de algum dos rumos o radiante está no céu
		game.at_hour = float(h)
		up = up or watch.radiant_of(watch.events["rain"], game.time_ms).y > 0.3
		if up:
			break
	check(up, "o radiante nasce")
	_run(game, watch, 60.0)
	check(watch.meteors != null and watch.meteors.drawn > 5, "riscos à noite: %s" % (watch.meteors.drawn if watch.meteors != null else -1))
	game.light_now = 1.0
	_run(game, watch, 1.0)
	eq(watch.meteors, null, "de dia, nenhum")
	game.light_now = 0.0
	game.clear = 0.0
	_run(game, watch, 1.0)
	eq(watch.meteors, null, "nem com o céu fechado")
	d.close()
	await _end(game, watch)


func test_the_streaks_follow_the_rate_and_never_depend_on_the_frame() -> void:
	var e := {"id": "rain", "magnitude": 100.0, "start_ms": 0.0, "end_ms": 1.0e9}
	var from := 4.0e8
	var whole: Array = S.streaks(e, Vector3.UP, from, from + S.HOUR_MS, 1000)
	check(whole.size() > 60 and whole.size() <= 101, "100 por hora com o radiante a pino: %d" % whole.size())
	var parts: Array = []
	for i in 60:
		parts.append_array(S.streaks(e, Vector3.UP, from + i * 60000.0, from + (i + 1) * 60000.0, 1000))
	eq(parts.map(func(s: Dictionary) -> int: return s.n), whole.map(func(s: Dictionary) -> int: return s.n), "em pedaços dá os mesmos")
	eq(S.streaks(e, Vector3(1.0, -0.1, 0.0).normalized(), from, from + S.HOUR_MS), [], "radiante abaixo do chão")


func test_calm_effects_have_no_flash() -> void:
	var made := _watch([_landing("rock", "fall", NOW + 3.0 * 0.01 * S.HOUR_MS)])
	made[0].quiet = true
	_run(made[0], made[1], 5.0)
	check(made[1].falls["rock"].age > 0.0)
	eq(made[0].flashes.size(), 0, "conforto: sem clarão")
	await _end(made[0], made[1])


## O relógio é o do mundo.
func test_the_paused_world_holds_it_in_the_air() -> void:
	var made := _watch([_landing("rock", "fall", NOW + 6.0 * 0.01 * S.HOUR_MS)])
	var game = made[0]
	_run(game, made[1], 2.0)
	var fall = made[1].falls["rock"]
	var was: Vector3 = fall.at()
	game.paused = true
	for _i in 30:
		made[1].tick(0.0, true)
		fall.step(DT)
	check(fall.at().distance_to(was) < 0.001 and fall.age < 0.0, "parada no ar")
	await _end(game, made[1])


# ---- a revisão da #1276 ----

## 300x, a 2,5 s do toque, e quem olha passa a 60x: ela continua no mesmo ponto do céu, mais devagar, e toca na hora do motor.
func test_slowing_the_world_does_not_erase_the_fall() -> void:
	var at := NOW + 9.0 * S.HOUR_MS / 12.0
	var made := _watch([_landing("rock", "fall", at)])
	var game = made[0]
	var watch = made[1]
	game.rate = 1.0 / 12.0
	while not watch.falls.has("rock") or watch.falls["rock"].left > 2.5:
		_run(game, watch, DT)
	var fall = watch.falls["rock"]
	var was: Vector3 = fall.at()
	game.rate = 1.0 / 60.0
	fall.step(0.0)
	check(fall.at().distance_to(was) < 0.01, "sem salto no céu: %s" % fall.at().distance_to(was))
	_run(game, watch, 12.0)
	check(watch.falls.get("rock") == fall and fall.age < 0.0, "continua descendo")
	_run(game, watch, 1.0)
	check(fall.age >= 0.0, "e toca")
	check(watch.marks != null)
	await _end(game, watch)


## O mundo quase parou, ou o relógio voltou: a cena sai do céu, mas a queda não se perde: volta na hora dela.
func test_a_fall_that_left_the_sky_comes_back_at_its_hour() -> void:
	var at := NOW + 5.0 * 0.01 * S.HOUR_MS
	var made := _watch([_landing("rock", "fall", at)])
	var game = made[0]
	var watch = made[1]
	_run(game, watch, 1.0)
	check(watch.falls.has("rock"))
	game.time_ms = NOW - 60.0 * 0.01 * S.HOUR_MS
	_run(game, watch, 1.0)
	eq(watch.falls.size(), 0, "o relógio voltou: ainda não é hora")
	game.time_ms = NOW
	_run(game, watch, 1.0)
	check(watch.falls.has("rock"), "e de novo ela vem")
	await _end(game, watch)


## Um acontecimento fora do mapa, `km` ao norte dele, do jeito do motor: o lugar vem no topo, sem célula.
static func _far(d, id: String, kind: String, at: float, km: float, body := "") -> Dictionary:
	var e := _event(id, kind, at, {"entryAzimuthDeg": 90.0, "entryAltitudeDeg": 30.0, "diameterM": 40.0, "craterKm": 1.0, "type": "surface"})
	e.lat = rad_to_deg(d.universe.lat) + rad_to_deg(km * 1000.0 / float(d.systems[d.universe.system].bodies[d.universe.body].radius))
	e.lon = rad_to_deg(d.universe.lon)
	e.bodyId = d.universe.body if body == "" else body
	return e


## Quem nunca abriu o espaço ainda não sabe onde o mapa fica no planeta: a queda espera a resposta em vez de se perder.
func test_an_impact_off_the_map_is_seen_by_who_never_opened_the_space() -> void:
	var known = Kit.data()
	await known.open()
	var d = Kit.data()
	var made := _watch([_far(known, "rock", "impact", NOW + 8.0 * 0.01 * S.HOUR_MS, 50.0)], d)
	var game = made[0]
	var watch = made[1]
	check(not d.available)
	_run(game, watch, 0.5)
	var limit := Time.get_ticks_msec() + 20000
	while not d.available and Time.get_ticks_msec() < limit:
		await tree.process_frame
	_run(game, watch, 2.0)
	check(watch.falls.has("rock"), "vista ao longe")
	if watch.falls.has("rock"):
		var off: Vector3 = watch.falls["rock"].ground - Vector3(50.0, 0.0, 50.0)
		check(absf(off.length() - Grid.units(50000.0)) < 50.0 and off.z < 0.0, "a 50 km, ao norte: %s" % off)
	known.close()
	d.close()
	await _end(game, watch)


## O lugar da chegada vem no topo do acontecimento; a que vai para outro planeta não cai aqui.
func test_an_arrival_off_the_map_is_seen_only_if_it_comes_to_this_world() -> void:
	var d = Kit.data()
	await d.open()
	var made := _watch([_far(d, "here", "arrival", NOW + 3.0 * 0.01 * S.HOUR_MS, 50.0), _far(d, "there", "arrival", NOW + 3.0 * 0.01 * S.HOUR_MS, 50.0, "outro")], d)
	_run(made[0], made[1], 2.0)
	eq(made[1].falls.keys(), ["here"])
	var nowhere := _far(d, "x", "arrival", NOW, 0.0)
	nowhere.lat = null
	made[1].take({"events": [nowhere]}, 0.0, NOW + 1.0)
	eq(made[1].place_of(made[1].events["x"], NOW), null, "sem lugar dito, não se inventa um")
	d.close()
	await _end(made[0], made[1])


## Quem passeou no espaço enquanto a pedra caía longe não a vê cair de novo na volta.
func test_an_old_impact_off_the_map_does_not_play_on_the_way_back() -> void:
	var d = Kit.data()
	await d.open()
	var made := _watch([_far(d, "rock", "impact", NOW + 0.01 * S.HOUR_MS, 50.0)], d)
	var game = made[0]
	var watch = made[1]
	game.in_space = true
	_run(game, watch, 3.0)
	watch._waiting["rock"] -= int(Watch.WAITS_S * 1000.0) + 1
	_run(game, watch, 1.0)
	game.in_space = false
	_run(game, watch, 1.0)
	eq(watch.falls.size(), 0)
	d.close()
	await _end(game, watch)


func test_what_bursts_in_the_air_leaves_nothing_on_the_ground() -> void:
	var burst := _landing("air", "impact", NOW + 3.0 * 0.01 * S.HOUR_MS)
	burst.data["type"] = "airburst"
	var made := _watch([burst])
	_run(made[0], made[1], 5.0)
	check(made[1].falls["air"].age > 0.0, "estourou")
	eq(made[1].marks, null, "nem cova nem fumaça")
	var show = made[1].falls["air"]
	show.pose(0.1)
	check(show.ball.visible, "e a bola ainda brilha no céu")
	var early: float = show.burst_now()
	show.pose(1.0)
	check(show.burst_now() < early, "apagando-se")
	show.pose(4.0)
	check(not show.ball.visible, "até sumir")
	await _end(made[0], made[1])


static func _hills(height_of: Callable) -> void:
	var corners := PackedFloat32Array()
	for y in 101:
		for x in 101:
			corners.append(height_of.call(x, y) * Grid.cell_meters)
	Grid.use_hills(corners.to_byte_array(), 100, 100)


## A maior distância (u) entre a borda de fora da cova e o chão dali: [enterrada, no ar].
static func _gaps(mark: Dictionary) -> Vector2:
	var out := Vector2.ZERO
	var arrays: Array = mark.crater.mesh.surface_get_arrays(0)
	for i in arrays[Mesh.ARRAY_VERTEX].size():
		var r: float = arrays[Mesh.ARRAY_TEX_UV][i].x
		if r > 0.9 and r < 1.8: # a borda erguida
			continue
		var at: Vector3 = mark.node.position + mark.crater.position + arrays[Mesh.ARRAY_VERTEX][i] * mark.crater.scale
		var over := at.y - Grid.lift_at(at.x, at.z)
		out = Vector2(maxf(out.x, -over), maxf(out.y, over))
	var points: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var index: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	for i in range(0, index.size(), 3): # e o meio de cada triângulo: o chão não fura a cova entre os pontos
		var at: Vector3 = mark.node.position + mark.crater.position + (points[index[i]] + points[index[i + 1]] + points[index[i + 2]]) / 3.0 * mark.crater.scale
		out.x = maxf(out.x, Grid.lift_at(at.x, at.z) - at.y)
	return out


## A cova acompanha a encosta, a pequena e a de várias células, e se reassenta quando o chão ao lado é nivelado.
func test_the_pit_lies_on_the_slope_and_follows_the_ground() -> void:
	for wide in [0.006, 0.030]: # diâmetro: 6 m e 30 m
		_hills(func(x: int, y: int) -> float: return x * 0.15 + 0.4 * sin(y * 0.4))
		var fallen := _landing("rock", "fall", NOW - 1.0e6)
		fallen.data.craterKm = wide
		var made := _watch([fallen])
		var game = made[0]
		var watch = made[1]
		_run(game, watch, 0.2)
		var gaps := _gaps(watch.marks.marks["rock"])
		check(gaps.x <= 0.0 and gaps.y < 0.2, "%s km na encosta: enterrada %s, no ar %s" % [wide, gaps.x, gaps.y])
		_hills(func(x: int, y: int) -> float: return 6.3 if x >= 39 and x <= 42 else x * 0.15) # um lote nivelado ali, com degraus de 0,6 na beira
		watch.relief_changed()
		gaps = _gaps(watch.marks.marks["rock"])
		check(gaps.x <= 0.0 and gaps.y < 0.4, "%s km no chão novo: enterrada %s, no ar %s" % [wide, gaps.x, gaps.y])
		Grid.clear_hills()
		await _end(game, watch)


class FakeApp:
	extends RefCounted
	var _sun := DirectionalLight3D.new()
	var settings = null


## Duas quedas juntas à noite: só uma tem sombra, e a da lua volta ao que era.
func test_two_falls_at_night_give_the_moon_its_shadow_back() -> void:
	var made := _watch([_landing("a", "fall", NOW + 5.0 * 0.01 * S.HOUR_MS), _landing("b", "fall", NOW + 6.0 * 0.01 * S.HOUR_MS)])
	var game = made[0]
	var watch = made[1]
	var app := FakeApp.new()
	app._sun.shadow_normal_bias = 2.0
	game.app = app
	_run(game, watch, 3.0)
	eq(watch.falls.size(), 2)
	eq(watch.falls.values().filter(func(f) -> bool: return f.glare.shadow_enabled).size(), 1, "uma luz com sombra")
	eq(app._sun.shadow_normal_bias, 5.0, "a folga de duas sombras, uma vez só")
	_run(game, watch, 6.0)
	eq(app._sun.shadow_normal_bias, 2.0, "a lua como era, já depois do clarão")
	await _end(game, watch)
	eq(app._sun.shadow_normal_bias, 2.0)
	app._sun.free()


## Pausar no clarão: a cena para, a tela não fica acesa.
func test_the_flash_dies_even_with_the_world_paused() -> void:
	var made := _watch([_landing("rock", "fall", NOW + 3.0 * 0.01 * S.HOUR_MS)])
	var game = made[0]
	var watch = made[1]
	while not watch.falls.has("rock") or watch.falls["rock"].age < 0.0:
		_run(game, watch, DT)
	var fall = watch.falls["rock"]
	_run(game, watch, DT)
	check(game.flashes[-1] > 0.1, "aceso")
	var age: float = fall.age
	game.paused = true
	for _i in 75:
		fall.step(DT)
	eq(fall.age, age, "a cena parou")
	eq(game.flashes[-1], 0.0, "o clarão não")
	check(not fall.glare.visible, "nem a luz dele")
	await _end(game, watch)


## «Reduzir clarões» promete sem clarão nem tremor; e o estrondo obedece ao volume de efeitos.
func test_calm_effects_have_no_shake_and_the_boom_is_an_effect() -> void:
	if AudioServer.get_bus_index("SFX") < 0:
		AudioServer.add_bus()
		AudioServer.set_bus_name(AudioServer.bus_count - 1, "SFX")
	for calm in [true, false]:
		var made := _watch([_landing("rock", "fall", NOW + 3.0 * 0.01 * S.HOUR_MS)])
		made[0].quiet = calm
		_run(made[0], made[1], 5.0)
		eq(made[0].shakes.is_empty(), calm)
		eq(String(made[1].falls["rock"].voice.bus), "SFX")
		await _end(made[0], made[1])


class DesignApp:
	extends RefCounted
	var api = self
	var asked := 0
	func cached_design(_id: int) -> Variant: return null
	func request_design(_id: int) -> void: asked += 1


## O projeto que o servidor não dá não é pedido a cada olhada.
func test_a_design_that_fails_is_not_asked_at_every_look() -> void:
	var app := DesignApp.new()
	var host := Host.new(app)
	for _i in 20:
		host.design(7)
	eq(app.asked, 1)
	host.design(8)
	eq(app.asked, 2, "cada um tem o seu intervalo")
	host._asked[7] = host._asked[7] - Host.ASK_AGAIN_MS
	host.design(7)
	eq(app.asked, 3, "e depois dele pergunta de novo")


## Na vista do mapa a pergunta é por quadro: só o que cai e o que ficou contam, não tudo o que se leu.
func test_the_wood_looks_only_at_what_fell() -> void:
	var made := _watch([_landing("rock", "fall", NOW - 1.0e6)])
	var watch = made[1]
	_run(made[0], watch, 0.2)
	watch.events.clear()
	check(watch.near(Grid.to_world(CELL), 6.0))
	await _end(made[0], watch)


## O passo de captura põe o olho a 1,7 m do chão dali, também na serra.
func test_the_street_eye_stands_on_the_ground() -> void:
	_hills(func(x: int, _y: int) -> float: return x * 0.3)
	var eye: Vector3 = Steps.eye_at(Vector3(40.0, 0.0, 30.0), 1.7)
	check(absf(eye.y - (12.0 + Grid.units(1.7))) < 0.01, "%s" % eye)
	Grid.clear_hills()


## A primeira queda não pode montar nada no quadro dela: todo programa que ela, a chuva e a cova desenham tem de estar no aquecimento.
func test_everything_the_fall_draws_is_ready_before_the_first_one() -> void:
	Warm.kept.clear()
	var holder := Node3D.new()
	tree.root.add_child(holder)
	for item in Warm.steps(holder):
		item.call()
	var ready := holder.get_children().map(func(node: Node) -> Shader: return node.material_override.shader)
	for file in DirAccess.get_files_at("res://shaders/sky"):
		if file.ends_with(".gdshader"):
			check(ready.has(load("res://shaders/sky/" + file)), "%s fica pronto antes" % file)
	var got := _watch([])
	got[1].take({"events": [_landing("a", "impact", NOW + 1000.0, 7)]}, NOW - 1.0, NOW + 1.0e6)
	var show = got[1].show_fall(got[1].events["a"], Vector3(CELL.x, 0.0, CELL.y))
	show.pose(0.1)
	var drawn: Array = show.find_children("*", "MeshInstance3D", true, false)
	check(drawn.size() >= 9, "a bola, o rastro e as sete peças do toque estão em cena (%d)" % drawn.size())
	for node in drawn:
		check(ready.has(node.material_override.shader), "%s já estava pronto" % node.material_override.shader.resource_path)
	eq(Warm.steps(holder).size(), 0, "uma vez por sessão")
	holder.free()
	await _end(got[0], got[1])


func test_only_a_world_with_a_sky_warms_it_up() -> void:
	var got := _watch([])
	got[1].tick(0.01, false)
	await tree.process_frame
	eq(got[0].warmed, 1, "a primeira resposta do céu aquece")
	got[1]._read_at = -INF
	got[1]._read_ms -= Watch.EVERY_MS * 2.0
	got[1].look()
	await tree.process_frame
	eq([got[0].warmed, _calls.size()], [1, 2], "a segunda leitura não repete")
	await _end(got[0], got[1])
	got = _watch([])
	_answer = {"status": 404, "body": null}
	got[1].tick(0.01, false)
	await tree.process_frame
	eq(got[0].warmed, 0, "mundo sem cosmos não paga nada")
	await _end(got[0], got[1])
