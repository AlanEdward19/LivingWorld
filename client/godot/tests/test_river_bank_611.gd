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
## `lot` troca o lote do prédio; `river` false tira o riacho do mapa.
func _app(extra: Array = [], lot: Dictionary = {}, river := true) -> Node:
	var world := City.world_with_roads()
	world.payload.width = SIZE
	world.payload.height = SIZE
	world.payload.cities[0].bounds = {"x": 0, "y": 0, "width": SIZE, "height": SIZE}
	var cells: Array = []
	var water: Array = []
	for y in SIZE:
		for x in SIZE:
			cells.append({"key": {"x": x, "y": y}, "value": {"id": 1}})
			if river and _wet(x, y):
				water.append({"x": x, "y": y})
	world.payload.layers["Terrain"] = {"isModeled": true, "payload": cells}
	world.payload.layers["Rivers"] = {"isModeled": true, "payload": water}
	var roads: Array = [City.road(6, 4, 1, 9)]
	for y in range(0, 9):
		roads.append(City.road(2, y, 0, 30))
	world.payload.layers["Roads"].payload = roads + extra
	var city := City.city_with_lot()
	if not lot.is_empty():
		city.payload.buildings[0]["lot"] = lot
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
	var arrays := Surface.mesh_of(data).surface_get_arrays(0)
	var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var drawn: PackedInt32Array = arrays[Mesh.ARRAY_INDEX] # o mapa e a saia além da borda (#540), onde o rio a alcança
	check(drawn.size() > data.indices.size(), "a saia está na malha")
	check(_floor(app.world_view, Vector3(-0.3, 0, 5.0)) < -0.15, "logo além da borda, o chão ainda é quase o leito")
	var worst := 0.0
	for k in range(0, drawn.size(), 3):
		var a: Vector3 = vertices[drawn[k]]
		var b: Vector3 = vertices[drawn[k + 1]]
		var c: Vector3 = vertices[drawn[k + 2]]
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


## O balanço alegre apaga e volta com o peso da passada: começar e parar de andar não dá salto no corpo.
func test_the_cheerful_bounce_fades_in_and_out_with_the_walk() -> void:
	NpcActor.frozen = false
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(4, Vector2i.ZERO, IDLE, preload("res://Store/action_labels.gd").new())
	actor.set_detail(true)
	actor.advance(1.0 / 60.0)
	var still := actor._bounce(0.0, 0.025) # o mais dobrado do balanço
	check(still < -0.024, "parado, o balanço é inteiro (%.4f)" % still)
	var before := still
	var jump := 0.0
	actor.move_to(Vector2i(0, 2), 2.0)
	for i in 240:
		actor.advance(1.0 / 60.0)
		var now := actor._bounce(0.0, 0.025)
		jump = maxf(jump, absf(now - before))
		before = now
		if i == 90:
			check(now > -0.001, "andando, some (%.4f)" % now)
	check(jump <= 0.005, "maior salto num quadro: %.1f mm" % (jump * Grid.cell_meters * 1000.0))
	check(before < -0.024, "parou: volta inteiro (%.4f)" % before)
	actor.free()


