extends "res://tests/test_base.gd"
## #125 fatia C: a janela "História da cidade" com as duas visões, a cadeia de causas e o legado.

const SocietyWindow := preload("res://Scenes/society_window.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")

const ActionMenu := preload("res://Scenes/action_menu.gd")
const Inspector := preload("res://tests/test_inspector.gd")
const Registry := preload("res://Store/entity_registry.gd")

const H := 3600000
const TALES := {"cityId": "a", "view": "belief", "tales": [
	{"reportId": 1, "kind": "Starvation", "text": "A fome causou uma morte", "toldAtMs": 12 * H, "toldMagnitude": 0.8}]}
const MILESTONES := {"cityId": "a", "view": "truth", "legacy": null, "cities": [{"id": "m", "name": "Mãe Velha"}], "milestones": [
	{"kind": "founded", "firstAtMs": 1 * H, "lastAtMs": 1 * H, "count": 1, "eventId": 1, "otherCity": "m", "causes": [], "systems": ["fundacao"],
		"chainComplete": true, "before": null, "after": null},
	{"kind": "emigration", "firstAtMs": 20 * H, "lastAtMs": 40 * H, "count": 3, "eventId": 9, "otherCity": "m", "causes": [
			{"eventId": 7, "atMs": 15 * H, "kind": "Starvation", "text": "A fome causou uma morte", "sourceSystem": "NpcDeath"}],
		"systems": ["NpcDeath", "emigration"], "chainComplete": false, "before": {"population": 40.0}, "after": {"population": 31.0}}]}
const LEGACY := {"heir": "m", "endedAtMs": 50 * H, "daughters": [{"city": "f", "foundedAtMs": 9 * H, "livesOnIn": "f"}],
	"technologies": [{"key": "4.2", "category": "ferramenta", "cultureId": 1, "fromHere": true, "passedToHeir": true, "usedBy": ["m"]}],
	"founderDescendants": 2}


class LateTruth extends "res://tests/fake_transport.gd":
	signal arrived

	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		if "view=truth" in path:
			await arrived
		return super(method, path, body, extra_headers)


func _window(transport, truth := true, validate := false) -> Object:
	var api := ApiClient.new(transport)
	api.validate_shapes = validate
	var window := SocietyWindow.new()
	window.api = api
	window.truth_enabled = truth
	window.date_of = func(tick: int) -> String: return "dia %d" % tick
	window.city_name_of = func(id: String) -> String: return {"m": "Mãe", "f": "Filha"}.get(id, id)
	return window


func _transport() -> Object:
	var transport := FakeTransport.new()
	transport.on("GET /cities/a/trajectory?view=belief", {"status": 200, "body": TALES})
	transport.on("GET /cities/a/trajectory?view=truth", {"status": 200, "body": MILESTONES})
	return transport


func test_opens_on_what_the_residents_tell_and_hides_the_truth_without_the_credential() -> void:
	var transport := _transport()
	var window := _window(transport, false, true)

	await window.show_city("a", "Alfa")

	eq(transport.calls, ["GET /cities/a/trajectory?view=belief"], "nunca pede a verdade sozinha")
	eq(window._title.text, "História de Alfa")
	eq(window.rows.map(func(r): return r.title), ["dia 12: A fome causou uma morte"])
	eq(window.truth_check.visible, false)
	window.free()


## #1196: quem só assiste vê a chave da verdade sem credencial; quem conduz alguém, não.
func test_whoever_only_watches_is_offered_the_truth() -> void:
	var transport := _transport()
	var window := _window(transport, false)
	var state := {"watching": true}
	window.watching = func() -> bool: return state.watching
	await window.show_city("a", "Alfa")
	eq(window.truth_check.visible, true)
	await window.set_view("truth")
	eq(window.rows.size(), 2)
	transport.on("GET /cities/a/trajectory?view=truth", {"status": 403, "body": null})
	await window.set_view("belief")
	await window.set_view("truth")
	check("quem assiste um mundo que ninguém joga" in window._empty.text, window._empty.text)
	state.watching = false
	await window.show_city("a", "Alfa")
	eq(window.truth_check.visible, false)
	window.free()


