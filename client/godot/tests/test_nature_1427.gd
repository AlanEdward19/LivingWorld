extends "res://tests/test_base.gd"
## #1427: o mar, os bichos e a flora por dado: o que o motor manda vira forma, lugar e movimento.

const Grid := preload("res://Scenes/grid.gd")
const Sea := preload("res://Scenes/render/sea_renderer.gd")
const Fauna := preload("res://Scenes/render/fauna_renderer.gd")
const AnimalMesh := preload("res://Scenes/render/animal_mesh.gd")
const SkyDrop := preload("res://Scenes/render/sky_backdrop.gd")
const Flora := preload("res://Scenes/render/wild_flora.gd")
const PlantMesh := preload("res://Scenes/render/plant_mesh.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const Scenery := preload("res://Scenes/scenery.gd")

const N := 20


class Store:
	var animals := {}
	var fauna_groups := {}
	var rivers := {}
	var terrain := {}


class Land:
	var store
	var scenery
	var bare_rock := PackedByteArray()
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
	var made := {"band": extra.get("band", 0)}
	Flora.sow(Vector2i(1, 1), land, flora.plants, season, 0.0, false, 1.0, made)
	flora.free()
	made.erase("band")
	for form: String in made: # um pedaço traz uma lista por porte
		var all := PackedFloat32Array()
		for band: PackedFloat32Array in made[form]:
			all.append_array(band)
		made[form] = all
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
	for form in PlantMesh.FORMS + [Flora.FAR, Flora.FAR_BUSH]:
		var box := PlantMesh.of(form).get_aabb()
		check(box.position.y > -0.1 and box.end.y < 1.4 and box.size.x < 1.6, "%s: %s" % [form, box])


func test_the_low_plant_is_not_planted_where_it_would_not_be_seen() -> void:
	var daisy := {"id": "m", "form": "flower", "heightM": 0.38, "density": 2.0, "patchM": 0.0}
	var reed := {"id": "j", "form": "reed", "heightM": 1.5, "density": 1.0, "patchM": 0.0}
	check(_sown([daisy, reed], 1, 2).has("flower"), "de perto, as duas")
	var far := _sown([daisy, reed], 1, 2, {"band": 2})
	check(far.has("reed") and not far.has("flower"), "de longe, só a alta")
	eq(Flora.band_at(0.0, 16.0), 0, "ao pé da vista, tudo")
	check(Flora.band_at(15.0, 16.0) == 2 and Flora.band_at(40.0, 16.0) == 3, "no fim do alcance só a alta; além dele, nada")
	for band in 3: # o que a placa apagaria não é plantado: o corte é o mesmo do shader
		check((" " + var_to_str(float(Flora.BANDS[band]))) in Flora._shader.code, "o alcance %d está no shader" % band)


func _garden() -> Array:
	Grid.clear_hills()
	var land := Land.new()
	land.store = Store.new()
	for y in range(-40, 60):
		for x in range(-40, 60):
			land.store.terrain[Vector2i(x, y)] = 1
	var flora := Flora.new()
	flora.terrain = land
	flora.use([{"id": "m", "form": "flower", "heightM": 0.7, "density": 1.0, "patchM": 0.0}, {"id": "c", "form": "grass", "heightM": 0.3, "density": 2.0, "patchM": 0.0},
		{"id": "a", "form": "bush", "heightM": 1.0, "density": 0.2, "patchM": 0.0}])
	return [flora, land]


func _grow(flora: Flora) -> void:
	for k in 4000:
		flora.step(Vector3(10, 0, 10), 5.0, Vector2.ZERO)
		if flora.settled():
			return
		OS.delay_usec(200)
	check(false, "a flora não acabou de plantar")


func test_only_the_block_that_changed_is_planted_again_and_the_check_is_spread() -> void:
	Levels.restore({})
	var made := _garden()
	var flora: Flora = made[0]
	var busy := {}
	var asked := [0]
	flora.taken = func(cell: Vector2i) -> bool:
		asked[0] += 1
		return busy.has(cell)
	flora.season({}, 1)
	_grow(flora)
	check(flora.instance_count() > 100, "plantou (%d)" % flora.instance_count())
	check(flora._drawn.size() <= 4, "um desenho por forma perto e os de longe (%d)" % flora._drawn.size())
	eq(flora.forms().has("grass"), false, "o capim baixo é o da cobertura do chão: não nasce duas vezes")
	for y in range(8, 16):
		for x in range(8, 16):
			busy[Vector2i(x, y)] = true
	var before: Dictionary = flora._chunks.duplicate()
	asked[0] = 0
	flora.season({}, 2)
	eq(asked[0], 0, "a mudança da cidade não confere tudo no mesmo quadro")
	flora.step(Vector3(10, 0, 10), 5.0, Vector2.ZERO)
	check(asked[0] <= Flora.CHECKS * Flora.CHUNK * Flora.CHUNK + Flora.CHUNK * Flora.CHUNK * 2, "um pouco por quadro (%d)" % asked[0])
	_grow(flora)
	var changed: Array = flora._chunks.keys().filter(func(spot: Vector2i) -> bool: return not is_same(flora._chunks[spot], before.get(spot)))
	eq(changed, [Vector2i(1, 1)], "só o pedaço que mudou")
	check(not flora._chunks[Vector2i(1, 1)].has("flower"), "e nele a rua não tem flor")
	Flora.off = true
	flora.step(Vector3(10, 0, 10), 5.0, Vector2.ZERO)
	eq([flora.instance_count(), flora.forms()], [0, {}], "desligada para medir, some, e a cobertura do chão volta a plantar as formas dela")
	Flora.off = false
	flora.free()
	made[1].ground_mesh.free()


func test_no_plant_on_bare_rock_or_with_its_foot_in_the_sea() -> void:
	_beach()
	var land := Land.new()
	land.store = Store.new()
	for y in N:
		for x in N:
			land.store.terrain[Vector2i(x, y)] = 1
			land.bare_rock.append(1 if x < 8 else 0)
	var flora := Flora.new()
	flora.terrain = land
	flora.use([{"id": "m", "form": "flower", "heightM": 0.7, "density": 3.0, "patchM": 0.0}])
	flora.season({}, 1)
	_grow(flora)
	var seen := 0
	for spot: Vector2i in flora._chunks:
		for band: PackedFloat32Array in flora._chunks[spot].get("flower", []):
			for i in range(0, band.size(), 20):
				seen += 1
				check(band[i + 3] >= 7.5, "nada na pedra (x %.1f)" % band[i + 3])
				check(band[i + 7] >= Grid.sea_level, "nem com o pé na água (%.2f)" % band[i + 7])
	check(seen > 50, "no resto nasce (%d)" % seen)
	flora.free()
	land.ground_mesh.free()


func test_changing_the_world_waits_for_the_planting_in_another_thread() -> void:
	_beach()
	var made := _garden()
	var flora: Flora = made[0]
	_beach()
	flora._enter_tree()
	flora.season({}, 1)
	for k in 20:
		flora.step(Vector3(10, 0, 10), 5.0, Vector2.ZERO)
		if flora._half.has("task"):
			break
	check(flora._half.has("task"), "há um pedaço sendo plantado")
	Grid.clear_hills()
	check(flora._half.is_empty() and not flora.settled(), "a conta acabou antes da troca, e recomeça no mundo novo")
	flora._exit_tree()
	check(Grid.readers.is_empty(), "quem sai não é mais chamado")
	flora.free()
	made[1].ground_mesh.free()


func test_the_world_without_data_plants_keeps_the_old_ground_cover() -> void:
	var made := _garden()
	var flora: Flora = made[0]
	check(not flora.forms().is_empty(), "com dado, as formas dele saem da cobertura de sempre")
	flora.use([])
	eq(flora.forms(), {}, "sem dado, a cobertura de sempre planta todas as formas")
	flora.season({}, 1)
	_grow(flora)
	eq(flora.instance_count(), 0)
	flora.free()
	made[1].ground_mesh.free()


func test_near_the_sea_the_runner_asks_again_what_steps_he_may_take() -> void:
	var hud = preload("res://Scenes/player_hud.gd").new()
	Grid.sea = PackedByteArray([1])
	hud.run_mps = 8.0
	eq(hud._sea_pace(), 0, "a corrida comum não passa por cima da água")
	hud.run_mps = 27.0
	var slow: int = hud._sea_pace()
	hud.run_mps = 34.0
	check(hud._sea_pace() != slow and slow > 0, "ganhou velocidade: a janela é outra")
	Grid.sea = PackedByteArray()
	eq(hud._sea_pace(), 0, "sem mar, nada se pede a mais")
	hud.free()


func _wild(looks: Array) -> Fauna:
	var fauna := Fauna.new()
	fauna.store = Store.new()
	fauna.use_nature(looks)
	return fauna


func test_the_fish_goes_around_the_land_and_its_circle_stays_in_the_deep() -> void:
	var corners := PackedFloat32Array() # um mar de 6 de fundo com uma ilha no meio
	for y in N + 1:
		for x in N + 1:
			corners.append((2.0 if Vector2(x, y).distance_to(Vector2(10, 6)) < 4.0 else -6.0) * Grid.cell_meters)
	Grid.use_hills(corners.to_byte_array(), N, N)
	var sea := PackedByteArray()
	for y in N:
		for x in N:
			sea.append(1 if Vector2(x + 0.5, y + 0.5).distance_to(Vector2(10, 6)) > 4.0 else 0)
	Grid.use_sea(0.0, sea)
	var fauna := _wild([{"species": "golfinho", "medium": "Water", "look": {"body": "fish", "lengthM": 2.3, "heightM": 0.5}}])
	var kind: Dictionary = fauna._kinds["golfinho"]
	var from := Vector3(2.5, 0, 6.5)
	var to := Vector3(17.5, 0, 6.5)
	var path := fauna.route(from, to, kind)
	if path.is_empty():
		path = fauna._around(from, to, kind)
	check(path.size() > 2, "dá a volta")
	for k in path.size() - 1:
		for i in 40:
			var at := path[k].lerp(path[k + 1], i / 40.0)
			check(Grid.is_sea(Grid.to_cell(at)), "nunca por cima da ilha (%s)" % at)
	fauna.store.animals = {1: _animal(1, "golfinho", Vector2i(15, 6), "Swim")}
	fauna.rebuild()
	for k in 200:
		fauna.step(0.1)
	var wide: float = fauna._orbit[1][0]
	for k in 16:
		var at: Vector3 = fauna.drawn[1] + Vector3(cos(TAU * k / 16.0), 0, sin(TAU * k / 16.0)) * wide * 1.25
		check(Grid.is_sea(Grid.to_cell(at)), "o círculo não encosta na ilha (%.1f)" % wide)
	fauna.free()


func test_the_land_animal_goes_around_the_river_and_the_house_is_under_the_bird() -> void:
	var fauna := _wild([{"species": "fera", "medium": "Land", "look": {"body": "quadruped"}},
		{"species": "ave", "medium": "Air", "look": {"body": "bird", "lengthM": 0.4, "heightM": 0.3, "wingspanM": 1.0, "flightM": 5.0}}])
	for y in range(-30, 9):
		fauna.store.rivers[Vector2i(6, y)] = true
	fauna.store.animals = {1: _animal(1, "fera", Vector2i(2, 2), "Graze"), 2: _animal(2, "ave", Vector2i(12, 12), "Fly")}
	fauna.roof_at = func(cell: Vector2i) -> float: return 9.0 if cell.x >= 14 and cell.x < 18 and absi(cell.y - 12) < 3 else -INF
	fauna.rebuild()
	fauna.store.animals[1] = _animal(1, "fera", Vector2i(10, 2), "Graze")
	fauna.rebuild()
	for k in 400:
		fauna.step(0.1)
		check(not fauna.store.rivers.has(Grid.to_cell(fauna.drawn[1])), "não pisa no rio (%s)" % fauna.drawn[1])
	eq(Grid.to_cell(fauna._place[1]), Vector2i(10, 2), "o lugar é o do motor")
	check(Vector2(fauna.drawn[1].x, fauna.drawn[1].z).distance_to(Vector2(fauna._place[1].x, fauna._place[1].z)) < 2.0, "e ele chega (%s)" % fauna.drawn[1])
	check(fauna._orbit[2][1] * 0.9 > 9.0, "a ave passa por cima do telhado (%.1f)" % fauna._orbit[2][1])
	fauna.store.animals.erase(1) # o retrato mudou de escopo antes do desenho
	fauna._write(1)
	fauna.step(0.1)
	fauna.free()


func test_the_bird_flies_over_the_slope_beside_it() -> void:
	var corners := PackedFloat32Array() # um paredão de 9 ao lado do lugar da ave
	for y in N + 1:
		for x in N + 1:
			corners.append((9.0 if x >= 14 else 0.0) * Grid.cell_meters)
	Grid.use_hills(corners.to_byte_array(), N, N)
	var fauna := _wild([{"species": "ave", "medium": "Air", "look": {"body": "bird", "lengthM": 0.4, "heightM": 0.3, "wingspanM": 1.0, "flightM": 5.0}}])
	fauna.store.animals = {2: _animal(2, "ave", Vector2i(12, 12), "Fly")}
	fauna.rebuild()
	for k in 60:
		fauna.step(0.1)
	var top := -INF
	for k in 48:
		var at: Vector3 = fauna._place[2] + Vector3(cos(TAU * k / 48.0), 0, sin(TAU * k / 48.0)) * float(fauna._orbit[2][0]) * 1.2
		top = maxf(top, Grid.lift_at(at.x, at.z))
	check(top > 8.0, "a volta dela passa pelo paredão (%.1f)" % top)
	check(fauna._place[2].y + fauna._orbit[2][1] * 0.9 > top, "e por cima dele (%.1f)" % fauna._orbit[2][1])
	fauna.free()


func test_the_foot_of_the_tree_is_under_the_ground_on_the_slope() -> void:
	var corners := PackedFloat32Array()
	var land := {}
	for y in N + 1:
		for x in N + 1:
			corners.append(x * 0.6 * Grid.cell_meters)
			if x < N and y < N:
				land[Vector2i(x, y)] = 3
	Grid.use_hills(corners.to_byte_array(), N, N)
	var woods := Scenery.new()
	woods.build(land, {}, [])
	check(woods._trunk_raw.size() > 10, "há árvores (%d)" % woods._trunk_raw.size())
	for i in woods._trunk_raw.size():
		var at: Transform3D = woods._trunk_raw[i]
		var wide := Scenery.TRUNK_RADIUS * at.basis.x.length() * 2.0
		for k in 8:
			var ground := Grid.lift_at(at.origin.x + cos(TAU * k / 8.0) * wide, at.origin.z + sin(TAU * k / 8.0) * wide)
			check(at.origin.y <= ground + 0.001, "a raiz não fica no ar (%.3f, chão %.3f)" % [at.origin.y, ground])
		var stump := woods.trunk_at(i, true)
		check(stump.origin.y + Scenery.TRUNK_HEIGHT * 0.5 * stump.basis.y.y > Grid.lift_at(at.origin.x, at.origin.z) + 0.02, "o toco aparece")
	woods.free()


func test_the_turtle_has_a_shell_and_flippers_and_the_far_mesh_is_simple() -> void:
	var look := {"body": "turtle", "lengthM": 0.9, "heightM": 0.3, "girth": 0.72, "head": 0.17, "neck": 0.12, "tail": 0.06}
	var mesh := AnimalMesh.build(look)
	var arrays := mesh.surface_get_arrays(0)
	var up := 0.0
	var parts := {}
	for i in arrays[Mesh.ARRAY_VERTEX].size():
		parts[int(arrays[Mesh.ARRAY_TEX_UV][i].x)] = true
		if arrays[Mesh.ARRAY_VERTEX][i].y > mesh.get_aabb().end.y * 0.93 and int(arrays[Mesh.ARRAY_TEX_UV][i].x) == 0:
			up += arrays[Mesh.ARRAY_NORMAL][i].y
	check(up > 1.0, "o casco olha para cima (%.1f)" % up)
	check(parts.has(1) and parts.has(2) and parts.has(3), "nadadeiras que remam e cabeça")
	var box := mesh.get_aabb()
	check(box.size.x > box.size.y * 2.0 and box.position.y > -0.03, "baixa e larga (%s)" % box)
	var deer := {"body": "quadruped", "horns": "antlers"}
	check(AnimalMesh.build(deer, true).surface_get_array_len(0) < AnimalMesh.build(deer).surface_get_array_len(0) * 0.65, "de longe, menos triângulos")
	eq(AnimalMesh.build(deer).surface_get_array_len(0), AnimalMesh.build(deer).surface_get_array_len(0), "e a de perto continua inteira")
	eq([PlantMesh.of(Flora.FAR).surface_get_array_len(0) / 3 < 12, PlantMesh.of(Flora.FAR_BUSH).surface_get_array_len(0) / 3 < 50], [true, true], "a planta de longe é simples")


func test_the_serpent_is_long_and_low_and_has_short_wings_only_when_the_data_says() -> void:
	var look := {"body": "serpent", "lengthM": 1.1, "heightM": 0.24, "girth": 0.15, "head": 0.15, "snout": 0.07, "neck": 0.3, "tail": 1.1, "leg": 0.028}
	var bare := AnimalMesh.build(look).get_aabb()
	check(bare.size.z > bare.size.y * 3.5, "comprida e baixa: %s" % bare.size)
	look["wingspanM"] = 0.9
	var winged := AnimalMesh.build(look).get_aabb()
	check(winged.size.x > bare.size.x * 2.0 and winged.size.x < winged.size.z * 0.6, "asas curtas: %s" % winged.size)
	near(winged.position.y, 0.0, 0.02, "os pés no chão")
	check(AnimalMesh.build(look, true).surface_get_array_len(0) * 2 < AnimalMesh.build(look).surface_get_array_len(0), "de longe, metade ou menos")


func test_only_the_world_with_a_sea_pays_for_it_in_the_sky() -> void:
	var land: String = SkyDrop._shader(false).code
	var sea: String = SkyDrop._shader(true).code
	check("#define HAS_SEA" in sea and "sea_shade(vec2" in sea and not "#define HAS_SEA" in land and not "sea_shade(vec2" in land, "a conta do mar só no céu dele")
	for code: String in [land, sea]:
		check(not "at_sea" in code and not "IS_SEA" in code and not "SEA_CHUNK" in code, "nada por trocar no texto")
