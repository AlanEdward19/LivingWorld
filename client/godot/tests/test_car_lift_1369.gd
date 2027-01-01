extends "res://tests/test_base.gd"
## #1369: o carro erguido vai sobre a cabeça de quem o leva, com os braços para o alto; arremessado, voa até onde o motor o pôs.

const CarBook := preload("res://Store/car_book.gd")
const CarLayer := preload("res://Scenes/render/car_layer.gd")
const Grid := preload("res://Scenes/grid.gd")


class Body extends Node3D:
	var raising := false


func _car(held: Variant, x := 4) -> Dictionary:
	return CarBook.parse({"id": 7, "location": {"x": x, "y": 4}, "headX": 1, "headY": 0, "color": "5b7fa6", "sizeM": [4.2, 1.8, 1.5], "heldBy": held})


func test_the_lifted_car_rides_over_the_head_and_flies_to_where_the_engine_put_it() -> void:
	var layer := CarLayer.new()
	var body := Body.new()
	layer.people = {3: body}
	layer.rebuild({7: _car(null)}, 0.0)
	var car: Node3D = layer.get_child(0)
	check(absf(car.position.y - (0.0)) < 0.01, "parado, no chão")
	layer.rebuild({7: _car(3)}, 0.0)
	body.position = Vector3(6, 2, 5)
	layer.carry(0.016)
	check(body.raising, "os braços para o alto")
	check(absf(car.position.x - (6.0)) < 0.01, "vai com o corpo")
	check(car.position.y > 2.0 + Grid.units(1.8), "por cima da cabeça, também no ar")
	layer.rebuild({7: _car(null, 12)}, 0.0)
	check(not body.raising, "as mãos livres")
	check(absf(car.position.x - (6.0)) < 0.01, "sai das mãos, não aparece no destino")
	layer.carry(0.1)
	check(car.position.x > 6.0 and car.position.x < 12.5 * Grid.CELL, "voando")
	for i in 60:
		layer.carry(0.1)
	check(absf(car.position.x - (12.5 * Grid.CELL)) < 0.01, "caiu onde o motor disse")
	check(absf(car.position.y - (0.0)) < 0.01, "no chão")
	check(absf(car.rotation.x - (0.0)) < 0.01, "sobre as rodas")
	layer.free()
	body.free()
