extends "res://tests/test_base.gd"
## #575: o fundo do título é um lugar do jogo desenhado com os renderizadores do jogo (nunca primitivos soltos): a vila que vem com o
## jogo, a do mundo do Continuar ou a planta do Novo mundo. O título aparece antes da vila; o custo não cresce com o mundo.

const Backdrop := preload("res://Scenes/menu/menu_backdrop.gd")
const Village := preload("res://Scenes/menu/menu_village.gd")
const MainMenu := preload("res://Scenes/main_menu.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const Grid := preload("res://Scenes/grid.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Obs := preload("res://tests/observable_fixtures.gd")
const MenuTest := preload("res://tests/test_main_menu.gd")
const TerrainRenderer := preload("res://Scenes/render/terrain_renderer.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")

const PLAN := {"width": 40, "height": 40, "settlements": [{"name": "vila", "x": 20, "y": 20}],
	"workplaces": [{"locationTypeId": 1, "x": 22, "y": 22, "footprint": [{"x": 22, "y": 22}, {"x": 23, "y": 22}, {"x": 22, "y": 23}, {"x": 23, "y": 23}]}]}


func _backdrop() -> Node3D:
	var made := Backdrop.new()
	tree.root.add_child(made)
	return made


static func _plan() -> Dictionary:
	var body := PLAN.duplicate(true)
	body["cells"] = []
	for y in 40:
		for x in 40:
			body.cells.append({"x": x, "y": y, "terrain": 1, "hasWater": y == 3, "altitude": 0})
	return body


static func _world() -> Dictionary:
	var env := Obs.world_with_density()
	var cells: Array = []
	for i in 64:
		cells.append({"key": {"x": i % 8, "y": i / 8}, "value": {"id": 1}})
	env.payload.layers["Terrain"] = {"isModeled": true, "payload": cells}
	return env


func test_first_place_is_a_real_village_in_the_games_art() -> void:
	var backdrop := _backdrop()
	eq(backdrop.showing, "title", "abre na vila que vem com o jogo")
	check(backdrop.stage.terrain is TerrainRenderer and backdrop.stage.buildings is BuildingRenderer, "os renderizadores do jogo")
	check(backdrop.stage.place.buildings.size() >= 15, "uma vila, não uma ilha com blocos: %d prédios" % backdrop.stage.place.buildings.size())
	check(backdrop.stage.settled(), "tudo montado de uma vez: nenhuma casa brota depois")
	eq(backdrop.stage.buildings.batches.batched_count(), backdrop.stage.place.buildings.size(), "todos os prédios desenhados")
	var trees := 0
	for node in backdrop.stage.terrain.find_children("Crowns", "MultiMeshInstance3D", true, false):
		trees += node.multimesh.instance_count
	check(trees > 100, "a mata em volta: %d árvores" % trees)
	check(backdrop.day.hour > 12.0 and backdrop.day.hour < backdrop.day.sunset, "luz de fim de tarde")
	eq(backdrop.day.environment.fog_light_color, backdrop.day.environment.background_color, "a borda some no céu, sem linha")
	backdrop.free()


func test_title_shows_before_the_village_is_built() -> void:
	FrameCost.unbounded_slices = false
	var backdrop := _backdrop()
	eq(backdrop.stage, null, "o 1º quadro do título não espera a vila")
	if not await wait_until(func() -> bool: return backdrop.stage != null, 30):
		check(false, "a vila entra logo depois")
		return
	check(backdrop.stage.settled(), "e entra inteira")
	FrameCost.unbounded_slices = true
	backdrop.free()


## Quem sai do menu no 1º quadro não deixa nada acordando num fundo que já não existe (erro de script derruba o teste).
func test_leaving_at_once_is_clean() -> void:
	FrameCost.unbounded_slices = false
	var backdrop := _backdrop()
	await tree.process_frame
	backdrop.free()
	for _i in 3:
		await tree.process_frame
	FrameCost.unbounded_slices = true
	check(not is_instance_valid(backdrop), "o fundo saiu")


func test_plan_and_back_to_the_title() -> void:
	var backdrop := _backdrop()
	var home = backdrop.stage
	backdrop.show_home()
	eq(backdrop.stage, home, "já no título: nada se refaz")
	backdrop.show_map(_plan())
	eq(backdrop.showing, "map", "a planta do Novo mundo")
	eq(backdrop.map_size, Vector2i(40, 40), "o mapa da prévia")
	check(backdrop.stage.place.rivers.has(Vector2i(20, 3)), "com o rio dela")
	var kinds: Array = backdrop.stage.place.building_states.values().map(func(s): return s.function)
	check("workplace" in kinds and kinds.count("dwelling") >= 3, "o local de trabalho no lugar e casas em volta: %s" % [kinds])
	backdrop.show_home()
	eq(backdrop.showing, "title", "de volta ao título")
	backdrop.free()


func test_continue_world_becomes_the_background() -> void:
	var transport = MenuTest.new()._transport(true, [MenuTest.world_item("a", "Aldeia")])
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": _world()})
	transport.on("GET /visual/subscribe?scope=City", {"status": 200, "body": Obs.city()})
	transport.on("GET /world/trees", {"status": 200, "body": {"clear": []}})
	var test = MenuTest.new()
	test.tree = tree
	var menu = test._menu(transport)
	await menu.refresh_server()
	check(await wait_until(func() -> bool: return menu.backdrop.showing == "world", 60), "o mundo do Continuar vira o fundo")
	eq(menu.backdrop.stage.place.buildings.size(), Obs.city().payload.buildings.size(), "com os prédios dele")
	check(transport.calls.filter(func(c: String) -> bool: return "/visual/subscribe" in c).all(func(c: String) -> bool: return "mode=Spectator" in c),
		"só lê: não registra observador no mundo")
	menu.show_new_world()
	menu.backdrop.show_map(_plan())
	menu.show_title()
	eq(menu.backdrop.showing, "world", "voltar da planta mostra o mundo dele de novo")
	var before: int = transport.calls.size()
	await menu._show_continue_place()
	eq(transport.calls.size(), before, "o mesmo mundo não é pedido de novo")
	test._done(menu)


func test_late_world_does_not_cover_the_plan() -> void:
	FrameCost.unbounded_slices = false
	var backdrop := _backdrop()
	await wait_until(func() -> bool: return backdrop.stage != null, 30)
	backdrop.show_map(_plan()) # ainda monta quando o retrato do mundo chega
	check(await backdrop.show_world(_world(), Obs.city(), {}, {}, false), "o retrato serviu")
	check(await wait_until(func() -> bool: return backdrop.showing != "title", 600), "a troca aconteceu")
	eq(backdrop.showing, "map", "a planta pedida fica")
	backdrop.show_home()
	check(await wait_until(func() -> bool: return backdrop.showing == "world", 600), "e o título volta no mundo do Continuar")
	FrameCost.unbounded_slices = true
	backdrop.free()


func test_bad_picture_keeps_the_background() -> void:
	var backdrop := _backdrop()
	var home = backdrop.stage
	check(not await backdrop.show_world({}, {}, {}, {}), "sem retrato")
	var broken := Obs.city()
	broken.payload["buildings"] = [{"id": 1}]
	check(not await backdrop.show_world(_world(), broken, {}, {}), "fora do contrato")
	var empty := Obs.city()
	empty.payload["buildings"] = []
	check(not await backdrop.show_world(_world(), empty, {}, {}), "cidade sem prédio")
	eq(backdrop.stage, home, "fica o fundo que estava")
	backdrop.show_map({})
	eq(backdrop.stage, home, "planta vazia também não apaga nada")
	backdrop.free()


func test_largest_city_is_the_one_shown() -> void:
	var world := {"payload": {"cities": [{"id": {"value": "a"}, "population": 3}, {"id": {"value": "b"}, "population": 90}, {"id": {"value": "c"}, "population": 7}]}}
	eq(MainMenu.largest_city(world), "b", "a cidade com mais gente")
	eq(MainMenu.largest_city({"payload": {"cities": []}}), "", "mundo sem cidade")
	eq(MainMenu.largest_city(null), "", "sem resposta")


## A metrópole custa o mesmo que a vila: janela fixa de terreno e um máximo de prédios.
func test_cost_does_not_grow_with_the_world() -> void:
	var body := {"cells": [], "settlements": [{"name": "m", "x": 100, "y": 100}], "workplaces": []}
	for y in 200:
		for x in 200:
			body.cells.append({"x": x, "y": y, "terrain": 1})
	for i in 200:
		var at := Vector2i(10 + (i % 20) * 9, 10 + (i / 20) * 9)
		body.workplaces.append({"locationTypeId": 1, "x": at.x, "y": at.y, "footprint": [{"x": at.x, "y": at.y}]})
	var place := Village.from_preview(body)
	eq(place.buildings.size(), Village.MAX_BUILDINGS, "um máximo de prédios")
	eq(place.terrain.size(), (Village.HALF * 2 + 1) * (Village.HALF * 2 + 1), "uma janela fixa de terreno")
	eq(place.reach, Village.REACH.y, "a câmera não se afasta sem fim")


## Nenhuma árvore do motor (até 25 m) entra entre a câmera e a vila, em nenhum ponto da volta.
func test_no_tree_covers_the_village() -> void:
	var backdrop := _backdrop()
	var place: Dictionary = backdrop.stage.place
	var cleared := {}
	for zone in backdrop.stage.terrain.clear_zones:
		for y in int(zone.h):
			for x in int(zone.w):
				cleared[Vector2i(int(zone.x) + x, int(zone.y) + y)] = true
	var eye: Vector3 = Village.eye(place.reach)
	var tall := 0
	for cell: Vector2i in place.terrain:
		if Scenery.cell_hash(cell) >= Scenery.TREE_CHANCE:
			continue
		var away: float = (Vector2(cell) - place.focus).length()
		tall += 1 if Village.tree_top(cell) > 8.0 else 0
		if away < eye.z - 1.0 and not cleared.has(cell):
			check(Village.tree_top(cell) <= eye.y * maxf(away - place.reach * 0.5, 0.0) / (eye.z - place.reach * 0.5) + 0.6,
				"árvore de %.1f a %.0f células do centro corta a vista" % [Village.tree_top(cell), away])
	check(tall > 100, "as medidas do motor valem no fundo (árvore alta): %d" % tall)
	backdrop.free()


func test_scale_returns_when_the_menu_leaves() -> void:
	var before: Array = [Grid.cell_meters, Grid.floor_meters, Grid.trees]
	var backdrop := _backdrop()
	check(not Grid.trees.is_empty(), "o fundo usa as árvores do motor")
	backdrop.free()
	eq([Grid.cell_meters, Grid.floor_meters, Grid.trees], before, "as medidas de antes voltam")
	backdrop = _backdrop()
	var game := {"cellMeters": 2.0, "trees": {"oldYears": 99}}
	Grid.use_scale(game) # o mundo aberto já trocou as medidas quando o menu sai
	backdrop.free()
	eq(Grid.trees, game.trees, "as do mundo aberto ficam")
	Grid.use_scale({"cellMeters": before[0], "floorMeters": before[1], "trees": before[2]})


## O jogo exportado só leva recursos e o que o filtro nomeia: sem isto, o fundo do título do jogo instalado seria um céu vazio.
func test_exported_game_carries_the_village() -> void:
	var presets := ConfigFile.new()
	eq(presets.load("res://export_presets.cfg"), OK, "lê os presets")
	for i in 3:
		check(Village.BUNDLED.trim_prefix("res://") in String(presets.get_value("preset.%d" % i, "include_filter", "")), "preset %d leva a vila" % i)
