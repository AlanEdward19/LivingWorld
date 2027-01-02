extends "res://tests/test_base.gd"
## #1308: o esquema de controles aprovado, situação por situação: jogando, na briga, em casa, observando, no controle, e quem já tinha trocado teclas.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const OptionsScreen := preload("res://Scenes/menu/options_screen.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const ActionMenu := preload("res://Scenes/action_menu.gd")
const PadMenus := preload("res://Scenes/pad_menus.gd")
const Player := preload("res://tests/test_player_menu_1189.gd")
const T := preload("res://tests/test_inspector.gd")
const PATH := "user://test-controls-1308.cfg"


func _event(code: int, down := true, echo := false) -> InputEvent:
	if code >= PlayPrefs.PAD_CODE:
		var button := InputEventJoypadButton.new()
		button.button_index = (code - PlayPrefs.PAD_CODE) as JoyButton
		button.pressed = down
		return button
	if code >= PlayPrefs.MOUSE_CODE:
		var click := InputEventMouseButton.new()
		click.button_index = (code - PlayPrefs.MOUSE_CODE) as MouseButton
		click.pressed = down
		click.position = tree.root.get_visible_rect().size / 2.0 # no meio da cena, longe dos painéis
		return click
	var key := InputEventKey.new()
	key.keycode = code as Key
	key.pressed = down
	key.echo = echo
	return key


## Um evento pelo caminho do jogo: a moldura vê o aparelho, a janela aberta, o corpo, a câmera e por fim os atalhos.
func _send(app: Node, event: InputEvent) -> void:
	tree.root.push_input(event, true) # #1446: a posição de `_event` é a da vista; sem isto a escala da interface que outro teste deixou a desloca
	await tree.process_frame


func _tap(app: Node, code: int) -> void:
	await _send(app, _event(code))
	await _send(app, _event(code, false))


## #1446: a primeira foto do mundo já chegou, como em todo jogo aberto (`session.gd`). O transporte de mentira não a manda: a tela de entrada ficava
## por cima de tudo, voltava a cada aviso de conexão e levava o clique.
func _shown(app: Node) -> void:
	app.session.first_snapshot = true
	app.loading.visible = false


func _playing() -> Array:
	var suite = Player.new()
	suite.tree = tree
	var made: Array = await suite._play()
	_shown(made[0])
	return made


func _end(made: Array) -> void:
	made[0].queue_free()
	await tree.process_frame


# --- jogando ------------------------------------------------------------------------------------------------------------------------------------


func test_tab_opens_one_window_with_everything_about_who_i_am() -> void:
	var made := await _playing()
	var app = made[0]
	var window = app.player_frame.person
	await _tap(app, KEY_TAB)
	eq([window.visible, window.tab], [true, "backpack"], "Tab abre")
	for id in ["goals", "favors", "career", "life", "card", "backpack"]:
		await _tap(app, KEY_E)
		eq(window.tab, id, "E passa à aba seguinte")
		check(window.pages[id].is_visible_in_tree(), "%s à vista" % id)
	await _tap(app, KEY_Q)
	eq(window.tab, "card", "Q volta")
	await _tap(app, KEY_TAB)
	eq(window.visible, false, "Tab fecha")
	await _tap(app, KEY_TAB)
	eq([window.visible, window.tab], [true, "card"], "e reabre na última aba")
	await _tap(app, KEY_ESCAPE)
	eq([window.visible, app.pause_menu.is_open()], [false, false], "Esc fecha a janela, não abre a pausa")
	await _end(made)


func test_the_window_offers_only_what_exists_now_and_takes_items_off_the_queue() -> void:
	var made := await _playing()
	var app = made[0]
	var hud = app.player_hud
	var window = app.player_frame.person
	hud.free_will = null
	hud.toggle_tab()
	eq(window.actions.get_children().map(func(b): return String(b.name)), ["powers"], "sozinha: só ganhar ou perder um poder")
	hud.toggle_tab()
	hud.housemates = [{"id": 9, "name": "Rafael"}]
	hud.free_will = true
	hud.full_possession = true
	hud.toggle_tab()
	var names: Array = window.actions.get_children().map(func(b): return String(b.name))
	for id in ["switch", "free_will", "mind"]:
		check(id in names, "%s no alto: %s" % [id, names])
	made[1].on("POST /players/p-1/queue/1/cancel", {"status": 200, "body": {}})
	app.player_frame.set_queue([{"label": "Comer"}, {"label": "Dormir"}])
	eq(window.queue_row.get_children().map(func(c): return c.text), ["Fila:", "Comer  ✕", "Dormir  ✕"], "a fila, cada uma com o seu ✕")
	app.player_frame.set_queue([])
	eq(window.queue_row.visible, false, "sem fila, sem linha")
	await _end(made)


