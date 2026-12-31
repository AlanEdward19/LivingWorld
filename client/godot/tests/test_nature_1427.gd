extends "res://tests/test_base.gd"
## #1427: o mar, os bichos e a flora por dado: o que o motor manda vira forma, lugar e movimento.

const Grid := preload("res://Scenes/grid.gd")
const Sea := preload("res://Scenes/render/sea_renderer.gd")
const Fauna := preload("res://Scenes/render/fauna_renderer.gd")
const AnimalMesh := preload("res://Scenes/render/animal_mesh.gd")
const Flora := preload("res://Scenes/render/wild_flora.gd")
const PlantMesh := preload("res://Scenes/render/plant_mesh.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")

const N := 20


class Store:
	var animals := {}
	var fauna_groups := {}
	var rivers := {}
	var terrain := {}


class Land:
	var store
	var scenery
	var fresh_far := PackedFloat32Array()
	var sea_far := PackedFloat32Array()
	var ground_mesh := MeshInstance3D.new()
	func shown_color(_c: Vector2i) -> Color: return Color(0.3, 0.5, 0.2)
	func season_signature(climate: Dictionary) -> String: return str(climate)


func near(a: float, b: float, by: float, message: String) -> void:
	check(absf(a - b) <= by, "%s: %.3f, esperado %.3f" % [message, a, b])


func after() -> void:
	Grid.clear_hills()


## Uma praia: o chão desce de +2 (sul) a −6 (norte); o mar está em −1.
func _beach() -> PackedByteArray:
	var corners := PackedFloat32Array()
	var sea := PackedByteArray()
	for y in N + 1:
		for x in N + 1:
			corners.append((float(y) / N * 8.0 - 6.0) * Grid.cell_meters)
	Grid.use_hills(corners.to_byte_array(), N, N)
	for y in N:
		for x in N:
			sea.append(1 if (y + 1.0) / N * 8.0 - 6.0 < -1.0 else 0)
	Grid.use_sea(-1.0 * Grid.cell_meters, sea)
	return sea


func test_the_sea_covers_the_low_ground_and_goes_on_past_the_edge() -> void:
	_beach()
	check(Grid.is_sea(Vector2i(5, 2)) and not Grid.is_sea(Vector2i(5, 18)), "mar ao norte, terra ao sul")
	var sheet := Sea.build(Grid.hills, N + 1, N + 1, Grid.sea_level)
	var arrays := sheet.surface_get_arrays(0)
	var deepest := 0.0
	var beyond := false
	for i in arrays[Mesh.ARRAY_VERTEX].size():
		var at: Vector3 = arrays[Mesh.ARRAY_VERTEX][i]
		near(at.y, Grid.sea_level, 0.001, "a folha está no nível do mar")
		deepest = maxf(deepest, arrays[Mesh.ARRAY_TEX_UV2][i].x)
		beyond = beyond or at.z < -5.0
		check(at.z < 16.0 or at.z > N or at.x < 0 or at.x > N, "dentro do mapa, nada de mar na terra alta (z %.1f)" % at.z) # além da borda o chão desce até o fundo
	check(deepest > 3.0, "o fundo desce (%.1f)" % deepest)
	check(beyond, "a folha passa da borda do mapa")
	check(Grid.lift_at(5, 1) > Grid.bed_at(5, 1), "o corpo não fica no fundo")
	Grid.clear_hills()
	eq(Sea.build(PackedFloat32Array([1.0, 1.0, 1.0, 1.0]), 2, 2, -100.0), null, "sem chão abaixo do nível não há folha")
	check(Grid.sea.is_empty() and Grid.sea_level == -INF, "o mundo seguinte começa sem mar")


func test_the_distance_to_the_water_grows_cell_by_cell() -> void:
	var marked := PackedByteArray()
	marked.resize(25)
	marked[12] = 1
	var far := Sea.distances(marked, 5, 5)
	near(far[12], 0.0, 0.001, "na água")
	near(far[14], 2.0, 0.001, "duas células ao lado")
	near(far[0], 2.828, 0.01, "na diagonal")


