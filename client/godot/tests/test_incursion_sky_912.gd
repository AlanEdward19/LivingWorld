extends "res://tests/test_base.gd"
## #912: a incursão vista da rua sai só do dado do motor (`sky`, `progress`, `contact`, `outcomeKind`), cresce por etapa, acaba conforme o
## desfecho e não deixa nada para trás; sem incursão não existe nó, quadro nem luz a mais.

const S := preload("res://tests/test_street_life.gd")
const IncursionSky := preload("res://Scenes/incursion_sky.gd")
const WaitLine := preload("res://Scenes/incursion_wait.gd")
const RiftStep := preload("res://Scenes/dev/rift_step.gd")
const City := preload("res://Scenes/render/rift_city.gd")
const Rift := preload("res://Scenes/render/rift_sky.gd")
const Debris := preload("res://Scenes/render/rift_debris.gd")
const Grid := preload("res://Scenes/grid.gd")
const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")


static func _light_of(app) -> Array:
	return [app.day_cycle.sun.light_energy, app.day_cycle.sun.light_color, app.day_cycle.environment.background_color, app.day_cycle.environment.ambient_light_energy]


static func _run(node, seconds: float) -> void:
	for i in int(seconds / 0.1):
		if node.is_processing():
			node._process(0.1)


func test_no_incursion_costs_nothing_and_changes_nothing() -> void:
	var app = await S.city_app(tree)
	app.day_cycle.hold(12.0)
	var node = app.incursion_sky
	var before := _light_of(app)
	node.hold([])
	check(not node.is_processing(), "sem incursão, nenhum quadro")
	eq(node.get_children().filter(func(n: Node) -> bool: return not n is Timer).size(), 0, "nem um nó no céu")
	# quem abre o jogo depois do fim não vê o fim
	node.hold(RiftStep.body(0.0, 1.0, Vector3.ZERO, "Destroyed"))
	eq([node.seen, node.ending, node.is_processing()], [{}, "", false], "uma incursão já encerrada não aparece")
	eq(_light_of(app), before, "a luz é a de sempre")
	app.queue_free()


func test_the_sky_breaks_and_the_light_turns_as_the_engine_says() -> void:
	var app = await S.city_app(tree)
	app.day_cycle.hold(12.0)
	var node = app.incursion_sky
	var before := _light_of(app)
	var last := {"sky": 0.0, "sun": float(before[0]), "light": 0.0}
	var stages := [[0.2, 0.1, 0.0], [0.6, 0.5, 16.0], [1.0, 0.9, 40.0]]
	for i in stages.size():
		var s: Array = stages[i]
		node.hold(RiftStep.body(s[0], s[1], Vector3(15, 15, s[2])))
		_run(node, 6.0)
		check(is_equal_approx(node.sky, s[0]), "a tela chega ao `sky` do motor na etapa %d: %.2f" % [i, node.sky])
		node._pulse_age = -1.0 # entre um tremor e outro
		node._next_pulse = 99.0
		_run(node, 0.1)
		check(app.day_cycle.sun.light_energy < last.sun, "o sol perde força na etapa %d" % i)
		check(node._light.visible and node._light.light_energy > last.light, "a luz da rachadura cresce (segunda sombra) na etapa %d" % i)
		eq(node._debris.visible, s[2] > 0.0 and s[0] > 0.3, "pedaços sobem só onde os mundos se tocam, etapa %d" % i)
		last = {"sky": node.sky, "sun": app.day_cycle.sun.light_energy, "light": node._light.light_energy}
	check(node._light.shadow_enabled, "a segunda luz faz a segunda sombra")
	check(node._light.basis.z.normalized().distance_to(node._toward) < 0.01, "e vem do outro mundo")
	app.queue_free()


