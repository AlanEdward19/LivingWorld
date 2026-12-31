extends "res://tests/test_base.gd"
## Telas do menu e do jogo da AD-174: opções, sem servidor, carregamento, pausa, primeiros passos, ajuda e API local.

const T := preload("res://tests/test_inspector.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const OptionsScreen := preload("res://Scenes/menu/options_screen.gd")
const OfflineScreen := preload("res://Scenes/menu/offline_screen.gd")
const LauncherText := preload("res://Scenes/menu/launcher_text.gd")
const LoadingScreen := preload("res://Scenes/menu/loading_screen.gd")
const LocalServer := preload("res://Contract/local_server.gd")
const Shortcuts := preload("res://Scenes/shortcuts.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const UiSounds := preload("res://Scenes/menu/ui_sounds.gd")
const PauseMenu := preload("res://Scenes/pause_menu.gd")

const PATH := "user://test-screens-settings.cfg"


func _fresh_settings():
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))
	return GameSettings.load_from(PATH)


func _app_with(settings, fake) -> Node:
	var app = T.App.new()
	app.settings = settings
	tree.root.add_child(app)
	await app.start(fake, false)
	return app


func test_options_apply_and_are_remembered() -> void:
	var settings = _fresh_settings()
	var screen := OptionsScreen.new()
	screen.settings = settings
	tree.root.add_child(screen)
	screen.volume_slider.value = 40
	eq(GameSettings.load_from(PATH).volume, 0.4, "volume guardado")
	check(absf(db_to_linear(AudioServer.get_bus_volume_db(0)) - 0.4) < 0.01, "volume aplicado no som")
	screen.scale_pick.select(2)
	screen.scale_pick.item_selected.emit(2)
	eq(GameSettings.load_from(PATH).ui_scale, GameSettings.UI_SCALES[2], "tamanho da interface guardado")
	check(is_equal_approx(tree.root.content_scale_factor, GameSettings.UI_SCALES[2]), "e aplicado na janela")
	screen.vsync_check.button_pressed = false
	eq(GameSettings.load_from(PATH).vsync, false, "vsync guardado")
	eq(screen.language_pick.get_item_text(0), "Português (Brasil)")
	eq(screen.language_pick.get_item_text(1), "English (US)", "#1373: cada idioma no próprio nome")
	check(not screen.language_pick.disabled and not screen.language_note.visible, "#1373: a escolha de idioma está ligada")
	var closed := [false]
	screen.closed.connect(func(): closed[0] = true)
	var esc := InputEventAction.new()
	esc.action = "ui_cancel"
	esc.pressed = true
	tree.root.push_input(esc)
	eq(closed[0], true, "Esc fecha as opções")
	screen.free()
	settings.ui_scale = 1.0
	settings.volume = 0.8
	settings.apply(tree)
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))


func test_offline_screen_explains_and_shows_progress_while_starting() -> void:
	var screen := OfflineScreen.new()
	tree.root.add_child(screen)
	screen.set_can_start(true)
	eq(screen.start_button.visible, true, "com o binário, oferece ligar")
	check(screen.start_button.has_focus(), "e o foco já está nele")
	screen.show_starting(12)
	eq(screen.progress.visible, true, "barra enquanto liga")
	eq(int(screen.progress.value), 12, "segundos de espera")
	eq(screen.start_button.visible, false, "sem botão de ligar de novo")
	screen.show_failed()
	check("não ligou" in screen.headline.text and LauncherText.launcher() in screen.explanation.text, "falha diz o que fazer")
	screen.free()


## #433: o texto da tela sem servidor cita o lançador da plataforma, nunca o do macOS no Windows.
func test_offline_screen_names_the_launcher_of_the_platform() -> void:
	var expected := {"Windows": "Jogar.cmd", "macOS": "Jogar.command", "Linux": "bash scripts/play.sh"}
	for os_name in expected:
		var screen := OfflineScreen.new()
		screen.os_name = os_name
		tree.root.add_child(screen)
		screen.set_can_start(false)
		var text: String = screen.explanation.text
		check(String(expected[os_name]) in text, "%s: a tela sem servidor cita %s: %s" % [os_name, expected[os_name], text])
		check(not ("Aplicativos" in text), os_name + ": sem texto de instalação do macOS")
		if os_name != "macOS":
			check(not ("Jogar.command" in text), os_name + ": não manda abrir o Jogar.command")
		if os_name == "Windows":
			check(not ("Terminal" in text), "Windows: não fala do Terminal do macOS")
		screen.show_failed()
		check(String(expected[os_name]) in screen.explanation.text, os_name + ": a falha também cita o lançador")
		screen.free()


