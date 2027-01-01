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
const Actor := preload("res://Scenes/npc_actor.gd")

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


## #1441: de frente para a cerca, andando ou correndo, parado contra ela ou vindo de longe: a pé ela barra; no pulo o motor abre a grade, o corpo passa e fica do outro lado.
func test_in_a_jump_the_body_goes_over_the_fence_it_stops_at_on_foot() -> void:
	var view := _view()
	var shut := _mask(view.ground)
	var fences: Dictionary = view.ground.fences.duplicate()
	view.ground.fences = {}
	var open := _mask(view.ground) # a máscara do meio do pulo: a cerca deixa, a casa não
	view.ground.fences = fences
	for who: Array in [["adulto andando", 0.95, 0.56], ["adulto correndo", 2.7, 0.62], ["criança andando", 0.65, 0.40], ["criança correndo", 1.7, 0.44]]: # células/s, s no ar
		for run_up: float in [0.0, 1.0]: # parado contra a cerca, ou chegando a ela
			for heading: Vector2 in [Vector2.DOWN, Vector2.DOWN.rotated(0.5)]:
				var what := "%s, corrida de %.1f s, rumo %s" % [who[0], run_up, heading]
				var body := Body.new()
				body.ground = shut
				body.place(Vector2(5.3, 6.5))
				_go(body, view.ground, heading, who[1], 2.0)
				check(body.pos.y < 7.0, "%s: a pé a cerca barra (%s)" % [what, body.pos])
				if run_up > 0.0:
					body.place(Vector2(5.3, 6.8 - who[1] * 0.25))
					_go(body, view.ground, heading, who[1], 0.1)
				body.ground = open
				_go(body, view.ground, heading, who[1], who[2] + PlayerHud.VAULT_S)
				check(body.pos.y > 7.0, "%s: no pulo passou por cima (%s)" % [what, body.pos])
				body.ground = shut
				var landed := body.pos
				_go(body, view.ground, heading, who[1], 0.5)
				check(body.pos.y >= landed.y, "%s: e segue do outro lado (%s)" % [what, body.pos])
	view.queue_free()


static func _go(body: Body, ground, heading: Vector2, speed: float, seconds: float) -> void:
	for _i in roundi(seconds * 60.0):
		body.furniture.assign(ground.fence_rects(Vector2i(floori(body.pos.x), floori(body.pos.y)), body.ground))
		body.advance(body.steer(heading, speed * PlayerHud.STEER_LEAD), speed, 1.0 / 60.0)


## #1448: em volta da casa, da cerca, do portão e de postes postos nos cantos, com cada passada: aonde quer que o corpo vá dar, algum rumo ainda o tira dali.
func test_wherever_the_body_ends_up_some_heading_still_moves_it() -> void:
	var view := _view()
	var mask := _mask(view.ground)
	var posts: Array[Rect2] = [Rect2(7.3, 6.3, 0.1, 0.1), Rect2(3.6, 3.7, 0.1, 0.1), Rect2(6.6, 6.6, 0.1, 0.1), Rect2(7.25, 4.2, 0.1, 0.1)]
	var tried := 0
	for speed: float in [0.65, 0.95, 2.7]: # criança andando, adulto andando e correndo
		for y in 13:
			for x in 12:
				var start := Vector2(2.75 + x * 0.47, 1.3 + y * 0.53)
				var around: Array = view.ground.fence_rects(Vector2i(start), mask) + posts
				if HOUSE.has_point(Vector2i(start)) or around.any(func(post: Rect2) -> bool: return post.grow(Body.FURNITURE_RADIUS).has_point(start)):
					continue
				var body := Body.new()
				body.ground = mask
				for k in 8:
					body.place(start)
					_with_posts(body, view.ground, posts, Vector2.from_angle(k * TAU / 8.0), speed, 1.0)
					var stop := body.pos
					var out := false
					for j in 16:
						body.place(stop)
						_with_posts(body, view.ground, posts, Vector2.from_angle(j * TAU / 16.0), speed, 0.6)
						if body.pos.distance_to(stop) > speed * 0.25:
							out = true
							break
					tried += 1
					check(out, "de %s no rumo %d a %.2f células/s o corpo parou em %s e não sai" % [start, k, speed, stop])
	check(tried > 2000, "lugares olhados: %d" % tried)
	view.queue_free()


