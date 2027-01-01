extends "res://tests/test_base.gd"
## #1167: quem joga só atravessa pelo meio que tem: a régua dele, a passagem aberta enquanto segura, a desistência na hora, a chegada sem saber
## que dia é e o diário, que não leva a lugar nenhum.

const App := preload("res://Scenes/app.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const Base := preload("res://tests/test_multiverse_695.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Data := preload("res://Scenes/multiverse/multiverse_data.gd")
const MeansScreen := preload("res://Scenes/multiverse/means_screen.gd")
const CrossingStage := preload("res://Scenes/multiverse/crossing_stage.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const PowerHud := preload("res://Scenes/power/power_hud.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Glow := preload("res://Scenes/multiverse/passage_glow.gd")
const Grid := preload("res://Scenes/grid.gd")
const Climb := preload("res://Scenes/power/power_climb.gd")
const DAY := 86400000
const MEANS := {"id": "fio-das-horas", "name": "Fio das horas", "jump": true, "cross": true}
const STEPS := [{"step": "prepare", "ms": 8000, "costs": ["carrier.sleep:5"], "lightM": 12, "soundM": 0, "tremorM": 0},
	{"step": "open", "ms": 4000, "costs": [], "lightM": 30, "soundM": 60, "tremorM": 15}, {"step": "pass", "ms": 1500, "costs": [], "lightM": 30, "soundM": 0, "tremorM": 0},
	{"step": "arrive", "ms": 6000, "costs": [], "lightM": 20, "soundM": 40, "tremorM": 0}]

var held := true ## a tecla está segurada


func _mine(step: String, more := {}) -> Dictionary:
	return {"passage": "fio", "step": step, "sinceMs": 90 * DAY, "endsMs": 90 * DAY + 4000, "x": 1, "y": 1, "toMs": 60 * DAY, "steps": STEPS,
		"risk": {"difficulty": 8, "success": 0.6, "partial": 0.3, "failure": 0.05, "critical": 0.05, "injury": 20},
		"breaks": [{"cause": "giveUp", "injury": 5, "refund": false, "swept": false, "dazeMs": 0}], "witnesses": []}.merged(more, true)


func _heard(mine: Variant, more := {}) -> Dictionary:
	return {"status": 200, "body": {"atMs": 90 * DAY, "mine": mine, "near": [], "marks": [], "universeId": "filha", "npcId": 7, "leaving": false, "dateKnown": true, "last": null}.merged(more, true)}


func _transport() -> Object:
	var passage: Dictionary = Base.RISK.merged({"reachMs": 40 * DAY, "steps": STEPS}, true)
	var transport = Base.new()._transport([Base.HOME, Base.LINE], passage)
	transport.on("GET /multiverse/known", {"status": 200, "body": [{"id": "filha", "name": "Vila, 1ª mudança", "isCurrent": true, "isHome": false, "memories": []},
		{"id": "mae", "name": "Vila", "isCurrent": false, "isHome": true, "memories": [{"text": "A festa da colheita", "agoMs": 95 * DAY}]}]})
	transport.on("GET /multiverse/crossing", _heard(null))
	transport.on("POST /multiverse/jump", {"status": 200, "body": {"universe": null, "atMs": 60 * DAY, "job": null, "outcome": "preparing", "npcId": 7}})
	transport.on("DELETE /multiverse/crossing", _heard(null, {"last": {"atMs": 90 * DAY, "step": "open", "cause": "giveUp", "injury": 5, "refund": false}}))
	return transport


## O App com alguém conduzido, de corpo na cena.
func _play(transport) -> Node:
	var app := App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	app.player_hud.is_active = true
	app.player_hud.player_id = "eu"
	app.player_hud.npc_id = 7
	app.player_hud.npc_name = "Bia"
	var body := NpcActor.new()
	app.world_view.add_child(body)
	body.setup(7, Vector2i(1, 1), 5, app.labels)
	app.store.npcs[7] = {"id": 7, "obs": {}, "cell": Vector2i(1, 1), "action": 5, "city": "", "look": {}, "target": {}}
	app.world_view.npc_nodes[7] = body
	app.clock_panel.can_control = true # quem joga sozinho também criou o mundo: nem por isso a tela o leva
	return app


func _choose(app) -> Object:
	check(await app.multiverse.open_means(MEANS), "a régua do meio abre")
	var screen = app.multiverse.screen
	check(await wait_until(func(): return not screen.preview.is_empty()), "a prévia chega")
	return screen


## Segura o botão da régua até o motor aceitar.
func _hold(app, transport) -> Object:
	var screen = await _choose(app)
	held = true
	screen.hold(0)
	app.multiverse.stage.holding = func(): return held
	check(await wait_until(func(): return transport.calls.any(func(c): return c.begins_with("POST /multiverse/jump"))), "o pedido saiu")
	return app.multiverse.stage


func _asked(transport, call: String) -> int:
	return transport.calls.filter(func(c): return c.begins_with(call)).size()


# --- nenhum caminho da tela leva a outro tempo ---------------------------------

func test_the_key_and_the_button_open_a_diary_that_leads_nowhere() -> void:
	preload("res://Scenes/play_prefs.gd").use(1.0, false, 1.0, {"timeline": KEY_K}) # #1452: a de antes, F6, é do tempo
	var transport = _transport()
	var app = await _play(transport)
	await app.multiverse.offer()
	var key := InputEventKey.new()
	key.pressed = true
	key.keycode = KEY_K
	app._unhandled_input(key)
	check(await wait_until(func(): return app.multiverse.diary != null), "a tecla abre o diário")
	check(app.multiverse.screen == null, "e não a tela de quem administra")
	var said := Kit.all_text(app.multiverse.diary)
	check("de onde veio" in said and "Há 3 meses e 5 dias: A festa da colheita" in said, said)
	eq(app.multiverse.diary.find_children("*", "Button", true, false).size(), 1, "só há o que fechar")
	app.multiverse.close()
	check(not app.multiverse.active(), "fecha")
	app.pause_menu.time_button.pressed.emit()
	check(await wait_until(func(): return app.multiverse.diary != null), "a pausa também")
	eq(_asked(transport, "POST /multiverse"), 0, "nada foi pedido ao motor")
	app.queue_free()


func test_who_runs_the_world_still_has_it_all_in_the_console() -> void:
	var app = await _play(_transport())
	app.player_hud.is_active = false
	await app.multiverse.offer()
	var button: Array = app.admin_window.find_children("*", "Button", true, false).filter(func(b): return b.text == "Linhas do tempo")
	eq(button.size(), 1)
	button[0].pressed.emit()
	check(await wait_until(func(): return app.multiverse.screen != null), "o console abre a tela inteira")
	check(not app.multiverse.screen is MeansScreen, "a de escolher qualquer dia")
	app.queue_free()


# --- o destino pelo meio --------------------------------------------------------

func test_a_power_that_crosses_opens_its_ruler_instead_of_being_used() -> void:
	var view := PowerHud.new()
	tree.root.add_child(view)
	view.set_view({"powers": [{"id": "fio", "mode": "Active", "effects": ["multiverse.jump:3600"], "usable": true}, {"id": "luz", "mode": "Active", "effects": ["world.light:3"], "usable": true}]})
	eq(view.powers.map(func(p): return [p.id, p.jump, p.cross]), [["fio", true, false], ["luz", false, false]], "quem diz é o efeito, nunca o nome")
	view.queue_free()


func test_what_is_in_the_hands_is_offered_as_a_means() -> void:
	var entries := PlayerHud.menu_entries([{"kind": "crossing", "id": 7, "label": "", "verbs": ["jump"], "resources": [{"resourceId": 7, "quantity": 1, "price": 0}]}], func(_id): return "relógio")
	eq(entries.size(), 1)
	eq([entries[0].text, entries[0].jump, entries[0].cross], ["Concentrar-se em relógio", true, false])


func test_the_ruler_shows_only_what_the_means_reaches_and_what_he_knows() -> void:
	var transport = _transport()
	var app = await _play(transport)
	var screen = await _choose(app)
	eq(screen.ruler.instants, [60 * DAY] as Array[int], "40 dias de alcance: dos três dias gravados, um")
	check(transport.calls.any(func(c): return "/multiverse/timeline" in c and "playerId=eu" in c), "a história é a que ele conhece")
	check(transport.calls.any(func(c): return "/multiverse/preview" in c and "powerId=fio-das-horas" in c), "a prévia é deste poder, e não do melhor")
	check(screen.ruler.dated and "ano 1" in Kit.all_text(screen.instant_box), "quem sabe que dia é lê a data")
	var said := Kit.all_text(screen.passage_box)
	check("75%" in said and "8 de saúde" in said and "Concentração: 8 s" in said, "risco, custo e etapas à vista: %s" % said)
	check(not "Viviam" in Kit.all_text(screen.instant_box), "quantos viviam ele não tem como saber")
	screen.show_tab(1)
	check(await wait_until(func(): return not screen.preview.is_empty()), "a outra aba")
	eq(screen.place_box.get_child_count(), 1, "só a linha que ele conhece, e nunca a em que está")
	app.queue_free()


## #1463: a prévia de uma linha não tem instante (`atMs` nulo), como o motor a manda: a forma gravada a recusava, e ninguém voltava para casa.
func test_the_way_home_is_open_and_says_who_died_where() -> void:
	var transport = _transport()
	var answer := {"universeId": "mae", "atMs": null, "population": 0, "populationNow": 0, "goneCount": 0, "gone": [], "notBornCount": 0, "notBorn": [], "homeId": "mae",
		"passage": Base.RISK.merged({"steps": STEPS}, true), "full": null, "diedIn": "Vila, 1ª mudança"}
	var by_day: Dictionary = transport.routes["GET /multiverse/preview"]
	transport.on("GET /multiverse/preview", func(path): return {"status": 200, "body": answer} if "universeId=" in path else by_day)
	var strict := ApiClient.new(transport)
	var response: Dictionary = await strict._fetch("/multiverse/preview?universeId=mae", "multiverse-preview")
	eq(response.errors, [], "a volta cumpre a forma combinada")
	var diff: Dictionary = await strict._fetch("/multiverse/diff", "multiverse-diff")
	check(not diff.ok, "a forma continua valendo: resposta sem os campos é recusada")
	var app = await _play(transport)
	check(await app.multiverse.open_means({"id": "salto", "name": "Salto", "jump": true, "cross": false}), "abre com um poder que só volta no tempo")
	app.multiverse.data.api = strict # como no jogo: a resposta fora da forma é recusada
	var screen = app.multiverse.screen
	screen.show_tab(1)
	check(await wait_until(func(): return not screen.preview.is_empty()), "a prévia da volta chega")
	check(not screen.go_button.disabled, "dá para ir")
	var said := Kit.all_text(screen.instant_box)
	check("morreu em Vila, 1ª mudança" in said and "voltar para casa" in said, said)
	screen._pick_place(screen.place)
	check(await wait_until(func(): return not screen.preview.is_empty()), "a prévia pedida de novo")
	eq(Kit.all_text(screen.passage_box).count(" vai com "), 1, "a frase do destino anterior não fica em cima")
	app.queue_free()


func test_no_refusal_shows_an_error_number() -> void:
	for status in [0, 200, 401, 403, 404, 409, 500, 503]:
		var said := Data.refusal({"status": status, "body": null})
		check(RegEx.create_from_string("\\d").search(said) == null and said.length() > 30, "%d: %s" % [status, said])
	eq(Data.refusal({"status": 409, "body": {"error": "toMs: longe demais"}}), "Longe demais.", "a frase do servidor continua valendo")


# --- segurar e soltar -----------------------------------------------------------

func test_letting_go_gives_the_body_back_at_once_and_then_says_the_price() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("open")))
	var app = await _play(transport)
	var stage = await _hold(app, transport)
	check(app.multiverse.screen == null and app.player_hud.input_blocked.call(), "a tela saiu e o corpo está preso à passagem")
	check(await wait_until(func(): return "60%" in Kit.all_text(stage.panel)), "o risco é o de agora")
	check("Soltar agora: tira 5 de saúde" in stage.notes.text, stage.notes.text)
	held = false
	check(await wait_until(func(): return not app.player_hud.input_blocked.call(), 3), "soltou: o corpo já anda")
	check(await wait_until(func(): return app.multiverse.stage == null), "a cena se foi")
	eq(_asked(transport, "DELETE /multiverse/crossing"), 1, "o motor soube uma vez")
	check("Você soltou" in app.toasts.history.back() and "5 de saúde" in app.toasts.history.back(), app.toasts.history.back())
	check(app.multiverse.passage == null and app.rig.fx_fov == 0.0, "nada ficou aceso")
	app.queue_free()


