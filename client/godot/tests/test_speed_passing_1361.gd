extends "res://tests/test_base.gd"
## #1361: quem está na rua vê outro corredor passar. O corpo solto de outro jogador chega como células, uma a cada 0,2 s de mundo, sem rota: o desenho o levava no
## passo de quem caminha, a corrida acabava com ele ainda no começo da rua e ninguém via nada. Jogador ou não, a mesma passagem.

const S := preload("res://tests/test_street_life.gd")
const O := preload("res://tests/observable_fixtures.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")

const H := 3600000
const FRAME := 1.0 / 60.0
const EVERY := 12 ## quadros entre dois avisos do motor
const WHO := 60

var _ms := 0.0 ## o que o mundo já andou


func _open(app) -> Object:
	var npcs = app.world_view.npcs
	_ms = 0.0
	npcs.clock.set_status(11.0, 1.0 / 3600.0, false)
	return npcs


func _tell(app, cell: Vector2i, blur: bool, extra := {}) -> void:
	var body := {"id": {"value": WHO}, "location": {"x": cell.x, "y": cell.y}, "currentAction": 5, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H,
		"observable": O.observable("Rui", {"blur": true} if blur else {})}
	body.merge(extra, true)
	var envelope := S.delta(11, {"npcUpserts": [body]})
	envelope.payload.atMs = 11 * H + int(_ms)
	app.stream.delta_applied.emit(envelope)


## Corre `path` (células por aviso) e devolve o que se viu: {behind: o maior atraso (células), drawn: quadros com a passagem à vista, fast, hop, wall}.
func _watch(app, npcs, path: Array, walls := {}) -> Dictionary:
	var out := {"behind": 0.0, "drawn": 0, "frames": 0, "hop": 0.0, "wall": 0, "whole": 0}
	var actor = npcs.nodes[WHO]
	for i in path.size():
		_tell(app, path[i], i < path.size() - 1)
		for f in EVERY:
			var was: Vector3 = actor.position
			_frame(npcs)
			out.hop = maxf(out.hop, was.distance_to(actor.position) / Grid.CELL)
			out.wall += int(walls.has(Grid.to_cell(actor.position)))
			if i > 1 and i < path.size() - 1:
				out.frames += 1
				var seen: bool = npcs.streaks != null and (npcs.streaks.drawn(WHO) > 0 or npcs.streaks.marked() > 0)
				out.drawn += int(seen)
				out.whole += int(actor._body.visible)
		out.behind = maxf(out.behind, actor.position.distance_to(Grid.to_world(path[i])) / Grid.CELL)
	return out


func _frame(npcs) -> void:
	_ms += FRAME * 1000.0
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)


func _start(app, npcs, at: Vector2i) -> void:
	_tell(app, at, false)
	_frame(npcs)


func test_another_player_is_seen_passing_at_every_speed() -> void:
	for mps: float in [37.0, 73.0, 87.0, 280.0, 3000.0]:
		var app = await S.city_app(tree)
		var npcs = _open(app)
		_start(app, npcs, Vector2i(3, 3))
		var by := mps * EVERY * FRAME / Grid.cell_meters
		var path: Array = []
		for i in 8:
			path.append(Vector2i(3 + roundi(by * (i + 1)), 3))
		var got := _watch(app, npcs, path)
		check(got.behind < by * 0.6 + 1.0, "%d m/s: atrás do motor %.1f células de %.1f por aviso" % [mps, got.behind, by])
		check(got.hop < by / EVERY * 2.5 + 0.2, "%d m/s: sem saltos, o maior quadro %.2f células" % [mps, got.hop])
		eq(got.drawn, got.frames, "%d m/s: a passagem à vista em todos os quadros" % mps)
		eq(got.whole, 0, "%d m/s: o olho comum não vê o corpo inteiro" % mps)
		check(npcs.streaks == null or not npcs.streaks._runs.has(WHO) or npcs.streaks._runs[WHO].trail == null or npcs.streaks._runs[WHO].trail._points.size() > 2, "o rastro ficou")
		for i in 40:
			_frame(npcs)
		check(npcs.nodes[WHO]._body.visible and not npcs.nodes[WHO].blurred, "%d m/s: parou e volta a ser visto" % mps)
		check(npcs.nodes[WHO].position.distance_to(Grid.to_world(path[-1])) < Grid.CELL, "onde o motor o deixou")
		check(npcs._dashed.size() <= 1, "nada se acumula")
		app.queue_free()


func test_an_npc_running_alone_leaves_the_same_passage() -> void:
	var app = await S.city_app(tree)
	var npcs = _open(app)
	_start(app, npcs, Vector2i(0, 3))
	var cells: Array = []
	for x in 101:
		cells.append({"x": x, "y": 3})
	var ms := int(100 * Grid.cell_meters / 87.0 * 1000.0)
	_tell(app, Vector2i(0, 3), true, {"currentAction": 1, "route": cells, "actionStartedAtMs": 11 * H, "routeDepartedAtMs": 11 * H, "routeArrivalAtMs": 11 * H + ms})
	var drawn := 0
	var frames := int(ms / 1000.0 / FRAME) - 20
	for f in frames:
		_frame(npcs)
		drawn += int(f > 10 and npcs.streaks != null and (npcs.streaks.drawn(WHO) > 0 or npcs.streaks.marked() > 0))
	eq(drawn, frames - 11, "o borrão e o rastro em todos os quadros")
	check(npcs.nodes[WHO].position.x > 60.0, "e ele andou: %.1f" % npcs.nodes[WHO].position.x)
	app.queue_free()


func test_a_runner_who_turned_a_corner_between_two_tellings_does_not_cut_the_house() -> void:
	var app = await S.city_app(tree)
	var npcs = _open(app)
	var walls := {}
	for x in range(5, 15):
		for y in range(5, 15):
			walls[Vector2i(x, y)] = 900
	npcs.room.walls = walls
	npcs.room.forget()
	_start(app, npcs, Vector2i(3, 3))
	var got := _watch(app, npcs, [Vector2i(3, 9), Vector2i(3, 16), Vector2i(12, 16), Vector2i(20, 16), Vector2i(20, 8), Vector2i(20, 3)], walls)
	eq(got.wall, 0, "quadros por dentro da casa")
	app.queue_free()
