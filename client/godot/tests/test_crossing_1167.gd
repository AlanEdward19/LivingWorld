extends "res://tests/test_base.gd"
## #1167/#1453: quem joga só atravessa pelo meio que tem: a escolha em passos, o corpo que se concentra depois de um toque, a desistência na hora, o mundo que
## corre em volta dele, a chegada sem saber que dia é e o diário, que não leva a lugar nenhum.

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


## Escolhe ir e espera o pedido chegar ao motor.
func _hold(app, transport) -> Object:
	var screen = await _choose(app)
	screen.go()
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
	check("75%" in said and "8 de saúde" in said and "14 segundos" in said, "risco, preço e quanto demora: %s" % said)
	check(not "Concentração" in said and not "linha" in Kit.all_text(screen).to_lower() and not "régua" in Kit.all_text(screen).to_lower(), "sem jargão: %s" % Kit.all_text(screen))
	check(not "Viviam" in Kit.all_text(screen.instant_box), "quantos viviam ele não tem como saber")
	eq(screen.place_box.get_children().map(func(b): return b.text), ["Voltar ao presente"], "só o que ele conhece, e nunca onde está")
	screen.place_box.get_child(0).pressed.emit()
	check(await wait_until(func(): return not screen.preview.is_empty()), "e o presente também tem prévia")
	screen.next()
	eq(screen.heading.text, "Voltar ao presente")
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
	check(await wait_until(func(): return not screen.places.is_empty()), "a casa está entre as escolhas")
	screen._pick_place(screen.places[0])
	check(await wait_until(func(): return not screen.preview.is_empty()), "a prévia da volta chega")
	check(not screen.go_button.disabled, "dá para ir")
	var said := Kit.all_text(screen.instant_box)
	check("morreu em Vila, 1ª mudança" in said and "voltar para casa" in said, said)
	app.queue_free()


func test_no_refusal_shows_an_error_number() -> void:
	for status in [0, 200, 401, 403, 404, 409, 500, 503]:
		var said := Data.refusal({"status": status, "body": null})
		check(RegEx.create_from_string("\\d").search(said) == null and said.length() > 30, "%d: %s" % [status, said])
	eq(Data.refusal({"status": 409, "body": {"error": "toMs: longe demais"}}), "Longe demais.", "a frase do servidor continua valendo")
	check(not "nada mudou" in Data.refusal({"status": 500, "body": null}), "não promete o que não sabe")
	var erased := Data.refusal({"status": 500, "body": null}, "apagar a linha")
	check("apagar a linha" in erased and not "passagem" in erased, "fala do que se pediu: %s" % erased)


## #1463: quem não tem mais com que voltar lê onde está a marca e quando ela se abre; e só lê que «pode voltar» quem pode.
func test_the_way_home_is_told_with_place_and_time() -> void:
	var cal := {"hours": 24, "days": 30, "months": 12}
	var soon: String = Words.way_home(Vector2i(0, 0), Vector2i(0, -100), 1.0, 2 * 24 * 3600000, cal)
	check("a 100 m daqui, ao norte" in soon and "2 dias" in soon, soon)
	var here: String = Words.way_home(Vector2i(5, 5), Vector2i(5, 6), 1.0, 0, cal)
	check("bem aqui" in here and "Pise nela" in here, here)
	check(not "voltar para casa" in Words.other_self("Ana", "Vila", false) and "voltar para casa" in Words.other_self("Ana", "Vila", true), "só diz que pode a quem pode")


# --- concentrar-se e desistir -----------------------------------------------------------

func test_giving_up_gives_the_body_back_at_once_and_then_says_the_price() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("open")))
	var app = await _play(transport)
	var stage = await _hold(app, transport)
	check(app.multiverse.screen == null and app.player_hud.input_blocked.call(), "a tela saiu e o corpo está preso à passagem")
	check(await wait_until(func(): return "60%" in stage.ring.risk_label.text), "o risco é o de agora")
	eq(stage.ring.hint.text, "Esc: desistir (tira 5 de saúde e o que pagou se perde)", "a tecla e o que ela custa, sempre à vista")
	stage._input(_press(KEY_W))
	check(not stage.gone, "com o caminho a abrir-se já custa: uma tecla esbarrada não desiste")
	stage._input(_press(KEY_ESCAPE))
	check(await wait_until(func(): return not app.player_hud.input_blocked.call(), 3), "desistiu: o corpo já anda")
	check(await wait_until(func(): return app.multiverse.stage == null), "a cena se foi")
	eq(_asked(transport, "DELETE /multiverse/crossing"), 1, "o motor soube uma vez")
	check("Você desistiu" in app.toasts.history.back() and "5 de saúde" in app.toasts.history.back(), app.toasts.history.back())
	check(app.multiverse.passage == null and app.rig.fx_fov == 0.0, "nada ficou aceso")
	app.queue_free()


