extends "res://tests/test_base.gd"
## #574 (AD-395): Opções com as abas Gráficos (resolução, sombras, escala 3D) e Controles (sensibilidade e inversão do mouse,
## teclas remapeáveis com conflito e padrão, tamanho das legendas). Cada opção vale na hora, chega a quem a usa (câmera,
## HUD, conversa, sol da cena) e volta igual ao reabrir o jogo (arquivo relido).

const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const OptionsScreen := preload("res://Scenes/menu/options_screen.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const ConversationWindow := preload("res://Scenes/conversation_window.gd")

const PATH := "user://test-options-574.cfg"


func _screen() -> Control:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))
	var screen := OptionsScreen.new()
	screen.settings = GameSettings.load_from(PATH)
	tree.root.add_child(screen)
	return screen


## Devolve o jogo ao padrão (os outros testes contam com a escala 3D cheia, o sol com sombra e as teclas de sempre).
func _restore(screen: Control) -> void:
	screen.free()
	var clean = GameSettings.new()
	clean.volume = 0.8
	clean.sfx_volume = 1.0
	clean.apply(tree)
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))


func _key(code: int) -> InputEventKey:
	var key := InputEventKey.new()
	key.keycode = code
	key.pressed = true
	return key


func _tap(rig, code: int) -> void:
	var key := _key(code)
	rig._player_input(key)
	key.pressed = false
	rig._player_input(key)


func test_graphics_options_apply_at_once_reach_the_sun_and_survive_a_restart() -> void:
	var sun := DirectionalLight3D.new()
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 120.0
	tree.root.add_child(sun)
	var screen := _screen()
	screen.show_tab(screen.GRAPHICS)
	screen.shadows_pick.select(1)
	screen.shadows_pick.item_selected.emit(1)
	check(sun.shadow_enabled and is_equal_approx(sun.directional_shadow_max_distance, 60.0), "sombras baixas: metade da distância (%s)" % sun.directional_shadow_max_distance)
	eq(sun.directional_shadow_mode, DirectionalLight3D.SHADOW_PARALLEL_2_SPLITS, "sombras baixas: duas divisões")
	eq(tree.root.positional_shadow_atlas_size, 1024, "luzes de casa com atlas menor")
	screen.shadows_pick.item_selected.emit(0)
	eq(sun.shadow_enabled, false, "desligadas: o sol não faz sombra")
	eq(tree.root.positional_shadow_atlas_size, 0, "nem as luzes de casa")
	var index: int = GameSettings.RENDER_SCALES.find(0.75)
	screen.render_scale_pick.item_selected.emit(index)
	check(is_equal_approx(tree.root.scaling_3d_scale, 0.75), "escala 3D vale na hora (%s)" % tree.root.scaling_3d_scale)
	eq(tree.root.scaling_3d_mode, Viewport.SCALING_3D_MODE_FSR, "abaixo de 100% o FSR reamostra")
	var last: int = screen.resolution_pick.item_count - 1
	screen.resolution_pick.item_selected.emit(last)

	var reopened = GameSettings.load_from(PATH) # reabrir o jogo: o arquivo relido
	eq(reopened.shadows, 0, "sombras lembradas")
	check(is_equal_approx(reopened.render_scale, 0.75), "escala 3D lembrada")
	eq(reopened.resolution, screen._resolutions[last], "resolução lembrada")
	tree.root.scaling_3d_scale = 1.0
	var late := DirectionalLight3D.new() # o sol do mundo nasce depois (o Boot o entrega a apply_light)
	reopened.apply(tree)
	reopened.apply_light(late)
	check(is_equal_approx(tree.root.scaling_3d_scale, 0.75) and not late.shadow_enabled, "relida, a escolha vale de novo, até no sol que nasce depois")
	screen.shadows_pick.item_selected.emit(GameSettings.SHADOW_HIGH)
	check(sun.shadow_enabled and is_equal_approx(sun.directional_shadow_max_distance, 120.0), "altas: a distância que a cena deu, como sempre")
	late.free()
	sun.free()
	_restore(screen)


