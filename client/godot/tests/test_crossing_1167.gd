extends "res://tests/test_base.gd"
## #1167: quem joga só atravessa pelo meio que tem: a régua dele, a passagem aberta enquanto segura, a desistência na hora, a chegada sem saber
## que dia é e o diário, que não leva a lugar nenhum.

const App := preload("res://Scenes/app.gd")
const Base := preload("res://tests/test_multiverse_695.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const MeansScreen := preload("res://Scenes/multiverse/means_screen.gd")
const CrossingStage := preload("res://Scenes/multiverse/crossing_stage.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const PowerHud := preload("res://Scenes/power/power_hud.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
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
	transport.on("GET /multiverse/known", {"status": 200, "body": [{"id": "filha", "name": "Vila · linha 1", "isCurrent": true, "isHome": false, "memories": []},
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
	var transport = _transport()
	var app = await _play(transport)
	await app.multiverse.offer()
	var key := InputEventKey.new()
	key.pressed = true
	key.keycode = KEY_F6
	app._unhandled_input(key)
	check(await wait_until(func(): return app.multiverse.diary != null), "F6 abre o diário")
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
	check(is_equal_approx((stage.edge.material as ShaderMaterial).get_shader_parameter("force"), stage.force * 0.5), "e a borda pela metade")
	app.settings.shake = true
	stage._shook = 1.0
	stage._grow(0.2)
	check(app.rig.shake_amount > 0.0, "ligado, treme")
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
	transport.on("GET /multiverse/universes", {"status": 200, "body": [Base.HOME, {"id": "nova", "parentId": "filha", "name": "Vila · linha 2", "isCurrent": true, "nowMs": 60 * DAY, "simulatedToMs": 60 * DAY}]})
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


# --- frases ---------------------------------------------------------------------

func test_what_happens_is_said_plainly() -> void:
	eq(Words.stages(STEPS)[0], "Concentração: 8 s · 5 de sono")
	eq(Words.stages(STEPS)[2], "Atravessando: 1,5 s")
	eq(Words.letting_go([]), "", "já não adianta soltar")
	eq(Words.letting_go([{"cause": "giveUp", "injury": 0, "refund": true, "swept": false, "dazeMs": 2000}]), "Soltar agora: deixa você tonto por 2 s e devolve o que pagou.")
	eq(Words.letting_go([{"cause": "giveUp", "injury": 0, "refund": false, "swept": false, "dazeMs": 0}], false), "Soltar agora: não custa nada.", "meio que não cobrou")
	eq(Words.ended({"cause": "giveUp", "injury": 0, "refund": true, "paid": false}), "Você soltou.")
	eq(Words.ended({"cause": "held", "injury": 0, "refund": true}), "Seguraram você. O que pagou voltou.")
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