## #1195: os números do ano antes e do seguinte, e o aviso de quando não há.
func test_the_numbers_of_the_years_around_a_milestone_are_said() -> void:
	var transport := _transport()
	var famine: Dictionary = MILESTONES.milestones[1].merged({"before": {"population": 40.0, "food": 900.0, "unemployment_rate": 0.1}, "after": {"population": 31.0, "food": 120.0, "unemployment_rate": 0.25}}, true)
	transport.on("GET /cities/a/trajectory?view=truth", {"status": 200, "body": MILESTONES.merged({"milestones": [famine, famine.merged({"after": null}, true)]}, true)})
	var window := _window(transport)
	await window.show_city("a", "Alfa")
	await window.set_view("truth")
	eq(window.rows[0].detail, "3 pessoas · Mãe Velha · habitantes: 40 antes, 31 depois · comida guardada: 900 antes, 120 depois · sem trabalho: 10% antes, 25% depois")
	eq(window.rows[1].detail, "3 pessoas · Mãe Velha · sem números guardados do ano seguinte")
	window.free()


func test_the_truth_shows_milestones_numbers_and_opens_the_chain_on_click() -> void:
	var window := _window(_transport(), true, true)
	await window.show_city("a", "Alfa")

	await window.set_view("truth")

	eq(window.rows.map(func(r): return r.title), ["dia 1: Fundação", "dia 20 a dia 40: Partidas"])
	eq(window.rows[0].why_box, null, "sem causa registrada não há botão")
	eq(window.rows[1].detail, "3 pessoas · Mãe Velha · habitantes: 40 antes, 31 depois")
	eq(window.rows[1].why, ["dia 15: A fome causou uma morte", "O que veio antes disso não está registrado."])
	eq(window.rows[1].why_box.visible, false)
	window.rows[1].why_box.get_parent().get_children().filter(func(c): return c is Button)[0].pressed.emit()
	eq(window.rows[1].why_box.visible, true, "o clique abre a cadeia")
	window.free()


func test_an_ended_city_opens_with_its_legacy() -> void:
	var transport := _transport()
	var body := MILESTONES.duplicate(true)
	body["legacy"] = LEGACY
	transport.on("GET /cities/a/trajectory?view=truth", {"status": 200, "body": body})
	var window := _window(transport, true, true)
	await window.show_city("a", "Alfa")
	await window.set_view("truth")
	eq(window.legacy_lines, ["Esta cidade continua em Mãe Velha.", "Fundou: Filha.", "Técnicas dela ainda em uso: 1.", "Descendentes vivos de quem a fundou: 2."])
	window.free()


func test_empty_forbidden_and_error_states() -> void:
	var transport := _transport()
	transport.on("GET /cities/a/trajectory?view=belief", {"status": 200, "body": {"cityId": "a", "view": "belief", "tales": []}})
	transport.on("GET /cities/a/trajectory?view=truth", {"status": 403, "body": null})
	var window := _window(transport)
	var warnings: Array = []
	window.warning.connect(func(text: String): warnings.append(text))

	await window.show_city("a", "Alfa")
	check("Ninguém aqui conta nada" in window.empty_text, window.empty_text)
	await window.set_view("truth")
	check("não aceitou a credencial" in window.empty_text, window.empty_text)
	eq(warnings.size(), 0)
	transport.on("GET /cities/a/trajectory?view=belief", {"status": 500, "body": null})
	await window.set_view("belief")
	check("erro 500" in window.empty_text, window.empty_text)
	eq(warnings.size(), 1)
	window.close()
	eq(window.visible, false)
	window.free()


func test_reopening_goes_back_to_what_the_residents_tell_and_a_late_answer_is_dropped() -> void:
	var transport := _transport()
	var window := _window(transport)
	await window.show_city("a", "Alfa")
	window.truth_check.button_pressed = true
	eq(window.rows.size(), 2, "a escolha marcada mostra a verdade")
	await window.show_city("a", "Alfa")
	eq([window.view, window.truth_check.button_pressed, window.rows.size()], ["belief", false, 1])

	var late := LateTruth.new()
	late.routes = transport.routes
	window.api = ApiClient.new(late)
	window.api.validate_shapes = false
	window.set_view("truth") # sem esperar: o jogador volta aos relatos antes de a resposta chegar
	await window.set_view("belief")
	late.arrived.emit()
	await tree.process_frame
	eq(window.rows.map(func(r): return r.title), ["dia 12: A fome causou uma morte"], "a resposta velha não é desenhada")
	window.free()