func _press(key: int) -> InputEventKey:
	var event := InputEventKey.new()
	event.keycode = key
	event.physical_keycode = key
	event.pressed = true
	return event


func test_nothing_needs_to_be_held_and_walking_away_gives_up() -> void:
	old_keys()
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("prepare")))
	var app = await _play(transport)
	var stage = await _hold(app, transport)
	check(await wait_until(func(): return stage.state.get("mine") != null), "o motor falou")
	stage.notification(Node.NOTIFICATION_APPLICATION_FOCUS_OUT)
	await tree.create_timer(0.3).timeout
	check(not stage.gone, "sem tecla apertada, o corpo segue concentrado")
	eq(stage.ring.spans.map(func(s): return s.step), ["prepare", "open", "pass"], "o anel tem uma parte por etapa")
	stage._input(_press(KEY_W))
	check(stage.gone, "andar enquanto se concentra desiste")
	check(stage.ring.broken(), "e o anel se parte à vista")
	app.queue_free()


func test_giving_up_before_the_engine_answered_still_gives_up() -> void:
	var transport = _transport()
	var app = await _play(transport)
	var stage = CrossingStage.new()
	stage.setup(app, app.multiverse.data, "eu")
	app.add_child(stage)
	stage.prepare(Base.RISK)
	stage.let_go()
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
	check("Não funcionou desta vez" in app.toasts.history.back() and "20 de saúde" in app.toasts.history.back(), app.toasts.history.back())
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
	app.queue_free()


# --- a chegada ------------------------------------------------------------------

func test_the_engine_takes_him_and_the_date_is_not_told() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("pass")))
	var app = await _play(transport)
	var arrivals: Array = []
	app.crossed.connect(func(arrival): arrivals.append(arrival))
	app.player_actor()._set_cloth(Color("6b4a2f"))
	app.player_actor().apply_outfit({"kind": "work", "color": "#7a5a3a", "dirt": 0, "condition": 100})
	await _hold(app, transport)
	check(await wait_until(func(): return app.multiverse.passage != null), "o mundo começa a correr")
	check(app.multiverse.rewind != null and not app._ui.visible, "o mundo corre em volta do corpo, sem nada por cima")
	var reel = app.world_view.npcs.clock
	var from: float = reel.tick
	await tree.create_timer(0.4).timeout
	check(reel.tick < from, "para trás")
	app.multiverse.passage.skip()
	await wait_until(func(): return app.multiverse.stage == null)
	transport.on("GET /multiverse/universes", {"status": 200, "body": [Base.HOME, {"id": "nova", "parentId": "filha", "name": "Vila, 2ª mudança", "isCurrent": true, "nowMs": 60 * DAY, "simulatedToMs": 60 * DAY}]})
	transport.on("GET /multiverse/crossing", _heard(_mine("arrive"), {"universeId": "nova", "npcId": 41, "atMs": 60 * DAY, "dateKnown": false}))
	check(await wait_until(func(): return not arrivals.is_empty()), "chegou")
	eq([arrivals[0].npcId, arrivals[0].landed, arrivals[0].dateKnown], [41, true, false])
	check(not "dia 1" in arrivals[0].text and "jornal" in arrivals[0].text, arrivals[0].text)
	eq([arrivals[0].line.title, arrivals[0].line.back], ["Outro tempo", "Para voltar ao presente, use Fio das horas outra vez."], "a linha da chegada")
	check("Você quis voltar" in arrivals[0].line.change and "jornal" in arrivals[0].line.change, "diz o que ele quis, não onde caiu: %s" % arrivals[0].line.change)
	var back: Dictionary = app.multiverse._line({"atMs": 90 * DAY}, {"kind": "enter", "home": true, "asPlayer": true}, false)
	eq([back.title, back.back], ["De volta ao presente", ""], "quem volta para casa lê que voltou, mesmo sem saber o dia")
	eq(_asked(transport, "DELETE /multiverse/crossing"), 0, "e não se desistiu de nada")
	arrivals[0].passage.queue_free()
	app.queue_free()


