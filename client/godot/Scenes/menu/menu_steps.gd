extends RefCounted
## Roteiro de capturas do MENU (o `--steps` comum pula o menu e vai ao mundo). Começa com `menu`:
##   godot --path client/godot -- --steps "menu;wait:2;shot:/tmp/titulo.png;new;wait:2;step:3;wait:2;shot:/tmp/mapa.png;quit"
## Passos: menu · wait:s · shot:caminho · size:LxA · new (Novo mundo) · step:N (passo do Novo mundo) · surprise · period:id (#529) · pack:id (#106, escolhe um pacote) · career[:id] (#1435, Modo carreira) ·
##         custom (Personalizar) · trade[:Nome] (#96: um ofício próprio nele) · creator-* (#46: os editores do criador, ver dev/creator_steps.gd) · worlds (Meus mundos) · options[:aba] · volume:N e prefs (#587) · offline (tela sem mundo ligado) · loading ·
##         opened (#546: ms do motor até o menu montado e até o 1º quadro desenhado) ·
##         novsync · perf:S[,rótulo] (#575: quadros do menu por S s, pelo relógio) ·
##         play (entra no mundo; os passos seguintes são do jogo, ver dev_steps.gd) · quit.
## AD-175 (teste de verdade pelo play.sh): create (cria o mundo do assistente sem esperar, para fotografar o carregamento) ·
##         rename:Nome (renomeia o mundo aberto em Meus mundos) · title (volta ao título e relê o servidor) ·
##         meter (#536: começa a medida de quadros já no menu, para pegar a entrada no mundo; `meter:rótulo` no jogo imprime) ·
##         sandbox[:periodo] (#252: um mundo NOVO do período de início rápido, o "Novo" ao lado do botão; segue com passos do jogo) ·
##         quick[:periodo] (#539: o botão de início rápido do título: retoma o mundo salvo do período, ou cria; segue com passos do jogo) · continue (Continuar) · resume (#246: Continuar o mundo atual, sem recriar, e segue com passos do jogo; a API fica ligada entre rodadas) · savenow (no jogo: abre a pausa e aperta Salvar agora).

## #546: lidos só no passo que os usa: assim `menu;opened` mede a mesma partida do jogador.
const DEV_STEPS := "res://Scenes/dev_steps.gd"
const CREATOR_STEPS := "res://Scenes/dev/creator_steps.gd" ## #46: family, plan, powers e os cliques dos editores
const REEL_STEPS := "res://Scenes/dev/reel_steps.gd" ## #591: rec, cut, snap e createplay da gravação de gameplay
static var reel: Callable = func(): return load(REEL_STEPS) ## os testes trocam


## #536: a medida começada no menu vai para o app (o passo `meter:rótulo` do jogo procura nele).
static func _hand_meter(boot: Node) -> void:
	var meter = boot.get_node_or_null("FrameMeter")
	if meter != null and boot.app != null:
		meter.reparent(boot.app)


static func is_menu(steps: Array) -> bool:
	return not steps.is_empty() and String(steps[0]) == "menu"


## #575: mede `seconds` s do menu à vista: FPS médio e p1, pior quadro, processo por quadro, desenhos, primitivas e nós.
static func perf(boot: Node, seconds: float) -> String:
	var times: Array[float] = []
	var total := 0.0
	var process := 0.0
	var draws := 0.0
	var primitives := 0.0
	await boot.get_tree().process_frame
	var last := Time.get_ticks_usec()
	while total < seconds: # pelo relógio: o `delta` do motor para em 8 passos de física (133 ms) e todo quadro mais lento viraria 7,5 FPS
		await boot.get_tree().process_frame
		var now := Time.get_ticks_usec()
		times.append((now - last) / 1000000.0)
		last = now
		total += times[-1]
		process += Performance.get_monitor(Performance.TIME_PROCESS) * 1000.0
		draws = maxf(draws, Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME))
		primitives = maxf(primitives, Performance.get_monitor(Performance.RENDER_TOTAL_PRIMITIVES_IN_FRAME))
	times.sort()
	return "frames=%d avg_fps=%s p1_fps=%s worst_ms=%s processo_ms=%s draws=%d prims=%d nodes=%d" % [times.size(), snappedf(times.size() / total, 0.1),
		snappedf(1.0 / times[mini(times.size() - 1, int(times.size() * 0.99))], 0.1), snappedf(times[-1] * 1000.0, 0.1),
		snappedf(process / times.size(), 0.01), int(draws), int(primitives), int(Performance.get_monitor(Performance.OBJECT_NODE_COUNT))]


