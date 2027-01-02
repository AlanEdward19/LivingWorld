extends "res://tests/test_base.gd"
## #1369: a cidade desenhada por dado: mapa em linhas, avenida, ponte, rodovia, plantações e a cara de cada prédio.

const Rows := preload("res://Store/map_rows.gd")
const Book := preload("res://Store/avenue_book.gd")
const Avenue := preload("res://Scenes/render/avenue_layer.gd")
const Highway := preload("res://Scenes/render/highway_layer.gd")
const Bridges := preload("res://Scenes/render/bridges.gd")
const Fields := preload("res://Scenes/render/field_layer.gd")
const Urban := preload("res://Scenes/render/urban_front.gd")
const Country := preload("res://Scenes/render/country_front.gd")
const Look := preload("res://Scenes/npc_look.gd")
const Grid := preload("res://Scenes/grid.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")


func after() -> void:
	Highway.covered = {}
	Urban.roads = {}
	Country.small = false
	Grid.spans = {}


func test_the_ground_comes_in_rows_of_letters() -> void:
	eq(Rows.cells(["2ab"]), {Vector2i(0, 0): 0, Vector2i(1, 0): 0, Vector2i(2, 0): 1})
	eq(Rows.wet(["a2b", "3a"]), {Vector2i(1, 0): true, Vector2i(2, 0): true})
	eq(Rows.cells([]), {})


func test_avenues_become_streets_and_come_back_after_the_work() -> void:
	var roads := {Vector2i(5, 2): {"cell": Vector2i(5, 2), "city": "c1", "work": {"kind": "x"}}}
	Book.lay(roads, [{"city": {"value": "c1"}, "x": 4, "y": 2, "rows": ["c2a", "2.a"]}])
	eq(roads[Vector2i(4, 2)].avenue, "c")
	eq(roads[Vector2i(5, 2)].avenue, "a")
	eq(roads[Vector2i(5, 2)].work, {"kind": "x"}, "a obra continua")
	eq(roads.has(Vector2i(4, 3)), false)
	eq(roads[Vector2i(6, 3)].city, "c1")
	check(Book.back(roads, Vector2i(5, 2)))
	eq(roads[Vector2i(5, 2)].work, {})
	Book.lay(roads, null)


func _cross() -> Dictionary:
	var cells := {}
	for x in 30:
		for w in 4:
			cells[Vector2i(x, 13 + w)] = "a"
			cells[Vector2i(13 + w, x)] = "a"
	return cells


func test_a_street_knows_its_way_and_the_next_corner() -> void:
	var plan: Dictionary = await Avenue.plan_of(_cross())
	eq(plan[Vector2i(14, 14)].wide, 0, "o cruzamento")
	eq(plan[Vector2i(12, 14)].down, false)
	eq(plan[Vector2i(12, 14)].side, 1)
	eq(plan[Vector2i(12, 14)].ahead, 1)
	eq(plan[Vector2i(17, 14)].behind, 1)
	eq(plan[Vector2i(14, 5)].down, true)
	eq(plan[Vector2i(14, 5)].wide, 4)


func test_a_street_over_a_river_is_a_bridge_and_beside_it_is_not() -> void:
	var roads := {}
	var rivers := {}
	for x in 40:
		for y in range(10, 14):
			roads[Vector2i(x, y)] = {"avenue": "a"}
	for x in range(18, 24):
		for y in 30:
			if y < 10 or y > 13:
				rivers[Vector2i(x, y)] = true
	var found := Bridges.find(roads, rivers)
	eq(found.size(), 1)
	eq([found[0].axis, found[0].wet_from, found[0].wet_to, found[0].low, found[0].high], [0, 18, 24, 10, 14])
	eq(Bridges.find(roads, {}).size(), 0)


func test_water_is_added_under_the_bridge_without_mutating_the_input_or_replacing_river_metadata() -> void:
	var first := Vector2i(1, 1)
	var added := Vector2i(1, 2)
	var original := {first: {"depth": 2}}
	var grid := Bridges.water_of(original, {first: true, added: true})
	eq(grid[first], original[first], "o rio que já existia preserva seu dado")
	check(grid.has(added) and not original.has(added), "a água nova existe só na malha")
	check(is_same(original, Bridges.water_of(original, {})), "sem ponte, o fio de desenho pode reaproveitar os dados")