func _portal(more := {}) -> Dictionary:
	return {"number": 3, "x": 3, "y": 1, "floor": 0, "openedMs": 90 * DAY, "closesMs": 90 * DAY + 30000, "mine": true, "used": false, "toMs": 60 * DAY}.merged(more, true)


## #1453: o poder abre o portal no lugar que o motor diz; o corpo fica livre, e a viagem só começa quando ele passa.
func test_the_portal_waits_for_the_body_to_walk_in() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/preview", {"status": 200, "body": {"universeId": "filha", "atMs": 60 * DAY, "population": 12, "populationNow": 11, "goneCount": 0, "gone": [], "notBornCount": 0,
		"notBorn": [], "homeId": null, "passage": Base.RISK.merged({"steps": STEPS, "portalMs": 30000}, true)}})
	transport.on("GET /multiverse/crossing", _heard(_mine("open")))
	var app = await _play(transport)
	var screen = await _choose(app)
	check("Ele fica aberto por 30 s" in Kit.all_text(screen.passage_box) and "o que você pagou se perde" in Kit.all_text(screen.passage_box), "antes de pagar já se sabe: %s" % Kit.all_text(screen.passage_box))
	screen.go()
	check(await wait_until(func(): return app.multiverse.stage != null and app.multiverse.stage.state.get("mine") is Dictionary), "abre-se")
	check(not app.multiverse.stage.glow.door, "sem desenhar um portal onde o motor não disse")
	transport.on("GET /multiverse/crossing", _heard(null, {"portals": [_portal()]}))
	check(await wait_until(func(): return app.multiverse.portals != null and app.multiverse.stage == null), "o portal está no mundo")
	var gate = app.multiverse
	check(gate.passage == null and not gate.holds_body() and gate.portals.waiting(), "ninguém viajou ainda, e o corpo anda")
	eq(Vector2(gate.portals.place(_portal()).x, gate.portals.place(_portal()).z), Vector2(3.5, 1.5) * preload("res://Scenes/grid.gd").CELL, "onde o motor o pôs")
	check(gate.portals._say().begins_with("Ande até o portal") and " · fecha em " in gate.portals._say(), gate.portals._say())
	var side: Callable = gate.portals.side # câmera a olhar para o norte (z menor)
	eq([side.call(0.0, Vector2(0, -2)), side.call(0.0, Vector2(0, 2)), side.call(0.0, Vector2(2, 0)), side.call(0.0, Vector2(-2, 0))],
		["", ", atrás de você", ", à sua direita", ", à sua esquerda"], "o lado de quem olha")
	var sent: Dictionary = transport.bodies["POST /multiverse/jump"].back()
	var facing: Vector2 = Vector2(-sin(app.rig.view_yaw), -cos(app.rig.view_yaw))
	check(Vector2(sent.get("lookX", 0), sent.get("lookY", 0)).normalized().dot(facing) > 0.99, "o pedido diz para onde ele olha: %s" % sent)
	transport.on("GET /multiverse/crossing", _heard(_mine("pass"), {"portals": [_portal({"used": true})]}))
	check(await wait_until(func(): return gate.passage != null and gate.rewind != null), "passou: o mundo começa a correr")
	eq(gate.rewind.way, -1.0, "para trás")
	check(gate.portals == null or gate.portals.open.is_empty(), "e o portal some deste lado")
	gate.passage.queue_free()
	app.queue_free()


## #1453: fora da vista, uma marca na borda da tela aponta para ele; à vista, nada.
func test_a_portal_out_of_sight_has_a_mark_at_the_edge_of_the_screen() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(null, {"portals": [_portal()]}))
	var app = await _play(transport)
	app.multiverse.hear_portals(_heard(null, {"portals": [_portal()]}).body)
	var portals = app.multiverse.portals
	var size := Vector2(1600, 900)
	eq(portals.edge(size, Vector2(800, 400), Vector3(0, 0, -5)), {}, "à vista")
	var right: Dictionary = portals.edge(size, Vector2(4000, 450), Vector3(9, 0, -2))
	check(is_equal_approx(right.at.x, 1600.0 - portals.EDGE) and absf(right.turn) < 0.01, "à direita: %s" % right)
	var behind: Dictionary = portals.edge(size, Vector2(800, 400), Vector3(0.1, 0, 6))
	check(is_equal_approx(behind.at.y, 900.0 - portals.EDGE) and absf(behind.turn - PI / 2.0) < 0.1, "às costas, embaixo: %s" % behind)
	var eye: Camera3D = app.rig.camera
	var middle: Vector3 = portals.place(_portal()) + Vector3.UP
	app.rig.set_process(false)
	eye.look_at_from_position(middle + Vector3(6, 2, 0), middle + Vector3(20, 2, 0))
	portals._process(0.0)
	check(portals.mark.visible, "de costas para ele, a marca aparece")
	eye.look_at_from_position(middle + Vector3(6, 2, 0), middle)
	portals._process(0.0)
	check(not portals.mark.visible, "de frente, some")
	app.queue_free()


