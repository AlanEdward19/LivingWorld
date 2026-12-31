extends "res://tests/test_base.gd"
## #436: acabamento do cliente visto no teste de primeiro uso. A lista de pessoas não fica atrás do minimapa, a ajuda F1 lista as
## velocidades que o motor declara, Esc fecha o painel J antes de abrir a pausa, a recusa da velocidade vem em frase de jogador,
## o clima da barra não corta no meio da palavra, a dica do mouse sai ao abrir janela e a faixa de pausa não vaza atrás do guia.

const T := preload("res://tests/test_inspector.gd")
const Shortcuts := preload("res://Scenes/shortcuts.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const WeatherLook := preload("res://Scenes/render/weather_look.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const AppUi := preload("res://Scenes/app_ui.gd")
const SPEEDS := [1, 3, 10, 60, 300]


func test_the_people_list_sits_below_the_minimap_and_goes_back_up_when_it_hides() -> void:
	var app = await T.make_app(tree, T.transport())
	app.minimap.visible = true
	app.list_panel.visible = true
	await tree.process_frame
	var map_rect: Rect2 = app.minimap.get_global_rect()
	var list_rect: Rect2 = app.list_panel.get_global_rect()
	check(not map_rect.intersects(list_rect), "minimapa %s e lista %s não se cruzam" % [map_rect, list_rect])
	check(list_rect.position.y >= map_rect.end.y, "a lista começa abaixo do minimapa (o cabeçalho e o filtro ficam à vista)")
	app.minimap.visible = false
	await tree.process_frame
	eq(app.list_panel.offset_top, float(AppUi.LEFT_TOP), "sem minimapa, a lista volta ao alto")
	app.queue_free()


func test_f1_help_lists_the_speeds_the_engine_declares() -> void:
	var app = await T.make_app(tree, T.transport())
	app.player_mode = true
	app.player_hud.time_view = {"speed": 1, "speeds": SPEEDS, "canSetSpeed": true}
	app.first_steps.open_help()
	var text: String = app.first_steps.speed_cell.text
	eq(text, "F1 pausa · F2: 1× · F3: 3× · F4: 10× · F5: 60× · F6: 300× · F7: pular", "a linha das velocidades vem de `speeds` (#535: e o pulo depois)")
	check(not "1 normal · 2 · 3" in text, "nada da lista fixa antiga")
	app.first_steps.close_help()
	app.player_hud.time_view = {"speed": 1, "speeds": [1, 2], "canSetSpeed": true}
	app.first_steps.open_help()
	eq(app.first_steps.speed_cell.text, "F1 pausa · F2: 1× · F3: 2× · F4: pular", "outro cenário, outra lista: a ajuda segue o motor")
	app.queue_free()


func test_the_key_hint_strip_counts_the_engine_speeds() -> void:
	check(PlayerFrame.key_of(["time"], 5) == "F1–F6", "cinco velocidades: F1–F6")
	var frame := PlayerFrame.new()
	tree.root.add_child(frame)
	frame.set_speed({"canSetSpeed": true, "speed": 1, "speeds": [1, 3]})
	check(PlayerFrame.key_of(["time"], frame._hint_speeds) == "F1–F4", "a faixa de teclas segue a lista do motor (#535: e o pulo): %s" % frame._hint_speeds)
	frame.queue_free()


func test_escape_with_the_goals_panel_open_closes_the_panel_not_the_pause() -> void:
	var app = await T.make_app(tree, T.transport())
	app.set_player_mode(true)
	app.player_hud.toggle_goals()
	check(app.player_frame.goals_open(), "J abriu metas e diário")
	Shortcuts.escape(app)
	check(not app.player_frame.goals_open(), "Esc fecha o painel de cima")
	check(not app.pause_menu.is_open(), "e não abre a pausa por cima dele")
	Shortcuts.escape(app)
	check(app.pause_menu.is_open(), "sem painel aberto, Esc abre a pausa como antes")
	await app.pause_menu.close()
	app.queue_free()


func test_a_refused_speed_reads_as_a_player_sentence() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1"}})
	transport.on("POST /players/p-1/speed", {"status": 400, "body": {"error": "speed: 0 ou um de 1, 3, 10, 60, 300"}})
	var hud := PlayerHud.new()
	hud.api = ApiClient.new(transport)
	hud.labels = ActionLabels.new()
	hud.player_id = "p-1"
	hud.frame = PlayerFrame.new()
	tree.root.add_child(hud)
	tree.root.add_child(hud.frame)
	await hud.incarnate(7, "Ana")
	hud.time_view = {"speed": 1, "speeds": SPEEDS, "canSetSpeed": true}
	var said: Array = []
	hud.warning.connect(func(text: String): said.append(text))
	await hud.set_speed(2)
	eq(said.size(), 1, "um aviso")
	var text: String = said[0] if not said.is_empty() else ""
	check(not "speed" in text.to_lower(), "sem o nome do campo do motor: %s" % text)
	eq(text, "Essa velocidade não existe neste mundo. Dá para escolher: pausa, 1×, 3×, 10×, 60×, 300×.", "o que dá para escolher, pela lista do motor")
	hud.frame.queue_free()
	hud.queue_free()


func test_the_weather_state_always_fits_whole_in_the_top_bar() -> void:
	var app = await T.make_app(tree, T.transport())
	var weather := {"precipitation": "none", "now_c": 4.2, "feels_c": 3.6, "min_c": 1.0, "max_c": 9.0, "mm": 0.0, "wind": 7.2, "sunrise": 6.5,
		"sunset": 18.0, "daylight": 11.5, "ground": "wet", "wet_pm": 300, "snow_cm": 0.0, "lost_days": 0, "frost": true, "cold_wave": true}
	app._on_weather(weather)
	for i in 3:
		await tree.process_frame
	var font: Font = app.weather_label.get_theme_font("font")
	var need := font.get_string_size(WeatherLook.state_text(weather), HORIZONTAL_ALIGNMENT_LEFT, -1, app.weather_label.get_theme_font_size("font_size")).x
	check(app.weather_label.size.x >= need, "\"%s\" cabe inteiro (%s ≥ %s)" % [WeatherLook.state_text(weather), app.weather_label.size.x, need])
	eq(app.weather_label.text_overrun_behavior, TextServer.OVERRUN_TRIM_WORD_ELLIPSIS, "o resto encurta com reticências, por palavra")
	app.queue_free()


func test_the_mouse_hint_leaves_when_a_window_opens_and_returns_only_when_the_mouse_moves() -> void:
	var app = await T.make_app(tree, T.transport())
	app.tooltip.visible = true
	app.list_panel.visible = true
	eq(app.tooltip.visible, false, "abrir a lista tira a dica parada")
	var at: Vector2 = app.get_viewport().get_mouse_position()
	check(app.hover_held(at), "o mouse parado no mesmo lugar não traz a dica de volta")
	app.tooltip.visible = true
	app.inspector.inspected.emit({"kind": "building", "id": 4})
	eq(app.tooltip.visible, false, "abrir uma ficha também tira a dica")
	check(not app.hover_held(at + Vector2(40, 0)), "mexeu o mouse: a dica volta a valer")
	check(not app.hover_held(at), "e solta de vez")
	app.queue_free()


func test_the_pause_band_moves_below_the_guide_instead_of_leaking_behind_its_title() -> void:
	var frame := PlayerFrame.new()
	tree.root.add_child(frame)
	frame.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	frame.guide.steps = [{"title": "Quem você é", "text": "Você é Marina. Você mora com Rafael (cônjuge). Você está em casa."}]
	frame.guide.index = 0
	frame.guide.visible = true
	frame.guide._show()
	await tree.process_frame
	frame.blocked = true
	await tree.process_frame
	var band: Rect2 = frame.pause_band.get_global_rect()
	var guide: Rect2 = frame.guide.get_global_rect()
	check(frame.pause_band.visible, "a faixa de pausa aparece com a janela aberta")
	check(not band.intersects(guide), "faixa %s e guia %s não se cruzam" % [band, guide])
	frame.guide.close()
	await tree.process_frame
	await tree.process_frame
	eq(frame.pause_band.offset_top, PlayerFrame.PAUSE_BAND_TOP, "sem o guia, a faixa volta ao lugar de sempre")
	frame.queue_free()
