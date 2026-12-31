extends "res://tests/test_base.gd"
## #1442: a interface em qualquer tamanho de janela (cabe na pequena, não fica gigante na grande nem espalhada na larga, e nítida), o que some
## com o personagem próprio, e a #1449: um mouse só para todas as janelas.

const Menu := preload("res://tests/test_player_menu_1189.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const Options := preload("res://Scenes/menu/options_screen.gd")
const PauseMenu := preload("res://Scenes/pause_menu.gd")
const CharacterPreview := preload("res://Scenes/character_preview.gd")
const UiTheme := preload("res://Scenes/ui_theme.gd")


func _play() -> Array:
	var suite = Menu.new()
	suite.tree = tree
	return await suite._play()


func _end(made: Array) -> void:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(made[2].path))
	made[0].queue_free()
	await tree.process_frame


## Uma janela lógica de `size` para o que é filho dela.
func _window(size: Vector2i) -> SubViewport:
	var port := SubViewport.new()
	port.size = size
	tree.root.add_child(port)
	return port


func test_a_big_screen_makes_the_interface_bigger_but_not_giant() -> void:
	var shown := func(w: float, h: float) -> float: return minf(w / 1600.0, h / 900.0) * Kit.comfort(Vector2(w, h))
	eq(Kit.comfort(Vector2(1280, 720)), 1.0, "janela pequena: como antes")
	eq(Kit.comfort(Vector2(1920, 1080)), 1.0, "e em 1080 linhas também")
	check(is_equal_approx(shown.call(2560, 1440), 1.44), "2560x1440: %.2f" % shown.call(2560, 1440))
	check(is_equal_approx(shown.call(5120, 1440), 1.44), "a largura do ultrawide não aumenta nada")
	check(is_equal_approx(shown.call(3840, 2160), 1.92), "3840x2160: %.2f, e não 2,4" % shown.call(3840, 2160))


func test_the_wide_screen_keeps_the_interface_in_the_middle() -> void:
	eq(Kit.side_room(Vector2(1600, 900)), 0.0)
	eq(Kit.side_room(Vector2(3200, 900)), 700.0, "32:9: sobra dos dois lados")
	var made := await _play()
	var app = made[0]
	var center: Control = app._ui.get_node("Center")
	app._ui.set_anchors_preset(Control.PRESET_TOP_LEFT)
	app._ui.size = Vector2(3200, 900)
	await tree.process_frame
	eq(center.get_global_rect(), Rect2(700, 0, 1800, 900), "a área central")
	eq(app._ui.get_node("Wide").size, Vector2(3200, 900), "as telas cheias seguem inteiras")
	for piece in [app.player_frame, app.player_hud, app.toasts]:
		check(center.is_ancestor_of(piece), "%s mora na área central" % piece)
	await _end(made)


func test_the_pause_menu_fits_any_window_and_the_focus_reaches_every_button() -> void:
	for size: Vector2i in [Vector2i(1600, 900), Vector2i(1366, 600), Vector2i(1024, 480), Vector2i(3200, 900)]:
		var port := _window(size)
		var menu := PauseMenu.new()
		port.add_child(menu)
		menu.visible = true
		for i in 4:
			menu._box.add_child(_button("Mais %d" % i)) # a pausa cheia: jogando, com linhas do tempo
		menu.fit()
		await tree.process_frame
		await tree.process_frame
		var frame: Control = menu._scroll.get_parent().get_parent()
		check(Rect2(Vector2.ZERO, size).encloses(frame.get_global_rect()), "%s: o painel cabe (%s)" % [size, frame.get_global_rect()])
		for button: Button in menu._box.find_children("*", "Button", true, false):
			if button.is_visible_in_tree() and not button.disabled:
				button.grab_focus()
				await tree.process_frame
				await tree.process_frame
				check(Rect2(Vector2.ZERO, size).encloses(button.get_global_rect()), "%s: com o foco, «%s» está à vista" % [size, button.text])
		port.queue_free()
		await tree.process_frame


func _button(label: String) -> Button:
	var button := Button.new()
	button.text = label
	button.custom_minimum_size.y = 48
	return button