## #1453: quem veio de outro universo tem outro número e o mesmo rosto, cabelo e roupa.
func test_who_came_from_another_world_looks_the_same() -> void:
	const Store := preload("res://Store/world_store.gd")
	const Figure := preload("res://Scenes/npc_figure.gd")
	var store := Store.new()
	for genes in [{"skinTone": 40, "hairTone": 60, "hairCurl": 20, "build": 50}, null]: # com genes de aparência no mundo e sem eles
		var at_home := store._npc(7, Vector2i.ONE, 5, "", Store.look_of(genes))
		store._observe(at_home, {"observable": {"sex": "Female", "ageYears": 30}})
		var there := store._npc(912, Vector2i.ONE, 5, "", Store.look_of(genes))
		store._observe(there, {"observable": {"sex": "Female", "ageYears": 30, "face": 7}})
		var bodies: Array = [Figure.create(tree.root, 7, Vector2i.ONE, 5, null, at_home.look, {}), Figure.create(tree.root, 912, Vector2i.ONE, 5, null, there.look, {}),
			Figure.create(tree.root, 912, Vector2i.ONE, 5, null, Store.look_of(genes), {"store": store}), Figure.create(tree.root, 912, Vector2i.ONE, 5, null, Store.look_of(genes), {})]
		for body in bodies.slice(1, 3): # na rua e dentro de casa
			eq([body._cloth_base, body._style, body._skin_color, body._hair_base], [bodies[0]._cloth_base, bodies[0]._style, bodies[0]._skin_color, bodies[0]._hair_base], "a mesma pessoa")
			eq(body.looks_from(), 7)
		check(bodies[0]._cloth_base != bodies[3]._cloth_base, "sem isso seria outra")
		for body in bodies:
			body.queue_free()
	store.faces = {}
	store._indoor_faces([{"npc": {"value": 912}, "face": 7}, {"npc": {"value": 7}}])
	eq(store.faces, {912: 7}, "quem só se viu dentro de casa")


## #1453: a troca de mundo cala o servidor por um instante, e isso não é notícia; calado por mais tempo, diz-se, e some quando ele volta.
func test_only_a_long_silence_says_the_world_does_not_answer() -> void:
	var transport = _transport()
	var app = await _play(transport)
	app.multiverse._cover_up()
	var gate = app.multiverse
	var passage = gate.passage
	gate.quiet_s = 1.0
	transport.on("GET /multiverse/crossing", {"status": 0, "body": null})
	gate._await_other_side("filha", "eu")
	await tree.create_timer(0.3).timeout
	check(not "não responde" in passage.detail.text, "um instante calado: %s" % passage.detail.text)
	check(await wait_until(func(): return "não responde" in passage.detail.text, 600), "calado de vez, diz")
	transport.on("GET /multiverse/crossing", _heard(_mine("pass"), {"leaving": true}))
	check(await wait_until(func(): return not "não responde" in passage.detail.text), "e some quando ele volta")
	transport.on("GET /multiverse/crossing", _heard(null, {"universeId": "nova"}))
	await tree.create_timer(0.5).timeout
	app.queue_free()