## Atravessar o rio e voltar no passo de verdade, sério e alegre (a postura que balança o corpo): nem a canela no chão, nem o pé no ar.
func test_crossing_the_river_in_any_mood_keeps_the_legs_out_of_the_bank() -> void:
	NpcActor.frozen = false
	var app = await _app()
	var view = app.world_view
	var actor = view.npc_nodes[7]
	actor.set_detail(true)
	var floor_y := func(p: Vector3) -> float: return _floor(view, p)
	for posture in ["", "light"]:
		actor.spec["posture"] = posture
		var inside := 0.0
		var part := ""
		var gap := 0.0
		for lap in 3:
			for end: Vector2i in [Vector2i(2, 3), Vector2i(2, 7)]:
				actor.move_to(end, 4.0 / 0.93)
				for i in 86:
					actor.advance(0.05)
					var r := ClipProbe.probe(actor, floor_y, [], true)
					gap = maxf(gap, float(r.gap_m))
					if float(r.floor_m) > inside:
						inside = float(r.floor_m)
						part = "%s em %s" % [r.floor_part, actor.position]
		check(inside <= 0.0 and gap <= 0.02, "postura '%s': %.1f cm dentro do chão (%s), vão %.1f cm" % [posture, inside * 100.0, part, gap * 100.0])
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
	for i in 20: # #782: mudado de lugar na pausa, some de onde estava e volta no lugar novo (~0,6 s)
		still.advance(0.05)
	still.set_detail(true)
	still.advance(0.05)
	var rest := ClipProbe.probe(still, floor_y, [], true)
	check(_floor(view, still.position) < -0.05 and float(rest.gap_m) <= 0.02 and float(rest.floor_m) <= 0.0,
		"parado na água com o mundo em pausa: os pés no leito (vão %.1f cm, dentro %.1f cm)" % [float(rest.gap_m) * 100.0, float(rest.floor_m) * 100.0])
	view.terrain.relief.clear() # o terreno monta em segundo plano: quem já estava lá assenta quando ele entra
	still.move_to(Vector2i(3, 5), 1.0)
	for i in 20:
		still.advance(0.05)
	check(absf(still.position.y) < 0.001, "sem terreno, no plano")
	view.terrain._fill_relief()
	view.terrain.attached.emit()
	still.advance(0.05)
	check(still.position.y < -0.05, "o terreno entrou: assenta sem se mexer (%.3f)" % still.position.y)
	NpcActor.frozen = false
	for at: Vector2i in [Vector2i(5, 6), Vector2i(4, 6), Vector2i(4, 5), Vector2i(2, 3), Vector2i(4, 3), Vector2i(5, 7)]: # (4, 6), (4, 3) e (5, 7): secas, ao lado da água
		for turn in 8: # as quatro últimas, um idoso de chapéu: a aba é o mais baixo do corpo e as costas dele são curvas em pé
			var actor := NpcActor.new()
			view.npcs.add_child(actor)
			actor.setup(9, at, SLEEP, app.labels if app.get("labels") != null else preload("res://Store/action_labels.gd").new())
			actor.enable_bed(false)
			if turn >= 4:
				actor.apply_observable({"stage": "Elder", "age": 82, "sex": "Male", "height_cm": 170})
				actor._set_hat("straw")
			actor.ground_zone = view.terrain.relief
			actor.ground_probe = view.ground_at
			actor.set_detail(true)
			actor.rotation.y = turn * PI / 2.0
			for i in 30:
				actor.advance(0.05)
			eq(actor.pose, "sleep", "dorme")
			var r := ClipProbe.probe(actor, floor_y, [], true)
			check(float(r.floor_m) <= 0.0 and float(r.gap_m) <= 0.02, "dormindo em %s virado %d%s: %.1f cm no chão (%s), vão %.1f cm" % [at, (turn % 4) * 90, " (idoso)" if turn >= 4 else "",
				float(r.floor_m) * 100.0, r.floor_part, float(r.gap_m) * 100.0])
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


