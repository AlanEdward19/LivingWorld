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
const CORNERS := [Vector2i(6, 13), Vector2i(9, 13), Vector2i(13, 17), Vector2i(20, 17)] ## por fora do prédio de (14..18, 11..15); a reta passa por ele e por (13, 15)


func _at(id: int, cell: Vector2i, action := 5, post: Array = [], started := 10 * H) -> Dictionary:
	var body := {"id": {"value": id}, "location": {"x": cell.x, "y": cell.y}, "currentAction": action, "city": {"value": "city-a"}, "actionStartedAtMs": started}
	if not post.is_empty():
		body["postRoute"] = post.map(func(c: Vector2i) -> Dictionary: return {"x": c.x, "y": c.y})
	return body


func _barn() -> Array:
	var cells: Array = []
	for x in range(14, 19):
		for y in range(11, 16):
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
	_send(app, [_at(60, DOOR), _at(61, Vector2i(16, 17)), _at(62, Vector2i(8, 13)), _at(63, Vector2i(13, 15))])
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


## #772: a viagem do motor já acaba no posto. Quem chega por ela guarda o caminho da entrada ao posto e sai por ele, sem cruzar o celeiro nem
## ninguém, tenha o motor dito que chegou antes (`late`) ou depois de a figura acabar de andar.
func test_who_arrives_at_the_post_by_the_engine_route_leaves_by_the_way_to_the_door() -> void:
	for late in [false, true]:
		var app = await S.city_app(tree)
		var npcs = _open(app)
		_town(npcs, _barn())
		_send(app, [_at(60, Vector2i(2, 13)), _at(61, Vector2i(16, 17)), _at(63, Vector2i(13, 15))])
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		var worker = npcs.nodes[60]
		var there := [Vector2i(2, 13), Vector2i(3, 13), Vector2i(4, 13), Vector2i(5, 13)] + Parse.post_route([{"x": 6, "y": 13}, {"x": 9, "y": 13}, {"x": 13, "y": 17}, {"x": 20, "y": 17}])
		var leg: Dictionary = L.new()._leg(60, there.map(func(c: Vector2i) -> Dictionary: return {"x": c.x, "y": c.y}), roundi(npcs.clock.tick * H), roundi(npcs.clock.tick * H) + 22000)
		_send(app, [leg])
		_run(npcs, 60, 26.0 if late else 20.0)
		eq(worker.walk.done, late, "%s: a figura %s" % [late, "já parou" if late else "ainda anda"])
		_send(app, [_at(60, POST, 2, CORNERS, 11 * H)])
		var got := _run(npcs, 60, 8.0, _barn())
		check(worker.position.distance_to(Grid.to_world(POST) + worker.spread) < 0.05, "%s: chegou ao posto (%s)" % [late, worker.position])
		leg = L.new()._leg(60, S.xy([[6, 13], [5, 13], [4, 13], [3, 13], [2, 13]]), roundi(npcs.clock.tick * H), roundi(npcs.clock.tick * H) + 4300)
		_send(app, [leg])
		got = _run(npcs, 60, 34.0, _barn())
		check(worker.position.distance_to(Grid.to_world(Vector2i(2, 13))) < 1.0, "%s: saiu pela entrada (%s)" % [late, worker.position])
		check(got.wall <= 0.0, "%s: na volta não entra no celeiro (%.2f m)" % [late, got.wall])
		check(got.near >= 0.45, "%s: na volta ninguém passa por dentro de ninguém: %.2f m, %s" % [late, got.near, got.pair])
		check(got.hop < 0.12, "%s: nenhum salto: %.2f m num quadro" % [late, got.hop])
		app.queue_free()


## Controle do teste de cima, no mesmo cenário: o passo único em linha reta, como era, entra no celeiro e passa por dentro de quem está no meio.
func test_control_the_single_straight_step_goes_through_the_barn_and_the_person() -> void:
	var app = await S.city_app(tree)
	var npcs = _open(app)
	_town(npcs, _barn())
	_send(app, [_at(60, DOOR), _at(63, Vector2i(13, 15))])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	npcs.nodes[60].move_to(POST, 16.0)
	var got := _run(npcs, 60, 17.0, _barn())
	check(got.near < 0.3, "passa por dentro da pessoa: %.2f m" % got.near)
	check(got.wall > 0.0, "e pelo canto do celeiro: %.2f m" % got.wall)
	app.queue_free()