func test_each_ending_plays_and_leaves_the_sky_as_it_was() -> void:
	var app = await S.city_app(tree)
	app.day_cycle.hold(12.0)
	var node = app.incursion_sky
	var before := _light_of(app)
	for pair in [["Averted", "close"], ["Scarred", "close"], ["Merged", "merge"], ["Destroyed", "shatter"], ["Annihilated", "shatter"], ["Desconhecido", "close"]]:
		node.hold(RiftStep.body(1.0, 0.9, Vector3(15, 15, 40)), true)
		_run(node, 1.0)
		node.hold(RiftStep.body(0.0, 1.0, Vector3.ZERO, pair[0]))
		eq(node.ending, pair[1], "o fim de %s" % pair[0])
		_run(node, 2.0)
		check(node.is_processing(), "%s: o fim passa na tela" % pair[0])
		_run(node, 8.0)
		await tree.process_frame
		eq([node.seen, node.is_processing(), node.get_children().filter(func(n: Node) -> bool: return not n is Timer).size()], [{}, false, 0], "%s: nada fica" % pair[0])
		eq(_light_of(app), before, "%s: a luz volta à de sempre" % pair[0])
	# sumiu da lista sem fim registrado (outro mundo carregado): fecha, não fica presa
	node.hold(RiftStep.body(1.0, 0.9), true)
	node.hold([])
	eq(node.ending, "close")
	app.queue_free()


func test_endings_reach_nothing_at_the_last_instant() -> void:
	for how in IncursionSky.ENDING:
		var first: Dictionary = IncursionSky.end_shape(how, 0.0, 0.8)
		var last: Dictionary = IncursionSky.end_shape(how, 1.0, 0.8)
		check(is_equal_approx(first.reach, IncursionSky.reach_of(0.8)) and first.veil == 0.0 and first.burst == 0.0, "%s começa de onde o céu estava" % how)
		check((last.reach < 0.001 or last.burst > 0.999) and last.veil < 0.001 and last.light < 0.001, "%s acaba em céu limpo: %s" % [how, last])


func test_the_reading_uses_numbers_and_never_names() -> void:
	var mine := "a"
	var raw := {"id": "x", "universes": ["a", "b"], "causeId": "qualquer", "stage": "etapa-inventada", "sky": 0.4, "progress": 0.3,
		"contact": [{"universeId": "b", "x": 90, "y": 90, "radius": 9}, {"universeId": "a", "x": 3, "y": 7, "radius": 5}], "endedMs": null, "outcomeKind": null}
	var one: Dictionary = IncursionSky.read(raw, mine)
	eq([one.other, one.zone, one.sky, one.ended], ["b", Vector3(3.5, 7.5, 5.0), 0.4, false], "o contato é o do universo aberto")
	for bad in [null, 3, {}, {"id": null}]:
		eq(IncursionSky.read(bad, mine), {}, "não se lê %s" % [bad])
	var poor: Dictionary = IncursionSky.read({"id": 1}, mine)
	eq([poor.sky, poor.progress, poor.ended], [0.0, 0.0, false], "campo que falta vale zero")
	check(IncursionSky.tint_of("b") == IncursionSky.tint_of("b") and IncursionSky.tint_of("b") != IncursionSky.tint_of("c"), "cada universo tem a sua cor")
	check(IncursionSky.planet_distance(0.0) > 3.0 * IncursionSky.planet_distance(1.0) and IncursionSky.planet_distance(1.0) > Rift.PLANET_R, "o outro mundo chega perto e não nos engole")


func test_comfort_and_low_quality_are_respected() -> void:
	var app = await S.city_app(tree)
	app.settings = GameSettings.new()
	app.settings.shake = false
	app.settings.shadows = 0
	app.rig.mode = app.rig.THIRD
	app.rig.shake_amount = 0.0
	var node = app.incursion_sky
	node.hold(RiftStep.body(1.0, 0.9, Vector3(15, 15, 40)), true)
	_run(node, 0.1)
	node._quake(1.0)
	_run(node, 0.1)
	eq([app.rig.shake_amount, node.pulse], [0.0, 0.0], "com o tremor desligado, nem tremor nem clarão")
	check(not node._light.shadow_enabled and not node._city.visible, "nas sombras baixas, sem segunda sombra e sem cidade")
	app.settings.shake = true
	app.settings.shadows = 3
	node._process(0.01)
	node._quake(1.0)
	node._process(0.05)
	check(app.rig.shake_amount > 0.0 and node.pulse > 0.0 and node._light.shadow_enabled, "ligados, voltam na hora")
	app.queue_free()


