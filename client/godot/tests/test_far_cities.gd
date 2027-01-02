extends "res://tests/test_base.gd"
## #1600: as cidades vistas de longe: cada prédio no lugar, com a altura e as cores dele; some e volta quando o modelo completo entra e sai; só a cidade que mudou é refeita; a placa não a cobre.

const FarCities := preload("res://Scenes/render/far_cities.gd")
const Model := preload("res://Scenes/render/far_city_model.gd")
const CityRenderer := preload("res://Scenes/render/city_renderer.gd")
const WorldStore := preload("res://Store/world_store.gd")
const Urban := preload("res://Scenes/render/urban_front.gd")
const Country := preload("res://Scenes/render/country_front.gd")
const Tower := preload("res://Scenes/render/tower_front.gd")
const Grid := preload("res://Scenes/grid.gd")
const Cost := preload("res://Contract/frame_cost.gd")
const DAY := Basis(Vector3.RIGHT, Vector3(0, 0.8, -0.6), Vector3(0, 0.6, 0.8)) ## a câmera de cima, inclinada

var _layers: Array = []


func after() -> void:
	Tower.night(0.0)
	Cost.unbounded_slices = true
	for layer: Variant in _layers: # o executor já pode ter tirado a sobra
		if is_instance_valid(layer):
			layer.free()
	_layers.clear()


func _layer() -> Node3D:
	var far := FarCities.new()
	tree.root.add_child(far)
	_layers.append(far)
	return far


static func _house(id: int, x: int, y: int, floors := 1, more := {}) -> Dictionary:
	var row := {"id": id, "kind": 0, "x": x, "y": y, "floors": floors, "wall": 1, "plan": [[0, 0, 6, 5]], "door": [2, 4, 0, 1]}
	row.merge(more, true)
	return row


static func _city(id: String, version: String, houses: Array, lit: Array = [], more := {}) -> Dictionary:
	var city := {"id": id, "version": version, "lit": lit, "buildings": houses,
		"kinds": [{"type": 1, "function": "dwelling", "typeName": "Casa", "placeName": null, "name": null, "closed": false}]}
	city.merge(more, true)
	return city


static func _only(id: String, version: String, lit: Array = []) -> Dictionary:
	return {"id": id, "version": version, "lit": lit}


static func _bounds(far: Node3D, id: String) -> AABB:
	var out := AABB()
	for key: Vector2i in far.cities[id].chunks:
		var node: MeshInstance3D = far.cities[id].chunks[key].node
		var box: AABB = node.transform * node.mesh.get_aabb()
		out = box if out.size == Vector3.ZERO else out.merge(box)
	return out


## O tempo da troca, sem depender da pressa dos quadros.
static func _pass(far: Node3D) -> void:
	for _i in 5:
		far._process(0.1)


static func _state(far: Node3D, city: String, id: int) -> Color:
	return far.cities[city].states.get_pixel(far.cities[city].index[id], 0)


func test_a_never_visited_city_stands_in_its_place_with_its_height() -> void:
	var far := _layer()
	far.take({"night": false, "cities": [_city("a", "1", [_house(1, 100, 40, 3)])]})
	check(far.drawn("a") and not far.busy(), "a cidade entrou")
	var box := _bounds(far, "a")
	check(box.has_point(Vector3(103, 1, 42.5)), "no lugar dela: %s" % box)
	check(absf(box.get_center().x - 103.0) < 1.0 and absf(box.get_center().z - 42.5) < 1.0, "centrada na planta: %s" % box)
	check(box.size.y >= 3 * Grid.floor_height(), "três andares de altura: %s" % box.size.y)
	check(box.size.y < 6 * Grid.floor_height(), "e não mais que o telhado: %s" % box.size.y)


func test_the_simple_house_wears_the_colours_of_the_full_one() -> void:
	var raw := _city("a", "1", [_house(7, 0, 0)])
	var row: Dictionary = Model.read(raw).rows[0]
	var one := Model.dress(row)
	var renderer: GDScript = load("res://Scenes/render/building_renderer.gd")
	var form: Dictionary = load("res://Scenes/render/building_dress.gd").body_of(row.state)
	eq(one.wall, renderer.wall_color_of(form, 1, one.made.get("finish", ""), 7), "parede")


func test_known_says_what_is_drawn_and_only_the_changed_city_is_rebuilt() -> void:
	var far := _layer()
	far.take({"night": false, "cities": [_city("a", "1", [_house(1, 0, 0)]), _city("b", "1", [_house(2, 200, 0)])]})
	eq(far.known(), "a:1,b:1")
	var a: Node = far.cities["a"].root
	var b: Node = far.cities["b"].root
	far.take({"night": false, "cities": [_only("a", "1"), _city("b", "2", [_house(2, 200, 0, 4)])]})
	eq(far.known(), "a:1,b:2")
	check(far.cities["a"].root == a, "a que não mudou é a mesma")
	check(far.cities["b"].root != b and b.is_queued_for_deletion(), "a que mudou é outra, e a de antes sai")