## O posto chega no último delta do pulo do tempo, com o relógio 10 min à frente do motor, e o relógio volta: a pessoa segue de onde está e
## chega. Controle (66): a mesma perna tratada como do motor fica com a saída no futuro, parada na entrada.
func test_who_reaches_the_workplace_at_the_end_of_a_time_skip_does_not_get_stuck_at_the_door() -> void:
	var app = await S.city_app(tree)
	var npcs = _open(app)
	_send(app, [_at(60, DOOR), _at(66, Vector2i(6, 20))])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	npcs.clock.tick = 11.0 + 600.0 * ONE_X
	_send(app, [_at(60, POST, 2, CORNERS, 11 * H), _at(66, Vector2i(20, 20), 2, [Vector2i(6, 20), Vector2i(20, 20)], 11 * H)])
	check(npcs.nodes[60].walk != null and npcs.nodes[60].walk.own and npcs.nodes[66].walk.own, "as pernas são do cliente")
	npcs.nodes[66].walk.own = false
	_run(npcs, 60, 5.0)
	var started: float = npcs.nodes[60].position.x
	check(started > 7.0, "já a caminho (%.1f)" % started)
	npcs.clock.set_status(11.0 + 5.0 * ONE_X, ONE_X, false) # o motor também andou 5 s: com a mesma hora de antes, o relógio mediria um motor parado e iria a meio passo
	check(npcs.clock.jumped == -INF, "o relógio volta ao motor")
	var got := _run(npcs, 60, 26.0)
	check(got.hop < 0.12, "sem salto quando o relógio volta: %.2f m" % got.hop)
	check(npcs.nodes[60].position.distance_to(Grid.to_world(POST)) < 0.6, "chegou ao posto (%s)" % npcs.nodes[60].position)
	check(npcs.nodes[66].position.distance_to(Grid.to_world(Vector2i(6, 20))) < 0.6, "controle: parado na entrada (%s)" % npcs.nodes[66].position)
	app.queue_free()


## No pulo do tempo (1 h por segundo) ir da entrada ao posto dura menos de dois quadros: vai num passo, sem montar o caminho, e fica no posto.
func test_in_a_time_skip_the_way_to_the_post_is_not_built_and_they_are_there() -> void:
	for skip in [false, true]:
		var app = await S.city_app(tree)
		var npcs = _open(app)
		_town(npcs, _barn())
		_send(app, [_at(95, DOOR)])
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		npcs.clock.set_status(11.0, 1.0 if skip else ONE_X, false)
		_send(app, [_at(95, POST, 1, CORNERS)])
		var walker = npcs.nodes[95]
		eq(walker.walk != null and walker.walk.own, not skip, "a 1 h/s não há caminho a montar" if skip else "controle: a 1× vai pelo caminho")
		if skip:
			for f in 60:
				npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
			check(npcs.ground_meters(walker.position, Grid.to_world(POST) + walker.spread) < 0.1, "está no posto (%s)" % walker.position)
			npcs.clock.set_status(npcs.clock.tick, ONE_X, false)
			_send(app, [_at(95, DOOR, 5)])
			check(walker.walk != null and walker.walk.own, "e a 1× volta pelo caminho por onde teria vindo")
		app.queue_free()


## O aviso que faz o relógio voltar e o delta do posto chegam antes do mesmo quadro: a perna nova não é acertada pela volta que já passou.
func test_a_post_that_arrives_with_the_clock_going_back_is_not_moved_twice() -> void:
	var app = await S.city_app(tree)
	var npcs = _open(app)
	npcs.get_viewport().get_camera_3d().clear_current(false) # sem câmera, à vista é o raio: quem está à vista era o acertado duas vezes
	_send(app, [_at(60, DOOR)])
	npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	npcs.clock.tick = 11.0
	npcs.clock.jumped = -30.0 * ONE_X
	_send(app, [_at(60, POST, 2, CORNERS, 11 * H)])
	var before: Vector3 = npcs.nodes[60].position
	npcs.advance(0.0, Vector3.ZERO, 40.0, false, false)
	var walk = npcs.nodes[60].walk
	check(npcs._in_view(npcs.nodes[60], Vector3.ZERO, 40.0), "ela está à vista")
	check(absf(walk.from_tick - 11.0) * 3600.0 < 0.5, "sai agora: %.1f s fora" % ((walk.from_tick - 11.0) * 3600.0))
	check(before.distance_to(npcs.nodes[60].position) * Grid.cell_meters < 0.12, "sem salto")
	# controle: acertada pela mesma volta depois de nascer, anda 30 s de caminho num quadro
	npcs._keep_place(-30.0 * ONE_X, func(_actor) -> bool: return true)
	npcs.advance(0.0, Vector3.ZERO, 40.0, false, false)
	check(before.distance_to(npcs.nodes[60].position) * Grid.cell_meters > 8.0, "controle: o salto que era")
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
