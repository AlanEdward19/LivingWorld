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

const Stage := preload("res://Scenes/menu/menu_stage.gd")
const People := preload("res://Scenes/menu/menu_people.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const OptionsScreen := preload("res://Scenes/menu/options_screen.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")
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
	for kind in ["Firs", "Leaves", "FarLeaves"]:
		for node in backdrop.stage.terrain.find_children(kind, "MultiMeshInstance3D", true, false):
			trees += node.multimesh.instance_count
	check(trees > 100, "a mata em volta: %d árvores" % trees)
	check(backdrop.day.hour > 12.0 and backdrop.day.hour < backdrop.day.sunset, "luz de fim de tarde")
	backdrop.free()


func test_the_sunset_stays_when_a_light_option_changes() -> void:
	const Levels := preload("res://Scenes/render/visual_levels.gd")
	Levels.restore({})
	var backdrop := _backdrop()
	var env: Environment = backdrop.day.environment
	var look := func() -> Array: return [backdrop.day.sun.light_color, backdrop.day.sun.light_energy, backdrop.day.sun.rotation, env.background_color, env.ambient_light_color, env.tonemap_exposure]
	var before: Array = look.call()
	for key: String in ["grade", "sky_light"]:
		Levels.put(key, 0)
		eq(look.call(), before, "%s desligado no título: o pôr do sol fica" % key)
		Levels.put(key, 1)
		eq(look.call(), before, "%s religado também" % key)
	backdrop.free()
	Levels.restore({})


## O que o dono pediu do título: fim de tarde com o sol na vista, lume nas janelas, fumaça nas chaminés, gente na rua e um primeiro plano.
func test_the_title_is_a_living_evening() -> void:
	var backdrop := _backdrop()
	var stage = backdrop.stage
	var frame := Plane(-backdrop.camera.global_basis.z, backdrop.camera.global_position)
	var sun: Vector3 = backdrop.day.sun.global_basis.z.normalized()
	var ahead: float = rad_to_deg(sun.angle_to(frame.normal))
	check(ahead > 12.0 and ahead < 30.0, "o sol está na vista, ao lado dos botões: %d graus do meio" % int(ahead))
	check(sun.y > 0.0 and sun.y < 0.3, "e baixo")
	eq(backdrop.day.environment.background_mode, Environment.BG_KEEP, "o céu do jogo é o fundo (a névoa do motor não o cobre)")
	var lit: int = stage.place.buildings.keys().filter(func(id): return stage.buildings.lit_count(id) > 0).size()
	check(lit >= stage.place.buildings.size() / 2 and lit < stage.place.buildings.size(), "lume na maioria das casas: %d" % lit)
	var smoke: Array = stage.buildings.find_children("*", "GPUParticles3D", true, false).filter(func(n): return not n.is_queued_for_deletion())
	eq(smoke.map(func(n): return String(n.name)), ["Hearths"], "a fumaça das chaminés num sistema só")
	check(smoke[0].process_material.emission_point_count in range(3, Stage.HEARTHS + 1), "algumas chaminés")
	eq(stage.front.get_child_count(), 2, "o primeiro plano: cerca e capim")
	eq(stage.people.walkers.size(), People.COUNT, "gente na rua")
	var before: Array = stage.people.walkers.map(func(w): return w.actor.position)
	for _i in 100:
		stage.people.step(0.1)
	var walked := 0
	for i in before.size():
		var actor = stage.people.walkers[i].actor
		walked += 1 if actor.position.distance_to(before[i]) > 1.0 else 0
		check(stage.people._free.has(Grid.to_cell(actor.position)), "ninguém entra na parede")
	check(walked >= People.COUNT / 2, "andando: %d de %d" % [walked, People.COUNT])
	backdrop.free()


func test_people_step_no_further_than_a_walk() -> void:
	var backdrop := _backdrop()
	for _i in 300:
		var before: Array = backdrop.stage.people.walkers.map(func(w): return w.actor.position)
		backdrop.stage.people.step(0.05)
		for i in before.size():
			var step: float = backdrop.stage.people.walkers[i].actor.position.distance_to(before[i])
			if step > Grid.units(People.PACE_M) * 0.05 * 2.0:
				check(false, "um passo de %d cm num quadro" % int(step * Grid.cell_meters * 100.0))
				backdrop.free()
				return
	check(true, "ninguém salta")
	backdrop.free()


## A câmera vai e volta diante da vila, sem dar a volta nela: o sol e o primeiro plano ficam na vista.
func test_camera_sways_in_front_of_the_village() -> void:
	var backdrop := _backdrop()
	var home: float = backdrop.stage.place.angle
	var widest := 0.0
	for _i in 200:
		backdrop._process(0.5)
		widest = maxf(widest, absf(angle_difference(backdrop._pivot.rotation.y, home)))
	check(widest > Village.SWAY * 0.9 and widest <= Village.SWAY + 0.0001, "vai e volta: %d centésimos de radiano" % int(widest * 100.0))
	backdrop.free()


## #308: as alturas da serra são estáticas: quem volta ao menu saindo dela vê a vila do título no plano.
func test_the_title_is_flat_after_a_world_of_hills_308() -> void:
	var corners := PackedFloat32Array()
	corners.resize(65 * 65)
	corners.fill(30.0)
	Grid.use_hills(corners.to_byte_array(), 64, 64)
	var backdrop := _backdrop()
	check(not Grid.hilly(), "as alturas do mundo anterior saíram")
	eq(backdrop.stage.season.size(), 2, "o horizonte do título recebe a estação e a cor do rio")
	for node: Node3D in backdrop.stage.buildings.nodes.values():
		eq(float(node.get_meta("level", 0.0)), 0.0, "a casa fica no plano")
	backdrop.free()
	Grid.clear_hills()


func test_title_shows_before_the_village_is_built() -> void:
	FrameCost.unbounded_slices = false
	var backdrop := _backdrop()
	eq(backdrop.stage, null, "o 1º quadro do título não espera a vila")
	eq(backdrop._stage_gd, null, "nem os scripts que a montam")
	if not await wait_until(func() -> bool: return backdrop.stage != null, 1200):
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


## A época é do lugar desenhado: o mundo moderno do Continuar sai moderno, a vila do título sai medieval mesmo vindo de um, e a do jogo volta.
func test_each_place_is_drawn_in_its_own_era() -> void:
	NpcLook.set_era("modern") # saiu de um mundo moderno para o título
	var backdrop := _backdrop()
	eq(_eras(backdrop), ["medieval"], "a vila do título é medieval")
	check(await backdrop.show_world(_world(), Obs.city(), {}, {}, false, "modern"), "o mundo moderno do Continuar")
	eq(NpcLook.era, "modern", "as casas dele nas formas modernas")
	eq(_eras(backdrop), ["modern"], "e a gente com a roupa da época")
	backdrop.show_map(_plan())
	eq(_eras(backdrop), ["medieval"], "a planta de um lugar medieval")
	backdrop.show_map(_plan(), "modern")
	eq(_eras(backdrop), ["modern"], "a planta de um lugar moderno")
	backdrop.show_map(_plan())
	backdrop.free()
	eq(NpcLook.era, "modern", "ao sair do menu, a época de antes volta")
	NpcLook.set_era("medieval")
	var before := {"cellMeters": Grid.cell_meters, "floorMeters": Grid.floor_meters, "doorMeters": Grid.door_meters, "doorWidthMeters": Grid.door_width_meters,
		"windowSillMeters": Grid.window_sill_meters, "windowMeters": Grid.window_meters, "trees": Grid.trees}
	backdrop = _backdrop()
	Grid.use_scale({"trees": {"oldYears": 99}}) # o mundo aberto já disse as medidas e a época dele quando o menu sai
	NpcLook.set_era("modern")
	backdrop.free()
	eq(NpcLook.era, "modern", "a do mundo aberto fica")
	NpcLook.set_era("medieval")
	Grid.use_scale(before)


## A época da roupa de quem anda no fundo, pelo estilo com que cada um foi desenhado.
static func _eras(backdrop) -> Array:
	var out := {}
	for w in backdrop.stage.people.walkers:
		var actor = w.actor
		for era in ["medieval", "modern"]:
			if actor._style == NpcLook.style_of(actor.npc_id, String(actor.spec.get("stage", "adult")), bool(actor.spec.get("female", false)), era):
				out[era] = true
	return out.keys()


func test_the_continue_world_says_its_era() -> void:
	var transport = MenuTest.new()._transport(true, [MenuTest.world_item("a", "Cidade")])
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": _world()})
	transport.on("GET /visual/subscribe?scope=City", {"status": 200, "body": Obs.city()})
	transport.on("GET /world/trees", {"status": 200, "body": {"clear": []}})
	transport.on("GET /periods/medieval/catalog", {"status": 200, "body": {"professionIds": [], "professionNames": {}, "wardrobe": "modern"}})
	var test = MenuTest.new()
	test.tree = tree
	var menu = test._menu(transport)
	await menu.refresh_server()
	check(await wait_until(func() -> bool: return menu.backdrop.showing == "world", 60), "o mundo do Continuar vira o fundo")
	eq(NpcLook.era, "modern", "na época que o período dele declara")
	menu.wizard.wardrobe = "modern"
	menu.wizard.map_previewed.emit(_plan())
	eq(NpcLook.era, "modern", "a planta usa a do lugar escolhido")
	test._done(menu)
	eq(NpcLook.era, "medieval", "e o menu devolve a que havia")


func test_late_world_does_not_cover_the_plan() -> void:
	FrameCost.unbounded_slices = false
	var backdrop := _backdrop()
	await wait_until(func() -> bool: return backdrop.stage != null, 1200)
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


## Nenhuma árvore do motor (até 25 m) entra entre a câmera e a vila, nem diante do sol, de uma ponta à outra da passada da câmera.
func test_no_tree_covers_the_village() -> void:
	var backdrop := _backdrop()
	var place: Dictionary = backdrop.stage.place
	var cleared := {}
	for zone in backdrop.stage.terrain.clear_zones:
		for y in int(zone.h):
			for x in int(zone.w):
				cleared[Vector2i(int(zone.x) + x, int(zone.y) + y)] = true
	var tall := 0
	var hiding := 0
	for cell: Vector2i in place.terrain:
		if Scenery.cell_hash(cell) >= Scenery.TREE_CHANCE:
			continue
		tall += 1 if Village.tree_top(cell) > 8.0 else 0
		if cleared.has(cell):
			continue
		for turn: float in [-Village.SWAY, 0.0, Village.SWAY]:
			var toward := Vector2(sin(place.angle + turn), cos(place.angle + turn))
			var lens: Vector2 = place.focus + toward * Village.eye(place.reach).z
			var way := Vector2(cell) - lens
			var ahead := way.dot(-toward)
			if ahead > 0.0 and ahead < Village.eye(place.reach).z - place.reach * Village.GLADE and absf(way.cross(toward)) < ahead * 0.55:
				hiding += 1
	eq(hiding, 0, "árvores entre a câmera e a vila")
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
	var built := 0
	var shown := 0
	for _i in 600:
		await tree.process_frame
		if backdrop._next != null:
			check(backdrop._next._built - built <= 1, "uma parte por quadro, não %d" % (backdrop._next._built - built))
			check(not backdrop._next.visible, "montada escondida")
			built = backdrop._next._built
		elif backdrop.stage != null and backdrop.still != null and backdrop.still.modulate.a >= 1.0:
			var parts: int = backdrop.stage.parts().filter(func(n): return n.visible).size()
			check(parts - shown <= 1, "e mostrada uma por quadro")
			shown = parts
			check(absf(angle_difference(backdrop._pivot.rotation.y, backdrop.stage.place.angle)) < 0.0001, "a câmera espera no ângulo da imagem parada")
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
	check(not transport._is_loose("/world/trees"), "daqui em diante o jogo pede o mesmo caminho e ninguém o larga")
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


## O retrato do mundo (dezenas de MB na metrópole) só serve ao Continuar enquanto é novo: passado o prazo do jogo, o título o solta.
func test_the_title_lets_go_of_an_old_picture() -> void:
	var transport = MenuTest.new()._transport(true, [MenuTest.world_item("a", "Aldeia")])
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": _world()})
	transport.on("GET /visual/subscribe?scope=City", {"status": 200, "body": Obs.city()})
	transport.on("GET /world/trees", {"status": 200, "body": {"clear": []}})
	var test = MenuTest.new()
	test.tree = tree
	var menu = test._menu(transport)
	menu.picture_ttl = 0.3
	await menu.refresh_server()
	check(await wait_until(func() -> bool: return menu.backdrop.showing == "world", 60), "a vila do Continuar entrou")
	var slot: Dictionary = menu._world_picture
	check(not slot.is_empty(), "o retrato espera o Continuar")
	await tree.create_timer(0.5).timeout
	eq(menu._world_picture, {}, "passado o prazo, o título não segura mais nada")
	eq(slot.response, {}, "nem o pedido")
	eq(menu.backdrop.showing, "world", "e a vila dele continua no fundo")
	test._done(menu)


## Servidor lento: o retrato do mundo vence o prazo enquanto a cidade ainda vem. O fundo já guardou o que precisa dele.
func test_a_slow_city_still_becomes_the_background() -> void:
	var transport := SlowCity.new()
	transport.routes = MenuTest.new()._transport(true, [MenuTest.world_item("a", "Aldeia")]).routes
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": _world()})
	transport.on("GET /visual/subscribe?scope=City", {"status": 200, "body": Obs.city()})
	transport.on("GET /world/trees", {"status": 200, "body": {"clear": []}})
	var test = MenuTest.new()
	test.tree = tree
	var menu = test._menu(transport)
	menu.picture_ttl = 0.05
	await menu.refresh_server()
	check(await wait_until(func() -> bool: return menu.backdrop.showing == "world", 120), "a vila do Continuar entrou")
	eq(menu._world_picture, {}, "com o retrato já solto")
	test._done(menu)


class SlowCity extends "res://tests/fake_transport.gd":
	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		if "scope=City" in path:
			await (Engine.get_main_loop() as SceneTree).create_timer(0.3).timeout
		return super.request(method, path, body, extra_headers)


## De perto, nenhum pinheiro atravessa a copa de uma folhosa.
func test_no_fir_stands_inside_another_crown_up_close() -> void:
	var backdrop := _backdrop()
	var place: Dictionary = backdrop.stage.place
	var gone := {}
	for item in place.clear + Village.clearing(place.focus, place.reach, place.angle):
		gone[Vector2i(int(item.x), int(item.y))] = true
	var lens: Vector2 = place.focus + Vector2(sin(place.angle), cos(place.angle)) * Village.eye(place.reach).z
	var near: Array = []
	for cell: Vector2i in place.terrain:
		if Scenery.cell_hash(cell) < Scenery.TREE_CHANCE and not gone.has(cell) and Vector2(cell).distance_to(lens) < Village.CLOSE - 1.0:
			near.append([cell, Village.crown_reach(cell), bool(Scenery.tree_species(Scenery.cell_hash(cell, 7)).get("conifer", false))])
	var crossed := 0
	for i in near.size():
		for j in i:
			if near[i][2] != near[j][2] and Vector2(near[i][0] - near[j][0]).length() < (near[i][1] + near[j][1]) * Village.CROSSED:
				crossed += 1
	check(near.size() > 10, "árvores perto: %d" % near.size())
	eq(crossed, 0, "copas atravessadas")
	backdrop.free()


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


## #982: o céu do fundo recebe a estação do chão do lugar e a cor do rio que sai do mapa.
func test_the_sky_gets_the_season_of_the_ground() -> void:
	var backdrop := _backdrop()
	var ground: ShaderMaterial = backdrop.stage.terrain.ground_material
	check(not backdrop.stage.season.is_empty(), "o chão disse a estação")
	for key in ["tint_scale", "tint_offset", "water"]:
		check(ground.get_shader_parameter(key) != null, "%s no chão" % key)
		eq(backdrop.sky.material.get_shader_parameter(key), ground.get_shader_parameter(key), key)
	backdrop.free()


func test_screen_scale_returns_when_the_menu_leaves() -> void:
	tree.root.scaling_3d_scale = 0.75
	var backdrop := _backdrop()
	check(tree.root.scaling_3d_scale < 0.74, "o 3D do fundo sai menor")
	backdrop.free()
	eq(snappedf(tree.root.scaling_3d_scale, 0.001), 0.75, "a escolha do jogador volta")
	tree.root.scaling_3d_scale = 1.0


## A escala trocada nas Opções com o título aberto vale ao entrar no mundo, mesmo quando é igual à do fundo (85%); e mexer em qualquer
## opção (o volume chama o mesmo `apply`) não desfaz a do fundo.
func test_scale_chosen_in_the_title_is_the_one_of_the_world() -> void:
	for chosen: float in [0.85, 0.5, 1.0]:
		var settings := GameSettings.new()
		settings.path = "user://teste_575.cfg"
		var backdrop := Backdrop.new()
		backdrop.settings = settings
		tree.root.add_child(backdrop)
		eq(snappedf(tree.root.scaling_3d_scale, 0.001), 0.85, "o fundo sai a 85%")
		settings.volume = 0.4
		settings.apply(tree)
		check(not backdrop.day.sun.shadow_enabled, "nem liga a sombra do sol dele")
		eq(snappedf(tree.root.scaling_3d_scale, 0.001), 0.85, "mexer no volume não muda o fundo")
		settings.render_scale = chosen
		settings.apply(tree)
		check(absf(tree.root.scaling_3d_scale - chosen * 0.85) < 0.001, "a escolha aparece já no fundo")
		backdrop.free()
		eq(snappedf(tree.root.scaling_3d_scale, 0.001), chosen, "e o mundo abre na escala escolhida")
	GameSettings.new().apply(tree)


## Só o que se vê sai para a placa: nenhuma árvore de tamanho zero nem fora do leque da câmera, e nenhuma sombra.
func test_woods_cost_only_what_is_seen() -> void:
	var backdrop := _backdrop()
	var terrain = backdrop.stage.terrain
	for woods: MultiMeshInstance3D in terrain.find_children("*", "MultiMeshInstance3D", true, false):
		if String(woods.name) in ["Firs", "Leaves", "FarLeaves", "Trunks", "Rocks"]:
			for i in woods.multimesh.instance_count:
				check(woods.multimesh.get_instance_transform(i).basis.y.length() > 0.01, "%s %d escondida ainda custa" % [woods.name, i])
	check(not backdrop.day.sun.shadow_enabled, "o sol rasante do título não paga a passada de sombra")
	var place: Dictionary = backdrop.stage.place
	for woods: MultiMeshInstance3D in terrain.find_children("*eaves", "MultiMeshInstance3D", true, false):
		for i in woods.multimesh.instance_count:
			var at: Vector3 = woods.multimesh.get_instance_transform(i).origin - backdrop.stage.focus()
			check(Village.in_view(Vector2(at.x, at.z), place.angle, place.reach), "%s %d atrás da câmera ainda custa" % [woods.name, i])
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