## O idoso tem as costas curvas em pé; deitado, elas ficam retas: no chão da rua ele encosta (ficava 9 cm no ar) e na cama não entra nela.
func test_an_old_sleeper_lies_flat_on_the_street_and_in_bed() -> void:
	NpcActor.frozen = false
	for age in [66, 82]:
		for bed in [false, true]:
			var actor := NpcActor.new()
			tree.root.add_child(actor)
			actor.setup(16, Vector2i.ZERO, SLEEP, preload("res://Store/action_labels.gd").new())
			actor.apply_observable({"stage": "Elder", "age": age, "sex": "Male", "height_cm": 170})
			actor._set_hat("none" if bed else "straw")
			actor.enable_bed(bed)
			actor.set_detail(true)
			for i in 30:
				actor.advance(0.05)
			check(float(actor.form.stoop) > 0.0 and actor._rig.active, "é um corpo de costas curvas, com o rig")
			var r := ClipProbe.probe(actor, func(_p: Vector3) -> float: return 0.0, ClipProbe.boxes_of(actor._bed, "cama") if bed else [], true)
			check(float(r.floor_m) <= 0.0 and float(r.box_m) <= 0.0 and (bed or float(r.gap_m) <= 0.02), "%d anos, cama %s: vão %.1f cm, no chão %.1f cm (%s), na cama %.1f cm (%s)" % [
				age, bed, float(r.gap_m) * 100.0, float(r.floor_m) * 100.0, r.floor_part, float(r.box_m) * 100.0, r.box_part])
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
	app.queue_free()


## O chão que se vê em `p`: o mais alto entre a malha do terreno e as peças rentes ao chão das ruas e dos quintais (lidas do que foi enviado
## para desenhar, não de `ground_at`). A água não conta: é nela que se entra.
static func _drawn_top(view: Node, p: Vector3) -> float:
	var top := -INF
	var data: Dictionary = view.terrain._surface
	var vertices: PackedVector3Array = Surface.mesh_of(data).surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
	for k in range(0, data.indices.size(), 3):
		var a: Vector3 = vertices[data.indices[k]]
		var b: Vector3 = vertices[data.indices[k + 1]]
		var c: Vector3 = vertices[data.indices[k + 2]]
		var hit: Variant = Geometry3D.ray_intersects_triangle(Vector3(p.x, 5.0, p.z), Vector3.DOWN, a, b, c)
		if hit != null:
			top = maxf(top, (hit as Vector3).y)
	for node: MultiMeshInstance3D in [view.ground.roads_instance, view.ground.lots_instance]:
		var buffer := node.multimesh.buffer
		for i in range(0, node.multimesh.instance_count * 16, 16):
			var half := Vector3(absf(buffer[i]), absf(buffer[i + 5]), absf(buffer[i + 10])) * 0.5 # as placas são caixas sem giro
			var at := Vector3(buffer[i + 3], buffer[i + 7], buffer[i + 11])
			if half.y <= 0.03 and at.y < 0.05 and absf(p.x - at.x) <= half.x and absf(p.z - at.z) <= half.z:
				top = maxf(top, at.y + half.y)
	return top


