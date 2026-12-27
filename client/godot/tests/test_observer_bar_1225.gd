extends "res://tests/test_base.gd"
## #1225: na tela de quem observa, o motivo da pausa cabe inteiro, a barra usa a sobra, a ficha não repete a casa nem o trabalho e o nome
## da pessoa escolhida não fica atrás da ficha.

const T := preload("res://tests/test_inspector.gd")
const Bar := preload("res://tests/test_top_bar.gd")
const Registry := preload("res://Store/entity_registry.gd")
const Describe := preload("res://Scenes/inspector_describe.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const PAUSED := {"atMs": 5 * 24 * 3600000 + 18 * 3600000, "year": 11, "isPaused": true, "ticksPerSecond": 1.0, "tickDeltaMs": 3600000, "rhythm": "Fast",
	"pausedBy": "operadora-da-noite", "pausedAtMs": 5 * 24 * 3600000, "pauseReason": "conferindo o estoque da vila antes da feira, volto em dez minutos"}
const FULL := {"precipitation": "none", "now_c": 6.0, "feels_c": 4.0, "min_c": 1.0, "max_c": 9.0, "mm": 0.0, "wind": 7.2, "sunrise": 6.5,
	"sunset": 18.0, "daylight": 11.5, "ground": "wet", "wet_pm": 300, "snow_cm": 0.0, "lost_days": 0, "frost": true, "cold_wave": true}


func _text_px(label: Label) -> float:
	return label.get_theme_font("font").get_string_size(label.text, HORIZONTAL_ALIGNMENT_LEFT, -1, label.get_theme_font_size("font_size")).x


func _app(size: Vector2i) -> Node:
	var app = await T.make_app(tree, T.transport())
	var ui: Control = app.top_bar.get_parent()
	ui.set_anchors_preset(Control.PRESET_TOP_LEFT)
	ui.size = Vector2(size)
	return app


func test_the_whole_pause_reason_fits_under_the_bar() -> void:
	for size in Bar.SIZES:
		var app = await _app(size)
		app._on_clock_status(PAUSED)
		app.spectator_banner.visible = true
		for i in 4:
			await tree.process_frame
		var label: Label = app.pause_label
		check(label.visible and PAUSED.pauseReason in label.text and "operadora-da-noite" in label.text, label.text)
		eq(label.get_visible_line_count(), label.get_line_count(), "%s: todas as linhas à vista" % size)
		var rect := label.get_global_rect()
		check(rect.position.y >= app.top_bar.get_global_rect().end.y - 1.0, "%s: sob a barra (%s)" % [size, rect])
		check(not rect.intersects(app.side_panel.get_global_rect()), "%s: fora da coluna da ficha" % size)
		check(not rect.intersects(app.spectator_banner.get_global_rect()), "%s: e do outro aviso" % size)
		app.set_player_mode(true)
		app._on_clock_status(PAUSED)
		eq(label.visible, false, "quem joga tem a própria faixa")
		app.queue_free()
		await tree.process_frame


## 1600 de largura é a tela lógica de toda janela 16:9 (`canvas_items`): 1280×720 e 1920×1080 veem a mesma barra.
func test_the_bar_gives_the_free_space_to_the_weather_and_the_followed_name() -> void:
	var app = await _app(Vector2i(1600, 900))
	app.breadcrumb.text = "Mundo › Alfa"
	app._on_weather(FULL)
	app._on_clock_status(PAUSED)
	for i in 4:
		await tree.process_frame
	check("onda de frio" in app.weather_label.text, app.weather_label.text)
	check(app.weather_label.size.x >= _text_px(app.weather_label), "o clima cabe inteiro (%s ≥ %s)" % [app.weather_label.size.x, _text_px(app.weather_label)])
	check(app.breadcrumb.size.x >= _text_px(app.breadcrumb), "o nome do lugar também")
	app.follow_label.text = "◎ seguindo Ana"
	app.set_process(false)
	for i in 4:
		await tree.process_frame
	check(app.follow_label.size.x >= _text_px(app.follow_label), "e quem se segue aparece (%s)" % app.follow_label.size.x)
	app.queue_free()


