extends "res://tests/test_base.gd"
## #1189: a tela de quem joga em repouso: três botões, o cartão só com o que importa agora, as dicas só do que falta aprender. O resto está
## no menu da pessoa (P) e no do relógio, a dois passos, por mouse, teclado e controle.

const Player := preload("res://tests/test_player.gd")
const App := preload("res://Scenes/app.gd")
const AppUi := preload("res://Scenes/app_ui.gd")
const ActionMenu := preload("res://Scenes/action_menu.gd")
const PlayerMenu := preload("res://Scenes/player_menu.gd")
const KeyLessons := preload("res://Scenes/key_lessons.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Grid := preload("res://Scenes/grid.gd")
const TIME := {"canSkip": true, "speed": 1, "speeds": [1, 3, 10, 60, 300], "timeScale": 1.0}
const WELL := {"health": 90, "hunger": 60, "thirst": 70, "sleep": 80, "social": 75}


func _settings() -> Object:
	var settings = GameSettings.new()
	settings.path = "user://test_player_menu_1189.cfg"
	return settings


## O jogo com a pessoa 7 conduzida, sozinha no mundo, e as preferências ligadas: [app, transporte, preferências].
func _play() -> Array:
	var suite = Player.new()
	suite.tree = tree
	var transport = suite._app_transport()
	for route in ["sleep", "accelerate", "wake", "speed", "grow"]:
		transport.on("POST /players/p-1/%s" % route, {"status": 200, "body": TIME})
	var app = App.new()
	app.player_id = "p-1"
	tree.root.add_child(app)
	await app.start(transport, false)
	var settings = _settings()
	AppUi.quiet_player(app, settings)
	await app.player_hud.incarnate(7, "Ana")
	app.rig.set_mode(app.rig.THIRD)
	app.set_player_mode(true)
	app.player_hud.apply_time(TIME)
	app.player_hud.set_process(false) # a ficha é a que o teste põe, não a leitura periódica
	await tree.process_frame
	return [app, transport, settings]


## O mesmo jogo, para o teste de outra tela.
func play_on(p_tree: SceneTree) -> Array:
	tree = p_tree
	return await _play()


func _press(app: Node, code: int) -> void:
	var key := InputEventKey.new()
	key.keycode = code
	key.pressed = true
	app.player_frame._input(key)
	app._unhandled_input(key)
	app.player_hud._unhandled_input(key)


func _end(made: Array) -> void:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(made[2].path))
	made[0].queue_free()
	await tree.process_frame


func test_at_rest_there_are_three_fixed_buttons() -> void:
	var made := await _play()
	var app = made[0]
	await tree.process_frame
	var seen: Array = app.player_frame.find_children("*", "BaseButton", true, false).filter(func(b): return b.is_visible_in_tree())
	check(seen.size() <= 3, "no máximo três: %s" % str(seen.map(func(b): return b.text)))
	for button in [app.player_frame.pause_button, app.player_frame.speed_button, app.player_frame.menu_button]:
		check(button in seen, "pausa, velocidade e menu")
	app.player_hud.apply_time({"canSkip": false, "speed": 1})
	check(app.player_frame.menu_button.is_visible_in_tree() and not app.player_frame.speed_button.is_visible_in_tree(), "com mais gente no mundo, só o menu")
	await _end(made)


## Tudo o que se fazia por tecla solta, botão de velocidade ou pela pausa: abrir e escolher, sem submenu.
func test_every_action_is_two_steps_away() -> void:
	var made := await _play()
	var app = made[0]
	app.multiverse.offered = true
	app.player_hud.full_possession = true
	app.player_hud.free_will = true
	app.player_hud.housemates = [{"id": 9, "name": "Rafael"}]
	app.player_frame.set_hint_context(true, false)
	var menu: Array = app.player_menu.entries()
	var clock: Array = app.player_menu.time_entries()
	for id in ["backpack", "goals", "career", "card", "buy", "walls", "camera", "shoulder", "free_will", "switch", "mind", "time_travel", "help", "options", "pause", "leave"]:
		check(id in ActionMenu.ids(menu), "o menu tem %s: %s" % [id, ActionMenu.ids(menu)])
	for id in ["speed0", "speed1", "speed5", "speed6", "sleep_rest", "sleep_6", "sleep_12", "sleep_18"]:
		check(id in ActionMenu.ids(clock), "o relógio tem %s: %s" % [id, ActionMenu.ids(clock)])
	check(not (menu + clock).any(func(e): return e.has("items")), "nenhum submenu: dois passos")
	eq(ActionMenu.find(menu, "switch").text, "Passar a ser Rafael")
	app.player_frame.set_hint_context(false, false)
	check(not "buy" in ActionMenu.ids(app.player_menu.entries()), "fora de casa não se oferece comprar")
	await _end(made)