## #1453: atravessou e não foi (desistiu, ou o mundo recusou): o portal seguinte tem de aparecer, e a resposta que já vem do outro mundo também é travessia.
func test_after_a_trip_that_failed_the_next_portal_is_seen_and_crossed() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/jobs/current", {"status": 200, "body": {"jobId": "j", "universeId": "mae", "stage": "cancelled", "fromMs": 0, "atMs": 0, "toMs": 0, "progress": 0,
		"done": true, "failed": false, "entered": false, "partial": false, "error": null, "npcId": 7}})
	var app = await _play(transport)
	var gate = app.multiverse
	gate._trip = {"kind": "jump", "atMs": 60 * DAY, "asPlayer": true}
	gate.hear_portals(_heard(null, {"portals": [_portal()]}).body)
	transport.on("GET /multiverse/crossing", _heard(null))
	var first := []
	gate.portals.crossed.connect(func(view): first.append(view))
	gate.hear_portals(_heard(_mine("pass"), {"portals": [_portal({"used": true})]}).body)
	eq(first.size(), 1, "passou")
	check(await wait_until(func(): return gate.passage == null and not gate._still), "e ficou onde estava")
	check(app.toasts.history.any(func(text): return "Você desistiu e ficou" in text), str(app.toasts.history))
	transport.on("GET /multiverse/crossing", _heard(null, {"portals": [_portal({"number": 4})]}))
	gate.hear_portals(_heard(null, {"portals": [_portal({"number": 4})]}).body)
	check(gate.portals != null and gate.portals.waiting() and gate.portals.open.has(4), "o portal seguinte aparece")
	gate.portals._process(0.0)
	check(gate.portals.line.visible and "Ande até o portal" in gate.portals.line.text, "e diz o que fazer")
	var crossings := []
	gate.portals.crossed.connect(func(view): crossings.append(view))
	gate.hear_portals(_heard(_mine("arrive"), {"universeId": "mae", "portals": [_portal({"number": 9, "used": true})]}).body)
	check(crossings.size() == 1 and int(crossings[0].number) == 4, "a resposta atrasada, já do outro mundo, é travessia: %s" % [crossings])
	check(await wait_until(func(): return gate.passage == null and not gate._still), "e acaba")
	app.queue_free()


func test_a_portal_nobody_crossed_closes_and_says_what_was_lost() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(null, {"portals": [_portal()]}))
	var app = await _play(transport)
	app.multiverse._trip = {"kind": "jump", "atMs": 60 * DAY, "asPlayer": true}
	app.multiverse.hear_portals(_heard(null, {"portals": [_portal()]}).body)
	check(app.multiverse.portals.waiting(), "está aberto")
	transport.on("GET /multiverse/crossing", _heard(null, {"portals": []}))
	check(await wait_until(func(): return app.multiverse.portals.open.is_empty()), "fechou-se sozinho")
	check("não passou" in app.toasts.history.back() and "pagou" in app.toasts.history.back(), app.toasts.history.back())
	check(app.multiverse._trip.is_empty() and app.multiverse.passage == null, "e ninguém viajou")
	app.multiverse.hear_portals(_heard(null, {"portals": []}).body)
	check(app.multiverse.portals == null, "sem portal não fica nada")
	app.queue_free()


## #1453: com o tempo acelerado o motor o traz ao normal para o portal ser atravessado; a tela diz isso uma vez.
func test_a_portal_opened_in_fast_time_says_the_clock_is_back_to_normal() -> void:
	var transport = _transport()
	var slowed := _heard(null, {"portals": [_portal()], "slowed": true})
	transport.on("GET /multiverse/crossing", slowed)
	var app = await _play(transport)
	app.multiverse.hear_portals(slowed.body)
	app.multiverse.hear_portals(slowed.body)
	eq(app.toasts.history.filter(func(text): return "O tempo voltou ao normal" in text).size(), 1, "uma vez")
	app.queue_free()


## #1453: o mundo de lá nasce escondido, com o de cá ainda à vista e correndo; depois um toma o lugar do outro, e o antigo sai.
func test_the_other_world_is_built_behind_the_one_that_runs() -> void:
	var old = await _play(_transport())
	old.multiverse._cover_up()
	var passage = old.multiverse.passage
	passage.skip()
	old.multiverse._leave_world(-1.0, {"asPlayer": true})
	var worlds = load("res://Scenes/multiverse/two_worlds.gd").new(old, passage)
	tree.root.add_child(worlds)
	worlds.leave()
	var next := App.new()
	worlds.veil(next)
	tree.root.add_child(next)
	await next.start(_transport(), false)
	await tree.process_frame
	await tree.process_frame
	check(not next.world_view.visible and not next._sun.visible and next.get_children().all(func(part): return not part is CanvasLayer or not part.visible), "nada do novo aparece")
	check(old.world_view.visible and tree.root.get_camera_3d() == old.rig.camera, "vê-se o de cá")
	next.player_hud.is_active = true
	next.multiverse.hear_portals(_heard(null, {"portals": [_portal({"mine": false})]}).body)
	await tree.process_frame
	check(next.multiverse.portals.get_children().all(func(part): return not part is CanvasLayer or not part.visible), "nem o aviso do portal de lá")
	check(NpcActor.labels_muted, "e ninguém diz o que faz enquanto o tempo corre")
	var hour: float = old.day_cycle.hour
	await tree.create_timer(0.3).timeout
	check(old.day_cycle.hour != hour, "que continua a correr, por mais que o outro demore")
	var hidden: bool = next.underground.visible
	await worlds.turn()
	check(next.world_view.visible and next._sun.visible and tree.root.get_camera_3d() == next.rig.camera, "o novo toma o lugar")
	check(not old.world_view.visible, "e o antigo sai da vista")
	check(not NpcActor.labels_muted and next.multiverse.portals.get_children().any(func(part): return part is CanvasLayer and part.visible), "com o novo, tudo volta a falar")
	check(is_equal_approx(old.day_cycle.hour, next.day_cycle.hour) or absf(old.day_cycle.hour - next.day_cycle.hour) > 23.9, "parou na hora de lá: %s e %s" % [old.day_cycle.hour, next.day_cycle.hour])
	check(not hidden or next.underground.visible, "o que o novo queria à vista está")
	await worlds.dismiss()
	check(not is_instance_valid(old), "e se foi")
	passage.queue_free()
	next.queue_free()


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
	check(stage.ring == null, "sem anel nem janela")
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
	check("parado" in stage.ring.step_label.text, stage.ring.step_label.text)
	app.player_hud.paused = false
	check(stage.share() > 0.0, "correndo, anda")
	eq(app.player_hud.clock_state(), "running", "e o jogo não diz que há um menu aberto")
	app.queue_free()