func test_letting_go_before_the_engine_answered_still_gives_up() -> void:
	var transport = _transport()
	var app = await _play(transport)
	var stage = CrossingStage.new()
	held = false
	stage.holding = func(): return held
	stage.setup(app, app.multiverse.data, "eu")
	app.add_child(stage)
	stage.prepare("Voltando", Base.RISK, 0)
	check(await wait_until(func(): return stage.gone, 3), "o corpo não espera a resposta")
	eq(_asked(transport, "DELETE /multiverse/crossing"), 0, "ainda não há do que desistir")
	stage.accepted()
	check(await wait_until(func(): return _asked(transport, "DELETE /multiverse/crossing") == 1), "desiste assim que há")
	app.queue_free()


func test_a_passage_that_history_refused_leaves_him_where_he_was() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(null, {"last": {"atMs": 0, "step": "open", "cause": null, "injury": 20, "refund": false}}))
	var app = await _play(transport)
	app.crossed.connect(func(_a): check(false, "não foi a lugar nenhum"))
	await _hold(app, transport)
	check(await wait_until(func(): return app.multiverse.stage == null), "acabou")
	check("A história não cedeu" in app.toasts.history.back() and "20 de saúde" in app.toasts.history.back(), app.toasts.history.back())
	app.queue_free()