const WAY := {"name": "Rodovia", "width": 10, "from": 4, "path": [[0, 20], [60, 20], [90, 35], [140, 35]], "signs": [{"at": 30, "kind": "guide", "text": ["Prumo  2 km"], "arrow": "right"},
	{"at": 40, "kind": "gantry", "toward": "start", "text": ["Centro"], "arrow": "ahead"}, {"at": 50, "kind": "speed"}, {"at": 55, "kind": "warning", "arrow": "curve-left"}, {"at": 70, "kind": "billboard", "text": ["FEIRA"]}]}


func test_a_highway_with_a_bad_path_is_left_out() -> void:
	eq(Highway.parse(null), [])
	eq(Highway.parse({"highways": [{"path": [[1, 2]]}, {"path": [[1, 2], "x"]}, 3, WAY]}).size(), 1)


func test_the_highway_line_goes_in_even_steps_and_turns_smoothly() -> void:
	var line := Highway.trace(Highway.parse({"highways": [WAY]})[0].points)
	eq(line[0][0], Vector2(0, 20))
	eq(line[-1][0], Vector2(140, 35))
	for i in range(1, line.size()):
		check(line[i][0].distance_to(line[i - 1][0]) <= 1.001, "passo %d" % i)
		check(absf(line[i][1].angle_to(line[i - 1][1])) < 0.12, "quina em %d" % i)
	near_zero(line[20][3])
	check(line[60][3] > 0.004, "a curva para baixo tem sinal")


func near_zero(value: float) -> void:
	check(absf(value) < 0.0001, "%f" % value)


func test_the_highway_opens_from_the_narrow_street() -> void:
	var way: Dictionary = Highway.parse({"highways": [WAY]})[0]
	eq(Highway.half_of(way, 0.0, 140.0), 2.0)
	eq(Highway.half_of(way, 70.0, 140.0), 5.0)
	eq(Highway.half_of(way, 140.0, 140.0), 5.0)


func test_the_highway_is_drawn_with_its_signs_and_the_avenue_lets_it_pass() -> void:
	var layer = Highway.new()
	layer.set_process(false)
	tree.root.add_child(layer)
	layer.ways = Highway.parse({"highways": [WAY]})
	Highway.cover(layer.ways)
	check(Highway.covered.has(Vector2i(30, 20)))
	check(not Highway.covered.has(Vector2i(30, 27)))
	layer.draw({}, {})
	eq(layer.find_children("Sign*", "Node3D", false, false).size(), 5)
	check(layer.find_children("Highway*", "MeshInstance3D", false, false).size() >= 2)
	check(layer.get_node_or_null("Poles") != null)
	var avenue = Avenue.new()
	avenue.set_process(false)
	tree.root.add_child(avenue)
	var roads := {}
	for x in range(20, 40):
		roads[Vector2i(x, 20)] = {"avenue": "a"}
		roads[Vector2i(x, 40)] = {"avenue": "a"}
	avenue.rebuild(roads, {})
	check(not avenue.kinds.has(Vector2i(30, 20)), "a fita já desenha esta")
	check(avenue.kinds.has(Vector2i(30, 40)))
	layer.free()
	avenue.free()


## #1505: a ponte que nasce enquanto a rua nova é montada aos poucos: a rua montada sem ela não entra.
func test_a_street_built_before_a_bridge_is_thrown_away() -> void:
	var before: Dictionary = Grid.spans
	var avenue = Avenue.new()
	avenue.set_process(false)
	tree.root.add_child(avenue)
	avenue._highway = Highway
	avenue._highways = Highway.version
	avenue._spans = Grid.spans.size()
	var kinds: Dictionary = avenue.kinds
	var roads := {}
	for x in range(20, 320):
		for y in range(40, 46):
			roads[Vector2i(x, y)] = {"avenue": "a"}
	avenue._renew(roads, {}, {})
	check(avenue._busy, "ainda monta")
	Grid.spans = before.duplicate()
	Grid.spans[Vector2i(25, 40)] = [0, 24.0, 28.0, 1.0]
	while avenue._busy:
		await tree.process_frame
	check(is_same(avenue.kinds, kinds), "a rua velha não entra")
	Grid.spans = before
	avenue._renew(roads, {}, {})
	while avenue._busy:
		await tree.process_frame
	check(avenue.kinds.has(Vector2i(25, 40)), "sem mudança no meio, entra")
	avenue.free()


