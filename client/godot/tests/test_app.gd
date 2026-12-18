extends "res://tests/test_base.gd"

const App := preload("res://Scenes/app.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")


func _interior_envelope() -> Dictionary:
	var cells: Array = []
	for y in 3:
		for x in 3:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
	var env := Fx.snapshot(0, {
		"id": {"value": 4}, "city": {"value": "city-a"}, "buildingTypeId": -1, "occupancyModeled": true,
		"layout": {"floors": 2, "floorLayouts": [{"level": 0, "cells": cells}, {"level": 1, "cells": cells}]},
		"occupants": [{"npc": {"value": 1}, "floor": {"value": 1}, "localCell": {"x": 1, "y": 1}}],
	}, "Interior")
	env.scope.kind = 2
	return env


func _transport() -> Object:
	var transport := FakeTransport.new()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": [{"actionType": 1, "label": "Dormindo"}]})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 0 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": _world()})
	transport.on("GET /visual/subscribe?scope=Interior", {"status": 200, "body": _interior_envelope()})
	return transport


func _world() -> Dictionary:
	var env := Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")
	env.scope.kind = 0
	return env


func _app(transport) -> Node:
	var app := App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	return app


func test_enter_subscribes_and_focuses_the_house() -> void:
	var transport := _transport()
	var app = await _app(transport)
	eq(app.world_view.visible, true, "mundo aberto: tudo desenhado")

	await app.enter_building(4)

	check(transport.calls.any(func(c): return c.begins_with("GET /visual/subscribe?scope=Interior&refId=4")), "assina o escopo interior do prédio 4")
	eq(app.world_view.visible, true, "#249: a casa em foco não esconde o mundo: a cidade segue desenhada")
	eq(app.world_view.process_mode, Node.PROCESS_MODE_INHERIT, "e atualizada")
	eq(app.stream.scope_kind, "World", "a assinatura do mundo segue aberta")
	eq(app.interior_stream.scope_kind, "Interior", "a casa tem assinatura própria")
	eq(app.stage.active, true)
	eq(app.stage.interior_view.floor_count, 2)
	app.queue_free()


## #226/#227: dentro da casa em foco, a vizinhança do corpo vem dos painéis finos da planta e da câmera segue o ocupante do interior.
func test_inside_the_house_the_body_neighborhood_comes_from_the_thin_panels() -> void:
	var transport := _transport()
	var app = await _app(transport)
	var outside: Array = app.player_neighborhood(Vector2(0, 0))
	await app.enter_building(4)
	var view = app.stage.interior_view
	var cells: Array = [] # a planta do fixture: 3x3 de piso e o contorno em arestas de parede (#226), como o motor manda numa casa de verdade
	var walls: Array = []
	for y in 3:
		for x in 3:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
			if x == 0:
				walls.append({"a": {"x": -1, "y": y}, "b": {"x": 0, "y": y}, "material": 1})
			if x == 2:
				walls.append({"a": {"x": 2, "y": y}, "b": {"x": 3, "y": y}, "material": 1})
			if y == 0:
				walls.append({"a": {"x": x, "y": -1}, "b": {"x": x, "y": 0}, "material": 1})
			if y == 2:
				walls.append({"a": {"x": x, "y": 2}, "b": {"x": x, "y": 3}, "material": 1})
	view.show_interior({"building": 4, "floors": 1, "layout": [{"level": 0, "cells": cells, "walls": walls, "doors": []}], "occupants": []}, Vector2i(5, 5), app.labels)
	var middle: Vector3 = view.center()
	var near: Array = app.player_neighborhood(Vector2(middle.x, middle.z))
	check(not near[0].is_empty(), "painéis do interior ao redor do corpo")
	for entry in near[0]:
		check(minf(entry[0].size.x, entry[0].size.y) < 0.3, "só painéis finos (%s)" % entry[0].size)
	check(app.rig.camera.current, "a câmera do mundo é a única (sem câmera à parte)")
	check(outside[0].is_empty(), "fora, sem prédios por perto, nada a tocar")
	app.queue_free()


func _city() -> Dictionary:
	var env := Fx.snapshot(0, {
		"id": {"value": "city-a"}, "name": "Alfa", "location": {"x": 1, "y": 1}, "aggregatePool": {}, "residents": [],
		"pendingResidentIds": [], "buildings": [], "layers": {}, "portals": [],
		"indicators": {"population": 3, "wealth": 1, "health": 1, "inequality": 0, "economy": 1, "housing": 0},
		"livingState": {"npcs": []}, "bounds": {"x": 0, "y": 0, "width": 2, "height": 2}, "boundsAreDerived": true}, "City")
	env.scope.kind = 1
	return env