func test_mouse_sensitivity_and_inversion_reach_the_player_camera_and_are_remembered() -> void:
	var screen := _screen()
	screen.show_tab(screen.CONTROLS)
	screen.sensitivity_slider.value = 200
	eq(screen.sensitivity_label.text, "200%", "a sensibilidade diz a porcentagem")
	var rig := CameraRig.new()
	rig.set_mode(rig.THIRD)
	rig.yaw = 0.0
	rig.look(Vector2(-PI / 4.0 / rig.LOOK_SPEED, 0)) # o arrasto que girava 45° com a base
	check(rig.heading().distance_to(Vector2(-1, 0)) < 0.001, "com 200%% o mesmo arrasto gira 90° (%s)" % rig.heading())
	var before: float = rig.pitch
	rig.look(Vector2(0, -50)) # mouse para cima
	check(rig.pitch > before, "sem inversão, para cima olha para cima")
	screen.invert_check.button_pressed = true
	before = rig.pitch
	rig.look(Vector2(0, -50))
	check(rig.pitch < before, "invertido, para cima olha para baixo")
	var reopened = GameSettings.load_from(PATH)
	check(is_equal_approx(reopened.mouse_sensitivity, 2.0) and reopened.invert_y, "lembrados ao reabrir")
	rig.free()
	_restore(screen)
	eq(PlayPrefs.look_scale, 1.0, "o padrão volta à base da câmera")


func test_remapping_a_key_swaps_on_conflict_refuses_reserved_keys_and_restores_the_default() -> void:
	var screen := _screen()
	screen.show_tab(screen.CONTROLS)
	screen.listen("interact")
	tree.root.push_input(_key(KEY_Q))
	eq(screen.settings.bindings, {"interact": KEY_Q}, "jogando, o Q estava livre")
	screen.listen("power")
	tree.root.push_input(_key(KEY_F))
	eq(screen.settings.bindings, {"interact": KEY_Q, "power": KEY_F, "charge": KEY_R}, "F era de concentrar: as duas trocam, nenhuma fica sem tecla")
	check("«Concentrar energia (segurar)» ficou com R" in screen.key_notice.text, "e a frase diz a troca: " + screen.key_notice.text)
	eq(screen.key_buttons["interact"].text, "Q", "o botão mostra a tecla nova")
	check(PlayPrefs.is_key(_key(KEY_Q), "interact") and not PlayPrefs.is_key(_key(KEY_E), "interact"), "vale na hora no jogo")
	check("Q interagir" in PlayerFrame.hint_text(), "a faixa de teclas diz as novas: " + PlayerFrame.hint_text())

	screen.listen("jump")
	tree.root.push_input(_key(KEY_UP))
	check("Up fica com o andar pelas setas" in screen.key_notice.text, "tecla reservada é recusada e diz por quê: " + screen.key_notice.text)
	check(not screen.settings.bindings.has("jump"), "o pulo segue no Espaço")
	screen.listen("camera")
	tree.root.push_input(_key(KEY_ESCAPE))
	eq(screen.listening, "", "Esc cancela a espera (e não fecha as Opções)")
	check(screen.is_inside_tree() and screen.visible, "as Opções seguem abertas")

	screen.listen("camera")
	tree.root.push_input(_key(KEY_K))
	var rig := CameraRig.new()
	rig.set_mode(rig.THIRD)
	_tap(rig, KEY_C)
	eq(rig.mode, rig.THIRD, "C não troca mais a câmera")
	_tap(rig, KEY_K)
	eq(rig.mode, rig.FIRST, "K troca (a câmera do jogador lê a tecla das Opções)")
	rig.free()
	eq(GameSettings.load_from(PATH).bindings, {"interact": KEY_Q, "power": KEY_F, "charge": KEY_R, "camera": KEY_K}, "lembradas ao reabrir")

	screen.restore_keys_button.pressed.emit()
	eq(screen.settings.bindings, {}, "restaurar padrão")
	eq(PlayPrefs.code("interact"), KEY_E, "E volta a interagir")
	eq(GameSettings.load_from(PATH).bindings, {}, "e o padrão fica guardado")
	_restore(screen)


