extends "res://tests/test_base.gd"
## #597 (AD-406): quem anda na tela anda no passo do motor, de 1× a 300×. A perna chega com saída e chegada ao milissegundo (antes, a
## hora cheia: a ida de 1 min desenhada numa hora e, na chegada de verdade, o resto da rota correndo); quem estava desenhado longe do
## começo da rota (o posto fora do prédio) anda até ela no mesmo passo, sem salto; a chegada do motor antes do fim da caminhada não vira
## corrida; e a troca de célula sem rota anda no passo de quem anda, não em 1 s real fixo (a 1×, 15 m em 1 s = 15 m/s).

const S := preload("res://tests/test_street_life.gd")
const Grid := preload("res://Scenes/grid.gd")

const H := 3600000
const FRAME := 1.0 / 30.0 ## um quadro do vídeo
const WORLD_S := 2.0 ## 60×: 2 s de mundo por quadro


func _leg(id: int, cells: Array, departed_ms: int, arrival_ms: int) -> Dictionary:
	var walker := S.walk_payload(id, cells, 0, 0)
	walker["actionStartedAtMs"] = departed_ms
	walker["routeDepartedAtMs"] = departed_ms
	walker["routeArrivalAtMs"] = arrival_ms
	return walker


func _line(from_x: int, to_x: int, y: int) -> Array:
	var cells: Array = []
	for x in range(from_x, to_x + 1):
		cells.append([x, y])
	return S.xy(cells)


## Avança um quadro de 60× (o relógio da rota é ditado pelo teste) e devolve quanto a pessoa andou nele, em metros.
func _frame(npcs, actor) -> float:
	var before: Vector3 = actor.position
	npcs.clock.tick += WORLD_S / 3600.0
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	return before.distance_to(actor.position) * Grid.cell_meters


func test_the_leg_keeps_the_fraction_of_the_hour_and_walks_at_the_engine_pace() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	var departed := 11 * H + 30 * 60000 # 11:30
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(41, _line(0, 30, 3), departed, departed + 30000)]}))
	var info: Dictionary = app.store.npcs[41]
	check(absf(float(info.departed) - 11.5) < 1e-6 and absf(float(info.arrival) - (11.5 + 30.0 / 3600.0)) < 1e-6,
		"saída e chegada com a fração da hora: %s → %s" % [info.departed, info.arrival])
	var actor = npcs.nodes[41]
	check(actor.walk != null and absf(actor.walk.pace_mps() - 1.5) < 0.01, "45 m em 30 s: 1,5 m/s (veio %s)" % (actor.walk.pace_mps() if actor.walk != null else -1.0))
	npcs.clock.tick = 11.5 + 15.0 / 3600.0
	npcs.advance(0.016, Vector3.ZERO, 40.0, false, false)
	check(absf(actor.position.x - 15.5) < 0.3, "na metade do tempo, na metade da rota (x=%.2f)" % actor.position.x)
	app.queue_free()


func test_a_figure_drawn_away_from_the_route_walks_to_it_and_finishes_after_the_engine_arrival_at_its_pace() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 42}, "location": {"x": 0, "y": 13}, "currentAction": 2,
		"city": {"value": "city-a"}, "actionStartedAtMs": 10 * H}]}))
	var actor = npcs.nodes[42]
	npcs.clock.tick = 11.0
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	# o posto fica 10 células (15 m) ao sul do começo da rota; a perna do motor: 30 células (45 m) em 30 s, da porta
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(42, _line(0, 30, 3), 11 * H, 11 * H + 30000)]}))
	var worst := 0.0
	for i in 15: # até a chegada do motor
		worst = maxf(worst, _frame(npcs, actor))
	check(actor.walk != null and not actor.walk.done, "na chegada do motor ainda anda (o trecho até a rota leva 10 s)")
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 42}, "location": {"x": 30, "y": 3}, "currentAction": 2,
		"city": {"value": "city-a"}, "actionStartedAtMs": 11 * H}]}))
	check(actor.walk != null, "a chegada do motor não corta a caminhada")
	for i in 12:
		worst = maxf(worst, _frame(npcs, actor))
	# 1,5 m/s × 2 s = 3 m por quadro, mais o desvio para a direita da rua; correr (3 m/s) seria 6 m
	check(worst <= 3.4, "nunca mais que o passo da perna por quadro: o maior foi %.2f m" % worst)
	check(actor.walk == null and actor.cell == Vector2i(30, 3), "terminou a rota e entrou na célula da chegada")
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	check(actor.position.distance_to(Grid.to_world(Vector2i(30, 3))) < 0.4, "no lugar da chegada: %s" % actor.position)
	app.queue_free()