func test_fields_keep_to_their_soil() -> void:
	var plots := Fields.parse({"fields": [{"crop": "corn", "x": 2, "y": 3, "width": 12, "depth": 6, "soil": 2}, {"crop": "pedra"}, 5]})
	eq(plots.size(), 1)
	eq(plots[0].rect, Rect2i(2, 3, 12, 6))
	var layer = Fields.new()
	layer.set_process(false)
	tree.root.add_child(layer)
	layer.sow(plots)
	for piece in layer._todo:
		layer.grow(piece, func(cell: Vector2i, _soil: int) -> bool: return cell.x < 8)
	check(layer.get_child_count() > 0)
	for node in layer.get_children():
		for i in node.multimesh.instance_count:
			check(node.position.x + node.multimesh.get_instance_transform(i).origin.x < 9.5 * Grid.CELL or node.multimesh.instance_count == 0, "fora da terra")
	layer.free()


func _house(type: int, floors: int, cells: int, at := Vector2i(10, 10)) -> Dictionary:
	var ground: Array = []
	for i in cells:
		ground.append({"cell": Vector2i(i % 10, i / 10)})
	return {"id": 7, "type": type, "floors": floors, "cell": at, "footprint": ground, "walls": [1]}


func test_the_name_gives_each_building_its_look() -> void:
	var before = Look.era
	Look.era = "modern"
	eq(Country.look(_house(3, 1, 20), "Celeiro"), {}, "sem avenida nada muda")
	for x in range(-10, 40):
		Urban.roads[Vector2i(x, 13)] = {"avenue": "c"}
	Country.learn({7: _house(3, 2, 20)})
	eq(Country.look(_house(3, 1, 20), "Celeiro da fazenda").kind, "barn")
	eq(Country.look(_house(-1, 1, 20), "").kind, "cottage")
	eq(Country.look(_house(-1, 2, 95), "").kind, "farmhouse")
	eq(Country.look(_house(9, 2, 20), "Ferragens").kind, "store")
	Country.learn({7: _house(3, 30, 20)})
	eq(Country.look(_house(9, 2, 20), "Ferragens"), {}, "na cidade grande a loja é outra")
	eq(Country.look(_house(3, 1, 20), "Celeiro").kind, "barn", "e o celeiro é celeiro em todo lugar")
	eq(Urban.look(_house(9, 2, 20), "Coisa sem nome").get("kind", ""), "block")
	eq(Urban.look(_house(9, 2, 20, Vector2i(10, 100)), "Coisa sem nome"), {}, "longe da avenida")
	Look.era = before


func test_every_country_model_is_made() -> void:
	for kind in Country.MODELS:
		if kind not in ["tractor", "pickup", "fence", "corn"]:
			check(Country.mesh_of(kind) != null and Country.mesh_of(kind).get_surface_count() > 0, kind)


## #1505: refeita aos poucos, num par fora da cena, a rua sai igual à feita de uma vez; e a de antes fica na tela até lá.
func test_the_avenue_is_remade_in_slices_and_comes_out_the_same() -> void:
	var roads := {}
	for x in range(0, 120):
		for y in range(0, 7):
			roads[Vector2i(x, 20 + y)] = {"avenue": "a" if y in [1, 2, 3, 4, 5] else "c"}
	var whole = Avenue.new()
	whole.set_process(false)
	tree.root.add_child(whole)
	whole.rebuild(roads, {})
	var sliced = Avenue.new()
	sliced.set_process(false)
	tree.root.add_child(sliced)
	sliced.rebuild({Vector2i(3, 3): {"avenue": "a"}}, {})
	sliced._renew(roads, {}, {})
	check(sliced._busy and sliced.kinds.has(Vector2i(3, 3)), "a de antes segue de pé")
	for i in 400:
		if not sliced._busy:
			break
		await tree.process_frame
	await tree.process_frame # as peças de antes saem no fim do quadro
	eq(sliced.kinds, whole.kinds)
	eq(sliced.plan, whole.plan)
	eq(sliced.get_children().map(func(n: Node) -> String: return String(n.name).rstrip("0123456789")), whole.get_children().map(func(n: Node) -> String: return String(n.name).rstrip("0123456789")))
	whole.free()
	sliced.free()