func test_a_saved_file_with_repeated_or_reserved_keys_falls_back_to_the_defaults() -> void:
	eq(PlayPrefs.sanitize({"interact": KEY_K, "power": KEY_K}), {}, "duas escolhidas na mesma tecla: voltam ao padrão")
	eq(PlayPrefs.sanitize({"interact": KEY_ESCAPE, "nada": KEY_K}), {}, "reservada e ação desconhecida: ignoradas")
	eq(PlayPrefs.sanitize({"interact": KEY_R, "power": KEY_E}), {"interact": KEY_R, "power": KEY_E}, "a troca consistente fica")


func test_subtitle_size_grows_the_conversation_lines() -> void:
	var screen := _screen()
	screen.show_tab(screen.CONTROLS)
	screen.subtitle_pick.item_selected.emit(GameSettings.SUBTITLE_SCALES.find(1.5))
	var window := ConversationWindow.new()
	window.game_style = true
	window._add_line("Você", "Bom dia", "")
	window._add_line("Marina", "Bom dia! O pão saiu agora.", "")
	var lines: Array = window._history.get_children()
	eq(lines[1].get_theme_font_size("font_size"), roundi(window.SAID_SIZE * 1.5), "a fala em destaque cresce 50%")
	eq(lines[0].get_theme_font_size("font_size"), roundi(window.get_theme_default_font_size() * 1.5), "e a sua também")
	check(is_equal_approx(GameSettings.load_from(PATH).subtitle_scale, 1.5), "lembrado ao reabrir")
	window.free()
	_restore(screen)


## Como o Personalizar da #539: em 1280×720 sem escala (o mais apertado), 1600×900 e 1920×1080, cada aba cabe na janela com o
## Voltar à vista (a lista de teclas rola por dentro).
func test_every_options_tab_fits_inside_the_window() -> void:
	for size in [Vector2i(1280, 720), Vector2i(1600, 900), Vector2i(1920, 1080)]:
		var viewport := SubViewport.new()
		viewport.size = size
		tree.root.add_child(viewport)
		var screen := OptionsScreen.new()
		screen.settings = GameSettings.new()
		viewport.add_child(screen)
		for tab in screen.TAB_NAMES.size():
			screen.show_tab(tab)
			for _i in 3:
				await tree.process_frame
			var window := Rect2(Vector2.ZERO, Vector2(size))
			var frame: Rect2 = (screen.scroll.get_parent().get_parent() as Control).get_global_rect()
			check(window.encloses(frame), "%s, aba %s: o painel sai da janela (%s)" % [size, screen.TAB_NAMES[tab], frame])
			check(window.encloses(screen.back_button.get_global_rect()), "%s, aba %s: o Voltar fica à vista" % [size, screen.TAB_NAMES[tab]])
		viewport.free()


## #689: o detalhe do espaço é lembrado, e um arquivo estragado cai na faixa certa.
func test_the_space_detail_is_saved_and_clamped() -> void:
	var screen := _screen()
	await tree.process_frame
	eq(screen.settings.space, 2, "começa no detalhe inteiro")
	eq(screen.space_pick.item_count, GameSettings.Space.NAMES.size())
	screen.space_pick.item_selected.emit(0)
	eq(GameSettings.load_from(PATH).space, 0, "e volta igual ao reabrir o jogo")
	var file := ConfigFile.new()
	file.load(PATH)
	file.set_value("view", "space", 99)
	file.save(PATH)
	eq(GameSettings.load_from(PATH).space, 2)
	_restore(screen)


