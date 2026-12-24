extends "res://tests/test_base.gd"
## #186: o prédio que atende gente de fora se vê pelo que ele tem (banco e lanterna, placa com o nome que o povo deu), nunca por tipo.

const Dress := preload("res://Scenes/render/building_dress.gd")
const Renderer := preload("res://Scenes/render/building_renderer.gd")
const Parse := preload("res://Store/observable_parse.gd")
const Works := preload("res://Store/work_book.gd")
const Grid := preload("res://Scenes/grid.gd")


func _state(use = null) -> Dictionary:
	var raw := {"buildingId": 7, "buildingTypeId": 1, "function": "dwelling", "householdIds": [3], "residentIds": [5], "workerIds": [], "stock": []}
	if use != null:
		raw["use"] = use
	return Parse.building_state(raw)


func _dressed(state: Dictionary) -> Node3D:
	var root := Node3D.new()
	var runs: Array[Vector2] = [Vector2(0.7, 3.0)]
	Dress.dress(root, state, Vector3(0, 3, 0), Vector3.ZERO, Vector3(0, 0, 1), 3.0, runs)
	return root


func test_a_house_that_serves_shows_its_name_bench_and_lamp() -> void:
	var open := _state({"label": "casa de mesa e pouso", "name": "Torqua de Morys", "trades": 0, "keeperId": 5, "seats": 4, "beds": 1})
	eq(Dress.sign_text(open), "Torqua de Morys")
	eq(Dress.use_key(open), "11")
	var root := _dressed(open)
	check(root.find_child("UseBench", true, false) != null, "tem mesa: banco na fachada")
	check(root.find_child("UseLamp", true, false) != null, "atende gente: lanterna")
	root.free()


func test_a_plain_house_keeps_the_same_look() -> void:
	var plain := _state()
	eq(Dress.use_key(plain), "00")
	var root := _dressed(plain)
	check(root.find_child("UseBench", true, false) == null and root.find_child("UseLamp", true, false) == null, "casa comum sem enfeite novo")
	root.free()


func test_opening_and_closing_redraws_the_house() -> void:
	var open := _state({"label": "casa de mesa", "name": "Torqua de Morys", "trades": 0, "seats": 4, "beds": 0})
	check(Renderer.signature(open) != Renderer.signature(_state()), "abriu: a forma muda")


func test_a_refit_is_named_as_such() -> void:
	eq(Works.what({"kind": "reforma"}), "reforma")


## #308: em encosta o motor nivela o lote; o banco, a lanterna e a placa sobem com a casa, e o banco encosta no patamar, não no chão de baixo.
func test_the_front_of_an_open_house_stands_on_its_terrace() -> void:
	var open := _state({"label": "casa de mesa", "name": "Torqua de Morys", "trades": 0, "seats": 4, "beds": 0})
	var footprint: Array = []
	for x in 6:
		for y in 4:
			footprint.append({"cell": Vector2i(x, y), "material": 1})
	var info := {"id": 7, "cell": Vector2i(10, 10), "floors": 1, "type": 0, "footprint": footprint, "walls": [], "doors": []}
	var made := Renderer.new()
	tree.root.add_child(made)
	var flat := _heights(made.make_building(info, open))
	var corners := PackedFloat32Array() # o lote nivelado a 24 m e a rua, na frente, descendo
	for y in 31:
		for x in 31:
			corners.append(24.0 - 2.0 * maxi(0, y - 14))
	Grid.use_hills(corners.to_byte_array(), 30, 30)
	var high: Node3D = made.make_building(info, open)
	var level := float(high.get_meta("level", 0.0))
	check(level > 1.0, "o lote está na encosta")
	var raised := _heights(high)
	eq(raised.size(), 3, "banco, lanterna e placa")
	for part in raised:
		check(absf(raised[part] - flat[part] - level) < 0.001, "%s sobe com o patamar" % part)
	made.queue_free()
	Grid.clear_hills()


func _heights(root: Node3D) -> Dictionary:
	var out := {}
	for part in ["UseBench", "UseLamp", "Sign"]:
		var node := root.find_child(part, true, false) as Node3D
		if node != null:
			out[part] = node.position.y + (node.get_parent() as Node3D).position.y
	root.free()
	return out
