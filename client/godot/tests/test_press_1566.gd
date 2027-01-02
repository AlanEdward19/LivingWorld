extends "res://tests/test_base.gd"
## #1566: o jornal só mostra o que o motor diz, no meio em que se pode ler, e devolve o verbo de cada botão.

const PressView := preload("res://Scenes/press/press_view.gd")
const PressButton := preload("res://Scenes/press/press_button.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Lang := preload("res://lang/lang.gd")
const Moving := preload("res://Scenes/pictures/moving_pictures.gd")


static func _page(read: bool) -> Dictionary:
	var cover := {"id": 5, "topic": "rescue-plane", "cover": true, "title": "Vulto segura avião", "titleEn": "Blur holds up a plane", "byline": "Ana", "ms": 1, "aboutYou": false}
	var inside := {"id": 6, "topic": "fire", "cover": false, "title": "Fogo no mercado", "titleEn": "Fire at the market", "ms": 1}
	if read:
		cover.merge({"body": "Ninguém viu o rosto.", "bodyEn": "Nobody saw the face."})
		inside.merge({"body": "Sem feridos.", "bodyEn": "No one was hurt."})
	return {"no": 2, "ms": 10, "read": read, "articles": [cover, inside]}


static func _world(read := true, channels: Array = ["paper", "tv"], deals: Array = []) -> Dictionary:
	return {"outlets": [{"id": "diario", "name": "Diário", "style": "newspaper", "city": "Megalópolis", "price": 2, "channels": channels,
		"editions": [_page(read), {"no": 1, "ms": 5, "read": true, "articles": [{"id": 1, "topic": "fire", "cover": true, "title": "Edição velha", "titleEn": "Old one", "body": "b", "bodyEn": "b", "ms": 1}]}] if not channels.is_empty() else []}],
		"deals": deals, "cover": []}


func _made(body: Dictionary, status := 200) -> Array:
	var transport := FakeTransport.new()
	transport.on("GET /players/p-1/press", {"status": status, "body": body})
	transport.on("POST /players/p-1/interact", {"status": 200, "body": {"kind": "press", "id": 2, "verb": "x", "quantity": 0, "value": 0, "note": "Você pagou", "pose": {"npcId": 7, "playerId": "p-1", "x": 3, "y": 3}}})
	var view := PressView.new()
	view.api = ApiClient.new(transport)
	view.player_of = func() -> String: return "p-1"
	tree.root.add_child(view)
	return [view, transport]


func _verbs(transport) -> Array:
	return transport.bodies.get("POST /players/p-1/interact", []).map(func(b: Dictionary) -> String: return "%s:%s:%d" % [b.kind, b.verb, int(b.id)])


func _text_of(node: Node) -> String:
	var out := ""
	if node is Label or node is Button:
		out += node.text + "\n"
	for child in node.get_children():
		out += _text_of(child)
	return out


func test_the_cover_the_inside_pages_and_the_old_editions() -> void:
	var made := _made(_world())
	var view = made[0]
	check(not view.visible, "fechado não desenha nada")
	check(await view.open(), "abre")
	var text := _text_of(view)
	check(text.contains("Vulto segura avião") and text.contains("Por Ana") and text.contains("Sem feridos.") and text.contains("nº 2"), text)
	var cover: Label = view.find_child("title_5", true, false)
	check(cover.get_theme_font_size("font_size") > view.find_child("title_6", true, false).get_theme_font_size("font_size"), "a capa é maior")
	var paper: Color = view._back.bg_color
	view.find_child("way_tv", true, false).pressed.emit()
	check(view._back.bg_color != paper, "na televisão a página é outra")
	view.find_child("older", true, false).pressed.emit()
	check(_text_of(view).contains("Edição velha"), "a edição antiga")
	check(view.find_child("older", true, false).disabled, "não há mais antiga")
	eq(_verbs(made[1]), ["press:read:diario:2", "press:read:diario:1"], "cada edição lida, uma vez")
	view.close()
	check(not view.visible, "fecha")
	view.queue_free()


func test_every_paper_has_its_own_face_and_all_of_it_can_be_read() -> void:
	var periods := ProjectSettings.globalize_path("res://").path_join("../../scenarios/periods/")
	var pack: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(periods.path_join("campina-do-poente.json")))
	var world := _world()
	var page: Dictionary = world.outlets[0]
	world.outlets = pack.Press.Outlets.map(func(o: Dictionary) -> Dictionary:
		var look := {"serif": o.Look.get("Serif", false), "heavy": o.Look.get("Heavy", false), "rule": o.Look.get("Rule", "thin"), "motto": o.Look.Motto, "mottoEn": o.Look.MottoEn}
		for side in ["Paper", "Screen"]:
			look[side.to_lower()] = {"back": o.Look[side].Back, "ink": o.Look[side].Ink, "name": o.Look[side].Name}
		return page.merged({"id": o.Id, "name": o.Name, "channels": o.Channels, "look": look}, true))
	var view = _made(world)[0]
	await view.open()
	var faces := {}
	for of in world.outlets:
		for way in of.channels:
			view.channel = way
			view._turn(of.id, -1)
			var back: Color = view._back.bg_color
			for label: Label in [view._head, view._motto, view.find_child("title_5", true, false)]:
				check(PressView.contrast(label.get_theme_color("font_color"), back) >= 4.5, "%s no %s: %s" % [of.name, way, label.text])
			check(PressView.contrast(view._warning(), back) >= 4.5, "%s no %s: o aviso da chantagem" % [of.name, way])
			check(_text_of(view).contains(of.look.motto), "o lema")
			faces["%s%s%s" % [back, view._head.get_theme_color("font_color"), view._rule.get_child_count()]] = of.id
	check(faces.values().has("gazeta-goteira") and faces.values().has("diario"), str(faces))
	eq(view._rule.get_child_count(), 1)
	view.channel = "paper"
	view._turn("gazeta-goteira", -1)
	eq(view._rule.get_child_count(), 2)
	check(view._head.has_theme_font_override("font"), "a letra dela")
	view.queue_free()