## O motor aceita água no quintal e no caminho da porta: ali se vê a água e se pisa no leito, sem placa por cima.
func test_a_yard_and_a_door_path_over_water_have_no_slab_above_the_feet() -> void:
	NpcActor.frozen = false
	var croft: Array = []
	for y in range(2, 6):
		croft.append({"x": 3, "y": y})
	var app = await _app([], {"croft": croft, "frontPath": [{"x": 4, "y": 3}, {"x": 4, "y": 4}], "street": null})
	var view = app.world_view
	check(view.ground.lot_pieces > 0 and view.ground.lots_instance.multimesh.buffer.size() >= view.ground.lot_pieces * 16, "o quintal está desenhado")
	check(_drawn_top(view, Vector3(3.5, 0, 2.5)) > 0.01 and _drawn_top(view, Vector3(4.5, 0, 3.5)) > 0.01, "o quintal e o caminho secos têm a placa")
	check(view.ground.fences.has(Vector2i(3, 5)), "a cerca do quintal continua na água")
	for cell in [Vector2i(3, 3), Vector2i(3, 4), Vector2i(3, 5), Vector2i(4, 3), Vector2i(4, 4)]:
		for at in [Vector2(0.2, 0.25), Vector2(0.52, 0.47), Vector2(0.8, 0.3), Vector2(0.4, 0.8)]:
			var p := Vector3(cell.x + at.x, 0, cell.y + at.y)
			var off := _drawn_top(view, p) - _floor(view, p)
			check(off >= -0.001 and off <= 0.03, "em %s o chão que se vê está %.1f cm acima do que se pisa" % [p, off * Grid.cell_meters * 100.0])
	var actor = view.npc_nodes[7]
	actor.set_detail(true)
	for cell in [Vector2i(3, 4), Vector2i(4, 4), Vector2i(3, 5)]:
		actor.move_to(cell, 1.0)
		for i in 40:
			actor.advance(0.05)
		var gap := INF
		for i in 2:
			for foot: MeshInstance3D in actor._rig._ankles[i].find_children("*", "MeshInstance3D", true, false):
				var near := Vector3.INF
				var least := INF
				for q in ClipProbe.mesh_points(foot.mesh): # o ponto da sola mais perto do chão; a medida é contra o que está desenhado ali
					var w: Vector3 = foot.global_transform * q
					if w.y - _floor(view, w) < least:
						least = w.y - _floor(view, w)
						near = w
				gap = minf(gap, (near.y - _drawn_top(view, near)) * Grid.cell_meters)
		check(gap >= -0.01 and gap <= 0.02, "no quintal molhado %s o pé está a %.1f cm do chão desenhado" % [cell, gap * 100.0])
	view.terrain.relief.clear()
	var data: Dictionary = view.terrain._surface
	view.terrain._surface = {} # o terreno sai e volta (monta em segundo plano): o quintal volta inteiro e abre o vau de novo
	view.terrain.attached.emit()
	view._process(0.016)
	view.terrain._surface = data
	view.terrain._fill_relief()
	check(_drawn_top(view, Vector3(3.52, 0, 4.47)) > 0.01, "sem o terreno a placa volta")
	view.terrain.attached.emit()
	view._process(0.016)
	check(_drawn_top(view, Vector3(3.52, 0, 4.47)) < -0.05, "com ele o vau reabre")
	app.queue_free()


## O controle do teste da margem: no plano, sem assento medido, quem senta também tem os pés no chão (a falha era da pose, não da margem).
func test_sitting_without_a_seat_keeps_the_feet_on_flat_ground() -> void:
	NpcActor.frozen = false
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(9, Vector2i.ZERO, IDLE, preload("res://Store/action_labels.gd").new())
	actor.set_detail(true)
	actor.use_motion = "sit"
	for i in 50:
		actor.advance(0.05)
	var r := ClipProbe.probe(actor, func(_p: Vector3) -> float: return 0.0, [], true)
	check(actor._rig.sit_w > 0.9 and float(r.gap_m) <= 0.02 and float(r.floor_m) <= 0.0,
		"sentado no plano: os pés a %.1f cm do chão, dentro %.1f cm (%s)" % [float(r.gap_m) * 100.0, float(r.floor_m) * 100.0, r.floor_part])
	actor.free()


## Sentado ou ajoelhado na margem: nada do corpo dentro do chão; sentado, os pés nele.
func test_sitting_and_kneeling_on_the_bank() -> void:
	NpcActor.frozen = false
	var app = await _app()
	var view = app.world_view
	var floor_y := func(p: Vector3) -> float: return _floor(view, p)
	for motion in ["sit", "kneel"]:
		for at: Vector2i in [Vector2i(4, 5), Vector2i(5, 6)]:
			for turn in 4:
				var actor := NpcActor.new()
				view.npcs.add_child(actor)
				actor.setup(9, at, IDLE, preload("res://Store/action_labels.gd").new())
				actor.ground_zone = view.terrain.relief
				actor.ground_probe = view.ground_at
				actor.set_detail(true)
				actor.use_motion = motion
				actor.rotation.y = turn * PI / 2.0
				for i in 50:
					actor.advance(0.05)
				var r := ClipProbe.probe(actor, floor_y, [], true)
				var where := "%s em %s virado %d" % [motion, at, turn * 90]
				check(float(r.floor_m) <= 0.0, "%s: %.1f cm no chão (%s)" % [where, float(r.floor_m) * 100.0, r.floor_part])
				if motion == "sit":
					check(actor._rig.sit_w > 0.9 and float(r.gap_m) <= 0.02, "%s: os pés a %.1f cm do chão" % [where, float(r.gap_m) * 100.0])
				actor.free()
	app.queue_free()