func test_the_menu_items_do_what_the_keys_do() -> void:
	var made := await _play()
	var app = made[0]
	await app.player_menu.choose("backpack")
	eq(app.player_frame.inventory_open(), true, "mochila")
	await app.player_menu.choose("backpack")
	await app.player_menu.choose("goals")
	eq(app.player_frame.goals_open(), true, "metas")
	await app.player_menu.choose("goals")
	await app.player_menu.choose("career")
	eq(app.player_frame.career_open(), true, "carreira")
	await app.player_menu.choose("career")
	await app.player_menu.choose("camera")
	eq(app.rig.mode, app.rig.FIRST, "câmera")
	check(not "shoulder" in ActionMenu.ids(app.player_menu.entries()), "na primeira pessoa não há ombro")
	await app.player_menu.choose("camera")
	await app.player_menu.choose("options")
	check(app.pause_menu.options != null, "opções")
	await app.pause_menu.close()
	await app.player_menu.choose("leave")
	eq(app.player_hud.is_active, false, "sair")
	await _end(made)


func test_the_clock_sleeps_skips_and_wakes_through_the_engine() -> void:
	var made := await _play()
	var app = made[0]
	var transport = made[1]
	await app.player_menu.choose("sleep_6")
	eq(transport.count_calls("POST /players/p-1/sleep"), 1, "dormir até as 6")
	await app.player_menu.choose("speed6")
	eq(transport.count_calls("POST /players/p-1/accelerate"), 1, "pular o tempo")
	app.player_hud.apply_time(TIME.merged({"skipping": true, "sleeping": true}, true))
	eq(ActionMenu.find(app.player_menu.time_entries(), "wake").text, "Acordar")
	await app.player_menu.choose("wake")
	eq(transport.count_calls("POST /players/p-1/wake"), 1, "acordar")
	eq(PlayerMenu.wake_hours(20), [5, 10, 15], "as horas saem do dia do mundo")
	await _end(made)


func test_the_pause_button_goes_back_to_the_speed_it_stopped() -> void:
	var frame := PlayerFrame.new()
	frame.set_speed(TIME.merged({"speed": 10}, true))
	eq(frame.speed_button.text, "10× ▾")
	var asked: Array = []
	frame.speed_chosen.connect(func(v: int): asked.append(v))
	frame.pause_button.pressed.emit()
	frame.set_speed(TIME.merged({"speed": 0}, true))
	eq(frame.speed_button.text, "Pausado ▾")
	frame.pause_button.pressed.emit()
	eq(asked, [0, 10], "pausa e volta a 10×")
	frame.free()


func test_the_menu_opens_by_key_and_pad_frees_the_cursor_and_leaves_nothing_behind() -> void:
	var made := await _play()
	var app = made[0]
	app.rig.set_cursor_captured(true)
	_press(app, PlayPrefs.code("person_menu"))
	var window = app.player_frame.person
	eq([window.visible, app.rig.cursor_captured, app.modal.active], [true, false, true], "aberto: cursor solto e jogo seguro")
	check(window.tab_buttons[window.tab].has_focus(), "já com a aba em foco")
	app.player_hud.toggle_tab()
	await tree.process_frame
	eq([window.visible, app.rig.cursor_captured, app.modal.active], [false, true, false], "fechado: o mouse volta a olhar")
	eq(app.player_frame.find_children("*", "PopupMenu", true, false).size(), 0, "e nenhum nó fica")
	var pad := InputEventJoypadButton.new()
	pad.button_index = JOY_BUTTON_BACK
	pad.pressed = true
	app._unhandled_input(pad)
	eq(window.visible, true, "Select abre")
	app.player_hud.toggle_tab()
	await tree.process_frame
	app.player_menu.open_time()
	eq(app.player_menu.is_open(), true, "e o relógio também")
	app.player_menu.popup.hide()
	await _end(made)