## #433: o aviso de quem não é admin manda abrir pelo lançador da plataforma.
func test_admin_notice_names_the_launcher_of_the_platform() -> void:
	check("Jogar.cmd" in LauncherText.no_admin("Windows") and not ("Jogar.command" in LauncherText.no_admin("Windows")), "Windows: Jogar.cmd")
	check("Jogar.command" in LauncherText.no_admin("macOS"), "macOS: Jogar.command")
	check("bash scripts/play.sh" in LauncherText.no_admin("Linux"), "Linux: o comando")
	eq(LauncherText.launcher("FreeBSD"), "bash scripts/play.sh", "o resto cai no comando")


func test_loading_screen_walks_real_stages() -> void:
	var screen := LoadingScreen.new()
	tree.root.add_child(screen)
	screen.set_stage(1)
	eq(screen.stage_label.text, LoadingScreen.STAGES[1], "frase da etapa")
	eq(int(screen.bar.value), 2, "barra avança com a etapa")
	screen.set_message("O mundo não está respondendo.")
	eq(screen.stage_label.text, "O mundo não está respondendo.", "mensagem fora das etapas")
	screen.free()


func test_loading_screen_shows_the_server_creation_stage() -> void:
	var screen := LoadingScreen.new()
	tree.root.add_child(screen)
	screen.set_progress(2, 6, "Chamando as famílias")
	eq(screen.stage_label.text, "Chamando as famílias…", "a frase que o servidor mandou")
	eq([int(screen.bar.value), int(screen.bar.max_value)], [3, 6], "barra na etapa do servidor, das 6 dele")
	screen.set_progress(5, 6, "Pronto!")
	eq(screen.stage_label.text, "Pronto!", "exclamação sem reticências")
	screen.set_stage(2)
	eq(int(screen.bar.max_value), LoadingScreen.STAGES.size(), "entrando no mundo, volta às etapas do cliente")
	screen.free()


func test_pause_menu_saves_now_and_says_when() -> void:
	var fake = T.transport()
	fake.on("GET /worlds", {"status": 200, "body": [{"worldId": "a", "name": "A", "isCurrent": true, "lastSavedAtUtc": "2020-01-01T00:00:00+00:00"}]})
	var now := Time.get_datetime_string_from_unix_time(int(Time.get_unix_time_from_system()), false) + "Z"
	fake.on("POST /world/save", {"status": 200, "body": {"worldId": "a", "name": "A", "atMs": 5 * 3600000, "savedAtUtc": now}})
	var app = await T.make_app(tree, fake)
	app.api.validate_shapes = false
	await app.pause_menu.open()
	check("Salvo pela última vez há" in app.pause_menu.save_line.text and "dias" in app.pause_menu.save_line.text,
		"diz quando foi a última gravação: " + app.pause_menu.save_line.text)
	await app.pause_menu.save_now()
	eq(fake.count_calls("POST /world/save"), 1, "Salvar agora grava no servidor")
	eq(app.pause_menu.save_button.text, "Salvo ✔", "confirmação visual no botão")
	check("salvo" in app.pause_menu.save_line.text and "agora mesmo" in app.pause_menu.save_line.text, "e na frase: " + app.pause_menu.save_line.text)
	fake.on("POST /world/save", {"status": 0, "body": null})
	await app.pause_menu.save_now()
	check("Não deu para salvar" in app.pause_menu.save_line.text, "erro em frase, sem fingir que salvou")
	eq(app.pause_menu.save_button.text, "Salvar agora", "o botão volta a oferecer")
	app.pause_menu.close()
	app.queue_free()


func test_saved_ago_reads_server_dates() -> void:
	var base := Time.get_unix_time_from_datetime_string("2026-11-18T12:00:00")
	eq(PauseMenu.saved_ago("2026-11-18T11:59:40.5+00:00", base), "agora mesmo", "segundos")
	eq(PauseMenu.saved_ago("2026-11-18T11:55:00Z", base), "há 5 minutos", "minutos")
	eq(PauseMenu.saved_ago("2026-11-18T10:00:00+00:00", base), "há 2 horas", "horas")
	eq(PauseMenu.saved_ago("", base), "", "sem data, nada")