func test_the_place_wheel_brings_buying_and_walls_only_at_home_and_never_on_a_tap() -> void:
	var made := await _playing()
	var hud = made[0].player_hud
	var offer := [{"text": "Cama: Dormir", "kind": "bed", "id": 3, "verb": "sleep", "resource": -1}]
	hud.frame.set_hint_context(true, false)
	hud.building_id = -1
	eq(hud.place_entries(offer).size(), 1, "na rua, só o que está ao alcance")
	var many: Array = range(12).map(func(i): return {"text": str(i), "kind": "bed", "id": i, "verb": "v%d" % i, "resource": -1})
	hud.building_id = 4
	hud.home_building = 4
	check(hud.place_entries(many).slice(0, 7).any(func(e): return e.verb == "walls"), "com muita coisa em volta, ainda na primeira página")
	hud.home_building = 9
	eq(hud.place_entries(offer).map(func(e): return e.verb), ["sleep", "walls"], "na casa dos outros, só as paredes")
	hud.home_building = 4
	eq(hud.place_entries(offer).map(func(e): return e.verb), ["sleep", "shop", "walls"], "na sua, comprar também")
	eq(offer.size(), 1, "a lista do toque não muda")
	var asked := [0, 0]
	hud.buy_requested.connect(func(): asked[0] += 1)
	hud.walls_cycled.connect(func(): asked[1] += 1)
	await hud.interact({"text": "", "kind": hud.PLACE_KIND, "id": 4, "verb": "shop", "resource": -1})
	await hud.interact({"text": "", "kind": hud.PLACE_KIND, "id": 4, "verb": "walls", "resource": -1})
	eq(asked, [1, 1], "a tela atende as duas")
	await _end(made)


func test_retired_keys_do_nothing_and_say_where_it_went_three_times_at_most() -> void:
	var made := await _playing()
	var app = made[0]
	app.settings = GameSettings.new()
	app.settings.path = PATH
	for i in 5:
		await _tap(app, KEY_I)
	eq(app.player_frame.person.visible, false, "I não abre mais nada")
	check(app.toasts.history.any(func(t): return "A mochila agora é Tab." in str(t)), "e avisa: %s" % [app.toasts.history])
	eq(int(app.settings.retired_told[KEY_I]), 3, "no máximo três vezes")
	var menu := [false]
	app.menu_requested.connect(func(): menu[0] = true)
	await _tap(app, KEY_F10)
	eq(menu[0], false, "F10 não sai do mundo")
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))
	await _end(made)


func test_the_right_button_is_only_the_guard_and_a_held_strike_key_does_not_repeat() -> void:
	var rig := CameraRig.new()
	rig.set_mode(rig.THIRD)
	rig.cursor_captured = false
	var move := InputEventMouseMotion.new()
	move.relative = Vector2(80, 0)
	move.button_mask = MOUSE_BUTTON_MASK_RIGHT
	var before: float = rig.yaw
	rig._player_input(move)
	eq(rig.yaw, before, "cursor solto: arrastar com o direito não gira a câmera")
	rig.free()
	PlayPrefs.use(1.0, false, 1.0, {"strike": KEY_K})
	check(PlayPrefs.down(_event(KEY_K), "strike") and not PlayPrefs.down(_event(KEY_K, true, true), "strike"), "a repetição da tecla segurada não é outro golpe")


func test_camera_tap_and_hold() -> void:
	var rig := CameraRig.new()
	tree.root.add_child(rig)
	rig.set_mode(rig.THIRD)
	var side: float = rig.ots_side
	rig._player_input(_event(KEY_C))
	await tree.create_timer(0.35).timeout
	rig._player_input(_event(KEY_C, false))
	eq([rig.mode, rig.ots_side != side], [rig.THIRD, true], "segurar C troca o ombro e não a câmera")
	rig._player_input(_event(KEY_C))
	rig._player_input(_event(KEY_C, false))
	eq(rig.mode, rig.FIRST, "o toque troca a câmera")
	rig.free()