## Menos botões não tira o corpo da mão: com o menu aberto a tecla é dele; fechado, correr, bater e usar poder chegam ao motor.
func test_after_the_menu_running_striking_and_powers_still_reach_the_engine() -> void:
	var made := await _play()
	var app = made[0]
	var sent: Dictionary = made[1].bodies
	made[1].on("POST /players/p-1/walk", {"status": 200, "body": {"playerId": "p-1", "npcId": 7, "x": 5, "y": 5, "fx": 5.5, "fy": 5.5, "speedMps": 3.1, "cellMeters": 1.5, "running": true}})
	made[1].on("POST /players/p-1/strike", {"status": 200, "body": {"outcome": "Miss"}})
	made[1].on("POST /players/p-1/action", {"status": 200, "body": {"playerId": "p-1"}})
	app.player_hud.set_powers(["salto"])
	_press(app, PlayPrefs.code("person_menu"))
	eq(app.player_hud.body_keys_off(), true, "aberto: as teclas do corpo esperam")
	app.player_hud.toggle_tab()
	await tree.process_frame
	eq(app.player_hud.body_keys_off(), false, "fechado: voltam")
	await app.player_hud.send_walk(Vector2(0, -1), true)
	eq(bool(sent["POST /players/p-1/walk"].back().get("run", false)), true, "correr")
	await app.player_hud.strike(9)
	eq(int(sent["POST /players/p-1/strike"].back().npcId), 9, "bater")
	await app.player_hud.use_power("salto")
	eq(sent["POST /players/p-1/action"].back(), {"action": "UsePower", "powerId": "salto"}, "usar poder")
	await _end(made)


func _calm(app) -> void:
	app.player_frame.focus.fade_s = 0.0
	app.player_frame.focus._calm()
	await wait_until(func() -> bool: return app.player_frame.focus._tween == null or not app.player_frame.focus._tween.is_running())


func _rows(frame) -> Array:
	return frame._rows.keys().filter(func(id: String) -> bool: return frame._rows[id].row.visible)


func test_at_rest_the_card_keeps_health_and_what_is_urgent() -> void:
	var made := await _play()
	var app = made[0]
	var frame = app.player_frame
	frame.set_body("Marina", "Parada", WELL)
	eq(frame.focus.card_open(), true, "corpo novo: quem é, por inteiro")
	await _calm(app)
	eq([frame.life.visible, _rows(frame)], [false, ["health"]], "em repouso, a saúde")
	check(frame.goal_label.modulate.a == 1.0 and frame.hints.self_modulate.a == 1.0, "a meta e as dicas seguem")
	frame.set_queue([{"label": "Comer"}])
	eq(frame.queue_label.visible, true, "a fila é do que se faz agora: fica")
	frame.set_body("Marina", "Parada", WELL.merged({"thirst": 8}, true))
	eq(_rows(frame), ["health", "thirst"], "a sede na linha vermelha aparece")
	await _end(made)


func test_the_key_opens_the_whole_card_and_remembers_it() -> void:
	PlayPrefs.use(1.0, false, 1.0, {"show_all": KEY_F9}) # #1452: a de antes, F2, é do tempo
	var made := await _play()
	var app = made[0]
	var frame = app.player_frame
	frame.set_body("Marina", "Parada", WELL)
	await _calm(app)
	_press(app, PlayPrefs.code("show_all"))
	await wait_until(func() -> bool: return frame.life.visible)
	eq([frame.focus.card_open(), made[2].full_card], [true, true], "aberta e guardada")
	eq(GameSettings.load_from(made[2].path).full_card, true, "também no arquivo")
	frame.focus.note()
	eq(frame.focus.on, true, "na luta recolhe do mesmo jeito")
	frame.focus.fighting = false
	frame.focus.refresh()
	eq(frame.focus.card_open(), true, "e volta aberta")
	_press(app, PlayPrefs.code("show_all"))
	eq([frame.focus.resting, made[2].full_card], [true, false], "de novo, recolhe")
	await _end(made)