func test_an_ended_city_without_heir_and_a_truth_without_milestones_have_their_own_text() -> void:
	var transport := _transport()
	transport.on("GET /cities/a/trajectory?view=truth", {"status": 200, "body": {"cityId": "a", "view": "truth", "cities": [], "milestones": [],
		"legacy": {"heir": null, "endedAtMs": null, "daughters": [], "technologies": [], "founderDescendants": null}}})
	var window := _window(transport)
	await window.show_city("a", "Alfa")
	await window.set_view("truth")
	eq(window.legacy_lines, ["Esta cidade acabou."])
	check("Nenhum acontecimento marcou" in window.empty_text, window.empty_text)
	check(window._list.get_children().any(func(c): return c is Label and c.text == "Esta cidade acabou."), "o legado é desenhado")
	window.free()


func test_the_credential_goes_only_with_the_truth() -> void:
	OS.set_environment("LW_ENGINE_SCOPE_TOKEN", "chave-de-teste")
	var transport := _transport()
	var window := _window(transport)
	window.actor_of = func() -> String: return "ana"
	await window.show_city("a", "Alfa")
	await window.set_view("truth")
	OS.unset_environment("LW_ENGINE_SCOPE_TOKEN")
	eq(transport.headers_of.get("GET /cities/a/trajectory?view=truth"), [{"X-Engine-Scope": "chave-de-teste", "X-Admin-Actor": "ana"}])
	check(not transport.headers_of.has("GET /cities/a/trajectory?view=belief"), "os relatos não pedem credencial")
	window.free()


## A absorvida não tem retrato ao vivo (404): o painel é dela, e o botão abre a história dela, não a da cidade que estava aberta antes.
func test_the_sheet_of_an_absorbed_city_opens_its_own_history() -> void:
	var fake := Inspector.transport()
	fake.on("GET /cities/", {"status": 200, "body": {"cityId": "city-b", "view": "belief", "tales": []}})
	var app = await Inspector.make_app(tree, fake)
	fake.routes.erase("GET /visual/subscribe?scope=City")
	fake.on("GET /visual/subscribe?scope=City&refId=city-a", {"status": 200, "body": Inspector.city()})
	fake.on("GET /visual/subscribe?scope=City&refId=city-b", {"status": 404, "body": null})
	fake.on("GET /entities/city/city-b", {"status": 200, "body": {"kind": "city", "id": "city-b", "name": "Beta",
		"state": {"id": "city-b", "name": "Beta", "mergedIntoCityId": "city-a"}, "links": [], "events": []}})
	await app.inspector.inspect(Registry.ref(Registry.CITY, "city-a"))
	await app.inspector.inspect(Registry.ref(Registry.CITY, "city-b"))
	eq([app.city_panel.city_id, app.city_panel.city_name], ["city-b", "Beta"])
	var offered := ActionMenu.ids(app.inspector.actions_now())
	for id in ["enter_city", "treasury", "anonymous"]:
		check(not id in offered, "a cidade que acabou não oferece %s: %s" % [id, offered])
	eq(app.inspector.main_button.text, "História da cidade (E)", "a principal da cidade que acabou")
	check("não existe mais" in app.city_panel.text, app.city_panel.text)

	await app.inspector.choose("history")
	await tree.process_frame
	eq(app.society._title.text, "História de Beta")
	eq(fake.calls.filter(func(c): return "/trajectory" in c), ["GET /cities/city-b/trajectory?view=belief"] as Array[String])

	await app.inspector.inspect(Registry.ref(Registry.CITY, "city-a"))
	offered = ActionMenu.ids(app.inspector.actions_now())
	for id in ["history", "treasury"]:
		check(id in offered, "a cidade viva tem %s: %s" % [id, offered])
	app.queue_free()