func test_no_sidewalk_tree_where_the_rails_ask_for_none() -> void:
	var roads := {}
	for x in range(0, 120):
		for y in range(0, 7):
			roads[Vector2i(x, 20 + y)] = {"avenue": "a" if y in [1, 2, 3, 4, 5] else "c"}
	var avenue = Avenue.new()
	avenue.set_process(false)
	tree.root.add_child(avenue)
	avenue.rebuild(roads, {})
	check(not avenue.find_children("Crowns*", "MultiMeshInstance3D", false, false).is_empty())
	avenue.queue_free()
	avenue = Avenue.new()
	avenue.set_process(false)
	tree.root.add_child(avenue)
	for cell in roads:
		Avenue.bare[cell] = true
	avenue.rebuild(roads, {})
	check(avenue.find_children("Crowns*", "MultiMeshInstance3D", false, false).is_empty())
	Avenue.bare = {}
	avenue.free()


func test_the_highway_is_redrawn_only_when_a_new_street_meets_it() -> void:
	var layer = Highway.new()
	layer.ways = Highway.parse({"highways": [WAY]})
	Highway.cover(layer.ways)
	check(not layer.meet({}))
	var roads := {}
	for cell: Vector2i in Highway.covered:
		for dir in [Vector2i.UP, Vector2i.DOWN]:
			if not Highway.covered.has(cell + dir):
				roads[cell + dir] = {"avenue": "a"}
				roads[cell + dir * 2] = {"avenue": "a"}
	check(layer.meet(roads), "a rua que chega abre a beira")
	check(not layer.meet(roads))
	check(not layer.meet({}), "a vista que passa a trazer só uma cidade não fecha a que já se viu")
	layer.free()


class Town extends Node3D:
	class Store extends RefCounted:
		var terrain := {}
		var rivers := {}
		var climate := {}
		var roads := {}
	class Ground extends RefCounted:
		var drawn_roads := {}
	var store := Store.new()
	var ground := Ground.new()
	var homes := {}
	func _house_cells() -> Dictionary:
		return homes


## #1505: quem constrói sobre o talhão tira as plantas dali, sem o campo nascer inteiro de novo.
func test_a_house_or_a_street_over_a_field_clears_its_plants() -> void:
	var town := Town.new()
	for x in 60:
		for y in 30:
			town.store.terrain[Vector2i(x, y)] = 2
	var layer = Fields.new()
	layer.view = town
	layer.sow(Fields.parse({"fields": [{"crop": "corn", "x": 0, "y": 0, "width": 48, "depth": 24, "soil": 2}]}))
	while not layer._todo.is_empty():
		layer._process(0.0)
	eq(layer._grown.size(), 2)
	var left: Array = layer._grown.filter(func(g): return g[0][1].position.x == 0)[0]
	var right: Array = layer._grown.filter(func(g): return g[0][1].position.x == 24)[0]
	eq(left[1].size(), 576)
	town.homes = {Vector2i(5, 5): 1, Vector2i(6, 5): 1}
	town.ground.drawn_roads = {Vector2i(5, 9): {}}
	layer._looked_ms = -99999
	for i in 50:
		layer._process(0.0)
	var after: Array = layer._grown.filter(func(g): return g[0][1].position.x == 0)[0]
	eq(after[1].size(), 573, "duas células de casa e uma de rua")
	check(left[2].all(func(node): return node.is_queued_for_deletion()), "as plantas de antes saem")
	check(not right[2].any(func(node): return node.is_queued_for_deletion()), "o pedaço em que ninguém construiu fica")
	layer.free()
	town.free()


## #1505: entre contar as células e pôr a primeira fita no chão a rodovia ainda não está pronta.
func test_the_highway_is_not_ready_before_its_first_ribbon() -> void:
	var before: bool = FrameCost.unbounded_slices
	FrameCost.unbounded_slices = false
	var layer = Highway.new()
	layer.ways = Highway.parse({"highways": [WAY]})
	check(layer.drawing(), "ainda sem fita")
	layer._drawn = true
	check(not layer.drawing())
	layer.free()
	FrameCost.unbounded_slices = before


func test_eating_at_the_counter_shows_its_price() -> void:
	var entries: Array = preload("res://Scenes/player_hud.gd").menu_entries([{"kind": "eatery", "id": 7, "label": "Café", "verbs": ["eat"], "resources": [], "uses": [{"id": "eat", "name": "Comer aqui (12 moedas)"}]}])
	eq(entries.map(func(e): return [e.text, e.verb, e.id]), [["Comer aqui (12 moedas)", "eat", 7]])
