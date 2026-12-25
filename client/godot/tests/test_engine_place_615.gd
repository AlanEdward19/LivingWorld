extends "res://tests/test_base.gd"
## #615: a pessoa é desenhada onde o motor a tem. O atraso de quem começou a rota tarde (o delta demorado, o trecho até ela) some num passo
## mais vivo, sem salto; antes ficava até o fim da rota. E a ida da entrada ao posto segue as horas do motor (`postDepartedAtMs`/`postArrivalAtMs`).

const S := preload("res://tests/test_street_life.gd")
const L := preload("res://tests/test_leaving_together_653.gd")
const Grid := preload("res://Scenes/grid.gd")
const RouteWalk := preload("res://Scenes/route_walk.gd")

const H := 3600000
const FRAME := 1.0 / 30.0
const ONE_X := 1.0 / 3600.0
const DOOR := Vector2i(6, 13)
const POST := Vector2i(36, 13)
const WALK_MS := 32000 ## 45 m a 1,4 m/s


func _worker(id: int, cell: Vector2i, timed := true) -> Dictionary:
	var body := {"id": {"value": id}, "location": {"x": cell.x, "y": cell.y}, "currentAction": 2, "city": {"value": "city-a"}, "actionStartedAtMs": 11 * H}
	if cell == POST:
		body["postRoute"] = [{"x": DOOR.x, "y": DOOR.y}, {"x": POST.x, "y": POST.y}]
		if timed:
			body["postDepartedAtMs"] = 11 * H
			body["postArrivalAtMs"] = 11 * H + WALK_MS
	return body


## Onde o motor tem quem anda da porta ao posto, em x.
func _engine_x(tick: float) -> float:
	return Grid.to_world(DOOR).x + clampf((tick - 11.0) * H / WALK_MS, 0.0, 1.0) * (POST.x - DOOR.x)


func _advance(npcs, who: int, seconds: float) -> float:
	var hop := 0.0
	for f in int(seconds / FRAME):
		var before: Vector3 = npcs.nodes[who].position
		npcs.advance(FRAME, Vector3.ZERO, 60.0, false, false)
		hop = maxf(hop, npcs.ground_meters(before, npcs.nodes[who].position))
	return hop


func test_the_way_to_the_post_keeps_the_hours_of_the_engine() -> void:
	for timed in [true, false]: # controle: sem as horas, a perna é do cliente e nasce quando o delta chega
		var app = await S.city_app(tree)
		var npcs = app.world_view.npcs
		npcs.clock.set_status(11.0, ONE_X, false)
		app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_worker(60, DOOR)]}))
		npcs.advance(FRAME, Vector3.ZERO, 60.0, false, false)
		npcs.clock.tick = 11.0 + 3.0 * ONE_X # o delta chega 3 s de mundo depois
		app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_worker(60, POST, timed)]}))
		check(npcs.nodes[60].walk != null and npcs.nodes[60].walk.own != timed, "a perna é do motor" if timed else "controle: do cliente")
		var hop := _advance(npcs, 60, 26.0)
		var off: float = absf(npcs.nodes[60].position.x - _engine_x(npcs.clock.tick)) * Grid.cell_meters
		check(hop < 0.09, "nenhum salto: %.3f m num quadro" % hop)
		if timed:
			check(off < 1.0, "junto do motor: %.2f m" % off)
		else:
			check(off > 3.0, "controle: atrás dele até o fim: %.2f m" % off)
		app.queue_free()


func test_who_opens_the_city_halfway_sees_them_where_the_engine_has_them() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.set_status(11.0 + 16.0 * ONE_X, ONE_X, false)
	npcs.clock.tick = 11.0 + 16.0 * ONE_X
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_worker(60, POST)]}))
	var actor = npcs.nodes[60]
	check(absf(actor.position.x - _engine_x(npcs.clock.tick)) * Grid.cell_meters < 1.0, "a meio caminho (%.1f)" % actor.position.x)
	_advance(npcs, 60, 20.0)
	eq(Grid.to_cell(actor.position), POST, "e chega ao posto")
	app.queue_free()


