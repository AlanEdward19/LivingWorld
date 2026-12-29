extends "res://tests/test_base.gd"
## #1376: ninguém fica preso no espaço. De qualquer corpo e escala se volta para onde o personagem está; o zoom anda o mesmo tanto em toda
## escala e um gesto só não atravessa duas; a ficha diz por que não se pousa.

const Kit := preload("res://tests/cosmos_kit.gd")
const Gate := preload("res://tests/test_cosmos_gate.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const Feel := preload("res://Scenes/zoom_feel.gd")
const Text := preload("res://Scenes/cosmos/cosmos_text.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Rig := preload("res://Scenes/camera_rig.gd")
const Settings := preload("res://Scenes/menu/game_settings.gd")
const Options := preload("res://Scenes/menu/options_screen.gd")
const Fx := preload("res://tests/fixtures.gd")
const Grid := preload("res://Scenes/grid.gd")

var _now := [0.0]


func _view() -> Node:
	var v = await Kit.view(tree)
	_now[0] = 100.0
	v.host.feel.clock = func() -> float: return _now[0]
	return v


func _drop(node: Node) -> void:
	node.queue_free()
	await tree.process_frame
	await tree.process_frame


func _go(v: Node, limit := 1500) -> void:
	for i in limit:
		if v.host.released > 0:
			return
		v.step(Kit.DT)
		if not v.camera.travelling() and v.camera.level == v.camera.goal:
			return


func _key(code: int) -> InputEventKey:
	var event := InputEventKey.new()
	event.keycode = code
	event.pressed = true
	return event


func _wheel(at: Vector2, out: bool) -> InputEventMouseButton:
	var event := InputEventMouseButton.new()
	event.button_index = MOUSE_BUTTON_WHEEL_DOWN if out else MOUSE_BUTTON_WHEEL_UP
	event.pressed = true
	event.position = at
	return event


# --- a volta --------------------------------------------------------------------------------------------------------------------

func test_from_every_body_the_way_back_is_on_the_screen_and_works() -> void:
	var v = await _view()
	for id in v.model.system.order:
		if id == "home_p3":
			continue
		for level in [0.8, 1.0, 1.3, 1.7, 2.0]:
			Kit.put(v, level, id)
			check(v.hud.here_button.visible, "%s, nível %.1f: o botão de volta está à vista" % [id, level])
			var own: Dictionary = v.bodies.on_screen.get("home_p3", {})
			var at: Vector2 = v.hud.marker_box.get_center() if v.hud.marker_box.has_area() else own.get("at", Vector2.INF)
			check(at.is_finite() and Rect2(Vector2.ZERO, v.hud.size).has_point(at), "%s, nível %.1f: e o planeta dele, ou a seta para ele, também" % [id, level])
			var what: Dictionary = v.pick(at)
			check(what.get("kind", "") == "here" or what.get("id", "") == "home_p3", "%s, nível %.1f: clicável (%s)" % [id, level, what])
			v.choose(what)
			check(v.camera.route.body == "home_p3", "%s, nível %.1f: e o clique leva até lá" % [id, level])
	Kit.put(v, 1.0, "home_p6")
	v.hud.here_button.pressed.emit()
	_go(v)
	check(v.host.released > 0, "o botão desce até o mapa")
	await _drop(v)


func test_the_back_key_works_with_a_card_open_and_in_the_middle_of_a_trip() -> void:
	for code in [KEY_ESCAPE, KEY_HOME, KEY_BACKSPACE]:
		for frames in [0, 40, 400]: # logo depois do clique, no meio da viagem, já lá
			var v = await _view()
			Kit.put(v, 1.0)
			v.choose({"kind": "body", "id": "home_p6"})
			for i in frames:
				v.step(Kit.DT)
			check(v.hud.card.visible, "a ficha do planeta está aberta")
			v._key(_key(code))
			_go(v)
			check(v.host.released > 0, "%s, %d quadros depois: uma tecla só volta ao mapa" % [OS.get_keycode_string(code), frames])
			await _drop(v)


func test_the_way_back_is_to_where_the_character_is_not_to_the_origin() -> void:
	var v = await _view()
	Kit.put(v, 1.0, "home_p6")
	check(v.hud.here_button.text.begins_with("Voltar para "), "quem só observa volta ao mundo que via (%s)" % v.hud.here_button.text)
	check(not v.hud.house_button.visible, "a casa no mesmo lugar não vira outro botão")
	v.host.character = true
	v.host.stands = {"body": "home_p4"}
	v.step(Kit.DT)
	eq(v.hud.here_button.text, "Onde estou (%s)" % v.model.body_name("home_p4"), "com personagem, o botão diz onde ele está")
	eq([v.hud.house_button.visible, v.hud.house_button.text], [true, "Casa (%s)" % v.model.body_name("home_p3")], "e a casa, noutro planeta, é outro destino")
	v.back()
	_go(v)
	eq([v.model.body_id, v.host.released], ["home_p4", 0], "a volta é ao planeta em que ele está")
	v.go_place(v.house())
	_go(v)
	check(v.host.released > 0, "e a casa, ao mapa dela")
	await _drop(v)


func test_the_way_back_works_from_another_system_and_another_universe() -> void:
	for away in [{"kind": "star", "id": "s-hole"}, {"kind": "universe", "id": "u-5"}]:
		var v = await _view()
		Kit.put(v, Scale.STARS)
		v.go_to(away)
		for i in 8:
			_go(v)
			await tree.process_frame
		check(not v.at_place(v.here()), "está longe: %s" % away.id)
		check(v.hud.here_button.visible, "com o botão à vista")
		v.hud.here_button.pressed.emit()
		_go(v, 4000)
		check(v.host.released > 0, "e volta ao mapa: %s" % away.id)
		await _drop(v)


## O acontecimento mexia só na câmera do mapa, que está coberta.
func test_an_event_brings_the_camera_down_to_its_place() -> void:
	var gate := Gate.new()
	gate.tree = tree
	var app = await gate._app()
	app.registry.events[7] = {"id": 7, "tick": 1, "kind": 0, "people": [], "record_only": false, "involved": {}, "has_cell": true, "cell": Vector2i(40, 9)}
	app.registry.events[8] = {"id": 8, "tick": 1, "kind": 0, "people": [], "record_only": false, "involved": {}, "has_cell": false}
	app.registry.event_order = [7, 8]
	await app.cosmos.open(1.0)
	var view = app.cosmos.view
	check(await wait_until(func() -> bool: return view.ready_to_show and app.cosmos.data.busy == 0))
	view.set_process(false)
	Kit.put(view, 1.0, "home_p6")
	view.choose({"kind": "body", "id": "home_p6"})
	app.goto_event(8)
	eq(view.model.body_id, "home_p6", "sem lugar no mapa, a câmera fica")
	check(view.hud._hint.text.contains("não tem um lugar"), "e a tela diz por quê")
	app.goto_event(7)
	check(view.camera.travelling(), "com lugar, a viagem começa")
	view.step(Kit.DT)
	check(view.hud.here_button.visible, "com o botão de volta à vista")
	for i in 3000:
		if not app.cosmos.active(): break
		view.step(Kit.DT)
	check(not app.cosmos.active(), "e termina no mapa")
	check(Vector2(app.rig.target.x, app.rig.target.z).distance_to(Vector2(40.5, 9.5)) < 0.1, "sobre o lugar dele (%s)" % app.rig.target)
	await _drop(app)


# --- o zoom ----------------------------------------------------------------------------------------------------------------------

func test_a_click_of_the_wheel_is_the_same_step_in_every_scale() -> void:
	var v = await _view()
	for level in [0.05, 0.2, 0.6, 0.9, 1.1, 1.6, 2.0, 2.2, 2.4, 2.6, 2.9, 3.3, 3.8]:
		for out in [true, false]:
			_now[0] += 5.0
			Kit.put(v, level)
			var before: float = v.model.scale.height(level)
			v._button(_wheel(Vector2.ZERO, out))
			var by: float = v.model.scale.height(v.camera.goal) / before
			check(absf(log(by) / log(Feel.STEP) - (1.0 if out else -1.0)) < 0.01, "nível %.2f: um clique muda a altura em %.2f (%.3f)" % [level, Feel.STEP, by])
	await _drop(v)


func test_one_gesture_never_crosses_two_scales() -> void:
	var v = await _view()
	for rung in Scale.RUNGS.size():
		for side in [1.0, -1.0]:
			_now[0] += 5.0
			Kit.put(v, Scale.RUNGS[rung][1] if rung > 0 else 0.1)
			var at := Scale.rung(v.camera.level)
			for i in 200: # sem parar: mais do que qualquer mão gira
				_now[0] += 0.03
				v.zoom(side)
			check(absi(Scale.rung(v.camera.goal) - at) <= 1, "do degrau %d para %+d, um gesto só: chega ao %d" % [at, side, Scale.rung(v.camera.goal)])
			if (side > 0.0 and at < 5) or (side < 0.0 and at > 0):
				eq(Scale.rung(v.camera.goal), at + int(side), "mas insistindo atravessa uma")
	await _drop(v)


func test_the_border_of_a_scale_asks_for_a_little_more() -> void:
	var v = await _view()
	Kit.put(v, 1.33)
	v.zoom(1.0)
	v.zoom(1.0)
	eq(Scale.rung(v.camera.goal), 1, "na beira a câmera para")
	check(v.hud._hint.text.contains("Sistema"), "e a tela diz o que vem depois (%s)" % v.hud._hint.text)
	for i in 3:
		_now[0] += 1.0
		v.zoom(1.0)
	eq(Scale.rung(v.camera.goal), 2, "mais um pouco, mesmo devagar, e passa")
	await _drop(v)


func test_a_fast_spin_goes_faster_up_to_a_limit() -> void:
	var feel := Feel.new()
	feel.clock = func() -> float: return _now[0]
	var one := feel.turn(1.0)
	var last := one
	for i in 30:
		last = feel.turn(1.0)
	check(absf(last / one - Feel.RAMP) < 1e-6, "acelera até %.1f vezes (%.2f)" % [Feel.RAMP, last / one])
	_now[0] += 1.0
	check(is_equal_approx(feel.turn(1.0), one), "e parar um instante volta ao passo de sempre")


func test_zooming_in_goes_to_what_is_under_the_pointer() -> void:
	var v = await _view()
	Kit.put(v, Scale.SYSTEM, "home_p6")
	v._button(_wheel(v.bodies.on_screen["home_p4"].at, false))
	for i in 60:
		_now[0] += 1.0
		v._button(_wheel(Vector2(2.0, 2.0), false))
	_go(v)
	eq(v.model.body_id, "home_p4", "o planeta sob o ponteiro, e não o último clicado")
	Kit.put(v, Scale.SYSTEM, "home_p6")
	_now[0] += 5.0
	v._button(_wheel(Vector2(2.0, 2.0), false))
	_go(v)
	eq(v.model.body_id, "home_p6", "sem nada embaixo, segue o que está em foco")
	check(v.camera.level < Scale.SYSTEM, "e aproxima")
	Kit.put(v, 1.0, "home_p6")
	_now[0] += 5.0
	var s: Dictionary = v.bodies.on_screen["home_p6"]
	v._button(_wheel(s.at + Vector2(s.px * 0.5, 0.0), false))
	check(v.camera.yaw_goal > 0.01, "sobre o globo, ele vira para aquele lado (%.3f)" % v.camera.yaw_goal)
	await _drop(v)


func test_the_sensitivity_of_the_options_is_kept_and_felt() -> void:
	var file := "user://test_zoom_1376.cfg"
	var settings = Settings.load_from(file)
	var screen := Options.new()
	screen.settings = settings
	tree.root.add_child(screen)
	screen.zoom_slider.value = 200
	eq([settings.zoom_sensitivity, PlayPrefs.zoom_scale, screen.zoom_label.text], [2.0, 2.0, "200%"], "o controle das Opções vale na hora")
	eq(Settings.load_from(file).zoom_sensitivity, 2.0, "e fica guardado")
	var twice := Feel.new().turn(1.0)
	PlayPrefs.reset()
	check(is_equal_approx(twice, Feel.new().turn(1.0) * 2.0), "o passo dobra")
	DirAccess.remove_absolute(ProjectSettings.globalize_path(file))
	await _drop(screen)


func test_the_gamepad_zooms_turns_and_comes_back() -> void:
	var v = await _view()
	Kit.put(v, 1.0, "home_p6")
	var pull := InputEventJoypadMotion.new()
	pull.axis = JOY_AXIS_TRIGGER_LEFT
	pull.axis_value = 1.0
	v._unhandled_input(pull)
	var before: float = v.camera.height
	for i in 30:
		_now[0] += Kit.DT
		v.step(Kit.DT)
	check(v.camera.height > before * 1.2, "o gatilho afasta sem parar enquanto está apertado")
	pull.axis_value = 0.0
	v._unhandled_input(pull)
	var button := InputEventJoypadButton.new()
	button.button_index = JOY_BUTTON_B
	button.pressed = true
	v._unhandled_input(button)
	_go(v)
	check(v.host.released > 0, "e o B volta")
	await _drop(v)


# --- no mapa e na cidade ---------------------------------------------------------------------------------------------------------

func _rig(kind: String, size: float) -> Rig:
	var rig := Rig.new()
	tree.root.add_child(rig)
	rig.set_process(false)
	rig.feel.clock = func() -> float: return _now[0]
	rig.fit_to_map(200)
	rig.set_scope(kind)
	rig.target = Vector3(100, 0, 100)
	rig.set_zoom(size)
	return rig


func test_the_ground_under_the_pointer_stays_there() -> void:
	var rig := _rig("World", 80.0)
	var at := rig.get_viewport().get_visible_rect().size * Vector2(0.8, 0.3)
	var ground := func() -> Vector3:
		var from := rig.camera.project_ray_origin(at)
		var way := rig.camera.project_ray_normal(at)
		return from - way * (from.y / way.y)
	var before: Vector3 = ground.call()
	for i in 6:
		rig._unhandled_input(_wheel(at, false))
	for i in 120:
		rig._process(Kit.DT)
	check(rig.zoom_size < 40.0, "aproximou (%.1f)" % rig.zoom_size)
	check(before.distance_to(ground.call()) < 0.5, "e o ponto sob o ponteiro não saiu do lugar (%s -> %s)" % [before, ground.call()])
	await _drop(rig)


func test_one_gesture_does_not_go_from_the_city_to_space() -> void:
	var rig := _rig("City", 8.0)
	var asked: Array = []
	var above := [0]
	rig.scope_requested.connect(func(kind: String, _id: String) -> void: asked.append(kind))
	rig.beyond.connect(func() -> void: above[0] += 1)
	for i in 3:
		rig.wheel(1.0)
	for i in 60:
		rig._process(Kit.DT)
	eq(asked, [], "na beira da cidade a câmera para")
	for i in 60:
		_now[0] += 0.03
		rig.wheel(1.0)
		rig._process(Kit.DT)
		if asked.size() == 1 and rig.scope_kind == "City":
			rig.set_scope("World")
	eq([asked, above[0]], [["World"], 0], "o mesmo gesto sai da cidade, mas não chega ao espaço")
	_now[0] += 1.0
	for i in 30:
		_now[0] += 0.03
		rig.wheel(1.0)
		rig._process(Kit.DT)
	eq(above[0], 1, "o seguinte sobe")
	await _drop(rig)


# --- saber onde se está ----------------------------------------------------------------------------------------------------------

func test_the_screen_says_the_whole_way() -> void:
	var v = await _view()
	Kit.put(v, 1.0, "home_p5_m1")
	var names: Array = v.path().map(func(step: Array) -> String: return step[0])
	eq(names.slice(0, 2), [v.model.body_name("home_p5_m1"), v.model.body_name("home_p5")], "da lua ao planeta dela")
	eq(names[-1], "Multiverso", "até o fim")
	for level in [0.2, 1.0, 2.0, 2.5, 3.0, 4.0]:
		Kit.put(v, level, "home_p3")
		eq(v.path().filter(func(step: Array) -> bool: return step[1] == Scale.rung(level)).size(), 1, "nível %.1f: um lugar aceso no caminho" % level)
	await _drop(v)


## O limite do jogo e o da física são ditos com palavras diferentes.
func test_the_card_says_why_there_is_no_landing() -> void:
	var v = await _view()
	for id in ["home_p4", "home_p6", "home"]:
		v.hud.card.show_for({"kind": "body", "id": id})
		var text: String = v.hud.card.text()
		eq([text.contains("ainda não é possível pousar aqui"), text.contains("impossível")], [id == "home_p4", id != "home_p4"], "%s: %s" % [id, text])
	v.hud.card.show_for({"kind": "body", "id": "home_p3"})
	check(v.hud.card.text().contains("aproxime até o mapa"), "o do mapa se alcança")
	Kit.put(v, v.camera.BODY_FLOOR, "home_p4")
	v.zoom(-1.0)
	check(v.hud._hint.text.begins_with("Ainda não é possível pousar"), "no fim da descida a tela diz o mesmo (%s)" % v.hud._hint.text)
	v.host.character = true # com um personagem conduzido, nada do que ele teria de descobrir
	var got: Dictionary = v.model.body("home_p4")
	got.habitable = true
	got.life = {"people": 9000.0}
	got.air = {"pressure": 1.0, "layers": [], "gases": [{"gas": "O2", "share": 0.21}]}
	var open: Array = Text.body(got, v.model, [], v.now_ms).map(func(line: Array) -> String: return line[0])
	for id in ["home_p4", "home_p6"]:
		v.hud.card.show_for({"kind": "body", "id": id})
		var text: String = v.hud.card.text()
		check(text.contains(Text.NO_LANDING) and text.contains(Text.UNKNOWN) and not text.contains("impossível"), "%s: não diz o motivo (%s)" % [id, text])
		for word in ["Zona habitável", "Quem mora lá", "oxigênio"]:
			check(not text.contains(word), "%s: '%s' não vem de graça" % [id, word])
	check(open.has("Zona habitável") and open.has("Quem mora lá") and open.has("Ar"), "quem só observa vê tudo")
	Kit.put(v, v.camera.BODY_FLOOR, "home_p6")
	v.zoom(-1.0)
	eq(v.hud._hint.text, Text.NO_LANDING + ".", "nem o fim da descida conta")
	eq(Text.gases({"gases": [{"gas": "O2", "share": 0.21}, {"gas": "N2", "share": 0.78}]}), "nitrogênio 78%, oxigênio 21%", "o ar, do que há mais ao que há menos")
	await _drop(v)