## Um morador novo no jogo, já com a sonda, de perto (`detail`) ou de longe.
func _newcomer(view: Node, at: Vector2i, detail: bool) -> Node3D:
	var actor := NpcActor.new()
	view.npcs.add_child(actor)
	actor.setup(9, at, IDLE, preload("res://Store/action_labels.gd").new())
	actor.ground_zone = view.terrain.relief
	actor.ground_probe = view.ground_at
	actor.set_detail(detail)
	return actor


## Anda a rota do jogo até o fim e mais meio segundo. No ar, a altura é a do motor e o pé não procura o chão; nenhum quadro dá tranco
## (`jump`: o que o corpo muda de altura num quadro além do que a rota muda); no fim, os pés no leito.
func _travel(view: Node, actor: Node3D, info: Dictionary, name: String) -> void:
	NpcActor.world_tick = 0.0
	check(view.npcs._apply_route(actor, info), "%s: tem rota" % name)
	var end: float = actor.walk.end_tick * 3600.0
	var off := 0.0
	var off_at := Vector3.ZERO
	var jump := 0.0
	var probed := 0
	var aloft := 0
	var over_bank := 0
	var before := 0.0
	var high := 0.0 # há quanto tempo está no ar
	for i in int((end + 0.5) * 60.0):
		NpcActor.world_tick = i / 60.0 / 3600.0
		if actor.aloft and actor.walk.done: # o motor diz que pousou
			view.npcs._lift(actor, {})
		actor.advance(1.0 / 60.0)
		var engine: float = actor.walk.position.y
		var gap := actor.position.y - engine
		jump = maxf(jump, absf(gap - before))
		before = gap
		high = high + 1.0 / 60.0 if engine > 0.0001 else 0.0
		if high > 0.2:
			aloft += 1
			over_bank += 1 if view.terrain.relief.has(Grid.to_cell(actor.position)) else 0
			probed += 1 if actor.probing() else 0
			if absf(gap) > off:
				off = absf(gap)
				off_at = actor.position
	check(aloft > 20 and over_bank > 5, "%s: passou no ar por cima da margem (%d e %d quadros)" % [name, aloft, over_bank])
	check(off < 0.001, "%s: no ar, a altura é a do motor (até %.0f cm fora, em %s)" % [name, off * Grid.cell_meters * 100.0, off_at])
	eq(probed, 0, "%s: no ar o pé não procura o chão" % name)
	check(jump < 0.04, "%s: sem tranco (%.0f cm num quadro)" % [name, jump * Grid.cell_meters * 100.0])
	var r := ClipProbe.probe(actor, func(p: Vector3) -> float: return _floor(view, p), [], true)
	var near: float = 0.02 if actor._rig != null and actor._rig.active else 0.06 # de longe a perna não dobra: o corpo fica no mais alto da ladeira sob ele
	check(_floor(view, actor.position) < -0.05 and float(r.floor_m) <= 0.0 and float(r.gap_m) <= near,
		"%s: acaba com os pés no leito (vão %.1f cm, dentro %.1f cm)" % [name, float(r.gap_m) * 100.0, float(r.floor_m) * 100.0])


