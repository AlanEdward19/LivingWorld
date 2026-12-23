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

const HttpTransport := preload("res://Contract/http_transport.gd")
const CursorStream := preload("res://Contract/cursor_stream.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const MenuSteps := preload("res://Scenes/menu/menu_steps.gd")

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
		var at := Vector2i(40 + (i % 20) * 6, 60 + (i / 20) * 6)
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
		for file: String in [Village.BUNDLED, Backdrop.STILL]:
			check(file.trim_prefix("res://") in String(presets.get_value("preset.%d" % i, "include_filter", "")), "preset %d leva %s" % [i, file])


## #575: na abertura o título já tem a vila (a imagem parada dela), e a viva monta escondida, uma parte por quadro: nada prende a tela.
func test_first_village_is_mounted_in_parts_behind_the_still() -> void:
	FrameCost.unbounded_slices = false
	var backdrop := _backdrop()
	check(backdrop.still != null and backdrop.still.texture.get_height() >= 720, "o 1º quadro já mostra a vila")
	var angle: float = backdrop._pivot.rotation.y
	var built := 0
	var shown := 0
	for _i in 600:
		await tree.process_frame
		if backdrop._next != null:
			check(backdrop._next._built - built <= 1, "uma parte por quadro, não %d" % (backdrop._next._built - built))
			check(not backdrop._next.visible, "montada escondida")
			built = backdrop._next._built
		elif backdrop.stage != null and backdrop.still != null and backdrop.still.modulate.a >= 1.0:
			var parts := [backdrop.stage.terrain, backdrop.stage.ground, backdrop.stage.buildings].filter(func(n): return n.visible).size()
			check(parts - shown <= 1, "e mostrada uma por quadro")
			shown = parts
			eq(backdrop._pivot.rotation.y, angle, "a câmera espera no ângulo da imagem parada")
		if backdrop.stage != null and backdrop.still == null:
			break
	check(built >= 5 and shown >= 2, "passou pelas partes (%d, %d)" % [built, shown])
	check(backdrop.still == null and backdrop.stage.settled(), "a viva tomou o lugar da parada")
	FrameCost.unbounded_slices = true
	backdrop.free()


## Pedidos no meio da troca (ida e volta à planta em menos de um véu) nunca põem à vista um lugar pela metade nem deixam o véu fechado.
func test_changing_mind_mid_veil_never_shows_half_a_place() -> void:
	FrameCost.unbounded_slices = false
	var backdrop := _backdrop()
	await wait_until(func() -> bool: return backdrop.stage != null and backdrop.still == null, 600)
	var last = backdrop.stage
	backdrop.show_map(_plan())
	await wait_until(func() -> bool: return backdrop.veil.modulate.a > 0.0, 600)
	backdrop.show_home() # no meio do véu
	eq(backdrop._next, null, "a planta que ainda não entrou é largada")
	backdrop.show_map(_plan())
	for _i in 600:
		await tree.process_frame
		if not is_same(backdrop.stage, last):
			last = backdrop.stage
			check(last.settled(), "o lugar que entra está inteiro")
			check(backdrop.veil.modulate.a >= 1.0, "e entra atrás do véu fechado")
		if backdrop.showing == "map" and backdrop.veil.modulate.a <= 0.0:
			break
	eq(backdrop.showing, "map", "o último pedido vale")
	eq(backdrop.veil.modulate.a, 0.0, "e o véu abre")
	FrameCost.unbounded_slices = true
	backdrop.free()


func test_plan_is_read_off_the_frame() -> void:
	FrameCost.unbounded_slices = false
	var backdrop := _backdrop()
	backdrop.show_map(_plan())
	check(backdrop._jobs.has("map") and backdrop._next == null, "a planta é lida numa tarefa, não no clique")
	check(await wait_until(func() -> bool: return backdrop.showing == "map", 600), "e entra quando fica pronta")
	FrameCost.unbounded_slices = true
	backdrop.free()


## Sair do título (Continuar logo ao abrir) não espera a leitura que estava em andamento.
func test_leaving_does_not_wait_for_a_read() -> void:
	FrameCost.unbounded_slices = false
	var backdrop := _backdrop()
	backdrop._work("world", func(_stop: Array) -> Dictionary:
		OS.delay_msec(900)
		return {})
	await tree.process_frame
	var started := Time.get_ticks_msec()
	backdrop.free()
	var spent := Time.get_ticks_msec() - started
	check(spent < 450, "saiu em %d ms com uma leitura de 900 ms em andamento" % spent)
	FrameCost.unbounded_slices = true
	await tree.create_timer(1.0).timeout


func test_failed_entry_comes_back_to_the_village() -> void:
	FrameCost.unbounded_slices = false
	var backdrop := _backdrop()
	await tree.process_frame
	backdrop.cancel_all() # o jogador escolheu um mundo antes de a vila entrar, e a entrada falhou
	backdrop.show_home()
	check(await wait_until(func() -> bool: return backdrop.showing == "title", 600), "o fundo monta de novo")
	FrameCost.unbounded_slices = true
	backdrop.free()


func test_dropped_request_answers_at_once() -> void:
	var server := TCPServer.new() # aceita e nunca responde
	eq(server.listen(0, "127.0.0.1"), OK, "porta de teste")
	var transport := HttpTransport.new()
	transport.base_url = "http://127.0.0.1:%d" % server.get_local_port()
	transport.loose_paths = MainMenu.PLACE_PATHS
	tree.root.add_child(transport)
	var got: Array = []
	var ask := func(path: String) -> void: got.append([path, (await transport.request("GET", path)).status])
	ask.call("/world/trees")
	ask.call("/visual/subscribe?scope=City&refId=a")
	await tree.create_timer(0.2).timeout
	eq(got, [], "ainda esperando o servidor")
	var started := Time.get_ticks_msec()
	transport.drop_loose()
	check(Time.get_ticks_msec() - started < 300, "não espera a rede")
	eq(got.map(func(g): return g[1]), [0, 0], "os dois voltam com status 0")
	check(not transport._is_loose("/world/trees"), "o jogo pede o mesmo caminho em thread, como sempre")
	transport.free()
	server.stop()


func _continue_menu(world_id: String) -> Array:
	var transport = MenuTest.new()._transport(true, [MenuTest.world_item(world_id, "Aldeia")])
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": _world()})
	transport.on("GET /visual/subscribe?scope=City", {"status": 200, "body": Obs.city()})
	transport.on("GET /world/trees", {"status": 200, "body": {"clear": []}})
	var test = MenuTest.new()
	test.tree = tree
	var menu = test._menu(transport)
	await menu.refresh_server()
	await wait_until(func() -> bool: return menu.backdrop.showing == "world", 60)
	return [menu, test, transport]


## O retrato que o título pediu serve ao jogo pelo Continuar: um download só.
func test_continue_does_not_download_the_world_twice() -> void:
	var made := await _continue_menu("a")
	var menu = made[0]
	menu._on_continue()
	var picture: Dictionary = menu.take_world_picture()
	check(not picture.is_empty(), "o Continuar leva o retrato")
	eq(menu.take_world_picture(), {}, "uma vez só")
	var stream := CursorStream.new(made[2], tree)
	stream.validate_shapes = false
	stream.adopt("World", "", picture)
	var got: Array = []
	stream.snapshot_received.connect(func(_a = null, _b = null, _c = null): got.append(true))
	await stream.subscribe("World")
	eq(made[2].calls.filter(func(c: String) -> bool: return c.begins_with("GET ") and "scope=World" in c).size(), 1, "um pedido do mundo, contando o jogo")
	eq(stream.state, "online", "e o jogo assina com ele")
	stream.close()
	made[1]._done(menu)


func test_another_world_does_not_get_the_picture() -> void:
	var made := await _continue_menu("a")
	made[0]._on_continue()
	made[0]._open_world_id = "b"
	eq(made[0].take_world_picture(), {}, "o retrato é do mundo a")
	made[1]._done(made[0])
	made = await _continue_menu("a")
	made[0]._enter_world() # Meus mundos: o mesmo mundo relido do disco não é mais o do retrato
	eq(made[0].take_world_picture(), {}, "só o Continuar o usa")
	made[1]._done(made[0])


## Nada do fundo fica para trás: nós, órfãos e memória iguais depois de abrir e sair do título várias vezes.
func test_leaving_the_title_gives_everything_back() -> void:
	var counts := func() -> Array: return [int(Performance.get_monitor(Performance.OBJECT_NODE_COUNT)), int(Performance.get_monitor(Performance.OBJECT_ORPHAN_NODE_COUNT)),
		int(Performance.get_monitor(Performance.OBJECT_RESOURCE_COUNT)), int(Performance.get_monitor(Performance.MEMORY_STATIC))]
	var visit := func() -> int:
		var backdrop := _backdrop()
		backdrop.show_map(_plan())
		var nodes := int(Performance.get_monitor(Performance.OBJECT_NODE_COUNT))
		FrameCost.unbounded_slices = false # e sai com um lugar pela metade, trocado por outro que também não terminou
		backdrop._show(backdrop._home, "title")
		await tree.process_frame
		backdrop._show(backdrop._home, "title")
		await tree.process_frame
		backdrop.free()
		FrameCost.unbounded_slices = true
		await tree.process_frame
		await tree.process_frame
		return nodes
	await visit.call() # o que o jogo guarda uma vez só (materiais e malhas partilhadas) nasce aqui
	var before: Array = counts.call()
	var during := 0
	for _i in 4:
		during = await visit.call()
	var after: Array = counts.call()
	check(during > before[0] + 30, "o fundo existia (%d nós contra %d)" % [during, before[0]])
	eq(after[0], before[0], "nós")
	eq(after[1], before[1], "nós órfãos")
	check(after[2] <= before[2] + 2, "recursos: %d contra %d" % [after[2], before[2]])
	check(after[3] - before[3] < 400000, "memória: %d bytes a mais em 4 visitas" % (after[3] - before[3]))


func test_screen_scale_returns_when_the_menu_leaves() -> void:
	tree.root.scaling_3d_scale = 0.75
	var backdrop := _backdrop()
	check(tree.root.scaling_3d_scale < 0.74, "o 3D do fundo sai menor")
	backdrop.free()
	eq(snappedf(tree.root.scaling_3d_scale, 0.001), 0.75, "a escolha do jogador volta")
	backdrop = _backdrop()
	tree.root.scaling_3d_scale = 0.5 # trocada nas Opções, com o título aberto
	backdrop.free()
	eq(snappedf(tree.root.scaling_3d_scale, 0.001), 0.5, "a troca feita no título fica")
	tree.root.scaling_3d_scale = 1.0


## Só o que se vê sai para a placa: nenhuma árvore de tamanho zero, e só os prédios e a copa perto da vila fazem sombra.
func test_woods_cost_only_what_is_seen() -> void:
	var backdrop := _backdrop()
	var terrain = backdrop.stage.terrain
	for woods: MultiMeshInstance3D in terrain.find_children("*", "MultiMeshInstance3D", true, false):
		if woods.name in ["Crowns", "Trunks", "Rocks"]:
			for i in woods.multimesh.instance_count:
				check(woods.multimesh.get_instance_transform(i).basis.y.length() > 0.01, "%s %d escondida ainda custa" % [woods.name, i])
	var casting: Array = terrain.find_children("*", "GeometryInstance3D", true, false).filter(func(n): return n.cast_shadow != GeometryInstance3D.SHADOW_CASTING_SETTING_OFF)
	eq(casting.map(func(n): return String(n.name)), ["CrownShade"], "só a copa perto projeta")
	check(backdrop.stage.buildings.find_children("*", "GPUParticles3D", true, false).all(func(n): return n.is_queued_for_deletion()), "sem partículas")
	backdrop.free()


class SlowNode extends Node:
	func _process(_delta: float) -> void:
		OS.delay_msec(250)


## A medida do menu é pelo relógio: o `delta` do motor para em 133 ms e dizia 7,5 FPS para qualquer coisa mais lenta que isso.
func test_menu_perf_sees_frames_slower_than_the_engine_delta() -> void:
	var slow := SlowNode.new()
	tree.root.add_child(slow)
	var line := await MenuSteps.perf(slow, 1.0)
	slow.free()
	var fps := float(line.get_slice("avg_fps=", 1).get_slice(" ", 0))
	check(fps > 1.0 and fps < 4.5, "quadros de 250 ms são 4 FPS, não 7,5: %s" % line)
