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
	layer.view.store.npcs[7] = {}
	layer._process(0.01)
	eq(layer.riders.size(), 0)
	while not layer.left.is_empty():
		layer._process(0.01)
	eq(layer.get_child_count(), before + pieces)
	body.free()
	layer.free()
