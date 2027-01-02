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


## A cunha verde e o globo que gira são de outros donos: aqui a torre é da pedra do bairro, com o letreiro.
func test_a_company_and_another_paper_of_the_district_have_a_stone_tower() -> void:
	District.all = District.parse(RAW)
	Urban.roads = {Vector2i(13, 12): {"avenue": "c"}, Vector2i(41, 12): {"avenue": "c"}}
	for name: String in ["Indústrias Uéine", "Diário do Blefe"]:
		var inside := Urban.look(_house(7, Vector2i(12, 12)), name)
		eq(inside.kind, "stone", name)
		var parts := _parts(inside, 12)
		check(not parts.has("TowerWedge") and not parts.has("TowerMark") and not parts.has("TowerGlobe"), "%s: %s" % [name, parts])
		check(parts.has("TowerSpire"), "a agulha de pedra")
	var outside := Urban.look(_house(7, Vector2i(40, 12)), "Indústrias do Norte")
	eq(outside.kind, "corp", "fora do bairro, como era")
	check(_parts(outside, 40).has("TowerMark"), "com o emblema dele")
	var church := _parts(Urban.look(_house(7, Vector2i(12, 12)), "Catedral de Goteira"), 12)
	check(church.has("TowerNave") and church.has("TowerSpire") and church.has("TowerRound"), "nave, torres e rosácea: %s" % [church])
	Urban.roads = {}
	District.all = []
	Tower.forget(District.FROM)


## A casa da Gazeta não é a do Diário: torre do relógio na quina, e não degraus com globo. Pelo nome, também fora de um bairro.
func test_a_gazette_has_a_clock_tower_of_its_own() -> void:
	Urban.roads = {Vector2i(13, 12): {"avenue": "c"}}
	var gazette := Urban.look(_house(7, Vector2i(12, 12)), "Gazeta de Goteira")
	var daily := Urban.look(_house(7, Vector2i(12, 12)), "Diário de Megalópolis")
	eq(daily.kind, "press", "o outro fica como era")
	check(not Urban.sells({"urban": gazette}), "sem a vitrine corrida")
	var parts := _parts(gazette, 12)
	for part: String in ["GazetteTower", "GazetteDial", "GazetteSpire", "GazetteRoof", "GazetteBlade", "TowerGargoyle"]:
		check(parts.has(part), "%s: %s" % [part, parts])
	check(not parts.has("TowerGlobe"), "o globo tem dono")
	check(Urban.face(Urban.face_of(_house(7, Vector2i(12, 12)), {"urban": gazette}))[0].v < 0.35, "pedra escura")
	var tower := _solids(gazette)
	var steps := _solids(daily)
	check(tower.aside > 3.0 and steps.aside < 0.1, "o alto fica fora do centro: %s contra %s" % [tower, steps])
	check(tower.top > 24.0 + 6.0, "e passa dos prédios em volta")
	Urban.roads = {}


## O meio do que passa do telhado do motor, medido do centro da planta, e até onde sobe.
func _solids(look: Dictionary) -> Dictionary:
	var root := Node3D.new()
	Tower.raise(root, _house(7, Vector2i(12, 12)), {"urban": look}, Vector2i(12, 12), Vector2i(14, 12), 24.0)
	var above := AABB()
	for node in root.get_children():
		var box: AABB = (node.transform * node.get_aabb()) if node is MeshInstance3D else AABB()
		if box.end.y > 27.0 and box.size.x < 13.0:
			above = box if above.size == Vector3.ZERO else above.merge(box)
	root.free()
	return {"aside": absf(above.get_center().x - 19.0), "top": above.end.y}


