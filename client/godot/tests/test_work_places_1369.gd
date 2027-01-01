extends "res://tests/test_base.gd"
## #1369: o elevador (a lista de andares e a cabine) e o móvel desenhado só por dado (`model.kind: "parts"`).

const LiftMenu := preload("res://Scenes/lift_menu.gd")
const LiftCabin := preload("res://Scenes/render/lift_cabin.gd")
const Models := preload("res://Scenes/render/furniture_models.gd")
const Grid := preload("res://Scenes/grid.gd")


func _entry(floors: int, at: int) -> Dictionary:
	return {"kind": "elevator", "id": 4, "floors": range(floors).filter(func(f): return f != at)}


func test_a_small_building_lists_every_floor() -> void:
	var list := LiftMenu.entries(_entry(5, 0), 0)
	eq(list.map(func(l): return l.text), ["1º andar", "2º andar", "3º andar", "4º andar (último)", "◂ Voltar"])
	eq(list[2], {"text": "3º andar", "kind": "elevator", "id": 4, "verb": "ride", "resource": 3})
	eq(LiftMenu.entries({"kind": "elevator", "id": 4, "floors": []}, 0), [])


func test_a_tower_goes_in_pages_and_reaches_every_floor() -> void:
	var seen := {}
	var from := 0
	for _page in 12:
		var next := -1
		for line in LiftMenu.entries(_entry(36, 12), 12, from):
			if line.verb == "ride":
				seen[line.resource] = true
			elif line.text.begins_with("Mais altos"):
				next = line.from
		if next < 0:
			break
		from = next
	eq(seen.size(), 35)
	var first := LiftMenu.entries(_entry(36, 12), 12)
	eq(first[0].text, "Térreo")
	check(first.any(func(l): return l.resource == 13), "começa perto de onde se está")
	check(first.any(func(l): return l.resource == 35), "o último fica à mão")
	check(first.size() <= LiftMenu.PAGE + 5)


func test_the_doors_open_for_who_comes_near() -> void:
	var lift = LiftCabin.new()
	tree.root.add_child(lift)
	lift.setup(3, 12, 1.8)
	eq(LiftCabin.floor_text(0), "T")
	eq(lift.find_children("*", "Label3D", false, false).map(func(l): return l.text), ["3", "3"])
	for _i in 30:
		lift.tick(0.1, [Vector3(0, 0, 1) * Grid.CELL])
	eq(lift.open, 1.0)
	for _i in 30:
		lift.tick(0.1, [Vector3(9, 0, 9) * Grid.CELL])
	eq(lift.open, 0.0)
	lift.free()


func test_furniture_made_only_of_data() -> void:
	var piece := {"id": "mesa-minha", "footprint": {"width": 1, "depth": 1}, "model": {"kind": "parts", "sizeM": [1.2, 0.7, 0.8], "color": "884422"},
		"shape": [{"shape": "box", "size": [1.2, 0.05, 0.7], "offset": [0, 0.75, 0], "color": "884422", "material": "wood"}, {"shape": "box", "size": [0.05, 0.72, 0.05], "offset": [0.5, 0.36, 0.3], "color": "333333", "material": "metal", "symmetry": "xz"},
			{"shape": "box", "size": [0.5, 0.3, 0.03], "offset": [0, 1.0, 0], "color": "88ccff", "material": "screen", "turn": [10, 0, 0]}]}
	var node := Models.build(piece)
	var meshes := node.find_children("*", "MeshInstance3D", true, false)
	eq(meshes.size(), 3, "uma malha por material")
	var tall := 0.0
	for mesh in meshes:
		tall = maxf(tall, mesh.get_aabb().end.y)
	check(tall > 1.14 and tall < 1.16, "a tela fica em cima da mesa: %f" % tall)
	node.free()
