extends "res://tests/test_base.gd"
## #1243: dentro de casa o corpo do jogador pisa o piso dela, em lote de qualquer altura e em qualquer ordem de entrada; e o anel do alvo
## acompanha o corpo. Na rua, a altura volta a ser a do chão onde ele pisa.

const FocusTest := preload("res://tests/test_focus_exit.gd")
const Fx := preload("res://tests/fixtures.gd")
const Grid := preload("res://Scenes/grid.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const BODY := 7
const LOW := Vector2i(1, 1) ## a casa 4, no patamar de baixo
const HIGH := Vector2i(12, 1) ## a casa 5, no de cima
const LOW_M := -3.0
const HIGH_M := 6.0


## Dois patamares planos com uma rampa entre eles.
func _terraces(low_m: float = LOW_M, high_m: float = HIGH_M) -> void:
	Grid.cell_meters = 1.5
	var corners := PackedFloat32Array()
	for y in 21:
		for x in 21:
			corners.append(lerpf(low_m, high_m, clampf((x - 6) / 4.0, 0.0, 1.0)))
	Grid.use_hills(corners.to_byte_array(), 20, 20)


func _house(id: int, occupants: Array) -> Dictionary:
	var cells: Array = []
	for y in 3:
		for x in 3:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
	var people: Array = occupants.map(func(npc): return {"npc": {"value": npc}, "floor": {"value": 0}, "localCell": {"x": 1, "y": 1}})
	var env := Fx.snapshot(0, {"id": {"value": id}, "city": {"value": "city-a"}, "buildingTypeId": -1, "occupancyModeled": true,
		"layout": {"floors": 2, "floorLayouts": [{"level": 0, "cells": cells}, {"level": 1, "cells": cells}]}, "occupants": people}, "Interior")
	env.scope.kind = 2
	return env


func _app() -> Node:
	var focus := FocusTest.new()
	focus.tree = tree
	var app = await focus._player_app()
	failures.append_array(focus.failures)
	app.stream.transport.routes.erase("GET /visual/subscribe?scope=Interior") # a casa genérica do outro teste
	for house in [[4, LOW], [5, HIGH]]:
		app.stream.transport.on("GET /visual/subscribe?scope=Interior&refId=%d" % house[0], {"status": 200, "body": _house(house[0], [BODY])})
		var marker: Dictionary = app.store.buildings[4].duplicate()
		marker.cell = house[1]
		app.store.buildings[house[0]] = marker
	return app


## Põe o corpo na célula (na rua, no chão de lá) e o motor diz em que prédio e andar ele está.
func _placed(app: Node, building: int, level: int, cell: Vector2i) -> void:
	app.player_hud.fine = Vector2(cell) + Vector2(1.5, 1.5)
	app.player_hud.floor_level = level
	var own = app.world_view.npc_nodes[app.player_hud.npc_id]
	own.place(Vector3(cell.x + 1.5, own.position.y, cell.y + 1.5) * Vector3(Grid.CELL, 1, Grid.CELL))
	await app._on_player_placed(building, level)


func _stands(app: Node, floor_m: float, level: int, why: String) -> void:
	var own = app.world_view.npc_nodes[app.player_hud.npc_id]
	var want := Grid.units(floor_m) + level * Grid.floor_height()
	check(app.stage.active, why + ": a casa está em foco")
	check(absf(app.stage.interior_view.position.y - Grid.units(floor_m)) < 0.001, "%s: a casa está no patamar (%.2f)" % [why, app.stage.interior_view.position.y])
	check(absf(own.position.y - want) < 0.001, "%s: o corpo pisa o piso (%.2f, piso %.2f)" % [why, own.position.y, want])
	app._on_player_target("object", 1, Vector2(app.player_hud.fine))
	check(absf(app.aim_highlight.position.y - want - 0.05) < 0.001, "%s: o anel do alvo está no piso (%.2f)" % [why, app.aim_highlight.position.y])


func _done(app: Node) -> void:
	app.queue_free()
	Grid.clear_hills()


func test_entering_and_changing_floor_and_house_keeps_the_body_on_the_floor() -> void:
	var app = await _app()
	_terraces()
	await _placed(app, 4, 0, LOW)
	_stands(app, LOW_M, 0, "a primeira casa")
	await _placed(app, 4, 1, LOW)
	_stands(app, LOW_M, 1, "em cima")
	await _placed(app, 4, 0, LOW)
	_stands(app, LOW_M, 0, "de volta ao térreo")
	await _placed(app, -1, 0, LOW)
	await _placed(app, 5, 0, HIGH)
	_stands(app, HIGH_M, 0, "a segunda casa, vindo da rua")
	_done(app)


func test_going_straight_into_another_house_changes_the_house_in_focus() -> void:
	var app = await _app()
	_terraces()
	await _placed(app, 4, 0, LOW)
	await _placed(app, 5, 1, HIGH)
	eq(app.session.interior_building, 5, "a casa em foco é a do corpo")
	_stands(app, HIGH_M, 1, "de uma casa direto para o andar de cima da outra")
	_done(app)


func test_the_house_redrawn_in_place_keeps_the_body_upstairs() -> void:
	var app = await _app()
	_terraces()
	await _placed(app, 5, 1, HIGH)
	app.session._redraw_interior()
	_stands(app, HIGH_M, 1, "depois da obra")
	_done(app)


## Nascer dentro de casa: a altura do lote pode chegar depois da casa montada (`GET /world/relief`), ou mudar com um prédio novo.
func test_when_the_ground_changes_the_house_in_focus_and_the_body_follow_it() -> void:
	var app = await _app()
	_terraces(0.0, 0.0)
	await _placed(app, 5, 1, HIGH)
	app.world_view.npcs.keep_heights()
	_terraces()
	app.session.relief_changed()
	_stands(app, HIGH_M, 1, "o relevo chegou depois")
	_done(app)


func test_switching_to_who_is_in_the_house_puts_the_new_body_on_the_floor() -> void:
	var app = await _app()
	_terraces()
	await _placed(app, 5, 0, HIGH)
	var other := NpcActor.new()
	other.setup(8, HIGH + Vector2i(1, 1), -1, ActionLabels.new())
	app.world_view.npcs.add_child(other)
	app.world_view.npc_nodes[8] = other
	app.player_hud.npc_id = 8
	app.player_hud.floor_level = 0
	app._on_player_switched(BODY, 8)
	_stands(app, HIGH_M, 0, "passou para outro morador")
	_done(app)


func test_leaving_puts_the_body_on_the_ground_where_it_steps() -> void:
	var app = await _app()
	_terraces()
	await _placed(app, 5, 1, HIGH)
	await _placed(app, -1, 0, Vector2i(7, 1)) # já na rampa
	var own = app.world_view.npc_nodes[BODY]
	check(absf(own.position.y - Grid.lift_at(own.position.x, own.position.z)) < 0.001, "na rua, no chão da encosta (%.2f)" % own.position.y)
	_done(app)


## Quem acode o corpo do jogador (caído) se ajoelha ao lado dele também em casa de lote alto: a altura dele é a do mundo, a do morador é a da casa.
func test_who_helps_the_fallen_player_reaches_him_on_a_high_lot() -> void:
	_terraces()
	var view := InteriorView.new()
	tree.root.add_child(view)
	var info := {"building": 5, "floors": 1, "occupants": [], "layout": [{"level": 0, "cells": _house(5, []).payload.layout.floorLayouts[0].cells}]}
	view.show_interior(info, HIGH, ActionLabels.new())
	var player := NpcActor.new()
	player.setup(1, HIGH, -1, ActionLabels.new())
	tree.root.add_child(player)
	player.position = Vector3(HIGH.x + 0.5, 0, HIGH.y + 0.5) * Grid.CELL
	view.guide_body(1, player, 0)
	var helper := NpcActor.new()
	helper.setup(2, HIGH + Vector2i(2, 2), -1, ActionLabels.new())
	view.add_child(helper)
	view._place_body(helper, {"pose": "kneel", "with": 1}, Grid.flat(HIGH + Vector2i(2, 2)), true, true)
	var to := helper.spot() - player.spot()
	check(Vector2(to.x, to.z).length() < 1.2, "ajoelhou ao lado de quem caiu (a %.2f)" % Vector2(to.x, to.z).length())
	view.free()
	player.free()
	Grid.clear_hills()