func _interior_delta(from_seq: int, to_seq: int, entered: Array, moved: Array, exited: Array) -> Dictionary:
	var env := Fx.delta(from_seq, to_seq)
	env.scope.kind = 2
	env.payload = {"atMs": (10 + to_seq) * 3600000, "buildingId": {"value": 4}, "entered": entered, "moved": moved, "changedFloor": [], "exited": exited}
	return env


func test_interior_delta_updates_occupants_without_polling() -> void:
	var transport = _transport()
	var app = await _app_with_transport(transport)
	await app.enter_building(4)
	var calls_before: int = transport.count_calls("GET /visual/subscribe?scope=Interior")
	eq(app.stage.interior_view.occupant_nodes.keys(), [1], "o snapshot trouxe um ocupante")

	app.stream.delta_applied.emit(_interior_delta(0, 1, [
		{"npc": {"value": 2}, "floor": {"value": 0}, "localCell": {"x": 1, "y": 1}, "action": 2}], [], []))
	eq(app.stage.interior_view.occupant_nodes.keys().size(), 2, "quem entrou aparece")

	app.stream.delta_applied.emit(_interior_delta(1, 2, [], [
		{"npc": {"value": 2}, "floor": {"value": 0}, "localCell": {"x": 1, "y": 1}, "action": 1}], []))
	eq(app.stage.interior_view.occupant_nodes[2].action, 1, "mudar de ação atualiza o NPC")

	app.stream.delta_applied.emit(_interior_delta(2, 3, [], [], [{"value": 1}]))
	eq(app.stage.interior_view.occupant_nodes.keys(), [2], "quem saiu some")
	eq(transport.count_calls("GET /visual/subscribe?scope=Interior"), calls_before, "nenhuma releitura do snapshot")
	app.queue_free()


func test_interior_delta_moves_an_occupant_to_another_floor() -> void:
	var transport = _transport()
	var app = await _app_with_transport(transport)
	await app.enter_building(4)
	var actor = app.stage.interior_view.occupant_nodes[1]
	eq(actor.get_meta("floor"), 1, "o snapshot põe o ocupante 1 no andar 1")

	var env := _interior_delta(0, 1, [], [], [])
	env.payload.changedFloor = [{"npc": {"value": 1}, "floor": {"value": 0}, "localCell": {"x": 1, "y": 1}, "action": null}]
	app.stream.delta_applied.emit(env)

	eq(app.store.interior.occupants[0].floor.value, 0, "a store registra o andar novo")
	eq(app.stage.interior_view.occupant_nodes[1].get_meta("floor"), 0, "a cena também")
	eq(app.stage.interior_view.occupant_nodes[1].position.y, 0.0, "e a altura do ocupante muda")
	app.queue_free()


func _app_with_transport(transport) -> Node:
	var app := App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	return app


func test_exit_returns_to_the_previous_city_scope() -> void:
	var transport = _transport()
	transport.on("GET /visual/subscribe?scope=City", {"status": 200, "body": _city()})
	var app = await _app(transport)
	await app.enter_scope("City", "city-a")
	await app.enter_building(4)
	var before: int = transport.count_calls("GET /visual/subscribe?scope=City")

	await app.exit_building()

	eq(transport.count_calls("GET /visual/subscribe?scope=City"), before, "#249: sair da casa não pede a cidade de novo: ela nunca saiu")
	eq(app.store.kind, "City")
	eq(app.list_panel.city_filter, "city-a", "a lista segue o escopo atual")
	app.queue_free()


func test_offline_shows_banner_text_and_recovers() -> void:
	var transport := FakeTransport.new()
	var attempts: Array = []
	transport.on("GET /visual/subscribe", func(_p):
		attempts.append(1)
		if attempts.size() < 3:
			return {"status": 0, "body": null}
		return {"status": 200, "body": _world()})
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 0 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	var app := App.new()
	tree.root.add_child(app)
	var seen: Array = []
	await app.start(transport, false, func(seconds: float):
		seen.append("%s|%s|%s" % [app.banner.visible, app.banner.text, seconds]))

	check(seen[0].begins_with("true|sem conexão"), "o aviso 'sem conexão' aparece: " + seen[0])
	check("nova tentativa em 1 s" in seen[0], "mostra a espera: " + seen[0])
	check("em 2 s" in seen[1], seen[1])
	eq(app.banner.visible, false, "o aviso some ao reconectar")
	app.queue_free()


