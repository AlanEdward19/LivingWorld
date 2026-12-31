extends "res://tests/test_base.gd"
## #1466: a tela «Avançar até»: o pedido que sai, a barra, o acordo de quem joga junto, o corpo que se larga e volta, e o resumo com o caminho para ver.

const T := preload("res://tests/test_inspector.gd")
const PlayerMenuTest := preload("res://tests/test_player_menu_1189.gd")
const Chart := preload("res://Scenes/advance_chart.gd")
const AdvanceWindow := preload("res://Scenes/advance_window.gd")

const HOUR := 3600000
const YEAR := 360 * 24 * HOUR
const OPTIONS := {"years": [1, 10], "maxYears": 100, "nowMs": 0, "hoursPerYear": 8640, "canReturn": true, "playersPresent": 0,
	"happenings": [{"id": "child", "label": "Nascer um filho", "tip": null, "on": null, "needsPerson": true, "why": null},
		{"id": "war", "label": "Haver guerra", "tip": "x", "on": null, "needsPerson": false, "why": "Não há guerra."}],
	"stops": [{"id": "someone", "label": "Morrer alguém que importa", "on": true}, {"id": "hunger", "label": "Fome", "on": false}],
	"bodies": [{"id": "live", "label": "Voltar", "tip": "Envelhece e pode morrer."}, {"id": "watch", "label": "Observar", "tip": "Observa."}]}


func _view(phase: String, extra: Dictionary = {}) -> Dictionary:
	return {"phase": phase, "askedBy": "admin", "goal": "10 anos", "fromMs": 0, "nowMs": YEAR, "untilMs": 10 * YEAR, "progress": 0.1, "leftSeconds": 130.0,
		"hoursPerSecond": 600.0, "returnMs": 0, "people": 1234, "births": 5, "deaths": 2, "players": [], "ended": null, "endedText": null, "summary": null}.merged(extra, true)


func _done(players: Array = []) -> Dictionary:
	return _view("done", {"ended": "arrived", "endedText": "Chegou a data.", "players": players, "summary": {"fromMs": 0, "toMs": 10 * YEAR, "peopleBefore": 100, "peopleAfter": 104,
		"homesBefore": 20, "homesAfter": 21, "sections": [{"id": "births", "label": "Quem nasceu", "count": 50, "entries": [
			{"atMs": YEAR, "text": "Nasceu Caio, de Ana", "npcId": 7, "cityId": null, "x": null, "y": null, "mine": true}]}],
		"chart": [{"atMs": 0, "people": 100, "births": 0, "deaths": 0}, {"atMs": YEAR, "people": 108, "births": 10, "deaths": 2}, {"atMs": 10 * YEAR, "people": 104, "births": 0, "deaths": 4}]}})


func _routes(fake: Object, now: Dictionary) -> void:
	fake.on("GET /simulation/advance/options", {"status": 200, "body": OPTIONS})
	fake.on("GET /simulation/advance", func(_a = null, _b = null, _c = null): return {"status": 200, "body": now.view})
	for path in ["", "/answer", "/pause", "/resume", "/stop", "/close"]:
		fake.on("POST /simulation/advance" + path, func(_a = null, _b = null, _c = null): return {"status": 200, "body": now.view})


func _sent(fake: Object, path: String) -> Dictionary:
	var list: Array = fake.bodies.get("POST /simulation/advance" + path, [])
	return {} if list.is_empty() else list[-1]