func test_ui_sounds_are_generated_by_code_and_follow_buttons() -> void:
	for kind in UiSounds.KINDS:
		var stream: AudioStreamWAV = UiSounds.make_stream(kind)
		check(stream.data.size() > 400, "%s tem som de verdade (%d bytes)" % [kind, stream.data.size()])
		check(stream.get_length() < 0.3, "%s é curto" % kind)
	var sounds = UiSounds.new()
	tree.root.add_child(sounds)
	var button := Button.new()
	button.text = "Jogar"
	tree.root.add_child(button)
	button.pressed.emit()
	eq(sounds.last_cue, "click", "botão novo na árvore ganha o clique")
	var back := Button.new()
	back.text = "◀ Voltar"
	tree.root.add_child(back)
	back.pressed.emit()
	eq(sounds.last_cue, "back", "voltar tem som próprio")
	UiSounds.cue(button, "error")
	eq(sounds.last_cue, "error", "telas pedem o erro pelo nó de sons")
	button.free()
	back.free()
	sounds.free()


func test_ui_sounds_play_on_the_master_bus_that_options_volume_controls() -> void:
	var sounds = UiSounds.new()
	tree.root.add_child(sounds)
	for voice in sounds.get_children():
		eq((voice as AudioStreamPlayer).bus, &"Master", "toca no Master, que o volume das Opções regula")
	sounds.free()


func test_launcher_state_is_read_and_only_started_process_is_stopped() -> void:
	var dir := ProjectSettings.globalize_path("user://test-launcher")
	DirAccess.make_dir_recursive_absolute(dir)
	var file := FileAccess.open(dir.path_join("api.state"), FileAccess.WRITE)
	file.store_string("API_PID=123\nPORT=5216\nTOKEN=abc\nOWNER_PID=9\n")
	file.close()
	eq(LocalServer.launcher_state(dir), {"port": 5216, "token": "abc"}, "porta e token do lançador")
	DirAccess.remove_absolute(dir.path_join("api.state"))
	eq(LocalServer.launcher_state(dir), {}, "sem arquivo, nada")
	DirAccess.remove_absolute(dir)
	eq(LocalServer.can_start(), false, "em teste (sem janela) nunca liga processo")
	check(LocalServer.dll_path().ends_with("src/LivingWorld.Api/bin/Release/net10.0/LivingWorld.Api.dll"), "caminho fixo do binário do projeto")
	var server := LocalServer.new()
	eq(server.start(), false, "não liga sem poder")
	server.stop() # sem processo próprio: não encerra nada
	eq(server.pid, -1, "nenhum processo")


func test_escape_in_player_mode_opens_the_pause_and_never_leaves_the_house_focus() -> void:
	var fake = T.transport()
	var app = await T.make_app(tree, fake)
	app.player_mode = true
	check(Shortcuts.escape_pauses(app), "com o jogador no corpo o Esc dentro de casa abre a pausa e não desmonta o interior (o corpo não salta)")
	app.player_mode = false
	check(not Shortcuts.escape_pauses(app), "o observador segue saindo do prédio com Esc")


func test_data_dir_follows_the_launcher_on_each_system() -> void:
	OS.set_environment("LW_DATA_DIR", "C:/lw-test")
	eq(LocalServer.data_dir(), "C:/lw-test", "LW_DATA_DIR manda")
	OS.unset_environment("LW_DATA_DIR")
	if OS.get_name() == "Windows":
		eq(LocalServer.data_dir(), OS.get_environment("APPDATA").replace("\\", "/").path_join("LivingWorld"), "Windows: %APPDATA%, como o play.sh")


func test_save_now_posts_world_save_before_the_windows_kill_and_fails_fast_without_a_server() -> void:
	eq(LocalServer.save_now(0), false, "sem porta, nada")
	var listener := TCPServer.new()
	var port := 0
	for candidate in range(5290, 5320):
		if listener.listen(candidate, "127.0.0.1") == OK:
			port = candidate
			break
	check(port > 0, "porta livre para o servidor de teste")
	var seen := [""]
	var thread := Thread.new()
	thread.start(func():
		var deadline := Time.get_ticks_msec() + 4000
		while not listener.is_connection_available() and Time.get_ticks_msec() < deadline:
			OS.delay_msec(5)
		var peer := listener.take_connection()
		if peer == null:
			return
		while peer.get_available_bytes() == 0 and Time.get_ticks_msec() < deadline:
			peer.poll()
			OS.delay_msec(5)
		seen[0] = peer.get_utf8_string(peer.get_available_bytes())
		peer.put_data("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}".to_utf8_buffer())
		OS.delay_msec(50)
		peer.disconnect_from_host())
	eq(LocalServer.save_now(port), true, "200 do servidor = salvo")
	thread.wait_to_finish()
	listener.stop()
	check(seen[0].begins_with("POST /world/save "), "pede POST /world/save: " + seen[0].get_slice("\r\n", 0))
	eq(LocalServer.save_now(port), false, "servidor desligado: falha logo, o jogo segue fechando")


