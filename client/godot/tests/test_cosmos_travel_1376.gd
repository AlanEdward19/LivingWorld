extends "res://tests/test_base.gd"
## #1376: ninguém fica preso no espaço. De qualquer corpo e escala se volta para onde o personagem está; o zoom anda o mesmo tanto em toda
## escala e um gesto só não atravessa duas; a ficha diz por que não se pousa.

const Kit := preload("res://tests/cosmos_kit.gd")
const Gate := preload("res://tests/test_cosmos_gate.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const Feel := preload("res://Scenes/zoom_feel.gd")
const Text := preload("res://Scenes/cosmos/cosmos_text.gd")
const Hud := preload("res://Scenes/cosmos/cosmos_hud.gd")
const NakedEye := preload("res://Scenes/cosmos/cosmos_naked_eye.gd")
const Sample := preload("res://Scenes/cosmos/cosmos_sample.gd")
const Craft := preload("res://tests/test_cosmos_craft.gd")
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


func test_the_way_back_works_with_a_card_open_and_in_the_middle_of_a_trip() -> void:
	for frames in [0, 40, 400]: # logo depois do clique, no meio da viagem, já lá
		var v = await _view()
		Kit.put(v, 1.0)
		v.choose({"kind": "body", "id": "home_p6"})
		for i in frames:
			v.step(Kit.DT)
		check(v.hud.card.visible, "a ficha do planeta está aberta")
		v.back()
		_go(v)
		check(v.host.released > 0, "%d quadros depois: uma vez só volta ao mapa" % frames)
		await _drop(v)


func _pad_button(code: int) -> InputEventJoypadButton:
	var event := InputEventJoypadButton.new()
	event.button_index = code
	event.pressed = true
	return event


func _in_space(body := "home_p6") -> Node:
	var gate := Gate.new()
	gate.tree = tree
	var app = await gate._app()
	await app.cosmos.open(1.0)
	var view = app.cosmos.view
	await wait_until(func() -> bool: return view.ready_to_show and app.cosmos.data.busy == 0)
	view.set_process(false)
	Kit.put(view, 1.0, body)
	return app


## As teclas de verdade, pelo caminho do jogo: o que está aberto por cima fecha primeiro; sem nada, voltam.
func test_the_back_keys_close_what_is_on_top_first() -> void:
	old_keys()
	for event in [_key(KEY_ESCAPE), _key(KEY_BACKSPACE), _pad_button(JOY_BUTTON_B)]:
		var app = await _in_space()
		var view = app.cosmos.view
		var what: String = event.as_text()
		if not (event is InputEventKey and event.keycode == KEY_BACKSPACE): # a pausa não usa o Backspace
			app.pause_menu.open()
			await tree.process_frame
			check(app.pause_menu.is_open(), "a pausa abriu")
			tree.root.push_input(event.duplicate())
			await tree.process_frame
			eq([app.pause_menu.is_open(), view.camera.travelling()], [false, false], "%s fecha a pausa, e a câmera fica" % what)
		app.inspector.inspect({"kind": "city", "id": "city-a"})
		await tree.process_frame
		check(app.inspector.is_open(), "a ficha do mapa abriu")
		tree.root.push_input(event.duplicate())
		await tree.process_frame
		eq([app.inspector.is_open(), view.camera.travelling()], [false, false], "%s fecha a ficha do mapa, e a câmera fica" % what)
		tree.root.push_input(event.duplicate())
		await tree.process_frame
		check(view.camera.travelling() and view.camera.route.body == "home_p3", "%s, sem nada aberto, volta" % what)
		check(not app.pause_menu.is_open(), "%s não abre a pausa" % what)
		await _drop(app)


func test_start_and_select_stay_with_the_game() -> void:
	var app = await _in_space()
	tree.root.push_input(_pad_button(JOY_BUTTON_START))
	await tree.process_frame
	eq([app.pause_menu.is_open(), app.cosmos.view.camera.travelling()], [true, false], "Start abre o menu")
	var before: float = app.cosmos.view.camera.goal
	var pull := InputEventJoypadMotion.new()
	pull.axis = JOY_AXIS_TRIGGER_LEFT
	pull.axis_value = 1.0
	tree.root.push_input(pull)
	app.cosmos.view.step(0.5)
	eq(app.cosmos.view.camera.goal, before, "com o menu aberto o gatilho não mexe no espaço")
	app.pause_menu.close()
	await tree.process_frame
	tree.root.push_input(pull.duplicate()) # agora o gatilho já vem apertado quando o menu abre
	tree.root.push_input(_pad_button(JOY_BUTTON_START))
	await tree.process_frame
	check(app.pause_menu.is_open(), "o menu abriu de novo")
	before = app.cosmos.view.camera.goal
	app.cosmos.view.step(0.5)
	eq(app.cosmos.view.camera.goal, before, "o gatilho segurado não segue mexendo atrás do menu")
	app.rig._pad_out = 1.0
	app.rig._process(0.1)
	eq(app.rig._pad_out, 0.0, "nem no mapa")
	app.pause_menu.close()
	await tree.process_frame
	tree.root.push_input(_pad_button(JOY_BUTTON_BACK))
	check(not app.cosmos.view.camera.travelling(), "Select é o menu ☰, não a volta")
	await _drop(app)


## Subir com o gatilho, soltá-lo no espaço e voltar: o mapa não pode seguir afastando e reabrir o espaço.
func test_the_trigger_released_in_space_is_released_on_the_map() -> void:
	var gate := Gate.new()
	gate.tree = tree
	var app = await gate._app()
	app.rig.set_process(false)
	var pull := InputEventJoypadMotion.new()
	pull.axis = JOY_AXIS_TRIGGER_LEFT
	pull.axis_value = 1.0
	app.rig._unhandled_input(pull)
	for i in 900:
		app.rig._process(Kit.DT)
		await tree.process_frame
		if app.cosmos.active():
			break
	check(app.cosmos.active(), "o gatilho sobe até o espaço")
	var view = app.cosmos.view
	await wait_until(func() -> bool: return view.ready_to_show and app.cosmos.data.busy == 0)
	view.set_process(false)
	view.step(Kit.DT)
	tree.root.push_input(pull.duplicate())
	var free := InputEventJoypadMotion.new()
	free.axis = JOY_AXIS_TRIGGER_LEFT
	tree.root.push_input(free) # solto aqui: o rig está desligado e não ouve
	tree.root.push_input(_pad_button(JOY_BUTTON_B))
	await tree.process_frame
	for i in 2000:
		if not app.cosmos.active():
			break
		view.step(Kit.DT)
	check(not app.cosmos.active(), "o B volta ao mapa")
	app.rig.set_process(false)
	for i in 300:
		app.rig._process(Kit.DT)
	for i in 5:
		await tree.process_frame
	eq([app.cosmos.active(), app.rig._pad_out], [false, 0.0], "e fica nele")
	await _drop(app)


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
		v.step(Kit.DT)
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


func _tall(v: Node) -> float:
	return v.model.real_height(v.camera.height, v.camera.level)


## Tudo o que está sob algum ponto da tela agora: um de cada tipo (corpo, lua, estrela, universo, marcador), o mais perto do meio, e o vazio.
func _targets(v: Node) -> Dictionary:
	var out := {"vazio": Vector2(2.0, 2.0)}
	if v.hud.marker_box.has_area():
		out["marcador"] = v.hud.marker_box.get_center()
	if v.craft != null:
		for id in v.craft.seen:
			out["nave"] = v.craft.seen[id].at
	var best := {}
	for group in [v.bodies.on_screen, v.heavens.seen, v.multiverse.seen]:
		for id in group:
			if group[id].show < 0.25 or not Rect2(Vector2.ZERO, v.hud.size).has_point(group[id].at) or id == v.model.body_id:
				continue
			var kind := "estrela" if group == v.heavens.seen else ("universo" if group == v.multiverse.seen else "corpo")
			if kind == "corpo" and v.model.system.bodies.has(id) and v.model.body(id).kind == "moon":
				kind = "lua"
			var far: float = group[id].at.distance_to(v.hud.size * 0.5)
			if far < best.get(kind, INF):
				best[kind] = far
				out[kind] = group[id].at
	return out


## Um gesto a partir de um nível: em todo quadro a altura anda para o lado pedido, e nunca passa da pedida.
func _gesture(v: Node, level: float, body: String, what: String, at: Vector2, clicks: int, out: bool) -> void:
	if body != "": # vazio: a vista fica como está
		Kit.put(v, level, body)
	_now[0] += 5.0
	var start := _tall(v)
	for i in clicks:
		_now[0] += 0.05
		v._button(_wheel(at, out))
	var asked: float = v.model.real_height(v.model.scale.height(v.camera.goal), v.camera.goal)
	var last := start
	var wrong := ""
	for i in 700:
		var focus := [v.model.universe_id, v.model.system_id, v.model.body_id]
		var drawn: float = v.camera.height
		v.step(Kit.DT)
		var now := _tall(v)
		var same: bool = focus == [v.model.universe_id, v.model.system_id, v.model.body_id]
		if (now - last) * (1.0 if out else -1.0) < -last * 1e-4 or same and (v.camera.height - drawn) * (1.0 if out else -1.0) < -drawn * 1e-4:
			wrong = "quadro %d anda para trás (%.5f -> %.5f do começo)" % [i, last / start, now / start]
		elif (now > asked * 1.001 if out else now < asked * 0.999):
			wrong = "quadro %d passa do pedido (%.5f, pedido %.5f)" % [i, now / start, asked / start]
		last = now
		if wrong != "" or v.camera.level == v.camera.goal and v.camera.route.is_empty():
			break
	check(wrong == "" and absf(last / asked - 1.0) < 0.002, "nível %.2f, foco %s, sobre %s, %d cliques %s: %s" % [level, body, what, clicks, "para fora" if out else "para dentro", wrong if wrong != "" else "parou em %.4f do pedido" % (last / asked)])


func _sweep(bodies: Array, step: float, clicks: Array) -> void:
	var v = (await _with_craft())[0]
	var met := {}
	for body in bodies:
		Kit.put(v, 1.0, body)
		var level: float = maxf(0.0, ceilf(v.camera.floor_level() / step) * step)
		while level <= 4.0001:
			Kit.put(v, minf(level, 4.0), body)
			var targets := _targets(v)
			for what in targets:
				met[what] = true
				for many in clicks:
					_gesture(v, minf(level, 4.0), body, what, targets[what], many, false)
			for many in clicks:
				_gesture(v, minf(level, 4.0), body, "vazio", targets.vazio, many, true)
			level += step
	for kind in ["corpo", "lua", "estrela", "universo", "marcador", "nave", "vazio"]:
		check(met.has(kind) or bodies.size() == 1, "a varredura passou por %s" % kind)
	await _drop(v)


## Aproximar nunca afasta e afastar nunca aproxima, quadro a quadro, de ponta a ponta, esteja o que estiver sob o ponteiro.
func test_no_frame_of_a_click_goes_the_other_way() -> void:
	await _sweep(["home_p3", "home_p6"], 0.05, [1])


func test_no_frame_of_a_long_spin_goes_the_other_way() -> void:
	await _sweep(["home_p4", "home_p5_m1"], 0.2, [9])


func _with_craft() -> Array:
	var v = await _view()
	var maker := Craft.new()
	maker.tree = tree
	maker._send(v, Sample.lights(v.now_ms))
	var ask: Callable = v.data.fetch
	v.data.fetch = func(path: String) -> Dictionary: # a leitura seguinte do céu não apaga a nave do teste
		return {"status": 500} if path.contains("voyages") else await ask.call(path)
	v.step(Kit.DT)
	return [v, v.data.crafts[0].id]


## Quem segue uma nave e roda para dentro sobre outra coisa larga a nave inteira; em nenhum quadro a vista anda para trás.
func test_the_wheel_over_another_body_lets_the_craft_go() -> void:
	var made: Array = await _with_craft()
	var v = made[0]
	var tried := 0
	for level in [1.2, 1.6, 2.0, 2.1, 2.2, 2.4, 2.55, 3.0]:
		Kit.put(v, level, "home_p3")
		for what in _targets(v):
			v.release_craft()
			for f in 90: # o deslize de antes se desfaz
				Kit.put(v, level, "home_p3")
			var at: Vector2 = _targets(v).get(what, Vector2(2.0, 2.0))
			var other: Dictionary = v._under(at)
			v.follow_craft(made[1])
			check(v.camera.follow.is_valid(), "segue a nave")
			_gesture(v, level, "", what, at, 1, false)
			eq(v.tracking.is_empty(), not other.is_empty(), "nível %.2f, sobre %s: larga a nave só quando há outro alvo" % [level, what])
			eq(v.camera.follow.is_valid(), not v.tracking.is_empty(), "nível %.2f, sobre %s: a nave e a câmera se soltam juntas" % [level, what])
			tried += 1 if v.tracking.is_empty() else 0
	check(tried > 1, "e soltou onde havia outro alvo (%d)" % tried)
	v.release_craft()
	Kit.put(v, 2.05, "home_p3")
	v.follow_craft(made[1])
	v.step(Kit.DT)
	_now[0] += 5.0
	var at: Vector2 = v.bodies.on_screen["home_p6"].at
	for i in 60:
		_now[0] += 0.1
		v._button(_wheel(at, false))
		for f in 4:
			v.step(Kit.DT)
	for i in 240:
		v.step(Kit.DT)
	eq([v.model.body_id, v.tracking, v.camera.follow.is_valid()], ["home_p6", {}, false], "o foco é o planeta apontado, e a nave ficou")
	check(v.bodies.on_screen["home_p6"].at.distance_to(v.hud.size * 0.5) < 3.0, "no meio da tela (%s)" % v.bodies.on_screen["home_p6"].at)
	for leave in [func() -> void: v.go_home(), func() -> void: v.go_level(2.0), func() -> void: v.go_to({"kind": "body", "id": "home_p4"}), func() -> void: v.go_here()]:
		Kit.put(v, 1.5, "home_p3")
		v.follow_craft(made[1])
		leave.call()
		eq([v.tracking, v.camera.follow.is_valid()], [{}, false], "toda viagem solta os dois")
	await _drop(v)


## O alvo vale pelo gesto: a mão pode tremer; num gesto novo, vale o que está embaixo agora; teclas não o herdam.
func test_the_target_lasts_as_long_as_the_gesture() -> void:
	var v = await _view()
	Kit.put(v, 2.2, "home_p3")
	_now[0] += 5.0
	var first: Vector2 = v.bodies.on_screen["home_p6"].at
	var other: Vector2 = v.bodies.on_screen["home_p7"].at
	v._button(_wheel(first, false))
	_now[0] += 0.1
	v._button(_wheel(first + Vector2(40.0, 25.0), false))
	eq(v.camera.aim.get("body", ""), "home_p6", "a mão tremeu 47 px no mesmo gesto: o alvo fica")
	_now[0] += 5.0
	v._button(_wheel(other, false))
	eq(v.camera.aim.get("body", ""), "home_p7", "gesto novo sobre outro: é o outro")
	_now[0] += 5.0
	v.zoom(-1.0)
	eq(v.camera.aim, {}, "a tecla aproxima do que está em foco")
	await _drop(v)


## Uma puxada, um segundo de pausa, outra: o planeta apontado sai de baixo do ponteiro parado e outro passa ali, e a roda ainda chega a ele.
func test_pauses_of_a_second_still_reach_the_planet() -> void:
	var v = await _view()
	var tried := 0
	var crossed := 0
	for level in [2.2]:
		Kit.put(v, level, "home_p3")
		for id in ["home_p6", "home_p7"]:
			for f in 90:
				Kit.put(v, level, "home_p3")
			if not v.bodies.on_screen.has(id):
				continue
			var at: Vector2 = v.bodies.on_screen[id].at
			if id == "home_p3" or v.pick(at).get("id", "") != id or v._under(at).is_empty():
				continue
			tried += 1
			_now[0] += 5.0
			for i in 30:
				if v.model.body_id == id:
					break
				_now[0] += 1.0
				var under: Dictionary = v.pick(at)
				if i > 0 and under.get("kind", "") == "body" and under.id != id:
					crossed += 1
				v._button(_wheel(at, false))
				eq(v.hovered.get("id", ""), id, "o destaque é o alvo, e não o que passou por baixo")
				v._unhandled_input(_pan(at, Vector2(1.0, 0.0)))
				for f in 60:
					v.step(Kit.DT)
			eq(v.model.body_id, id, "do nível %.1f, com pausas de 1 s" % level)
	check(tried == 2 and crossed > 0, "vários planetas (%d), e outro passou por baixo (%d)" % [tried, crossed])
	Kit.put(v, 2.2, "home_p3")
	_now[0] += 5.0
	v._button(_wheel(v.bodies.on_screen["home_p6"].at, false))
	_now[0] += 1.0
	v._button(_wheel(v.bodies.on_screen["home_p7"].at, false))
	eq([v.camera.aim.get("body", ""), v.hovered.get("id", "")], ["home_p7", "home_p7"], "mexeu o ponteiro de verdade: escolhe de novo")
	await _drop(v)


func _pan(at: Vector2, delta: Vector2) -> InputEventPanGesture:
	var out := InputEventPanGesture.new()
	out.position = at
	out.delta = delta
	return out


func test_the_wheel_reaches_another_universe_from_the_top() -> void:
	var v = await _view()
	Kit.put(v, Scale.MULTIVERSE, "home_p3")
	var ours: String = v.model.universe_id
	var id := ""
	for other in v.multiverse.seen:
		if other != ours and v.multiverse.seen[other].show >= 0.25 and v.pick(v.multiverse.seen[other].at).get("id", "") == other:
			id = other
	check(id != "", "há outra bolha na tela")
	var at: Vector2 = v.multiverse.seen[id].at
	for i in 12:
		_now[0] += 0.1
		v._button(_wheel(at, false))
		for f in 6:
			v.step(Kit.DT)
	eq(v.model.universe_id, id, "a roda entra nela")
	check(v.camera.level < Scale.MULTIVERSE, "e aproxima (%.2f)" % v.camera.level)
	check(v.hud.here_button.visible, "com a volta à vista")
	await _drop(v)


## Passando pelo nível da troca o foco vira o que estava sob o ponteiro, venha de onde vier.
func test_the_target_under_the_pointer_becomes_the_focus_on_the_way_down() -> void:
	var v = await _view()
	for case in [[2.2, v.bodies, "on_screen", "home_p4", 2.0], [2.62, v.heavens, "seen", "s-hole", 2.5]]:
		Kit.put(v, case[0], "home_p6")
		var seen: Dictionary = case[1].get(case[2])
		check(seen.has(case[3]), "%s está na tela" % case[3])
		if not seen.has(case[3]):
			continue
		var at: Vector2 = seen[case[3]].at
		for i in 40:
			_now[0] += 0.1
			v._button(_wheel(at, false))
			for f in 25:
				v.step(Kit.DT)
				await tree.process_frame if i % 8 == 0 and f == 0 else null
			var there: bool = case[3] in [v.model.body_id, v.model.system_id]
			check(there or v.camera.level >= case[4], "nível %.2f: não passa da troca com o foco velho" % v.camera.level)
			if there:
				break
		check(case[3] in [v.model.body_id, v.model.system_id], "%s vira o foco" % case[3])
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


func test_the_gamepad_zooms_and_climbs() -> void:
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
	v._unhandled_input(_pad_button(JOY_BUTTON_LEFT_SHOULDER))
	_go(v)
	eq(v.camera.level, Scale.SYSTEM, "e LB sobe um degrau")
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


## Em 3ª pessoa a roda é a de sempre: sem aceleração, só com a sensibilidade das Opções.
func test_the_wheel_behind_the_character_does_not_accelerate() -> void:
	var rig := _rig("World", 40.0)
	rig.set_mode(rig.THIRD)
	rig.third_scale = 1.0
	var steps: Array = []
	for i in 3:
		var before: float = rig.third_scale
		rig._unhandled_input(_wheel(Vector2.ZERO, false))
		steps.append(snappedf(rig.third_scale / before, 0.001))
	eq(steps, [0.85, 0.85, 0.85], "o mesmo passo, por mais depressa que gire")
	PlayPrefs.zoom_scale = 2.0
	rig.third_scale = 1.0
	rig._unhandled_input(_wheel(Vector2.ZERO, true))
	PlayPrefs.reset()
	check(absf(rig.third_scale - 1.18 * 1.18) < 0.001, "a sensibilidade vale (%.3f)" % rig.third_scale)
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
	eq(Text.gases({"gases": [{"gas": "O2", "share": 0.21}, {"gas": "N2", "share": 0.78}]}), "nitrogênio 78%, oxigênio 21%", "o ar, do que há mais ao que há menos")
	await _drop(v)


## Com um personagem conduzido (#1377 dará o acesso), a ficha tem uma lista do que PODE dizer; campo novo não passa sozinho.
func test_the_card_of_who_drives_someone_only_says_what_the_eye_sees() -> void:
	var v = await _view()
	v.host.character = true
	var may := ["Cor", "Brilho", "Tamanho no céu", "Pouso", "Mais", "Aqui"]
	var asked: Array = v.model.system.order.map(func(id: String) -> Dictionary: return {"kind": "body", "id": id})
	asked.append_array(v.data.neighbours.map(func(s: Dictionary) -> Dictionary: return {"kind": "star", "id": s.id}))
	asked.append_array(v.data.universes.map(func(u: Dictionary) -> Dictionary: return {"kind": "universe", "id": u.id}))
	asked.append_array(v.data.incursions.map(func(i: Dictionary) -> Dictionary: return {"kind": "body", "id": "incursion:" + i.id}))
	check(asked.size() > 20, "corpos, estrelas, universos e incursões (%d)" % asked.size())
	var bright := 0
	for what in asked:
		v.hud.card.show_for(what)
		var rows: Array = v.hud.card._rows.get_children()
		for i in range(0, rows.size(), 2):
			check(rows[i].text in may, "%s: '%s' não vem de graça" % [what.id, rows[i].text])
		var text: String = v.hud.card.text()
		check(v.hud.card._kind.text in ["Astro no céu", "Outro universo"], "%s: nem o tipo (%s)" % [what.id, v.hud.card._kind.text])
		check(text.contains(NakedEye.UNKNOWN) or text.contains("onde você está"), "%s: diz que não se sabe mais" % what.id)
		check(not text.contains("impossível") and not text.contains(" K") and not text.contains("°C"), "%s: %s" % [what.id, text])
		bright += 1 if text.contains("Cor") else 0
	check(bright > 2, "e há o que se vê a olho nu (%d)" % bright)
	Kit.put(v, v.camera.BODY_FLOOR, "home_p6")
	v.zoom(-1.0)
	eq(v.hud._hint.text, NakedEye.NO_LANDING + ".", "nem o fim da descida conta o motivo")
	check(not v.hud._measure.text.contains("asos"), "nem o título diz que é gasoso (%s)" % v.hud._measure.text)
	await _drop(v)


## Interface em 160%: a tela tem 1000 × 562 pontos.
func test_the_arrow_and_the_way_fit_beside_the_card_on_a_big_interface() -> void:
	var v = await _view()
	v.hud.set_anchors_preset(Control.PRESET_TOP_LEFT)
	v.hud.size = Vector2(1000.0, 562.0)
	for level in [0.8, 1.0, 1.3, 1.7]:
		for yaw in 12:
			v.camera.yaw_goal = yaw * TAU / 12.0
			v.camera.user_yaw = v.camera.yaw_goal
			Kit.put(v, level, "home_p6")
			v.hud.card.show_for({"kind": "body", "id": "home_p6"})
			v.hud.follow(0.0)
			if v.hud.marker_box.has_area():
				check(not v.hud.marker_box.intersects(v.hud.card.get_rect()), "nível %.1f, giro %d: a seta não fica atrás da ficha" % [level, yaw])
				check(not v.hud.marker_box.intersects(v.hud._ladder.get_rect()), "nem da escada")
	var steps := [["Mapa", 0], ["Um planeta de nome comprido", 1], ["Um sistema de nome comprido", 2], ["Uma galáxia de nome comprido", 4], ["Multiverso", 5]]
	var wide := func(t: String) -> float: return t.length() * 8.0
	eq(Hud.fit_path(steps, 1, 5000.0, wide), steps, "cabendo, sai inteiro")
	for rung in [0, 1, 2, 4, 5]:
		var out: Array = Hud.fit_path(steps, rung, 400.0, wide)
		check(wide.call(Hud.JOIN.join(out.map(func(step: Array) -> String: return step[0]))) <= 400.0, "degrau %d: cabe" % rung)
		check(out.any(func(step: Array) -> bool: return step[1] == rung) and out.any(func(step: Array) -> bool: return step[0] == "…"), "degrau %d: o de agora fica, com o corte à vista (%s)" % [rung, out])
	await _drop(v)
