extends "res://tests/test_base.gd"
## #611: o chão da beira do rio é um só. A margem desce dentro da célula com água; a terra, a rua, o lote e o prédio em volta ficam no plano,
## sem degrau entre eles; e quem o jogo põe ali (o morador, o jogador, quem dorme, a trilha, o objeto) assenta nesse chão desenhado.

const T := preload("res://tests/test_inspector.gd")
const City := preload("res://tests/test_city_ground.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const Grid := preload("res://Scenes/grid.gd")
const Surface := preload("res://Scenes/render/terrain_surface.gd")

const SIZE := 12
const IDLE := 5
const SLEEP := 1


## O riacho de 2 células que muda de linha em x = 6 (como o do motor): duas quinas de terra, (6, 4) e (5, 6).
static func _wet(x: int, y: int) -> bool:
	return y in ([4, 5] if x < 6 else [5, 6])


## A cidade com o riacho, uma trilha que o cruza em x = 2, uma rua que toca a quina (6, 4) e `extra` ruas; o lote fica em (3, 1)-(3, 2).
func _app(extra: Array = []) -> Node:
	var world := City.world_with_roads()
	world.payload.width = SIZE
	world.payload.height = SIZE
	world.payload.cities[0].bounds = {"x": 0, "y": 0, "width": SIZE, "height": SIZE}
	var cells: Array = []
	var water: Array = []
	for y in SIZE:
		for x in SIZE:
			cells.append({"key": {"x": x, "y": y}, "value": {"id": 1}})
			if _wet(x, y):
				water.append({"x": x, "y": y})
	world.payload.layers["Terrain"] = {"isModeled": true, "payload": cells}
	world.payload.layers["Rivers"] = {"isModeled": true, "payload": water}
	var roads: Array = [City.road(6, 4, 1, 9)]
	for y in range(0, 9):
		roads.append(City.road(2, y, 0, 30))
	world.payload.layers["Roads"].payload = roads + extra
	var city := City.city_with_lot()
	city.payload.bounds = world.payload.cities[0].bounds
	var fake = City.transport(world)
	fake.on("GET /visual/subscribe?scope=City", {"status": 200, "body": city})
	var app = await T.make_app(tree, fake)
	await app.enter_scope("City", "city-a")
	return app


static func _floor(view: Node, p: Vector3) -> float:
	var y: float = view.ground_at(p)
	return 0.0 if is_nan(y) else y


func test_the_drawn_ground_has_no_step_between_the_bank_the_street_and_the_grass() -> void:
	var app = await _app()
	var view = app.world_view
	var deepest := 0.0
	for y in SIZE - 1:
		for x in SIZE - 1:
			deepest = minf(deepest, _floor(view, Grid.to_world(Vector2i(x, y))))
			if not _wet(x, y):
				check(absf(_floor(view, Grid.to_world(Vector2i(x, y)))) < 0.001, "o meio da terra seca (%d, %d) fica no plano, veio %.3f" % [x, y, _floor(view, Grid.to_world(Vector2i(x, y)))])
			for t in [0.05, 0.5, 0.95]:
				for pair in [[Vector3(x + 1 - 0.001, 0, y + t), Vector3(x + 1 + 0.001, 0, y + t)], [Vector3(x + t, 0, y + 1 - 0.001), Vector3(x + t, 0, y + 1 + 0.001)]]:
					var step := absf(_floor(view, pair[0]) - _floor(view, pair[1])) * Grid.cell_meters
					check(step < 0.005, "degrau de %.1f cm em %s" % [step * 100.0, pair[0]])
	check(deepest < -0.08, "a margem desce até o leito dentro da água, veio %.3f" % deepest)
	app.queue_free()


func test_the_corner_the_river_cuts_dips_and_rises_back_when_a_street_reaches_it() -> void:
	var app = await _app()
	var view = app.world_view
	check(_floor(view, Vector3(5.95, 0, 6.05)) < -0.05, "a quina de grama baixa para a água seguir sem escada")
	check(is_nan(view.ground_at(Vector3(6.05, 0, 4.95))), "a quina com rua fica no plano da rua")
	check(not view.terrain.relief.has(Vector2i(6, 4)), "a rua não é relevo")
	app.store.roads[Vector2i(5, 6)] = app.store.roads[Vector2i(6, 4)].duplicate()
	app.store.roads[Vector2i(5, 6)].cell = Vector2i(5, 6)
	view._mark_ground()
	view._process(0.016)
	check(is_nan(view.ground_at(Vector3(5.95, 0, 6.05))), "a rua nova põe a quina no plano, sem degrau")
	app.store.roads.erase(Vector2i(5, 6))
	view._mark_ground()
	view._process(0.016)
	check(_floor(view, Vector3(5.95, 0, 6.05)) < -0.05, "sem a rua, a quina baixa de novo")
	app.queue_free()


func test_a_trail_reaches_the_water_but_is_not_drawn_floating_over_it() -> void:
	var app = await _app()
	var drawn: Dictionary = app.world_view.ground.drawn_roads
	check(drawn.has(Vector2i(2, 3)) and drawn.has(Vector2i(2, 6)), "a trilha chega às duas margens")
	check(not drawn.has(Vector2i(2, 4)) and not drawn.has(Vector2i(2, 5)), "dentro da água não há chão batido")
	app.queue_free()


## A altura que o corpo e o detector leem é a do triângulo desenhado, em toda a malha (não uma conta à parte).
func test_the_ground_height_is_the_drawn_mesh() -> void:
	var app = await _app()
	var terrain = app.world_view.terrain
	var data: Dictionary = terrain._surface
	var vertices: PackedVector3Array = Surface.mesh_of(data).surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
	var worst := 0.0
	for k in range(0, data.indices.size(), 3):
		var a: Vector3 = vertices[data.indices[k]]
		var b: Vector3 = vertices[data.indices[k + 1]]
		var c: Vector3 = vertices[data.indices[k + 2]]
		check((b - a).cross(c - a).y < 0.0, "a face olha para cima (%s)" % a)
		for w in [Vector3(0.34, 0.33, 0.33), Vector3(0.8, 0.1, 0.1), Vector3(0.1, 0.8, 0.1), Vector3(0.1, 0.1, 0.8)]:
			var p: Vector3 = a * w.x + b * w.y + c * w.z
			worst = maxf(worst, absf(_floor(app.world_view, p) - p.y))
	check(worst < 0.0005, "a altura lida difere da malha em até %.4f" % worst)
	app.queue_free()


## Anda da rua para a água, fica, e volta: o pé de apoio a no máximo 2 cm do chão desenhado, nada do corpo dentro dele.
func test_the_people_of_the_game_walk_on_the_bank() -> void:
	NpcActor.frozen = false
	var app = await _app()
	var view = app.world_view
	var actor = view.npc_nodes[7]
	check(actor.ground_probe.is_valid(), "o jogo dá o chão desenhado aos bonecos")
	actor.set_detail(true)
	var floor_y := func(p: Vector3) -> float: return _floor(view, p)
	var floating := 0.0
	var inside := 0.0
	var part := ""
	for leg in [[Vector2i(2, 3), 0.5], [Vector2i(2, 5), 2.5], [Vector2i(5, 5), 3.5], [Vector2i(5, 6), 1.5], [Vector2i(6, 4), 2.5]]:
		actor.move_to(leg[0], leg[1])
		var t := 0.0
		while t < float(leg[1]) + 0.6:
			actor.advance(0.05)
			t += 0.05
			if t < 0.4:
				continue
			var r := ClipProbe.probe(actor, floor_y, [], true)
			if float(r.floor_m) > inside:
				inside = float(r.floor_m)
				part = "%s em %s" % [r.floor_part, actor.position]
			var lowest := INF
			for i in 2:
				for foot: MeshInstance3D in actor._rig._ankles[i].find_children("*", "MeshInstance3D", true, false):
					for p in ClipProbe.mesh_points(foot.mesh):
						var w: Vector3 = foot.global_transform * p
						lowest = minf(lowest, (w.y - _floor(view, w)) * Grid.cell_meters)
			floating = maxf(floating, lowest)
		if leg[0] == Vector2i(2, 5):
			check(actor.position.y < -0.08, "quem para no rio pisa no leito, não na água (y = %.3f)" % actor.position.y)
	check(inside <= 0.0, "%.1f cm dentro do chão (%s)" % [inside * 100.0, part])
	check(floating <= 0.02, "o pé de apoio flutua %.1f cm" % (floating * 100.0))
	check(absf(actor.position.y) < 0.001, "de volta à rua, o corpo está no plano dela (y = %.3f)" % actor.position.y)
	app.queue_free()


## O corpo do jogador anda pela posição fina: entra na água e sai, e a altura volta ao plano (a descida não fica nele).
func test_the_player_body_goes_down_the_bank_and_comes_back_level() -> void:
	NpcActor.frozen = false
	var app = await _app()
	var actor = app.world_view.npc_nodes[7]
	actor.driven = true
	var lowest := 0.0
	for k in 81:
		var y := 3.5 + 0.05 * minf(k, 80 - k)
		actor.set_fine(Vector2(2.5, y))
		actor.advance(0.05)
		lowest = minf(lowest, actor.position.y)
		check(absf(actor.position.y - _floor(app.world_view, actor.position)) < 0.03, "em y = %.2f o corpo está a %.3f do chão" % [y, actor.position.y])
	check(lowest < -0.08, "desceu ao leito (%.3f)" % lowest)
	check(absf(actor.position.y) < 0.001, "saiu no plano (%.3f)" % actor.position.y)
	app.queue_free()


## Com o mundo em pausa (ele nasce pausado) quem está na margem também pisa no chão; quem dorme na rua não fica com a cabeça na terra.
func test_paused_people_and_sleepers_rest_on_the_drawn_ground() -> void:
	var app = await _app()
	var view = app.world_view
	var floor_y := func(p: Vector3) -> float: return _floor(view, p)
	NpcActor.frozen = true
	var still = view.npc_nodes[7]
	still.move_to(Vector2i(2, 5), 1.0)
	still.advance(0.05)
	still.set_detail(true)
	still.advance(0.05)
	var rest := ClipProbe.probe(still, floor_y, [], true)
	check(_floor(view, still.position) < -0.05 and float(rest.gap_m) <= 0.02 and float(rest.floor_m) <= 0.0,
		"parado na água com o mundo em pausa: os pés no leito (vão %.1f cm, dentro %.1f cm)" % [float(rest.gap_m) * 100.0, float(rest.floor_m) * 100.0])
	view.terrain.relief.clear() # o terreno monta em segundo plano: quem já estava lá assenta quando ele entra
	still.move_to(Vector2i(3, 5), 1.0)
	still.advance(0.05)
	check(absf(still.position.y) < 0.001, "sem terreno, no plano")
	view.terrain._fill_relief()
	view.terrain.attached.emit()
	still.advance(0.05)
	check(still.position.y < -0.05, "o terreno entrou: assenta sem se mexer (%.3f)" % still.position.y)
	NpcActor.frozen = false
	for at: Vector2i in [Vector2i(5, 6), Vector2i(4, 6), Vector2i(4, 5), Vector2i(2, 3)]:
		for turn in 4:
			var actor := NpcActor.new()
			view.npcs.add_child(actor)
			actor.setup(9, at, SLEEP, app.labels if app.get("labels") != null else preload("res://Store/action_labels.gd").new())
			actor.enable_bed(false)
			actor.ground_zone = view.terrain.relief
			actor.ground_probe = view.ground_at
			actor.set_detail(true)
			actor.rotation.y = turn * PI / 2.0
			for i in 30:
				actor.advance(0.05)
			eq(actor.pose, "sleep", "dorme")
			var r := ClipProbe.probe(actor, floor_y, [], true)
			check(float(r.floor_m) <= 0.0, "dormindo em %s virado %d: %.1f cm no chão (%s)" % [at, turn * 90, float(r.floor_m) * 100.0, r.floor_part])
			actor.free()
	app.queue_free()


## O detector na ladeira: um corpo no plano, com o chão subindo à frente dele, tem a ponta do pé dentro do chão e o calcanhar no ar. Só o ponto
## mais baixo de cada parte não basta (a sola é plana): `uneven` confere todos.
func test_the_detector_sees_the_toe_inside_a_slope_and_the_body_that_floats() -> void:
	NpcActor.frozen = false
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(3, Vector2i.ZERO, IDLE, preload("res://Store/action_labels.gd").new())
	actor.set_detail(true)
	actor.rotation.y = 0.0
	for i in 5:
		actor.advance(0.05)
	var center := actor.position.z
	var slope := func(p: Vector3) -> float: return (p.z - center) * 0.5
	var r := ClipProbe.probe(actor, slope, [], true)
	check(float(r.floor_m) > 0.01, "a ponta do pé dentro da ladeira aparece (%.1f cm)" % (float(r.floor_m) * 100.0))
	check(float(ClipProbe.probe(actor, slope, []).floor_m) <= float(r.floor_m), "conferir todos os pontos nunca acha menos")
	var low := ClipProbe.probe(actor, func(_p: Vector3) -> float: return -0.2, [], true)
	check(absf(float(low.gap_m) - 0.2 * Grid.cell_meters) < 0.02, "quem flutua 30 cm mede 30 cm, veio %.1f" % (float(low.gap_m) * 100.0))
	actor.free()


## Quem dorme na rua (sem cama) encosta no chão, no plano e na margem: antes ficava de 7 a 14 cm no ar.
func test_a_street_sleeper_touches_the_ground() -> void:
	NpcActor.frozen = false
	for hat in ["none", "straw"]:
		var actor := NpcActor.new()
		tree.root.add_child(actor)
		actor.setup(4, Vector2i.ZERO, SLEEP, preload("res://Store/action_labels.gd").new())
		actor._set_hat(hat)
		actor.enable_bed(false)
		actor.set_detail(true)
		for i in 30:
			actor.advance(0.05)
		var r := ClipProbe.probe(actor, func(_p: Vector3) -> float: return 0.0, [], true)
		check(float(r.floor_m) <= 0.0 and float(r.gap_m) <= 0.02, "dormindo no chão: vão %.1f cm, dentro %.1f cm (%s)" % [float(r.gap_m) * 100.0, float(r.floor_m) * 100.0, r.floor_part])
		actor.free()


## E numa quina: o chão baixa só debaixo do tronco ou só debaixo dos pés, para qualquer lado que ele esteja virado.
func test_a_sleeper_rests_on_a_dip_without_hovering_or_sinking() -> void:
	NpcActor.frozen = false
	var ground := func(p: Vector3) -> float: return -0.09 * clampf(p.x * 2.0, 0.0, 1.0)
	for turn in 8:
		var actor := NpcActor.new()
		tree.root.add_child(actor)
		actor.setup(4, Vector2i.ZERO, SLEEP, preload("res://Store/action_labels.gd").new())
		actor.enable_bed(false)
		actor.set_detail(true)
		actor.ground_probe = ground
		actor.rotation.y = TAU * turn / 8.0
		for i in 30:
			actor.advance(0.05)
		var r := ClipProbe.probe(actor, ground, [], true)
		check(float(r.floor_m) <= 0.0 and float(r.gap_m) <= 0.02, "virado %d°: vão %.1f cm, dentro %.1f cm (%s)" % [turn * 45, float(r.gap_m) * 100.0, float(r.floor_m) * 100.0, r.floor_part])
		actor.free()


## Quem está alegre ou conversa balança dobrando o joelho: o pé não sai do chão.
func test_a_cheerful_body_bounces_with_its_feet_on_the_ground() -> void:
	NpcActor.frozen = false
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(4, Vector2i.ZERO, IDLE, preload("res://Store/action_labels.gd").new())
	actor.set_detail(true)
	actor.spec["posture"] = "light"
	var worst := 0.0
	var into := 0.0
	for i in 60:
		actor.advance(0.05)
		if i > 10:
			var r := ClipProbe.probe(actor, func(_p: Vector3) -> float: return 0.0, [], true)
			worst = maxf(worst, float(r.gap_m))
			into = maxf(into, float(r.floor_m))
	check(actor._rig != null and actor._rig.active, "o rig está ligado (é ele que dobra o joelho)")
	check(worst <= 0.02 and into <= 0.0, "alegre: pé a %.1f cm do chão, dentro %.1f cm" % [worst * 100.0, into * 100.0])
	actor.free()


## O bicho no rio pisa no leito; o pequeno nada, com meio corpo fora d'água. Na terra, fica no plano.
func test_animals_stand_on_the_river_bed_or_swim() -> void:
	var app = await _app()
	var view = app.world_view
	for entry in [[1, "deer", Vector2i(9, 5)], [2, "rabbit", Vector2i(9, 6)], [3, "deer", Vector2i(9, 9)]]:
		view.store.animals[entry[0]] = {"id": entry[0], "species": entry[1], "cell": entry[2], "energy": 80, "disease": false}
	view._rebuild_fauna()
	var deer: Vector3 = view.fauna.drawn[1]
	check(deer.y < -0.02 and absf(deer.y - _floor(view, deer)) < 0.001, "o cervo pisa no leito (y %.3f, chão %.3f)" % [deer.y, _floor(view, deer)])
	var rabbit: Vector3 = view.fauna.drawn[2]
	check(rabbit.y >= _floor(view, rabbit) and rabbit.y < 0.0 and rabbit.y + 0.33 * 0.7 > -0.05, "o coelho nada, não afunda nem anda sobre a água (y %.3f)" % rabbit.y)
	check(absf(view.fauna.drawn[3].y) < 0.001, "na terra, no plano")
	view.store.animals[1].cell = Vector2i(9, 7) # sai do rio: sobe a margem deslizando, sempre no chão desenhado
	view._rebuild_fauna()
	for i in 12:
		view.fauna.step(0.1)
		var now: Vector3 = view.fauna.drawn[1]
		check(absf(now.y - _floor(view, now)) < 0.001, "deslizando no chão (y %.3f, chão %.3f)" % [now.y, _floor(view, now)])
	check(view.fauna.moving.is_empty() and absf(view.fauna.drawn[1].y) < 0.001, "chegou à terra")
	app.free()
