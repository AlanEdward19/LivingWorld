extends "res://tests/test_base.gd"
## #838: depois de uma resposta demorada, os deltas que esperavam (252 em 50 s) entravam todos no mesmo quadro: mais de 130 ms parado.
## Entram em fatias, em ordem. Aqui a fatia corta por quantidade de deltas, não por tempo: o teste não depende da máquina.

const CursorStream := preload("res://Contract/cursor_stream.gd")
const WorldStore := preload("res://Store/world_store.gd")
const Slow := preload("res://tests/test_slow_server_679.gd")
const S := preload("res://tests/test_street_life.gd")
const O := preload("res://tests/observable_fixtures.gd")
const Grid := preload("res://Scenes/grid.gd")

const H := 3600000


## [stream, server, quadros]: cada item de `quadros` é [quadro do servidor, sequência] de um delta aplicado, ou [quadro, "snapshot"].
func _client(per_slice: int) -> Array:
	var server := Slow.SlowServer.new()
	var stream = CursorStream.new(server, tree)
	stream.validate_shapes = false
	stream.sleeper = func(seconds: float) -> void: await server.wait(ceili(seconds * 1000.0 / Slow.SlowServer.FRAME_MS))
	stream.now_ms = server.now_ms
	stream.next_frame = func() -> void: await server.wait(1)
	stream.slice_full = func(applied: int, _started: int, _ms: float) -> bool: return applied >= per_slice
	var seen: Array = []
	stream.snapshot_received.connect(func(_e): seen.append([server.frame, "snapshot"]))
	stream.delta_applied.connect(func(e): seen.append([server.frame, int(e.toCursor.sequence)]))
	stream.subscribe("City", "c-1")
	for _i in server.latency + 2:
		server.step()
	seen.clear()
	return [stream, server, seen]


## Uma lacuna, e `count` deltas chegam antes de a resposta voltar.
func _late_answer(server, count: int) -> void:
	server.latency = count + 2
	server.sequence += 1
	for _i in count:
		server.publish()
		server.step()
	server.latency = 12


func _most_in_a_frame(seen: Array) -> int:
	var by_frame := {}
	for entry in seen:
		by_frame[entry[0]] = int(by_frame.get(entry[0], 0)) + 1
	return by_frame.values().max()


func test_the_deltas_that_waited_enter_in_order_a_few_per_frame() -> void:
	var made := _client(8)
	var stream = made[0]
	var server = made[1]
	var seen: Array = made[2]
	_late_answer(server, 252)
	eq(seen.size(), 0, "nada entra antes da resposta")
	for i in 60: # o mundo segue publicando enquanto a fila escoa
		if i % 6 == 0:
			server.publish()
		server.step()
	eq(_most_in_a_frame(seen), 8, "no máximo uma fatia por quadro")
	eq(seen.map(func(e): return e[1]), range(server.sequence - seen.size() + 1, server.sequence + 1), "todos, uma vez, em ordem")
	check(seen.size() >= 253, "a lacuna, os que esperavam e os que chegaram no meio: %d" % seen.size())
	eq(int(stream.cursor.sequence), server.sequence, "em dia")
	eq(server.asked, {"subscribe": 1, "replay": 1}, "sem snapshot")
	server.publish()
	eq(int(stream.cursor.sequence), server.sequence, "em dia, o delta entra na hora, sem esperar quadro")


func test_changing_scope_between_two_slices_drops_the_rest() -> void:
	var made := _client(8)
	var stream = made[0]
	var server = made[1]
	var seen: Array = made[2]
	_late_answer(server, 100)
	for _i in 5:
		server.step()
	check(seen.size() > 0 and seen.size() < 100, "no meio da fila: %d" % seen.size())
	seen.clear()
	stream.subscribe("World")
	for _i in 60:
		server.step()
	eq(seen.map(func(e): return e[1]), ["snapshot"], "nenhum delta do escopo antigo")
	eq(server.open_channels().size(), 1)
	eq(stream.state, "online")


func test_a_channel_that_falls_between_two_slices_takes_a_snapshot_read_after_it() -> void:
	var made := _client(8)
	var stream = made[0]
	var server = made[1]
	_late_answer(server, 100)
	for _i in 5:
		server.step()
	server.open_channels()[0].drop()
	var fell: int = server.frame
	for _i in 100:
		server.step()
	check(server.snapshot_read_at > fell, "snapshot lido depois da queda")
	eq(server.open_channels().size(), 1)
	eq(int(stream.cursor.sequence), server.sequence, "em dia")
	eq(stream.state, "online")


## Alcançar delta a delta levaria mais do que um retrato novo: passados 2 s com mais da metade por entrar, vem o retrato (um só).
func test_a_queue_too_long_to_catch_up_takes_one_snapshot() -> void:
	var made := _client(1)
	var stream = made[0]
	var server = made[1]
	var seen: Array = made[2]
	server.sequence += 1000 # o replay traz mil
	server.publish()
	for _i in 200:
		server.step()
	eq(server.asked, {"subscribe": 2, "replay": 1}, "um retrato novo")
	check(seen.size() < 100, "desistiu em ~2 s: %d deltas" % seen.size())
	eq(int(stream.cursor.sequence), server.sequence, "em dia")


## Faltando menos do que já entrou, acaba a fila: o servidor lento não é incomodado de novo.
func test_a_queue_almost_done_after_the_limit_is_finished_without_a_snapshot() -> void:
	var made := _client(1)
	var stream = made[0]
	var server = made[1]
	server.sequence += 100
	server.publish()
	for _i in 150:
		server.step()
	eq(server.asked, {"subscribe": 1, "replay": 1})
	eq(int(stream.cursor.sequence), server.sequence, "em dia")