func test_from_the_fight_back_to_rest_the_rest_of_the_screen_returns() -> void:
	var made := await _play()
	var app = made[0]
	var frame = app.player_frame
	frame.set_body("Marina", "Parada", WELL)
	await _calm(app)
	frame.focus.note()
	await wait_until(func() -> bool: return not frame.focus._tween.is_running())
	eq(frame.goal_label.modulate.a, 0.0, "na luta a meta sai")
	await _calm(app)
	eq([frame.focus.resting, frame.life.visible], [true, false], "de volta ao repouso")
	check(await wait_until(func() -> bool: return frame.goal_label.modulate.a == 1.0), "com a meta")
	await _end(made)


func test_a_key_hint_leaves_when_learned_and_returns_on_a_wrong_key() -> void:
	var made := await _play()
	var app = made[0]
	var frame = app.player_frame
	var run := PlayPrefs.code("camera")
	check("E interagir" in frame.hints.text and not "câmera" in frame.hints.text, "quatro de cada vez: %s" % frame.hints.text)
	for id in ["move", "interact", "person_menu", "slots", "use"]:
		made[2].lessons[id] = KeyLessons.LEARNED
	frame._refresh_hints()
	check("C câmera" in frame.hints.text and not "interagir" in frame.hints.text, "aprendidas, dão lugar às seguintes: %s" % frame.hints.text)
	for i in KeyLessons.LEARNED:
		_press(app, run)
	check(not "câmera" in frame.hints.text and "Shift correr" in frame.hints.text, "aprendida, só ela sai: %s" % frame.hints.text)
	eq(int(GameSettings.load_from(made[2].path).lessons.get("camera", 0)), KeyLessons.LEARNED, "e fica guardado")
	_press(app, KEY_SEMICOLON)
	check("E interagir" in frame.hints.text, "tecla que não faz nada: a faixa volta")
	frame.lessons.recalled_until = 0
	frame._refresh_hints()
	check(not "interagir" in frame.hints.text, "e recua de novo")
	for id in KeyLessons.TAUGHT:
		made[2].lessons[id] = KeyLessons.LEARNED
	frame._refresh_hints()
	eq(frame.hints.text, "", "sabendo tudo, não sobra faixa")
	await _end(made)


## Toda dica da faixa tem lição: uma dica nova sem lição nunca sairia da tela.
func test_every_hint_of_the_strip_can_be_learned() -> void:
	var settings = _settings()
	for id in KeyLessons.TAUGHT:
		settings.lessons[id] = KeyLessons.LEARNED
	for place in ["", "home", "fight"]:
		eq(KeyLessons.new(settings).missing(PlayerFrame.hint_list(5, place)), [], place)
	eq(KeyLessons.lesson_of(KEY_SEMICOLON), "", "tecla sem função")
	for action in PlayPrefs.ACTIONS.filter(func(a): return a[3] != PlayPrefs.WATCH): # #1308: jogando, a tecla de quem observa não faz nada
		check(KeyLessons.lesson_of(PlayPrefs.code(action[0])) != "", "%s não é erro" % action[0])


func test_the_frame_alone_keeps_everything_and_nothing_runs_per_frame() -> void:
	var made := await _play()
	var app = made[0]
	check(not app.player_frame.focus.is_processing(), "o repouso não tem laço por quadro")
	var bare := PlayerFrame.new()
	eq(bare.focus.toggle(), false, "sem preferências, a moldura é a de sempre")
	bare.free()
	await _end(made)