func test_a_paused_world_refuses_and_says_so() -> void:
	var transport = _transport()
	transport.on("POST /multiverse/jump", {"status": 409, "body": {"error": "O mundo está parado por quem o administra. A passagem só se abre com o tempo correndo."}})
	var app = await _play(transport)
	(await _choose(app)).go()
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


func test_the_speed_he_had_comes_back_after_the_passage() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/crossing", _heard(_mine("prepare")))
	transport.on("POST /players/eu/speed", {"status": 200, "body": {"speed": 60, "rhythm": "RealTime", "timeScale": 1.0}})
	var app = await _play(transport)
	app.player_hud.time_view = {"speed": 60}
	var stage = await _hold(app, transport)
	check(await wait_until(func(): return stage.state.get("mine") != null), "o motor falou")
	eq(_asked(transport, "POST /players/eu/speed"), 0, "durante a passagem é 1×")
	stage.let_go()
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
	screen.go()
	check(await wait_until(func(): return app.multiverse.stage == null), "o risco subiu: não vai")
	eq(transport.bodies["POST /multiverse/jump"][0].seenDeathPercent, 25.0)
	eq(app.toasts.history.back(), "O risco de morrer subiu para 60%.")
	app.queue_free()


# --- frases ---------------------------------------------------------------------

func test_what_happens_is_said_plainly() -> void:
	eq(Words.stages(STEPS)[0], "Concentração: 8 s · 5 de sono")
	eq(Words.stages(STEPS)[2], "Atravessando: 1,5 s")
	eq(Words.letting_go([]), "", "já não adianta soltar")
	eq(Words.letting_go([{"cause": "giveUp", "injury": 0, "refund": true, "swept": false, "dazeMs": 2000}]), "desistir (deixa você tonto por 2 s e devolve o que pagou)")
	eq(Words.letting_go([{"cause": "giveUp", "injury": 0, "refund": false, "swept": false, "dazeMs": 0}], false), "desistir (não custa nada)", "meio que não cobrou")
	eq(Words.ended({"cause": "giveUp", "injury": 0, "refund": true, "paid": false}), "Você desistiu.")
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


# --- a escolha para quem nunca viu a tela -------------------------------------------

const CAL := {"hours": 24, "days": 30, "months": 12}


func test_the_choice_goes_one_step_at_a_time_and_explains_itself_once() -> void:
	var transport = _transport()
	var app = await _play(transport)
	app.settings = load("res://Scenes/menu/game_settings.gd").new()
	var screen = await _choose(app)
	check(screen.guide_box.visible and not screen.when_box.visible, "a primeira vez explica")
	screen.next()
	check(app.settings.has_seen_guide(app.multiverse.GUIDE), "e só a primeira")
	check(screen.when_box.visible and not screen.go_button.visible, "depois, quando")
	screen.next()
	check(screen.risk_box.visible and screen.go_button.visible, "depois, o risco, e só então dá para ir")
	screen.back()
	check(screen.when_box.visible, "voltar volta um passo")
	screen.back()
	check(app.multiverse.screen == null, "e do primeiro, fecha")
	screen = await _choose(app)
	check(screen.when_box.visible, "a segunda vez já começa na escolha")
	app.queue_free()