func test_the_window_stays_whole_on_the_screen_in_every_tab() -> void:
	var made := await _playing()
	var app = made[0]
	var window = app.player_frame.person
	window.toggle("backpack")
	for id in window.pages:
		if window.pages[id] is VBoxContainer:
			for i in 40:
				window._line(window.pages[id], "linha", 15, Color.WHITE)
		window.show_tab(id)
		for i in 4:
			await tree.process_frame
		check(window.get_viewport_rect().encloses(window.get_global_rect()), "%s cabe: %s" % [id, window.get_global_rect()])
	window.close()
	await _end(made)


func test_pinning_the_card_is_the_choice_and_not_what_the_screen_shows() -> void:
	var frame := PlayerFrame.new()
	tree.root.add_child(frame)
	var kept := [false]
	frame.focus.rest_wanted = func() -> bool: return not kept[0]
	frame.focus.keep_open = func(open: bool) -> void: kept[0] = open
	frame.focus.greet()
	eq([frame.focus.card_open(), frame.focus.pinned()], [true, false], "a apresentação mostra tudo, mas ninguém fixou")
	frame.focus.pin(true)
	frame.focus._calm()
	eq([frame.focus.card_open(), frame.focus.pinned()], [true, true], "fixada, fica")
	frame.focus.pin(false)
	eq(frame.focus.card_open(), false)
	frame.queue_free()


# --- as dicas ------------------------------------------------------------------------------------------------------------------------------------


func test_the_strip_never_shows_more_than_four_and_follows_the_moment_and_the_device() -> void:
	var frame := PlayerFrame.new()
	tree.root.add_child(frame)
	for state in [[false, false, ""], [true, false, ""], [false, true, ""], [false, false, "fly"], [false, false, "busy"]]:
		frame.set_hint_context(state[0], state[1], state[2])
		check(frame.hints.text.split("   ").size() <= 4, frame.hints.text)
	frame.set_hint_context(false, false, "fly")
	eq(frame.hints.text, "WASD andar   Espaço subir   Ctrl descer   ? ajuda")
	frame._input(_event(PlayPrefs.PAD_CODE + JOY_BUTTON_A))
	eq(frame.hints.text, "Analógico andar   A subir   B descer   Start ajuda", "o controle foi o último usado")
	frame._input(_event(KEY_W))
	check("WASD" in frame.hints.text, "de volta ao teclado")
	frame.queue_free()


# --- quem já tinha trocado teclas ------------------------------------------------------------------------------------------------------------------


func _old_file(bindings: Dictionary, version := 2) -> Object:
	var file := ConfigFile.new()
	file.set_value("progress", "has_played", true)
	file.set_value("controls", "bindings", bindings)
	file.set_value("controls", "keys_version", version)
	file.save(PATH)
	return GameSettings.load_from(PATH)


func test_what_the_player_had_swapped_stays_and_the_notice_says_what_moved() -> void:
	var settings = _old_file({"goals": KEY_K, "strike": KEY_F, "interact": KEY_TAB})
	eq([settings.bindings.goals, settings.bindings.strike, settings.bindings.interact], [KEY_K, KEY_F, KEY_TAB], "as três escolhas valem")
	for id in ["charge", "person_menu"]:
		check(settings.bindings.has(id) and settings.bindings[id] != KEY_NONE, "%s foi para uma livre" % id)
	settings.apply(null)
	var said: String = settings.tell_keys()
	check("«%s» foi para" % PlayPrefs.action_name("charge") in said and "«%s» foi para" % PlayPrefs.action_name("person_menu") in said, said)
	eq(settings.tell_keys(), "", "uma vez só")
	var again = GameSettings.load_from(PATH)
	eq([again.keys_changed, again.bindings_before], [false, {"goals": KEY_K, "strike": KEY_F, "interact": KEY_TAB}], "e as trocas de antes ficam guardadas")
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))


