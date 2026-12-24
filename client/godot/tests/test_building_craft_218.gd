extends "res://tests/test_base.gd"
## #218: a técnica com que o prédio foi feito se vê no corpo dele (parede, telhado, janela, chaminé, calha), pelo que o motor diz.

const Dress := preload("res://Scenes/render/building_dress.gd")
const Renderer := preload("res://Scenes/render/building_renderer.gd")
const Parse := preload("res://Store/observable_parse.gd")


func _state(fabric = null) -> Dictionary:
	var raw := {"buildingId": 7, "buildingTypeId": -1, "function": "dwelling", "householdIds": [3], "residentIds": [5], "workerIds": [], "stock": []}
	if fabric != null:
		raw["fabric"] = fabric
	return Parse.building_state(raw)


func _part(look: String, level: int) -> Dictionary:
	return {"part": "x-" + look, "look": look, "level": level, "tech": "1.2.3.4", "doneTick": 10}


func test_a_house_without_technique_keeps_the_same_body() -> void:
	var body := Dress.body_of(_state())
	check(body.wall == null and body.roof == null, "cor de sempre")
	eq(body.pitch, 0.75)
	eq(body.pane, 1.0)
	eq([body.hearth, body.drain], [0, 0])


func test_each_part_changes_what_it_is() -> void:
	var body := Dress.body_of(_state([_part("wall", 2), _part("roof", 1), _part("window", 3), _part("hearth", 1), _part("drain", 1)]))
	eq(body.wall, Dress.WALL_CRAFT[1])
	eq(body.roof, Dress.ROOF_CRAFT[0])
	check(float(body.pitch) < 0.75, "telha pede menos caimento que palha")
	check(float(body.pane) > 1.0, "janela maior")
	eq([body.hearth, body.drain], [1, 1])


func test_a_finished_renewal_redraws_and_the_same_state_does_not() -> void:
	var before := Renderer.signature(_state([_part("roof", 1)]))
	eq(Renderer.signature(_state([_part("roof", 1)])), before)
	check(Renderer.signature(_state([_part("roof", 2)])) != before, "o telhado mudou: redesenha")


func test_an_unknown_look_or_a_level_above_the_palette_never_breaks() -> void:
	var body := Dress.body_of(_state([_part("antena", 1), _part("wall", 9)]))
	eq(body.wall, Dress.WALL_CRAFT[-1])
	eq(_state([_part("roof", 2)]).fabric_names, ["x-roof 2"])


func test_the_drawn_house_has_the_drain_only_with_the_technique() -> void:
	var renderer = Renderer.new()
	var cells := []
	for x in 3:
		for y in 3:
			cells.append({"cell": Vector2i(x, y), "material": 2 if x == 1 and y == 2 else (3 if x == 1 and y == 1 else 0)})
	var info := {"id": 7, "type": -1, "cell": Vector2i(4, 4), "floors": 1, "footprint": cells, "walls": [], "doors": []}
	var plain: Node3D = renderer.make_building(info, _state())
	var better: Node3D = renderer.make_building(info, _state([_part("drain", 1), _part("roof", 1)]))
	check(plain.find_child("Drain", true, false) == null, "sem técnica, sem calha")
	check(better.find_child("Drain", true, false) != null, "com técnica, a calha ao pé da fachada")
	plain.free()
	better.free()
	renderer.free()


func test_the_kept_shape_is_redone_when_only_the_roof_technique_changes() -> void:
	const Walls := preload("res://Scenes/render/party_walls.gd")
	var cells := []
	for x in 3:
		for y in 3:
			cells.append({"cell": Vector2i(x, y), "material": 0})
	for id in 40: # a que nasce de palha e a que não: em todas a forma guardada só vale para a mesma técnica
		var info := {"id": id, "type": -1, "cell": Vector2i(4, 4), "floors": 1, "footprint": cells, "walls": [], "doors": []}
		var kept := Walls.stand(info, _state())
		check(Walls.still(kept, info, "dwelling", 0), "a mesma técnica aproveita a forma")
		check(not Walls.still(kept, info, "dwelling", 1), "o telhado refeito não aproveita a forma de palha")
		check(Walls.stand(info, _state([_part("roof", 1)])).made.form != "thatched", "refeito com técnica, larga a palha")
