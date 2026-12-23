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

const BODY := 7
const REACH := 32 ## como o motor manda em `livingState.bodyReach`

var _at := Vector2(5.5, 5.5) ## onde o motor tem o corpo
var _asked := 0


func _hud() -> PlayerHud:
	_at = Vector2(5.5, 5.5)
	_asked = 0
	var transport := FakeTransport.new()
	transport.on("POST /sessions", {"status": 200, "body": {"sessionToken": "tok", "playerId": "p-1"}})
	transport.channel_replier = func(command: Dictionary) -> Dictionary:
		var body: Variant = {"npcId": BODY, "playerId": "p-1"}
		if String(command.command) == "walk":
			_asked += 1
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
	app.session.on_snapshot(border._world())
	app.store.cities = {"city-a": {"bounds": Rect2i(10, 10, 12, 12)}}
	app.stream.transport.on("POST /players/", {"status": 200, "body": {"playerId": "p-1", "npcId": BODY, "x": 15, "y": 15, "buildingId": null,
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
	eq(String(app.store.npcs.get(BODY, {}).get("power", {}).get("formId", "")), "chama", "com a forma que ele assumiu")
	eq(app.store.body_reach, REACH, "e o alcance vem do motor")
	app.queue_free()


func test_the_village_stays_while_the_body_is_near_its_border() -> void:
	var city := {"id": "city-a", "bounds": Rect2i(10, 10, 12, 12)}
	var cities := {"city-a": {"bounds": Rect2i(10, 10, 12, 12)}, "city-b": {"bounds": Rect2i(40, 10, 12, 12)}}
	eq(BodyScope.wanted("City", Vector2(23.5, 15.5), city, cities, REACH), [], "um passo fora da vila: ela segue desenhada")
	eq(BodyScope.wanted("City", Vector2(15.5, 55.5), city, cities, REACH), ["World", ""], "além do alcance: o mundo")
	eq(BodyScope.wanted("City", Vector2(45.5, 15.5), city, cities, REACH), ["City", "city-b"], "dentro da outra vila: vale a outra")
	eq(BodyScope.wanted("World", Vector2(15.5, 52.5), city, cities, REACH), ["City", "city-a"], "de volta ao alcance: a cidade")
	eq(BodyScope.wanted("World", Vector2(15.5, 53.5), city, cities, REACH), [], "na borda do alcance: o mundo serve (histerese)")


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