func test_going_back_to_the_old_keys_brings_them_all_and_respects_the_swaps() -> void:
	var back := PlayPrefs.with_old_keys({"goals": KEY_K, "strike": KEY_O})
	eq([back.backpack, back.goals, back.strike, back.get("career")], [KEY_I, KEY_K, KEY_O, null], "a de antes, a trocada, e a que o jogador ocupou não volta por cima")
	PlayPrefs.use(1.0, false, 1.0, back)
	for id in PlayPrefs.OLD_KEYS:
		if id != "goals" and id != "career":
			eq(PlayPrefs.code(id), KEY_NONE if PlayPrefs.OLD_KEYS[id] in PlayPrefs.TIME_KEYS else PlayPrefs.OLD_KEYS[id], id) # #1452: F1 a F7 são do tempo
	for a in PlayPrefs.ACTIONS:
		for b in PlayPrefs.ACTIONS:
			check(PlayPrefs.code(a[0]) == KEY_NONE or PlayPrefs.code(a[0]) != PlayPrefs.code(b[0]) or not PlayPrefs.clash(a[0], b[0]), "%s e %s disputam" % [a[0], b[0]])
	eq(PlayPrefs.retired(KEY_I, false), "", "quem as tem de volta não é avisado")


func test_the_notice_shows_once_and_the_button_gives_the_old_keys_back() -> void:
	var made := await _playing()
	var app = made[0]
	app.settings = _old_file({})
	app.keys_notice.offer()
	eq([app.keys_notice.visible, app.modal.active], [true, true], "o aviso é uma janela")
	app.keys_notice.old_button.pressed.emit()
	eq([app.keys_notice.visible, PlayPrefs.code("backpack")], [false, KEY_I], "e devolve as teclas")
	await _tap(app, KEY_I)
	eq(app.player_frame.inventory_open(), true, "I abre a mochila de novo")
	app.keys_notice.offer()
	eq(app.keys_notice.visible, false, "o aviso não volta")
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))
	await _end(made)


# --- as Opções -----------------------------------------------------------------------------------------------------------------------------------


func test_every_action_can_be_swapped_on_the_keyboard_the_mouse_and_the_controller() -> void:
	var screen := OptionsScreen.new()
	screen.settings = GameSettings.new()
	screen.settings.path = PATH
	tree.root.add_child(screen)
	screen.show_tab(screen.CONTROLS)
	for action in PlayPrefs.ACTIONS:
		check(screen.key_buttons.has(action[0]), "%s no teclado" % action[0])
	for action in PlayPrefs.PAD:
		check(screen.pad_buttons.has(action[0]), "%s no controle" % action[0])
	screen.listen("dodge")
	tree.root.push_input(_event(PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_XBUTTON1))
	eq(screen.settings.bindings, {"dodge": PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_XBUTTON1}, "o botão lateral do mouse")
	screen.listen("jump", true)
	tree.root.push_input(_event(KEY_K))
	eq(screen.listening, "jump", "esperando o controle, o teclado não conta")
	tree.root.push_input(_event(PlayPrefs.PAD_CODE + JOY_BUTTON_X))
	eq(screen.settings.pad_bindings, {"jump": PlayPrefs.PAD_CODE + JOY_BUTTON_X, "interact": PlayPrefs.PAD_CODE + JOY_BUTTON_A}, "no controle as duas trocam")
	screen.listen("backpack")
	tree.root.push_input(_event(KEY_I))
	eq(screen.settings.bindings.backpack, KEY_I, "um atalho direto")
	screen.clear_buttons.backpack.pressed.emit()
	check(not screen.settings.bindings.has("backpack"), "e o ✕ o tira")
	screen.listen("watch_act")
	tree.root.push_input(_event(KEY_R))
	check(not screen.settings.bindings.has("power"), "observando, o R não disputa com o poder de quem joga")
	screen.free()
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))


# --- o controle -----------------------------------------------------------------------------------------------------------------------------------


func test_the_controller_does_what_the_keyboard_does() -> void:
	var made := await _playing()
	var app = made[0]
	var transport = made[1]
	var pad := func(button: int) -> int: return PlayPrefs.PAD_CODE + button
	for route in ["jump", "block", "dodge"]:
		transport.on("POST /players/p-1/%s" % route, {"status": 200, "body": {"playerId": "p-1", "npcId": 7, "x": 5, "y": 5}})
	await _tap(app, pad.call(JOY_BUTTON_A))
	eq(transport.count_calls("POST /players/p-1/jump"), 1, "A pula")
	eq(PlayerFrame.wheel_title(3), "O que fazer\nA escolhe · B fecha", "a roda fala do controle")
	await _tap(app, pad.call(JOY_BUTTON_BACK))
	eq([app.player_frame.person.visible, PadMenus.is_on()], [true, true], "Select abre a janela, e A e B são do menu")
	await _tap(app, pad.call(JOY_BUTTON_RIGHT_SHOULDER))
	eq(app.player_frame.person.tab, "goals", "RB troca a aba")
	await _tap(app, pad.call(JOY_BUTTON_B))
	eq([app.player_frame.person.visible, PadMenus.is_on()], [false, false], "B fecha, e os dois voltam ao corpo")
	eq(transport.count_calls("POST /players/p-1/dodge"), 0, "sem esquivar")
	await _tap(app, pad.call(JOY_BUTTON_B))
	eq(transport.count_calls("POST /players/p-1/dodge"), 1, "B esquiva")
	var mode: String = app.rig.mode
	await _tap(app, pad.call(JOY_BUTTON_RIGHT_STICK))
	check(app.rig.mode != mode, "R3 troca a câmera")
	await _tap(app, pad.call(JOY_BUTTON_DPAD_UP))
	eq(transport.count_calls("POST /players/p-1/speed"), 1, "o direcional muda o tempo")
	await _tap(app, pad.call(JOY_BUTTON_START))
	eq(app.pause_menu.is_open(), true, "Start abre o menu")
	await app.pause_menu.close()
	await _end(made)


