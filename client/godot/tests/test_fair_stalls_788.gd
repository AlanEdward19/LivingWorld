extends "res://tests/test_base.gd"
## #788: a feira de rua que o motor diz aberta (`livingState.fairs`, `fairUpserts`/`fairRemoved`) vira barracas no largo e some quando ela fecha.

const Sites := preload("res://tests/test_work_sites.gd")
const Validator := preload("res://Contract/shape_validator.gd")
const FairBook := preload("res://Store/fair_book.gd")
const FairStalls := preload("res://Scenes/render/fair_stalls.gd")
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const Grid := preload("res://Scenes/grid.gd")


static func fair(quantity := 120) -> Dictionary:
	return {"id": 7, "name": "feira", "location": {"x": 1, "y": 1}, "opensAtMs": 0, "closesAtMs": 21600000,
		"stalls": [{"cell": {"x": 0, "y": 2}, "side": 0}, {"cell": {"x": 1, "y": 2}, "side": 0}, {"cell": {"x": 2, "y": 3}, "side": 1}, {"cell": {"x": 1, "y": 4}, "side": 2}],
		"goods": [{"resourceId": 1, "name": "comida", "quantity": quantity, "price": 2}]}


func test_fixtures_follow_the_contract_shapes() -> void:
	eq(Validator.validate([fair()], Validator.load_shape("city-subscribe").payload.livingState["fairs?"]), [], "feiras do retrato")
	var shape: Dictionary = Validator.load_shape("visual-delta").payload
	eq(Validator.validate([fair(0)], shape["fairUpserts?"]), [], "fairUpserts")
	eq(Validator.validate([7], shape["fairRemoved?"]), [], "fairRemoved")


func _nodes(app) -> int:
	return app.world_view.find_children("*", "", true, false).size()


func test_the_stalls_appear_when_the_fair_opens_and_go_when_it_closes_in_one_node_and_one_mesh() -> void:
	var app = await Sites.city_app(tree)
	var layer = app.world_view.fairs
	eq(layer.get_child_count(), 0, "sem feira, nada desenhado")
	var before := _nodes(app)
	app.stream.delta_applied.emit(Sites.delta(11, {"fairUpserts": [fair()]}))
	eq(_nodes(app) - before, 1, "a feira inteira é um nó")
	var node := layer.get_child(0) as MultiMeshInstance3D
	eq(node.multimesh.instance_count, 4, "uma barraca por vaga do motor")
	eq(node.multimesh.mesh.get_surface_count(), 1, "um desenho para todas")
	for i in 4:
		var stall: Dictionary = FairBook.parse(fair()).stalls[i]
		eq(Grid.to_cell(FairStalls.place(stall) * Vector3(0, 0, FairStalls.DEPTH_M)), stall.cell, "a mesa fica na célula do motor")
	app.stream.delta_applied.emit(Sites.delta(12, {"fairUpserts": [fair(80)]}))
	check(layer.get_child(0) == node, "vender não refaz as barracas")
	app.stream.delta_applied.emit(Sites.delta(13, {"fairUpserts": [fair(0)]}))
	check((layer.get_child(0) as MultiMeshInstance3D).multimesh.mesh != FairStalls.mesh_of(true), "esgotada: sem mercadoria na mesa")
	app.stream.delta_applied.emit(Sites.delta(14, {"fairRemoved": [7]}))
	eq(layer.get_child_count(), 0, "fechou: sem barraca")
	check(app.world_view.buildings.posts.props.keys().all(func(id): return int(id) >= 0), "e ninguém mais desvia dela")


func test_who_walks_through_the_square_does_not_touch_a_table() -> void:
	var posts := LampPosts.new()
	var layer := FairStalls.new()
	layer.posts = posts
	layer.rebuild({7: FairBook.parse(fair())})
	for stall in FairBook.parse(fair()).stalls:
		var rect := FairStalls.ground_rect(stall)
		var middle := Grid.to_world(stall.cell)
		check(LampPosts.nearest_prop_m(Vector2(middle.x, middle.z), [rect]) >= 0.3, "o corpo no meio da célula (raio 0,3 m) não encosta na mesa")
		check(absf(rect.get_area() * Grid.cell_meters * Grid.cell_meters - FairStalls.WIDTH_M * FairStalls.DEPTH_M) < 0.001, "a planta é a da mesa: %s" % rect)
		for post in posts.around(Vector2(middle.x, middle.z), 1.0):
			check(post.distance_to(Vector2(middle.x, middle.z)) * Grid.cell_meters >= LampPosts.CLEAR_M - 0.001, "nem o índice do desvio empurra quem passa pelo meio")
	layer.free()


func test_who_is_at_a_stall_looks_at_its_table() -> void:
	var app = await Sites.city_app(tree)
	eq(app.world_view.npcs.target_point({"target": {"kind": "stall", "id": "2,1"}}), Grid.to_world(Vector2i(2, 1)), "o alvo é a célula da mesa")


func test_a_burst_of_deltas_tells_the_fair_once() -> void: # #838
	var app = await Sites.city_app(tree)
	var told := [0]
	app.store.fairs_changed.connect(func(): told[0] += 1)
	app.store.burst.hold(app.store, true)
	app.stream.delta_applied.emit(Sites.delta(11, {"fairUpserts": [fair()]}))
	app.stream.delta_applied.emit(Sites.delta(12, {"fairUpserts": [fair(80)]}))
	eq(told[0], 0, "dentro da fatia, nenhum aviso")
	app.store.burst.hold(app.store, false)
	eq(told[0], 1, "um aviso no fim dela")
	eq(app.world_view.fairs.get_child_count(), 1, "a feira está montada")
