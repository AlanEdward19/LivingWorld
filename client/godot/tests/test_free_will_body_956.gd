extends "res://tests/test_base.gd"
## #956: o jogador solta as teclas fora da vila e o livre-arbítrio leva o corpo para casa. O cliente relê a pose (a figura anda até onde o
## motor a tem, ou a cena corta se ficou longe demais), volta a assinar o retrato certo, e a forma e o poder aparecem no corpo.

const PlayerHud := preload("res://Scenes/player_hud.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const BodyScope := preload("res://Scenes/body_scope.gd")
const Border := preload("res://tests/test_body_scope.gd")
const T := preload("res://tests/test_inspector.gd")
const O := preload("res://tests/observable_fixtures.gd")

const BODY := 7
const REACH := 32 ## como o motor manda em `livingState.bodyReach`

var _at := Vector2(5.5, 5.5) ## onde o motor tem o corpo
var _asked := 0
var _commands: Array = []


func _hud() -> PlayerHud:
	_at = Vector2(5.5, 5.5)
	_asked = 0
	var transport := FakeTransport.new()
	transport.on("POST /sessions", {"status": 200, "body": {"sessionToken": "tok", "playerId": "p-1"}})
	transport.channel_replier = func(command: Dictionary) -> Dictionary:
		var body: Variant = {"npcId": BODY, "playerId": "p-1"}
		if String(command.command) in ["walk", "pose"]:
			_asked += 1
			_commands.append(String(command.command))
			body = {"playerId": "p-1", "npcId": BODY, "x": floori(_at.x), "y": floori(_at.y), "buildingId": null, "floor": 0,
				"fx": _at.x, "fy": _at.y, "speedMps": 1.4, "cellMeters": 1.5}
		return {"seq": command.seq, "ok": true, "status": 200, "body": body}
	var hud := PlayerHud.new()
	hud.api = ApiClient.new(transport)
	hud.labels = ActionLabels.new()
	hud.player_id = "p-1"
	hud.session_enabled = true
	tree.root.add_child(hud)
	await hud.incarnate(BODY, "Helena")
	hud.sync_pose()
	check(await wait_until(func(): return hud.fine != Vector2.INF, 120), "preparo: a pose chegou")
	hud.free_will = true
	_commands.clear()
	return hud


func test_the_figure_walks_with_the_body_the_engine_moves_without_an_order() -> void:
	var hud := await _hud()
	var cuts: Array = []
	hud.carried.connect(func(text: String): cuts.append(text))
	var before := hud.fine
	_at = Vector2(7.3, 5.5) # o motor já deu o primeiro passo
	hud.engine_at(Vector2i(7, 5))
	var worst := 0.0
	for _i in 400:
		_at.x = minf(_at.x + 0.02, 12.5) # e segue andando até a porta
		await tree.process_frame
		worst = maxf(worst, hud.fine.distance_to(before))
		before = hud.fine
	check(hud.fine.distance_to(Vector2(12.5, 5.5)) < 0.1, "a figura chegou aonde o motor a levou: %s" % hud.fine)
	check(worst < 1.0, "andando, sem pulo (maior passo num quadro: %.2f células)" % worst)
	eq(cuts, [], "perto, a cena não corta")
	check(not "walk" in _commands and "pose" in _commands, "a pose é lida sem mandar passo (o motor não a registra)")
	hud.queue_free()


func test_a_body_already_far_away_cuts_the_scene_and_says_so() -> void:
	var hud := await _hud()
	var cuts: Array = []
	hud.carried.connect(func(text: String): cuts.append(text))
	_at = Vector2(40.5, 5.5)
	hud.engine_at(Vector2i(40, 5))
	check(await wait_until(func(): return hud.fine.distance_to(_at) < 0.1, 120), "o corpo aparece onde o motor o tem: %s" % hud.fine)
	eq(cuts.size(), 1, "a cena corta uma vez")
	check("Helena" in String(cuts[0]) if not cuts.is_empty() else false, "e a tela diz quem saiu: %s" % [cuts])
	check(not "vontade" in String(cuts[0]) if not cuts.is_empty() else false, "sem afirmar o motivo: só o motor o sabe (#967)")
	hud.queue_free()


## O salto (26 m), o fio (60 m) e o teletransporte só mudam a célula na chegada: longe, mas por ordem do jogador.
func test_a_leap_a_thread_and_a_teleport_are_not_free_will() -> void:
	for kind in ["leap", "tether", "teleport"]:
		var hud := await _hud()
		var cuts: Array = []
		hud.carried.connect(func(text: String): cuts.append(text))
		if kind == "teleport":
			hud.note_power_use() # a ordem saiu do painel de poderes
		else:
			hud.note_power({"air": {"kind": kind}, "casts": []}) # no ar; a célula ainda é a da saída
			hud._power_moved_ms = -100000 # um arco longo: o último aviso do motor já ficou para trás
		_at = Vector2(40.5, 5.5)
		hud.engine_at(Vector2i(40, 5)) # pousou
		hud.note_power({"air": {}, "casts": []})
		check(await wait_until(func(): return hud.fine.distance_to(_at) < 0.1, 120), "%s: o corpo aparece onde chegou: %s" % [kind, hud.fine])
		for _i in 30:
			await tree.process_frame
		eq(cuts, [], "%s: a cena não corta e a tela não diz que a pessoa saiu do lugar" % kind)
		hud.queue_free()


func test_a_body_that_stays_put_is_not_asked_forever() -> void:
	var hud := await _hud()
	hud.engine_at(Vector2i(9, 9)) # a célula do prédio em que ela está, longe da posição fina
	for _i in 600:
		await tree.process_frame
	hud._following = false
	var before := _asked
	hud.engine_at(Vector2i(9, 9))
	for _i in 60:
		await tree.process_frame
	eq(_asked, before, "a mesma célula não abre outra série de perguntas")
	hud.queue_free()


func test_the_scope_the_motor_put_the_body_in_is_asked_again() -> void:
	var border := Border.new()
	border.tree = tree
	var app = await border._player_app()
	app.store.body_reach = 0
	app.player_hud.fine = Vector2(40.5, 15.5) # o jogador saiu da vila e soltou as teclas
	var world: Dictionary = border._world()
	world.payload.livingState = {"npcs": [{"id": {"value": BODY}, "location": {"x": 40, "y": 15}, "currentAction": 0}]}
	app.session.on_snapshot(world)
	app.store.cities = {"city-a": {"bounds": Rect2i(10, 10, 12, 12)}}
	app.stream.transport.on("GET /players/", {"status": 200, "body": {"playerId": "p-1", "npcId": BODY, "x": 15, "y": 15, "buildingId": null,
		"floor": 0, "fx": 15.5, "fy": 15.5, "speedMps": 1.4, "cellMeters": 1.5}})
	var before: int = border._asked(app.stream.transport, "scope=City")
	app.store.npc_changed.emit(BODY, Vector2i(40, 15), Vector2i(15, 15), 0) # o livre-arbítrio o levou para dentro
	check(await wait_until(func(): return border._asked(app.stream.transport, "scope=City") > before, 240),
		"o cliente volta a assinar a cidade em que o motor tem o corpo (na tela: %s)" % app.player_hud.fine)
	app.queue_free()


func test_the_world_portrait_brings_the_body_and_its_form_even_inside_a_town() -> void:
	var app = await T.make_app(tree, T.transport())
	var world := T.world()
	world.payload.externalNpcs = []
	world.payload.livingState = {"bodyReach": REACH, "npcs": [{"id": {"value": BODY}, "location": {"x": 7, "y": 7}, "currentAction": 0,
		"power": {"manifested": true, "formId": "chama", "charge": 0, "energy": 5, "energyMax": 10, "casts": []}}]}
	app.session.on_snapshot(world)
	check(app.store.npcs.has(BODY), "o corpo conduzido está no retrato do mundo, mesmo sem ser externo")
	eq(String(app.store.npcs.get(BODY, {}).get("power", {}).get("form", "")), "chama", "com a forma que ele assumiu")
	eq(app.store.body_reach, REACH, "e o alcance vem do motor")
	app.queue_free()


## O que tira a figura da vista; vazio = é a mesma e está à vista.
func _sight(app, id: int) -> String:
	var now = app.world_view.npc_nodes.get(BODY)
	if now == null or not is_instance_valid(now):
		return "sem figura (no retrato: %s)" % app.store.npcs.has(BODY)
	if now.get_instance_id() != id:
		return "outra figura (conduzida: %s)" % now.driven
	var up: Node = now
	while up != null:
		if up is Node3D and not up.visible:
			return "escondida por %s" % up.get_path()
		up = up.get_parent()
	return ""


## Ida e volta entre o retrato da cidade e o do mundo: a figura é a mesma e fica à vista em todos os quadros, com a forma.
func test_the_figure_never_blinks_when_the_portrait_changes() -> void:
	var border := Border.new()
	border.tree = tree
	var app = await border._player_app()
	var body: Node3D = app.world_view.npc_nodes[BODY]
	var id := body.get_instance_id()
	# o corpo do jogador como o jogo o tem: conduzido e na posição fina. O preparo deixava a figura solta na célula do molde, longe dali: o retrato novo a
	# levava como a qualquer pessoa, e o véu do #782 a escondia no caminho
	body.position = Vector3(app.player_hud.fine.x, body.position.y, app.player_hud.fine.y)
	app._on_player_fine(app.player_hud.fine)
	check(body.driven, "preparo: a figura é a do corpo conduzido")
	eq(_sight(app, id), "", "preparo: a figura está à vista antes da troca")
	var person := {"id": {"value": BODY}, "location": {"x": 15, "y": 15}, "currentAction": 0,
		"power": {"manifested": true, "formId": "chama", "charge": 0, "energy": 5, "energyMax": 10, "casts": []}}
	var world: Dictionary = border._world()
	world.payload.livingState = {"bodyReach": REACH, "npcs": [person]}
	var city: Dictionary = O.city()
	city.payload.livingState.npcs = [person]
	city.payload.livingState["bodyReach"] = REACH
	# toda assinatura traz o corpo, como o servidor (o retrato vazio do molde é o que ele nunca manda)
	app.stream.transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": world})
	app.stream.transport.on("GET /visual/subscribe?scope=City", {"status": 200, "body": city})
	for scope in [["World", ""], ["City", "city-a"], ["World", ""]]:
		app.enter_scope(scope[0], scope[1]) # sem esperar: os quadros entre o pedido e o retrato também contam
		var drawn := 0
		for frame in 240:
			await tree.process_frame
			var gone := _sight(app, id)
			eq(gone, "", "indo para %s, quadro %d (na tela: %s): a mesma figura segue à vista" % [scope[0], frame, app.store.kind])
			if gone != "":
				app.queue_free()
				return
			drawn += 1 if app.store.kind == scope[0] else 0
			if drawn >= 12:
				break
		check(drawn >= 12, "o retrato %s chegou" % scope[0])
		eq(String(app.store.npcs.get(BODY, {}).get("power", {}).get("form", "")), "chama", "e a forma veio com ele")
	app.queue_free()


func test_the_village_stays_while_the_body_is_near_its_border() -> void:
	var city := {"id": "city-a", "bounds": Rect2i(10, 10, 12, 12)}
	var cities := {"city-a": {"bounds": Rect2i(10, 10, 12, 12)}, "city-b": {"bounds": Rect2i(40, 10, 12, 12)}}
	eq(BodyScope.wanted("City", Vector2(23.5, 15.5), city, cities, REACH), [], "um passo fora da vila: ela segue desenhada")
	eq(BodyScope.wanted("City", Vector2(15.5, 55.5), city, cities, REACH), ["World", ""], "além do alcance: o mundo")
	eq(BodyScope.wanted("City", Vector2(45.5, 15.5), city, cities, REACH), ["City", "city-b"], "dentro da outra vila: vale a outra")
	eq(BodyScope.wanted("World", Vector2(15.5, 52.5), city, cities, REACH), ["City", "city-a"], "de volta ao alcance: a cidade")
	eq(BodyScope.wanted("World", Vector2(15.5, 53.5), city, cities, REACH), [], "na borda do alcance: o mundo serve (histerese)")
	var last: float = city["bounds"].end.y - 0.5 # a última célula da vila
	eq([-1, 0, 1].map(func(d): return BodyScope.wanted("City", Vector2(15.5, last + REACH + d), city, cities, REACH)), [[], [], ["World", ""]], "uma célula antes, na borda e uma depois")
	var near := {"city-a": cities["city-a"], "city-b": {"bounds": Rect2i(10, int(last) + REACH + 9, 12, 12)}}
	eq(BodyScope.wanted("City", Vector2(15.5, last + REACH + 1), city, near, REACH), ["City", "city-b"], "além do alcance de uma e perto de outra: vai direto à outra")


func test_a_power_construct_beyond_the_border_is_drawn_and_a_far_field_is_not() -> void:
	var Processes := preload("res://Scenes/render/process_renderer.gd")
	var shown := Processes.new()
	shown.store = {"processes": {1: {"has_cell": true, "cell": Vector2i(25, 15), "kind": "extraordinary-construct"},
		2: {"has_cell": true, "cell": Vector2i(25, 15), "kind": "crop"}}}
	shown.bounds_filter = Rect2i(10, 10, 12, 12)
	shown.power_filter = Rect2i(10, 10, 12, 12).grow(REACH)
	eq(shown.visible_processes().map(func(p): return p.kind), ["extraordinary-construct"], "a barreira erguida fora da borda aparece; a lavoura de fora, não")
	shown.free()


func test_the_paper_read_by_free_will_does_not_open_the_vacancies() -> void:
	var hud := PlayerHud.new()
	var shown: Array = []
	hud._show_vacancies_hook = func(list: Array): shown.append(list.size())
	var vacancy := [{"career": "ensino", "employer": 3, "title": "Monitor escolar", "wagePerHour": 9, "chance": 0.5}]
	hud._note_career({"stopKinds": [], "notices": [], "listings": [], "job": null})
	hud._note_career({"stopKinds": [], "notices": [{"id": 1, "kind": "search", "text": "1 vaga"}], "listings": vacancy, "job": null})
	eq(shown, [], "ninguém mandou ler: a roda não abre e o mundo não para")
	hud._asked_search = true
	hud._note_career({"stopKinds": [], "notices": [{"id": 2, "kind": "search", "text": "1 vaga"}], "listings": vacancy, "job": null})
	eq(shown, [1], "o jogador mandou ler: as vagas abrem")
	hud.free()


## #1442: dois cliques seguidos (o relógio parado pela janela) desligavam e religavam o cuidado no mesmo instante.
func test_one_touch_is_one_switch_and_the_screen_says_it_at_once() -> void:
	var transport := FakeTransport.new()
	var sent: Array = []
	transport.on("POST /sessions", {"status": 200, "body": {"sessionToken": "tok", "playerId": "p-1"}})
	transport.channel_replier = func(command: Dictionary) -> Dictionary:
		var body: Variant = {"npcId": BODY, "playerId": "p-1"}
		if String(command.command) == "interact":
			sent.append(String(command.verb))
			body = {"kind": "will", "id": BODY, "verb": command.verb, "quantity": 0, "value": 0, "outcome": "done", "note": "feito", "pose": {"npcId": BODY, "playerId": "p-1", "x": 5, "y": 5}}
		return {"seq": command.seq, "ok": true, "status": 200, "body": body}
	var hud := PlayerHud.new()
	hud.api = ApiClient.new(transport)
	hud.labels = ActionLabels.new()
	hud.player_id = "p-1"
	hud.session_enabled = true
	tree.root.add_child(hud)
	await hud.incarnate(BODY, "Helena")
	hud._note_own_care(true, false)
	await hud.toggle_free_will()
	eq(hud.free_will, false, "a tela já diz desligado, sem esperar a próxima leitura")
	await hud.toggle_free_will()
	eq(sent, ["freewill:off"], "o segundo clique do mesmo toque não desfaz o primeiro")
	hud._note_own_care(true, false) # uma leitura pedida antes da troca chega depois dela
	eq(hud.free_will, false, "a leitura velha não desmente a troca")
	hud._will_until = 0
	hud._note_own_care(false, false)
	await hud.toggle_free_will()
	eq(sent, ["freewill:off", "freewill:on"], "passado o toque, o botão liga de novo")
	hud._will_until = 0
	hud._note_own_care(false, false)
	eq(hud.free_will, false, "quem manda no que se mostra é o motor")
	hud.queue_free()