func test_the_old_city_stays_until_the_new_one_is_ready() -> void:
	var far := _layer()
	far.take({"night": false, "cities": [_city("a", "1", [_house(1, 0, 0)])]})
	Cost.unbounded_slices = false
	far.take({"night": false, "cities": [_city("a", "2", [_house(1, 0, 0, 2)])]})
	check(far.busy() and far.drawn("a") and far.cities["a"].root.visible, "a de antes continua de pé")
	eq(far.known(), "a:2", "e a nova não é pedida outra vez")
	check(await wait_until(func() -> bool: return not far.busy()), "a nova fica pronta")
	eq(far.cities["a"].version, "2")
	check(far.cities["a"].root.visible, "e aparece")


func test_the_full_model_takes_the_place_and_gives_it_back() -> void:
	var far := _layer()
	far.take({"night": false, "cities": [_city("a", "1", [_house(1, 0, 0), _house(2, 12, 0)])]})
	far.building_shown(1)
	check(_state(far, "a", 1).r > 0.0, "não some de uma vez")
	_pass(far)
	eq(_state(far, "a", 1).r, 0.0, "desfaz-se")
	check(_state(far, "a", 2).r == 1.0, "o vizinho fica")
	check(not far.is_processing(), "parada, não roda por quadro")
	var chunk: Dictionary = far.cities["a"].chunks.values()[0]
	check(chunk.node.visible and chunk.node.material_override == far.cities["a"].skin, "o quadrado volta ao material barato")
	far.building_shown(2)
	_pass(far)
	check(not chunk.node.visible, "sem ninguém de pé, o quadrado não é desenhado")
	far.building_hidden(1)
	check(_state(far, "a", 1).r == 1.0 and chunk.node.visible, "de volta no mesmo quadro")


func test_a_rebuilt_city_keeps_hidden_what_is_already_full() -> void:
	var far := _layer()
	far.is_full = func(id: int) -> bool: return id == 1
	far.take({"night": false, "cities": [_city("a", "1", [_house(1, 0, 0), _house(2, 12, 0)])]})
	eq(_state(far, "a", 1).r, 0.0, "o completo na tela")
	eq(_state(far, "a", 2).r, 1.0, "o outro")


func test_lit_windows_follow_the_world_without_a_rebuild() -> void:
	var far := _layer()
	far.take({"night": true, "cities": [_city("a", "1", [_house(1, 0, 0), _house(2, 12, 0)], [1])]})
	eq([_state(far, "a", 1).g, _state(far, "a", 2).g], [1.0, 0.0])
	var root: Node = far.cities["a"].root
	far.take({"night": true, "cities": [_only("a", "1", [2])]})
	eq([_state(far, "a", 1).g, _state(far, "a", 2).g], [0.0, 1.0], "apagou uma, acendeu a outra")
	check(far.cities["a"].root == root, "na mesma malha")


func test_the_street_glows_only_at_night_and_only_from_afar() -> void:
	var far := _layer()
	far.take({"night": false, "cities": [_city("a", "1", [_house(1, 0, 0)])]})
	check(not far.cities["a"].glow.visible, "de dia, apagada")
	Tower.night(1.0)
	check(far.cities["a"].glow.visible, "de noite, acesa")
	far.building_shown(1)
	_pass(far)
	check(not far.cities["a"].glow.visible, "de perto, são os postes da rua")


func test_a_city_that_is_gone_leaves_and_another_world_starts_empty() -> void:
	var far := _layer()
	far.take({"night": false, "cities": [_city("a", "1", [_house(1, 0, 0)]), _city("b", "1", [_house(2, 200, 0)])]})
	far.take({"night": false, "cities": [_only("b", "1")]})
	check(not far.drawn("a") and far.drawn("b"), "a que sumiu do mundo sai")
	far.clear()
	eq(far.known(), "", "outro mundo")


func test_drawing_a_city_gives_back_the_streets_of_the_one_on_screen() -> void:
	var roads := Urban.roads
	var small := Country.small
	var mine := {Vector2i(3, 3): {"avenue": 1}}
	Urban.roads = mine
	Country.small = true
	var far := _layer()
	far.take({"night": false, "cities": [_city("a", "1", [_house(1, 0, 0, 20)])]})
	check(is_same(Urban.roads, mine) and Country.small, "as ruas e o porte de quem está na tela voltam")
	Urban.roads = roads
	Country.small = small