## #1033: com o menu aberto, o tempo que volta a andar sozinho é dito nele (os avisos ficam escondidos atrás), e a frase "parado" sai.
func test_pause_menu_says_when_the_time_ran_again_by_itself() -> void:
	var fake = T.transport()
	fake.on("POST /simulation/pause", {"status": 200, "body": null})
	fake.on("POST /simulation/resume", {"status": 200, "body": null})
	var app = await T.make_app(tree, fake)
	app.clock_panel.set_control_enabled(true)
	var running: Dictionary = app.clock_panel.status.duplicate()
	var stopped := running.duplicate()
	stopped["isPaused"] = true
	fake.on("GET /simulation/status", {"status": 200, "body": stopped})
	await app.pause_menu.open()
	for _i in 200: # sem corpo e além das 168 voltas de antes: o menu segura a pausa
		await app.clock_panel.refresh()
	eq(app.toasts.history.any(func(t: String) -> bool: return "voltou a andar" in t), false, "parado: nenhum aviso")
	check("O tempo está parado" in app.pause_menu.save_line.text, app.pause_menu.save_line.text)
	fake.on("GET /simulation/status", {"status": 200, "body": running})
	await app.clock_panel.refresh()
	check("voltou a andar" in app.pause_menu.save_line.text and not "está parado" in app.pause_menu.save_line.text, app.pause_menu.save_line.text)
	check(app.toasts.history.any(func(t: String) -> bool: return "voltou a andar" in t), "e nos avisos, para quem não está no menu")
	await app.pause_menu.close()
	eq(fake.count_calls("POST /simulation/resume"), 0, "Continuar não solta o que já anda")
	await app.pause_menu.open()
	check(not "voltou a andar" in app.pause_menu.save_line.text, "aberto de novo, o aviso velho não fica")
	app.queue_free()


## #1033: o roteiro de gravação que solta o mundo não é "outra pessoa": nada de aviso no vídeo.
func test_the_recording_script_that_frees_the_world_gives_no_warning() -> void:
	var fake = T.transport()
	fake.on("POST /simulation/resume", {"status": 200, "body": null})
	var app = await T.make_app(tree, fake)
	var running: Dictionary = app.clock_panel.status.duplicate()
	var stopped := running.duplicate()
	stopped["isPaused"] = true
	fake.on("GET /simulation/status", {"status": 200, "body": stopped})
	await app.clock_panel.refresh()
	fake.on("GET /simulation/status", {"status": 200, "body": running})
	await load("res://Scenes/dev/reel_steps.gd").resume(app)
	await app.clock_panel.refresh()
	eq(fake.count_calls("POST /simulation/resume"), 1, "solta o mundo")
	eq(app.toasts.history.any(func(t: String) -> bool: return "voltou a andar" in t), false, "e não avisa")
	app.queue_free()


