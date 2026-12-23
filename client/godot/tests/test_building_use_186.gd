extends "res://tests/test_base.gd"
## #186: o prédio que atende gente de fora se vê pelo que ele tem (banco e lanterna, placa com o nome que o povo deu), nunca por tipo.

const Dress := preload("res://Scenes/render/building_dress.gd")
const Renderer := preload("res://Scenes/render/building_renderer.gd")
const Parse := preload("res://Store/observable_parse.gd")
const Works := preload("res://Store/work_book.gd")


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
