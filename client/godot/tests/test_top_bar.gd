extends "res://tests/test_base.gd"
## #533: a barra do topo cabe inteira em 1280x720, 1600x900 e 1920x1080 (nada corta nem sai da tela, o clima aparece) e os
## botões ficam parados quando o texto do relógio muda (largura fixa em vez de acompanhar o texto).

const T := preload("res://tests/test_inspector.gd")
const SIZES: Array[Vector2i] = [Vector2i(1280, 720), Vector2i(1600, 900), Vector2i(1920, 1080)]
const WEATHER := {"precipitation": "snow", "intensity": "moderate", "now_c": -4.2, "feels_c": -9.0, "min_c": -8.0, "max_c": 1.0, "mm": 2.0,
	"wind": 12.4, "sunrise": 6.5, "sunset": 18.0, "daylight": 11.5, "ground": "snow", "snow_cm": 14.0, "wet_pm": 600, "lost_days": 0, "frost": true, "cold_wave": true}
const NOON := {"atMs": 5 * 24 * 3600000 + 18 * 3600000, "year": 11, "isPaused": true, "ticksPerSecond": 300.0, "tickDeltaMs": 3600000, "rhythm": "Fast"}
const MORNING := {"atMs": 5 * 24 * 3600000 + 6 * 3600000 + 52 * 60000, "year": 1, "isPaused": false, "ticksPerSecond": 1.0, "tickDeltaMs": 3600000, "rhythm": "Fast"}


func _bar(app: Node) -> Container:
	return app.top_bar.get_child(0)


func _prepare(app: Node, size: Vector2i, status: Dictionary) -> void:
	var ui: Control = app.top_bar.get_parent() # a janela headless não muda de tamanho: a raiz da interface faz esse papel
	ui.set_anchors_preset(Control.PRESET_TOP_LEFT)
	ui.size = Vector2(size)
	app.breadcrumb.text = "Mundo › Holwynast-sobre-o-Rio"
	app.world_button.visible = true
	app.follow_label.text = "seguindo Aldric Montfort-Valmont"
	app._on_weather(WEATHER)
	app.clock_panel.status = status
	app.clock_panel.speed_picker.set_item_text(4, "300× · 12 dias/s")
	app.clock_panel.speed_picker.set_item_text(0, "1× · 1 h/s")
	app.clock_panel.speed_picker.select(0 if not status.isPaused else 4)
	app._update_time_label(status)
	for i in 3:
		await tree.process_frame


func _button_xs(app: Node) -> Array:
	var xs: Array = []
	for child in _bar(app).get_children():
		if child is BaseButton or child == app.clock_panel:
			xs.append(snappedf(child.get_global_rect().position.x, 0.5))
	return xs


func test_every_part_of_the_top_bar_stays_on_screen_at_each_window_size() -> void:
	var app = await T.make_app(tree, T.transport())
	for size in SIZES:
		await _prepare(app, size, NOON)
		var screen := Rect2(Vector2.ZERO, Vector2(size))
		var top: Rect2 = app.top_bar.get_global_rect()
		check(screen.encloses(top), "%s: a barra %s cabe na tela" % [size, top])
		for child in _bar(app).get_children():
			if child is Control and child.visible and child.size.x > 0.0:
				check(top.grow(0.5).encloses(child.get_global_rect()), "%s: %s dentro da barra (%s em %s)" % [size, child.name, child.get_global_rect(), top])
		var font: Font = app.weather_label.get_theme_font("font")
		var need := font.get_string_size("neve moderada", HORIZONTAL_ALIGNMENT_LEFT, -1, app.weather_label.get_theme_font_size("font_size")).x
		check(app.weather_label.visible and app.weather_label.size.x >= need, "%s: o clima aparece (%s ≥ %s)" % [size, app.weather_label.size.x, need])
		var needs: float = app.time_label.get_theme_font("font").get_string_size(app.time_label.text, HORIZONTAL_ALIGNMENT_LEFT, -1, 19).x
		check(app.time_label.size.x >= needs, "%s: o relógio não é cortado (%s ≥ %s)" % [size, app.time_label.size.x, needs])
	app.queue_free()


func test_the_buttons_do_not_move_when_the_clock_text_changes() -> void:
	var app = await T.make_app(tree, T.transport())
	for size in SIZES:
		await _prepare(app, size, MORNING)
		var before := _button_xs(app)
		await _prepare(app, size, NOON)
		eq(_button_xs(app), before, "%s: pausa, velocidade e botões no mesmo x com outro relógio" % size)
	app.queue_free()