func test_the_hanging_city_stands_where_the_sky_paints_one() -> void:
	var noise: Image = Backdrop.noise_texture().get_image()
	if noise == null: # sem placa não há como ler a textura de volta
		return
	var plan: Dictionary = City.towers(noise, 5)
	check(plan.places.size() > 200, "há cidade: %d torres" % plan.places.size())
	eq(City.towers(noise, 5).looks, plan.looks, "o mesmo universo, a mesma cidade")
	for place: Transform3D in plan.places:
		if place.origin.length() < Rift.PLANET_R or place.origin.z > 0.0:
			check(false, "torre fora do lado virado para nós: %s" % place.origin)
			break


## O status do relógio como o motor o manda, com e sem o aviso da incursão.
func _tell(fake: Object, incursion: Variant) -> void:
	fake.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 36000000, "tickDeltaMs": 3600000, "playerSpeed": 1, "year": 0, "incursion": incursion}})


func test_the_street_only_asks_when_the_clock_says_there_is_one() -> void:
	var asked := "GET /multiverse/incursions"
	var fake = S.transport()
	fake.on(asked, {"status": 200, "body": RiftStep.body(0.7, 0.4)})
	fake.on("GET /multiverse/universes", {"status": 200, "body": []})
	_tell(fake, null)
	var app = await S.T.make_app(tree, fake)
	var node = app.incursion_sky
	await app.clock_panel.refresh()
	check(not fake.calls.any(func(c: String) -> bool: return c.contains("/multiverse/")), "sem aviso, nenhum pedido")
	check(node._timer.is_stopped(), "nem relógio à espera")
	_tell(fake, true)
	await app.clock_panel.refresh()
	check(await wait_until(func(): return not node.seen.is_empty()), "com o aviso, a incursão chega ao céu")
	_tell(fake, null)
	await app.clock_panel.refresh()
	check(not node.seen.is_empty() and not node._timer.is_stopped(), "o aviso acabou: a que se via ainda é perguntada até ter fim")
	fake.on(asked, {"status": 200, "body": []})
	await node.ask()
	_run(node, 10.0)
	await node.ask()
	check(node.seen.is_empty() and node._timer.is_stopped(), "acabou: silêncio de novo")
	app.queue_free()


func test_the_server_is_asked_and_silence_is_respected() -> void:
	var fake = S.transport()
	_tell(fake, true)
	var list := RiftStep.body(0.7, 0.4, Vector3(4, 4, 16))
	list[0].universes = ["outro", "aqui"]
	list[0].contact.append({"universeId": "outro", "x": 0, "y": 0, "radius": 1})
	fake.on("GET /multiverse/incursions", {"status": 200, "body": list})
	fake.on("GET /multiverse/universes", {"status": 200, "body": [{"id": "aqui", "isCurrent": true, "kind": "branch"}, {"id": "outro", "kind": "foreign"}]})
	var app = await S.T.make_app(tree, fake)
	var node = app.incursion_sky
	check(await wait_until(func(): return not node.seen.is_empty()), "a incursão do servidor chega ao céu")
	eq([node.seen.get("other"), node.seen.get("zone")], ["outro", Vector3(4.5, 4.5, 16.0)], "lida do universo aberto")
	app.ambience.set_muted(true)
	node._process(0.1)
	check(not node._hum.playing, "mudo, o ronco cala")
	app.queue_free()
	var none = await S.city_app(tree)
	check(none.incursion_sky.seen.is_empty() and not none.incursion_sky.is_processing(), "servidor sem a rota: céu de sempre")
	none.queue_free()