func test_the_observer_asks_from_the_menu_and_follows_the_bar_until_the_summary() -> void:
	var fake = T.transport()
	var now := {"view": _view("running")}
	_routes(fake, now)
	var app = await T.make_app(tree, fake)
	app.clock_panel.can_control = true
	var window = app.advance_window
	window.poll_s = 0.0
	var time: Array = app.observer_menu.entries().filter(func(e: Dictionary) -> bool: return e.get("text") == "Avançar o tempo")
	await time[0].items.filter(func(e: Dictionary) -> bool: return e.id == "advance")[0].run.call()
	eq(window.phase, "form")
	check(app.modal.is_open(window), "o pedido é uma janela")
	var until: OptionButton = window.fields.until
	check(until.is_item_disabled(4) and until.get_item_tooltip(4) == "Não há guerra.", "guerra diz por que não")
	until.select(1)
	window.fields.stop_hunger.button_pressed = true
	await window.ask()
	eq(_sent(fake, "").get("years"), 10)
	eq(_sent(fake, "").stops, ["someone", "hunger"])
	check(not _sent(fake, "").has("playerId"), "quem observa pede como administrador")
	eq(window.phase, "running")
	check(not app.modal.is_open(window), "andando, a câmera segue livre")
	check("Faltam cerca de 3 min" in window._lines.text and "1.234 pessoas" in window._lines.text, window._lines.text)
	near(window._bar.value, 0.1)
	now.view = _view("paused", {"leftSeconds": null})
	await window._order("pause")
	eq(window.fields.pause.text, "Continuar")

	now.view = _done()
	await window._order("stop")
	eq(window.phase, "done")
	var texts := _texts(window)
	check("Quem nasceu: 50 · aqui, 1 dos" in texts and "★ Nasceu Caio, de Ana" in texts and "de 100 para 104" in texts, texts)
	var links: Array = window.fields.list.find_children("*", "Button", true, false)
	links[0].pressed.emit()
	await tree.process_frame
	eq(app.selected_npc, 7, "a linha leva à pessoa")
	check(window.is_open and not app.modal.is_open(window), "e o resumo fica à mão")
	window.fields.unfold.pressed.emit()
	check(app.modal.is_open(window) and "Quem nasceu" in _texts(window), "de volta ao resumo")
	window.close()
	check(not window.visible and "POST /simulation/advance/close" in fake.calls, "fechado, o mundo é solto")
	window.heard("done")
	await tree.process_frame
	check(not window.visible, "o relógio atrasado não o reabre")
	app.queue_free()


func near(actual: float, expected: float) -> void:
	check(absf(actual - expected) < 0.002, "esperado %f, veio %f" % [expected, actual])


func _texts(root: Node) -> String:
	return "\n".join(root.find_children("*", "", true, false).filter(func(n): return n is Label or n is Button).map(func(n): return n.text))


func test_a_date_in_the_calendar_of_the_world_and_the_reading_of_the_time_left() -> void:
	var app = await T.make_app(tree, T.transport())
	var cycle = app.day_cycle
	for date in [[1, 1, 1], [3, 2, 9], [40, 12, 30]]:
		var ms: int = app.advance_window.date_ms(date[0], date[1], date[2])
		eq(AdvanceWindow.date_text(cycle, ms), "dia %d do mês %d do ano %d" % [date[2], date[1], date[0]])
	eq(AdvanceWindow.left_text(0.2), "1 s")
	eq(AdvanceWindow.left_text(90.0), "2 min")
	eq(AdvanceWindow.left_text(5400.0), "1,5 h")
	check("Passaram 1 anos. Sem acontecer" in AdvanceWindow.going_text(_view("running", {"progress": null, "leftSeconds": null}), cycle, false), "sem data certa não se promete tempo")
	app.queue_free()


