extends "res://tests/test_base.gd"
## #1465: a lista de acontecimentos conta quem, o quê e onde, com a hora em palavras; quem joga só vê as notícias do personagem.

const T := preload("res://tests/test_inspector.gd")
const O := preload("res://tests/observable_fixtures.gd")
const Registry := preload("res://Store/entity_registry.gd")
const Story := preload("res://Scenes/event_story.gd")
const TopicIcon := preload("res://Scenes/topic_icon.gd")
const H := 3600000
const LONG := "Nasceu Barela Corvalho Isfenen, filha de Dunela Corvalho Morlorick e Wynald Isfenen Quacorick, em Norrenon do Vale"


static func said(id: int, hour: int, text: String, topic: String, group: String, weight: int, extra: Dictionary = {}, place: Variant = null) -> Dictionary:
	var told := {"text": text, "topic": topic, "group": group, "many": "Houve {n} de " + group, "weight": weight, "small": false}
	told.merge(extra, true)
	return {"eventId": id, "atMs": hour * H, "kind": 0, "label": "rótulo antigo", "location": place, "involved": {}, "told": told}


static func day() -> Array:
	return [
		said(1, 27, LONG, "familia", "Birth", 80, {"many": "Nasceram {n} crianças", "people": [8, 7]}, {"x": 3, "y": 3}),
		said(2, 28, "Nasceu Osim", "familia", "Birth", 80, {"many": "Nasceram {n} crianças"}),
		said(3, 40, "Osim furtou Reno em Norrenon", "crime", "Theft", 40, {"people": [7]}),
		said(4, 41, "Brotou uma planta nova", "clima", "Birth:0", 34, {"many": "Brotaram {n} plantas novas", "small": true, "count": 23}),
		said(5, 42, "Brotou uma planta nova", "clima", "Birth:0", 34, {"many": "Brotaram {n} plantas novas", "small": true}),
	]


func _app(events: Array = day()) -> Object:
	var app = await T.make_app(tree, O.transport())
	await app.enter_scope("City", "city-a")
	app.stream.delta_applied.emit(O.delta({"events": events}))
	app.timeline.set_open(true)
	await tree.process_frame
	return app


func _texts(app) -> Array:
	return range(app.timeline.lines.size()).map(func(i: int) -> String: return app.timeline.row_text(i))


func _press(app, index: int) -> void:
	app.timeline.row(index).button.pressed.emit()


func test_equal_things_become_one_sentence_that_opens_and_small_things_stay_folded() -> void:
	var app = await _app()
	eq(_texts(app), ["Nasceram 2 crianças", "Osim furtou Reno em Norrenon", "▸ Mais 24 coisas miúdas"], "o importante em cima, a miudeza recolhida")
	_press(app, 0)
	eq(_texts(app), ["Nasceram 2 crianças", "Nasceu Osim", LONG, "Osim furtou Reno em Norrenon", "▸ Mais 24 coisas miúdas"], "abre para ver cada uma")
	_press(app, 0)
	eq(app.timeline.lines.size(), 3, "e fecha")
	_press(app, 2)
	eq(app.timeline.row_text(3), "Brotaram 24 plantas novas", "a conta que a API já trouxe entra na soma")
	for text in _texts(app):
		check(not "×" in text and not "sem lugar" in text and not "{" in text, text)
	app.queue_free()


func test_the_hour_is_in_words_apart_from_the_sentence() -> void:
	eq(Story.when_text(50, 50, 24.0), "há pouco")
	eq(Story.when_text(58, 51, 24.0), "nesta madrugada")
	eq(Story.when_text(70, 56, 24.0), "hoje de manhã")
	eq(Story.when_text(50, 45, 24.0), "ontem à noite")
	eq(Story.when_text(24 * 5, 3, 24.0), "há 5 dias")
	eq(Story.when_text(24 * 9, 3, 24.0), "há uma semana")
	eq(Story.when_text(24 * 65, 3, 24.0), "há 2 meses")
	eq(Story.when_text(24 * 800, 3, 24.0), "há 2 anos")
	var app = await _app()
	check(not app.timeline.row_when(1).is_empty() and not ":00" in app.timeline.row_when(1), app.timeline.row_when(1))
	check(not app.timeline.row_when(1) in app.timeline.row_text(1), "fora da frase")
	app.queue_free()


func test_a_long_sentence_wraps_instead_of_being_cut() -> void:
	var app = await _app([day()[0]])
	await tree.process_frame
	await tree.process_frame
	var button: Button = app.timeline.row(0).button
	eq(button.text, LONG)
	check(not button.clip_text and button.text_overrun_behavior == TextServer.OVERRUN_NO_TRIMMING, "nada cortado")
	var line := button.get_theme_font("font").get_height(button.get_theme_font_size("font_size"))
	check(button.size.y >= line * 2.0, "duas linhas ou mais: %s" % button.size)
	check(button.size.x <= 412.0, "sem alargar a lista: %s" % button.size)
	app.queue_free()