## A lista aberta segura o mundo de quem joga sozinho: o botão diz "Pausado", então a marca é a da pausa e a velocidade de volta se lê.
func test_the_time_list_says_it_is_paused_and_which_speed_comes_back() -> void:
	var made := await _play()
	var app = made[0]
	var marked := func() -> Array: return app.player_menu.time_entries().filter(func(e): return e.get("on", false)).map(func(e): return e.id)
	var back := func() -> Array: return app.player_menu.time_entries().filter(func(e): return "volta a esta" in String(e.get("text", ""))).map(func(e): return e.id)
	app.player_hud.apply_time(TIME.merged({"speed": 1}, true))
	app.player_menu.open_time()
	eq([app.player_frame.speed_button.text, marked.call(), back.call()], ["Pausado ▾", ["speed0"], ["speed1"]], "aberta em 1×")
	eq(app.player_menu.popup.get_item_text(0), "Pausado agora", "e a lista na tela diz o mesmo que o botão")
	app.player_menu.popup.hide()
	await tree.process_frame
	eq(app.player_frame.speed_button.text, "1× ▾", "fechada, o tempo corre de novo")
	app.player_hud.apply_time(TIME.merged({"speed": 10}, true))
	app.player_hud.apply_time(TIME.merged({"speed": 0}, true))
	eq([marked.call(), back.call()], [["speed0"], ["speed3"]], "pausado por quem joga: volta à velocidade de antes")
	app.player_hud.apply_time(TIME.merged({"speed": 1, "skipping": true}, true))
	eq(back.call(), ["speed6"], "pulando o tempo, volta ao pulo")
	await _end(made)


## #308: o corte do chão e a gruta são de quem observa: com um corpo, U é o livre-arbítrio e G troca de pessoa, e o menu não os oferece.
func test_the_views_below_the_ground_are_not_offered_with_a_body() -> void:
	old_keys()
	var made := await _play()
	var app = made[0]
	var heights := PackedFloat32Array()
	heights.resize(9)
	Grid.use_hills(heights.to_byte_array(), 2, 2)
	check(Grid.hilly(), "o mundo tem relevo")
	var ids := ActionMenu.ids(app.player_menu.entries() + app.player_menu.time_entries())
	check(not "section" in ids and not "cave" in ids, str(ids))
	for code in [KEY_U, KEY_G]:
		_press(app, code)
		eq(app.underground.is_open(), false, "a tecla não abre a vista de baixo")
	Grid.clear_hills()
	await _end(made)


## #1452: a janela da pessoa não abre por cima do aviso da volta; ele espera e reaparece.
func test_the_person_window_never_covers_the_return_notice() -> void:
	var made := await _play()
	var app = made[0]
	var frame = app.player_frame
	frame.return_panel.open({"name": "Marina", "daysAway": 1, "ageYears": 31})
	eq([frame.return_panel.visible, app.modal.active], [true, true], "o aviso está aberto")
	frame.person.toggle("goals")
	eq([frame.person.visible, frame.return_panel.visible, app.modal.active], [true, false, true], "uma janela de cada vez")
	frame.person.toggle("goals")
	eq([frame.person.visible, frame.return_panel.visible, app.modal.active], [false, true, true], "fechou: o aviso, que ele não leu, volta")
	frame.return_panel.close()
	frame.person.toggle("goals")
	frame.person.toggle("goals")
	eq([frame.return_panel.visible, app.modal.active], [false, false], "lido, não volta mais")
	await _end(made)


## #1452: quem larga o personagem próprio não lê "erro 404": ele saiu do mundo, e a ficha dele fecha. A de outra pessoa segue dizendo o que houve.
func test_leaving_my_character_closes_its_sheet() -> void:
	var made := await _play()
	var app = made[0]
	var me: int = app.player_hud.npc_id
	app.inspector.current = {"kind": "person", "id": me}
	app.inspector.visible = true
	app.store.npcs.erase(me)
	made[1].on("GET /npcs/%d" % me, {"status": 404, "body": {}})
	app.inspector.left_body = me
	await app.inspector.refresh(true)
	eq([app.inspector.is_open(), app.inspector.visible], [false, false], "a minha fecha")
	made[1].on("GET /npcs/99", {"status": 404, "body": {}})
	await app.inspector.inspect({"kind": "person", "id": 99})
	check("erro 404" in app.inspector._generic.text, "a de outra pessoa diz: %s" % app.inspector._generic.text)
	await _end(made)