func test_who_plays_leaves_the_body_and_gets_it_back() -> void:
	var made: Array = await PlayerMenuTest.new().play_on(tree)
	var app = made[0]
	var now := {"view": _view("running", {"players": [{"playerId": "p-1", "npcId": 7, "name": "Ana", "body": "live", "agreed": true, "back": null, "note": null}]})}
	_routes(made[1], now)
	check(app.player_menu.time_entries().any(func(e: Dictionary) -> bool: return e.get("id") == "advance"), "está no menu do relógio")
	var window = app.advance_window
	window.poll_s = 1000.0
	await window.open()
	check("Envelhece e pode morrer." in _texts(window), "o aviso vem antes")
	window.fields.until.select(0)
	await window.ask()
	var sent := _sent(made[1], "")
	eq([sent.playerId, sent.body, sent.years], ["p-1", "live", 1])
	check(not app.player_hud.is_active, "a tela larga o corpo")
	now.view = _done([{"playerId": "p-1", "npcId": 7, "name": "Ana", "body": "live", "agreed": true, "back": true, "note": null}])
	await window.refresh()
	check(await wait_until(func(): return app.player_hud.is_active), "e o toma de volta")
	eq(app.player_hud.npc_id, 7)
	window.close()
	app.queue_free()


func test_another_player_is_asked_and_may_refuse() -> void:
	var made: Array = await PlayerMenuTest.new().play_on(tree)
	var app = made[0]
	app.clock_panel.can_control = false
	var seat := {"playerId": "p-1", "npcId": 7, "name": "Ana", "body": "live", "agreed": false, "back": null, "note": null}
	var now := {"view": _view("waiting", {"players": [seat]})}
	_routes(made[1], now)
	var window = app.advance_window
	window.poll_s = 1000.0
	window.heard("waiting")
	check(await wait_until(func(): return window.phase == "waiting"), "a pergunta abre sozinha")
	check("Falta a resposta de Ana" in _texts(window) and "Pode morrer" in _texts(window), _texts(window))
	check(app.player_hud.is_active, "sem acordo ninguém larga o corpo")
	await window._answer(false, "")
	eq(_sent(made[1], "/answer"), {"playerId": "p-1", "agree": false, "body": null})
	check(not window.visible, "recusado, a tela sai")
	app.queue_free()


func test_who_enters_a_body_in_the_middle_may_stop_and_close() -> void:
	var made: Array = await PlayerMenuTest.new().play_on(tree)
	var app = made[0]
	app.clock_panel.can_control = false
	var now := {"view": _view("running")} # o avanço é de outro: este jogador não está nele
	_routes(made[1], now)
	var window = app.advance_window
	window.poll_s = 1000.0
	window.heard("running")
	check(await wait_until(func(): return window.phase == "running"), "a tela abre para quem chegou")
	check(app.player_hud.is_active, "e não lhe tira o corpo")
	check(window.fields.has("stop"), "com o botão de parar")
	now.view = _done()
	await window._order("stop")
	eq(_sent(made[1], "/stop").get("playerId"), "p-1")
	window.close()
	check(await wait_until(func(): return _sent(made[1], "/close").get("playerId") == "p-1"), "fecha o resumo e solta o mundo")
	app.queue_free()


func test_nobody_walks_while_the_days_run() -> void:
	var app = await T.make_app(tree, T.transport())
	var status := {"isPaused": false, "ticksPerSecond": 200.0, "atMs": 5 * HOUR, "tickDeltaMs": HOUR, "speed": -6, "rhythm": "Accelerated"}
	app._on_clock_status(status)
	check(not app.world_view.npcs.visible, "ninguém se desenha a andar")
	app._on_clock_status(status.merged({"speed": 1, "ticksPerSecond": 0.001, "rhythm": "RealTime"}, true))
	check(app.world_view.npcs.visible, "no ritmo comum, voltam")
	app.queue_free()


func test_the_chart_keeps_the_time_scale_and_tells_the_point_under_the_mouse() -> void:
	var chart := Chart.new()
	chart.size = Vector2(572, 220)
	chart.show_points(_done().summary.chart)
	near(chart.x_of(0), 64.0)
	near(chart.x_of(1), 64.0 + 50.0) # um ano de dez, em 500 px
	near(chart.people_y(1), chart.bands()[0].position.y)
	eq(chart.nearest(110.0), 1)
	check("108 pessoas" in chart.text_of(1) and "10 nasceram, 2 morreram" in chart.text_of(1), chart.text_of(1))
	chart.free()
