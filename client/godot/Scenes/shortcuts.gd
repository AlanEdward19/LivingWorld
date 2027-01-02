extends RefCounted
## Atalhos de teclado e clique do App (ver a linha de ajuda em AppUi.help_text). Só traduz a tecla em ação do App.

const PlayPrefs := preload("res://Scenes/play_prefs.gd") ## #574: o golpe do jogador tem a tecla das Opções

## Esc pula as dicas ou fecha a ajuda; depois fecha a janela da frente, a conversa e sai do prédio; sem nada aberto,
## abre (ou fecha) o menu de pausa. Sair da cidade: botão "◀ Mundo" ou afastar a câmera.
## Playtest 11 (o dono): com o jogador no corpo, Esc dentro de casa NÃO sai do foco da casa (desmontava o interior e o corpo parecia saltar para outro
## lugar): abre a pausa e nada se move. Só o observador sai do prédio com Esc.
static func escape_pauses(app) -> bool:
	return app.player_mode or (app.player_hud != null and app.player_hud.is_active)


## `menu`: o Start do controle pede o menu, também no espaço.
static func escape(app, menu := false) -> void:
	var in_space: bool = app.cosmos != null and app.cosmos.active() # #1376: o que é do mapa está coberto, e não gasta a tecla
	if app.player_mode and app.player_hud.orders_open(): # #222: no modo jogador, Esc fecha as ações antes do menu
		app.player_hud.toggle_orders()
		return
	if app.player_mode and app.player_hud.close_top_panel(): # #436: com a janela da pessoa aberta, Esc a fecha, não abre a pausa
		return
	if app.map_window != null and app.map_window.is_open: # #1447
		app.map_window.close()
		return
	if app.player_mode and app.conversation.is_open:
		app.conversation.end_conversation()
		return
	if app.mind != null and app.mind.is_open: # #207
		app.mind.close()
		return
	if app.first_steps != null and app.first_steps.handle_escape():
		return
	if app.pause_menu != null and app.pause_menu.is_open():
		app.pause_menu.close()
		return
	if _guide(app) != null and _guide(app).visible: # #618: o guia do canto fecha depois de toda janela aberta sobre ele (a conversa antes)
		_guide(app).close()
		return
	if not in_space and app.reading != null and app.reading.close_overlays():
		return
	if not in_space and app.underground != null and app.underground.is_open(): # #1190: o B do controle sai do corte e da gruta (o Esc eles mesmos tratam)
		app.underground.close()
		return
	if app.keys_notice != null and app.keys_notice.visible:
		app.keys_notice.close()
		return
	if app.world_window != null and app.world_window.visible:
		app.world_window.close()
		return
	if app.router.close_top():
		return
	if app.conversation.is_open:
		app.conversation.end_conversation()
	elif not in_space and not menu and app.indoors != null and app.indoors.followed() >= 0: # #1467: a faixa promete que o Esc para de seguir
		app.unfollow()
	elif app.stage.active and not escape_pauses(app):
		app.exit_building()
	elif app.inspector.is_open() and not app.player_mode: # #1190: a ficha não tem mais o ✕
		app.inspector.close()
	elif in_space and not menu:
		app.cosmos.view.back() # #1376: nada mais aberto por cima: volta para onde se está
	elif app.pause_menu != null:
		app.pause_menu.open()


## O guia da primeira posse (#238), ou nulo sem a moldura do jogador.
static func _guide(app) -> Control:
	return app.player_frame.guide if app.player_frame != null else null


## O gatilho puxado, como botão, pelo caminho dos outros: a câmera e depois os atalhos.
static func unclaimed(app, button: InputEventJoypadButton) -> void:
	app.rig._unhandled_input(button)
	handle(app, button)