static func run(boot: Node, steps: Array) -> void:
	for i in steps.size():
		var step: String = steps[i]
		var name: String = step.get_slice(":", 0)
		var arg: String = step.substr(name.length() + 1) if ":" in step else "" # #539: tudo depois do 1º ":" (shot:C:/… no Windows)
		var menu = boot.menu
		match name:
			"menu": # #1032: só marca o roteiro; no caso geral lia o `reel_steps.gd` (e os poderes), e a abertura medida dobrava
				pass
			"wait":
				await boot.get_tree().create_timer(float(arg)).timeout
			"meter": # #536: a medida nasce no menu (Continuar → mundo inteiro); passa ao app quando ele existe (o `meter:` do jogo a acha)
				var meter = preload("res://Scenes/frame_meter.gd").new()
				meter.name = "FrameMeter"
				meter.boot = boot
				boot.add_child(meter)
			"shot":
				await RenderingServer.frame_post_draw
				boot.get_viewport().get_texture().get_image().save_png(arg)
				print("shot ", arg)
			"size":
				var wh: PackedStringArray = arg.split("x")
				DisplayServer.window_set_size(Vector2i(int(wh[0]), int(wh[1])))
				await boot.get_tree().create_timer(0.5).timeout
			"opened": # #546: logo depois de `menu`: quanto a abertura levou, pelo relógio do motor (`scripts/client-open.sh`)
				var ready_ms := Time.get_ticks_msec()
				await RenderingServer.frame_post_draw
				print("abertura: menu=%d ms quadro=%d ms" % [ready_ms, Time.get_ticks_msec()])
			"novsync":
				DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
				Engine.max_fps = 0
			"perf":
				print("perf[%s]: %s" % [arg.get_slice(",", 1) if "," in arg else "menu", await perf(boot, maxf(float(arg.get_slice(",", 0)), 1.0))])
			"new":
				menu.show_new_world()
			"step":
				await menu.wizard.go_to(int(arg))
			"surprise":
				await menu.wizard.surprise()
			"period": # #529: `period:grande-metropole` escolhe o preset do Novo mundo pelo id (vila-pequena, cidade-media, grande-metropole)
				if not await reel.call().choose_period(boot, arg):
					return
			"pack":
				menu.wizard.pack_picker.toggle(arg, true)
			"career": # #1435: abre o Modo carreira; `career:<período>,<vida>` escolhe o lugar e a vida
				await menu.show_career()
				if arg != "":
					menu.career.select(arg.get_slice(",", 0))
				if "," in arg:
					menu.career.pick_life(arg.get_slice(",", 1))
			"custom":
				await menu.wizard.go_to(menu.wizard.CUSTOM_STEP)
			"population": # #1435: em Personalizar, `population:N` troca o número de pessoas
				menu.wizard.custom.population_spin.value = int(arg)
			"settlement": # #1435: em Personalizar, funda mais uma vila em `settlement:x,y`
				var customs = menu.wizard.custom
				customs.add_settlement()
				customs.change_settlement(load("res://Scenes/world_editor.gd").read(menu.wizard.draft).settlements.size() - 1, {"x": int(arg.get_slice(",", 0)), "y": int(arg.get_slice(",", 1))})
			"trade": # #96: em Personalizar, cria um ofício próprio (com o nome, se vier) e rola até ele
				var trades = menu.wizard.custom.trades
				trades.add_trade()
				if arg != "":
					trades.apply(load("res://Scenes/world_editor.gd").read_trades(menu.wizard.draft).back().merged({"name": arg}, true))
				await boot.get_tree().process_frame
				var at: Node = trades
				while at != null and not at is ScrollContainer:
					at = at.get_parent()
				if at != null:
					at.ensure_control_visible(trades)
			"worlds":
				menu.show_saved_worlds()
			"options": # #574: `options:1` abre já na aba (0 Geral, 1 Gráficos, 2 Controles)
				menu.show_options()
				if arg != "":
					menu.options.show_tab(int(arg))
			"optscroll": # #1308: `optscroll:N` rola a aba aberta das Opções até N px
				menu.options.scroll.scroll_vertical = int(arg)
			"volume": # #587: `volume:N` move o controle de volume das Opções abertas (grava como o jogador, na pasta isolada)
				menu.options.volume_slider.value = float(arg)
			"prefs": # #587: onde as preferências desta execução foram gravadas, e o que ficou
				var prefs = boot.settings
				print("prefs: ", prefs.path, " existe=", FileAccess.file_exists(prefs.path), " volume=", prefs.volume, " has_played=", prefs.has_played)
			"offline":
				menu.offline.set_can_start(false)
				menu._switch(menu.offline)
			"loading":
				menu._show_loading("Criando Valdor", 1)
			"play":
				await boot._play()
				await boot.get_tree().create_timer(0.2).timeout
				_hand_meter(boot)
				await load(DEV_STEPS).run(boot.app, steps.slice(i + 1))
				return
			"sandbox", "quick": # #252: "Sandbox: casal" do título e entra no mundo; o resto são passos do jogo. #539: `sandbox` cria sempre um
				# do zero (o "Novo"; o client-stress mede a mesma casa nova a cada rodada), `quick` é o botão principal (retoma o salvo)
				await menu.quick_start(arg.get_slice(",", 0) if arg != "" else "sandbox-casal", name == "sandbox", arg.get_slice(",", 1) if "," in arg else "") # `quick:<lugar>,<vida>` (#1435)
				await _entered(boot)
				await boot.get_tree().create_timer(0.5).timeout
				for _i in 400: # #256: o início rápido entra sozinho no corpo da primeira pessoa da casa; espera isso terminar (até ~40 s)
					if boot.app == null or boot.app.quick_entered or (boot.app.player_hud != null and boot.app.player_hud.is_active):
						break # #539: o `quick` que retoma um mundo com corpo lembrado entra como o Continuar (sem quick_entered)
					await boot.get_tree().create_timer(0.1).timeout
				_hand_meter(boot)
				await load(DEV_STEPS).run(boot.app, steps.slice(i + 1))
				return
			"timelines": # #695: marca "Linhas do tempo" no resumo
				menu.wizard.timelines_check.button_pressed = true
			"create":
				menu.wizard.creation_progress.connect(func(index: int, count: int, text: String): print("etapa %d/%d: %s" % [index + 1, count, text]))
				menu.wizard.created.connect(func(_t: bool): print("criado: ", menu.wizard.world_name))
				menu.wizard.create()
			"rename":
				var screen = menu.saved_worlds_screen
				if screen == null:
					menu.show_saved_worlds()
					await boot.get_tree().create_timer(1.0).timeout
					screen = menu.saved_worlds_screen
				var list: Dictionary = await menu.api.saved_worlds()
				for world in list.body:
					if bool(world.get("isCurrent", false)):
						screen.request_rename(String(world.worldId), String(world.name))
				screen.rename_edit.text = arg
				await screen._rename_confirmed()
				print("rename ", arg, ": ", screen.message.text)
			"title":
				menu.show_title()
				await menu.refresh_server()
				print("continue: ", menu.title.continue_button.visible, " ", menu.title.continue_button.text.replace("\n", " | "))
			"continue":
				menu._on_continue()
			"resume": # #246 (5º teste): Continuar o mundo que a API já tem (sem recriar) e seguir com passos do jogo: dois dias no mesmo mundo
				menu._on_continue()
				await _entered(boot)
				await boot.get_tree().create_timer(1.5).timeout
				_hand_meter(boot)
				await load(DEV_STEPS).run(boot.app, steps.slice(i + 1))
				return
			"savenow":
				await boot.app.pause_menu.open()
				await boot.app.pause_menu.save_now()
				print("save: ", boot.app.pause_menu.save_button.text, " ", boot.app.pause_menu.save_line.text.replace("\n", " | "))
			"quit":
				boot.quit_gracefully() # #542: o botão Sair do menu (desliga a API só se este cliente a ligou)
			_: # #591: os passos da gravação; `createplay` abre o jogo e o resto do roteiro segue nele
				if name.begins_with("creator-"):
					await load(CREATOR_STEPS).run(boot, name.trim_prefix("creator-"), arg)
				elif await reel.call().run_menu_step(boot, name, arg):
					_hand_meter(boot)
					await load(DEV_STEPS).run(boot.app, steps.slice(i + 1))
					return
				elif name == "createplay":
					return # #670: recusado; o jogo está fechando com erro


## Espera o jogo entrar (até ~30 s): com a leitura do jogo ainda em curso (#546), a entrada não é no mesmo quadro do pedido.
static func _entered(boot) -> void:
	for _i in 300:
		if boot.app != null:
			return
		await boot.get_tree().create_timer(0.1).timeout
