extends "res://tests/test_base.gd"
## #684: a cerca do quintal é a que o motor fecha, com o portão onde ele deixa passar; o corpo do jogador desliza por ela, passa só pelo portão e
## nunca entra na cerca, nos mourões nem na folha.

const Store := preload("res://Store/world_store.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const WorldView := preload("res://Scenes/world_view.gd")
const Body := preload("res://Scenes/player_body.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")
const Ground := preload("res://Store/city_ground.gd")
const Grid := preload("res://Scenes/ground_grid.gd")
const O := preload("res://tests/observable_fixtures.gd")
const T := preload("res://tests/test_inspector.gd")

const DIRS := SwingRoom.DIRS
const HOUSE := Rect2i(4, 2, 3, 2)
const CROFT := Rect2i(4, 4, 3, 3) ## atrás da casa, encostado nela
const GATE := Vector2i(6, 4)
const GATE_DIR := Vector2i(1, 0)
const SPEED := 0.95 ## células/s: 1,4 m/s


static func _cells(rect: Rect2i) -> Array:
	var out: Array = []
	for y in rect.size.y:
		for x in rect.size.x:
			out.append({"x": rect.position.x + x, "y": rect.position.y + y})
	return out


func _view(gates: Array = [{"cell": {"x": GATE.x, "y": GATE.y}, "to": {"x": GATE.x + GATE_DIR.x, "y": GATE.y + GATE_DIR.y}}]) -> WorldView:
	var env := T.city()
	env.payload.bounds = {"x": 0, "y": 0, "width": 12, "height": 12}
	env.payload.buildings = [{"id": {"value": 4}, "buildingTypeId": 3, "location": {"x": HOUSE.position.x, "y": HOUSE.position.y}, "orientation": 0, "floors": 1,
		"groundFootprint": _cells(Rect2i(Vector2i.ZERO, HOUSE.size)).map(func(c: Dictionary) -> Dictionary: return {"cell": c, "material": 1}),
		"value": 100, "locationIsDerived": false, "lot": {"croft": _cells(CROFT), "frontPath": [{"x": 5, "y": 1}], "street": null, "gates": gates}}]
	env.payload.livingState.processes = []
	env.payload.livingState.npcs = []
	var store := Store.new()
	var view := WorldView.new()
	tree.root.add_child(view)
	view.set_process(false)
	view.bind(store, ActionLabels.new())
	store.apply_snapshot(env)
	return view


func test_the_fence_closes_every_side_but_the_house_and_the_gate() -> void:
	var view := _view()
	var ground = view.ground
	for y in CROFT.size.y:
		for x in CROFT.size.x:
			var cell := CROFT.position + Vector2i(x, y)
			for i in 4:
				var next: Vector2i = cell + DIRS[i]
				var closed: bool = not CROFT.has_point(next) and not HOUSE.has_point(next) and not (cell == GATE and DIRS[i] == GATE_DIR)
				eq(int(ground.fences.get(cell, 0)) & (1 << i) != 0, closed, "cerca em %s para %s" % [cell, DIRS[i]])
	eq(ground.gates.keys(), [GATE], "um portão, na célula do motor")
	var way := Rect2(GATE.x + 0.75, GATE.y + 0.25, 0.5, 0.5) # o vão, dos dois lados da cerca
	for rect: Rect2 in ground.gates[GATE]:
		check(not rect.intersects(way), "o portão desenhado deixa o vão livre (%s)" % rect)
		check(Rect2(GATE, Vector2.ONE).grow(0.02).encloses(rect), "e fica na célula do quintal (%s)" % rect)
	var with_gate: int = ground.lot_pieces
	view.queue_free()
	var old := _view([])
	eq(old.ground.gates, {}, "servidor sem portão: a cerca de antes")
	eq(int(old.ground.fences[GATE]) & 1, 1, "fechada ali")
	check(with_gate - old.ground.lot_pieces <= 8, "o portão custa poucas peças da mesma malha (%d)" % (with_gate - old.ground.lot_pieces))
	old.queue_free()


func test_a_gate_of_the_engine_is_read_as_cell_and_side() -> void:
	eq(Ground.lot({"gates": [{"cell": {"x": 3, "y": 2}, "to": {"x": 3, "y": 3}}, {"cell": null}, 7]}).gates, [[Vector2i(3, 2), Vector2i(0, 1)]])
	eq(Ground.lot({"croft": []}).gates, [], "sem o campo: sem portão")


## A máscara que o motor manda (`GET /players/{id}/ground`): na casa não se entra (longe da porta), e a cerca barra os dois sentidos e as quinas.
static func _mask(ground) -> Grid:
	var open := func(a: Vector2i, d: Vector2i) -> bool:
		return int(ground.fences.get(a, 0)) & (1 << DIRS.find(d)) == 0 and int(ground.fences.get(a + d, 0)) & (1 << DIRS.find(-d)) == 0 \
			and HOUSE.has_point(a) == HOUSE.has_point(a + d)
	var grid := Grid.new()
	grid.size = 12
	grid.mask.resize(144)
	for i in 144:
		var at := Vector2i(i % 12, i / 12)
		for dy in [-1, 0, 1]:
			for dx in [-1, 0, 1]:
				var ok: bool = Rect2i(0, 0, 12, 12).has_point(at + Vector2i(dx, dy))
				if dx != 0 and dy != 0:
					ok = ok and open.call(at, Vector2i(dx, 0)) and open.call(at, Vector2i(0, dy)) and open.call(at + Vector2i(dx, 0), Vector2i(0, dy)) and open.call(at + Vector2i(0, dy), Vector2i(dx, 0))
				elif dx != 0 or dy != 0:
					ok = ok and open.call(at, Vector2i(dx, dy))
				if ok:
					grid.mask[i] |= 1 << ((dy + 1) * 3 + dx + 1)
	return grid


## Anda `seconds` no rumo, como o `player_hud.glide`; devolve o mais perto (células) que o centro do corpo chegou da cerca.
static func _push(body: Body, ground, heading: Vector2, seconds: float, fenced: bool) -> float:
	var nearest := INF
	for _i in roundi(seconds * 60.0):
		var cell := Vector2i(floori(body.pos.x), floori(body.pos.y))
		body.furniture.assign(ground.fence_rects(cell) if fenced else [])
		body.advance(body.steer(heading, SPEED * PlayerHud.STEER_LEAD), SPEED, 1.0 / 60.0)
		for rect: Rect2 in ground.fence_rects(Vector2i(floori(body.pos.x), floori(body.pos.y))):
			nearest = minf(nearest, body.pos.distance_to(body.pos.clamp(rect.position, rect.end)))
	return nearest


func test_the_body_never_enters_the_fence_in_any_heading_and_without_the_rule_it_does() -> void:
	var view := _view()
	var mask := _mask(view.ground)
	var walked_in := 0
	for start: Vector2 in [Vector2(5.5, 5.5), Vector2(4.5, 6.5), Vector2(3.4, 5.5), Vector2(5.5, 7.6), Vector2(7.6, 6.4)]: # dentro e fora
		for k in 16:
			var heading := Vector2.from_angle(k * TAU / 16.0)
			var body := Body.new()
			body.ground = mask
			body.place(start)
			var gap := _push(body, view.ground, heading, 4.0, true)
			check(gap >= Body.FURNITURE_RADIUS - 0.005, "de %s no rumo %d o corpo fica a %.3f da cerca" % [start, k, gap])
			body.place(start)
			if _push(body, view.ground, heading, 4.0, false) < 0.01:
				walked_in += 1
	check(walked_in > 40, "controle: só com a máscara do motor, sem a cerca na vizinhança, o corpo entra nela (%d)" % walked_in)
	view.queue_free()


func test_the_body_walks_in_and_out_by_the_gate() -> void:
	var view := _view()
	var body := Body.new()
	body.ground = _mask(view.ground)
	for offset in [-0.2, 0.0, 0.2]: # nem precisa mirar no meio do vão
		body.place(Vector2(8.5, GATE.y + 0.5 + offset))
		var gap := _push(body, view.ground, Vector2.LEFT, 3.0, true)
		check(body.pos.x < 6.5, "entrou pelo portão (%s, desvio %.1f)" % [body.pos, offset])
		gap = minf(gap, _push(body, view.ground, Vector2.RIGHT, 4.0, true))
		check(body.pos.x > 7.5, "e saiu (%s)" % body.pos)
		check(gap >= Body.FURNITURE_RADIUS - 0.005, "sem entrar nos mourões nem na folha (%.3f)" % gap)
	view.queue_free()


func test_the_app_hands_the_fence_and_the_gate_to_the_body() -> void:
	var app = await T.make_app(tree, O.transport())
	await app.enter_scope("City", "city-a")
	var view := _view()
	app.world_view.ground.fences = view.ground.fences
	app.world_view.ground.gates = view.ground.gates
	var plan: Array = app.player_neighborhood(Vector2(6.5, 4.5))[2]
	check(not view.ground.gates[GATE].is_empty(), "há portão")
	for rect: Rect2 in view.ground.gates[GATE]:
		check(plan.has(rect), "o corpo desvia do portão desenhado (%s)" % rect)
	for rect: Rect2 in view.ground.fence_rects(GATE):
		check(plan.has(rect), "e da cerca (%s)" % rect)
	view.queue_free()
	app.queue_free()
