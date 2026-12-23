extends "res://tests/test_base.gd"
## #653 (AD-418): quem sai junto da mesma porta não anda um dentro do outro. Na abertura da Vila do menu, 26 pares da mesma família faziam a
## mesma rota no mesmo instante, na mesma posição, até o destino. Agora saem um a um: quem espera fica de pé, e a fila segue espaçada.

const S := preload("res://tests/test_street_life.gd")
const Grid := preload("res://Scenes/grid.gd")

const H := 3600000
const FRAME := 1.0 / 30.0
const CLOSE_M := 0.3 ## a mesma medida da gravação (`colados_2s`)


func _leg(id: int, cells: Array, departed_ms: int, arrival_ms: int) -> Dictionary:
	var walker := S.walk_payload(id, cells, 0, 0)
	walker["currentAction"] = 2
	walker["actionStartedAtMs"] = departed_ms
	walker["routeDepartedAtMs"] = departed_ms
	walker["routeArrivalAtMs"] = arrival_ms
	return walker


func _line(to_x: int, y := 3) -> Array:
	var cells: Array = []
	for x in to_x + 1:
		cells.append([x, y])
	return S.xy(cells)


## Anda `seconds` a 1×, 30 qps; devolve o maior tempo seguido (s) de um par a menos de CLOSE_M e guarda em `idle` quem ficou parado de pé.
func _walk(npcs, ids: Array, seconds: float, idle := {}) -> float:
	var close := {}
	var worst := 0.0
	for f in int(seconds / FRAME):
		npcs.clock.tick += FRAME / 3600.0
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		for i in ids.size():
			var a = npcs.nodes[ids[i]]
			if a.walk != null and a.walk.waiting:
				a.pose_now()
				idle[ids[i]] = a._last_effective
			for j in range(i + 1, ids.size()):
				var b = npcs.nodes[ids[j]]
				var gap := Vector2(a.position.x - b.position.x, a.position.z - b.position.z).length() * Grid.cell_meters
				close[Vector2i(i, j)] = close.get(Vector2i(i, j), 0.0) + FRAME if gap < CLOSE_M else 0.0
				worst = maxf(worst, close[Vector2i(i, j)])
	return worst


## Controle: sem a fila, os quatro ficam na mesma posição a rota inteira.
func test_a_family_that_leaves_together_walks_in_file_and_everyone_arrives() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	var ids := [41, 42, 43, 44]
	var home: Array = []
	for id in ids:
		home.append({"id": {"value": id}, "location": {"x": 0, "y": 3}, "currentAction": 2, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H})
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": home}))
	npcs.clock.tick = 11.0
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	var legs: Array = []
	for k in ids.size(): # o de id maior é o mais rápido: vai na frente
		legs.append(_leg(ids[k], _line(20), 11 * H, 11 * H + 24000 - k * 1000))
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": legs}))
	var idle := {}
	var worst := _walk(npcs, ids, 15.0, idle)
	check(worst < 0.5, "ninguém anda dentro de ninguém: o par mais colado ficou %.1f s a menos de 0,3 m" % worst)
	eq(idle, {41: "idle", 42: "idle", 43: "idle"}, "quem espera a vez fica de pé, sem marcar passo")
	check(npcs.nodes[44].position.x > npcs.nodes[41].position.x, "o mais rápido vai na frente")
	_walk(npcs, ids, 16.0)
	for id in ids:
		check(npcs.nodes[id].walk == null or npcs.nodes[id].walk.done, "a pessoa %d chegou" % id)
	app.queue_free()


## A cidade abre com a família já na rua, e um deles (o mais rápido) só é desenhado num quadro depois.
func test_a_family_already_on_the_way_is_drawn_in_file_even_when_one_comes_later() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0 + 6.0 / 3600.0
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(41, _line(20), 11 * H, 11 * H + 24000), _leg(42, _line(20), 11 * H, 11 * H + 24000)]}))
	_walk(npcs, [41, 42], 0.5)
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(43, _line(20), 11 * H, 11 * H + 20000)]}))
	var worst := _walk(npcs, [41, 42, 43], 12.0)
	check(worst < 0.5, "ninguém anda dentro de ninguém: o par mais colado ficou %.1f s a menos de 0,3 m" % worst)
	app.queue_free()


## Vindos de casas diferentes para a mesma roça: o mais rápido alcança o outro na estrada e passa ao lado. Controle: 1 s um dentro do outro.
func test_a_faster_walker_overtakes_beside_and_not_through_the_slower_one() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.tick = 11.0
	var slow := _line(30, 13).slice(2) # sai 2 células (3 m) à frente
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(41, slow, 11 * H, 11 * H + 40000), _leg(42, _line(30, 13), 11 * H, 11 * H + 32000)]}))
	var side := 0.0
	var worst := 0.0
	for i in 28:
		worst = maxf(worst, _walk(npcs, [41, 42], 1.0))
		side = maxf(side, absf(npcs.nodes[42].position.z - Grid.to_world(Vector2i(0, 13)).z))
	check(npcs.nodes[42].position.x > npcs.nodes[41].position.x + 0.5, "o mais rápido passou")
	check(worst < 0.5, "sem atravessar o outro: %.1f s a menos de 0,3 m" % worst)
	check(side < 0.5, "sem sair da célula da rua: %.2f célula do meio" % side)
	app.queue_free()