## Uma cidade de séculos tem centenas de marcos: a lista entra aos poucos, inteira e em ordem, e para se a janela fecha.
func test_a_long_history_is_built_over_several_frames_and_stops_when_the_window_closes() -> void:
	var many := []
	for i in 300:
		many.append(MILESTONES.milestones[1].merged({"firstAtMs": i * H, "lastAtMs": i * H}, true))
	var transport := _transport()
	transport.on("GET /cities/a/trajectory?view=truth", {"status": 200, "body": MILESTONES.merged({"milestones": many}, true)})
	var window := _window(transport)
	tree.root.add_child(window)
	await window.show_city("a", "Alfa")
	var frame := Engine.get_process_frames()
	await window.set_view("truth")
	check(Engine.get_process_frames() - frame > 1, "300 marcos não cabem num quadro só")
	eq(window.rows.map(func(r): return r.title), range(300).map(func(i): return "dia %d: Partidas" % i))
	window.set_view("belief")
	window.set_view("truth")
	await tree.process_frame
	window.close()
	var built: int = window.rows.size()
	check(built < 300, "fechou no meio")
	for _i in 5:
		await tree.process_frame
	eq(window.rows.size(), built, "fechada, não monta mais nada")
	window.queue_free()


## Trocar de visão ou de cidade no meio da montagem não mistura as duas listas nem deixa sobra.
func test_changing_view_or_city_in_the_middle_of_the_building_shows_only_the_last_one() -> void:
	var many := []
	var tales := {"a": [], "b": []}
	for i in 400:
		many.append(MILESTONES.milestones[1].merged({"firstAtMs": i * H, "lastAtMs": i * H}, true))
		for id in tales:
			tales[id].append({"reportId": i, "kind": "Starvation", "text": "%s%d" % [id, i], "toldAtMs": i * H, "toldMagnitude": 0.8})
	var transport := _transport()
	transport.on("GET /cities/a/trajectory?view=truth", {"status": 200, "body": MILESTONES.merged({"milestones": many}, true)})
	for id in tales:
		transport.on("GET /cities/%s/trajectory?view=belief" % id, {"status": 200, "body": {"cityId": id, "view": "belief", "tales": tales[id]}})
	var window := _window(transport)
	tree.root.add_child(window)
	var truth := range(400).map(func(i): return "dia %d: Partidas" % i)
	for change in [
			["relatos → verdade", func(): window.show_city("a", "Alfa"), func(): await window.set_view("truth"), truth],
			["verdade → relatos", func(): window.set_view("truth"), func(): await window.set_view("belief"), range(400).map(func(i): return "dia %d: a%d" % [i, i])],
			["verdade → outra cidade", func(): window.set_view("truth"), func(): await window.show_city("b", "Beta"), range(400).map(func(i): return "dia %d: b%d" % [i, i])]]:
		change[1].call()
		await tree.process_frame
		check(window.rows.size() > 0 and window.rows.size() < 400, "%s: parou no meio (%d)" % [change[0], window.rows.size()])
		await change[2].call()
		for _i in 40:
			await tree.process_frame # a montagem abandonada teria tempo de pôr o resto dela
		check(window.rows.map(func(r): return r.title) == change[3], "%s: só a última lista, inteira e em ordem" % change[0])
		eq(window._list.get_child_count(), 400, change[0])
	window.queue_free()


## O nome que se dá no console do jogo é o que fica na auditoria de quem leu a verdade.
func test_the_name_given_in_the_console_goes_with_the_reading_of_the_truth() -> void:
	OS.set_environment("LW_ENGINE_SCOPE_TOKEN", "chave-de-teste")
	var fake := Inspector.transport()
	fake.on("GET /cities/city-a/trajectory?view=belief", {"status": 200, "body": TALES})
	fake.on("GET /cities/city-a/trajectory?view=truth", {"status": 200, "body": MILESTONES})
	var app = await Inspector.make_app(tree, fake)
	app.admin_window.actor_input.text = " Joana "
	app.admin_window.actor_input.text_changed.emit(" Joana ")
	await app.open_city_history("city-a")
	await app.society.set_view("truth")
	OS.unset_environment("LW_ENGINE_SCOPE_TOKEN")
	eq(fake.headers_of.get("GET /cities/city-a/trajectory?view=truth"), [{"X-Engine-Scope": "chave-de-teste", "X-Admin-Actor": "Joana"}])
	app.queue_free()
