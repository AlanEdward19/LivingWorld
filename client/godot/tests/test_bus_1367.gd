extends "res://tests/test_base.gd"
## #1367: o ônibus: as placas das paradas do retrato e quem vai sentado nos bancos dele, e de pé ao descer.

const Validator := preload("res://Contract/shape_validator.gd")
const Cars := preload("res://tests/test_daily_car_296.gd")
const Sites := preload("res://tests/test_work_sites.gd")
const CarBook := preload("res://Store/car_book.gd")
const BusStops := preload("res://Scenes/render/bus_stops.gd")
const VehicleModels := preload("res://Scenes/render/vehicle_models.gd")

const STOP := {"line": "centro", "name": "Ônibus 12", "toward": "Centro", "stop": 1, "x": 3, "y": 4, "color": "d9822b", "price": 4, "fromMin": 366, "toMin": 1206, "everyMin": 60}


class Figure extends Node3D:
	var seated := false
	func sit_in(at: Vector3, yaw: float, _pitch := 0.0, _ride := {}) -> void:
		seated = true
		position = at
		rotation.y = yaw
	func leave_seat() -> void:
		seated = false


func test_the_contract_has_the_stops_and_the_riders() -> void:
	var shape: Dictionary = Validator.load_shape("city-subscribe").payload.livingState
	eq(Validator.validate([STOP], shape["transitStops?"]), [], "paradas do retrato")
	var bus := Cars.car(true)
	bus.trip.riders = [7, 9]
	eq(Validator.validate([bus], shape["cars?"]), [], "ônibus com passageiros")
	eq(CarBook.parse(bus).trip.riders, [7, 9], "lidos")
	eq(CarBook.parse(Cars.car(true)).trip.riders, [], "carro de casa não leva lista")


func test_the_plate_says_the_line_the_stop_the_price_and_the_timetable() -> void:
	eq(BusStops.text_of(STOP), "Ônibus 12 · Centro\nParada 2 · 4 moedas\n06:06 a 20:06, a cada 60 min", "placa")


func test_the_signs_follow_the_list() -> void:
	var layer := BusStops.new()
	tree.root.add_child(layer)
	layer.sync([STOP, STOP])
	eq(layer.get_child_count(), 2, "uma placa por parada")
	var first := layer.get_child(0)
	layer.sync([STOP, STOP])
	eq(layer.get_child(0), first, "a mesma lista não refaz nada")
	layer.free()


func test_riders_sit_on_the_bench_and_stand_up_when_they_get_off() -> void:
	var model := {"usePoints": [{"name": "drive", "offset": [2.5, 1.2, -0.5]}, {"name": "ride", "offset": [1.0, 1.1, -0.5]}, {"name": "ride", "offset": [1.0, 1.1, 0.5]}]}
	eq(BusStops.seats_of(model).size(), 2, "só os bancos de passageiro")
	var layer := BusStops.new()
	var bus := Node3D.new()
	var who := Figure.new()
	for node in [layer, bus, who]:
		tree.root.add_child(node)
	bus.position = Vector3(10, 0, 5)
	layer.seat([{"node": bus, "seats": BusStops.seats_of(model), "riders": [7, 8, 9]}], {7: who})
	check(who.seated, "sentado")
	check(who.position.is_equal_approx(Vector3(11.0, 1.1, 4.5)), "no banco dele")
	layer.seat([], {7: who})
	check(not who.seated, "desceu")
	for node in [layer, bus, who]:
		node.free()