func test_comfort_options_quiet_the_camera_and_the_flash() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("open")))
	var app = await _play(transport)
	app.settings = load("res://Scenes/menu/game_settings.gd").new()
	app.settings.shake = false
	app.settings.reduce_flash = true
	app.rig.set_mode(app.rig.THIRD)
	var stage = await _hold(app, transport)
	check(await wait_until(func(): return stage.state.get("mine") != null), "o motor falou")
	for _i in 6:
		stage._shook = 1.0
		stage._grow(0.2)
	check(stage.force > 0.4, "a cena cresceu: %.2f" % stage.force)
	eq(app.rig.shake_amount, 0.0, "sem tremor")
	eq(app.rig.fx_fov, 0.0, "nem a vista se fecha sozinha")
	check(is_equal_approx((stage.edge.material as ShaderMaterial).get_shader_parameter("force"), stage.force * 0.5), "e a borda pela metade")
	app.settings.shake = true
	stage._shook = 1.0
	stage._grow(0.2)
	check(app.rig.shake_amount > 0.0 and app.rig.fx_fov < 0.0, "ligado, treme e se fecha")
	held = false
	app.queue_free()


# --- a chegada ------------------------------------------------------------------

func test_the_engine_takes_him_and_the_date_is_not_told() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("pass")))
	var app = await _play(transport)
	var arrivals: Array = []
	app.crossed.connect(func(arrival): arrivals.append(arrival))
	await _hold(app, transport)
	check(await wait_until(func(): return app.multiverse.passage != null), "o mundo começa a se desfazer")
	held = false # já não há volta
	app.multiverse.passage.undone = 0.999
	await wait_until(func(): return app.multiverse.stage == null)
	transport.on("GET /multiverse/universes", {"status": 200, "body": [Base.HOME, {"id": "nova", "parentId": "filha", "name": "Vila, 2ª mudança", "isCurrent": true, "nowMs": 60 * DAY, "simulatedToMs": 60 * DAY}]})
	transport.on("GET /multiverse/crossing", _heard(_mine("arrive"), {"universeId": "nova", "npcId": 41, "atMs": 60 * DAY, "dateKnown": false}))
	check(await wait_until(func(): return not arrivals.is_empty()), "chegou")
	eq([arrivals[0].npcId, arrivals[0].landed, arrivals[0].dateKnown], [41, true, false])
	check(not "dia 1" in arrivals[0].text and "jornal" in arrivals[0].text, arrivals[0].text)
	eq(_asked(transport, "DELETE /multiverse/crossing"), 0, "soltar depois disso não desiste de nada")
	arrivals[0].passage.queue_free()
	app.queue_free()