## #692 (revisão do #698): quem já usava X, H, N ou Y fica com a tecla; a ação nova vai para uma livre, sem repetir nem tomar outra.
func test_the_keys_of_new_actions_give_way_to_what_the_player_had_chosen() -> void:
	for old in [{"strike": KEY_P}, {"interact": KEY_X}, {"interact": KEY_H, "strike": KEY_N}, {"run": KEY_Y}, {"interact": KEY_X, "strike": KEY_H, "chat": KEY_N, "goals": KEY_Y}, {"strike": KEY_F2}, {"interact": KEY_X, "camera": KEY_F2}]:
		var kept := PlayPrefs.sanitize(old)
		for id in old:
			eq(kept.get(id), old[id], "%s: a escolha do jogador fica" % [old])
		var full := PlayPrefs.defaults()
		full.merge(kept, true)
		for id in full:
			if full[id] == KEY_NONE:
				continue
			for other in full:
				check(full[id] != full[other] or not PlayPrefs.clash(id, other), "%s: «%s» e «%s» na mesma tecla" % [old, id, other])
			check(not PlayPrefs.RESERVED.has(full[id]) and (full[id] in [PlayPrefs.defaults()[id], old.get(id)] or not full[id] in [KEY_K, KEY_L, KEY_M, KEY_P]), "%s: «%s» numa tecla que já faz outra coisa" % [old, id])
		eq(PlayPrefs.sanitize(kept), kept, "guardada e relida, é a mesma")
		check(PlayPrefs.assign(old, "career", KEY_COMMA).ok, "e trocar outra tecla depois funciona")


## #1361: R e F mudaram de dono. Quem pôs outra coisa nelas fica com ela, golpe e guarda continuam na tecla de quem trocou, e o aviso sai uma vez.
func test_the_new_keys_respect_who_changed_them_and_are_told_once() -> void:
	eq([PlayPrefs.defaults().power, PlayPrefs.defaults().charge, PlayPrefs.defaults().strike, PlayPrefs.defaults().block], [KEY_R, KEY_F, KEY_NONE, KEY_NONE])
	eq(PlayPrefs.sanitize({"strike": KEY_K, "block": KEY_L}), {"strike": KEY_K, "block": KEY_L}, "golpe e guarda na tecla dele")
	var kept := PlayPrefs.sanitize({"interact": KEY_R})
	check(kept.interact == KEY_R and int(kept.power) != KEY_R, "o R de quem o usava continua dele: %s" % kept)
	var swap := PlayPrefs.assign({}, "strike", KEY_E)
	check(int(swap.bindings.interact) != KEY_NONE and int(swap.bindings.strike) == KEY_E, "tomar a tecla de outra ação nunca a deixa sem nenhuma: %s" % swap)
	var file := ConfigFile.new()
	file.set_value("progress", "has_played", true)
	file.save(PATH)
	var old = GameSettings.load_from(PATH)
	check(old.tell_keys().contains("R usa o poder escolhido"), "quem já jogava é avisado")
	eq(old.tell_keys(), "", "uma vez")
	eq(GameSettings.load_from(PATH).tell_keys(), "", "e não de novo ao reabrir")
	file.set_value("progress", "has_played", false)
	file.save(PATH)
	eq(GameSettings.load_from(PATH).tell_keys(), "", "quem nunca jogou não tem o que esquecer")
	_restore(_screen())


## #1361, #1308: duas ações nunca disputam a mesma tecla no mesmo momento do jogo, no teclado e no controle; a mesma tecla jogando e observando pode.
func test_no_two_actions_share_a_key_in_the_same_context() -> void:
	for table: Array in [PlayPrefs.ACTIONS, PlayPrefs.PAD]:
		for action: Array in table:
			if int(action[2]) == KEY_NONE:
				continue
			check(not PlayPrefs.RESERVED.has(action[2]) and not (int(action[2]) >= KEY_0 and int(action[2]) <= KEY_9), "«%s» numa tecla fixa" % action[0])
			for other: Array in table:
				check(action[2] != other[2] or not PlayPrefs.clash(action[0], other[0]), "%s: «%s» e «%s»" % [PlayPrefs.key_name(action[2]), action[0], other[0]])
	check(PlayPrefs.clash("interact", "power") and PlayPrefs.clash("help", "watch_act") and not PlayPrefs.clash("interact", "watch_act"), "quem disputa com quem")
	var source := FileAccess.get_file_as_string("res://Scenes/observer_menu.gd") + FileAccess.get_file_as_string("res://Scenes/sheet_actions.gd")
	check(not source.contains("KEY_"), "nenhuma tecla escrita à mão no menu e na ficha: todas vêm das Opções")


