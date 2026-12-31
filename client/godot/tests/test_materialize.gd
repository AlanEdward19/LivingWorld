extends "res://tests/test_base.gd"

const ActionMenu := preload("res://Scenes/action_menu.gd")
const Panels := preload("res://Scenes/panels.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const App := preload("res://Scenes/app.gd")
const Fx := preload("res://tests/fixtures.gd")


func _panel(transport, validate: bool = false) -> Object:
	var panel := Panels.NpcDetailPanel.new()
	var api := ApiClient.new(transport)
	api.validate_shapes = validate
	panel.api = api
	return panel


func _pooled() -> Dictionary:
	var detail := Fx.npc_inspect([], 2)
	detail.body["name"] = "NPC 9"
	return detail


func _transport() -> Object:
	var transport := FakeTransport.new()
	transport.on("GET /npcs/9", _pooled())
	var full := Fx.npc_inspect([], 0)
	full.body["name"] = "Ana de Verdade"
	transport.on("POST /npcs/9/materialize", full)
	return transport


func test_an_anonymous_pool_member_offers_to_be_detailed_and_get_never_materializes() -> void:
	var transport := _transport()
	var panel := _panel(transport)

	await panel.show_npc(9)

	eq(panel.lod, 2, "lod 2 oferece 'Ver em detalhe'")
	eq(panel.pooled_note.visible, true)
	check("anônima" in panel.pooled_note.text, panel.pooled_note.text) # #593: "Esta pessoa ainda é anônima"
	eq(transport.calls, ["GET /npcs/9"], "só o GET, que nunca materializa")
	panel.free()


func test_materialized_and_archived_npcs_do_not_show_the_button() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /npcs/1", Fx.npc_inspect([], 0))
	transport.on("GET /npcs/2", Fx.npc_inspect([], 1))
	var panel := _panel(transport)

	await panel.show_npc(1)
	eq(panel.lod, 0, "detalhado")
	await panel.show_npc(2)
	eq(panel.lod, 1, "arquivado")
	panel.free()


func test_materializing_posts_once_and_shows_the_full_sheet() -> void:
	var transport := _transport()
	var panel := _panel(transport)
	await panel.show_npc(9)

	await panel.materialize()

	eq(transport.calls, ["GET /npcs/9", "POST /npcs/9/materialize"], "comando explícito, uma vez")
	eq(panel._title.text, "Ana de Verdade", "a ficha completa substitui a anônima")
	eq(panel.lod, 0)
	eq(panel.pooled_note.visible, false)
	await panel.materialize()
	eq(transport.count_calls("POST /npcs/9/materialize"), 1, "já detalhado: não repete")
	panel.free()


func test_materialize_errors_warn_and_keep_the_anonymous_sheet() -> void:
	var transport := _transport()
	var panel := _panel(transport)
	var warnings: Array = []
	panel.warning.connect(func(text: String): warnings.append(text))
	await panel.show_npc(9)

	transport.on("POST /npcs/9/materialize", {"status": 404, "body": null})
	await panel.materialize()
	transport.on("POST /npcs/9/materialize", {"status": 500, "body": null})
	await panel.materialize()

	eq(warnings.size(), 2, "cada falha avisa")
	check("não existe mais" in warnings[0], warnings[0])
	check("erro 500" in warnings[1], warnings[1])
	eq(panel.lod, 2, "segue podendo tentar de novo")
	eq(panel._title.text, "Pessoa anônima")
	panel.free()


func test_the_materialize_reply_is_checked_against_the_frozen_npc_shape() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /npcs/9", _pooled())
	transport.on("POST /npcs/9/materialize", {"status": 200, "body": {"name": "só o nome"}})
	var panel := _panel(transport)
	var warnings: Array = []
	panel.warning.connect(func(text: String): warnings.append(text))
	panel.api.validate_shapes = false
	await panel.show_npc(9) # o GET do teste não tem a ficha inteira: sem validar aqui
	panel.api.validate_shapes = true

	await panel.materialize()

	eq(warnings.size(), 1, "resposta fora do contrato vira aviso")
	eq(panel._title.text, "Pessoa anônima", "e não troca a ficha")
	panel.free()


func test_a_reply_after_selecting_another_npc_is_dropped() -> void:
	var transport := SlowTransport.new()
	transport.on("GET /npcs/9", _pooled())
	transport.on("GET /npcs/5", Fx.npc_inspect([], 0))
	var full := Fx.npc_inspect([], 0)
	full.body["name"] = "Ana de Verdade"
	transport.on("POST /npcs/9/materialize", full)
	var panel := _panel(transport)
	await panel.show_npc(9)
	panel.materialize() # fica esperando
	await panel.show_npc(5)

	transport.release.emit()
	await Engine.get_main_loop().process_frame

	eq(panel.npc_id, 5)
	eq(panel._title.text, "Ana", "a resposta tardia do NPC 9 não sobrescreve o NPC 5")
	panel.free()


class SlowTransport extends "res://tests/fake_transport.gd":
	signal release()

	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		if path.contains("/materialize"):
			await release
		return await super.request(method, path, body, extra_headers)


func test_the_app_wires_the_button_and_the_warning_toast() -> void:
	var transport := _transport()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 5 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	var app := App.new()
	app.player_id = "p-1"
	tree.root.add_child(app)
	await app.start(transport, false)

	await app.select_npc(9)
	eq(app.inspector.main_button.text, "Ver em detalhe (E)", "a ação principal do anônimo")
	eq(ActionMenu.ids(app.inspector.actions_now()), ["materialize", "follow", "close"], "e nada do que só vale para quem já é conhecido")
	app.inspector.main_button.pressed.emit()
	await tree.process_frame
	eq(app.npc_panel.lod, 0, "o botão do app materializa")

	transport.on("POST /npcs/9/materialize", {"status": 500, "body": null})
	app.npc_panel.lod = 2
	await app.npc_panel.materialize()
	check(app.toasts.history.any(func(t: String) -> bool: return "erro 500" in t), "o aviso chega ao toast: " + str(app.toasts.history))
	app.queue_free()


func test_an_anonymous_sheet_hides_the_meaningless_blocks_and_names_it_anonymous() -> void:
	var transport := _transport()
	var panel := _panel(transport)
	await panel.show_npc(9)

	eq(panel._title.text, "Pessoa anônima", "sem nome real: título anônimo")
	eq(panel._subtitle.text, "faz parte da multidão da cidade")
	eq(panel._grid.visible, false, "sem barras de necessidades inventadas")
	eq(panel.details.visible, false)

	await panel.materialize()
	eq(panel._grid.visible, true, "materializado: barras voltam")
	eq(panel._title.text, "Ana de Verdade")
	panel.free()


func test_the_city_sheet_offers_to_meet_an_anonymous_resident_and_opens_its_sheet() -> void:
	var transport := _transport()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 5 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	var app := App.new()
	app.player_id = "p-1"
	tree.root.add_child(app)
	await app.start(transport, false)
	var indicators := {"population": 1, "wealth": 1, "health": 1, "inequality": 0.1, "economy": 1, "housing": 1}

	app.city_panel.show_city({"id": "c", "name": "Alfa", "indicators": indicators, "pendingResidentIds": []})
	app.inspector.current = {"kind": "city", "id": "c"}
	app.inspector.visible = true
	check(not "anonymous" in ActionMenu.ids(app.inspector.actions_now()), "sem moradores anônimos: nada a oferecer")
	app.city_panel.show_city({"id": "c", "name": "Alfa", "indicators": indicators, "pendingResidentIds": [{"value": 9}, {"value": 10}]})
	var offer: String = ActionMenu.find(app.inspector.actions_now(), "anonymous").text
	check("2 moradores anônimos" in offer, offer)

	await app.inspector.choose("anonymous")
	await tree.process_frame
	await tree.process_frame

	check(transport.calls.has("GET /npcs/9"), "abre a ficha do primeiro morador anônimo: " + str(transport.calls))
	eq(app.npc_panel.lod, 2, "e daí é só 'Ver em detalhe'")
	app.queue_free()


func test_the_technologies_button_stays_hidden_for_an_anonymous_resident() -> void:
	var transport := _transport()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 5 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	var anonymous := Fx.npc_inspect([], 2)
	anonymous.body["culture"] = {"id": 1}
	transport.on("GET /npcs/9", anonymous)
	transport.on("GET /cultures/1/technologies", {"status": 200, "body": [{"designId": 4, "function": "crossing", "works": true, "origin": "Invented", "inventorId": 12, "parentId": 0, "discoveredAtMs": 5 * 3600000, "knowers": 3, "cities": 2, "items": 1, "lost": false}]})
	var app := App.new()
	app.player_id = "p-1"
	tree.root.add_child(app)
	await app.start(transport, false)

	await app.select_npc(9)
	await tree.process_frame
	await tree.process_frame

	check(transport.calls.has("GET /cultures/1/technologies"), "a cultura foi consultada")
	eq(app.npc_panel.has_technologies, false, "a cultura tem tecnologias, mas o morador anônimo não mostra o botão")
	app.queue_free()
