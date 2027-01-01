extends "res://tests/test_base.gd"
## #1371: o mundo mágico dentro do jogo: a casca dos prédios sobre a planta do motor, os móveis do catálogo e o trem no horário do mundo.

const Look := preload("res://Scenes/render/arcane_look.gd")
const Halls := preload("res://Scenes/render/arcane_halls.gd")
const Rails := preload("res://Scenes/render/arcane_rails.gd")
const Furniture := preload("res://Scenes/render/arcane_furniture.gd")
const Models := preload("res://Scenes/render/furniture_models.gd")
const Grid := preload("res://Scenes/grid.gd")
const Renderer := preload("res://Scenes/render/building_renderer.gd")

const PLANS := {"castle": [Vector2i(26, 16), 36000], "shop": [Vector2i(7, 8), 9000], "tavern": [Vector2i(9, 9), 9000], "vault": [Vector2i(10, 9), 9000], "council": [Vector2i(11, 12), 9000],
	"prison": [Vector2i(9, 9), 8000], "station": [Vector2i(12, 5), 8000]} ## planta (células) e teto de triângulos de perto


func _want(kind: String, word: int) -> Dictionary:
	return {"kind": kind, "sign": "wands", "seed": word, "wide": PLANS[kind][0].x * 1.5, "deep": PLANS[kind][0].y * 1.5, "high": 6.0, "door": 0.75, "fall": 1.0}


func test_each_seed_dresses_the_building_its_own_way_within_the_ceiling_and_lighter_from_afar() -> void:
	for kind: String in PLANS:
		var near := Halls.fit(_want(kind, 1))
		var far := Halls.fit(_want(kind, 1), true)
		var many: int = near.body[0].size() / 3
		var few: int = far.body[0].size() / 3
		print("%s: %d triângulos de perto, %d de longe" % [kind, many, few])
		check(many > 100 and many < int(PLANS[kind][1]), "%s: %d triângulos" % [kind, many])
		check(few * 2 < many or many < 2000 and few < many, "%s de longe: %d de %d" % [kind, few, many])
		eq(Halls.fit(_want(kind, 1)).body[0], near.body[0], "%s: a mesma semente, o mesmo prédio" % kind)
		check(Halls.fit(_want(kind, 2)).body[0] != near.body[0], "%s: outra semente, outro prédio" % kind)
		check(not near.solids.is_empty(), "%s: quem voa sabe onde bate" % kind)


func test_the_door_of_the_engine_stays_free() -> void:
	for kind: String in PLANS:
		for word in 3:
			var want := _want(kind, word)
			var made := Halls.fit(want)
			var gap := AABB(Vector3(0.75 - 0.5, 0.35, float(want.deep) / 2 + 0.1), Vector3(1.0, 1.4, 1.4))
			var inside := 0
			var points: PackedVector3Array = made.body[0]
			for point in points:
				inside += int(gap.has_point(point))
			eq(inside, 0, "%s %d: nada na frente da porta" % [kind, word])


func test_the_building_of_the_engine_wears_it_and_only_the_kinds_of_the_world() -> void:
	Look.learn({"presentation": {"places": [{"type": 11, "kind": "castle", "fall": [9, 3]}]}})
	var renderer := Renderer.new()
	tree.root.add_child(renderer)
	var info := {"id": 4, "type": 11, "cell": Vector2i(0, 0), "orientation": 0, "floors": 2, "footprint": [], "value": 0, "lodging": null, "walls": [], "doors": []}
	for x in 8:
		for y in 6:
			info.footprint.append({"cell": Vector2i(x, y), "material": 2 if x == 3 and y == 5 else 0})
	var node: Node3D = renderer.upsert(info)
	check(node.has_node("RoofArcaneBody0") and node.has_node("RoofArcaneBody1"), "perto e longe")
	check(node.has_node("RoofArcaneFall"), "a cascata cai na água ao lado")
	check(not (node.get_meta("roof").stacks as Array).is_empty(), "as torres barram quem voa")
	info = info.duplicate()
	info.id = 5
	info.type = 3
	check(not renderer.upsert(info).has_node("RoofArcaneBody0"), "o prédio comum segue comum")
	renderer.free()
	Look.learn(null)


func test_every_piece_of_the_catalog_has_a_model_that_fits_its_size() -> void:
	var recipe: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://../../scenarios/catalog/arcana.json"))
	for piece: Dictionary in recipe.Arcana.Objects:
		check(Models.supports(piece), "%s tem modelo" % piece.id)
		var size: Array = piece.model.sizeM
		for variation in Furniture.VARIATIONS:
			var made := Furniture.meshes(piece.model.kind, Vector3(size[0], size[2], size[1]), piece.model.style, variation)
			var box: AABB = made.body.get_aabb()
			if made.glow.get_surface_count() > 0:
				box = box.merge(made.glow.get_aabb())
			check(box.size.x <= float(size[0]) + 0.12 and box.size.z <= float(size[1]) + 0.12 and box.end.y <= float(size[2]) + 0.3 and box.position.y > -0.03, "%s: %s em %s" % [piece.id, box, size])
			check(made.body.surface_get_array_len(0) / 3 < 6000, "%s: %d triângulos" % [piece.id, made.body.surface_get_array_len(0) / 3])


func test_the_train_is_where_the_clock_says() -> void:
	var line := {"name": "Trem", "platform": "Plataforma", "from": [8, 3], "to": [68, 3], "start": [4, 4], "end": [72, 4], "everyMinutes": 3, "rideSeconds": 18}
	eq(Rails.where(line, 0.0), Vector2(0, 1), "na plataforma")
	eq(Rails.where(line, 72000.0), Vector2(0, 1), "parte 18 s antes do meio do ciclo")
	eq(Rails.where(line, 81000.0), Vector2(0.5, 1), "no meio da viagem")
	eq(Rails.where(line, 90000.0), Vector2(1, -1), "na escola")
	eq(Rails.where(line, 171000.0 + 180000.0 * 5), Vector2(0.5, -1), "a volta")
	eq(Rails.lines({"presentation": {"rails": [line]}}).size(), 1, "a linha do mundo")
	var rails := Rails.new()
	var ground := [NAN] # o plano, como o terreno do jogo responde
	rails.ground_at = func(_at: Vector3) -> float: return ground[0]
	rails.setup(line)
	rails.school_here = func() -> bool: return false
	rails._process(1.0)
	check(rails._made.is_empty() and rails._task < 0, "longe da escola, nada se desenha")
	rails.school_here = func() -> bool: return true
	rails._process(1.0)
	check(rails._task >= 0 and not rails.visible, "o desenho corre fora da linha principal")
	rails.finish()
	rails._process(1.0)
	var pieces := rails.get_child_count()
	check(rails.visible and pieces > 5 and rails.train.position.is_finite(), "no mundo plano a linha aparece: %d peças" % pieces)
	ground[0] = 2.0
	Grid.hill_top = 2.0
	rails._process(1.0)
	Grid.hill_top = 0.0
	eq(rails.get_child_count(), pieces, "a serra chegou depois: a mesma linha")
	eq(rails._a.y, 2.0, "assentada no morro")
	rails.move(81000.0)
	check(absf(rails.train.position.x - 38.5) < 0.01, "o trem no meio: %s" % rails.train.position)
	for piece: Node in rails.get_children():
		check((piece as Node3D).basis.determinant() > 0.0, "%s: nada do avesso, o nome se lê" % piece.name)
	rails.free()