func test_exit_restores_exterior_and_scope() -> void:
	var transport := _transport()
	var app = await _app(transport)
	await app.enter_building(4)
	var before: int = transport.count_calls("GET /visual/subscribe?scope=World")

	await app.exit_building()

	eq(app.world_view.visible, true, "mundo desenhado")
	eq(app.world_view.process_mode, Node.PROCESS_MODE_INHERIT, "e atualizado")
	eq(app.stage.active, false)
	for id in app.world_view.buildings.nodes:
		check((app.world_view.buildings.nodes[id] as Node3D).is_visible_in_tree(), "#227: ao sair, o prédio %s do mundo volta a se desenhar" % id)
	check(app.stage.interior_view.ceiling == null or not app.stage.interior_view.ceiling.visible, "#227: o forro da casa não fica no mundo")
	eq(transport.count_calls("GET /visual/subscribe?scope=World"), before, "#249: sair da casa não refaz a assinatura do mundo")
	eq(app.store.kind, "World")
	app.queue_free()


func test_calendar_comes_from_world_calendar_route() -> void:
	var transport = _transport()
	transport.on("GET /world/calendar", {"status": 200, "body": {"daysPerMonth": 10, "hoursPerDay": 12, "hoursPerMonth": 120, "hoursPerYear": 480, "monthsPerYear": 4}})
	var app = await _app(transport)

	eq(app.day_cycle.hours_per_day, 12.0, "o dia do céu usa o calendário do servidor")
	eq(app.day_cycle.days_per_month, 10)
	eq(app.day_cycle.months_per_year, 4)
	app.queue_free()


func test_camera_scope_is_published_to_the_observation_registry() -> void:
	var transport = _transport()
	transport.on("GET /visual/subscribe?scope=City", {"status": 200, "body": _city()})
	transport.on("POST /observation/scope", {"status": 200, "body": null})
	var app = await _app(transport)
	var sent: Array = transport.bodies["POST /observation/scope"]
	eq(sent.back().scope, {"kind": "World"}, "mundo-múndi")

	await app.enter_scope("City", "city-a")
	eq(sent.back().scope, {"kind": "City", "cityId": "city-a"}, "cidade em foco")
	check(String(sent.back().sourceId).begins_with("godot-"), "fonte estável da sessão")

	await app.enter_building(4)
	eq(sent.back().scope, {"kind": "Building", "cityId": "city-a", "buildingId": "4"}, "interior aberto")

	await app.release_observation()
	eq(sent.back().scope, null, "sair retira a fonte")
	app.queue_free()


func test_open_brain_panel_refreshes_on_clock_tick_and_dates_use_the_server_calendar() -> void:
	var transport = _transport()
	transport.on("GET /npcs/7", Fx.npc_inspect([Fx.trace_entry(10, 0)]))
	var app = await _app(transport)
	await app.open_brain(7)
	var before: int = transport.count_calls("GET /npcs/7")

	app._on_clock_status({"atMs": 55 * 3600000, "ticksPerSecond": 1.0, "isPaused": false, "year": 0})
	await app.get_tree().process_frame

	eq(transport.count_calls("GET /npcs/7"), before + 1, "a hora nova do relógio atualiza o painel aberto")
	app.day_cycle.set_calendar({"hoursPerDay": 10, "daysPerMonth": 5, "monthsPerYear": 2})
	eq(app._date_text(123), "Ano 2 · Mês 1 · Dia 3 · 07:00", "data pelo calendário do servidor, não 24 h/30 dias (o ano 1 do motor é o 2º, #557)")
	app.queue_free()


func _find_button(node: Node, text: String) -> Button:
	for child in node.get_children():
		if child is Button and child.text == text:
			return child
		var found := _find_button(child, text)
		if found != null:
			return found
	return null


