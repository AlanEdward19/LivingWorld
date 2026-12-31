extends "res://tests/test_base.gd"
## #1435: a vida em capítulos na tela: um cartaz quando o capítulo muda, a lista na aba da história, e nada em quem não tem história.

const PlayerHud := preload("res://Scenes/player_hud.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const Book := preload("res://Scenes/campaign_book.gd")

const STEP := {"command": "go", "kind": "", "targetId": 0, "verb": "", "label": "Rosa", "x": 9, "y": 5, "distance": 6, "here": false}
const FIRST := {"at": 0, "chapters": [
	{"id": "a", "name": "A primeira brasa", "text": "O calor chegou.", "state": "now", "needed": 1, "goals": [
		{"id": "x", "text": "Treine", "count": 0, "times": 5, "done": false, "step": null},
		{"id": "y", "text": "Encontre Rosa", "count": 0, "times": 1, "done": false, "step": STEP}]},
	{"id": "b", "name": "Alguém na vila", "text": "", "state": "next", "needed": 0, "goals": []}]}


func _hud(reply: Dictionary) -> Object:
	var transport := FakeTransport.new()
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1"}})
	transport.on("GET /players/p-1/campaign", {"status": 200, "body": reply})
	var hud := PlayerHud.new()
	hud.api = ApiClient.new(transport)
	hud.player_id = "p-1"
	hud.frame = PlayerFrame.new()
	tree.root.add_child(hud)
	tree.root.add_child(hud.frame)
	await hud.incarnate(7, "Ana")
	hud.set_rpg(true)
	return hud


func _free(hud) -> void:
	hud.frame.queue_free()
	hud.queue_free()


func test_a_chapter_opens_closes_and_ends() -> void:
	var hud = await _hud(FIRST)
	Book.follow(hud, 0.1)
	await tree.process_frame
	var book = hud.frame.get_meta("campaign_book")
	eq(book.at, 0, "o primeiro capítulo")
	check(book.banner.visible, "o cartaz abre")
	check(not book.visible, "a lista espera a aba da história")
	hud.frame.goals.visible = true
	check(book.visible, "na aba, a lista aparece")
	eq(Book.goal_text(FIRST.chapters[0].goals[0]), "○ Treine · 0 de 5", "o que falta, contado")
	check(Book.goal_text(FIRST.chapters[0].goals[1]).contains("Rosa · a "), "onde está")
	book._fade.custom_step(Book.BANNER_S + 0.1)
	check(not book.banner.visible, "o cartaz sai sozinho")
	var second := FIRST.duplicate(true)
	second.at = 1
	book.take(second)
	check(book.banner.visible, "o capítulo seguinte também se anuncia")
	second = second.duplicate(true)
	second.at = 2
	book.take(second)
	check(book.title_of(2).contains("toda sua"), "a história vivida não prende ninguém")
	_free(hud)


func test_a_body_without_a_story_shows_nothing() -> void:
	var hud = await _hud({"at": 0, "chapters": []})
	Book.follow(hud, 0.1)
	await tree.process_frame
	var book = hud.frame.get_meta("campaign_book")
	hud.frame.goals.visible = true
	check(not book.visible, "nada na aba")
	check(book.banner == null, "nenhum cartaz")
	_free(hud)


func test_who_comes_back_to_a_story_does_not_see_the_banner_again() -> void:
	var going := FIRST.duplicate(true)
	going.chapters[0].goals[0].count = 2
	var hud = await _hud(going)
	Book.follow(hud, 0.1)
	await tree.process_frame
	var book = hud.frame.get_meta("campaign_book")
	eq(book.at, 0, "o mesmo capítulo")
	check(book.banner == null, "sem cartaz ao reabrir o mundo")
	_free(hud)