func test_pause_menu_pauses_time_for_the_player_and_resumes_on_continue() -> void:
	var fake = T.transport()
	fake.on("POST /simulation/pause", {"status": 200, "body": null})
	fake.on("POST /simulation/resume", {"status": 200, "body": null})
	var app = await T.make_app(tree, fake)
	app.clock_panel.set_control_enabled(true)
	Shortcuts.escape(app)
	await tree.process_frame
	eq(app.pause_menu.is_open(), true, "Esc sem nada aberto abre a pausa")
	eq(fake.count_calls("POST /simulation/pause"), 1, "pausa o tempo")
	eq(app.pause_menu.world_line.text, "Ano 1", "diz em que ano o mundo está: o primeiro ano é o Ano 1 (#557)")
	check(app.pause_menu.continue_button.has_focus(), "foco em Continuar")
	Shortcuts.escape(app)
	await tree.process_frame
	eq(app.pause_menu.is_open(), false, "Esc de novo fecha")
	eq(fake.count_calls("POST /simulation/resume"), 1, "e devolve o tempo")
	var menu := [false]
	app.menu_requested.connect(func(): menu[0] = true)
	var quit := [false]
	app.quit_requested.connect(func(): quit[0] = true)
	await app.pause_menu.open()
	Kit.find_button(app.pause_menu, "Voltar ao menu").pressed.emit()
	await tree.process_frame
	eq(menu[0], false, "#1308: um aperto só pergunta")
	Kit.find_button(app.pause_menu, app.pause_menu.TO_MENU_SURE).pressed.emit()
	await tree.process_frame
	await tree.process_frame
	eq(menu[0], true, "Voltar ao menu")
	Kit.find_button(app.pause_menu, "Sair do jogo").pressed.emit()
	eq(quit[0], true, "Sair do jogo")
	app.queue_free()


func test_controller_start_opens_the_pause_menu() -> void:
	var app = await T.make_app(tree, T.transport())
	var start := InputEventJoypadButton.new()
	start.button_index = JOY_BUTTON_START
	start.pressed = true
	Shortcuts.handle(app, start)
	await tree.process_frame
	eq(app.pause_menu.is_open(), true, "Start do controle abre a pausa")
	app.pause_menu.close()
	app.queue_free()


func test_pause_menu_without_time_control_does_not_touch_the_clock() -> void:
	var fake = T.transport()
	var app = await T.make_app(tree, fake)
	await app.pause_menu.open()
	eq(fake.count_calls("POST /simulation"), 0, "sem token não manda nada")
	app.pause_menu.close()
	app.queue_free()


func test_first_steps_tips_show_once_and_help_reopens_them() -> void:
	var settings = _fresh_settings()
	var app = await _app_with(settings, T.transport())
	check(app.first_steps.active(), "primeira vez: dicas abertas")
	check("Dica 1 de 6" in app.first_steps.counter.text, app.first_steps.counter.text)
	await tree.process_frame
	await tree.process_frame
	var bubble: Rect2 = app.first_steps.bubble.get_rect()
	var screen := Rect2(Vector2.ZERO, app.get_viewport().get_visible_rect().size)
	check(screen.encloses(bubble), "dica dentro da tela: %s em %s" % [bubble, screen])
	for _i in 6:
		app.first_steps.next_tip()
	eq(app.first_steps.active(), false, "seis dicas e acabou")
	eq(GameSettings.load_from(PATH).tips_done, true, "lembradas para a próxima vez")
	app.queue_free()
	var again = await _app_with(GameSettings.load_from(PATH), T.transport())
	eq(again.first_steps.active(), false, "segunda vez: sem dicas")
	await again.observer_menu.choose("help")
	eq(again.first_steps.help.visible, true, "o menu abre a ajuda")
	check("Próximo acontecimento" in Kit.all_text(again.first_steps.help), "ajuda lista os atalhos")
	Shortcuts.escape(again)
	eq(again.first_steps.help.visible, false, "Esc fecha a ajuda")
	eq(again.pause_menu.is_open(), false, "sem abrir a pausa junto")
	Kit.find_button(again.first_steps.help, "Ver as dicas de novo").pressed.emit()
	check(again.first_steps.active(), "dá para rever as dicas")
	Shortcuts.escape(again)
	eq(again.first_steps.active(), false, "Esc pula as dicas")
	again.queue_free()
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))


func test_world_button_appears_inside_a_city() -> void:
	var app = await T.make_app(tree, T.transport())
	await tree.process_frame
	eq(app.world_button.visible, false, "no mundo, sem botão")
	await app.enter_scope("City", "city-a")
	await tree.process_frame
	eq(app.world_button.visible, true, "na cidade, botão para voltar ao mapa")
	app.queue_free()


class StubServer extends RefCounted:
	var stopped := 0
	func stop() -> void:
		stopped += 1


func test_quitting_stops_the_api_this_client_started() -> void:
	var boot = load("res://Scenes/boot.gd").new()
	boot.quit_fn = func(): pass
	var stub := StubServer.new()
	boot.local_server = stub
	await boot.quit_gracefully()
	eq(stub.stopped, 1, "ao sair, desliga a API que o próprio cliente ligou (LocalServer.stop só mata o pid dele)")
	boot.free()
