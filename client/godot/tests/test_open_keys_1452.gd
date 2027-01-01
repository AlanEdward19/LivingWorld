extends "res://tests/test_case.gd"
## #1452: as teclas que abrem direto (mapa, celular, construir), o aviso do F6 e o que as fotos mostraram nas Opções e no guia.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const PlayerGuide := preload("res://Scenes/player_guide.gd")
const ActionMenu := preload("res://Scenes/action_menu.gd")
const Menu := preload("res://tests/test_player_menu_1189.gd")
const FirstSteps := preload("res://Scenes/first_steps.gd")


func _play() -> Array:
	return await Menu.new().play_on(tree)


func _press(app, event: InputEvent) -> void:
	event.pressed = true
	app.player_frame._input(event)
	if not app.player_hud._body_input(event):
		app._unhandled_input(event)


func _key(code: int) -> InputEventKey:
	var event := InputEventKey.new()
	event.keycode = code
	return event


func _end(made: Array) -> void:
	PlayPrefs.reset()
	DirAccess.remove_absolute(ProjectSettings.globalize_path(made[2].path))
	made[0].queue_free()
	await tree.process_frame


func test_the_map_key_opens_the_map_while_playing_and_shows_nobody_else() -> void:
	var made := await _play()
	var app = made[0]
	check(not app.minimap.visible, "escondido até pedir")
	_press(app, _key(KEY_M))
	eq([app.minimap.visible, app.minimap.playing], [true, true], "M abre")
	eq(app.minimap.mouse_filter, Control.MOUSE_FILTER_IGNORE, "clicar nele não leva a câmera para longe do corpo")
	_press(app, _key(KEY_M))
	eq(app.minimap.visible, false, "e fecha")
	var pad := InputEventJoypadButton.new()
	pad.button_index = JOY_BUTTON_Y
	_press(app, pad)
	eq(app.minimap.visible, true, "Y no controle")
	app.set_player_mode(false)
	eq([app.minimap.visible, app.minimap.playing], [true, false], "de volta a observar, com as pessoas")
	await _end(made)


func test_who_had_watched_with_the_map_open_opens_it_at_the_first_press() -> void:
	var made := await _play()
	var app = made[0]
	app.set_player_mode(false)
	app.toggle_minimap()
	app.set_player_mode(true)
	eq(app.minimap.visible, false)
	_press(app, _key(KEY_M))
	eq(app.minimap.visible, true)
	await _end(made)


func test_the_chosen_key_stays_and_the_new_one_moves_away_from_n_and_h() -> void:
	PlayPrefs.use(1.0, false, 1.0, {"strike": KEY_M, "chat": KEY_T, "map": KEY_L})
	eq([PlayPrefs.code("strike"), PlayPrefs.code("chat"), PlayPrefs.code("map")], [KEY_M, KEY_T, KEY_L], "as escolhas ficam")
	check(not PlayPrefs.code("phone") in [KEY_T, KEY_N, KEY_H, KEY_NONE], "o celular foi para %s" % PlayPrefs.key_name(PlayPrefs.code("phone")))
	PlayPrefs.reset()


func test_f6_says_once_where_the_time_lines_are() -> void:
	var made := await _play()
	var app = made[0]
	app.settings = made[2]
	var said := func() -> int: return app.toasts.find_children("*", "Label", true, false).filter(func(l): return "linhas do tempo" in l.text).size()
	_press(app, _key(KEY_F6))
	eq(said.call(), 0, "mundo sem linhas do tempo: nada a dizer")
	app.multiverse.offered = true
	_press(app, _key(KEY_F6))
	eq(said.call(), 1, "diz onde estão")
	_press(app, _key(KEY_F6))
	eq(said.call(), 1, "uma vez só")
	await _end(made)


func test_the_phone_is_in_the_person_window_only_when_there_is_one() -> void:
	var made := await _play()
	var app = made[0]
	app.phone_button.phone.exists = false
	check(not "phone" in ActionMenu.ids(app.player_menu.entries()))
	app.phone_button.phone.exists = true
	eq(app.player_menu.actions()[0].id, "phone", "no alto da janela: o caminho do controle")
	await _end(made)


func test_the_help_tells_the_way_to_the_time_lines_only_where_they_exist() -> void:
	var made := await _play()
	var app = made[0]
	for offered in [false, true]:
		app.multiverse.offered = offered
		app.first_steps.open_help()
		for pair in [[app.first_steps.player_grid, FirstSteps.PLAYER_SHORTCUTS], [app.first_steps.spectator_grid, FirstSteps.SHORTCUTS]]:
			var row: int = pair[1].find_custom(func(line: Array) -> bool: return line.size() > 2 and line[2] == "lines")
			check(row >= 0 and pair[0].get_child(row * 2).visible == offered, "linha do tempo na ajuda: %s" % offered)
		app.first_steps.close_help()
	await _end(made)


func test_the_guide_is_only_as_tall_as_its_text() -> void:
	var guide := PlayerGuide.new()
	tree.root.add_child(guide)
	guide.steps = [{"title": "Quem você é", "text": "Você é Alan Edward, ainda sem idade de adulto. Você mora com Cordunia Silwynane (mora com você), Wynina Silwynane (mãe), Wynor Silwynane (pai). Sua casa fica a 27 m."}]
	guide.visible = true
	guide._show()
	for i in 4:
		await tree.process_frame
	check(absf(guide.size.y - guide.get_combined_minimum_size().y) < 1.0, "%s para um mínimo de %s" % [guide.size.y, guide.get_combined_minimum_size().y])
	guide.queue_free()


func test_every_slider_starts_in_the_same_column_and_says_its_value() -> void:
	var made := await _play()
	var app = made[0]
	app.settings = made[2]
	await app.pause_menu.open()
	app.pause_menu.show_options()
	for i in 3:
		await tree.process_frame
	var options = app.pause_menu.options
	var left: float = options.volume_slider.global_position.x
	for slider in [options.music_slider, options.sfx_slider, options.speed_lines_slider, options.speed_view_slider]:
		check(absf(slider.global_position.x - left) < 1.0, "a %s, o volume a %s" % [slider.global_position.x, left])
	eq([options.speed_lines_label.text, options.speed_view_label.text], ["100%", "100%"])
	await app.pause_menu.close()
	await _end(made)
