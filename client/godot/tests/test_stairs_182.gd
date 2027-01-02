extends "res://tests/test_base.gd"
## #182: a escada das casas: os degraus têm altura de degrau, sobe-se e desce-se andando, e o andar é do motor.

const Grid := preload("res://Scenes/grid.gd")
const StairPlan := preload("res://Scenes/stairs/stair_plan.gd")
const StairClimb := preload("res://Scenes/stairs/stair_climb.gd")
const StairMesh := preload("res://Scenes/stairs/stair_mesh.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const STAIR := 4



func _floors(at: Vector2i, count := 2, shut := {}, busy := {}) -> Array:
	var out: Array = []
	for level in count:
		var cells := {}
		for y in 5:
			for x in 5:
				cells[Vector2i(x, y)] = STAIR if Vector2i(x, y) == at else 3
		out.append({"cells": cells, "shut": shut, "busy": busy})
	return out


var _kept := [] ## a medida de antes: outro teste na mesma rodada usa a dele


func _scale() -> void:
	if _kept.is_empty():
		_kept = [Grid.cell_meters, Grid.floor_meters]
	Grid.cell_meters = 1.5
	Grid.floor_meters = 3.0


func after() -> void:
	if not _kept.is_empty():
		Grid.cell_meters = _kept[0]
		Grid.floor_meters = _kept[1]
		_kept = []


func _house(at: Vector2i, count := 2, elevator := false) -> Dictionary:
	var layout: Array = []
	for level in count:
		var cells: Array = []
		for y in 5:
			for x in 5:
				cells.append({"cell": {"x": x, "y": y}, "material": STAIR if Vector2i(x, y) == at else 3})
		layout.append({"level": level, "cells": cells})
	return {"building": 4, "floors": count, "layout": layout, "occupants": [], "elevator": elevator}


func _view(info: Dictionary) -> Node3D:
	var view = InteriorView.new()
	tree.root.add_child(view)
	view.show_interior(info, Vector2i(10, 20), ActionLabels.new())
	return view


func test_every_step_is_one_a_person_climbs() -> void:
	_scale()
	for at in [Vector2i(0, 0), Vector2i(4, 0), Vector2i(0, 4), Vector2i(2, 2), Vector2i(4, 4)]:
		var plan = StairPlan.of(_floors(at), Vector2i.ZERO, STAIR)[0]
		var rise_cm: float = plan.riser() * 150.0
		check(rise_cm >= 17.0 and rise_cm <= 20.0, "%s: espelho de %.1f cm" % [at, rise_cm])
		check(absf(plan.riser() * plan.count - Grid.floor_height()) < 0.001, "%s: os espelhos somam o andar" % at)
		var depth_cm: float = plan.edge(0.0).length() * plan.tread_turn() * 150.0
		check(depth_cm >= 20.0, "%s: o piso do degrau, na beira, tem %.0f cm" % [at, depth_cm])
		check(Grid.floor_height() * TAU / maxf(plan.turn, TAU) * 1.5 >= 2.0, "%s: a cabeça passa debaixo da volta de cima" % at)
		for d in 50:
			var on: Vector3 = plan.spot(plan.length() * d / 49.0)
			var local: Vector2 = Vector2(on.x, on.z) - Vector2(plan.cell)
			check(local.x > -0.2 and local.x < 1.2 and local.y > -0.2 and local.y < 1.2, "%s: a linha não sai da célula" % at)


func test_the_way_in_is_a_side_without_wall_or_furniture() -> void:
	_scale()
	var plan = StairPlan.of(_floors(Vector2i(0, 0), 2, {}, {Vector2i(1, 0): true}), Vector2i.ZERO, STAIR)[0]
	eq(plan.side, Vector2i(0, 1), "o móvel está do outro lado")
	plan = StairPlan.of(_floors(Vector2i(0, 0), 2, {"0,0,0,1": true}), Vector2i.ZERO, STAIR)[0]
	eq(plan.side, Vector2i(1, 0), "a parede está do outro lado")


func test_a_gap_behind_the_furniture_is_not_a_trap() -> void:
	_scale()
	# a escada na quina; do lado de baixo sobra um vão fechado por móveis
	var busy := {Vector2i(1, 1): true, Vector2i(0, 2): true}
	var plans := StairPlan.of(_floors(Vector2i(0, 0), 2, {}, busy), Vector2i.ZERO, STAIR)
	eq(plans[0].side, Vector2i(1, 0), "entra-se pelo cômodo, não pelo vão")
	eq(plans[0].cut, [Vector2i(0, 1)] as Array[Vector2i], "e quem está no vão passa pela escada")
	var climb = StairClimb.new()
	var pos := Vector2(0.5, 0.95)
	check(climb.enter(plans, pos, Vector2(0, -1), 0), "pisa na escada vindo do vão")
	for k in 400:
		climb.advance(Vector2(1, 0), 0.93, 1.0 / 60.0, true)
		if not climb.active():
			break
		var on: Vector3 = climb.place(1.0 / 60.0)
		pos = Vector2(on.x, on.z)
	check(not climb.active() and pos.x > 1.0, "e sai no cômodo (%s)" % pos)


func test_along_the_wall_one_still_gets_in() -> void:
	_scale()
	var plan = StairPlan.of(_floors(Vector2i(4, 0)), Vector2i.ZERO, STAIR)[0]
	var side := Vector2(plan.side)
	var pos := Vector2(plan.cell) + Vector2(0.5, 0.5) + side * 0.93 + side.orthogonal() * 0.35
	check(StairClimb.new().enter([plan], pos, -side, 0), "de frente, a um passo da borda")
	check(not StairClimb.new().enter([plan], pos, side.orthogonal(), 0), "passar ao lado não puxa para a escada")


func test_the_rail_beside_does_not_hold_who_climbs() -> void:
	_scale()
	var plans := StairPlan.of(_floors(Vector2i(0, 0)), Vector2i.ZERO, STAIR)
	var hud = preload("res://Scenes/player_hud.gd").new()
	hud.building_id = 4
	hud.stairs_of = func() -> Array: return plans
	hud.fine = Vector2(0.5, 0.5) + Vector2(plans[0].side) * 0.45
	hud.body.place(hud.fine)
	hud.speed_cells = 0.93
	check(hud.climb.enter(plans, hud.fine, -Vector2(plans[0].side), 0), "entra")
	hud._stairs_house = 4
	hud.body.furniture = [Rect2(-1, -1, 3, 0.9), Rect2(-1, 1.1, 3, 0.9), Rect2(-1, -1, 0.9, 3), Rect2(1.1, -1, 0.9, 3)] as Array[Rect2] # guarda-corpo e paredes em volta
	for k in 900:
		hud.glide(plans[0].heading(hud.climb.at), 1.0 / 60.0)
	check(hud.climb.at >= plans[0].land_at - 0.01, "chega ao patamar (%.2f de %.2f)" % [hud.climb.at, plans[0].land_at])
	hud.free()


## Um corpo no meio do lance da casa 4, pelo HUD de verdade.
func _climber() -> Node:
	_scale()
	var plans := StairPlan.of(_floors(Vector2i(0, 0)), Vector2i.ZERO, STAIR)
	var hud = preload("res://Scenes/player_hud.gd").new()
	hud.building_id = 4
	hud.stairs_of = func() -> Array: return plans
	hud.fine = Vector2(0.5, 0.5) + Vector2(plans[0].side) * 0.45
	hud.body.place(hud.fine)
	hud.speed_cells = 0.93
	hud.climb.enter(plans, hud.fine, -Vector2(plans[0].side), 0)
	hud._stairs_house = 4
	for k in 60:
		hud.glide(plans[0].heading(hud.climb.at), 1.0 / 60.0)
	check(hud.climb.active() and hud.climb.at > 0.2, "no meio do lance")
	return hud


func test_another_body_does_not_inherit_the_stairs() -> void:
	var hud := _climber()
	var heights: Array = []
	hud.climbed.connect(func(height: float): heights.append(height))
	hud._reset_local_body()
	check(not hud.climb.active() and heights.size() == 1 and is_nan(heights[0]), "a escada soltou e a casa soube")
	hud.apply_pose({"playerId": "p-1", "npcId": 8, "x": 3, "y": 3, "fx": 3.5, "fy": 3.5, "floor": 0, "buildingId": 4, "speedMps": 1.4, "cellMeters": 1.5})
	check(hud.fine.distance_to(Vector2(3.5, 3.5)) < 0.01, "a pose põe o corpo novo no lugar dele (%s)" % hud.fine)
	hud.free()


func test_a_blow_a_flight_or_another_house_let_go_of_the_stairs() -> void:
	var hud := _climber()
	hud.led_until_ms = hud._world_ms + 900.0
	var hit := Vector2(0.3, 0.8)
	hud.body.place(hit)
	hud.fine = hit
	check(not hud._on_stairs(Vector2(1, 0), 1.0 / 60.0) and not hud.climb.active(), "o golpe leva o corpo")
	eq(hud.fine, hit, "e a escada não o puxa de volta")
	hud.free()

	hud = _climber()
	hud.power_play = {"view": {"flying": true}}
	check(not hud._on_stairs(Vector2(1, 0), 1.0 / 60.0) and not hud.climb.active(), "quem voa sai do lance")
	hud.power_play = null
	hud.free()

	hud = _climber()
	hud.building_id = 9
	hud._last_server = Vector2(40.5, 40.5)
	check(not hud._on_stairs(Vector2.ZERO, 1.0 / 60.0) and not hud.climb.active(), "noutro prédio a escada é outra")
	eq(hud.fine, Vector2(40.5, 40.5), "o corpo está onde o motor diz")
	hud.free()


func test_the_camera_follows_loosely() -> void:
	_scale()
	var plans := StairPlan.of(_floors(Vector2i(0, 0)), Vector2i.ZERO, STAIR)
	var climb = StairClimb.new()
	var look := -Vector2(plans[0].side)
	climb.enter(plans, Vector2(0.5, 0.5) + Vector2(plans[0].side) * 0.45, look, 0)
	var fastest := 0.0
	for k in 1500:
		climb.advance(look, 0.93, 1.0 / 60.0, false)
		if climb.at >= plans[0].land_at:
			break
		look = look.rotated(climb.turned)
		if k > 30:
			fastest = maxf(fastest, absf(climb.turned) * 60.0)
	check(climb.at >= plans[0].land_at, "segurar a tecla basta para chegar em cima")
	check(rad_to_deg(fastest) < 110.0, "a câmera gira a %.0f graus por segundo no pior quadro" % rad_to_deg(fastest))


func test_a_camera_that_swings_does_not_turn_the_body_back() -> void:
	_scale()
	var plans := StairPlan.of(_floors(Vector2i(0, 0)), Vector2i.ZERO, STAIR)
	var climb = StairClimb.new()
	climb.enter(plans, Vector2(0.5, 0.5) + Vector2(plans[0].side) * 0.45, -Vector2(plans[0].side), 0)
	climb.keys = Vector2(0, -1)
	climb.advance(-Vector2(plans[0].side), 0.93, 1.0 / 60.0, false)
	for k in 120: # a câmera foi parar do outro lado; a tecla é a mesma
		climb.advance(-plans[0].heading(climb.at), 0.93, 1.0 / 60.0, false)
	var high: float = climb.at
	check(high > 0.4, "segue subindo (%.2f)" % high)
	climb.keys = Vector2(0, 1)
	for k in 20:
		climb.advance(plans[0].heading(climb.at), 0.93, 1.0 / 60.0, false)
	check(climb.at < high, "a tecla de trás volta, olhe a câmera para onde olhar")


func test_two_floors_open_to_opposite_sides_still_meet() -> void:
	_scale()
	var floors := _floors(Vector2i(2, 2))
	floors[0].shut = {"2,2,3,2": true, "2,2,2,3": true, "2,1,2,2": true}
	floors[1].shut = {"1,2,2,2": true, "2,2,2,3": true, "2,1,2,2": true}
	var plan = StairPlan.of(floors, Vector2i.ZERO, STAIR)[0]
	eq(plan.side, Vector2i(-1, 0), "embaixo entra pela esquerda")
	eq(plan.side_up, Vector2i(1, 0), "em cima sai pela direita")
	check(plan.spot(plan.length()).x > 2.9, "e a linha acaba do lado certo")


## Anda até `until` (ou acabar o tempo), respondendo ao motor como ele responde. Devolve quantas trocas foram pedidas.
func _walk(climb, plans: Array, seconds: float, sign := 1.0, stop_at := -1.0) -> Array:
	var asks: Array = []
	var engine := Vector2(climb.plan.cell) + Vector2(0.5, 0.5)
	var t := 0.0
	while t < seconds and climb.active():
		t += 1.0 / 60.0
		if stop_at >= 0.0 and climb.at * climb.way >= stop_at * climb.way:
			break
		var ask: String = climb.advance(climb.plan.heading(climb.at) * sign * climb.way, 0.93, 1.0 / 60.0, false)
		if ask != "":
			asks.append(ask)
			climb.heard(climb.floor_now + (1 if ask == "up" else -1))
			climb.asking = false
		if climb.active() and climb.lead(engine) != Vector2.ZERO:
			engine += climb.lead(engine) / 60.0
		if climb.active() and (climb.at <= 0.0 or climb.at >= climb.plan.length()):
			climb.advance(climb.plan.heading(climb.at) * climb.way, 0.93, 1.0 / 60.0, climb.engine_out(engine))
	return asks


func test_walking_up_changes_the_floor_once_and_walks_out() -> void:
	_scale()
	var plans := StairPlan.of(_floors(Vector2i(0, 0)), Vector2i.ZERO, STAIR)
	var climb = StairClimb.new()
	var start: Vector3 = plans[0].spot(0.0)
	var inward: Vector2 = -Vector2(plans[0].side)
	check(not climb.enter(plans, Vector2(start.x, start.z), -inward, 0), "de costas não entra")
	check(climb.enter(plans, Vector2(start.x, start.z), inward, 0), "de frente, andando, entra")
	var high := 0.0
	var last := 0.0
	for k in 40:
		climb.advance(plans[0].heading(climb.at), 0.93, 1.0 / 60.0, false)
		var now: float = climb.place(1.0 / 60.0).y
		check(now >= last - 0.0001 and now - last < plans[0].riser(), "sobe degrau a degrau, sem pulo")
		last = now
		high = now
	check(high > 0.0, "subiu")
	eq(_walk(climb, plans, 12.0), ["up"], "pede o andar uma vez só")
	check(not climb.active(), "e solta o corpo no cômodo")
	var out: Vector3 = plans[0].spot(plans[0].length())
	check(not climb.enter(plans, Vector2(out.x, out.z), Vector2(plans[0].side_up), 1), "seguindo em frente não desce de novo")


func test_letting_go_stops_halfway_and_turning_back_goes_down() -> void:
	_scale()
	var plans := StairPlan.of(_floors(Vector2i(0, 0)), Vector2i.ZERO, STAIR)
	var climb = StairClimb.new()
	var start: Vector3 = plans[0].spot(0.0)
	climb.enter(plans, Vector2(start.x, start.z), -Vector2(plans[0].side), 0)
	eq(_walk(climb, plans, 12.0, 1.0, plans[0].length() * 0.5), [], "no meio ainda é o andar de baixo")
	var held: float = climb.at
	for k in 60:
		eq(climb.advance(Vector2.ZERO, 0.93, 1.0 / 60.0, false), "", "parado não pede nada")
	eq(climb.at, held, "soltar a tecla para no degrau")
	climb.advance(-plans[0].heading(climb.at), 0.93, 1.0 / 60.0, false)
	check(climb.at < held, "a tecla de trás desce")
	eq(_walk(climb, plans, 12.0), [], "voltou ao mesmo andar: não há troca")
	check(not climb.active(), "e saiu embaixo")


func test_walking_down_changes_the_floor_once() -> void:
	_scale()
	var plans := StairPlan.of(_floors(Vector2i(0, 0), 3), Vector2i.ZERO, STAIR)
	eq(plans.size(), 2, "três andares, dois lances")
	var climb = StairClimb.new()
	var top: Vector3 = plans[1].spot(plans[1].length())
	check(climb.enter(plans, Vector2(top.x, top.z), -Vector2(plans[1].side_up), 2), "entra por cima")
	eq(_walk(climb, plans, 12.0), ["down"], "um andar por lance")
	check(climb.enter(plans, Vector2(top.x, top.z), -Vector2(plans[0].side_up), 1), "no meio, do lado do patamar, desce")
	eq(climb.way, -1, "desce")
	climb.leave()
	var foot: Vector3 = plans[1].spot(0.0)
	check(climb.enter(plans, Vector2(foot.x, foot.z), -Vector2(plans[1].side), 1), "e do lado do degrau sobe")
	eq(climb.way, 1, "sobe")


func test_a_refusal_keeps_the_body_on_the_stairs() -> void:
	_scale()
	var plans := StairPlan.of(_floors(Vector2i(0, 0)), Vector2i.ZERO, STAIR)
	var climb = StairClimb.new()
	var start: Vector3 = plans[0].spot(0.0)
	climb.enter(plans, Vector2(start.x, start.z), -Vector2(plans[0].side), 0)
	var asks := 0
	for k in 600:
		if climb.advance(plans[0].heading(climb.at), 0.93, 1.0 / 60.0, false) != "":
			asks += 1
			climb.refused()
	check(climb.active() and climb.at <= plans[0].land_at, "espera no patamar")
	check(asks >= 2 and asks < 8, "e só pede de novo de tempos em tempos (%d)" % asks)
	climb.advance(-plans[0].heading(climb.at), 0.93, 1.0 / 60.0, false)
	check(climb.at < plans[0].land_at, "dá para voltar")


func test_the_key_takes_the_body_by_the_steps() -> void:
	_scale()
	var plans := StairPlan.of(_floors(Vector2i(0, 0)), Vector2i.ZERO, STAIR)
	var climb = StairClimb.new()
	check(climb.ride(plans, Vector2(0.5, 0.5), 0, 1), "o motor trocou o andar com o corpo na célula")
	for k in 600:
		eq(climb.advance(Vector2.ZERO, 0.93, 1.0 / 60.0, false), "", "não pede de novo")
	check(absf(climb.at - plans[0].land_at) < 0.05, "acaba no patamar de cima, à espera")


func test_the_house_draws_one_mesh_per_flight_and_opens_the_slab() -> void:
	_scale()
	var view = _view(_house(Vector2i(0, 0), 3))
	eq(view._flights.size(), 2, "um lance por andar")
	for level in view._flights:
		check(view._flights[level].mesh.get_surface_count() <= 2, "duas superfícies no máximo")
		var box: AABB = view._flights[level].mesh.get_aabb()
		check(box.size.x <= 1.0 and box.size.z <= 1.0, "cabe na célula: %s" % box)
	var at := Grid.flat(Vector2i(10, 20))
	for node in view.floor_nodes[1].get_children():
		if node is MeshInstance3D and node.mesh is BoxMesh:
			check(Vector2(node.position.x - at.x, node.position.z - at.z).length() > 0.4 or node.position.y > 0.1, "a laje de cima está aberta")
	view.free()


func test_the_floor_above_shows_while_climbing() -> void:
	_scale()
	var view = _view(_house(Vector2i(0, 0)))
	view.set_floor(0)
	check(not view.floor_nodes[1].visible, "no chão, só o térreo")
	view.climb_to(0.3)
	check(view.floor_nodes[1].visible, "na escada, o de cima aparece")
	check(absf(view.floor_box().position.y - view.position.y - 0.3) < 0.001, "e a caixa da câmera sobe com o corpo")
	view.climb_to(NAN)
	check(not view.floor_nodes[1].visible, "de volta ao chão, some")
	view.free()


func test_the_lift_building_has_no_steps() -> void:
	_scale()
	var view = _view(_house(Vector2i(0, 0), 3, true))
	eq(view.stairs.size(), 0, "sem lance")
	eq(view._flights.size(), 0, "sem malha")
	view.free()


func test_a_drawn_plan_and_the_build_mode_keep_their_cell() -> void:
	_scale()
	var view = _view(_house(Vector2i(3, 2)))
	eq(view.stairs[0].cell, Vector2i(13, 22), "a escada fica onde a planta a pôs")
	view.show_interior(_house(Vector2i(1, 4)), Vector2i(10, 20), ActionLabels.new())
	eq(view.stairs[0].cell, Vector2i(11, 24), "e muda com a obra")
	view.show_interior(_house(Vector2i(1, 4), 1), Vector2i(10, 20), ActionLabels.new())
	eq(view.stairs.size(), 0, "o andar tirado leva a escada")
	view.free()