func test_the_filter_shows_one_subject_and_every_subject_has_a_drawing() -> void:
	var app = await _app()
	app.timeline.set_topic("crime")
	eq(_texts(app), ["Osim furtou Reno em Norrenon"])
	eq(app.timeline.row(0).icon.topic, "crime")
	app.timeline.set_topic("")
	eq(app.timeline.lines.size(), 3)
	eq(app.timeline.filters.size(), 7, "tudo e os seis assuntos")
	var colors := {}
	for id in TopicIcon.TOPICS:
		colors[TopicIcon.color_of(id)] = true
	eq(colors.size(), 6, "uma cor por assunto")
	eq(TopicIcon.name_of("assunto-novo"), "Outros", "assunto que o cliente não conhece não quebra")
	app.queue_free()


func test_a_click_leads_to_the_place_or_to_the_person() -> void:
	var app = await _app([day()[0], day()[2]])
	_press(app, 1)
	eq(app.director.target, Registry.ref(Registry.PERSON, 7), "sem lugar: a pessoa que a frase diz")
	app.director.goto_event(1)
	eq(app.director.target, Registry.ref(Registry.PERSON, 8), "a primeira pessoa da frase")
	app.stream.delta_applied.emit(O.delta({"events": [said(9, 43, "Um poço ficou pronto", "cidade", "Well", 90, {}, {"x": 4, "y": 3})]}))
	_press(app, 0)
	eq(app.director.target, {}, "só lugar: a câmera vai ao lugar")
	app.queue_free()


func test_the_observer_sees_everything_and_it_is_marked() -> void:
	var app = await _app()
	eq(app.timeline._mark.visible, true)
	app.timeline.set_open(false)
	check("visão de administrador" in app.timeline._collapse.text, app.timeline._collapse.text)
	app.stream.delta_applied.emit(O.delta({"events": [said(10, 43, "Brotou uma planta nova", "clima", "Birth:0", 34, {"small": true}), said(11, 43, "Ana morreu", "familia", "Death", 90)]}))
	check("(1 novo)" in app.timeline._collapse.text, "miudeza não chama: " + app.timeline._collapse.text)
	app.queue_free()


func test_who_plays_sees_only_the_news_of_the_character() -> void:
	var app = await _app()
	var fake = app.api.transport
	fake.on("GET /players/p-1/diary?news=true", {"status": 200, "body": {"entries": [], "news": [
		said(77, 40, "Um idoso morreu de velhice", "familia", "OldAge", 60, {"source": "Ana contou para você"})]}})
	app.player_hud.player_id = "p-1"
	app.player_hud.is_active = true
	app.timeline.refresh()
	eq(_texts(app), [], "nada da lista do mundo, nem enquanto as notícias não chegam")
	await app.timeline.ask_news()
	eq(_texts(app), ["Um idoso morreu de velhice"])
	check("Ana contou para você" in app.timeline.row_when(0), app.timeline.row_when(0))
	eq([app.timeline._mark.visible, app.timeline.next_button.visible], [false, false], "sem a marca nem os botões de quem observa")
	_press(app, 0)
	check(app.toasts.history.has("Você não sabe onde foi."), str(app.toasts.history))
	app.player_hud.is_active = false
	app.timeline.refresh()
	eq(app.timeline.lines.size(), 3, "ao sair do corpo, a lista inteira volta")
	app.queue_free()


func test_the_list_grows_up_from_the_corner_and_never_leaves_the_screen() -> void:
	var events: Array = []
	for i in 9:
		events.append(said(i + 1, 40, LONG, "familia", "g%d" % i, 80))
	var app = await _app(events)
	for i in 4:
		await tree.process_frame
	var rect: Rect2 = app.timeline.get_global_rect()
	var screen: Vector2 = app.timeline.get_viewport_rect().size
	eq(roundi(rect.end.y), roundi(screen.y) - 40, "o pé da lista fica no lugar: %s" % rect)
	check(rect.position.y > 64.0, "e o topo não chega à barra: %s" % rect)
	app.timeline.set_open(false)
	for i in 3:
		await tree.process_frame
	check(app.timeline.size.y < 60.0, "recolhida, volta a uma linha: %s" % app.timeline.size)
	app.queue_free()


func test_old_news_of_the_same_week_are_one_line() -> void:
	var app = await _app([said(1, 24, "Ana conseguiu trabalho", "trabalho", "Hired", 40), said(2, 72, "Beto conseguiu trabalho", "trabalho", "Hired", 40),
		said(3, 24 * 11, "Caio morreu", "familia", "Death", 90)])
	eq(_texts(app), ["Caio morreu", "Houve 2 de Hired"])
	check("há uma semana" in app.timeline.row_when(1), app.timeline.row_when(1))
	app.queue_free()


func test_what_matters_stays_above_among_old_news() -> void:
	var app = await _app([said(1, 24, "Lorim, seu amigo, morreu", "familia", "a", 95), said(2, 24 * 30, "Um idoso morreu", "familia", "b", 45),
		said(3, 24 * 60, "Ana conseguiu trabalho", "trabalho", "c", 40)])
	eq(_texts(app), ["Ana conseguiu trabalho", "Lorim, seu amigo, morreu", "Um idoso morreu"])
	app.queue_free()


func test_small_things_leave_first_when_the_memory_is_full() -> void:
	var registry := Registry.new()
	registry.remember_event({"id": 1, "told": {"small": false}})
	for i in Registry.MAX_EVENTS + 20:
		registry.remember_event({"id": 100 + i, "told": {"small": true}})
	check(registry.events.has(1), "a morte do dia não sai por causa das plantas")
	eq(registry.event_order.size(), Registry.MAX_EVENTS)