# ---- a store: uma fatia avisa uma vez, e o mundo termina igual ao da aplicação um a um ----

func _person(id: int, x: int, action: int, extra: Dictionary = {}) -> Dictionary:
	var body := {"id": {"value": id}, "location": {"x": x, "y": 3}, "currentAction": action, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H}
	body.merge(extra, true)
	return body


func _story() -> Array:
	var deltas: Array = []
	for i in 12:
		deltas.append(S.delta(10 + i / 6, {
			"npcUpserts": [_person(41, i % 6, i % 3, {"observable": O.observable("Rui", {"ageYears": 30 + i})}), _person(42, 5 - i % 6, 2)],
			"npcRemoved": [{"value": 42}] if i == 7 else [], # recomeço: no mesmo delta em que vem inteira, não é saída
			"cropUpserts": [O.crop(70, "growing", 5, 5, {"fraction": i / 12.0})],
			"indicators": [{"key": "food", "value": float(i)}],
		}))
	deltas.append(S.delta(12, {"npcRemoved": [{"value": 42}]})) # sai no fim, com aviso pendente
	return deltas


func _told_by(store) -> Dictionary:
	var told := {}
	for what in ["npc_changed", "npc_observed", "npc_removed", "crops_changed"]:
		var count := func(_a = null, _b = null, _c = null, _d = null) -> void: told[what] = int(told.get(what, 0)) + 1
		store.connect(what, count)
	return told


func _city_store():
	var store = WorldStore.new()
	store.apply_snapshot(O.city())
	return store


func test_a_slice_leaves_the_same_world_and_warns_once_per_person_and_layer() -> void:
	var one_by_one = _city_store()
	var sliced = _city_store()
	var live := _told_by(one_by_one)
	var told := _told_by(sliced)
	for envelope in _story():
		one_by_one.apply_delta(envelope.duplicate(true))
	sliced.burst.hold(sliced, true)
	for envelope in _story():
		sliced.apply_delta(envelope.duplicate(true))
	eq(told.get("npc_changed", 0), 0, "durante a fatia ninguém redesenha")
	sliced.burst.hold(sliced, false)
	for part in ["npcs", "crops", "city", "names", "last_tick", "buildings", "building_states"]:
		eq(sliced.get(part), one_by_one.get(part), "%s igual" % part)
	eq(live.npc_changed, 24, "em dia, um aviso por mudança")
	eq(told, {"npc_changed": 1, "npc_observed": 1, "npc_removed": 1, "crops_changed": 1}, "na fatia, um por pessoa e por camada; quem saiu não volta")
	sliced.apply_delta(S.delta(12, {"npcUpserts": [_person(41, 2, 1)]}))
	eq(told.npc_changed, 2, "depois da fatia o aviso volta a sair na hora")


# ---- a pessoa na rua ----

func _leg(cells: Array, departed: int, arrival: int) -> Dictionary:
	var walker := S.walk_payload(43, S.xy(cells), 0, 0)
	walker.merge({"actionStartedAtMs": departed, "routeDepartedAtMs": departed, "routeArrivalAtMs": arrival}, true)
	return walker


## Na fatia a pessoa saiu, chegou e saiu de novo, para outro lado. Ela anda as duas pernas, no passo dela: em linha reta do lugar em que
## estava até o fim, ou até o começo da segunda, atravessaria as casas da esquina.
func test_who_left_arrived_and_left_again_while_waiting_walks_both_legs() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_person(43, 0, 2)]}))
	var actor = npcs.nodes[43]
	npcs.advance(1.0, Vector3.ZERO, 40.0, false, false)
	npcs.clock.tick = 11.0 + 45.0 / 3600.0
	var first: Array = []
	for x in 11:
		first.append([x, 3])
	for y in range(4, 14):
		first.append([10, y]) # a esquina: (10, 3)
	var second: Array = []
	for x in range(10, 21):
		second.append([x, 13])
	app.stream.burst.emit(true)
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(first, 11 * H, 11 * H + 20000)]}))
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_person(43, 10, 2, {"location": {"x": 10, "y": 13}, "actionStartedAtMs": 11 * H + 20000})]}))
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_leg(second, 11 * H + 40000, 11 * H + 50000)]}))
	app.stream.burst.emit(false)
	var worst_step := 0.0
	var worst_off := 0.0
	for _i in 40:
		var before: Vector3 = actor.position
		npcs.clock.tick += 2.0 / 3600.0
		npcs.advance(1.0 / 30.0, Vector3.ZERO, 40.0, false, false)
		worst_step = maxf(worst_step, before.distance_to(actor.position) * Grid.cell_meters)
		worst_off = maxf(worst_off, _off_street(actor.position, first + second))
	check(worst_off < 0.8, "sempre na rua das duas pernas: saiu %.2f célula" % worst_off)
	check(worst_step < 3.4, "no passo, sem salto: %.2f m num quadro" % worst_step)
	check(actor.position.distance_to(Grid.to_world(Vector2i(20, 13))) < 0.5, "chegou: %s" % actor.position)
	app.queue_free()


func _off_street(at: Vector3, cells: Array) -> float:
	var best := INF
	for cell in cells:
		var center := Grid.to_world(Vector2i(cell[0], cell[1]))
		best = minf(best, Vector2(at.x - center.x, at.z - center.z).length())
	return best