func test_only_the_incursion_of_the_open_universe_breaks_this_sky() -> void:
	var fake = S.transport()
	_tell(fake, true)
	var list := RiftStep.body(0.7, 0.4)
	list[0].universes = ["a", "b"]
	var here := func(open: String) -> void:
		fake.on("GET /multiverse/universes", {"status": 200, "body": ["a", "b", "c"].map(func(id): return {"id": id, "isCurrent": id == open, "kind": "foreign", "name": id, "nowMs": 0})})
	fake.on("GET /multiverse/incursions", {"status": 200, "body": list})
	here.call("c")
	var app = await S.T.make_app(tree, fake)
	app.crossed.connect(func(arrival): arrival.passage.queue_free())
	var node = app.incursion_sky
	check(await wait_until(func(): return node._universe == "c"), "o céu sabe onde está")
	check(node.seen.is_empty() and not node.is_processing(), "A e B colidem: o céu de C fica inteiro")
	here.call("a") # o motor trocou o universo aberto, sem mundo novo no menu
	await node.ask()
	eq(node.seen.get("other"), "b", "em A, vem B")
	here.call("b")
	await node.ask()
	eq(node.seen.get("other"), "a", "quem passou para B vê A")
	here.call("c")
	await node.ask()
	eq([node.seen, node.ending], [{}, ""], "de volta a C, some sem fim nenhum")
	here.call("a")
	await node.ask()
	here.call("c") # fugiu do fim: ele aparece no céu de onde se chegou
	list[0].merge({"endedMs": 5, "outcomeKind": "Destroyed"}, true)
	await node.ask()
	eq(node.ending, "shatter", "quem fugiu vê o fim do universo que deixou")
	app.queue_free()


func test_every_shader_of_the_incursion_compiles() -> void:
	for code in [Rift.SHADER, City.SHADER, preload("res://Scenes/render/rift_debris.gd").SHADER]:
		var shader := Shader.new()
		shader.code = code
		check(not shader.get_shader_uniform_list().is_empty(), "shader com erro: " + code.left(60))


func test_the_street_view_has_people_ahead_and_nobody_in_the_face() -> void:
	var north := Vector3(0.0, 0.53, -0.85)
	var m := RiftStep.Grid.units(1.0)
	var houses := [AABB(Vector3(8, 0, -14), Vector3(4, 3, 4)), AABB(Vector3(14, 0, -14), Vector3(4, 3, 4))]
	var people := range(5).map(func(i: int) -> Vector3: return Vector3(11.5 + i * 0.5, 0.0, -6.0))
	var spot := RiftStep.street_spot(north, [], houses, people)
	var ahead := people.filter(func(p: Vector3) -> bool: return p.z < spot.z and p.distance_to(spot) >= 6.0 * m and p.distance_to(spot) < 12.0 * m)
	check(ahead.size() >= 4, "gente de 6 a 12 m à frente: %s" % [spot])
	check(people.all(func(p: Vector3) -> bool: return p.distance_to(spot) >= 4.0 * m), "ninguém a menos de 4 m")