func test_each_body_has_the_size_and_the_parts_of_its_data() -> void:
	for look: Dictionary in [{"body": "quadruped", "lengthM": 1.8, "heightM": 1.4, "horns": "antlers"}, {"body": "bird", "lengthM": 0.4, "heightM": 0.3, "wingspanM": 1.2}, {"body": "fish", "lengthM": 0.6, "heightM": 0.2}]:
		var mesh := AnimalMesh.build(look)
		var box := mesh.get_aabb()
		check(absf(box.size.z - Grid.units(look.lengthM)) < Grid.units(look.lengthM) * 0.6, "%s: comprimento %.2f" % [look.body, box.size.z])
		check(box.position.y > -0.03, "%s: nada abaixo do chão" % look.body)
		var parts := {}
		for uv: Vector2 in mesh.surface_get_arrays(0)[Mesh.ARRAY_TEX_UV]:
			parts[int(uv.x)] = true
		eq(parts.has(5), look.body == "bird", "%s: asa" % look.body)
		eq(parts.has(1) and parts.has(2), look.body != "fish", "%s: pernas" % look.body)


func _animal(id: int, species: String, cell: Vector2i, doing: String) -> Dictionary:
	return {"id": id, "species": species, "cell": cell, "energy": 80, "disease": false, "activity": doing, "size": 1.0}


func test_the_animal_walks_to_its_new_place_at_its_own_pace_and_lies_down_to_sleep() -> void:
	var fauna := Fauna.new()
	var store := Store.new()
	fauna.store = store
	fauna.use_nature([{"species": "fera", "medium": "Land", "look": {"body": "quadruped", "lengthM": 1.0, "walkMps": 1.5, "runMps": 9.0}},
		{"species": "ave", "medium": "Air", "look": {"body": "bird", "lengthM": 0.4, "heightM": 0.3, "wingspanM": 1.0, "flightM": 9.0}}])
	store.animals = {1: _animal(1, "fera", Vector2i(2, 2), "Graze"), 2: _animal(2, "ave", Vector2i(4, 4), "Fly")}
	fauna.rebuild()
	eq(fauna.instance_count(), 2, "um desenho por bicho do motor")
	check(fauna.positions[2].y > Grid.units(5.0), "a ave está no ar (%.1f)" % fauna.positions[2].y)
	eq(fauna.pose[2][3], -1.0, "de asa aberta")
	var from: Vector3 = fauna.drawn[1]
	store.animals[1] = _animal(1, "fera", Vector2i(12, 2), "Graze")
	fauna.rebuild()
	var calm: float = fauna.moving[1].span
	fauna.step(0.5)
	check(fauna.drawn[1].x > from.x and fauna.drawn[1].x < 6.0, "vai andando, não salta (%.1f)" % fauna.drawn[1].x)
	fauna.drawn[1] = from
	fauna._place[1] = from
	store.animals[1] = _animal(1, "fera", Vector2i(12, 2), "Flee")
	fauna.rebuild()
	check(fauna.moving[1].span < calm * 0.6, "fugindo, corre (%.1f s contra %.1f s)" % [fauna.moving[1].span, calm])
	for k in 60:
		fauna.step(0.5)
	store.animals[1] = _animal(1, "fera", Vector2i(12, 2), "Sleep")
	fauna.rebuild()
	for k in 60:
		fauna.step(0.5)
	eq(fauna.pose[1][2], 1.0, "dormindo, deitado")
	check(fauna.moving.is_empty(), "e quieto")
	store.animals.erase(2)
	fauna.rebuild()
	eq(fauna.instance_count(), 1, "quem o motor tirou sai")
	fauna.free()


func test_the_bird_at_rest_on_the_sea_floats_and_the_fish_stays_under() -> void:
	_beach()
	var fauna := Fauna.new()
	fauna.store = Store.new()
	fauna.use_nature([{"species": "ave", "medium": "Air", "look": {"body": "bird", "lengthM": 0.4, "heightM": 0.3, "wingspanM": 1.0, "flightM": 9.0}},
		{"species": "peixe", "medium": "Water", "look": {"body": "fish", "lengthM": 0.4, "heightM": 0.2}}])
	fauna.store.animals = {1: _animal(1, "ave", Vector2i(5, 2), "Sleep"), 2: _animal(2, "peixe", Vector2i(5, 2), "Swim")}
	fauna.rebuild()
	var back: float = fauna.drawn[1].y + fauna._kinds["ave"].body.end.y
	check(back > Grid.sea_level and fauna.drawn[1].y < Grid.sea_level, "a ave boia: o dorso fora d'água (%.2f, mar %.2f)" % [back, Grid.sea_level])
	eq(fauna.pose[1][2], 0.0, "e não deita na água, que a afundaria")
	check(fauna.drawn[2].y < Grid.sea_level, "o peixe fica embaixo (%.2f)" % fauna.drawn[2].y)
	fauna.free()