static func _with_posts(body: Body, ground, posts: Array[Rect2], heading: Vector2, speed: float, seconds: float) -> void:
	for _i in roundi(seconds * 30.0):
		body.furniture.assign(ground.fence_rects(Vector2i(floori(body.pos.x), floori(body.pos.y)), body.ground) + posts)
		body.advance(body.steer(heading, speed * PlayerHud.STEER_LEAD), speed, 1.0 / 30.0)


## #1441: a altura desenhada é a do motor em qualquer velocidade do mundo: o pulo que dura 0,56 s de mundo sobe os mesmos 38 cm a 1, 10 ou 60 vezes.
func test_the_jump_is_drawn_as_high_as_the_engine_says_at_any_world_speed() -> void:
	for rate: float in [1.0, 10.0, 60.0]:
		var actor := Actor.new()
		actor.world_rate = rate / 3600.0
		actor.play_jump(0.56 / rate)
		var drawn: float = actor._jump_rise * actor.scale.y / Actor.Grid.units(1.0)
		check(absf(drawn - 0.385) < 0.01, "a %.0f vezes sobe %.2f m" % [rate, drawn])
		actor.free()


## #1441: indo para a frente, os pés passam por cima do alto da cerca, no corpo do adulto e no da criança; e o corpo olha para onde salta.
func test_the_feet_go_clean_over_the_fence_and_the_body_faces_the_way() -> void:
	# de passagem, e encostado: aí o corpo só sai do lugar 0,13 s depois do salto (a ida e a volta ao motor), com as mãos na cerca
	for who: Array in [["Child", 7, 124, 0.42, 0.0, 0.0], ["Adult", 30, 175, 0.56, 0.0, 0.0], ["Child", 7, 124, 0.42, 0.13, 0.2], ["Adult", 30, 175, 0.56, 0.13, 0.2]]:
		var actor := Actor.new()
		tree.root.add_child(actor)
		actor.setup(1, Vector2i.ZERO, 5, ActionLabels.new())
		actor.apply_observable({"stage": who[0], "age": who[1], "sex": "Male", "height_cm": who[2]})
		actor.set_detail(true)
		actor.driven = true
		actor.world_rate = 1.0 / 3600.0 # o mundo no passo do relógio: sem isto o pulo subia centenas de metros e o teste passava à toa
		var fence := 0.5
		var x := fence - Actor.Grid.units(0.35)
		actor.set_fine(Vector2(x, 0.0) / Actor.Grid.CELL)
		for i in 20:
			actor.advance(1.0 / 60.0)
		actor.play_jump(who[3], who[5])
		var low := INF
		var bent := 0.0
		var crushed := 0.0
		var apart := 0.0
		for i in int((who[3] + who[5] + 0.25) * 60.0): # até depois de pousar
			if i >= int(who[4] * 60.0):
				x += Actor.Grid.units(1.4) / 60.0
			actor.set_fine(Vector2(x, 0.0) / Actor.Grid.CELL)
			actor.advance(1.0 / 60.0)
			for knee: Node3D in actor._rig._knees:
				bent = maxf(bent, knee.basis.get_rotation_quaternion().get_angle())
			for leg: Node3D in actor._legs:
				apart = maxf(apart, absf(leg.position.y - actor._rig._pelvis.position.y))
			for foot: Node3D in actor._rig._ankles:
				crushed = maxf(crushed, foot.basis.get_rotation_quaternion().get_angle())
			for ankle: Node3D in actor._rig._ankles:
				if absf(ankle.global_position.x - fence) < 0.05:
					low = minf(low, ankle.global_position.y - 0.02 * actor.scale.y)
		print("joelho: ", who, " ", snappedf(rad_to_deg(bent), 1.0), " tornozelo ", snappedf(rad_to_deg(crushed), 1.0), " folga ", snappedf(low - Actor.FENCE_TOP, 0.01))
		check(apart < 0.01, "%s: a coxa sai do quadril, também no alto do pulo (%.2f)" % [who[0], apart])
		check(bent < deg_to_rad(135.0) and crushed < deg_to_rad(80.0), "%s: nem o joelho (%.0f) nem o tornozelo (%.0f) dobram até amassar a malha" % [who[0], rad_to_deg(bent), rad_to_deg(crushed)])
		check(low >= Actor.FENCE_TOP and low < INF, "%s: o pé passa a %.2f, a cerca tem %.2f" % [who[0], low, Actor.FENCE_TOP])
		check(absf(angle_difference(actor.rotation.y, PI / 2.0)) < 0.1, "%s: virado para onde salta (%.2f)" % [who[0], actor.rotation.y])
		actor.free()