# --- observando ----------------------------------------------------------------------------------------------------------------------------------


func test_watching_the_same_keys_act_on_the_world() -> void:
	var app = await T.make_app(tree, T.transport())
	await _tap(app, KEY_TAB)
	eq([app.world_window.visible, app.list_panel.visible], [true, true], "Tab abre o mundo, nas pessoas")
	for id in ["stories", "city", "time"]:
		app.world_window.show_tab(id)
		eq(app.list_panel.visible, false, "cada aba no seu lugar")
		eq(app.world_window.tab_buttons.values().filter(func(b): return b.button_pressed).size(), 1, "uma aba acesa por vez")
	await _tap(app, KEY_TAB)
	eq(app.world_window.visible, false, "Tab fecha")
	await _tap(app, KEY_C)
	check(app.observer_menu.is_open(), "C abre as camadas")
	eq(app.observer_menu.popup.get_item_text(0), "Ver por dentro (raio-x)", "direto: abrir e escolher")
	app.observer_menu.popup.hide()
	await tree.process_frame
	await app.select_npc(7)
	await _tap(app, KEY_F)
	check(app.director.active(), "F segue")
	await _tap(app, KEY_F)
	check(not app.director.active(), "e para de seguir")
	await _send(app, _event(KEY_SPACE))
	await tree.create_timer(0.35).timeout
	await _send(app, _event(KEY_SPACE, false))
	eq(app.director.watching, true, "segurar Espaço só assiste")
	await _tap(app, KEY_ESCAPE)
	app.queue_free()


func test_watching_the_wheel_changes_floors_and_right_drag_only_pans() -> void:
	var rig := CameraRig.new()
	var asked: Array = []
	rig.floor_wheel = func(step: int) -> bool: asked.append(step); return true
	var wheel := _event(PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_WHEEL_UP)
	wheel.shift_pressed = true
	var zoom: float = rig._zoom_goal
	rig._unhandled_input(wheel)
	eq([asked, rig._zoom_goal], [[1], zoom], "Shift + roda sobe um andar, sem zoom")
	wheel.shift_pressed = false
	rig._unhandled_input(wheel)
	check(rig._zoom_goal < zoom, "sem Shift, aproxima")
	var drag := InputEventMouseMotion.new()
	drag.relative = Vector2(60, 0)
	drag.button_mask = MOUSE_BUTTON_MASK_RIGHT
	var yaw: float = rig.yaw
	var at: Vector3 = rig.target
	rig._unhandled_input(drag)
	check(rig.yaw == yaw and rig.target != at, "o direito move")
	drag.button_mask = MOUSE_BUTTON_MASK_MIDDLE
	at = rig.target
	rig._unhandled_input(drag)
	check(rig.yaw != yaw and rig.target == at, "a roda apertada gira")
	rig._unhandled_input(_event(KEY_E))
	check(rig.target == at, "E não mexe na câmera")
	rig.free()


