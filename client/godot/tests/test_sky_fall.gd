extends "res://tests/test_base.gd"
## #904: a queda, a chuva e o que fica no chão, vistos da rua: no lugar e na hora do motor, com o som depois do clarão, e nada quando nada acontece.

const S := preload("res://Scenes/sky/sky_math.gd")
const Watch := preload("res://Scenes/sky/sky_watch.gd")
const FakeHost := preload("res://tests/fake_sky_host.gd")
const Kit := preload("res://tests/cosmos_kit.gd")
const Grid := preload("res://Scenes/grid.gd")
const Items := preload("res://Scenes/render/item_renderer.gd")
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