## #1446: o clique de quem anda com o corpo é a ação do momento: o golpe em quem está na mira, com a guarda erguida ou já na briga, ou usar o que
## se leva nas mãos. Fora disso não faz nada: não manda andar nem interage (isso é o E). `strikes`: o gatilho do controle, que golpeia sem guarda. O que mexe no
## mundo e não se desfaz fica no E, que pergunta antes.
## #1452: com um poder ou uma coisa escolhida na barra, o clique a usa; a guarda erguida vem antes, porque é a mão que bate.
static func click(app, at: Vector2, strikes := false) -> void:
	var hud = app.player_hud
	if not hud.guard_up() and not hud.stance.chosen and hud.hotbar != null and hud.hotbar.press():
		return # #1446: quem armou a posição de combate na tecla quer os punhos; a que se armou na briga deixa o poder escolhido sair
	var hit: Dictionary = app.selection.hit_at(at)
	if not strikes and String(hit.get("kind", "")) == app.Registry.PERSON:
		hud.choose_target("person", int(hit.id)) # #1504: o clique escolhe de quem o E fala
	if String(hit.get("kind", "")) == app.Registry.PERSON and (strikes or hud.click_strikes(int(hit.id))):
		if not strikes and app.player_frame != null and app.player_frame.lessons != null:
			app.player_frame.learn(app.player_frame.lessons.used("strike"))
		hud.strike(int(hit.id))
	elif hud.stance.armed and not strikes:
		hud.swing()
	elif not strikes and not hud.guard_up() and not hud.fighting():
		hud.use_in_hand() # o golpe que não acha ninguém não vira outra coisa


static func handle(app, event: InputEvent) -> void:
	if event is InputEventMouseButton and event.pressed and app.window_return.swallows():
		return # #1446: o clique que só trouxe a janela de volta não age no mundo
	if event is InputEventJoypadMotion:
		var button: InputEventJoypadButton = app.triggers.pull(event) if not app.player_hud.is_active else null # com o corpo na mão, quem os lê é ele
		if button != null:
			unclaimed(app, button)
		return
	if _guide(app) != null and _guide(app).handle_enter(event): # #618: Enter passa o passo do guia só se nenhuma janela o quis antes
		return
	if event is InputEventKey and event.keycode == KEY_ESCAPE:
		if event.pressed:
			escape(app)
		return
	if event is InputEventJoypadButton and event.pressed and (event.button_index == JOY_BUTTON_START
			or event.button_index == JOY_BUTTON_B and (not app.player_mode or app.modal.active)): # com o corpo na mão, B é dele
		if event.button_index == JOY_BUTTON_B and app.cosmos != null and app.cosmos.active():
			_as_escape(app)
		else:
			escape(app, event.button_index == JOY_BUTTON_START) # controle: Start ou B fazem o mesmo que Esc (no espaço, Start é o menu e B volta)
		return
	if PlayPrefs.down(event, "help"):
		app.first_steps.toggle_help()
	elif PlayPrefs.down(event, "timeline"): # #1167: o diário das linhas (sem corpo, a tela de quem administra)
		if not app.modal.active and not app.player_hud.typing():
			app.multiverse.visit()
	elif PlayPrefs.down(event, "leave"):
		if not app.modal.active and not app.player_hud.typing():
			app.menu_requested.emit()
	elif app.player_mode:
		_play(app, event)
	elif app.modal.active and not event is InputEventMouse: # #1308: com uma janela aberta (a pausa, a conversa) as teclas são dela
		return
	elif not _watch(app, event):
		_tell_moved(app, event, true)


## Quem joga: a janela da pessoa e o clique; o resto do corpo é do `player_hud.gd` e da câmera, que ouvem antes daqui.
static func _play(app, event: InputEvent) -> void:
	var hud = app.player_hud
	if PlayPrefs.down(event, "strike"):
		if hud.is_active and not hud.body_keys_off():
			app.strike_at(app.aim_point()) # #267: o golpe na pessoa sob a mira (#1361: sem tecla de fábrica)
	elif PlayPrefs.down(event, "person_menu"):
		if hud.is_active and not hud.typing() and not app.modal.active:
			hud.toggle_tab()
	elif PlayPrefs.down(event, "map"):
		if hud.is_active and not hud.typing() and (app.map_window.is_open or not app.modal.active):
			app.map_window.toggle()
	elif event is InputEventMouseButton and event.button_index == MOUSE_BUTTON_LEFT and not event.pressed:
		if hud.hotbar != null:
			hud.hotbar.let_go() # #1452: o poder que se segura para, e o carregado sai
	elif event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT:
		if hud.is_active and app.rig.mode == app.rig.ISO and not hud.body_keys_off():
			var seen: Dictionary = app.selection.hit_at(event.position)
			if String(seen.get("kind", "")) == app.Registry.PERSON:
				hud.choose_target("person", int(seen.id)) # #1504
		if not hud.is_active or app.rig.mode == app.rig.ISO:
			app._pick(event.position, event.double_click)
		elif not hud.body_keys_off(): # #240: com popup aberto o clique é do popup, nunca golpe
			click(app, app.aim_point() if app.rig.cursor_captured else event.position)
	else:
		_tell_moved(app, event, false)