## A contagem que o dono aprovou na #1308 (15 teclas em cada situação, 9 letras no total), mais o que ele pediu depois: a barra, o mapa, o celular, construir e a
## posição de combate (#1446: o Q, que só quem observa usava).
func test_the_count_of_keys_stays_low() -> void:
	var letters := {}
	for where in [PlayPrefs.PLAY, PlayPrefs.WATCH]:
		var keys := {KEY_ESCAPE: true, KEY_0: true} # o menu, e os números como uma só; #1452: as teclas F do tempo também
		for action in PlayPrefs.ACTIONS:
			var code := int(action[2])
			if code == KEY_NONE or code >= PlayPrefs.MOUSE_CODE or not action[3] in [where, PlayPrefs.BOTH]:
				continue
			keys[KEY_0 if code >= KEY_0 and code <= KEY_9 else (KEY_F1 if code >= KEY_F1 and code <= KEY_F12 else code)] = true
			if code >= KEY_A and code <= KEY_Z:
				letters[code] = true
		check(keys.size() <= (21 if where == PlayPrefs.PLAY else 16), "%s: %d teclas" % [where, keys.size()])
	eq(letters.size(), 12, "letras: W A S D Q E R F C e, abrindo direto, M (mapa), T (celular) e B (construir)")
	check(not letters.has(KEY_N) and not letters.has(KEY_H), "N e H não são de fábrica: o dono as acha ruins de alcançar")


func test_the_floor_has_arrows_on_screen_only_for_who_watches() -> void:
	var stage := preload("res://Scenes/interior_stage.gd").new()
	tree.root.add_child(stage)
	stage.active = true
	stage.interior_view.floor_count = 2
	stage.interior_view.current_floor = 0
	stage._update_floor_label()
	stage.dock_floor_label(null)
	eq([stage.floor_buttons[1].visible, stage.floor_buttons[1].disabled, stage.floor_buttons[-1].disabled], [true, false, true], "observando: sobe, e não há onde descer")
	stage.dock_floor_label({"left": 12.0, "right": -12.0, "bottom": -80.0})
	eq(stage.floor_buttons[1].visible, false, "quem joga troca de andar pela escada")
	stage.active = false
	stage.free()


func test_buying_with_the_controller() -> void:
	var suite = preload("res://tests/test_buy_mode.gd").new()
	suite.tree = tree
	var made: Array = await suite._mode()
	var mode = made[0]
	await mode.open()
	var facing: int = mode.facing
	await _tap(null, PlayPrefs.PAD_CODE + JOY_BUTTON_RIGHT_SHOULDER)
	check(mode.facing != facing, "RB gira")
	await _tap(null, PlayPrefs.PAD_CODE + JOY_BUTTON_LEFT_SHOULDER)
	eq(mode.facing, facing, "LB desgira")
	PlayPrefs.on_pad = true
	var stick := InputEventJoypadMotion.new()
	stick.axis = JOY_AXIS_LEFT_X
	stick.axis_value = 1.0
	await _send(null, stick)
	var from: Vector2 = mode._aim(0.0)
	check(mode._aim(0.1).x > from.x, "o analógico leva a mira")
	await _tap(null, PlayPrefs.PAD_CODE + JOY_BUTTON_B)
	eq(mode.is_open, false, "B cancela e fecha")
	mode.get_parent().queue_free()
	await tree.process_frame


func _axis(axis: int, value: float) -> InputEventJoypadMotion:
	var motion := InputEventJoypadMotion.new()
	motion.axis = axis as JoyAxis
	motion.axis_value = value
	return motion


## Revisão da #1421: a ação levada para um gatilho vale como em qualquer botão, seja do corpo, da câmera ou dos atalhos.
func test_an_action_moved_to_a_trigger_still_works() -> void:
	var made := await _playing()
	var app = made[0]
	var lt := PlayPrefs.PAD_CODE + PlayPrefs.PAD_AXIS + JOY_AXIS_TRIGGER_LEFT
	var rt := PlayPrefs.PAD_CODE + PlayPrefs.PAD_AXIS + JOY_AXIS_TRIGGER_RIGHT
	PlayPrefs.use(1.0, false, 1.0, {}, 1.0, PlayPrefs.TAP_MS, false, {"person_menu": lt, "camera": rt})
	var before: String = app.rig.mode
	for value in [1.0, 0.0]:
		await _send(app, _axis(JOY_AXIS_TRIGGER_RIGHT, value))
	check(app.rig.mode != before, "a câmera no RT")
	for value in [1.0, 0.0]:
		await _send(app, _axis(JOY_AXIS_TRIGGER_LEFT, value))
	eq(app.player_frame.person.visible, true, "a janela da pessoa no LT")
	app.player_hud.toggle_tab()
	await _end(made)


