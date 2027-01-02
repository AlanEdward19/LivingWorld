extends "res://tests/test_base.gd"
## #1505: o trem está onde o motor diz (as mesmas contas de `RailwayTests`), cada vagão no trilho do seu lado, e quem viaja vai dentro dele.

const Clock := preload("res://Scenes/render/rail_clock.gd")
const Rails := preload("res://Scenes/render/rail_layer.gd")
const Grid := preload("res://Scenes/grid.gd")


func _line() -> Dictionary:
	return {"id": "expresso", "name": "Expresso", "path": [[0.0, 10.0], [100.0, 10.0], [100.0, 210.0]], "stops": [{"name": "A", "at": [10, 9], "edgeM": 6.4}, {"name": "B", "at": [90, 9], "edgeM": 6.4}, {"name": "C", "at": [100, 190], "edgeM": 4.6}],
		"mps": 20, "accel": 2, "heightM": 7, "dwellSeconds": 10, "trains": 2, "colors": ["eef2f4", "c8321e"], "pillars": [[4, 0], [34, 1]]}


func near(got: float, want: float, within: float) -> void:
	check(absf(got - want) <= within, "%f != %f" % [got, want])


func test_the_clock_is_the_one_of_the_engine() -> void:
	var clock := Clock.new(_line(), 1.5)
	eq(Array(clock.marks), [15.75, 135.75, 420.75])
	eq(clock.cycle, 2.0 * (15492 + 24250 + 20000))
	near(clock.where(0, 9999).metres, 15.75, 0.001)
	near(clock.where(0, 12000).metres, 19.75, 0.001)
	near(clock.where(0, 10000 + 15492 + 10000 + 14000).metres, 135.75 + 180.0, 0.001)
	near(clock.where(0, clock.cycle / 2.0 + 12000).metres, 420.75 - 4.0, 0.001)
	eq(clock.where(1, 0).metres, clock.where(0, clock.cycle / 2.0).metres)


func test_each_way_has_its_own_side_and_the_ends_share_one() -> void:
	var clock := Clock.new(_line(), 1.5)
	eq(Rails.lane(clock, clock.marks[0]), 0.0)
	near(Rails.lane(clock, 220.0), Rails.LANE_M, 0.001)
	eq(Rails.lane(clock, clock.marks[2]), 0.0)


func test_the_train_stands_on_its_deck_at_the_stop() -> void:
	var layer := Rails.new()
	layer._lay(_line())
	eq(layer.lines[0].trains.size(), 2)
	eq(layer.lines[0].trains[0].get_child_count(), Rails.CARS)
	layer.move(layer.lines[0], 0, 5000.0)
	var middle: Vector3 = (layer.lines[0].trains[0].get_child(1).position + layer.lines[0].trains[0].get_child(2).position) / 2.0
	near(middle.x, 10.5, 0.01)
	near(middle.z, 10.0, 0.01)
	near(middle.y, Grid.units(7.0), 0.01)
	layer.free()


class People extends RefCounted:
	var nodes := {}
	var clock := {"tick": 0.0}


class Store extends RefCounted:
	var npcs := {}


class World extends RefCounted:
	var npcs := People.new()
	var store := Store.new()


class Body extends Node3D:
	var power := 1


func test_the_line_is_built_a_piece_a_frame_and_who_boards_stays_in_the_car() -> void:
	var layer := Rails.new()
	layer._lay(_line())
	var pieces := layer.left.size()
	check(pieces > 3, "a linha vem em pedaços")
	var before := layer.get_child_count()
	layer.view = World.new()
	var body := Body.new()
	layer.view.npcs.nodes[7] = body
	layer.view.store.npcs[7] = {}
	layer._process(0.05)
	eq(layer.left.size(), pieces - 1)
	eq(layer.get_child_count(), before + 1)
	eq(layer.riders.size(), 0)
	layer.view.store.npcs[7] = {"power": {"air": {"kind": "rail"}}}
	body.position = layer.lines[0].trains[0].get_child(1).position
	layer._process(1.0)
	eq(layer.riders.keys(), [7])
	layer.view.npcs.clock.tick = 30.0 / 3600.0
	layer._process(0.01)
	check(body.position.distance_to(layer.lines[0].trains[layer.riders[7][1]].get_child(1).position) < 10.0, "vai com o vagão")
	check(body.has_meta("aboard"))
	layer.view.store.npcs = {}
	body.set_meta("orphan", true)
	layer.view.npcs.clock.tick = 31.0 / 3600.0
	layer._process(0.01)
	eq(layer.riders.keys(), [7], "a vista trocou de cidade e a ficha ainda não veio: segue no lugar")
	check(body.position.distance_to(layer.lines[0].trains[layer.riders[7][1]].get_child(1).position) < 10.0)
	body.remove_meta("orphan")
	layer.view.store.npcs[7] = {}
	layer._process(0.01)
	eq(layer.riders.size(), 0)
	check(not body.has_meta("aboard"), "desceu")
	while not layer.left.is_empty():
		layer._process(0.01)
	eq(layer.get_child_count(), before + pieces)
	body.free()
	layer.free()


class App extends RefCounted:
	var world_view := Node3D.new()
	var rig: Node3D = null