func test_the_animal_goes_around_the_house() -> void:
	var fauna := Fauna.new()
	fauna.blocked = func(cell: Vector2i) -> bool: return cell.x == 6 and absi(cell.y - 2) < 2
	var path := fauna.route(Vector3(2.5, 0, 2.5), Vector3(10.5, 0, 2.5))
	eq(path.size(), 3, "um ponto ao lado da casa")
	eq(fauna.route(Vector3(2.5, 0, 9.5), Vector3(10.5, 0, 9.5)).size(), 2, "sem casa, em linha reta")
	fauna.free()


func _sown(plants: Array, kind: int, season: int, extra := {}) -> Dictionary:
	var flora := Flora.new()
	flora.use(plants)
	var land := {"kind": PackedInt32Array(), "color": PackedColorArray(), "shade": PackedFloat32Array(), "wet": PackedFloat32Array(), "sea": PackedFloat32Array()}
	for n in Flora.CHUNK * Flora.CHUNK:
		land.kind.append(kind)
		land.color.append(Color(0.3, 0.5, 0.2))
		land.shade.append(extra.get("shade", 0.0))
		land.wet.append(extra.get("wet", INF))
		land.sea.append(extra.get("sea", INF))
	var made := {}
	Flora.sow(Vector2i(1, 1), land, flora.plants, season, 0.0, false, 1.0, made)
	flora.free()
	return made


func test_each_plant_grows_only_where_its_data_says() -> void:
	var reed := {"id": "x", "form": "reed", "terrains": null, "maxWaterDistanceM": 3.0, "density": 1.0, "patchM": 0.0}
	check(_sown([reed], 1, 2, {"wet": 1.0}).has("reed"), "junto da água nasce")
	check(not _sown([reed], 1, 2, {"wet": 9.0}).has("reed"), "longe dela, não")
	var dune := {"id": "d", "form": "grass", "terrains": [2], "minSeaDistanceM": 9.0, "maxSeaDistanceM": 60.0, "density": 1.0, "patchM": 0.0}
	check(_sown([dune], 2, 2, {"sea": 20.0}).has("grass") and not _sown([dune], 2, 2, {"sea": 2.0}).has("grass") and not _sown([dune], 1, 2, {"sea": 20.0}).has("grass"), "a da duna só na areia, longe da onda")
	var shy := {"id": "s", "form": "fern", "light": "wood", "density": 1.0, "patchM": 0.0}
	check(_sown([shy], 3, 2, {"shade": 2.0}).has("fern") and not _sown([shy], 1, 2).has("fern"), "a da sombra só na mata")


func test_flowers_open_in_their_season_and_the_same_cell_keeps_its_plants() -> void:
	var daisy := {"id": "m", "form": "flower", "terrains": [1], "bloomSeasons": [1], "density": 2.0, "patchM": 0.0}
	var spring: PackedFloat32Array = _sown([daisy], 1, 1).flower
	var autumn: PackedFloat32Array = _sown([daisy], 1, 3).flower
	eq(spring.size(), autumn.size(), "o pé é o mesmo")
	eq([spring[15], autumn[15]], [1.0, 0.0], "a flor só na estação dela")
	eq(_sown([daisy], 1, 1).flower, spring, "a mesma célula, o mesmo canteiro")


func test_every_plant_form_fits_its_box() -> void:
	for form in PlantMesh.FORMS:
		var box := PlantMesh.of(form).get_aabb()
		check(box.position.y > -0.1 and box.end.y < 1.4 and box.size.x < 1.6, "%s: %s" % [form, box])