func test_watching_an_action_can_live_on_a_trigger_or_a_mouse_button() -> void:
	var app = await T.make_app(tree, T.transport())
	_shown(app)
	var rt := PlayPrefs.PAD_CODE + PlayPrefs.PAD_AXIS + JOY_AXIS_TRIGGER_RIGHT
	var side := PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_XBUTTON1
	var other := PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_XBUTTON2
	PlayPrefs.use(1.0, false, 1.0, {"watch_window": side, "watch_rotate": other}, 1.0, PlayPrefs.TAP_MS, false, {"watch_window": rt})
	for value in [1.0, 0.0]:
		await _send(app, _axis(JOY_AXIS_TRIGGER_RIGHT, value))
	eq([app.world_window.visible, app.rig._pad_in], [true, 0.0], "a janela do mundo no RT, que deixa de aproximar")
	await _tap(app, side)
	eq(app.world_window.visible, false, "e no botão lateral do mouse")
	var yaw: float = app.rig.yaw
	await _tap(app, other)
	check(app.rig.yaw != yaw, "girar a vista no outro botão")
	app.queue_free()


func test_with_a_window_open_the_camera_keys_wait() -> void:
	var made := await _playing()
	var app = made[0]
	app.player_hud.toggle_tab()
	var before := [app.rig.mode, app.rig.cursor_captured]
	await _tap(app, KEY_C)
	await _tap(app, PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_MIDDLE)
	eq([app.rig.mode, app.rig.cursor_captured], before, "nem a câmera troca nem o cursor prende")
	app.player_hud.toggle_tab()
	await _end(made)


func test_what_was_held_before_the_window_does_not_open_another_under_it() -> void:
	var made := await _playing()
	var app = made[0]
	made[1].on("POST /players/p-1/reach", {"status": 200, "body": {"offers": []}})
	var mode: String = app.rig.mode
	await _send(app, _event(KEY_E))
	await _send(app, _event(KEY_C))
	await _tap(app, KEY_TAB)
	eq(app.player_frame.person.visible, true, "a janela abriu")
	app.player_hud.e_held(1.0)
	await tree.create_timer(0.4, true, false, true).timeout
	eq([app.player_frame.menu_open(), app.rig.mode, app.player_hud._e_down], [false, mode, false], "nem a roda do E nem a câmera por baixo")
	app.player_hud.toggle_tab()
	await _end(made)


## As teclas da main de antes da #1308, uma a uma: depois de voltar, nenhuma avisa que mudou.
func test_after_going_back_no_old_key_says_it_moved() -> void:
	old_keys()
	for key in [KEY_P, KEY_I, KEY_TAB, KEY_ALT, KEY_EQUAL, KEY_KP_ADD, KEY_MINUS, KEY_KP_SUBTRACT, KEY_F10, KEY_F6]:
		eq(PlayPrefs.retired(key, false), "", OS.get_keycode_string(key))
	for key in [KEY_ENTER, KEY_KP_ENTER, KEY_TAB, KEY_E, KEY_Q, KEY_C, KEY_P, KEY_EQUAL, KEY_MINUS, KEY_F10, KEY_B, KEY_O]:
		eq(PlayPrefs.retired(key, true), "", "observando, " + OS.get_keycode_string(key))
	check(PlayPrefs.is_key(_event(KEY_P), "person_menu") and PlayPrefs.is_key(_event(KEY_TAB), "person_menu"), "P e Tab")
	check(PlayPrefs.is_key(_event(KEY_KP_ADD), "zoom_in") and PlayPrefs.is_key(_event(PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_WHEEL_UP), "zoom_in"), "+ e a roda")
	check(PlayPrefs.is_key(_event(KEY_ALT), "dodge") and PlayPrefs.is_key(_event(KEY_CTRL), "dodge"), "Alt e Ctrl")
	eq([PlayPrefs.code("watch_act"), PlayPrefs.code("watch_rotate_back"), PlayPrefs.code("watch_behind")], [KEY_ENTER, KEY_E, KEY_TAB])
	PlayPrefs.reset()
	eq(PlayPrefs.retired(KEY_P, false), "O menu do personagem agora é Tab.", "sem voltar, segue dizendo")


func test_texts_name_the_key_of_now() -> void:
	const Hud := preload("res://Scenes/player_hud.gd")
	eq(Hud.resume_note(), "Aperte F2 para o tempo voltar a correr.")
	PlayPrefs.on_pad = true
	eq(Hud.resume_note(), "Aperte Direcional ↑ para o tempo voltar a correr.")
