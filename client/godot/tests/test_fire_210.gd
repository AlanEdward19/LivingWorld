extends "res://tests/test_base.gd"
## #210: o cliente desenha o incêndio só do que o motor diz: `livingState.fires` no retrato, `fireUpserts`/`fireRemoved` no delta (forma em
## tests/contracts), a fuligem pelo `burntPm` do estado do prédio e quem apaga pelo `body` do observável. Sem fogo não existe nó nem conta.

const T := preload("res://tests/test_inspector.gd")
const O := preload("res://tests/observable_fixtures.gd")
const Validator := preload("res://Contract/shape_validator.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const FireRenderer := preload("res://Scenes/render/fire_renderer.gd")

const Describe := preload("res://Scenes/inspector_describe.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const Grid := preload("res://Scenes/grid.gd")
const DevSteps := preload("res://Scenes/dev_steps.gd")

const HOUSE := 4


static func fire(id: int, heat: int, extra := {}) -> Dictionary:
	var body := {"id": id, "kind": "building", "location": {"x": 2, "y": 2}, "width": 4, "height": 3, "heatPm": heat, "burntPm": 100,
		"cause": "cozinha", "crew": 2, "buildingId": HOUSE}
	body.merge(extra, true)
	return body


static func city_app(tree: SceneTree, fires: Array) -> Node:
	var env := O.city()
	env.payload.livingState["fires"] = fires
	var fake = O.transport()
	fake.on("GET /visual/subscribe?scope=City", {"status": 200, "body": env})
	var app = await T.make_app(tree, fake)
	await app.enter_scope("City", "city-a")
	return app


static func state_of(app, burnt: Variant) -> Dictionary:
	var raw: Dictionary = O.city().payload.livingState.buildingStates[0]
	if burnt != null:
		raw["burntPm"] = burnt
	return raw


func test_fixtures_follow_the_contract_shapes() -> void:
	var city: Dictionary = Validator.load_shape("city-subscribe").payload.livingState
	var delta: Dictionary = Validator.load_shape("visual-delta").payload
	var woods := fire(2, 50, {"kind": "woods"})
	woods.erase("buildingId")
	eq(Validator.validate([fire(1, 500), woods], city["fires?"] if city.has("fires?") else city.fires), [], "focos do retrato")
	eq(Validator.validate([fire(1, 500)], delta["fireUpserts?"] if delta.has("fireUpserts?") else delta.fireUpserts), [], "fireUpserts")


func test_without_fire_there_is_no_node_no_light_and_no_script_per_frame() -> void:
	var app = await city_app(tree, [])
	var fires = app.world_view.fires
	eq(fires.get_child_count(), 0, "nenhum nó sem fogo")
	check(not fires.is_processing(), "nenhuma conta por quadro sem fogo")


func test_the_fire_of_the_engine_burns_on_the_house_and_goes_out_with_it() -> void:
	var app = await city_app(tree, [fire(1, 200)])
	var fires = app.world_view.fires
	var weak: int = fires.flames.multimesh.instance_count
	check(weak > 0 and fires.flames.visible and fires.smoke.visible, "chamas e fumaça no foco")
	eq(fires.lights.size(), 1, "uma luz por foco")
	app.stream.delta_applied.emit(O.delta({"fireUpserts": [fire(1, 900)]}))
	check(fires.flames.multimesh.instance_count > weak, "mais forte, mais chamas: %d > %d" % [fires.flames.multimesh.instance_count, weak])
	app.stream.delta_applied.emit(O.delta({"fireRemoved": [1]}))
	eq(fires.flames.multimesh.instance_count, 0, "apagou: nenhuma chama")
	check(not fires.flames.visible and fires.lights.is_empty() and not fires.is_processing(), "nada mais roda depois do fogo")


func test_a_fire_that_arrives_while_the_client_catches_up_is_drawn_at_the_end_of_the_slice() -> void:
	var app = await city_app(tree, [])
	var fires = app.world_view.fires
	app.store.burst.hold(app.store, true)
	app.stream.delta_applied.emit(O.delta({"fireUpserts": [fire(1, 400)]}))
	eq(fires.get_child_count(), 0, "durante a fatia nada é redesenhado")
	app.store.burst.hold(app.store, false)
	check(fires.get_child_count() > 0 and fires.flames.multimesh.instance_count > 0, "no fim da fatia o fogo aparece")


func test_a_city_on_fire_stays_inside_the_fixed_ceiling() -> void:
	var many: Array = []
	for i in 120:
		many.append(fire(i + 1, 1000, {"location": {"x": i, "y": 0}}))
	var app = await city_app(tree, many)
	var fires = app.world_view.fires
	check(fires.flames.multimesh.instance_count <= FireRenderer.MAX_FLAMES, "teto de chamas")
	check(fires.smoke.multimesh.instance_count <= FireRenderer.MAX_SMOKE, "teto de fumaça")
	eq(fires.lights.size(), FireRenderer.MAX_LIGHTS, "teto de luzes")
	eq(fires.get_child_count(), 4 + FireRenderer.MAX_LIGHTS, "chamas, fumaça, fuligem, janelas (#869) e as luzes: o número de nós não cresce com o fogo")


func test_the_mark_of_the_fire_stays_until_the_engine_says_it_was_repaired() -> void:
	var app = await city_app(tree, [])
	var fires = app.world_view.fires
	app.stream.delta_applied.emit(O.delta({"buildingStateUpserts": [state_of(app, 200)]}))
	var few: int = fires.soot.multimesh.instance_count if fires.soot != null else 0
	check(few > 0, "fuligem no prédio queimado")
	app.stream.delta_applied.emit(O.delta({"buildingStateUpserts": [state_of(app, 700)]}))
	check(fires.soot.multimesh.instance_count > few, "mais estrago, mais fuligem")
	app.stream.delta_applied.emit(O.delta({"buildingStateUpserts": [state_of(app, null)]}))
	eq(fires.soot.multimesh.instance_count, 0, "consertado: parede limpa")


func test_who_fights_the_fire_throws_water_facing_it() -> void:
	var env := O.city()
	env.payload.livingState["fires"] = [fire(1, 600)]
	env.payload.livingState.npcs[0].observable["body"] = {"state": "firefighting", "label": "Apagando o incêndio", "pose": "douse", "with": null}
	var fake = O.transport()
	fake.on("GET /visual/subscribe?scope=City", {"status": 200, "body": env})
	var app = await T.make_app(tree, fake)
	await app.enter_scope("City", "city-a")
	var actor = app.world_view.npcs.nodes[7]
	check(UseMotion.drawn_here("douse"), "a pose tem desenho próprio")
	eq(String(actor.get_meta("body_pose", "")), "douse", "a pose que o motor mandou")
	eq(String(actor.thought_text), "", "sem um rótulo sobre cada uma das dezenas de pessoas em volta do fogo")
	var rect := Rect2(2, 2, 4, 3)
	var to := Vector2(clampf(actor.position.x, rect.position.x, rect.end.x), clampf(actor.position.z, rect.position.y, rect.end.y)) - Vector2(actor.position.x, actor.position.z)
	if to.length() > 0.01:
		check(absf(angle_difference(actor.rest_yaw, atan2(to.x, to.y))) < 0.01, "virado para o fogo")


func test_the_building_sheet_says_it_is_burning_and_how_much_was_lost() -> void:
	var app = await city_app(tree, [fire(1, 500)])
	app.stream.delta_applied.emit(O.delta({"buildingStateUpserts": [state_of(app, 230)]}))
	var text := "\n".join(Describe.building_state(app.world_view.store, app.registry, HOUSE).lines)
	check(text.contains("Pegando fogo: 2 apagando"), text)
	check(text.contains("Queimado: 23%"), text)


## #1018: a casa tem parede entre a cama e a porta. Quem sai (ou é levado, desmaiado) anda só pelas células que o motor mandou, e quem ele tira sem rota
## aparece lá fora: nenhum trecho é inventado pelo cliente.
func test_who_is_taken_out_of_the_burning_house_follows_only_the_way_of_the_engine() -> void:
	var app = await city_app(tree, [fire(1, 600)])
	var view = app.world_view
	var house: Dictionary = view.store.buildings[HOUSE]
	house.footprint = []
	for x in 4:
		for y in 3:
			house.footprint.append({"cell": Vector2i(x, y), "material": 1})
	house.doors = [{"a": Vector2i(3, 3), "b": Vector2i(4, 3), "material": 2}]
	var bed: Vector2i = house.cell
	var out: Vector2i = house.cell + Vector2i(3, 4)
	# a parede de dentro fica entre as colunas 1 e 2, com a passagem na linha 0: da cama vai-se por ela, e só então à porta
	var way: Array = [bed, house.cell + Vector2i(3, 0), out]
	var ids: Array = view.npcs.nodes.keys()
	var id: int = ids[0]
	var actor = view.npcs.nodes[id]
	view.npcs.clock.paused = false
	actor.clear_route()
	actor.move_to(bed, 0.001)
	var npc: Dictionary = view.store.npcs[id]
	npc.route = way
	npc.departed = view.npcs.clock.tick
	npc.arrival = view.npcs.clock.tick + 0.01
	npc.cell = bed
	npc.obs["body"] = {"state": "carried", "label": "No colo", "pose": "carried", "with": ids[1]}
	view.npcs.on_changed(id, bed, bed, actor.action)
	check(actor.walk != null, "o desmaiado anda pela rota de quem o leva")
	if actor.walk != null:
		eq(actor.walk.cells, way, "só as células do motor")
	npc.route = []
	npc.cell = out
	actor.clear_route()
	actor.move_to(bed, 0.001)
	view.npcs.on_changed(id, bed, out, actor.action)
	check(actor.walk == null, "sem rota do motor não há caminho inventado")
	eq(actor.cell, out, "aparece lá fora")


func test_the_measuring_step_lights_fires_on_the_buildings_near_the_cell_and_only_in_the_drawing() -> void:
	var app = await city_app(tree, [])
	eq(DevSteps.light_fires(app.store, Vector2i(3, 3), 5, 900), app.store.buildings.size(), "um foco por prédio que existe")
	app.store.fires_changed.emit()
	check(app.world_view.fires.flames.multimesh.instance_count > 0, "arde na tela")
	check(app.store.fires.keys().all(func(id): return id < 0), "id de teste, nunca o do motor")


## A mesma casa em outra escala (a vila do menu) tem outra espessura e outro beiral: não pode receber a malha guardada da primeira.
func test_the_same_house_in_another_scale_has_its_own_roof() -> void:
	var tops := []
	for unit: float in [1.0, 0.5]:
		var made := Forms.shape("saltbox", Vector2i(7, 4), 2, 3.0, 0.0, unit, 3)
		tops.append((Forms.meshes(made).roof as Mesh).get_aabb().end.y - made.rise)
	check(absf(tops[0] - 2.0 * tops[1]) < 0.001, "a espessura do telhado segue a escala: %s" % [tops])


func test_soot_and_flames_sit_on_the_real_roof_of_every_house_form() -> void:
	var seen := {}
	for size in [Vector2i(7, 4), Vector2i(4, 7), Vector2i(5, 5)]:
		for form in Forms.FORMS:
			var made := Forms.shape(form, size, 2, 3.0, 0.0, 1.0, 3)
			var shape := {"height": made.wall_top, "made": made, "lo": Vector2.ZERO, "span": Vector2(size)}
			var faces: PackedVector3Array = Forms.meshes(made).roof.get_faces()
			var turn := Basis.IDENTITY if made.axis_x else Basis(Vector3.UP, -PI / 2.0)
			for u: float in [0.12, 0.37, 0.81]:
				for v: float in [0.17, 0.44, 0.9]:
					var on: Dictionary = FireRenderer._roof_point(shape, u, v)
					var local: Vector3 = turn.inverse() * (on.at - Vector3(size.x / 2.0, made.wall_top, size.y / 2.0))
					var top := -INF # a face mais alta da malha desenhada naquele ponto
					for i in range(0, faces.size(), 3):
						var hit = Geometry3D.ray_intersects_triangle(Vector3(local.x, 50, local.z), Vector3.DOWN, faces[i], faces[i + 1], faces[i + 2])
						if hit != null:
							top = maxf(top, hit.y)
					check(absf(top - local.y) < 0.02, "%s %s (%s, %s): %f no telhado %f" % [form, size, u, v, local.y, top])
					check(on.normal.y > 0.2, "a normal sai do telhado")
			seen[form] = true
	eq(seen.size(), Forms.FORMS.size(), "todas as formas")


## #308: um relevo em metros por canto de célula.
static func hills(height_of: Callable) -> void:
	var corners := PackedFloat32Array()
	for y in 61:
		for x in 61:
			corners.append(height_of.call(x, y))
	Grid.use_hills(corners.to_byte_array(), 60, 60)


## Onde cada peça foi posta (sem tela o MultiMesh não devolve as transformações).
static func origins(fires, lot: String) -> Array:
	return fires.drawn[lot].map(func(piece): return piece[0])


func test_the_fire_on_a_terrace_climbs_with_the_house_once_and_not_twice() -> void:
	Grid.clear_hills()
	var app = await city_app(tree, [fire(1, 900, {"burntPm": 700})])
	var fires = app.world_view.fires
	var lots := ["flames", "smoke", "soot"]
	var before := {}
	for lot: String in lots:
		before[lot] = origins(fires, lot)
	var lamp: float = fires.lights[0].position.y
	hills(func(_x, _y): return 6.0)
	app.world_view.relief_changed()
	var up := Grid.units(6.0)
	for lot: String in lots:
		var now := origins(fires, lot)
		eq(now.size(), before[lot].size(), "%s: o mesmo desenho" % lot)
		check(now.size() > 0, "%s: há o que medir" % lot)
		for i in now.size():
			check(absf(now[i].origin.y - before[lot][i].origin.y - up) < 0.001, "%s %d subiu um patamar só: %f" % [lot, i, now[i].origin.y - before[lot][i].origin.y])
	check(absf(fires.lights[0].position.y - lamp - up) < 0.001, "a luz sobe junto")
	Grid.clear_hills()
	app.world_view.relief_changed()
	for lot: String in lots:
		eq(origins(fires, lot), before[lot], "%s: sem relevo volta ao de sempre" % lot)


func test_crops_and_woods_burn_on_the_slope() -> void:
	hills(func(x, _y): return x * 1.5)
	for kind: String in ["crop", "woods"]:
		var open := fire(7, 800, {"kind": kind, "burntPm": 600, "location": {"x": 20, "y": 20}, "width": 6, "height": 6})
		open.erase("buildingId")
		var app = await city_app(tree, [open])
		var fires = app.world_view.fires
		for flame: Transform3D in origins(fires, "flames"):
			check(absf(flame.origin.y - Grid.lift_at(flame.origin.x, flame.origin.z)) < 0.001, "%s: a chama nasce no chão da encosta" % kind)
		for puff: Transform3D in origins(fires, "smoke"):
			check(puff.origin.y > Grid.lift_at(puff.origin.x, puff.origin.z), "%s: a fumaça sai de cima do chão" % kind)
		for ash: Transform3D in origins(fires, "soot"):
			for end: float in [0.0, 1.0]: # a base e a ponta da mancha: deitada na encosta, nem enterrada nem no ar
				var at: Vector3 = ash.origin + ash.basis.y * end
				check(absf(at.y - Grid.lift_at(at.x, at.z) - 0.05) < 0.02, "%s: a cinza deita no chão (%f)" % [kind, at.y - Grid.lift_at(at.x, at.z)])
	Grid.clear_hills()
