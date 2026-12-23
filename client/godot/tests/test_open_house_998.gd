extends "res://tests/test_base.gd"
## #998: na 3ª e na 1ª pessoa o nome do prédio não atravessa parede nem vira risco ilegível. #1002: a casa aberta tem piso (e nada da rua
## aparece nele), e com o mundo em pausa quem dorme está deitado.

const T := preload("res://tests/test_inspector.gd")
const G := preload("res://tests/test_city_ground.gd")
const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

const SLEEP := 1
const IDLE := 5


func test_building_names_do_not_show_through_walls_in_the_street_view_998() -> void:
	var app = await G.city_app(tree)
	app.set_process(false)
	var labels = app.world_view.building_labels
	labels.set_zoom(8.0, true) # de perto na vista de cima, com os nomes à vista
	var label: Label3D = labels.labels[4]
	check(label.visible and label.no_depth_test and label.visibility_range_end == 0.0, "vista de cima de perto: como sempre")
	app.rig.follow(app.world_view.npc_nodes[7])
	for mode in [app.rig.THIRD, app.rig.FIRST]:
		app.rig.set_mode(mode)
		check(not label.no_depth_test, "%s: a parede tapa o nome" % mode)
		var reach: float = label.visibility_range_end
		check(reach > 0.0, "%s: o nome tem alcance" % mode)
		var px := 0.0045 * 40.0 * 900.0 / (2.0 * maxf(reach, 0.01) * tan(deg_to_rad(app.rig.camera.fov * 0.5))) if reach > 0.0 else 0.0
		check(px >= 10.0, "%s: no fim do alcance o texto ainda tem %.1f px" % [mode, px])
	labels.rebuild(app.store, app.registry, app.world_view.buildings.nodes) # nome novo no meio da rua
	check(not labels.labels[4].no_depth_test and labels.labels[4].visibility_range_end > 0.0, "o rótulo refeito segue a regra da rua")
	app.rig.set_mode(app.rig.ISO)
	check(labels.labels[4].no_depth_test and labels.labels[4].visibility_range_end == 0.0, "de volta à vista de cima: como sempre")
	app.queue_free()


func _floor_of(app: Node) -> MeshInstance3D:
	return app.world_view.buildings.get_node_or_null("OpenFloor_4")


func test_the_open_house_has_a_floor_of_its_own_1002() -> void:
	var app = await G.city_app(tree)
	app.set_process(false)
	var renderer = app.world_view.buildings
	check(_floor_of(app) == null, "fechada, nenhuma malha a mais")
	renderer.set_opened({4: true})
	var floor_node := _floor_of(app)
	check(floor_node != null, "a casa aberta tem piso")
	if floor_node == null:
		app.queue_free()
		return
	var at: AABB = floor_node.global_transform * floor_node.get_aabb()
	var box: AABB = renderer.nodes[4].get_meta("box")
	check(absf(at.position.x - box.position.x) < 0.01 and absf(at.position.z - box.position.z) < 0.01 and absf(at.size.x - box.size.x) < 0.01
		and absf(at.size.z - box.size.z) < 0.01, "o piso cobre a planta: %s em %s" % [at, box])
	check(at.end.y > 0.005 and at.end.y < 0.02, "acima da terra e sem engolir o pé (%.3f)" % at.end.y)
	check((floor_node.material_override as StandardMaterial3D).albedo_texture != null, "de tábuas")
	renderer.set_faded({4: true})
	eq(floor_node.transparency, 0.0, "o piso não fica translúcido com o prédio")
	renderer.set_opened({4: true})
	eq(_floor_of(app), floor_node, "a mesma casa aberta não refaz o piso")
	renderer.upsert(app.store.buildings[4], app.store.building_states.get(4, {}))
	check(_floor_of(app) != null, "redesenhar o prédio aberto não tira o piso")
	renderer.set_opened({})
	check(_floor_of(app) == null, "fechou: o piso sai")
	renderer.set_opened({4: true})
	renderer.remove(4)
	check(_floor_of(app) == null, "o prédio saiu: o piso sai com ele")
	app.queue_free()


func test_no_street_is_drawn_under_a_house_1002() -> void:
	FrameCost.unbounded_slices = true
	var counts := []
	for covered in [[], [G.road(1, 1, 0, 9), G.road(2, 1, 1, 9), G.road(1, 2, 3, 9), G.road(2, 2, 1, 9)]]:
		var app = await G.city_app(tree, G.transport(G.world_with_roads(covered)))
		var ground = app.world_view.ground
		for cell in [Vector2i(1, 1), Vector2i(2, 1), Vector2i(1, 2), Vector2i(2, 2)]:
			check(ground.walls.has(cell), "a célula %s é da casa" % cell)
			eq(ground.drawn_roads.has(cell), not covered.is_empty(), "rua do motor em %s" % cell)
		counts.append(ground.road_pieces)
		app.queue_free()
	check(counts[0] > 0, "a rua de fora está desenhada (%d)" % counts[0])
	eq(counts[1], counts[0], "a rua sob a casa não põe peça nenhuma")


## O tronco na horizontal (o eixo de pé do corpo sai da vertical).
func _lies(actor) -> bool:
	return absf(actor._body.global_transform.basis.y.normalized().y) < 0.5


func test_with_the_world_paused_a_sleeper_lies_down_1002() -> void:
	var labels := ActionLabels.new()
	NpcActor.frozen = true
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(3, Vector2i(1, 1), SLEEP, labels)
	actor.advance(0.02)
	check(_lies(actor), "nasceu em pausa, dormindo: deitado")
	actor.set_detail(true)
	actor.advance(0.02)
	check(_lies(actor), "a câmera chegou perto: segue deitado")
	actor.set_far(true)
	actor.set_far(false)
	actor.advance(0.02)
	check(_lies(actor), "foi para longe e voltou: segue deitado")
	var clock: float = actor._clock
	actor.set_action(IDLE, labels)
	actor.advance(0.02)
	check(not _lies(actor), "acordou em pausa: de pé")
	eq(actor._clock, clock, "o tempo da animação não anda em pausa")
	NpcActor.frozen = false
	actor.free()