func test_the_person_sheet_has_one_line_for_home_and_one_for_work() -> void:
	var registry = Registry.new()
	registry.entity_names = {}
	for spec in [[Registry.HOUSEHOLD, 3, "casa dos Osholow"], [Registry.BUILDING, 30, "Casa dos Osholow"], [Registry.WORKPLACE, 4, "Lavoura"],
			[Registry.BUILDING, 40, "Lavoura"], [Registry.BUILDING, 41, "Celeiro velho"], [Registry.PERSON, 9, "Lavoura"]]:
		registry.entity_names[Registry.key(Registry.ref(spec[0], spec[1]))] = spec[2]
	var links := [["Casa", Registry.ref(Registry.HOUSEHOLD, 3)], ["Trabalho", Registry.ref(Registry.WORKPLACE, 4)], ["Prédio do trabalho", Registry.ref(Registry.BUILDING, 40)],
		["Moradia", Registry.ref(Registry.BUILDING, 30)], ["É dono(a) de", Registry.ref(Registry.BUILDING, 41)], ["Cônjuge", Registry.ref(Registry.PERSON, 9)]]
	eq(Describe.without_twin_buildings(links, registry).map(func(l): return l[0]), ["Casa", "Trabalho", "É dono(a) de", "Cônjuge"],
		"some só o prédio que repete o nome da casa ou do trabalho")
	eq(Describe.without_twin_buildings(links.slice(2, 4), registry).size(), 2, "sem a casa e o trabalho na lista, os prédios ficam")


func test_the_house_sheet_still_leads_to_its_building() -> void:
	var fake := T.transport()
	var app = await T.make_app(tree, fake)
	fake.on("GET /entities/household/3", {"status": 200, "body": {"kind": "household", "id": 3, "name": "casa dos Osholow",
		"state": {"memberIds": [7], "dwellingId": 30, "headId": 7, "homeless": false, "stock": []}, "links": [], "events": []}})
	await app.inspector.inspect(Registry.ref(Registry.HOUSEHOLD, 3))
	check(app.inspector.link_refs.any(func(r): return r.kind == Registry.BUILDING and int(r.id) == 30), "a moradia segue a um clique: %s" % [app.inspector.link_texts])
	app.queue_free()


func test_the_name_slides_out_from_behind_the_sheet() -> void:
	var sheet := Rect2(1286, 64, 306, 500)
	eq(NpcActor.shift_for(Vector2(900, 300), 60.0, sheet), 0.0, "longe da ficha, no lugar")
	var at := Vector2(1270, 300)
	var shift := NpcActor.shift_for(at, 60.0, sheet)
	check(shift < 0.0 and at.x + shift + 60.0 <= sheet.position.x, "perto da borda, todo à esquerda dela: %s" % shift)
	eq(NpcActor.shift_for(Vector2(1270, 700), 60.0, sheet), 0.0, "abaixo da ficha, no lugar")
	eq(NpcActor.shift_for(Vector2(1500, 300), 60.0, sheet), 0.0, "pessoa toda coberta: o nome fica com ela")
	eq(NpcActor.shift_for(at, 60.0, Rect2()), 0.0, "sem ficha, no lugar")


func test_the_open_sheet_moves_the_name_and_closing_it_puts_it_back() -> void:
	var app = await T.make_app(tree, T.transport())
	var node := NpcActor.new()
	node.setup(7, Vector2i(1, 1), 0, app.labels)
	app.add_child(node)
	app.world_view.npc_nodes[7] = node
	node.set_display_name("Aldric Montfort-Valmont")
	node.set_selected(true)
	await app.select_npc(7)
	for i in 3:
		await tree.process_frame
	node.set_selected(true)
	var camera: Camera3D = app.get_viewport().get_camera_3d()
	var sheet: Rect2 = app.inspector.get_global_rect().intersection(app.side_panel.get_global_rect())
	check(sheet.has_area(), "a ficha está na tela")
	node.global_position = camera.project_position(Vector2(sheet.position.x - 4.0, sheet.position.y + 40.0), 20.0) - Vector3(0, 1.45, 0)
	app.selection.keep_name_clear()
	check(node._label.offset.x < -10.0, "saiu de trás: %s" % node._label.offset.x)
	app.inspector.close()
	app.selection.keep_name_clear()
	eq(node._label.offset.x, 0.0, "fechada, volta ao lugar")
	app.queue_free()