## #698: quem viaja voando cruza a margem na altura do motor e pousa dentro da água; e quem passa por cima de um telhado junto dela desce
## até ela. A sonda só olha x e z: puxava os dois para o chão num quadro.
func test_a_flight_and_a_roof_beside_the_water_keep_the_height_of_the_engine() -> void:
	NpcActor.frozen = false
	var app = await _app()
	var view = app.world_view
	for detail in [true, false]:
		var over: Array = [Vector2i(8, 2), Vector2i(8, 2), Vector2i(8, 3), Vector2i(8, 4), Vector2i(8, 5), Vector2i(8, 6), Vector2i(8, 7), Vector2i(8, 8), Vector2i(8, 7), Vector2i(8, 6), Vector2i(8, 5), Vector2i(8, 5)]
		var flier := _newcomer(view, over[0], detail)
		_travel(view, flier, {"id": 9, "cell": over[0], "aloft": true, "power": {"air": {"kind": "flight", "route": over, "start": 0.0, "end": 9000.0,
			"route_heights": [0.0, 3.0, 3.0, 3.0, 3.0, 3.0, 3.0, 3.0, 3.0, 3.0, 3.0, 0.0]}}}, "voo, rig=%s" % detail)
		flier.free()
		var roof: Array = [Vector2i(8, 2), Vector2i(8, 3), Vector2i(8, 4), Vector2i(8, 5)]
		var walker := _newcomer(view, roof[0], detail)
		_travel(view, walker, {"id": 9, "cell": roof[0], "route": roof, "route_over": [1, 2], "departed": 0.0, "arrival": 5.0 / 3600.0}, "telhado, rig=%s" % detail)
		walker.free()
	NpcActor.world_tick = 0.0
	app.queue_free()


## O sinal vem do motor (`power.air`), pela mensagem e pelo retrato novo, e quem deixa de voar volta a pisar no chão.
func test_the_engine_says_who_is_in_the_air_over_the_water() -> void:
	NpcActor.frozen = false
	var app = await _app()
	var view = app.world_view
	var actor = view.npc_nodes[7]
	var npc := {"id": {"value": 7}, "location": {"x": 8, "y": 5}, "currentAction": 2, "city": {"value": "city-a"}}
	for kind in ["flight", "leap", "tether", ""]:
		npc["power"] = {"manifested": true, "charge": 0.0, "energy": 5, "energyMax": 5, "casts": []}
		if kind != "":
			npc.power["air"] = {"kind": kind, "height": 3.0, "startMs": 0, "endMs": 9000, "apex": 3.0}
		app.stream.delta_applied.emit(preload("res://tests/test_street_life.gd").delta(11, {"npcUpserts": [npc]}))
		eq(actor.aloft, kind != "", "power.air '%s' chega ao boneco" % kind)
		actor.clear_route()
		actor._t = 1.0
		actor.position = Grid.to_world(Vector2i(8, 5))
		for i in 30:
			actor.advance(1.0 / 60.0)
		check(absf(actor.position.y) < 0.001 if kind != "" else actor.position.y < -0.05, "'%s': altura %.3f" % [kind, actor.position.y])
	app.queue_free()


## As poses de poder com os pés no chão (a aterrissagem, a carga, o disparo) na ladeira da margem: cada pé acha o chão dele. Elas põem os pés
## por conta própria e entravam até 6 cm na margem. A arrancada corre (tira os dois pés do chão): dela só se cobra não entrar.
func test_the_power_poses_on_foot_stand_on_the_bank() -> void:
	const Poses := preload("res://Scenes/power/power_poses.gd")
	NpcActor.frozen = false
	var app = await _app()
	var view = app.world_view
	for pose in Poses.NAMES.filter(func(name): return not name in Poses.AIRBORNE):
		for z in [4.8, 5.1, 5.3, 5.5, 5.8]:
			for turn in 4:
				var actor := _newcomer(view, Vector2i(8, 5), true)
				actor.position = Vector3(8.5, 0, z)
				actor.rotation.y = turn * PI / 2.0
				actor.power = preload("res://Scenes/power/power_body.gd").new(actor)
				for i in 30:
					actor.power.strike_pose(pose)
					actor.power.step(1.0 / 60.0)
					actor.advance(1.0 / 60.0)
				var r := ClipProbe.probe(actor, func(p: Vector3) -> float: return _floor(view, p), [], true)
				check(float(r.floor_m) <= 0.0 and (pose == "dash" or float(r.gap_m) <= 0.02), "%s em z=%.1f virado %d: dentro %.1f cm (%s), vão %.1f cm" % [
					pose, z, turn * 90, float(r.floor_m) * 100.0, r.floor_part, float(r.gap_m) * 100.0])
				actor.free()
	app.queue_free()