func test_brain_button_and_b_key_open_and_close_the_panel_with_dated_timeline() -> void:
	var transport = _transport()
	transport.on("GET /npcs/7", Fx.npc_inspect([Fx.trace_entry(55, 0)]))
	var app = await _app(transport)
	app.day_cycle.set_calendar({"hoursPerDay": 10, "daysPerMonth": 5, "monthsPerYear": 2})
	await app.select_npc(7)

	_find_button(app.npc_panel, "Cérebro (B)").pressed.emit()
	await app.get_tree().process_frame
	eq(app.brain_panel.is_open, true, "o botão Cérebro abre o painel")
	check("Ano 1 · Mês 2 · Dia 1 · 12:00" in app.brain_panel.timeline.get_item_text(0), "a linha do tempo usa a data do calendário: " + app.brain_panel.timeline.get_item_text(0))

	var key := InputEventKey.new()
	key.keycode = KEY_B
	key.pressed = true
	app._unhandled_input(key)
	eq(app.brain_panel.is_open, false, "B fecha")
	app._unhandled_input(key)
	await app.get_tree().process_frame
	eq(app.brain_panel.is_open, true, "B reabre para o NPC selecionado")
	app.queue_free()


class _StubApp extends Node:
	var released := false

	func release_observation() -> void:
		released = true


func test_returning_to_the_menu_retires_the_observation_source() -> void:
	var boot = load("res://Scenes/boot.gd").new()
	tree.root.add_child(boot)
	var stub := _StubApp.new()
	boot.app = stub
	boot._transport = FakeTransport.new()
	await boot._show_menu()
	eq(stub.released, true, "voltar ao menu retira a fonte de observação")
	boot.free()


func test_closing_the_window_releases_observation_before_quitting() -> void:
	var boot = load("res://Scenes/boot.gd").new()
	var stub := _StubApp.new()
	boot.quit_fn = func(): pass # a _ready não deve pôr o quit real
	tree.root.add_child(boot)
	boot.app = stub
	var quit_calls: Array = []
	boot.quit_fn = func(): quit_calls.append(stub.released)

	boot._notification(Node.NOTIFICATION_WM_CLOSE_REQUEST)
	boot._notification(Node.NOTIFICATION_WM_CLOSE_REQUEST)
	await tree.process_frame

	eq(quit_calls, [true], "sai uma vez, depois de retirar a fonte")
	boot.free()


class _HangingApp extends Node:
	func release_observation() -> void:
		await Engine.get_main_loop().create_timer(60.0).timeout


func test_closing_the_window_does_not_hang_when_the_server_does_not_answer() -> void:
	var boot = load("res://Scenes/boot.gd").new()
	var quit_calls: Array = []
	boot.quit_fn = func(): quit_calls.append(true)
	boot.quit_grace = 0.05
	tree.root.add_child(boot)
	boot.app = _HangingApp.new()
	check(boot.QUIT_GRACE <= 2.0, "o teto real de espera é de no máximo 2 s")

	boot.quit_gracefully()
	eq(quit_calls, [], "ainda esperando o servidor")
	await wait_until(func(): return not quit_calls.is_empty())

	eq(quit_calls, [true], "o prazo vencido sai sozinho, sem ninguém liberar a espera")
	boot.free()


func test_the_window_close_request_is_intercepted_so_release_can_finish() -> void:
	var boot = load("res://Scenes/boot.gd").new()
	boot.quit_fn = func(): pass
	tree.root.add_child(boot)
	eq(boot.get_tree().auto_accept_quit, false, "sem isto o Godot sairia antes de retirar a fonte")
	boot.free()


## #227: o motor diz que o corpo está no prédio (pose): o app entra na casa com a câmera do jogador; diz que saiu: volta ao mundo.
func test_body_inside_by_the_pose_enters_the_house_with_the_player_camera_and_leaving_goes_back() -> void:
	var transport := _transport()
	var app = await _app(transport)
	app.player_hud.is_active = true
	app.player_hud.npc_id = 1
	app.rig.set_mode(app.rig.THIRD)
	await app._on_player_placed(4, 1)
	await app.get_tree().process_frame
	eq(app.stage.active, true, "dentro do prédio: a casa em foco")
	eq(app.stage.interior_view.immersive, true, "sem corte de maquete: câmera do jogador")
	var blockers: Array = app.camera_blockers()
	eq(blockers.size(), 1, "só os painéis finos da casa contam para a câmera")
	eq(bool(blockers[0][4]), true, "marcada como interior")
	check(app.player_actor() == app.stage.interior_view.occupant_nodes.get(1), "o corpo é o ocupante da casa")
	await app._on_player_placed(4, 1)
	eq(app.stage.active, true, "pose repetida não reentra")
	await app._on_player_placed(-1, 0)
	eq(app.stage.active, false, "o motor diz que saiu: volta ao mundo")
	eq(app.player_hud.is_active, true, "a posse fica")
	eq(app.rig.mode, app.rig.THIRD, "o modo de câmera fica")
	app.queue_free()