func test_repaint_redoes_the_city_and_keeps_its_lights() -> void:
	var far := _layer()
	far.take({"night": true, "cities": [_city("a", "1", [_house(1, 0, 0)])]})
	far.take({"night": true, "cities": [_only("a", "1", [1])]})
	var root: Node = far.cities["a"].root
	Cost.unbounded_slices = false
	far.repaint()
	check(await wait_until(func() -> bool: return not far.busy()), "refeita")
	check(far.cities["a"].root != root, "é outra")
	eq(_state(far, "a", 1).g, 1.0, "com a luz de agora")


func test_works_are_low_and_ruins_and_soot_are_dark() -> void:
	var tall := {}
	var clear := {}
	for named: Array in [["inteira", {}], ["obra", {"work": 3}], ["queda", {"damagePm": 1000}], ["fogo", {"burntPm": 1000}]]:
		var far := _layer()
		far.take({"night": false, "cities": [_city("a", "1", [_house(1, 0, 0, 4, named[1])])]})
		tall[named[0]] = _bounds(far, "a").size.y
		var sum := 0.0
		for color: Color in far.cities["a"].chunks.values()[0].node.mesh.surface_get_arrays(0)[Mesh.ARRAY_COLOR]:
			sum += color.get_luminance()
		clear[named[0]] = sum
	check(tall.obra < tall.inteira, "a obra ainda não chegou ao alto: %s" % tall)
	check(clear.queda < clear.inteira and clear.fogo < clear.queda, "a ferida escurece, e a queimada mais: %s" % clear)


func test_the_tower_steps_reach_the_top_without_gaps() -> void:
	for kind: String in ["", "press", "gazette", "corp", "hotel"]:
		for luck: float in [0.0, 0.3, 0.6, 0.95]:
			var height := 20 * Grid.floor_height()
			var steps := Tower.steps(kind, 20, luck, height, Vector2(12, 12))
			check(not steps.is_empty() and absf(float(steps[-1][1]) - height) < 0.01, "%s %.2f até o alto: %s" % [kind, luck, steps])
			for i in range(1, steps.size()):
				eq(steps[i][0], steps[i - 1][1], "%s %.2f sem vão" % [kind, luck])


func _map(ids: Array) -> Node3D:
	var cities := CityRenderer.new()
	tree.root.add_child(cities)
	_layers.append(cities)
	var store := WorldStore.new()
	store.kind = "World"
	for i in ids.size():
		store.cities[ids[i]] = {"id": ids[i], "name": "Cidade %s" % ids[i], "population": 40, "location": Vector2i(40 + i * 12, 40), "bounds": Rect2i(0, 0, 80, 80)}
	cities.rebuild(store)
	return cities


func test_the_plate_goes_above_the_skyline_and_the_yellow_sheet_leaves() -> void:
	var cities := _map(["a"])
	var root: Node3D = cities.nodes["a"]
	cities.set_zoom(400.0)
	cities._arrange(DAY, 400.0)
	var alone: float = root.get_node("CityLabel").pixel_size
	check(root.get_node("CityPlane").visible, "sem prédios, a chapa marca a cidade")
	cities.crown_of = func(_id: String, _view: Basis, _half: float) -> float: return 50.0
	cities._arrange(DAY, 400.0)
	var label: Label3D = root.get_node("CityLabel")
	var mark: Node3D = root.get_node("CityMark")
	var foot: Vector3 = mark.get_meta("foot")
	check(not root.get_node("CityPlane").visible, "a cidade já é o marco")
	check((mark.position - foot).dot(DAY.y) >= 50.0, "a casinha acima do prédio mais alto")
	check((label.position - mark.position).dot(DAY.y) > 0.0, "e a placa acima dela")
	check(label.pixel_size < alone, "menor que antes")


func test_plates_of_near_cities_do_not_cover_each_other_or_the_marks() -> void:
	var cities := _map(["a", "b", "c"])
	cities.crown_of = func(_id: String, _view: Basis, _half: float) -> float: return 10.0
	var size := 400.0
	cities._arrange(DAY, size)
	var font := ThemeDB.fallback_font
	var boxes: Array[Rect2] = []
	for id: String in cities.nodes:
		var label: Label3D = cities.nodes[id].get_node("CityLabel")
		var mark: Node3D = cities.nodes[id].get_node("CityMark")
		var wide := (label.font if label.font != null else font).get_multiline_string_size(label.text, HORIZONTAL_ALIGNMENT_CENTER, -1, label.font_size) * label.pixel_size
		boxes.append(Rect2(label.position.dot(DAY.x) - wide.x / 2.0, label.position.dot(DAY.y), wide.x, wide.y).grow(-0.01))
	for i in boxes.size():
		for j in range(i + 1, boxes.size()):
			check(not boxes[i].intersects(boxes[j]), "placas %d e %d: %s %s" % [i, j, boxes[i], boxes[j]])