## O corpo do jogador (e o salto e a amarra) sobe só no desenho (`PowerBody.lift`): por cima da margem a base não desce; ao pousar na água os
## pés vão ao leito sem tranco, com o mundo andando ou em pausa.
func test_the_body_of_the_player_flies_level_over_the_bank_and_lands_in_the_water() -> void:
	NpcActor.frozen = false
	var app = await _app()
	var view = app.world_view
	var floor_y := func(p: Vector3) -> float: return _floor(view, p)
	var actor := _newcomer(view, Vector2i(8, 3), true)
	actor.driven = true
	actor.power = preload("res://Scenes/power/power_body.gd").new(actor)
	for paused in [false, true]:
		actor.set_fine(Vector2(8.5, 3.5))
		for i in 30:
			actor.advance(1.0 / 60.0)
		actor.aloft = true
		actor.power.lift = 2.0
		actor.power.strike_pose("hover")
		var low := 0.0
		for i in 120:
			actor.set_fine(Vector2(8.5, 3.5 + i / 60.0))
			actor.advance(1.0 / 60.0)
			low = minf(low, actor.position.y)
		check(low > -0.001, "no ar a base fica no plano (desceu %.0f cm)" % (-low * Grid.cell_meters * 100.0))
		actor.aloft = false
		actor.power.lift = 0.0
		actor.power.strike_pose("")
		NpcActor.frozen = paused
		var jump := 0.0
		var last: float = actor.position.y
		for i in 60:
			actor.advance(1.0 / 60.0)
			jump = maxf(jump, absf(actor.position.y - last))
			last = actor.position.y
		check(paused or jump < 0.04, "pousa sem tranco (%.0f cm num quadro)" % (jump * Grid.cell_meters * 100.0))
		check(actor.position.y < -0.05, "pousa no leito, em pausa=%s (%.3f)" % [paused, actor.position.y])
		if not paused:
			var r := ClipProbe.probe(actor, floor_y, [], true)
			check(float(r.floor_m) <= 0.0 and float(r.gap_m) <= 0.02, "os pés no leito (vão %.1f cm, dentro %.1f cm)" % [float(r.gap_m) * 100.0, float(r.floor_m) * 100.0])
	NpcActor.frozen = false
	app.queue_free()


## Mapa sem rio: nada de relevo, tudo no plano, e a trilha inteira desenhada.
func test_a_map_without_a_river_stays_flat() -> void:
	NpcActor.frozen = false
	var app = await _app([], {}, false)
	var view = app.world_view
	check(view.terrain.relief.is_empty() and view.terrain.quoin_count() == 0, "sem relevo nem quina")
	check(not view.ground.crosses_water() and view.ground.fords.is_empty(), "sem vau")
	check(view.ground.drawn_roads.has(Vector2i(2, 4)), "a trilha passa inteira")
	check(is_nan(view.ground_at(Vector3(2.5, 0, 4.5))), "o chão é o plano da rota")
	var actor = view.npc_nodes[7]
	actor.set_detail(true)
	actor.move_to(Vector2i(2, 5), 1.0)
	for i in 40:
		actor.advance(0.05)
		check(absf(actor.position.y) < 0.001, "anda no plano (%.3f)" % actor.position.y)
	view._fit_shore()
	view._on_terrain()
	app.queue_free()