func test_the_clock_hides_the_day_until_he_finds_it_out() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(null, {"dateKnown": false}))
	var app = await _play(transport)
	app._update_time_label()
	check("Dia" in app.time_label.text and "Mês" in app.time_label.text, app.time_label.text)
	await app.multiverse.offer()
	check(await wait_until(func(): return not app.date_known), "o motor diz que ele não sabe")
	check("Que dia é hoje?" in app.time_label.text and not "Mês" in app.time_label.text, app.time_label.text)
	var screen = await _choose(app)
	check(not screen.ruler.dated and "Há " in Kit.all_text(screen.instant_box) and not "ano 1" in Kit.all_text(screen.instant_box), "a régua também não conta: %s" % Kit.all_text(screen.instant_box))
	app.multiverse.close()
	transport.on("GET /multiverse/crossing", _heard(null))
	check(await wait_until(func(): return app.date_known, 400), "leu num jornal")
	check("Mês" in app.time_label.text and "dia 1 do mês 4" in app.toasts.history.back(), app.toasts.history.back())
	var asked := _asked(transport, "GET /multiverse/crossing")
	await tree.create_timer(2.4).timeout
	eq(_asked(transport, "GET /multiverse/crossing"), asked, "sabendo, não se pergunta mais")
	app.queue_free()


func test_who_lands_falls_and_gets_up() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("arrive", {"risk": null, "breaks": []})))
	var app = await _play(transport)
	app.multiverse.land()
	var stage = app.multiverse.stage
	check(stage != null and stage.arriving, "a tontura tem cena")
	await tree.process_frame
	check(stage.step_label.size.x >= 200.0 and stage.step_label.size.y < 80.0, "a frase da chegada cabe deitada, e não uma letra por linha: %s" % stage.step_label.size)
	check(not app.player_hud.input_blocked.call(), "quem o prende é o motor, não a tela")
	transport.on("GET /multiverse/crossing", _heard(null))
	check(await wait_until(func(): return app.multiverse.stage == null, 400), "e passa")
	eq(app.rig.fx_fov, 0.0)
	app.queue_free()


func test_without_the_case_there_is_no_node_and_nothing_is_asked() -> void:
	var transport = _transport()
	var app = await _play(transport)
	await app.multiverse.offer()
	await wait_until(func(): return _asked(transport, "GET /multiverse/crossing") > 0)
	await tree.create_timer(0.3).timeout
	var asked: int = transport.calls.size()
	check(app.multiverse.stage == null and app.get_node_or_null("CrossingStage") == null and app.multiverse.screen == null, "nenhum nó")
	await tree.create_timer(1.0).timeout
	eq(transport.calls.slice(asked).filter(func(c): return "/multiverse" in c), [], "nem pedido")
	app.queue_free()


# --- os lugares e os casos difíceis ----------------------------------------------

func test_the_portal_opens_before_the_wall_and_never_through_it() -> void:
	var app = await _play(_transport())
	var actor = app.player_actor()
	actor.position = Vector3(1.5, 0, 1.5) * Grid.CELL
	actor.rotation.y = 0.0 # olha para +z
	var glow := Glow.new(app)
	var from := Vector2(1.5, 1.5)
	var at := func() -> Vector2:
		var spot: Vector3 = glow.spot(actor)
		return Vector2(spot.x, spot.z) / Grid.CELL
	eq(snappedf(at.call().y - from.y, 0.01), snappedf(Grid.units(Glow.AHEAD_M), 0.01), "de caminho livre, à frente")
	var walls: Array = []
	app.world_view.buildings.nodes[900] = Node3D.new()
	app.world_view.add_child(app.world_view.buildings.nodes[900])
	app.world_view.buildings.nodes[900].set_meta("box", AABB(Vector3(-4, 0, -4), Vector3(12, 3, 12)))
	var build := func(rects: Array) -> void:
		app.world_view.buildings.nodes[900].set_meta("solid", rects.map(func(r): return AABB(Vector3(r.position.x, 0, r.position.y) * Grid.CELL, Vector3(r.size.x, 3, r.size.y) * Grid.CELL)))
	var meters := func() -> float: return at.call().distance_to(from) * Grid.cell_meters
	var clear := func() -> bool: # o anel que se desenha, de ponta a ponta, sem entrar em parede
		var middle: Vector2 = at.call()
		var half: Vector2 = from.direction_to(middle).orthogonal() * Glow.RING * Glow.PortalDoor.LOOK.scale * glow.size
		return app.world_view.buildings.nodes[900].get_meta("solid").all(func(wall): return range(-10, 11).all(func(i):
			return not Rect2(wall.position.x, wall.position.z, wall.size.x, wall.size.z).has_point((middle + half * i / 10.0) * Grid.CELL)))
	build.call([Rect2(-2, 1.5 + Grid.units(1.6), 7, 0.1)])
	check(at.call().y < 1.5 + Grid.units(1.6) and meters.call() >= Glow.LEAST_M, "com a parede a 1,6 m, mais perto: %s" % at.call())
	eq(snappedf(at.call().x, 0.01), 1.5, "e ainda à frente")
	build.call([Rect2(-2, 1.5 + Grid.units(0.6), 7, 0.1)])
	check(at.call().y < 1.5 + Grid.units(0.6) and meters.call() >= Glow.LEAST_M, "de cara para ela, vira-se: %s" % at.call())
	check(clear.call(), "e o anel inteiro cabe ao lado dela")
	build.call([Rect2(0, 0, 3, 0.1), Rect2(0, 3, 3, 0.1), Rect2(0, 0, 0.1, 3), Rect2(3, 0, 0.1, 3)])
	check(Rect2(0.1, 0.1, 2.9, 2.9).has_point(at.call()), "num quarto pequeno, dentro dele: %s" % at.call())
	check(clear.call(), "com o anel inteiro dentro do quarto")
	for wide in [1.6, 2.0]: # corredores em que o anel inteiro (2,2 m) não cabe
		var side := Grid.units(wide / 2.0)
		build.call([Rect2(1.5 - side - 0.1, -3, 0.1, 10), Rect2(1.5 + side, -3, 0.1, 10)])
		check(meters.call() >= Glow.LEAST_M and glow.size == Glow.TIGHT, "no corredor de %.1f m, menor: %s" % [wide, glow.size])
		check(clear.call(), "e o anel cabe entre as paredes dele")
	build.call([])
	at.call()
	eq(glow.size, 1.0, "e com espaço, inteira")
	app.queue_free()