func test_a_world_with_one_day_says_so_and_what_to_do() -> void:
	var transport = _transport()
	transport.on("GET /multiverse/known", {"status": 200, "body": [{"id": "filha", "name": "Vila", "isCurrent": true, "isHome": false, "memories": []}]})
	var app = await _play(transport)
	var screen = await _choose(app)
	eq(screen.ruler.instants.size(), 1)
	check(not screen.ruler.visible and not screen.shortcut_box.visible, "uma linha do tempo de um dia só não ajuda ninguém")
	check("um momento" in screen.heading.text and "Durma" in Kit.all_text(screen.instant_box), Kit.all_text(screen))
	check(not screen.next_button.disabled, "e dá para ir a ele")
	app.queue_free()


func test_the_shortcuts_are_days_he_understands() -> void:
	var now := 400 * DAY
	var instants: Array[int] = []
	for day in 400:
		instants.append(day * DAY)
	var facts := [{"id": 1, "atMs": 100 * DAY + 5, "kind": "Birth", "participants": [3, 7], "names": ["Ana", "Bia"], "significance": 0.2, "label": ""},
		{"id": 2, "atMs": 200 * DAY + 5, "kind": "Death", "participants": [4], "names": ["Rui"], "significance": 0.9, "label": ""}]
	var ways: Array = MeansScreen.shortcuts(instants, facts, now, CAL, 7)
	eq(ways.map(func(w): return [w.text, w.index]), [["Ontem", 399], ["Há uma semana", 393], ["Há um mês", 370], ["Há um ano", 40], ["O dia em que você nasceu", 100], ["Antes de: Morreu Rui", 200]])
	eq(MeansScreen.shortcuts([398 * DAY, 399 * DAY] as Array[int], [], now, CAL, 7).map(func(w): return w.text), ["Ontem", "O mais longe que dá"], "só o que existe")


func test_times_and_changes_are_said_plainly() -> void:
	eq(Words.ago(14 * 3600000, CAL), "há 14 horas")
	eq(Words.ago(3 * DAY, CAL), "há 3 dias")
	eq(Words.ago(5000, CAL), "há menos de uma hora")
	eq(Words.hour(DAY + 8 * 3600000, CAL), "às 8h")
	eq(Words.changed([{"name": "Ana", "known": true}, {"name": "X", "known": false}], [{"name": "Rui", "known": true}], 2), "Ana ainda vive. Rui ainda não nasceu.")
	eq(Words.changed([], [], 1), "Um prédio ainda não existe.")


func test_leaving_the_game_midway_does_not_silence_the_next_world() -> void:
	var app = await _play(_transport())
	app.multiverse._cover_up()
	app.multiverse._leave_world(-1.0, {"asPlayer": true})
	check(NpcActor.labels_muted, "enquanto corre, ninguém diz o nome")
	app.multiverse.passage.queue_free()
	app.queue_free()
	await tree.process_frame
	await tree.process_frame
	check(not NpcActor.labels_muted, "e o mundo seguinte fala")


func test_a_trip_that_failed_puts_the_world_back() -> void:
	var app = await _play(_transport())
	var real = app.world_view.npcs.clock
	app.multiverse._cover_up()
	app.multiverse.passage.skip()
	app.multiverse._leave_world(-1.0, {"asPlayer": true})
	check(app.world_view.npcs.clock != real and app.day_cycle.held_hour >= 0.0, "correu para trás")
	app.multiverse._stay("Não deu.")
	check(app.world_view.npcs.clock == real and app.day_cycle.held_hour < 0.0 and app._ui.visible, "e tudo voltou ao lugar")
	app.multiverse._say("Outra coisa.")
	check(not app.toasts._items.any(func(item): return "Não deu." in item.label.text), "um aviso por vez")
	app.queue_free()


