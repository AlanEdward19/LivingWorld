extends "res://tests/test_base.gd"
## #689: a porta. Na cidade não existe nó nem conta do cosmos; sem a rota o zoom só para, calado; ao voltar o mapa está como era.

const ActionMenu := preload("res://Scenes/action_menu.gd")
const App := preload("res://Scenes/app.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")
const Kit := preload("res://tests/cosmos_kit.gd")


func _app(without: Array = []) -> Node:
	var transport := FakeTransport.new()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": true, "ticksPerSecond": 1.0, "atMs": 36000000, "tickDeltaMs": 3600000, "year": 0}})
	var env := Fx.snapshot(0, {"width": 48, "height": 48, "externalNpcs": [], "activeEvents": [], "portals": [],
		"cities": [{"id": {"value": "city-a"}, "name": "Pedra Alta", "location": {"x": 24, "y": 24}, "population": 80, "bounds": {"x": 18, "y": 18, "width": 12, "height": 12}}],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")
	env.scope.kind = 0
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": env})
	for prefix in ["/cosmos/", "/planet/", "/multiverse/"]:
		transport.on("GET " + prefix, func(path: String) -> Dictionary: return Kit.answer(path, without))
	var app := App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	return app


func _wheel(app: Node, clicks: int) -> void:
	for i in clicks:
		app.rig.zoom_smooth(1.12)
		app.rig._process(0.5)


func _drop(app: Node) -> void:
	app.queue_free()
	await tree.process_frame
	await tree.process_frame


func test_in_the_city_nothing_of_the_cosmos_exists() -> void:
	var app = await _app()
	check(app.cosmos != null and not app.cosmos.active(), "a porta existe, fechada")
	check(app.cosmos is RefCounted, "e não é um nó: não tem quadro para gastar")
	eq(app.find_children("Cosmos", "", true, false).size(), 0, "nenhum nó do cosmos")
	check(not app.transport.calls.any(func(c): return c.contains("/cosmos/") or c.contains("/planet/") or c.contains("/multiverse/")), "nem um pedido ao servidor antes da hora")
	await _drop(app)


func test_the_end_of_the_zoom_opens_it_and_coming_home_leaves_no_trace() -> void:
	var app = await _app()
	_wheel(app, 60)
	check(await wait_until(app.cosmos.active), "a roda no fim do mapa abre a visão")
	var view = app.cosmos.view
	check(await wait_until(func() -> bool: return view.ready_to_show), "que fica pronta")
	var before: float = app.rig.zoom_size
	view.set_process(false)
	view.camera.goal = 1.0
	for i in 200:
		view.step(Kit.DT)
	eq(app.get_viewport().disable_3d, true, "com o planeta na tela o 3D da cidade não é desenhado")
	eq(app.world_view.process_mode, Node.PROCESS_MODE_DISABLED, "nem processado")
	eq(app.ambience.process_mode, Node.PROCESS_MODE_DISABLED, "nem o som dela")
	check(not app.rig.is_processing(), "e a câmera do mapa espera")
	view.go_home()
	for i in 600:
		if not app.cosmos.active(): break
		view.step(Kit.DT)
	check(not app.cosmos.active(), "chegou em casa e fechou")
	eq(app.get_viewport().disable_3d, false, "a cidade volta a ser desenhada")
	eq(app.world_view.process_mode, Node.PROCESS_MODE_INHERIT)
	check(app.rig.is_processing() and app.rig.is_processing_unhandled_input(), "a câmera do mapa volta a mandar")
	check(absf(app.rig.zoom_size - before) < 1e-3, "com o zoom de onde saiu")
	check(absf(app.rig.camera.size - app.rig.zoom_size) < 1e-3, "e a mesma altura na tela")
	await tree.process_frame
	await tree.process_frame
	eq(app.find_children("Cosmos", "", true, false).size(), 0, "e nenhum nó sobra")
	eq(app.cosmos.data.texture_bytes(), 0, "nem textura")
	await _drop(app)


## A vista nasce com a luz e a névoa do mapa de agora e as deixa para trás: sem isso a tela trocava de cor na passagem.
func test_the_view_is_born_with_the_light_and_the_haze_of_the_map() -> void:
	var app = await _app()
	_wheel(app, 60)
	check(await wait_until(func() -> bool: return app.cosmos.active() and app.cosmos.view.ready_to_show and app.cosmos.view.data.busy == 0))
	var view = app.cosmos.view
	view.set_process(false)
	var id: String = view.data.universe.body
	var look := {}
	for u in [0.005, 0.30]:
		Kit.put(view, u)
		var m: ShaderMaterial = view.bodies.nodes[id].material_override
		look[u] = {"haze": m.get_shader_parameter("map_haze"), "light": m.get_shader_parameter("map_light"), "left": view.Ground.haze_left(view.camera.height / view.host.map_height())}
	var around: Dictionary = view.host.surroundings()
	eq(look[0.005].haze, Vector4(around.haze.r, around.haze.g, around.haze.b, look[0.005].left), "a névoa é a do mapa")
	check(look[0.005].left > 0.95, "ainda quase inteira (%.2f)" % look[0.005].left)
	check(look[0.005].light.distance_to(around.lit) < 1e-4, "e a luz do chão é a do mapa")
	eq(look[0.30].haze.w, 0.0, "lá em cima não sobra névoa")
	var noon: Vector3 = around.lit
	app._sun.light_energy *= 0.2
	app._environment.ambient_light_energy *= 0.2
	check(view.host.surroundings().lit.length() < noon.length() * 0.5, "e a noite do mapa é noite na vista")
	await _drop(app)


## Fechada no meio da leitura do planeta, a resposta que chega depois não deixa textura presa na cidade.
func test_a_late_answer_keeps_no_texture_after_closing() -> void:
	var data = Kit.data()
	await data.open()
	data.load_planet(data.universe.body, 0.0)
	data.release_textures()
	check(await wait_until(func() -> bool: return data.busy == 0), "a leitura termina")
	eq(data.texture_bytes(), 0, "e nada fica")
	data.load_planet(data.universe.body, 0.0)
	check(await wait_until(func() -> bool: return data.texture_bytes() > 0), "reaberta, lê de novo")
	data.close()


## A tela dos universos (#695) liga-se à porta, que não morre com a vista, e pede a volta por ela.
func test_the_gate_leads_to_the_multiverse_and_tells_the_choice() -> void:
	var app = await _app()
	var chosen := []
	app.cosmos.universe_chosen.connect(func(id: String) -> void: chosen.append(id))
	check(await app.cosmos.back_to_multiverse(), "abre a visão se for preciso")
	eq(app.cosmos.view.camera.goal if app.cosmos.view.camera.route.is_empty() else app.cosmos.view.camera.route.level, app.cosmos.view.Scale.MULTIVERSE, "a caminho do Multiverso")
	app.cosmos.view.choose({"kind": "universe", "id": "u-5"})
	eq(chosen, ["u-5"])
	await _drop(app)
	app = await _app(["/cosmos/"])
	check(not await app.cosmos.back_to_multiverse(), "sem as rotas do cosmos, diz que não")
	await _drop(app)


## A música da cidade (nó dentro do ambiente, como no #540) e o vento somem aos poucos na subida, calam no espaço e voltam como eram.
func test_the_city_goes_quiet_on_the_way_up_and_sings_again_at_home() -> void:
	var app = await _app()
	var music := Node.new()
	var song := AudioStreamPlayer.new()
	song.volume_db = -9.0
	music.add_child(song)
	app.ambience.add_child(music)
	var wind: AudioStreamPlayer = app.ambience._player
	var wind_db: float = wind.volume_db
	_wheel(app, 60)
	check(await wait_until(func() -> bool: return app.cosmos.active() and app.cosmos.view.ready_to_show))
	var view = app.cosmos.view
	view.set_process(false)
	view.camera.goal = 1.0
	var last := -9.0
	var steepest := 0.0
	var heard := 0
	for i in 200:
		view.step(Kit.DT)
		steepest = maxf(steepest, db_to_linear(last) - db_to_linear(song.volume_db))
		heard += 1 if song.volume_db < -9.5 and song.volume_db > -50.0 else 0
		last = song.volume_db
	check(heard >= 5 and steepest < db_to_linear(-9.0) * 0.35, "some aos poucos (%d quadros, maior queda %.2f)" % [heard, steepest])
	check(song.volume_db < -70.0 and wind.volume_db < -70.0, "no espaço a cidade não se ouve")
	check(not app.ambience.can_process(), "e o som dela não processa")
	app.ambience.set_muted(true)
	app.ambience.set_muted(false)
	view.step(Kit.DT)
	check(wind.volume_db < -70.0, "ligar o som lá em cima não traz o vento da cidade")
	view.go_home()
	for i in 600:
		if app.cosmos.active():
			view.step(Kit.DT)
	check(not app.cosmos.active(), "em casa")
	check(absf(song.volume_db + 9.0) < 0.01 and absf(wind.volume_db - wind_db) < 0.5, "a música e o vento voltam no volume que tinham")
	check(app.ambience.can_process() and app.ambience.is_processing(), "e o ambiente volta a tocar sozinho")
	await _drop(app)


func test_without_the_route_the_zoom_just_stops() -> void:
	var app = await _app(["/cosmos/"])
	_wheel(app, 60)
	for i in 10:
		await tree.process_frame
	check(not app.cosmos.active(), "sem rota não há visão")
	eq(app.find_children("Cosmos", "", true, false).size(), 0, "nem nó, nem aviso")
	eq(app.transport.calls.filter(func(c): return c.contains("/cosmos/")).size(), 1, "e pergunta uma vez só, não a cada giro da roda")
	eq(app.cosmos.offered(), false, "e o menu não promete o espaço")
	await _drop(app)


func test_the_cosmos_alone_is_enough() -> void:
	var app = await _app(["/planet/", "/multiverse/", "/cosmos/events"])
	_wheel(app, 60)
	check(await wait_until(app.cosmos.active), "só com as rotas do cosmos a visão abre")
	var view = app.cosmos.view
	check(await wait_until(func() -> bool: return view.ready_to_show and not view.data.neighbours.is_empty()))
	view.set_process(false)
	for u in [1.0, 2.0, 3.0, 4.0]:
		Kit.put(view, u)
		check(view.draw_count() > 0, "e há o que ver em %.0f" % u)
	eq(view.multiverse.seen.size(), 1, "o multiverso é só este universo")
	eq(view.data.errors, [] as Array[String], "sem erro na tela")
	await _drop(app)


func test_a_body_in_control_has_no_space_zoom() -> void:
	var app = await _app()
	app.rig.set_mode(app.rig.THIRD)
	check(not app.cosmos.allowed(), "encarnado, o zoom é o do corpo")
	check(not await app.cosmos.open(1.0), "e a visão não abre")
	await _drop(app)


func test_the_button_goes_up_and_comes_back() -> void:
	var app = await _app()
	check(not "space" in ActionMenu.ids(app.observer_menu.entries()), "antes de o servidor responder o menu não promete o espaço")
	await app.cosmos.open(0.0)
	check("space" in ActionMenu.ids(app.observer_menu.entries()), "o atalho aparece no menu depois que o servidor respondeu")
	app.cosmos.view.go_level(1.0)
	await app.observer_menu.choose("space")
	eq(app.cosmos.view.camera.route.level, app.cosmos.view.camera.low, "aberto, o botão leva para casa, no zoom de onde saiu")
	app.cosmos.close()
	app.observer_menu.choose("space")
	check(await wait_until(app.cosmos.active), "fechado, o botão abre de novo")
	var view = app.cosmos.view
	check(await wait_until(func() -> bool: return view.ready_to_show))
	view.set_process(false)
	for i in 300:
		if app.cosmos.active():
			view.step(Kit.DT)
	check(app.cosmos.active(), "e a vista não se fecha sozinha antes de subir")
	if app.cosmos.active():
		check(view.camera.level > 0.9, "chega ao planeta (%.2f)" % view.camera.level)


func test_the_map_help_line_leaves_while_the_view_is_open() -> void:
	var app = await _app()
	check(app.help_label != null and app.help_label.visible, "no mapa a linha de ajuda é a do mapa")
	_wheel(app, 60)
	check(await wait_until(app.cosmos.active))
	var view = app.cosmos.view
	check(await wait_until(func() -> bool: return view.ready_to_show))
	view.set_process(false)
	view.camera.goal = 1.0
	for i in 200:
		view.step(Kit.DT)
	check(not app.help_label.visible, "com o planeta na tela, só a ajuda da vista")
	view.go_home()
	for i in 600:
		if not app.cosmos.active(): break
		view.step(Kit.DT)
	check(app.help_label.visible, "e ela volta com o mapa")
	await _drop(app)


## Fechar o jogo solta a porta e o leitor: um guardava o outro, e os dois ficavam na memória depois da saída.
func test_leaving_the_world_frees_the_gate() -> void:
	var app = await _app()
	var gate: WeakRef = weakref(app.cosmos)
	var data: WeakRef = weakref(app.cosmos.data)
	var watch: WeakRef = weakref(app.sky_watch)
	await _drop(app)
	eq(gate.get_ref(), null, "a porta morreu")
	eq(data.get_ref(), null, "e o leitor também")
	eq(watch.get_ref(), null, "e quem vigia o céu visto do chão (#904)")


func test_the_view_speaks_the_name_of_the_saved_world() -> void:
	var app = await _app()
	app.transport.on("GET /worlds", {"status": 200, "body": [{"worldId": "a", "name": "Outro", "isCurrent": false}, {"worldId": "b", "name": "Vale Claro · 23/12/2026", "isCurrent": true}]})
	await app.cosmos.open(1.0)
	var host = app.cosmos.view.host
	check(await wait_until(func() -> bool: return host.world_name() == "Vale Claro"), "sem a data que o servidor junta (%s)" % host.world_name())
	await _drop(app)