## Num mundo com serra o barranco conta como parede: a passagem se abre onde dá para entrar andando; na rampa suave, à frente e no chão dela.
func test_the_portal_opens_where_he_can_walk_in_and_not_up_the_bank() -> void:
	var app = await _play(_transport())
	var actor = app.player_actor()
	actor.rotation.y = 0.0 # olha para +z, morro acima
	var glow := Glow.new(app)
	for rise in [2.0, 0.25]: # metros por célula: barranco e rampa
		var corners := PackedFloat32Array()
		for z in 21:
			for x in 21:
				corners.append(maxf(z - 10.0, 0.0) * rise)
		Grid.use_hills(corners.to_byte_array(), 20, 20)
		actor.position = Vector3(10.5, Grid.lift_at(10.5, 10.0), 10.0) * Grid.CELL
		var at: Vector3 = glow.spot(actor)
		var far := Vector2(at.x - actor.position.x, at.z - actor.position.z).length() / Grid.CELL * Grid.cell_meters
		check(absf(at.y - actor.position.y) <= Grid.units(Glow.STEP_M), "na altura dos pés: %.2f" % (at.y - actor.position.y))
		check(far >= Glow.LEAST_M and absf(at.y - Grid.lift_at(at.x, at.z)) < 0.01, "a %.1f m e no chão" % far)
		eq(absf(at.x - actor.position.x) < 0.01 and at.z > actor.position.z, rise < 1.0, "só a rampa deixa abrir à frente")
	Grid.clear_hills()
	app.queue_free()


## Na casa de um lote alto o boneco é filho dela, e a altura dele é a do piso dela; no telhado, o chão é a telha, e além da beira não se entra andando.
func test_the_portal_opens_on_the_floor_he_stands_on() -> void:
	var app = await _play(_transport())
	var actor = app.player_actor()
	var glow := Glow.new(app)
	var lot := Node3D.new()
	app.add_child(lot)
	lot.position.y = 2.5
	actor.reparent(lot, false)
	actor.position = Vector3(1.5, 0.2, 1.5) * Grid.CELL
	actor.rotation.y = 0.0 # olha para +z
	app.stage.active = true
	eq(snappedf(glow.spot(actor).y, 0.001), snappedf(2.5 + 0.2 * Grid.CELL, 0.001), "dentro de casa, no piso do patamar dela")
	app.stage.active = false
	actor.reparent(app.world_view, false)
	actor.position = Vector3(1.5, 0, 1.5) * Grid.CELL
	Glow.PortalDoor.layer_of(app) # liga os poderes à cena
	var powers = app.world_view.npcs.powers
	powers.roof_at = func(at: Vector3) -> float: return 3.0 if at.z < 1.6 * Grid.CELL else NAN
	eq(glow.spot(actor).y, 0.0, "ao lado da casa, no chão")
	powers.brace(actor, 0.05)
	actor.power.climb = Climb.new()
	actor.power.climb.mode = Climb.ROOF
	var at: Vector3 = glow.spot(actor)
	eq(at.y, 3.0, "no telhado, na telha")
	check(at.z < 1.6 * Grid.CELL and Vector2(at.x - actor.position.x, at.z - actor.position.z).length() / Grid.CELL * Grid.cell_meters >= Glow.LEAST_M, "sem passar da beira: %s" % at)
	actor.power.climb = null
	app.queue_free()


func test_leaving_the_body_leaves_the_doubt_with_it() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(null, {"dateKnown": false}))
	var app = await _play(transport)
	await app.multiverse.offer()
	check(await wait_until(func(): return not app.date_known), "ele não sabe")
	app.player_hud.is_active = false
	app.player_released()
	check(app.date_known and "Mês" in app.time_label.text, "quem só assiste lê a data: %s" % app.time_label.text)
	app.player_hud.is_active = true
	transport.on("GET /multiverse/crossing", _heard(null, {"dateKnown": false}))
	app.multiverse.watch_date()
	check(await wait_until(func(): return not app.date_known, 400), "o mesmo corpo de novo")
	app.player_hud.npc_id = 8 # trocou de corpo sem largar
	transport.on("GET /multiverse/crossing", _heard(null, {"npcId": 8}))
	check(await wait_until(func(): return app.date_known, 400), "o outro sabe")
	check(not app.toasts.history.any(func(said): return "Agora você sabe" in said), "e não descobriu nada: %s" % [app.toasts.history])
	app.queue_free()