## #1320 e #1376 mexem na mesma função: perder um dos dois ao juntar não dá erro, só volta o zoom a 100% ou os efeitos à fábrica.
func test_apply_hands_over_the_zoom_step_and_the_effects() -> void:
	var play := preload("res://Scenes/play_prefs.gd")
	var levels := preload("res://Scenes/render/visual_levels.gd")
	var settings := preload("res://Scenes/menu/game_settings.gd").new()
	settings.zoom_sensitivity = 0.5
	settings.effects = {"water": 1}
	settings.apply(null)
	eq(play.zoom_scale, 0.5, "o passo do zoom chega à câmera")
	eq(levels.of("water"), 1, "e o nível da água ao desenho")
	preload("res://Scenes/menu/game_settings.gd").new().apply(null)
	eq(play.zoom_scale, 1.0, "a escolha de fábrica volta")
	eq(levels.of("water"), 0, "nas duas")


## #1458: a conta Claude abre das Opções, em qualquer aba, e Voltar devolve a elas.
func test_the_claude_account_opens_from_the_options_and_comes_back() -> void:
	var screen := _screen()
	screen.api = _Account.new()
	screen.show_tab(screen.CONTROLS)
	check(screen.account_button.is_visible_in_tree(), "à vista em qualquer aba")
	screen.account_button.pressed.emit()
	await tree.process_frame
	check(screen.account != null and not screen.back_button.is_visible_in_tree(), "a conta por cima, sem as opções atrás")
	eq(screen.account.state, "not-linked", "já perguntou o estado")
	eq(screen.account.chronicles_box.button_pressed, false, "as crônicas pela IA ficam ali, desligadas")
	screen.account.back_button.pressed.emit()
	eq(screen.account, null)
	check(screen.back_button.is_visible_in_tree(), "de volta às opções")
	_restore(screen)


class _Account extends RefCounted:
	func llm_status() -> Dictionary:
		return {"ok": true, "body": {"state": "not-linked", "account": {"accepted": false, "keySaved": false, "chronicles": false}}}


## #1320: a água de outro nível pode levar segundos na primeira vez: o aviso aparece antes da troca; os outros efeitos valem na hora.
func test_the_heavy_water_level_says_so_before_it_is_applied() -> void:
	var screen := _screen()
	var pick: OptionButton = screen.effect_picks.water
	screen.effect_picks.cover.item_selected.emit(0)
	eq(GameSettings.Levels.of("cover"), 0, "o capim vale na hora")
	screen.effect_picks.cover.item_selected.emit(1)
	pick.item_selected.emit(2)
	eq(pick.get_item_text(2), screen.APPLYING, "o aviso vem primeiro")
	eq(GameSettings.Levels.of("water"), 0, "e a troca ainda não aconteceu")
	for frame in 5:
		await tree.process_frame
	eq(GameSettings.Levels.of("water"), 2, "aplicada")
	check(pick.get_item_text(2) == "Alta" and not pick.disabled, "a opção volta ao nome dela")
	pick.item_selected.emit(0)
	for frame in 5:
		await tree.process_frame
	eq(GameSettings.Levels.of("water"), 0, "e volta")
	_restore(screen)


func test_the_water_choice_survives_the_screen_closing_during_the_notice() -> void:
	var screen := _screen()
	screen.effect_picks.water.item_selected.emit(1)
	eq(GameSettings.Levels.of("water"), 0, "ainda no aviso")
	screen.free()
	eq(GameSettings.Levels.of("water"), 1, "a escolha valeu")
	eq(int(GameSettings.load_from(PATH).effects.get("water", -1)), 1, "e ficou guardada")
	_restore(_screen())
