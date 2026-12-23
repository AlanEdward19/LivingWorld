extends "res://tests/test_base.gd"
## #125 fatia C: a janela "História da cidade" com as duas visões, a cadeia de causas e o legado.

const SocietyWindow := preload("res://Scenes/society_window.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")

const H := 3600000
const TALES := {"cityId": "a", "view": "belief", "tales": [
	{"reportId": 1, "kind": "Starvation", "text": "A fome causou uma morte", "toldAtMs": 12 * H, "toldMagnitude": 0.8}]}
const MILESTONES := {"cityId": "a", "view": "truth", "legacy": null, "milestones": [
	{"kind": "founded", "firstAtMs": 1 * H, "lastAtMs": 1 * H, "count": 1, "eventId": 1, "otherCity": "m", "causes": [], "systems": ["fundacao"],
		"chainComplete": true, "before": null, "after": null},
	{"kind": "emigration", "firstAtMs": 20 * H, "lastAtMs": 40 * H, "count": 3, "eventId": 9, "otherCity": "m", "causes": [
			{"eventId": 7, "atMs": 15 * H, "kind": "Starvation", "text": "A fome causou uma morte", "sourceSystem": "NpcDeath"}],
		"systems": ["NpcDeath", "emigration"], "chainComplete": false, "before": {"population": 40.0}, "after": {"population": 31.0}}]}
const LEGACY := {"heir": "m", "endedAtMs": 50 * H, "daughters": [{"city": "f", "foundedAtMs": 9 * H, "livesOnIn": "f"}],
	"technologies": [{"key": "4.2", "category": "ferramenta", "cultureId": 1, "fromHere": true, "passedToHeir": true, "usedBy": ["m"]}],
	"founderDescendants": 2}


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


func test_the_truth_shows_milestones_numbers_and_opens_the_chain_on_click() -> void:
	var window := _window(_transport(), true, true)
	await window.show_city("a", "Alfa")

	await window.set_view("truth")

	eq(window.rows.map(func(r): return r.title), ["dia 1: Fundação", "dia 20 a dia 40: Partidas"])
	eq(window.rows[0].why_box, null, "sem causa registrada não há botão")
	eq(window.rows[1].detail, "3 pessoas · Mãe · habitantes: 40 antes, 31 depois")
	eq(window.rows[1].why, ["dia 15: A fome causou uma morte", "O que veio antes disso não está mais registrado."])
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
	eq(window.legacy_lines, ["Esta cidade continua em Mãe.", "Fundou: Filha.", "Técnicas dela ainda em uso: 1.", "Descendentes vivos de quem a fundou: 2."])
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