func test_the_drawn_person_has_one_pixel_for_each_pixel_of_the_screen() -> void:
	var port := _window(Vector2i(2560, 1440))
	port.size_2d_override = Vector2i(1600, 900)
	port.size_2d_override_stretch = true
	var preview := CharacterPreview.new()
	port.add_child(preview)
	preview.size = Vector2(300, 400)
	await tree.process_frame
	await tree.process_frame
	eq(preview._viewport.size, Vector2i(480, 640), "300x400 da interface são 480x640 na tela")
	port.queue_free()
	await tree.process_frame


func test_the_check_box_is_drawn_again_at_the_size_of_the_screen() -> void:
	var icon := UiTheme.build().get_icon("checked", "CheckBox")
	check(icon is DPITexture, "vetor, e não 18 pixels ampliados")
	eq(icon.get_size(), Vector2(18, 18), "do mesmo tamanho na interface")


func test_the_options_say_the_image_in_use() -> void:
	eq(Options.image_text(Vector2i(1920, 1080), Vector2i(3840, 2160)), "Em uso: 1920 × 1080 de 3840 × 2160 (50%)")
	for size: Vector2i in [Vector2i(3440, 1440), Vector2i(3840, 2160), Vector2i(5120, 1440)]:
		check(size in GameSettings.RESOLUTIONS, "%s dá para escolher" % size)


func test_with_the_own_character_there_is_no_other_body_nor_mind_to_enter() -> void:
	var made := await _play()
	var app = made[0]
	var hud = app.player_hud
	hud.full_possession = true
	hud.housemates = [{"id": 8, "name": "Bia", "alive": true}]
	hud.own_body = false
	check(hud.can_enter_mind(), "quem possui outra pessoa entra na mente dela")
	hud.own_body = true
	check(not hud.can_enter_mind(), "o próprio personagem não tem mente alheia")
	eq(hud.next_housemate(), {}, "nem corpo para onde trocar")
	var ids: Array = app.player_menu.entries().map(func(entry: Dictionary) -> String: return String(entry.get("id", "")))
	check(not "mind" in ids and not "switch" in ids, "o menu não oferece nenhum dos dois: %s" % [ids])
	await _end(made)


func test_every_window_frees_the_mouse_and_the_last_one_gives_it_back() -> void:
	var made := await _play()
	var app = made[0]
	app.rig.set_cursor_captured(true)
	var windows := {"Como jogar": app.first_steps.help, "pausa": app.pause_menu, "conversa": app.conversation, "janela da pessoa": app.player_frame.person,
		"roda de ações": app.player_frame.menu_panel, "guia": app.player_frame.guide}
	for name: String in windows:
		windows[name].visible = true
		check(not app.rig.cursor_captured, "%s: o mouse aparece" % name)
		check(app.player_hud.input_blocked.call(), "%s: o corpo não anda" % name)
		windows[name].visible = false
		check(app.rig.cursor_captured, "%s: fechou, volta a olhar" % name)
	app.first_steps.help.visible = true
	app.pause_menu.visible = true
	app.first_steps.help.visible = false
	check(not app.rig.cursor_captured, "ainda há uma aberta")
	app.pause_menu.visible = false
	check(app.rig.cursor_captured, "fechou a última")
	app.rig.set_cursor_captured(false) # quem já jogava com o mouse solto
	app.pause_menu.visible = true
	app.pause_menu.visible = false
	check(not app.rig.cursor_captured, "volta a como estava")
	await _end(made)


func test_the_pause_and_the_options_open_the_talks_with_ai() -> void:
	var made := await _play()
	var app = made[0]
	app.rig.set_cursor_captured(true)
	app.pause_menu.visible = true
	app.pause_menu.show_account()
	check(app.pause_menu.account.visible and not app.pause_menu._column_root.visible, "a pausa abre a tela")
	check(not app.rig.cursor_captured, "com o mouse solto")
	app.pause_menu.account.closed.emit()
	check(app.pause_menu.account == null and app.pause_menu._column_root.visible, "e volta para a pausa")
	check(app.pause_menu.talk_button.has_focus(), "no mesmo botão")
	app.pause_menu.show_options()
	var options = app.pause_menu.options
	check(options.talk_button.visible, "o item está nas Opções")
	options.talk_button.pressed.emit()
	var screens: Array = options.get_children().filter(func(node: Node) -> bool: return node is Options.AccountScreen)
	eq(screens.size(), 1, "e abre a mesma tela")
	screens[0].closed.emit()
	check(options.get_child(0).visible, "que volta para as Opções")
	await app.pause_menu.close()
	await _end(made)