## #1361: quem morre em plena corrida: a câmera fica com o corpo, e só depois sobe ao mapa.
func test_who_dies_keeps_the_camera_for_a_moment() -> void:
	var app = await _play(_transport())
	app.rig.set_mode(app.rig.THIRD)
	app.player_hud._lost("Elias morreu de uma batida.", true)
	var held = app.rig.following
	app.world_view.npcs.on_removed(app.player_hud.npc_id) # o motor tira o morto da lista dos vivos
	app.director.step(0.0)
	check(held != null and is_instance_valid(held) and app.rig.following == held, "presa ao lugar em que ele caiu")
	check(not app.player_hud.is_active and app.rig.mode == app.rig.THIRD, "a câmera não salta para o mapa: %s" % app.rig.mode)
	check(not app.rig.cursor_captured, "o mouse volta para quem joga")
	app._leave_body()
	eq(app.rig.mode, app.rig.ISO, "depois, o mapa")
	app.player_hud.is_active = true
	app.rig.set_mode(app.rig.THIRD)
	app._leave_body()
	eq(app.rig.mode, app.rig.THIRD, "quem já entrou noutro corpo fica com ele")
	app.player_hud._lost("Você saiu.")
	eq(app.rig.mode, app.rig.ISO, "quem sai por vontade vai direto")
	app.queue_free()


## #1361: nesses segundos quem jogava passa a seguir outra pessoa: a câmera é dela, e o tempo de quem morreu não a arranca de lá.
func test_who_follows_another_after_dying_is_not_pulled_away() -> void:
	var app = await _play(_transport())
	var other := NpcActor.new()
	app.world_view.add_child(other)
	other.setup(9, Vector2i(4, 4), 5, app.labels)
	app.world_view.npc_nodes[9] = other
	app.rig.set_mode(app.rig.THIRD)
	app.player_hud._lost("Elias morreu de uma batida.", true)
	app.follow(app.Registry.ref(app.Registry.PERSON, 9))
	app._step_fallen(0.1)
	check(app._fallen == null, "o lugar de quem morreu se vai")
	app._step_fallen(app.FELL_S + 1.0)
	check(app.rig.following == other, "e a câmera fica com quem ele escolheu")
	eq(app.rig.mode, app.rig.ISO, "no mapa, como todo espectador")
	app.queue_free()


## #1361: morrer de novo nesses segundos: o tempo e o lugar são os da segunda queda. Sair do jogo não deixa nada para trás.
func test_dying_again_starts_the_moment_over() -> void:
	var app = await _play(_transport())
	app.set_process(false)
	app.rig.set_mode(app.rig.THIRD)
	app.player_hud._lost("Elias morreu de uma batida.", true)
	app._step_fallen(app.FELL_S - 0.5)
	app.world_view.npc_nodes[7].position = Vector3(6, 0, 2)
	app.player_hud.is_active = true
	app.player_hud.npc_id = 7
	app.rig.set_mode(app.rig.THIRD)
	app.player_hud._lost("Elias morreu de uma batida.", true)
	check(app.rig.following == app._fallen and app._fallen.position.is_equal_approx(Vector3(6, 0, 2)), "o lugar novo: %s" % app._fallen.position)
	app._step_fallen(1.0)
	check(app._fallen != null and app.rig.mode == app.rig.THIRD, "e o tempo inteiro")
	app._step_fallen(app.FELL_S)
	check(app._fallen == null and app.rig.mode == app.rig.ISO, "depois, o mapa")
	app.player_hud.is_active = true
	app.rig.set_mode(app.rig.THIRD)
	app.player_hud._lost("Elias morreu de uma batida.", true)
	tree.root.remove_child(app)
	check(app._fallen == null, "ao sair do mundo, nada fica")
	eq(preload("res://Scenes/render/arm_veil.gd").told(), 0.0, "nem a copa aberta")
	app.queue_free()


func test_the_pause_and_the_wait_do_not_tell_the_hidden_date() -> void:
	var transport = _transport()
	var app = await _play(transport)
	app.clock_panel.status = {"year": 0, "atMs": 0, "isPaused": true}
	app.set_date_known(false)
	await app.pause_menu.open()
	eq(app.pause_menu.world_line.text, "", "nem o ano")
	app.pause_menu.visible = false
	app.set_date_known(true)
	transport.on("GET /multiverse/crossing", _heard(null, {"leaving": true}))
	transport.on("GET /multiverse/jobs/current", {"status": 200, "body": {"jobId": "j", "universeId": "mae", "stage": "simulating", "fromMs": 0, "atMs": 60 * DAY, "toMs": 90 * DAY, "progress": 0.5,
		"done": false, "failed": false, "entered": false, "partial": false, "error": "", "npcId": 7}})
	app.multiverse._cover_up()
	app.multiverse._await_other_side("filha", "eu")
	check(await wait_until(func(): return "50%" in Kit.all_text(app.multiverse.passage)), "diz o andamento: %s" % Kit.all_text(app.multiverse.passage))
	check(not "mês" in Kit.all_text(app.multiverse.passage), "e não a data de lá: %s" % Kit.all_text(app.multiverse.passage))
	app.multiverse.passage.queue_free()
	app.queue_free()


func test_a_stopped_clock_stops_the_bar() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("open", {"endsMs": 90 * DAY + 400})))
	var app = await _play(transport)
	var stage = await _hold(app, transport)
	check(await wait_until(func(): return stage.state.get("mine") != null), "o motor falou")
	app.clock_panel.status = {"isPaused": false}
	app.player_hud.paused = true
	stage._heard_ms = Time.get_ticks_msec() - 200
	eq(stage.share(), 0.0, "parado, não anda")
	stage._grow(0.1)
	check("parado" in stage.step_label.text, stage.step_label.text)
	app.player_hud.paused = false
	check(stage.share() > 0.0, "correndo, anda")
	eq(app.player_hud.clock_state(), "running", "e o jogo não diz que há um menu aberto")
	held = false
	app.queue_free()


func test_a_paused_world_refuses_and_says_so() -> void:
	var transport = _transport()
	transport.on("POST /multiverse/jump", {"status": 409, "body": {"error": "O mundo está parado por quem o administra. A passagem só se abre com o tempo correndo."}})
	var app = await _play(transport)
	(await _choose(app)).hold(0)
	check(await wait_until(func(): return app.multiverse.stage == null), "não fica fingindo")
	check("parado" in app.toasts.history.back(), app.toasts.history.back())
	app.queue_free()


