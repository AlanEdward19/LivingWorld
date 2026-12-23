extends "res://tests/test_base.gd"
## #692 (revisão do #698, item 9): o prédio ferido (`damagePm` do motor) aparece ferido, na medida do dado, sem redesenhar a casa; o inteiro
## não ganha nada; e o entulho não invade o espaço em que as pessoas andam.

const Damage := preload("res://Scenes/power/structure_damage.gd")
const Buildings := preload("res://Scenes/render/building_renderer.gd")
const Parse := preload("res://Store/observable_parse.gd")
const PlayerBody := preload("res://Scenes/player_body.gd")


func _state(pm: int) -> Dictionary:
	var raw := {"buildingId": 5, "function": "structure"}
	if pm > 0:
		raw.damagePm = pm
	return Parse.building_state(raw)


func _info(size: Vector2i) -> Dictionary:
	var plan: Array = []
	for y in size.y:
		for x in size.x:
			plan.append({"cell": Vector2i(x, y), "material": 1})
	return {"id": 5, "cell": Vector2i(10, 10), "floors": 2, "type": 0, "footprint": plan, "walls": [], "doors": []}


func test_a_wounded_building_wears_its_wounds_without_being_drawn_again() -> void:
	var town := Buildings.new()
	tree.root.add_child(town)
	var info := _info(Vector2i(4, 3))
	var house := town.upsert(info, _state(0))
	eq(house.get_node_or_null(Damage.NODE), null, "inteiro: nenhuma malha a mais")
	town.restyle(info, _state(300))
	eq(town.nodes[5], house, "o mesmo desenho da casa")
	var wounds: Node = house.get_node(Damage.NODE)
	check(wounds.get_child_count() <= 3, "poucas malhas (%d)" % wounds.get_child_count())
	town.restyle(info, _state(310))
	eq(house.get_node(Damage.NODE), wounds, "o mesmo degrau não refaz nada")
	town.restyle(info, _state(900))
	check(house.get_node(Damage.NODE) != wounds and house.get_node(Damage.NODE).has_node("Rubble"), "mais ferido: mais ferida e entulho")
	town.upsert(info, _state(900))
	check((town.nodes[5] as Node3D).has_node(Damage.NODE), "redesenhada, segue ferida")
	town.restyle(info, _state(0))
	eq((town.nodes[5] as Node3D).get_node_or_null(Damage.NODE), null, "consertada: some")
	town.free()


func test_the_wounds_lie_on_the_house_and_the_rubble_hugs_the_wall() -> void:
	for size in [Vector2i(5, 3), Vector2i(3, 5)]:
		var town := Buildings.new()
		town.merged = false
		tree.root.add_child(town)
		var house := town.upsert(_info(size), _state(1000))
		var wounds: Node = house.get_node(Damage.NODE)
		var plan := Rect2(Vector2(10, 10), Vector2(size))
		var ridge: MeshInstance3D = house.get_node("Roof")
		var drawn: AABB = ridge.global_transform * ridge.get_aabb()
		var worn: AABB = (wounds.get_node("Roof") as MeshInstance3D).get_aabb()
		check(drawn.grow(0.05).encloses(worn) and worn.grow(0.05).encloses(drawn), "%s: o telhado ferido é o desenhado (%s em %s)" % [size, worn, drawn])
		var tops: Array = Array((ridge.mesh as Mesh).get_faces()).map(func(v: Vector3) -> Vector3: return ridge.global_transform * v).filter(func(v: Vector3) -> bool: return v.y > drawn.end.y - 0.01)
		for v in (wounds.get_node("Roof") as MeshInstance3D).mesh.get_faces():
			if v.y > drawn.end.y - 0.02:
				check(tops.any(func(t: Vector3) -> bool: return t.distance_to(v) < 0.05), "%s: e a cumeeira também (%s)" % [size, v])
		var far := 0.0
		var high := 0.0
		for v in (wounds.get_node("Rubble") as MeshInstance3D).mesh.get_faces():
			far = maxf(far, maxf(maxf(plan.position.x - v.x, v.x - plan.end.x), maxf(plan.position.y - v.z, v.z - plan.end.y)))
			high = maxf(high, v.y)
		check(far < PlayerBody.RADIUS * 0.75, "%s: rente à parede (%.2f)" % [size, far])
		check(high < 0.12, "%s: baixo (%.2f)" % [size, high])
		town.free()


## A mesma casa com o mesmo dano tem sempre as mesmas feridas; outra casa, outras.
func test_the_same_house_always_has_the_same_wounds() -> void:
	var seen: Array = []
	for id in [5, 5, 6]:
		var town := Buildings.new()
		tree.root.add_child(town)
		var info := _info(Vector2i(3, 3))
		info.id = id
		var house := town.upsert(info, _state(800))
		seen.append((house.get_node(Damage.NODE + "/Rubble") as MeshInstance3D).mesh.get_faces())
		town.free()
	eq(seen[0], seen[1], "a mesma")
	check(seen[0] != seen[2], "a outra é outra")