func test_idle_people_look_at_the_broken_sky_and_only_then() -> void:
	await tree.process_frame # o jogo do teste anterior sai de cena, e com ele o céu dele
	eq(RiftStep.NpcActor.sky_omen, Vector4.ZERO, "sair do jogo no meio de uma incursão não deixa ninguém olhando para o céu")
	var app = await S.city_app(tree)
	var actor = preload("res://Scenes/npc_actor.gd").new()
	app.world_view.add_child(actor)
	actor.setup(4, Vector2i(3, 3), 5, null)
	var up := func() -> float:
		var most := 0.0
		for i in 120:
			actor.animate(0.1)
			most = minf(most, actor._head.rotation.x)
		return most
	check(up.call() > -0.1, "céu de sempre: ninguém olha para cima")
	RiftStep.NpcActor.sky_omen = Vector4(0.0, 0.53, 0.85, 1.0)
	check(up.call() < -0.4, "com o céu aberto, levanta os olhos")
	# quem tem para onde se virar, briga, gesticula ou é o próprio jogador não é puxado para o céu
	var busy := {
		"conversa": [func(): actor.face_point = Vector3(20, 0, 3), func(): actor.face_point = Vector3.INF],
		"lugar do uso": [func(): actor.rest_yaw = 2.0, func(): actor.rest_yaw = NAN],
		"trabalho junto da parede": [func(): actor.set_action(2, null); actor.work_yaw = 2.0, func(): actor.set_action(5, null); actor.work_yaw = NAN],
		"socializar": [func(): actor.set_action(3, null), func(): actor.set_action(5, null)],
		"guarda": [func(): actor.guarding = true, func(): actor.guarding = false],
		"reação de briga": [func(): actor.combat_reaction = "recoil", func(): actor.combat_reaction = ""],
		"golpe": [func(): actor._strike_until = actor._clock + 99.0, func(): actor._strike_until = -1.0],
		"defesa": [func(): actor.play_defense("block"), func(): actor._defense_from = -1.0],
		"gesto": [func(): actor._gesture = "reach"; actor._gesture_len = 99.0; actor._gesture_from = actor._clock, func(): actor.stop_gesture()],
		"corpo do jogador": [func(): actor.is_self = true, func(): actor.is_self = false],
		"corpo dirigido": [func(): actor.driven = true, func(): actor.driven = false],
	}
	for what in busy:
		actor.rotation.y = 2.0
		busy[what][0].call()
		actor._clock = 10.0 / 0.9 # a vez desta pessoa de olhar
		if what == "golpe":
			actor._strike_until = actor._clock + 99.0
		if what == "defesa":
			actor.play_defense("block")
		if what == "gesto":
			actor._gesture_from = actor._clock
		var yaw: float = actor.rotation.y
		actor._watch_sky("idle", 0.1)
		eq(actor.rotation.y, yaw, "%s: o corpo não se vira para o céu" % what)
		busy[what][1].call()
	# o trabalho começa: o corpo chega à parede e o golpe não espera pelo céu
	actor.set_action(2, null)
	actor.work_yaw = 2.0
	actor.rotation.y = 0.0
	for i in 12:
		actor.animate(0.1)
	check(absf(angle_difference(actor.rotation.y, 2.0)) < 0.06, "quem trabalha junto da parede vira para ela em pouco mais de um segundo")
	actor.set_action(5, null)
	actor.work_yaw = NAN
	# o giro é por tempo: 1 s em 5 ou em 50 passos dá no mesmo
	var turned := []
	for steps: int in [5, 50]:
		actor.rotation.y = 2.0
		for i in steps:
			actor._clock = 10.0 / 0.9
			actor._watch_sky("idle", 1.0 / steps)
		turned.append(actor.rotation.y)
	check(turned[0] < 1.9 and absf(turned[0] - turned[1]) < 0.02, "o giro não depende dos quadros: %s" % [turned])
	app.incursion_sky._finish()
	eq(RiftStep.NpcActor.sky_omen, Vector4.ZERO, "acabou: ninguém mais olha")
	actor.queue_free()
	app.queue_free()