## O relógio da rota: saiu `late` s depois do motor; o passo nunca passa de 1,15 vezes o da perna e o atraso acaba. Com o código antigo a
## distância era a mesma do começo ao fim.
func test_a_late_start_is_recovered_at_a_brisk_pace() -> void:
	var cells: Array = []
	for x in range(0, 61):
		cells.append(Vector2i(x, 3))
	var walk = RouteWalk.new()
	check(walk.setup(cells, 11.0, 11.0 + 60.0 * ONE_X, Grid.to_world(cells[0])), "rota de 60 células em 60 s")
	walk.hold(11.0 + 5.0 * ONE_X)
	var last := 0.0
	var fastest := 0.0
	var off := 0.0
	for f in range(int(5.0 / FRAME), int(50.0 / FRAME)):
		walk.step(11.0 + f * FRAME * ONE_X)
		fastest = maxf(fastest, (walk._walked - last) / FRAME)
		last = walk._walked
		off = f * FRAME - walk._walked
	check(off < RouteWalk.SLACK + 0.01, "aos 50 s já está no ponto do motor (faltam %.2f células)" % off)
	check(fastest < 1.15, "sem correr: %.2f do passo" % fastest)
	walk.from_tick = walk.due - 5.0 * ONE_X # adiantado (o relógio voltou com ele à vista): anda mais calmo, nunca para trás
	walk.early = 5.0 * ONE_X
	var back := 0.0
	last = -1.0
	for f in range(int(50.0 / FRAME) + 1, int(58.0 / FRAME)):
		walk.step(11.0 + f * FRAME * ONE_X)
		if last >= 0.0:
			back = minf(back, walk._walked - last)
		last = walk._walked
	check(back >= 0.0 and walk.early < 5.0 * ONE_X, "a dianteira diminui sem recuar (%.4f)" % back)


## Fim do pulo do tempo: a perna nasceu com o relógio 37 s à frente do motor (`hold`) e ele voltou. Antes, a pessoa ficava 37 s de pé na porta
## enquanto o motor já a tinha no destino.
func test_who_was_held_by_a_clock_ahead_leaves_with_the_engine() -> void:
	var walk := _long_walk()
	walk.hold(11.0 + 37.0 * ONE_X)
	walk.rewind()
	walk.step(11.0 + 10.0 * ONE_X)
	check(absf(walk._walked - 10.0) < 0.01, "aos 10 s andou %.1f células, como no motor" % walk._walked)


## De 60× para 1× com a pessoa à vista ela fica à frente do motor: quase para até ele a alcançar; antes levava a rota inteira.
func test_who_is_ahead_waits_for_the_engine_without_walking_back() -> void:
	var walk := _long_walk()
	walk.step(11.0 + 20.0 * ONE_X)
	walk.from_tick -= 19.0 * ONE_X
	walk.early = 19.0 * ONE_X
	var back := 0.0
	var last := -1.0
	for f in range(int(20.0 / FRAME) + 1, int(47.0 / FRAME)):
		walk.step(11.0 + f * FRAME * ONE_X)
		back = minf(back, walk._walked - last) if last >= 0.0 else back
		last = walk._walked
	check(back >= 0.0, "nunca anda para trás (%.4f)" % back)
	check(absf(last - 47.0) < 0.5, "27 s depois está com o motor (%.1f de 47)" % last)


## Quem esperou por alguém no vão aperta o passo depois, sem correr: recupera 6 s em menos de 20.
func test_who_waited_for_someone_makes_up_for_it() -> void:
	var walk := _long_walk()
	walk.step(11.0 + 5.0 * ONE_X)
	walk.stand(6.0 * ONE_X)
	var fastest := 0.0
	var last := -1.0
	for f in range(int(5.0 / FRAME) + 1, int(30.0 / FRAME)):
		walk.step(11.0 + f * FRAME * ONE_X)
		fastest = maxf(fastest, (walk._walked - last) / FRAME) if last >= 0.0 else fastest
		last = walk._walked
	check(absf(last - 30.0) < 0.5, "aos 30 s está com o motor (%.1f)" % last)
	check(fastest < 1.6, "sem correr: %.2f do passo" % fastest)


func _long_walk() -> RouteWalk:
	var cells: Array = []
	for x in range(0, 61):
		cells.append(Vector2i(x, 3))
	var walk := RouteWalk.new()
	walk.setup(cells, 11.0, 11.0 + 60.0 * ONE_X, Grid.to_world(cells[0]))
	return walk