## A Gazeta inteira, como o jogo a monta: 13 × 12 células, com o vizinho encostado em `beside`.
func _whole(floors: int, beside: Dictionary) -> Node3D:
	var walls: Array = []
	var footprint: Array = []
	for z in 12:
		for x in 13:
			footprint.append({"cell": Vector2i(x, z), "material": 2 if Vector2i(x, z) == Vector2i(6, 11) else 3})
			for side: Vector2i in [Vector2i(0, -1), Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, 1)]:
				var cell := Vector2i(x, z)
				if not Rect2i(0, 0, 13, 12).has_point(cell + side):
					walls.append({"a": cell.min(cell + side), "b": cell.max(cell + side), "material": 1})
	var info := {"id": 2, "type": 202, "cell": Vector2i(1800, 300), "floors": floors, "orientation": 0, "footprint": footprint, "walls": walls.slice(1), "doors": [walls[0].merged({"material": 2}, true)]}
	var renderer := preload("res://Scenes/render/building_renderer.gd").new()
	renderer._store = preload("res://Store/world_store.gd").new()
	renderer._store.kind = "City"
	for x in range(1798, 1816):
		renderer._store.roads[Vector2i(x, 312)] = {"avenue": "c"}
	renderer._beside[2] = beside
	var root: Node3D = renderer._assemble(info, {"function": "workplace", "type_name": "Gazeta de Goteira"})
	renderer.free()
	Urban.roads = {}
	return root


## Quem pousa no alto pisa na laje, e não no meio do prédio: a altura desenhada é a do motor em volta do telhado do centro.
func test_who_lands_on_the_gazette_stands_on_its_slab() -> void:
	var Hull := preload("res://Scenes/power/climb_skin.gd")
	var root := _whole(16, {})
	check(root.get_meta("roof").stacks.size() >= 2, "o telhado e a torre são obstáculos de quem anda ali")
	var skin := Hull.of(root)
	for at: Vector2 in [Vector2(1802.9, 306.0), Vector2(1806.5, 302.6), Vector2(1810.2, 306.0)]:
		var y := Hull.surface(skin, at.x, at.y)
		check(y > float(skin.top) - 0.1 and y < float(skin.top) + 1.0, "%s: pisa a %s, e a laje do motor está a %s" % [at, y, skin.top])
	root.free()


func test_a_neighbour_wall_to_wall_trims_the_gazette_and_throws_nothing_away() -> void:
	var beside := {}
	for z in range(299, 313):
		for x: int in [1799, 1813]:
			beside[Vector2i(x, z)] = 99
	for floors in [1, 2, 3, 16]:
		var root := _whole(floors, beside)
		var parts := {}
		for node in root.get_children():
			if node is GeometryInstance3D:
				var box: AABB = node.transform * node.get_aabb()
				parts[String(node.get_meta("part", ""))] = true
				check(AABB(Vector3(1797, -1, 297), Vector3(19, 90, 18)).encloses(box), "%d andares, %s foi parar em %s" % [floors, node.name, box])
			if node is Label3D:
				check(node.pixel_size > 0.0, "letra do avesso")
		check(parts.has("GazetteTower") and parts.has("GazetteStone") and parts.has("GazetteHands"), "%s" % [parts.keys()])
		eq(parts.has("GazetteBlade"), floors == 16, "o letreiro só onde cabe")
		root.free()


func test_the_arches_take_one_cell_each_and_stand_in_front_of_the_wall() -> void:
	var root := Node3D.new()
	var paint := func(color: Color) -> Material: return StandardMaterial3D.new()
	Urban.Gazette.arches(root, Vector3(5, 0, 9), Vector3(0, 0, 1), 3.0, 2.4, paint)
	eq(root.get_child_count(), 2, "o vidro e a moldura, três arcos em duas peças")
	for node: MeshInstance3D in root.get_children():
		var box := node.transform * node.get_aabb()
		check(box.position.x > 3.4 and box.end.x < 6.6 and box.end.y < 2.6 and box.position.z >= 9.0 and box.end.z < 9.2, "%s %s" % [node.name, box])
	root.free()


func _parts(look: Dictionary, x: int) -> Dictionary:
	var root := Node3D.new()
	Tower.raise(root, _house(7, Vector2i(x, 12)), {"urban": look}, Vector2i(x, 12), Vector2i(14, 20), 24.0)
	var out := {}
	for node in root.get_children():
		out[String(node.get_meta("part", ""))] = true
	root.free()
	return out


func test_the_green_of_a_dirty_district_is_darker() -> void:
	District.all = District.parse(RAW)
	var leaf := Color("6d8c46")
	check(District.soot(leaf, Vector2i(12, 12)).v < leaf.v * 0.8 and District.soot(leaf, Vector2i(12, 12)).s < leaf.s * 0.8, "escuro e sem cor")
	eq(District.soot(leaf, Vector2i(40, 12)), leaf, "fora, igual")
	District.all = []