func test_losing_the_body_is_not_the_world_going_silent() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("prepare")))
	var app = await _play(transport)
	var stage = await _hold(app, transport)
	check(await wait_until(func(): return stage.state.get("mine") != null), "o motor falou")
	var gone := {"status": 404, "body": {"error": "Este mundo não tem linhas do tempo, ou você não conduz ninguém."}}
	transport.on("GET /multiverse/crossing", gone) # morreu no meio do preparo
	check(await wait_until(func(): return app.multiverse.stage == null), "acaba já, sem esperar o silêncio")
	eq(app.toasts.history.back(), CrossingStage.LOST)
	eq(app.rig.fx_fov, 0.0, "e nada fica aceso")
	transport.on("DELETE /multiverse/crossing", {"status": 409, "body": {"error": "Só desiste quem conduz alguém neste universo."}})
	transport.on("GET /multiverse/crossing", _heard(_mine("prepare")))
	stage = await _hold(app, transport)
	check(await wait_until(func(): return stage.state.get("mine") != null), "outra vez")
	transport.on("GET /multiverse/crossing", gone)
	var whys: Array = []
	stage.over.connect(func(why): whys.append(why))
	stage.let_go()
	check(await wait_until(func(): return app.multiverse.stage == null), "soltando, também")
	eq(whys, [CrossingStage.LOST])
	app.queue_free()


func test_any_key_that_presses_the_button_also_holds_it() -> void:
	for code in [KEY_KP_ENTER, KEY_ENTER, KEY_SPACE]:
		var press := InputEventKey.new()
		press.keycode = code
		press.pressed = true
		Input.parse_input_event(press)
		Input.flush_buffered_events()
		eq(CrossingStage.pressing(), code, "a tecla %d" % code)
		check(CrossingStage.is_held(code), "segurada")
		var release: InputEventKey = press.duplicate()
		release.pressed = false
		Input.parse_input_event(release)
		Input.flush_buffered_events()
		check(not CrossingStage.is_held(code), "e solta")
	check(not CrossingStage.is_held(CrossingStage.PAD), "sem controle, o botão A não segura nada")


func test_the_speed_he_had_comes_back_after_the_passage() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("prepare")))
	transport.on("POST /players/eu/speed", {"status": 200, "body": {"speed": 60, "rhythm": "RealTime", "timeScale": 1.0}})
	var app = await _play(transport)
	app.player_hud.time_view = {"speed": 60}
	var stage = await _hold(app, transport)
	check(await wait_until(func(): return stage.state.get("mine") != null), "o motor falou")
	eq(_asked(transport, "POST /players/eu/speed"), 0, "durante a passagem é 1×")
	held = false
	check(await wait_until(func(): return _asked(transport, "POST /players/eu/speed") == 1), "desistiu: volta a 60×")
	eq(transport.bodies["POST /players/eu/speed"][0].speed, 60)
	transport.on("GET /multiverse/crossing", _heard(null))
	app.multiverse.land(60)
	check(await wait_until(func(): return _asked(transport, "POST /players/eu/speed") == 2, 400), "e do outro lado também, passada a tontura")
	app.player_hud.time_view = {"speed": 1}
	app.multiverse.land()
	check(await wait_until(func(): return app.multiverse.stage == null, 400), "chega de novo")
	eq(_asked(transport, "POST /players/eu/speed"), 2, "quem ia a 1× fica como estava")
	app.queue_free()


func test_the_risk_for_the_body_is_read_and_goes_with_the_request() -> void:
	var transport = _transport()
	transport.on("POST /multiverse/jump", {"status": 409, "body": {"error": "conflict: seenDeathPercent: o risco de morrer subiu para 60%"}})
	var app = await _play(transport)
	var screen = await _choose(app)
	screen.preview.passage.price = {"costs": [], "strain": 0, "health": 12, "dangerous": true, "deathPercent": 25.0, "harms": [], "wearPerDay": 0}
	var said := " ".join(PackedStringArray(Words.price(screen.preview.passage)))
	check("25% de chance de morrer" in said and "tira 12 de saúde" in said and "Custa ao todo" in said, said)
	screen.hold(0)
	check(await wait_until(func(): return app.multiverse.stage == null), "o risco subiu: não vai")
	eq(transport.bodies["POST /multiverse/jump"][0].seenDeathPercent, 25.0)
	eq(app.toasts.history.back(), "O risco de morrer subiu para 60%.")
	app.queue_free()


# --- frases ---------------------------------------------------------------------

func test_what_happens_is_said_plainly() -> void:
	eq(Words.stages(STEPS)[0], "Concentração: 8 s · 5 de sono")
	eq(Words.stages(STEPS)[2], "Atravessando: 1,5 s")
	eq(Words.letting_go([]), "", "já não adianta soltar")
	eq(Words.letting_go([{"cause": "giveUp", "injury": 0, "refund": true, "swept": false, "dazeMs": 2000}]), "Soltar agora: deixa você tonto por 2 s e devolve o que pagou.")
	eq(Words.letting_go([{"cause": "giveUp", "injury": 0, "refund": false, "swept": false, "dazeMs": 0}], false), "Soltar agora: não custa nada.", "meio que não cobrou")
	eq(Words.ended({"cause": "giveUp", "injury": 0, "refund": true, "paid": false}), "Você soltou.")
	eq(Words.ended({"cause": "held", "injury": 0, "refund": true}), "Seguraram ou derrubaram você. O que pagou voltou.")
	eq(Words.witnesses([{"name": "Rui", "doing": "watch"}, {"name": null, "doing": "approach"}, {"name": null, "doing": "watch"}]),
		["Alguém vem na sua direção.", "Rui e alguém estão olhando."] as Array[String])


