extends "res://tests/test_base.gd"
## #653: quem chega ao trabalho anda da entrada ao posto pelo caminho do motor (`npc.postRoute`), desvia-se de quem está no meio e volta por ele.
## Antes a rota acabava na entrada e o cliente ia num passo só, em linha reta, até o posto: 9–47 m por dentro de gente e de prédio.

const S := preload("res://tests/test_street_life.gd")
const L := preload("res://tests/test_leaving_together_653.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const Parse := preload("res://Store/observable_parse.gd")

const H := 3600000
const FRAME := 1.0 / 30.0
const ONE_X := 1.0 / 3600.0
const DOOR := Vector2i(6, 13)
const POST := Vector2i(20, 17)
const CORNERS := [Vector2i(6, 13), Vector2i(9, 13), Vector2i(13, 17), Vector2i(20, 17)] ## por fora do prédio de (11..16, 11..14)


func _at(id: int, cell: Vector2i, action := 5, post: Array = [], started := 10 * H) -> Dictionary:
	var body := {"id": {"value": id}, "location": {"x": cell.x, "y": cell.y}, "currentAction": action, "city": {"value": "city-a"}, "actionStartedAtMs": started}
	if not post.is_empty():
		body["postRoute"] = post.map(func(c: Vector2i) -> Dictionary: return {"x": c.x, "y": c.y})
	return body


func _barn() -> Array:
	var cells: Array = []
	for x in range(11, 17):
		for y in range(11, 15):
			cells.append(Vector2i(x, y))
	return cells


func _town(npcs, cells: Array) -> void:
	npcs.room.walls = {}
	for cell in cells:
		npcs.room.walls[cell] = 900
	npcs.room.forget()


func _open(app) -> Object:
	var npcs = app.world_view.npcs
	npcs.clock.set_status(11.0, ONE_X, false)
	return npcs


func _send(app, bodies: Array) -> void:
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": bodies}))


## Anda `seconds` a 1×. {near: a menor distância (m) de qualquer par, em todo quadro; pair; wall: quanto o corpo de `who` entrou nas células
## `cells`; hop: o maior passo (m) dele num quadro}.
func _run(npcs, who: int, seconds: float, cells: Array = []) -> Dictionary:
	var out := {"near": INF, "pair": "", "wall": 0.0, "hop": 0.0}
	var helper = L.new()
	var ids: Array = npcs.nodes.keys()
	for f in int(seconds / FRAME):
		var before: Vector3 = npcs.nodes[who].position
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		out.hop = maxf(out.hop, Vector2(npcs.nodes[who].position.x - before.x, npcs.nodes[who].position.z - before.z).length() * Grid.cell_meters)
		if not cells.is_empty():
			out.wall = maxf(out.wall, helper._inside(npcs.nodes[who], cells))
		for i in ids.size():
			for j in range(i + 1, ids.size()):
				var a: Vector3 = npcs.nodes[ids[i]].position
				var b: Vector3 = npcs.nodes[ids[j]].position
				var gap := Vector2(a.x - b.x, a.z - b.z).length() * Grid.cell_meters
				if gap < out.near:
					out.near = gap
					out.pair = "%d|%d aos %.1f s" % [ids[i], ids[j], f * FRAME]
	return out


func test_only_the_corners_travel_and_the_cells_between_them_come_back() -> void:
	var cells := Parse.post_route([{"x": 2, "y": 3}, {"x": 4, "y": 3}, {"x": 6, "y": 1}])
	eq(cells, [Vector2i(2, 3), Vector2i(3, 3), Vector2i(4, 3), Vector2i(5, 2), Vector2i(6, 1)], "reto e depois na diagonal")
	eq(Parse.post_route(null), [], "sem posto longe, sem caminho")


## Chega à entrada, dá a volta no celeiro até o posto, passa por duas pessoas paradas no caminho e volta. Controle: em linha reta entra no
## celeiro e passa por dentro delas.
func test_who_works_away_from_the_door_walks_there_and_back_without_crossing_a_building_or_a_person() -> void:
	var app = await S.city_app(tree)
	var npcs = _open(app)
	_town(npcs, _barn())
	_send(app, [_at(60, DOOR), _at(61, Vector2i(16, 17)), _at(62, Vector2i(8, 13))])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	var worker = npcs.nodes[60]
	_send(app, [_at(60, POST, 2, CORNERS, 11 * H)])
	var got := _run(npcs, 60, 26.0, _barn())
	check(worker.position.distance_to(Grid.to_world(POST) + worker.spread) < 0.05, "chegou ao posto (%s)" % worker.position)
	check(got.near >= 0.45, "na ida ninguém passa por dentro de ninguém: %.2f m, %s" % [got.near, got.pair])
	check(got.wall <= 0.0, "na ida não entra no celeiro (%.2f m)" % got.wall)
	check(got.hop < 0.12, "nenhum salto: %.2f m num quadro" % got.hop)
	var leg: Dictionary = L.new()._leg(60, S.xy([[6, 13], [5, 13], [4, 13], [3, 13], [2, 13]]), roundi(npcs.clock.tick * H), roundi(npcs.clock.tick * H) + 4300)
	_send(app, [leg])
	got = _run(npcs, 60, 34.0, _barn())
	check(worker.position.distance_to(Grid.to_world(Vector2i(2, 13))) < 1.0, "saiu pela entrada e chegou ao fim da viagem (%s)" % worker.position)
	check(got.near >= 0.45, "na volta ninguém passa por dentro de ninguém: %.2f m, %s" % [got.near, got.pair])
	check(got.wall <= 0.0, "na volta não entra no celeiro (%.2f m)" % got.wall)
	check(got.hop < 0.12, "nenhum salto na volta: %.2f m num quadro" % got.hop)
	app.queue_free()


## Chamado de volta à entrada no meio da ida: volta por onde veio, sem ir antes até o posto.
func test_who_is_called_back_halfway_turns_round() -> void:
	var app = await S.city_app(tree)
	var npcs = _open(app)
	_town(npcs, _barn())
	_send(app, [_at(60, DOOR)])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	_send(app, [_at(60, POST, 2, CORNERS, 11 * H)])
	_run(npcs, 60, 9.0)
	var far: float = npcs.nodes[60].position.x
	_send(app, [_at(60, DOOR, 5, [], 11 * H)])
	var got := _run(npcs, 60, 13.0, _barn())
	check(far > 10.0 and far < 18.0, "estava a meio (%.1f)" % far)
	check(npcs.nodes[60].position.distance_to(Grid.to_world(DOOR)) < 0.6, "voltou à entrada (%s)" % npcs.nodes[60].position)
	check(got.wall <= 0.0 and got.hop < 0.12, "por fora do celeiro e sem salto (%.2f, %.2f)" % [got.wall, got.hop])
	app.queue_free()


## O mundo aberto com a pessoa já no posto: aparece lá, não sai andando da entrada.
func test_a_world_opened_with_someone_at_the_post_shows_them_there() -> void:
	var app = await S.city_app(tree)
	var npcs = _open(app)
	_send(app, [_at(60, POST, 2, CORNERS)])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	eq(Grid.to_cell(npcs.nodes[60].position), POST, "no posto")
	check(npcs.nodes[60].walk == null, "parado")
	app.queue_free()


## Quem dá um passo curto (sem rota) está na lista de quem se contorna. Controle: fora dela, quem passa pela rua atravessa-o.
func test_who_walks_the_street_goes_around_someone_in_the_middle_of_a_short_step() -> void:
	var app = await S.city_app(tree)
	var npcs = _open(app)
	_send(app, [_at(70, Vector2i(9, 13)), L.new()._leg(71, S.xy(range(2, 17).map(func(x: int) -> Array: return [x, 13])), 11 * H, 11 * H + 14 * 1070)])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	npcs.nodes[70].move_to(Vector2i(10, 13), 14.0) # um passo lento (quem carrega peso) no meio da rua
	var got := _run(npcs, 71, 13.0)
	check(got.near >= 0.45, "passa ao lado: %.2f m, %s" % [got.near, got.pair])
	app.queue_free()


## Quem já tem rota e espera na célula a vez de sair ainda ocupa o lugar: quem chega fica ao lado. Controle: os dois no centro, a 0,00 m.
func test_who_arrives_where_someone_waits_to_leave_stands_beside_and_not_inside() -> void:
	var app = await S.city_app(tree)
	var npcs = _open(app)
	_send(app, [_at(80, DOOR), _at(81, DOOR + Vector2i(0, 1))])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	var late: int = 11 * H + 20000 # sai daqui a 20 s
	_send(app, [L.new()._leg(80, S.xy([[6, 13], [5, 13], [4, 13], [3, 13]]), late, late + 3200)])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	check(npcs.nodes[80].walk.waiting, "à espera da vez")
	_send(app, [_at(81, DOOR, 5, [], 11 * H)])
	_run(npcs, 81, 5.0)
	var a: Vector3 = npcs.nodes[80].position
	var b: Vector3 = npcs.nodes[81].position
	var gap := Vector2(a.x - b.x, a.z - b.z).length() * Grid.cell_meters
	check(gap >= 0.45, "um ao lado do outro: %.2f m" % gap)
	_run(npcs, 80, 18.0)
	check(not npcs._departing.has(80) and not npcs.cell_members.get(DOOR, []).has(80), "quando anda, deixa o lugar")
	app.queue_free()