## #1448: quem a cerca segura não fica calado: o rumo que ele pede vai ao motor, sem andar, e a tela diz o que barra, uma vez.
class PushApi:
	extends RefCounted
	var sent: Array = []

	func player_walk(_id, dx, dy, _run, _seq, _pace = 100, push = false) -> Dictionary:
		sent.append([dx, dy, push])
		return {"ok": true, "status": 200, "body": {"fx": 5.5, "fy": 6.8, "speedMps": 1.4, "cellMeters": 1.5, "floor": 0, "barred": "Uma cerca: pule por cima ou saia pelo portão" if push else null}}

	func player_ground(_id, _radius) -> Dictionary:
		return {"ok": false, "status": 500, "body": null}


func test_who_the_fence_holds_still_tells_the_engine_where_he_wants_to_go() -> void:
	var view := _view()
	var hud := PlayerHud.new()
	hud.set_process(false)
	var api := PushApi.new()
	hud.api = api
	hud.player_id = "p"
	hud.is_active = true
	hud.ground = _mask(view.ground)
	hud.body.ground = hud.ground
	hud.fine = Vector2(5.5, 6.8)
	hud.body.place(hud.fine)
	hud.speed_cells = SPEED
	hud.neighborhood = func(_at): return [[], [], view.ground.fence_rects(Vector2i(5, 6), hud.ground)]
	var told := []
	hud.warning.connect(func(text): told.append(text))
	var until := Time.get_ticks_msec() + 900
	while Time.get_ticks_msec() < until:
		hud.glide(Vector2.DOWN, 1.0 / 60.0)
		await tree.process_frame
	check(api.sent.has([0, 1000, true]), "o motor soube para onde ele quer ir: %s" % [api.sent.slice(-2)])
	check(hud.fine.y < 7.0, "e o corpo ficou")
	eq(told, ["Uma cerca: pule por cima ou saia pelo portão"], "a tela diz o que barra, uma vez")
	for i in 3:
		hud.glide(Vector2.ZERO, 1.0 / 60.0)
		await tree.process_frame
	eq(api.sent[-1], [0, 0, false], "soltou a tecla: o motor sabe na hora, porque no meio de um pulo ele andava")
	var said := api.sent.size()
	for i in 20:
		hud.glide(Vector2.ZERO, 1.0 / 60.0)
	eq(api.sent.size(), said, "e uma vez só")
	hud.free()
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


## #1448: o retrato da cidade traz o quintal só no estado vivo (`livingState.buildings`), não no marcador. Sem ler de lá, a cerca barra o corpo
## e não aparece na tela.
func test_entering_the_city_draws_the_fence_the_engine_closes() -> void:
	var env := T.city()
	env.payload.bounds = {"x": 0, "y": 0, "width": 12, "height": 12}
	var house := {"id": {"value": 4}, "buildingTypeId": 3, "location": {"x": HOUSE.position.x, "y": HOUSE.position.y}, "orientation": 0, "floors": 1,
		"groundFootprint": _cells(Rect2i(Vector2i.ZERO, HOUSE.size)).map(func(c: Dictionary) -> Dictionary: return {"cell": c, "material": 1}), "value": 100}
	env.payload.buildings = [house]
	var alive := house.duplicate(true)
	alive["lot"] = {"croft": _cells(CROFT), "frontPath": [], "street": null, "gates": [{"cell": {"x": GATE.x, "y": GATE.y}, "to": {"x": GATE.x + GATE_DIR.x, "y": GATE.y + GATE_DIR.y}}]}
	env.payload.livingState["buildings"] = [alive]
	var store := Store.new()
	var view := WorldView.new()
	tree.root.add_child(view)
	view.set_process(false)
	view.bind(store, ActionLabels.new())
	store.apply_snapshot(env)
	check(store.buildings[4].lot.croft.size() == CROFT.get_area(), "o quintal do estado vivo chega à casa")
	check(not view.ground.fences.is_empty(), "a cerca do quintal está na tela")
	view.queue_free()
