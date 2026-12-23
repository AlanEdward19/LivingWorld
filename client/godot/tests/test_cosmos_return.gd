extends "res://tests/test_base.gd"
## #689 (revisão): o que acontece em volta da vista. Abre de qualquer zoom sem pular, reabre na hora certa, aguenta servidor que falha ou
## demora, relê o mundo enquanto está aberta e larga a cidade de destino quando o jogador muda de ideia.

const Kit := preload("res://tests/cosmos_kit.gd")
const Gate := preload("res://tests/test_cosmos_gate.gd")
const Data := preload("res://Scenes/cosmos/cosmos_data.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const Quality := preload("res://Scenes/cosmos/cosmos_quality.gd")
const Grid := preload("res://Scenes/grid.gd")


func _app() -> Node:
	var gate := Gate.new()
	gate.tree = tree
	return await gate._app()


func _drop(node: Node) -> void:
	node.queue_free()
	await tree.process_frame
	await tree.process_frame


func _opened(app: Node) -> Node:
	check(await wait_until(func() -> bool: return app.cosmos.active() and app.cosmos.view.ready_to_show and app.cosmos.data.busy == 0), "a vista abre")
	app.cosmos.view.set_process(false)
	return app.cosmos.view


## Com o mapa aproximado, o botão começa a subir de onde a câmera está e volta para lá: nem um quadro muda a altura de repente.
func test_it_opens_and_lands_from_any_zoom_without_a_jump() -> void:
	for part in [0.06, 0.25, 0.6, 1.0]:
		var app = await _app()
		var rig = app.rig
		rig.zoom_size = maxf(rig.max_size * part, rig.min_size)
		rig.camera.size = rig.zoom_size
		await tree.process_frame
		var start: float = rig.camera.size
		await app.cosmos.open(0.0)
		app.cosmos.view.go_level(1.0)
		check(absf(rig.camera.size / start - 1.0) < 1e-3, "zoom %.2f: abrir não mexe na altura (%.2f -> %.2f)" % [part, start, rig.camera.size])
		check(absf(app.cosmos.view.camera.height / (start * Grid.cell_meters) - 1.0) < 1e-3, "a altura da vista é a do mapa")
		check(not rig.is_processing(), "e a câmera do mapa já está presa")
		var view = await _opened(app)
		var worst := 0.0
		var last: float = view.camera.height
		for i in 400:
			view.step(Kit.DT)
			worst = maxf(worst, absf(log(view.camera.height / last) / log(10.0)))
			last = view.camera.height
		check(view.camera.level > 0.99, "chega ao planeta")
		view.go_home()
		for i in 900:
			if not app.cosmos.active(): break
			view.step(Kit.DT)
			worst = maxf(worst, absf(log(view.camera.height / last) / log(10.0)))
			last = view.camera.height
		check(not app.cosmos.active(), "zoom %.2f: pousa" % part)
		check(worst < 0.20, "zoom %.2f: no máximo 0,20 década por quadro, ida e volta (%.3f)" % [part, worst])
		check(absf(rig.camera.size / start - 1.0) < 1e-3, "e o mapa fica no zoom de antes (%.2f -> %.2f)" % [start, rig.camera.size])
		await _drop(app)


## A hora lida do servidor vale para o tique em que foi lida: reabrir horas depois não volta no tempo.
func test_reopening_hours_later_shows_the_right_hour() -> void:
	var app = await _app()
	await app.cosmos.open(1.0)
	var view = await _opened(app)
	var first: float = view.host.now_ms()
	app.cosmos.close()
	await tree.process_frame
	# o servidor também andou: o jogo pergunta o relógio de tempos em tempos, e a resposta velha desfaria as sete horas
	app.transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": true, "ticksPerSecond": 1.0, "atMs": int((app.day_cycle._tick + 7.0) * 3.6e6), "tickDeltaMs": 3600000, "year": 0}})
	app.day_cycle._tick += 7.0
	await app.cosmos.open(1.0)
	view = await _opened(app)
	check(absf(view.host.now_ms() - first - 7.0 * 3.6e6) < 1.0, "sete horas depois são sete horas depois (%.2f h)" % ((view.host.now_ms() - first) / 3.6e6))
	await _drop(app)


## Servidor ocupado não é servidor sem o cosmos: a próxima tentativa vale em segundos, e o sistema que falhou não vira "não existe".
func test_a_passing_failure_is_not_an_absence() -> void:
	var down := [true]
	var status := [503]
	var d := Data.new(func(path: String) -> Dictionary: return {"status": status[0], "body": null} if down[0] else Kit.answer(path))
	check(not await d.open(), "sem resposta não abre")
	check(not d.can_ask(), "e não repete a cada giro da roda")
	d.asked_ms -= Data.RETRY_SOON_MS
	check(d.can_ask(), "mas pergunta de novo em poucos segundos")
	status[0] = 404
	await d.open()
	d.asked_ms -= Data.RETRY_SOON_MS
	check(not d.can_ask(), "quem disse que não tem a rota espera mais")
	down[0] = false
	check(await d.open())
	down[0] = true
	status[0] = 0
	for code in [0, 401, 429, 503]:
		status[0] = code
		eq(await d.system("s-hole"), {}, "o sistema não veio (%d)" % code)
	check(not d.missing.has("s-hole") and d.gave_up("s-hole"), "não veio, o que não é não existir")
	down[0] = false
	check(not (await d.system("s-hole")).is_empty() and not d.gave_up("s-hole"), "pedindo de novo, vem")
	d.close()


## Uma resposta que nunca chega não prende a porta: depois do limite dá para tentar outra vez.
func test_an_answer_that_never_comes_does_not_hold_the_door() -> void:
	var app = await _app()
	var silence := func(_path: String) -> Dictionary:
		await app.tree_exited
		return {}
	app.cosmos.data.fetch = silence
	app.cosmos.data.timeout_ms = 60
	check(not await app.cosmos.open(1.0), "sem resposta a vista não abre")
	check(not app.cosmos._opening, "e a porta não fica presa")
	app.cosmos.data.fetch = func(path: String) -> Dictionary: return Kit.answer(path)
	app.cosmos.data.asked_ms -= Data.RETRY_SOON_MS
	check(await app.cosmos.open(1.0), "a tentativa seguinte abre")
	await _drop(app)


func test_a_failed_trip_says_so_and_a_new_click_tries_again() -> void:
	var v = await Kit.view(tree)
	var answer: Callable = v.data.fetch
	var asked := [0]
	v.data.fetch = func(path: String) -> Dictionary:
		if path.ends_with("/s-hole"):
			asked[0] += 1
			if asked[0] == 1:
				return {"status": 503, "body": null}
		return await answer.call(path)
	Kit.put(v, Scale.STARS)
	v.go_to({"kind": "star", "id": "s-hole"})
	for i in 200:
		v.step(Kit.DT)
		await tree.process_frame
		if not v.camera.travelling(): break
	check(not v.camera.travelling() and v.model.system_id == "home", "a viagem para onde está")
	check(v.hud._hint.text.contains("não respondeu"), "e a tela diz o que houve (%s)" % v.hud._hint.text)
	v.go_to({"kind": "star", "id": "s-hole"})
	for i in 300:
		v.step(Kit.DT)
		await tree.process_frame
		if v.model.system_id == "s-hole": break
	eq(v.model.system_id, "s-hole", "o segundo clique chega")
	await _drop(v)


## Quem ia a uma cidade e mexeu no zoom ou escolheu uma escala desistiu dela: pousar depois é pousar em casa.
func test_changing_your_mind_forgets_the_city() -> void:
	var v = await Kit.view(tree)
	for change in [func() -> void: v.zoom(1.0), func() -> void: v.go_level(2.0), func() -> void: v.go_to({"kind": "body", "id": "home_p6"}), func() -> void: v.go_home()]:
		Kit.put(v, 0.5)
		v.go_to({"kind": "city", "id": "c1"})
		eq(v.to_city, "c1", "o clique na cidade marca o destino")
		change.call()
		eq(v.to_city, "", "e a mudança de ideia o apaga")
	await _drop(v)


func test_an_open_view_follows_the_world() -> void:
	var v = await Kit.view(tree)
	var calls: Array = []
	var answer: Callable = v.data.fetch
	v.data.fetch = func(path: String) -> Dictionary:
		calls.append(path.get_slice("?", 0))
		return await answer.call(path)
	Kit.put(v, 1.0)
	calls.clear()
	for i in 4:
		v.step(v.REFRESH_EVERY_S * 0.3)
	check(await wait_until(func() -> bool: return v.data.busy == 0))
	for route in ["/multiverse/universes", "/multiverse/incursions", "/cosmos/events", "/planet/home_p3/weather"]:
		eq(calls.count(route), 1, "%s é relida uma vez" % route)
	await _drop(v)


## A lista de universos que chega atrasada muda a escada de escalas: a câmera que já está lá em cima vai junto, sem degrau.
func test_a_late_multiverse_does_not_push_the_camera() -> void:
	var d = Kit.data()
	await d.open()
	await d._load_neighbours()
	var c = Kit.camera(d)
	c.level = 3.6
	c.goal = 3.6
	c.step(Kit.DT, 1.0e10, 9.0)
	var before: float = c.height
	await d._load_multiverse()
	c.model.relayout()
	var worst := 0.0
	var last := before
	for i in 120:
		c.step(Kit.DT, 1.0e10, 9.0)
		worst = maxf(worst, absf(log(c.height / last) / log(10.0)))
		last = c.height
	check(absf(last / before - 1.0) > 0.02, "a escada mudou mesmo (%.2f)" % (last / before))
	check(worst < 0.05, "aos poucos (%.4f década no pior quadro)" % worst)
	eq(c.model.mix, 1.0, "e assenta")


## O nível de detalhe das opções chega à placa na hora, e o que o servidor mandou continua todo na tela.
func test_the_detail_level_changes_what_the_card_does() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, 1.0)
	var planet: ShaderMaterial = v.bodies.nodes[v.model.body_id].material_override
	var full: Vector2i = v._port.size
	var stars: int = v.data.neighbours.size()
	v.host.detail = 0
	Kit.put(v, 1.0)
	var light: Dictionary = Quality.level(0)
	eq(planet.get_shader_parameter("octaves"), light.octaves, "menos detalhe no relevo")
	eq(planet.get_shader_parameter("air_steps"), light.air_steps)
	check(v._port.size.x < full.x * 0.7, "menos pixels (%s -> %s)" % [full, v._port.size])
	Kit.put(v, Scale.STARS)
	eq(v.heavens._nebulae.multimesh.visible_instance_count, light.nebulae, "menos nebulosas")
	eq(v.heavens._star_count, stars, "e as mesmas estrelas do servidor")
	check(v.texture_bytes() < Kit.View.Textures.worst_case_bytes(), "textura menor")
	v.host.detail = Quality.HIGH
	Kit.put(v, 1.0)
	eq(v._port.size, full, "e volta")
	eq(planet.get_shader_parameter("octaves"), Quality.level(Quality.HIGH).octaves)
	await _drop(v)