func test_the_wait_line_says_what_the_other_universe_owes_and_can_be_cancelled() -> void:
	var one := {"waiting": false, "days": 9}
	var job := {"jobId": "j1", "stage": "catchingUp", "progress": 0.4, "done": false}
	eq(WaitLine.text_of(one, null), "", "no prazo, nada a dizer")
	eq(WaitLine.text_of(one, job), "O outro universo está alcançando o seu tempo: 40%")
	eq(WaitLine.text_of({"waiting": true, "days": 20}, job), "O outro universo está alcançando o seu tempo: 40% (faltam 20 dias para a colisão)")
	eq(WaitLine.text_of({"waiting": true, "days": 1}, null), "A colisão espera o outro universo alcançar o seu tempo: falta 1 dia")
	for other in [{"stage": "catchingUp", "done": true}, {"stage": "simulating", "done": false}, {}, null, 3]:
		eq(WaitLine.text_of(one, other), "", "não é trabalho desta colisão: %s" % [other])
	var list := RiftStep.body(0.6, 0.9, Vector3(15, 15, 16))
	list[0].waiting = true
	list[0].daysLeft = 20
	var fake = S.transport()
	fake.on("GET /multiverse/incursions", {"status": 200, "body": list})
	fake.on("GET /multiverse/universes", {"status": 200, "body": [{"id": "aqui", "isCurrent": true, "kind": "branch"}, {"id": "outro", "kind": "foreign"}]})
	fake.on("GET /multiverse/jobs/current", {"status": 200, "body": job})
	fake.on("DELETE /multiverse/jobs/j1?playerId=ana", {"status": 200, "body": job})
	var app = await S.T.make_app(tree, fake)
	app.player_hud.player_id = "ana"
	var node = app.incursion_sky
	await node.ask()
	await node.ask()
	var line = node._wait
	check(line.visible and "espera" in line._label.text and not line._cancel.visible, "o que passa num instante não faz a linha piscar: %s" % line._label.text)
	list[0].waiting = false
	await node.ask()
	await node.ask()
	check(line.visible and line._label.text.ends_with("40%"), "um trabalho longo aparece mesmo antes do prazo: %s" % line._label.text)
	list[0].waiting = true
	await node.ask()
	check(line.visible and line._cancel.visible, "a linha aparece, com o cancelar")
	check("40%" in line._label.text and "20 dias" in line._label.text, line._label.text)
	await line.cancel()
	eq(fake.count_calls("DELETE /multiverse/jobs/j1?playerId=ana"), 1)
	fake.on("GET /multiverse/jobs/current", {"status": 404, "body": null})
	list[0].waiting = false
	await node.ask()
	check(not line.visible, "sem nada a dizer, some")
	fake.on("GET /multiverse/incursions", {"status": 200, "body": []})
	await node.ask()
	_run(node, 10.0)
	await tree.process_frame
	check(node._wait == null and not is_instance_valid(line), "acabou a incursão, acabou a linha")
	app.queue_free()


func test_the_light_covers_the_moment_the_engine_decides() -> void:
	var hour := 3600000.0
	eq(IncursionSky.due({"deadline": 10.0 * hour}, 9.0 * hour, 0.0), false, "ainda não é a hora")
	eq(IncursionSky.due({"deadline": 10.0 * hour}, 9.0 * hour, 3.0 * hour), true, "com o mundo correndo, a luz vem um pouco antes")
	eq(IncursionSky.due({"deadline": 10.0 * hour, "days": 1}, 9.0 * hour, 3.0 * hour), true, "o servidor conta o dia que corre como um inteiro até o prazo")
	eq(IncursionSky.due({"deadline": 10.0 * hour, "days": 1, "owing": true}, 11.0 * hour, hour), false, "o outro universo não chega a tempo: o motor vai adiar")
	eq(IncursionSky.due({}, hour, hour), false, "sem prazo, nada")
	var app = await S.city_app(tree)
	app.day_cycle.hold(12.0)
	var node = app.incursion_sky
	var list := RiftStep.body(1.0, 0.99, Vector3(15, 15, 40))
	list[0].deadlineMs = 10.0 * hour
	list[0].daysLeft = 1 # como o servidor, até o prazo
	app.world_ms = 9.0 * hour
	node.hold(list, true)
	_run(node, 1.0)
	eq(node.gather, 0.0, "antes da hora, o céu de sempre")
	app.world_ms = 10.0 * hour
	_run(node, 1.0)
	eq(node.gather, 1.0, "na hora, a luz toma o céu e fica enquanto o motor decide")
	node.hold(RiftStep.body(0.0, 1.0, Vector3.ZERO, "Merged"))
	_run(node, 0.1)
	check(node.ending == "merge" and node.gather > 0.8, "o fim começa de dentro da luz, sem apagar antes")
	_run(node, 9.0)
	eq([node.gather, node.is_processing()], [0.0, false], "e ela some com o fim")
	node.hold(list, true)
	_run(node, IncursionSky.GATHER_HOLD + 3.0)
	eq(node.gather, 0.0, "se o motor não decide, a tela não fica branca")
	app.queue_free()