## Atalhos diretos de quem observa: só valem se o jogador pôs uma tecla neles (#1308).
const DIRECT := {"watch_people": "people", "watch_reports": "reports", "watch_live": "watch", "watch_sound": "sound", "watch_xray": "xray", "watch_plan": "plan",
	"watch_heat": "heat", "watch_minimap": "minimap", "watch_section": "section", "watch_cave": "cave", "floor_up": "floor_up", "floor_down": "floor_down"}
const ON_SHEET := {"watch_play": "incarnate", "watch_talk": "talk"}


## Quem observa. Verdadeiro = o comando valia.
static func _watch(app, event: InputEvent) -> bool:
	if event is InputEventMouseButton and event.button_index == MOUSE_BUTTON_LEFT:
		if event.pressed:
			var focus: Control = app.get_viewport().gui_get_focus_owner()
			if focus != null:
				focus.release_focus() # o clique na cena devolve as letras a ela
			app._pick(event.position, event.double_click)
		return true
	if app.watch_keys.handle(event, "watch_act", app, func(): app.inspector.run_main(), func(): app.inspector.open_more()):
		return true
	if app.watch_keys.handle(event, "watch_next", app, func(): app.next_event(), func(): app.toggle_watch()):
		return true
	if PlayPrefs.down(event, "watch_follow"):
		if app.cosmos != null and app.cosmos.active():
			app.cosmos.view.go_here()
		elif app.director.active():
			app.unfollow()
		else:
			app.follow_selected()
	elif PlayPrefs.down(event, "watch_layers"):
		app.observer_menu.open_layers()
	elif PlayPrefs.down(event, "watch_window"):
		app.world_window.toggle()
	elif PlayPrefs.down(event, "admin"):
		app._toggle_admin()
	elif PlayPrefs.down(event, "watch_see"): # no controle: o que está no meio da tela; de novo no mesmo lugar, entra
		app.selection.pick_center()
	elif PlayPrefs.down(event, "watch_more"):
		app.inspector.open_more()
	elif PlayPrefs.down(event, "watch_behind"):
		app.reading.cycle(app.get_viewport().get_mouse_position(), -1 if Input.is_key_pressed(KEY_SHIFT) else 1)
	elif PlayPrefs.down(event, "watch_brain"):
		app._toggle_brain()
	elif PlayPrefs.down(event, "watch_back"):
		if app.inspector.is_open() and not app.inspector.history.is_empty():
			app.inspector.back()
		elif app.cosmos != null and app.cosmos.active():
			escape(app)
	else:
		for id in ON_SHEET:
			if PlayPrefs.down(event, id):
				if app.inspector.is_open():
					app.inspector.choose(ON_SHEET[id])
				return true
		for id in DIRECT:
			if PlayPrefs.down(event, id):
				app.observer_menu.choose(DIRECT[id])
				return true
		return false
	return true


## No espaço o B vale o Esc (o `ui_cancel` do Godot não o tem): quem está por cima o recebe primeiro (#1376).
static func _as_escape(app) -> void:
	var key := InputEventKey.new()
	key.keycode = KEY_ESCAPE
	key.pressed = true
	app.get_viewport().push_input.call_deferred(key)


## #1452: F6 abria as linhas do tempo e agora é do tempo: quem a aperta lê, uma vez só, onde elas estão.
static func tell_timelines(app) -> void:
	if app.modal.active or app.player_hud.typing() or app.settings == null or app.multiverse == null or not app.multiverse.offered \
			or PlayPrefs.code("timeline") == KEY_F6 or not app.settings.tell_moved("linhas", 1):
		return
	app.toasts.push(PlayPrefs.fill("F6 agora muda o tempo. Viajar no tempo: {person_menu}. As linhas do tempo: Esc.") if app.player_mode
		else "F6 agora muda o tempo. As linhas do tempo ficam no menu do Esc.")


## #1308: a tecla que fazia algo e já não faz: onde aquilo está agora, até três vezes por tecla.
static func _tell_moved(app, event: InputEvent, watching: bool) -> void:
	if not event is InputEventKey or not event.pressed or event.echo or app.modal.active or app.player_hud.typing():
		return
	var text := PlayPrefs.retired(event.keycode, watching)
	if text != "" and app.settings != null and app.settings.tell_moved(event.keycode):
		app.toasts.push(text)