func test_a_paper_is_bought_before_it_is_read() -> void:
	var made := _made(_world(false, ["paper"]))
	var view = made[0]
	await view.open()
	check(not _text_of(view).contains("Ninguém viu o rosto.") and _text_of(view).contains("Comprar por 2 moedas"), _text_of(view))
	made[1].on("GET /players/p-1/press", {"status": 200, "body": _world(true, ["paper"])})
	view.find_child("buy", true, false).pressed.emit()
	check(await wait_until(func() -> bool: return _text_of(view).contains("Ninguém viu o rosto.")), _text_of(view))
	eq(_verbs(made[1])[0], "press:read:diario:2")
	view.queue_free()


func test_the_blackmail_is_a_choice_with_every_way_out_the_engine_gives() -> void:
	var deal := {"id": 9, "victim": true, "who": "Bruno", "persona": "Raio", "amount": 100, "dueMs": 20, "verbs": ["pay", "refuse", "report", "confront", "confess"]}
	var made := _made(_world(true, ["paper"], [deal]))
	var view = made[0]
	await view.open()
	check(_text_of(view).contains("Bruno sabe quem você é e quer 100 moedas para calar."), _text_of(view))
	for verb in deal.verbs:
		check(view.find_child("deal_" + verb, true, false) != null and view.find_child("deal_" + verb, true, false).focus_mode == Control.FOCUS_ALL, verb + ": o controle chega a ele")
	view.find_child("deal_report", true, false).pressed.emit()
	check(await wait_until(func() -> bool: return "press:report:9" in _verbs(made[1])), "o verbo vai ao motor")
	view.queue_free()


func test_in_english_the_story_is_the_english_one_the_engine_wrote() -> void:
	var made := _made(_world())
	var view = made[0]
	Lang.use(Lang.EN)
	await view.open()
	var title: Label = view.find_child("title_5", true, false)
	eq(title.tr(title.text), "Blur holds up a plane")
	Lang.off()
	view.queue_free()


class Hud extends RefCounted:
	var player_id := "p-1"
	var npc_id := 7
	var is_active := true


class Frame extends RefCounted:
	var visible := true


class FakeApp extends RefCounted:
	var player_hud := Hud.new()
	var player_frame := Frame.new()
	var buy_mode = null


func test_the_button_appears_only_where_there_is_a_paper() -> void:
	for case in [[_world(), 200, true], [{"error": "not_found: sem jornal"}, 404, false], [{"outlets": [], "deals": [], "cover": []}, 200, false]]:
		var made := _made(case[0], case[1])
		var button := PressButton.new()
		button.app = FakeApp.new()
		button.press = made[0]
		check(not button.wanted(), "antes de saber, não mostra")
		button._learn()
		check(await wait_until(func() -> bool: return made[0].known_for == "p-1"), "perguntou")
		eq(button.wanted(), case[2])
		button.free()
		made[0].queue_free()


func test_the_hidden_folks_paper_shows_who_it_writes_about_and_others_have_no_photo() -> void:
	Moving.people = {17: {"id": 17, "look": {}, "obs": {}, "garb": {}}}
	var world := _world()
	world.outlets[0].editions[0].articles[0]["photo"] = 17
	world.outlets[0].editions[0].articles[1]["photo"] = 18 # o motor não a mandou: sem retrato, só o texto
	var made := _made(world)
	var view = made[0]
	await view.open()
	check(view.find_child("photo_17", true, false) is ColorRect, "a capa tem a foto de quem a matéria fala")
	check(view.find_child("photo_18", true, false) == null and _text_of(view).contains("Sem feridos."), "sem retrato, só o texto")
	view.close()
	var asked := [0]
	Moving.refresh = func() -> void:
		asked[0] += 1
		Moving.people[18] = {"id": 18, "look": {}, "obs": {}, "garb": {}}
	await view.open()
	check(asked[0] == 1 and view.find_child("photo_18", true, false) is ColorRect, "a foto que faltava é pedida ao abrir o jornal")
	view.close()
	await view.open()
	check(asked[0] == 1, "com todas à mão, não se pergunta de novo")
	view.free()
	Moving.refresh = Callable()
	Moving.forget()


func test_a_reply_without_a_newspaper_is_nothing_to_read_and_never_an_error() -> void:
	for body: Variant in [{}, {"playerId": "p-1"}, {"outlets": null, "deals": null}]:
		for status in [200, 404, 500]:
			var made := _made(body, status)
			var view = made[0]
			await view.ask()
			check(not view.exists, "não há jornal: %s %d" % [body, status])
			check(not await view.open() and not view.visible, "nada se abre")
			view.free()