func test_the_light_never_comes_on_in_a_stopped_world_nor_blinks_when_the_engine_postpones() -> void:
	var hour := 3600000.0
	var app = await S.city_app(tree)
	app.day_cycle.hold(12.0)
	var node = app.incursion_sky
	var list := RiftStep.body(1.0, 0.99, Vector3(15, 15, 40))
	list[0].deadlineMs = 10.0 * hour
	list[0].daysLeft = 1
	var peak := func(seconds: float) -> float:
		var most := 0.0
		for i in int(seconds / 0.1):
			_run(node, 0.1)
			most = maxf(most, node.gather)
		return most
	# correndo a uma hora por segundo, a pausa chega pouco antes da hora marcada
	var near := func() -> void:
		app.sky_life.paused = false
		app.world_ms = 7.0 * hour
		node.hold([])
		_run(node, 9.0) # o fim da anterior passa inteiro
		node.hold(list, true)
		_run(node, 1.0)
		app.world_ms = 8.0 * hour
		_run(node, 0.2)
	near.call()
	app.sky_life.paused = true
	eq(peak.call(5.0), 0.0, "pausado antes da hora, a previsão para com o mundo")
	app.world_ms = 11.0 * hour
	eq(peak.call(3.0), 0.0, "nem com a hora já vencida a luz acende num mundo pausado")
	near.call()
	app.player_frame.set_admin_paused(true)
	eq(peak.call(5.0), 0.0, "a pausa que o quadro do jogador já sabe vale antes do próximo status")
	app.player_frame.set_admin_paused(false)
	eq(peak.call(0.5), 0.0, "ao voltar, o tempo parado não conta como tempo andado")

	# relógio daqui adiantado: acende um pouco antes e não volta atrás quando o servidor corrige
	near.call()
	eq(peak.call(3.0), 1.0, "a previsão chega à hora marcada")
	app.world_ms = 8.5 * hour
	_run(node, 2.0)
	eq(node.gather, 1.0, "corrigido o relógio, a luz fica: apagar e acender seria piscar")
	app.sky_life.paused = true
	_run(node, 2.0)
	eq(node.gather, 0.0, "a pausa a apaga")

	# o motor adia, dia após dia: a luz sai uma vez e não volta
	near.call()
	peak.call(3.0)
	var later := list.duplicate(true)
	later[0].deadlineMs = 34.0 * hour
	later[0].waiting = true
	later[0].owing = true
	node.hold(later, true)
	_run(node, 2.0)
	eq(node.gather, 0.0, "adiada, a luz sai")
	for day in 3:
		app.world_ms = (34.0 + 24.0 * day) * hour
		eq(peak.call(1.0), 0.0, "e não pisca a cada dia de espera")
	# quem já esperava sem dever nada tem a sua luz na hora
	later[0].deadlineMs = 200.0 * hour
	later[0].owing = false
	node.hold([])
	_run(node, 9.0)
	node.hold(later, true)
	app.world_ms = 200.0 * hour
	eq(peak.call(1.0), 1.0, "a que esperou e agora vai decidir também é coberta")
	app.queue_free()


## #308: os pedaços saem do chão também na serra; no mundo plano, do zero de sempre.
func test_debris_leaves_from_the_ground_on_a_hill() -> void:
	var kept := [Grid.hills, Grid.hill_nx, Grid.hill_ny, Grid.hill_top]
	Grid.clear_hills()
	eq(Debris.lifts_around(Vector3(50, 0, 50)), Vector4.ZERO, "plano")
	var corners := PackedFloat32Array()
	for z in 101:
		for x in 101:
			corners.append(10.0 + 0.4 * x) # a encosta sobe para leste
	Grid.use_hills(corners.to_byte_array(), 100, 100)
	var lifts: Vector4 = Debris.lifts_around(Vector3(50, 0, 50))
	check(absf(lifts.x - Grid.lift_at(28.0, 28.0)) < 0.001 and lifts.y > lifts.x and is_equal_approx(lifts.x, lifts.z), "cada canto na altura do seu chão: %s" % lifts)
	check(absf((lifts.x + lifts.w) * 0.5 - Grid.lift_at(50.0, 50.0)) < 0.01, "e o meio também")
	Grid.hills = kept[0]
	Grid.hill_nx = kept[1]
	Grid.hill_ny = kept[2]
	Grid.hill_top = kept[3]