## O bloco de aparência volta a cada troca de cidade: com as mesmas linhas a camada é a mesma, e quem viaja segue sentado.
func test_asking_again_for_the_same_lines_keeps_the_layer_and_who_rides() -> void:
	var app := App.new()
	Rails.open(app, {"trains": [_line()]})
	var layer := app.world_view.get_node("Railways")
	layer.riders[7] = [0, 0, 0]
	Rails.open(app, {"trains": [_line()], "fields": []})
	eq(app.world_view.get_node("Railways"), layer)
	eq(layer.riders.keys(), [7])
	layer.riders = {}
	layer.view = World.new()
	layer.view.npcs.nodes[7] = Body.new()
	check(not Rails.carries(app.world_view, 7), "na plataforma, quem manda é a posição do motor")
	layer.view.store.npcs[7] = {"power": {"air": {"kind": "rail"}}}
	check(not Rails.carries(app.world_view, 7), "sem lugar no vagão ainda, a posição do motor continua valendo")
	layer.riders[7] = [0, 0, 0]
	check(Rails.carries(app.world_view, 7), "no trem, quem o põe no lugar é o vagão")
	layer.view.npcs.nodes[7].free()
	layer.view.npcs.nodes.clear()
	var other := _line()
	other.mps = 30
	Rails.open(app, {"trains": [other]})
	check(app.world_view.get_node("Railways") != layer, "outra linha: outra camada")
	app.world_view.free()
	preload("res://Scenes/render/avenue_layer.gd").bare = {}


## Entre uma cidade e outra a pessoa fica um instante sem o corpo no ar: ela não some do vagão, e a altura do trilho entra na conta do lugar dela.
func test_who_rides_without_the_body_in_the_air_sits_at_the_height_of_the_rail() -> void:
	var layer := Rails.new()
	layer._lay(_line())
	layer.view = World.new()
	var body := Body.new()
	body.power = 0
	layer.view.npcs.nodes[7] = body
	layer.view.store.npcs[7] = {"power": {"air": {"kind": "rail"}}}
	body.position = layer.lines[0].trains[0].get_child(1).position
	layer._process(1.0)
	eq(layer.riders.keys(), [7])
	var high := body.position.y
	body.set_script(preload("res://tests/fixtures/plain_body.gd"))
	layer._process(0.01)
	eq(layer.riders.keys(), [7])
	near(body.position.y - high, Grid.units(7.0), 0.01)
	body.free()
	layer.free()


func test_the_camera_of_who_rides_stays_inside_the_car() -> void:
	const Rig := preload("res://Scenes/camera_rig.gd")
	var room := Rails.cabin()
	for heading: float in [0.0, 1.1, -2.4]:
		var car := Transform3D(Basis(Vector3.UP, heading), Vector3(300, 6, 200))
		var head := car * (Vector3(0, Rails.FLOOR_M + 1.75, -6.0) / Grid.cell_meters)
		for turn in 16:
			for pitch: float in [-0.9, -0.26, 0.3]:
				var back := Basis(Vector3.UP, turn * PI / 8.0) * Basis(Vector3.RIGHT, pitch) * Vector3.BACK
				var arm := Rig.cabin_arm(car, room, head, back, 3.0)
				check(arm > 0.0 and arm <= 3.0, "braço %f" % arm)
				check(room.has_point(car.affine_inverse() * (head + back * arm)), "a câmera saiu do vagão: %f, %f" % [heading, pitch])


func test_who_rides_is_followed_without_lag_and_gets_the_street_camera_back() -> void:
	var rig = preload("res://Scenes/camera_rig.gd").new()
	tree.root.add_child(rig)
	rig.mode = rig.THIRD
	rig.following = Node3D.new()
	rig.add_child(rig.following)
	var car := Transform3D(Basis.IDENTITY, Vector3(10, 6, 10))
	var floor_up := Vector3(0, Rails.FLOOR_M / Grid.cell_meters, 0)
	rig.ride(car.origin + floor_up, car, Rails.cabin(), 0.0, 0.016)
	check(rig.riding)
	eq(rig.view_yaw, 0.0, "embarcou olhando para a frente do trem")
	car.origin += Vector3(0, 0, -25)
	rig.ride(car.origin + floor_up, car, Rails.cabin(), 0.2, 0.016)
	eq(rig.view_target, car.origin + floor_up, "a 90 m/s a câmera não fica para trás")
	near(rig.yaw, 0.2, 0.001)
	var seen: Vector3 = car.affine_inverse() * rig._world_xf().origin
	check(Rails.cabin().has_point(seen), "dentro do vagão: %s (braço %f, mistura %f, k %f)" % [seen, rig.arm, rig._blend_t, rig._blend_k])
	rig.stop_riding()
	check(not rig.riding)
	rig.queue_free()


func test_the_spring_of_a_cell_is_the_same_as_in_the_whole_map() -> void:
	const Water := preload("res://Scenes/render/water_renderer.gd")
	var rng := RandomNumberGenerator.new()
	rng.seed = 7
	var rivers := {}
	for i in 220:
		rivers[Vector2i(rng.randi_range(0, 39), rng.randi_range(0, 39))] = true
	var springs: Dictionary = Water.split(rivers).springs
	check(springs.size() > 20 and springs.size() < rivers.size())
	for cell: Vector2i in rivers:
		eq(Water.in_spring(rivers, cell), springs.has(cell), str(cell))
