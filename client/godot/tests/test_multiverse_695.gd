extends "res://tests/test_base.gd"
## #695: a viagem no tempo pelo jogo: a régua, o custo e o risco antes de confirmar, a travessia, a volta para casa e a desistência.

const ActionMenu := preload("res://Scenes/action_menu.gd")
const App := preload("res://Scenes/app.gd")
const Dismantle := preload("res://Scenes/multiverse/dismantle.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Ruler := preload("res://Scenes/multiverse/timeline_ruler.gd")
const TimeScreen := preload("res://Scenes/multiverse/time_screen.gd")
const Passage := preload("res://Scenes/multiverse/passage.gd")
const PassageSound := preload("res://Scenes/multiverse/passage_sound.gd")
const WorldEditor := preload("res://Scenes/world_editor.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const DAY := 86400000
const CALENDAR := {"hours": 24, "days": 30, "months": 12}
const HOME := {"id": "mae", "parentId": null, "name": "Vila", "divergeMs": 0, "isCurrent": false, "nowMs": 400 * DAY, "simulatedToMs": 400 * DAY}
const LINE := {"id": "filha", "parentId": "mae", "name": "Vila, 1ª mudança", "divergeMs": 0, "isCurrent": true, "nowMs": 90 * DAY, "simulatedToMs": 90 * DAY}
const RISK := {"means": "power", "name": "fio-das-horas", "consumed": false, "costs": ["carrier.health:8", "carrier.sleep:25"], "mayFizzle": false,
	"reachMs": null, "refusal": null, "difficulty": 8, "success": 0.75, "partial": 0.2, "failure": 0.0, "critical": 0.05, "injury": 20, "driftDays": 30}


func _transport(universes: Array, passage: Variant = null, home: Variant = null) -> Object:
	var world := Fx.snapshot(0, {"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")
	world.scope.kind = 0
	var transport := FakeTransport.new()
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": true, "ticksPerSecond": 1.0, "atMs": 90 * DAY, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": world})
	transport.on("GET /multiverse/universes", {"status": 200, "body": universes})
	transport.on("GET /multiverse/timeline", {"status": 200, "body": {"universeId": "filha", "parentId": "mae", "name": "Vila, 1ª mudança", "divergeMs": 0, "nowMs": 90 * DAY,
		"simulatedToMs": 90 * DAY, "instants": [{"atMs": 0}, {"atMs": 30 * DAY}, {"atMs": 60 * DAY}], "branches": [], "events": [],
		"facts": [{"id": 1, "atMs": 45 * DAY, "kind": "Death", "label": "Um habitante faleceu", "names": ["Ana Prado"], "significance": 0.9, "inherited": false}]}})
	transport.on("GET /multiverse/preview", {"status": 200, "body": {"universeId": "filha", "atMs": 60 * DAY, "population": 12, "populationNow": 11, "goneCount": 1,
		"gone": [{"npcId": 5, "name": "Ana Prado", "ageYears": 32, "known": true}], "notBornCount": 0, "notBorn": [], "homeId": home, "passage": passage}})
	return transport


func _app(transport) -> Node:
	var app := App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	return app


func _open(app, transport) -> Object:
	check(await app.multiverse.open(), "a tela abre")
	var screen = app.multiverse.screen
	check(await wait_until(func(): return not screen.preview.is_empty()), "a prévia chega")
	return screen


## Avança a transição sem esperar o relógio.
func _hurry(gate) -> void:
	await wait_until(func(): return gate.passage != null)
	if gate.passage != null:
		gate.passage.undone = 0.999


# --- frases ------------------------------------------------------------------

func test_time_is_said_in_the_two_largest_units() -> void:
	eq(Words.span(0, CALENDAR), "menos de um dia")
	eq(Words.span(DAY, CALENDAR), "1 dia")
	eq(Words.span(95 * DAY, CALENDAR), "3 meses e 5 dias")
	eq(Words.span(825 * DAY, CALENDAR), "2 anos e 3 meses")
	eq(Words.date(0, CALENDAR), "dia 1 do mês 1, ano 1", "conta a partir de 1, como o relógio do jogo")
	eq(Words.date(391 * DAY, CALENDAR), "dia 2 do mês 2, ano 2")


func test_price_says_what_is_paid_and_what_may_go_wrong() -> void:
	var lines := Words.price(RISK)
	eq(lines[0], "Custa 8 de saúde e 25 de sono.")
	check("até 20 de saúde" in lines[1] and "até 40" in lines[1], "a falha e a falha feia têm preço")
	check("30 dias" in lines[2], "e a chegada torta erra a data")
	check("o preço do próprio poder" in Words.price({"costs": ["outra.coisa:3"], "injury": 0, "driftDays": 0})[0], "custo que o cliente não conhece não vira código na tela")


func test_people_are_named_and_the_rest_is_counted() -> void:
	eq(Words.people([{"name": "Ana", "ageYears": 32}, {"name": "Rui", "ageYears": 0}], 2), "Ana (32 anos) e Rui (menos de 1 ano)")
	eq(Words.people([{"name": "Ana", "ageYears": 1}], 5), "Ana (1 ano) e mais 4")


func test_the_ruler_names_who_was_born_and_not_the_parents() -> void:
	eq(Words.short_fact({"kind": "Birth", "label": "Um novo habitante nasceu", "participants": [3, 40, 9], "names": ["Rui", "Bia", "Ana"]}), "Nasceu Bia")
	eq(Words.short_fact({"kind": "OldAge", "label": "Alguém morreu de velhice", "participants": [3], "names": ["Rui"]}), "Morreu Rui")
	eq(Words.short_fact({"kind": "FestivalHeld", "label": "Houve festa", "participants": [], "names": []}), "Houve festa", "o que não tem frase curta usa a do motor")


# --- régua -------------------------------------------------------------------

func _ruler() -> Ruler:
	var ruler := Ruler.new()
	ruler.size = Vector2(1000, 150)
	tree.root.add_child(ruler)
	ruler.show_line([0, 30 * DAY, 60 * DAY], [{"atMs": 45 * DAY, "label": "Um habitante faleceu", "significance": 0.9, "names": [], "inherited": false}], [], 90 * DAY, CALENDAR)
	return ruler


func test_picking_a_fact_goes_to_the_saved_day_before_it() -> void:
	var ruler := _ruler()
	eq(ruler.at_ms(), 60 * DAY, "abre no último dia gravado")
	ruler.select_fact(ruler.facts[0])
	eq(ruler.at_ms(), 30 * DAY, "para mudar o fato é preciso chegar antes dele")
	ruler.queue_free()


func test_ruler_answers_the_keyboard_and_the_mouse() -> void:
	var ruler := _ruler()
	var picked: Array = []
	ruler.picked.connect(func(ms): picked.append(ms))
	var key := InputEventKey.new()
	key.pressed = true
	key.keycode = KEY_LEFT
	ruler._gui_input(key)
	eq(ruler.at_ms(), 30 * DAY, "← vai ao dia gravado anterior")
	key.keycode = KEY_HOME
	ruler._gui_input(key)
	eq(ruler.at_ms(), 0, "Home vai ao primeiro")
	var click := InputEventMouseButton.new()
	click.button_index = MOUSE_BUTTON_LEFT
	click.pressed = true
	click.position = Vector2(ruler.x_of(58 * DAY), 95)
	ruler._gui_input(click)
	eq(ruler.at_ms(), 60 * DAY, "o clique gruda no dia gravado mais perto")
	eq(picked.size(), 3, "cada escolha avisa a tela")
	ruler.queue_free()


# --- a tela ------------------------------------------------------------------

func test_the_button_only_exists_where_there_are_timelines() -> void:
	var transport := _transport([HOME, LINE])
	var app = await _app(transport)
	await app.multiverse.offer()
	app.clock_panel.can_control = false
	check(not "time_travel" in ActionMenu.ids(app.observer_menu.entries()), "quem só assiste não ganha o que não pode usar")
	app.clock_panel.can_control = true
	check(app.multiverse.offered and "time_travel" in ActionMenu.ids(app.observer_menu.entries()) and app.pause_menu.time_button.visible, "menu e pausa ganham a viagem")
	app.queue_free()
	transport = _transport([])
	transport.on("GET /multiverse/preview", {"status": 409, "body": {"error": "Multiverse: desligado"}})
	app = await _app(transport)
	await app.multiverse.offer()
	check(not "time_travel" in ActionMenu.ids(app.observer_menu.entries()) and not app.pause_menu.time_button.visible, "mundo sem o bloco: nada aparece")
	check(not await app.multiverse.open(), "e a tecla não abre a tela")
	check("não tem linhas do tempo" in app.toasts.history.back(), "mas diz por quê")
	app.queue_free()


func test_cost_and_risk_come_before_the_confirmation() -> void:
	var app = await _app(_transport([HOME, LINE], RISK))
	app.player_hud.is_active = true
	app.player_hud.player_id = "eu"
	var screen = await _open(app, null)
	var shown := Kit.all_text(screen.instant_box)
	check("Viviam 12 pessoas (hoje são 11)" in shown and "Ana Prado (32 anos)" in shown, "quem se acha lá: %s" % shown)
	check("75%" in Kit.all_text(screen.passage_box) and "Custa 8 de saúde" in Kit.all_text(screen.passage_box), "custo e risco à vista")
	var asked: Array = []
	screen.travel_asked.connect(func(trip): asked.append(trip))
	screen.travel_asked.disconnect(app.multiverse.travel)
	screen.go_button.pressed.emit()
	check(asked.is_empty() and screen.confirm_panel.visible, "nada parte sem o sim")
	check("75%" in Kit.all_text(screen.confirm_panel), "a pergunta repete o risco")
	screen.confirm_yes.pressed.emit()
	eq(asked.size(), 1)
	eq([asked[0].kind, asked[0].atMs, asked[0].asPlayer], ["jump", 60 * DAY, true])
	app.queue_free()


func test_without_a_way_to_cross_the_screen_says_why_and_does_not_go() -> void:
	var none: Dictionary = RISK.duplicate()
	none.means = "none"
	none.refusal = "você não tem poder nem objeto que atravesse o tempo"
	var app = await _app(_transport([HOME, LINE], none))
	app.player_hud.is_active = true
	app.player_hud.player_id = "eu"
	app.clock_panel.can_control = false
	var screen = await _open(app, null)
	check(screen.go_button.disabled and "nem objeto" in Kit.all_text(screen.passage_box), "sem meio, o botão não vai e o motivo está escrito")
	app.queue_free()


func test_the_key_opens_the_screen_and_no_player_key_may_take_it() -> void:
	preload("res://Scenes/play_prefs.gd").use(1.0, false, 1.0, {"timeline": KEY_SEMICOLON}) # #1452: a de antes, F6, é do tempo
	var app = await _app(_transport([HOME, LINE]))
	var key := InputEventKey.new()
	key.pressed = true
	key.keycode = KEY_SEMICOLON
	app.clock_panel.can_control = false
	app._unhandled_input(key)
	check(await wait_until(func(): return not app.toasts.history.is_empty()), "quem só assiste ouve por que não")
	check(app.multiverse.screen == null and "Só quem criou" in app.toasts.history.back(), app.toasts.history.back())
	app.clock_panel.can_control = true
	app._unhandled_input(key)
	check(await wait_until(func(): return app.multiverse.active()), "a tecla abre para quem administra")
	app.multiverse.close()
	check(not app.multiverse.active(), "e fecha")
	app.queue_free()


# --- a travessia -------------------------------------------------------------

func test_a_jump_ends_in_another_world_and_says_where() -> void:
	var transport := _transport([HOME, LINE])
	transport.on("POST /multiverse/jump", {"status": 200, "body": {"universe": {"id": "nova", "name": "Vila, 2ª mudança"}, "atMs": 60 * DAY, "job": null, "npcId": null}})
	var app = await _app(transport)
	var arrivals: Array = []
	app.crossed.connect(func(arrival): arrivals.append(arrival))
	_hurry(app.multiverse)
	await app.multiverse.travel({"kind": "jump", "atMs": 60 * DAY, "asPlayer": false, "title": "Voltando"})
	eq(arrivals.size(), 1, "o Boot é avisado uma vez")
	check("2ª mudança" in arrivals[0].text and "dia 1 do mês 3" in arrivals[0].text, arrivals[0].text)
	check(arrivals[0].passage.undone >= 1.0, "o mundo só é trocado com a tela toda coberta")
	check(arrivals[0].has("view"), "e a câmera volta ao mesmo lugar")
	arrivals[0].passage.queue_free()
	app.queue_free()


func test_a_refused_jump_puts_the_same_world_back_with_the_reason() -> void:
	var transport := _transport([HOME, LINE])
	transport.on("POST /multiverse/jump", {"status": 409, "body": {"error": "Multiverse.MaxUniverses: não cabe outra linha"}})
	var app = await _app(transport)
	app.crossed.connect(func(_a): check(false, "não chegou a lugar nenhum"))
	_hurry(app.multiverse)
	await app.multiverse.travel({"kind": "jump", "atMs": 0, "asPlayer": false, "title": "Voltando"})
	eq(app.toasts.history.back(), "Não cabe outra linha.", "o motivo, sem o nome do campo")
	check(app.multiverse.passage == null, "a passagem fechou")
	app.queue_free()


func test_the_long_way_home_shows_progress_and_can_be_given_up() -> void:
	var transport := _transport([HOME, LINE])
	var job := {"jobId": "j1", "universeId": "mae", "stage": "simulating", "fromMs": 0, "atMs": 100 * DAY, "toMs": 400 * DAY, "progress": 0.25, "done": false,
		"entered": false, "partial": false, "failed": false, "error": "", "npcId": null, "outcome": null, "detail": null}
	transport.on("POST /multiverse/enter", {"status": 202, "body": job})
	transport.on("GET /multiverse/jobs/j1", func(_path):
		var next := job.duplicate()
		if transport.count_calls("DELETE /multiverse/jobs/j1") > 0:
			next.merge({"done": true, "stage": "cancelled", "partial": true}, true)
		return {"status": 200, "body": next})
	transport.on("DELETE /multiverse/jobs/j1", {"status": 200, "body": job})
	var app = await _app(transport)
	_hurry(app.multiverse)
	app.multiverse.travel({"kind": "enter", "universeId": "mae", "asPlayer": false, "title": "Voltando para casa"})
	check(await wait_until(func(): return app.multiverse.passage != null and app.multiverse.passage.cancel_button.visible), "a espera longa mostra o andamento e a saída")
	var passage = app.multiverse.passage
	check("25%" in passage.detail.text and "mês 4" in passage.detail.text, passage.detail.text)
	passage.cancel_button.pressed.emit()
	check(await wait_until(func(): return app.multiverse.passage == null), "desistiu")
	check("Você desistiu" in app.toasts.history.back(), app.toasts.history.back())
	eq(transport.count_calls("DELETE /multiverse/jobs/j1"), 1)
	app.queue_free()


## Aceita a conexão e nunca responde.
class Silent extends FakeTransport:
	signal never
	var talking: FakeTransport = null ## responde por este até chegar um DELETE, e aí trava

	func request(method: String, path: String, body: Variant = null, extra: Dictionary = {}) -> Dictionary:
		if method == "DELETE":
			talking = null
		if talking != null:
			return await talking.request(method, path, body, extra)
		await never
		return {}


func _impatient(app) -> void:
	app.multiverse.mute_s = 0.8
	app.multiverse.ask_s = 0.3
	app.multiverse.patience_s = 0.3


func test_a_mute_server_gives_the_game_back_with_the_reason() -> void:
	var transport := _transport([HOME, LINE])
	var job := {"jobId": "j1", "universeId": "mae", "stage": "simulating", "fromMs": 0, "atMs": 0, "toMs": 400 * DAY, "progress": 0.1, "done": false,
		"entered": false, "partial": false, "failed": false, "error": "", "npcId": null, "outcome": null, "detail": null}
	transport.on("POST /multiverse/enter", {"status": 202, "body": job})
	for refuses in [true, false]: # cai recusando a conexão, ou emudece sem nunca responder
		var app = await _app(transport)
		check(await app.multiverse.data.load_all(), "a linha aberta é conhecida")
		_impatient(app)
		transport.on("GET /multiverse/jobs/", {"status": 0, "body": null})
		transport.on("GET /multiverse/universes", {"status": 0, "body": null})
		app.crossed.connect(func(_a): check(false, "não chegou a lugar nenhum"))
		_hurry(app.multiverse)
		app.multiverse.travel({"kind": "enter", "universeId": "mae", "asPlayer": false, "title": "Voltando para casa"})
		check(await wait_until(func(): return app.multiverse.passage != null and app.multiverse.passage.undone >= 1.0), "o mundo se desfez")
		var talking = app.api.transport
		if not refuses:
			app.api.transport = Silent.new()
		check(await wait_until(func(): return app.toasts.history.any(func(line): return "parou de responder" in line), 600), "o motivo aparece")
		check(app.multiverse.passage == null, "e a passagem solta as teclas")
		app.api.transport = talking
		transport.on("GET /multiverse/universes", {"status": 200, "body": [HOME, LINE]})
		app.queue_free()


func test_giving_up_with_a_mute_server_still_gives_the_game_back() -> void:
	var transport := _transport([HOME, LINE])
	var job := {"jobId": "j1", "universeId": "mae", "stage": "simulating", "fromMs": 0, "atMs": 0, "toMs": 400 * DAY, "progress": 0.1, "done": false,
		"entered": false, "partial": false, "failed": false, "error": "", "npcId": null, "outcome": null, "detail": null}
	transport.on("POST /multiverse/enter", {"status": 202, "body": job})
	transport.on("GET /multiverse/jobs/j1", {"status": 200, "body": job})
	var app = await _app(transport)
	check(await app.multiverse.data.load_all(), "a linha aberta é conhecida")
	_impatient(app)
	_hurry(app.multiverse)
	app.multiverse.travel({"kind": "enter", "universeId": "mae", "asPlayer": false, "title": "Voltando para casa"})
	check(await wait_until(func(): return app.multiverse.passage != null and app.multiverse.passage.cancel_button.visible), "dá para desistir")
	var stuck := Silent.new()
	stuck.talking = transport
	app.api.transport = stuck
	app.multiverse.passage.cancel_button.pressed.emit()
	check(await wait_until(func(): return stuck.talking == null), "o servidor travou ao receber a desistência")
	check(await wait_until(func(): return app.multiverse.passage == null, 600), "a passagem solta as teclas")
	check("parou de responder" in app.toasts.history.back(), app.toasts.history.back())
	app.api.transport = transport
	app.queue_free()


func test_an_arrival_whose_answer_was_lost_still_opens_the_new_world() -> void:
	var transport := _transport([HOME, LINE])
	var app = await _app(transport)
	check(await app.multiverse.data.load_all(), "a linha aberta é conhecida")
	_impatient(app)
	app.player_hud.is_active = true
	app.player_hud.player_id = "p1"
	transport.on("POST /multiverse/jump", func(_path): # o servidor trocou de mundo e a resposta não voltou
		var left := LINE.duplicate()
		left.isCurrent = false
		transport.on("GET /multiverse/universes", {"status": 200, "body": [HOME, left, {"id": "nova", "parentId": "filha", "name": "Vila, 2ª mudança", "isCurrent": true, "nowMs": 60 * DAY, "simulatedToMs": 60 * DAY}]})
		return {"status": 0, "body": null})
	transport.on("GET /players/p1/diary", {"status": 200, "body": {"npcId": 41}})
	var arrivals: Array = []
	app.crossed.connect(func(arrival): arrivals.append(arrival))
	_hurry(app.multiverse)
	await app.multiverse.travel({"kind": "jump", "atMs": 60 * DAY, "asPlayer": true, "title": "Voltando"})
	eq(arrivals.size(), 1, "chegou")
	check("2ª mudança" in arrivals[0].text, arrivals[0].text)
	eq(arrivals[0].npcId, 41, "no corpo que o servidor diz")
	arrivals[0].passage.queue_free()
	app.player_hud.is_active = false
	app.queue_free()


func test_the_preview_of_a_player_carries_the_session() -> void:
	var transport := _transport([HOME, LINE])
	var app = await _app(transport)
	app.api.player_token = "chave"
	await app.multiverse.data.preview_instant(60 * DAY, "p1")
	eq(transport.headers_of.get("GET /multiverse/preview?toMs=%d&playerId=p1" % (60 * DAY), []), [{"Authorization": "Bearer chave"}])
	app.queue_free()


func test_home_is_offered_only_when_away() -> void:
	var app = await _app(_transport([HOME, LINE]))
	var screen = await _open(app, null)
	check(screen.home_button.visible and "Vila" in screen.home_button.text, "na linha filha dá para voltar")
	app.queue_free()
	var here := HOME.duplicate()
	here.isCurrent = true
	app = await _app(_transport([here]))
	screen = await _open(app, null)
	check(not screen.home_button.visible, "em casa, não")
	app.queue_free()


func test_the_old_world_leaves_in_slices() -> void:
	var old := Node.new()
	for i in 4:
		var branch := Node3D.new()
		old.add_child(branch)
		for j in 5:
			branch.add_child(MeshInstance3D.new())
	tree.root.add_child(old)
	var whole := old.get_child_count()
	var frames := Engine.get_process_frames()
	await Dismantle.run(old, 0) # #1062: fatia zero, um nó por quadro em qualquer máquina: 4 mil nós cabiam nos 6 ms de uma rápida
	check(not is_instance_valid(old), "o mundo antigo saiu inteiro (%d ramos)" % whole)
	check(Engine.get_process_frames() - frames >= 2 * 4 * 6, "a fatia vencida espera o próximo quadro, na leitura e na soltura")
	check(Dismantle.SLICE_MS <= 6, "no jogo a fatia cabe num quadro de 60 FPS")


func test_a_full_frame_leaves_the_rest_of_the_village_for_the_next_ones() -> void:
	const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
	var FrameCost := preload("res://Contract/frame_cost.gd")
	var renderer = NpcRenderer.new()
	tree.root.add_child(renderer)
	var store = preload("res://Store/world_store.gd").new()
	for id in 3:
		store.npcs[id] = {"id": id, "cell": Vector2i(id, 0), "action": 1}
	renderer.store = store
	var before: bool = FrameCost.unbounded_slices
	FrameCost.unbounded_slices = false
	renderer._born_frame = Engine.get_process_frames()
	renderer._born_usec = 1000000
	renderer.on_changed(0, Vector2i.ZERO, Vector2i.ZERO, 1)
	check(not renderer.nodes.has(0), "o quadro já gastou a fatia: não nasce agora")
	renderer.spawn_step(1000.0)
	check(renderer.nodes.has(0), "nasce na fatia seguinte")
	renderer._born_frame = -1
	renderer.on_changed(1, Vector2i.ZERO, Vector2i(1, 0), 1)
	check(renderer.nodes.has(1), "com folga, nasce na hora")
	FrameCost.unbounded_slices = before
	renderer.queue_free()


func test_a_standing_house_is_redrawn_in_a_later_slice_and_not_inside_the_delta() -> void:
	const Buildings := preload("res://Scenes/render/building_renderer.gd")
	var FrameCost := preload("res://Contract/frame_cost.gd")
	var store = preload("res://Store/world_store.gd").new()
	store.kind = "City"
	store.buildings[7] = preload("res://tests/test_party_walls_845.gd")._house(7, Vector2i.ZERO, Vector2i(6, 6), 1, Vector2i(0, 1))
	var renderer = Buildings.new()
	tree.root.add_child(renderer)
	renderer.rebuild(store)
	var before = renderer.nodes.get(7)
	check(before != null, "a casa está de pé")
	store.building_states[7] = {"id": 7, "closed": true}
	FrameCost.unbounded_slices = false
	renderer.restyle(store.buildings[7], store.building_states[7])
	check(renderer.nodes.get(7) == before, "o delta não a refaz")
	eq(renderer.pending_count(), 1)
	renderer.step(1000.0)
	FrameCost.unbounded_slices = true
	check(renderer.nodes.get(7) != before, "a fatia seguinte, sim")
	var labels = preload("res://Scenes/render/building_labels.gd").new()
	tree.root.add_child(labels)
	labels.rebuild(store, null, renderer.nodes)
	var label = labels.labels[7]
	var low: float = label.position.y
	renderer.nodes[7].set_meta("box", AABB(Vector3.ZERO, Vector3(6, 9, 6))) # a obra acabou: a casa é mais alta
	labels.settle(renderer.nodes)
	check(labels.labels[7] == label and label.position.y > 9.0 and label.position.y != low, "a placa sobe com ela, sem ser refeita")
	labels.queue_free()
	renderer.queue_free()


# --- o resto -----------------------------------------------------------------

func test_a_new_world_only_has_timelines_if_asked() -> void:
	var text := "{\"Seed\":1,\"Width\":4}"
	eq(JSON.parse_string(WorldEditor.with_timelines(text)).get("Multiverse"), {}, "marcado: liga com as regras do motor")
	var own := "{\"Seed\":1,\"Multiverse\":{\"MaxUniverses\":3}}"
	eq(WorldEditor.with_timelines(own), own, "o cenário que já traz as suas fica com elas")


func test_shader_and_sound_are_ready_to_play() -> void:
	check(Passage.SHADER.get_shader_uniform_list().any(func(u): return u.name == "undone"), "o shader compila")
	for part in ["undo", "between", "remake"]:
		var wave := PassageSound.samples(part)
		var peak := 0.0
		for value in wave:
			peak = maxf(peak, absf(value))
		check(wave.size() > 20000 and peak > 0.05 and peak <= 1.0, "o som '%s' existe e não estoura: pico %.2f" % [part, peak])
