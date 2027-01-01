extends "res://tests/test_base.gd"
## #1504: a cara de um bairro vem do dado, e o dirigível é uma linha aérea com outro desenho.

const District := preload("res://Scenes/render/urban_district.gd")
const Urban := preload("res://Scenes/render/urban_front.gd")
const Tower := preload("res://Scenes/render/tower_front.gd")
const Airship := preload("res://Scenes/render/airship.gd")
const Book := preload("res://Store/emergency_book.gd")

const RAW := {"districts": [{"id": "velha", "x": 10, "y": 10, "width": 20, "depth": 20, "walls": ["202020", "303030"], "glass": "101010", "grime": 0.8, "gargoyles": true}]}


func _house(id: int, cell: Vector2i) -> Dictionary:
	return {"id": id, "type": 4, "floors": 8, "cell": cell, "footprint": [{"cell": Vector2i.ZERO}]}


func test_a_building_inside_takes_the_walls_of_the_district_and_outside_it_does_not() -> void:
	District.all = District.parse(RAW)
	var inside := Urban.face_of(_house(7, Vector2i(12, 12)), {})
	check(inside >= District.FROM, "de dentro")
	check(Urban.face(inside)[0] in [Color("202020"), Color("303030")], "a cor é uma das do dado")
	eq(Urban.face(inside)[6], 0.8, "a fuligem")
	eq(float(Tower.front(inside).get_shader_parameter("grime")), 0.8, "chega à fachada")
	check(Urban.face_of(_house(7, Vector2i(40, 12)), {}) < District.FROM, "de fora, a de sempre")
	check(District.has_gargoyles(_house(7, Vector2i(12, 12))), "gárgulas")
	District.all = []
	Tower.forget(District.FROM)
	check(Urban.face_of(_house(7, Vector2i(12, 12)), {}) < District.FROM, "sem o dado, nada muda")


func test_a_gargoyle_sits_on_each_corner() -> void:
	var root := Node3D.new()
	District.perch(root, Vector3.ZERO, Vector2(10, 8), 20.0, null)
	eq(root.get_child_count(), 4, "quatro cantos")
	check(District.figure().get_aabb().size.y > 1.0 and District.figure().get_aabb().size.y < 2.0, "do tamanho de gente agachada")
	root.free()


func test_the_airship_is_a_line_with_another_look() -> void:
	eq(Book.parse({"id": 1, "kind": "flight", "craft": "airship"}).craft, "airship")
	eq(Book.parse({"id": 1, "kind": "flight"}).craft, "", "avião")
	var ship: Node3D = Airship.new()
	var box: AABB = ship._body.mesh.get_aabb()
	check(box.size.z > 55.0 and box.size.z < 70.0, "comprimento %.1f m" % box.size.z)
	ship.fly(Vector3.ZERO, Vector2(1, 0), 0.0, 0.0)
	ship.dusk(1.0)
	ship.free()