# --- a passagem de outra pessoa ------------------------------------------------

func _near(step: String, more := {}) -> Dictionary:
	return {"npcId": 9, "step": step, "sinceMs": 90 * DAY, "endsMs": 90 * DAY + 100, "x": 3, "y": 1, "lightM": 30, "soundM": 60, "tremorM": 15, "sense": "light"}.merged(more, true)


func _someone(app, id: int, cell: Vector2i) -> Node:
	var body := NpcActor.new()
	app.world_view.add_child(body)
	body.setup(id, cell, 5, app.labels)
	app.store.npcs[id] = {"id": id, "obs": {}, "cell": cell, "action": 5, "city": "", "look": {}, "target": {}}
	app.world_view.npc_nodes[id] = body
	return body


func _stage_event(npc: int) -> Dictionary:
	return {"kind": load("res://Scenes/multiverse/multiverse_gate.gd").PASSAGE_STAGE, "involved": {"subjectId": npc}}


func test_who_stands_near_sees_somebody_elses_passage() -> void:
	var transport := _transport()
	var app = await _play(transport)
	_someone(app, 9, Vector2i(3, 1))
	app.multiverse.note(_stage_event(7))
	app.multiverse.note({"kind": 1, "involved": {"subjectId": 9}})
	check(app.multiverse.watch == null, "a própria passagem e os outros acontecimentos não acordam nada")
	transport.on("GET /multiverse/crossing", _heard(null, {"near": [_near("open")]}))
	app.multiverse.note(_stage_event(9))
	var watch = app.multiverse.watch
	check(watch != null and await wait_until(func(): return watch.people.has(9) and watch.people[9].glow._portal != 0), "a aura e a passagem aparecem no outro corpo")
	eq(app.power_layer.active(), 2)
	check(app.multiverse.holds_body() == false and not app.multiverse.busy(), "e quem só olha continua solto")
	transport.on("GET /multiverse/crossing", _heard(null))
	check(await wait_until(func(): return app.multiverse.watch == null, 6000), "acabou: some o nó e param os pedidos")
	eq(app.power_layer.active(), 0)
	app.queue_free()


func test_two_people_can_open_a_passage_side_by_side() -> void:
	var transport := _transport()
	var app = await _play(transport)
	var one = _someone(app, 9, Vector2i(3, 1))
	var other = _someone(app, 10, Vector2i(5, 1))
	transport.on("GET /multiverse/crossing", _heard(null, {"near": [_near("prepare"), _near("prepare", {"npcId": 10, "x": 5})]}))
	app.multiverse.note(_stage_event(9))
	check(await wait_until(func(): return one.power != null and other.power != null), "os dois corpos se concentram")
	await tree.process_frame
	check(one.power != null and other.power != null, "sem um apagar o outro")
	app.queue_free()


func test_who_only_heard_it_is_not_told_who_it_was() -> void:
	var transport := _transport()
	var app = await _play(transport)
	_someone(app, 9, Vector2i(3, 1))
	transport.on("GET /multiverse/crossing", _heard(null, {"near": [_near("open", {"npcId": null, "sense": "sound"})]}))
	app.multiverse.note(_stage_event(9))
	check(await wait_until(func(): return "estrondo" in "".join(app.toasts.history)), "ele ouve")
	check(app.power_layer == null or app.power_layer.active() == 0, "e nada se desenha")
	app.queue_free()


func test_comfort_options_quiet_the_tremor_of_others_too() -> void:
	var transport := _transport()
	var app = await _play(transport)
	_someone(app, 9, Vector2i(3, 1))
	app.settings = load("res://Scenes/menu/game_settings.gd").new()
	app.settings.shake = false
	app.rig.set_mode(app.rig.THIRD)
	transport.on("GET /multiverse/crossing", _heard(null, {"near": [_near("open")]}))
	app.multiverse.note(_stage_event(9))
	check(await wait_until(func(): return app.multiverse.watch != null and app.multiverse.watch.people.has(9)), "ele percebe")
	var watch = app.multiverse.watch
	for _i in 6:
		watch._shook = 1.0
		watch._grow(0.2)
	eq(app.rig.shake_amount, 0.0, "sem tremor")
	app.settings.shake = true
	watch._shook = 1.0
	watch._grow(0.2)
	check(app.rig.shake_amount > 0.0, "ligado, o chão treme perto dela")
	app.queue_free()


func test_who_dies_of_a_fall_when_leaving_reads_why() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", {"status": 404, "body": {"error": "Este mundo não tem linhas do tempo, ou você não conduz ninguém."}})
	transport.on("GET /multiverse/jobs/current", {"status": 200, "body": {"jobId": "j", "universeId": "mae", "stage": "refused", "fromMs": 0, "atMs": 0, "toMs": 0, "progress": 0,
		"done": true, "failed": true, "entered": false, "partial": false, "error": "npcId: Bia morreu da queda antes de partir. A passagem se fechou.", "npcId": 7}})
	var app = await _play(transport)
	app.multiverse._cover_up()
	var end: Dictionary = await app.multiverse._await_other_side("filha", "eu")
	eq(app.multiverse._why(end), "Bia morreu da queda antes de partir. A passagem se fechou.", "o motivo, não o corpo perdido nem um erro qualquer")
	end.stage = "failed"
	check("Algo deu errado" in app.multiverse._why(end), "um defeito não se lê a quem joga")
	app.multiverse.passage.queue_free()
	app.queue_free()