func test_a_cell_change_without_route_walks_at_the_walking_pace_at_1x() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 42}, "location": {"x": 0, "y": 3}, "currentAction": 2,
		"city": {"value": "city-a"}, "actionStartedAtMs": 10 * H}]}))
	var actor = npcs.nodes[42]
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	npcs.clock.set_status(11, 1.0 / 3600.0, false) # 1×: uma hora de mundo por hora real
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 42}, "location": {"x": 10, "y": 3}, "currentAction": 2,
		"city": {"value": "city-a"}, "actionStartedAtMs": 11 * H}]}))
	var before: Vector3 = actor.position
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	var meters: float = before.distance_to(actor.position) * Grid.cell_meters
	check(meters > 1.0 and meters < 1.8, "em 1 s a 1×, um passo de gente (~1,4 m), não os 15 m inteiros: %.2f m" % meters)
	app.queue_free()


func test_a_leg_that_reaches_the_drawing_after_the_departure_walks_from_where_the_figure_is() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 43}, "location": {"x": 0, "y": 3}, "currentAction": 2,
		"city": {"value": "city-a"}, "actionStartedAtMs": 10 * H}]}))
	var actor = npcs.nodes[43]
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	npcs.clock.tick = 11.5 + 20.0 / 3600.0 # a perna saiu às 11:30 e chega ao desenho 20 s de mundo depois (a 60×, 1/3 s real)
	var departed := 11 * H + 30 * 60000
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(43, _line(0, 30, 3), departed, departed + 30000)]}))
	var worst := 0.0
	for i in 25:
		worst = maxf(worst, _frame(npcs, actor))
	check(worst <= 3.4, "sem saltar os 30 m que o motor já andou: o maior passo foi %.2f m" % worst)
	check(actor.walk == null or actor.walk.done or actor.position.x > 20.0, "e chega ao fim andando (x=%.2f)" % actor.position.x)
	app.queue_free()


func test_a_figure_off_the_cell_centre_enters_the_route_at_its_pace() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 44}, "location": {"x": 0, "y": 3}, "currentAction": 2,
		"city": {"value": "city-a"}, "actionStartedAtMs": 10 * H}]}))
	var actor = npcs.nodes[44]
	npcs.clock.tick = 11.0
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	actor.position = Grid.to_world(Vector2i(0, 3)) + Vector3(-0.8, 0.0, 0.0) # o lugar no anel da célula (com mais gente), atrás do rumo
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(44, _line(0, 30, 3), 11 * H, 11 * H + 30000)]}))
	var worst := 0.0
	for i in 5:
		worst = maxf(worst, _frame(npcs, actor))
	# antes, o anel até 1,5 célula se desfazia nos primeiros 0,6 célula da rota: 2,8 células (4,2 m) num quadro de 60×
	check(worst <= 3.4, "sai do lugar da célula no passo da perna: o maior passo foi %.2f m" % worst)
	app.queue_free()


## #838: a perna seguinte chega com a pessoa ainda no meio da anterior (o desenho anda atrás do motor). Ela acaba a rota em que está, vira
## a esquina e só então pega a nova; antes ia em linha reta de onde estava até o começo da nova, por dentro das casas da esquina.
func test_the_next_leg_waits_for_the_end_of_the_one_being_walked_instead_of_cutting_the_corner() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 44}, "location": {"x": 0, "y": 3}, "currentAction": 2,
		"city": {"value": "city-a"}, "actionStartedAtMs": 10 * H}]}))
	var actor = npcs.nodes[44]
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	npcs.clock.tick = 11.0
	var first := _line(0, 10, 3) + S.xy(range(4, 14).map(func(y): return [10, y])) # 30 m com a esquina em (10, 3): 20 s
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(44, first, 11 * H, 11 * H + 20000)]}))
	for _i in 3:
		_frame(npcs, actor)
	check(actor.position.x < Grid.to_world(Vector2i(10, 3)).x - 2.0, "ainda antes da esquina: %s" % actor.position)
	var second := _line(10, 20, 13)
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(44, second, 11 * H + 20000, 11 * H + 30000)]}))
	var off := 0.0
	var worst := 0.0
	for _i in 30:
		worst = maxf(worst, _frame(npcs, actor))
		off = maxf(off, _off_route(actor.position, first + second))
	check(off < 0.8, "sempre na rua das duas pernas: saiu %.2f célula" % off)
	check(worst < 3.4, "no passo da perna, sem salto: %.2f m num quadro" % worst)
	check(actor.position.distance_to(Grid.to_world(Vector2i(20, 13))) < 0.5, "chegou: %s" % actor.position)
	app.queue_free()


func _off_route(at: Vector3, cells: Array) -> float:
	var best := INF
	for cell in cells:
		var center := Grid.to_world(Vector2i(int(cell.x), int(cell.y)))
		best = minf(best, Vector2(at.x - center.x, at.z - center.z).length())
	return best