## #1453: o que o motor conta enquanto o mundo se desfaz não é desenhado (prendia a cena); se a viagem não acontece, nada se perdeu.
func test_the_world_that_comes_down_stops_changing_until_the_trip_fails() -> void:
	var app = await _play(_transport())
	var delta := func(id: int) -> Dictionary: return {"payload": {"npcUpserts": [{"id": {"value": id}, "location": {"x": 3, "y": 4}, "currentAction": 0}]}}
	app._on_delta(delta.call(9001))
	check(app.store.npcs.has(9001), "antes de partir, o mundo muda")
	app.multiverse._cover_up()
	app.multiverse.passage.skip()
	app.multiverse._leave_world(-1.0, {"asPlayer": true})
	app._on_delta(delta.call(9002))
	app._on_delta(delta.call(9003))
	check(not app.store.npcs.has(9002), "a desfazer-se, não")
	app.multiverse._stay("Não deu.")
	check(await wait_until(func(): return app.store.npcs.has(9002) and app.store.npcs.has(9003)), "ficou: o que esperava entrou")
	app._on_delta(delta.call(9004))
	check(await wait_until(func(): return app.store.npcs.has(9004)), "e o mundo volta a mudar")
	app.queue_free()


## #1453: aviso nenhum divide a tela com a frase da chegada; ele espera sem gastar o tempo dele.
func test_ordinary_notices_wait_for_the_arrival_to_be_read() -> void:
	var app = await _play(_transport())
	app.multiverse.greet({"text": "", "line": {"title": "Ano 1", "change": "", "back": ""}})
	app.toasts.push("Agora o tempo corre.")
	for i in 3:
		app.toasts._process(20.0)
	check(app.toasts.held and app.toasts.modulate.a == 0.0, "enquanto se lê a chegada, nada por trás")
	app.multiverse._line_shown.free()
	check(not app.toasts.held and app.toasts.modulate.a == 1.0, "acabou: os avisos voltam")
	check(app.toasts.visible_texts().any(func(text): return "Agora o tempo corre." in text), "e o que esperava ainda está lá")
	app.queue_free()


## #1453: na ponta da régua o nome do fato vai para o outro lado do traço, nunca por cima dele.
func test_a_fact_name_never_crosses_its_own_mark() -> void:
	var ruler := preload("res://Scenes/multiverse/timeline_ruler.gd").new()
	ruler.size = Vector2(700, 172)
	tree.root.add_child(ruler)
	var facts := [100, 250, 399].map(func(day): return {"id": day, "atMs": day * DAY, "kind": "Arrival", "participants": [day], "names": ["Dunina Barsil %d" % day], "significance": 0.5, "label": "", "inherited": false})
	ruler.show_line([50 * DAY, 200 * DAY, 398 * DAY], facts, [], 400 * DAY, CAL)
	var font := ruler.get_theme_default_font()
	var names: Array = ruler.labels(font, ruler.FONT)
	check(names.size() > 0, "há nomes na régua")
	for entry in names:
		var right: float = entry.left + font.get_string_size(entry.text, HORIZONTAL_ALIGNMENT_LEFT, -1, ruler.FONT).x
		check(entry.left > entry.x or right < entry.x, "%s: %s a %s sobre %s" % [entry.text, entry.left, right, entry.x])
	ruler.queue_free()


## #1453: enquanto o mundo antigo sai aos poucos, o que ainda se solta sozinho nele não quebra o desmonte.
func test_the_old_world_comes_down_even_if_parts_of_it_leave_first() -> void:
	var old := Node3D.new()
	tree.root.add_child(old)
	var parts: Array[Node3D] = []
	for i in 6000:
		parts.append(Node3D.new())
		old.add_child(parts[i])
		parts[i].add_child(Node3D.new())
	var done := [false]
	var work := func() -> void:
		await preload("res://Scenes/multiverse/dismantle.gd").run(old, 1)
		done[0] = true
	work.call()
	for i in range(3000, 6000, 10): # as que a primeira fatia ainda não alcançou
		parts[i].free()
	check(await wait_until(func(): return done[0]), "o desmonte chega ao fim")
	check(not is_instance_valid(old), "e o mundo antigo se foi")


## #1453: uma parede atrás da câmera a faria subir para cima da cabeça dele no meio da viagem.
func test_the_camera_turns_back_when_a_wall_is_behind_it() -> void:
	var rewind = preload("res://Scenes/multiverse/world_rewind.gd").new()
	for arm in [3.0, 3.0, 2.9]:
		rewind._steer(arm)
	eq(rewind._spin, 1.0, "com espaço atrás, gira para o mesmo lado")
	rewind._steer(2.0)
	eq(rewind._spin, -1.0, "a parede a manda de volta")
	rewind._steer(1.9)
	rewind._steer(2.2)
	eq(rewind._spin, -1.0, "e ela não hesita enquanto sai dali")
	rewind._steer(3.0)
	rewind._steer(2.0)
	eq(rewind._spin, 1.0, "outra parede, outra vez")
	rewind.free()
