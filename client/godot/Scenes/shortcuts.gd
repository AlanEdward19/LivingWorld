extends RefCounted
## Atalhos de teclado e clique do App (ver a linha de ajuda em AppUi.HELP). Só traduz a tecla em ação do App.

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
	if app.player_mode and app.player_hud.close_top_panel(): # #436: com metas (J), carreira ou mochila abertas, Esc fecha o painel, não abre a pausa
		return
	if app.player_mode and app.conversation.is_open:
		app.conversation.end_conversation()
		return
	if app.mind != null and app.mind.is_open: # #207
		app.mind.close()
		return
	if app.rig != null and app.rig.cursor_captured: # AD-197k: Esc solta o cursor antes de qualquer menu
		app.rig.set_cursor_captured(false)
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
	if app.router.close_top():
		return
	if app.conversation.is_open:
		app.conversation.end_conversation()
	elif app.stage.active and not escape_pauses(app):
		app.exit_building()
	elif app.inspector.is_open() and not app.player_mode: # #1190: a ficha não tem mais o ✕
		app.inspector.close()
	elif in_space and not menu:
		app.cosmos.view.back() # #1376: nada mais aberto por cima: volta para onde se está
	elif app.pause_menu != null:
		app.pause_menu.open()


## #222: no modo jogador só valem as teclas do jogador (Esc e F1 aqui; o resto é do player_hud e da câmera): os atalhos do
## espectador (B, R, T, M, N, V, L, F, X, P, H, Tab...) não disparam no meio do jogo.
const PLAYER_KEYS := [KEY_F6, KEY_ESCAPE, KEY_F1, KEY_F10, KEY_QUESTION, KEY_SLASH] ## #267: e o golpe do jogador (R por padrão; #574: a tecla das Opções)


## O guia da primeira posse (#238), ou nulo sem a moldura do jogador.
static func _guide(app) -> Control:
	return app.player_frame.guide if app.player_frame != null else null


static func click(app, at: Vector2) -> void:
	var hit: Dictionary = app.selection.hit_at(at)
	if String(hit.get("kind", "")) == app.Registry.PERSON and app.player_hud.click_strikes(int(hit.id)):
		if app.player_frame != null and app.player_frame.lessons != null:
			app.player_frame.learn(app.player_frame.lessons.used("strike"))
		app.player_hud.strike(int(hit.id))
	else:
		app.click_at(at)


static func handle(app, event: InputEvent) -> void:
	if _guide(app) != null and _guide(app).handle_enter(event): # #618: Enter passa o passo do guia só se nenhuma janela o quis antes
		return
	if app.player_mode and event is InputEventKey and event.pressed and PlayPrefs.is_key(event, "strike"):
		if app.player_hud.is_active and not app.player_hud.body_keys_off():
			app.strike_at(app.aim_point()) # #267: o golpe na pessoa sob a mira (#1361: sem tecla de fábrica)
		return
	if app.player_mode and event is InputEventKey and event.pressed and not event.echo and PlayPrefs.is_key(event, "person_menu"):
		if not app.player_hud.typing():
			app.player_menu.open() # #1189
		return
	if app.player_mode and event is InputEventKey and event.pressed and not event.keycode in PLAYER_KEYS:
		return
	if event is InputEventKey and event.pressed:
		match event.keycode:
			KEY_ESCAPE:
				escape(app)
			KEY_F6: # #1167: o diário das linhas (sem corpo, a tela de quem administra)
				if not app.modal.active and not app.player_hud.typing():
					app.multiverse.visit()
			KEY_F1:
				app.first_steps.toggle_help()
			KEY_BACKSPACE:
				if app.inspector.is_open() and not app.inspector.history.is_empty():
					app.inspector.back()
				elif app.cosmos != null and app.cosmos.active():
					escape(app)
			KEY_F10:
				app.menu_requested.emit()
			KEY_B:
				app._toggle_brain()
			KEY_F8:
				app._toggle_admin()
			KEY_R:
				app._toggle_reports() # o espectador (o golpe do jogador sai acima)
			KEY_I:
				if app.selected_npc >= 0 and not app.player_hud.is_active:
					app.incarnate(app.selected_npc)
			KEY_T:
				if app.selected_npc >= 0 and not app.conversation.input.has_focus():
					app.talk_to(app.selected_npc)
			KEY_M:
				app.ambience.set_muted(not app.ambience.muted)
			KEY_K: # #222: minimapa sob demanda
				app.toggle_minimap()
			KEY_N:
				app.next_event()
			KEY_V:
				app.toggle_watch()
			KEY_L:
				app.toggle_people()
			KEY_F:
				if app.director.active():
					app.unfollow()
				else:
					app.follow_selected()
			KEY_C: # #1190: o menu ☰
				app.observer_menu.open()
			KEY_O: # #1190: o "Mais" da ficha aberta
				app.inspector.open_more()
			KEY_ENTER, KEY_KP_ENTER: # #1190: a ação principal da ficha (com um botão em foco, o Enter é dele)
				app.inspector.run_main()
			KEY_X: # raio-x: todos os prédios translúcidos (AD-177)
				app.reading.toggle_xray()
			KEY_P: # planta baixa da cidade
				app.reading.toggle_plan()
			KEY_H: # mapa de calor do pisoteio das ruas (AD-181)
				app.reading.toggle_heat()
			KEY_U: # #308: o corte do chão
				app.underground.toggle_section()
			KEY_G: # #308: a gruta por dentro
				app.underground.explore()
			KEY_TAB: # o prédio de trás sob o cursor
				app.reading.cycle(app.get_viewport().get_mouse_position(), -1 if event.shift_pressed else 1)
			KEY_PAGEUP, KEY_BRACKETRIGHT:
				if app.stage.active:
					app.stage.set_floor(app.stage.interior_view.current_floor + 1)
			KEY_PAGEDOWN, KEY_BRACKETLEFT:
				if app.stage.active:
					app.stage.set_floor(app.stage.interior_view.current_floor - 1)
	elif event is InputEventJoypadButton and event.pressed and event.button_index == JOY_BUTTON_B and app.cosmos != null and app.cosmos.active():
		var key := InputEventKey.new() # #1376: no espaço o B vale o Esc (o `ui_cancel` do Godot não o tem): quem está por cima o recebe primeiro
		key.keycode = KEY_ESCAPE
		key.pressed = true
		app.get_viewport().push_input.call_deferred(key)
	elif event is InputEventJoypadButton and event.pressed and (event.button_index == JOY_BUTTON_START or event.is_action_pressed("ui_cancel")):
		escape(app, event.button_index == JOY_BUTTON_START) # controle: Start ou B fazem o mesmo que Esc (no espaço, Start é o menu e B volta)
	elif event is InputEventJoypadButton and event.pressed and app.player_mode and event.button_index == JOY_BUTTON_BACK:
		app.player_menu.open() # #1189
	elif event is InputEventJoypadButton and event.pressed and not app.player_mode:
		match event.button_index: # #1190: quem observa, no controle: Select abre o menu, Y o "Mais" da ficha, A a ação principal
			JOY_BUTTON_BACK:
				app.observer_menu.open()
			JOY_BUTTON_Y:
				app.inspector.open_more()
			JOY_BUTTON_A:
				app.inspector.run_main()
	elif event is InputEventMouseButton and event.pressed and event.alt_pressed and event.button_index in [MOUSE_BUTTON_WHEEL_UP, MOUSE_BUTTON_WHEEL_DOWN]:
		app.reading.cycle(event.position, 1 if event.button_index == MOUSE_BUTTON_WHEEL_DOWN else -1) # Alt+roda: igual ao Tab
	elif event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT:
		if app.player_hud != null and app.player_hud.is_active and app.rig.mode != app.rig.ISO:
			if app.modal.active:
				return # #240: com popup aberto o clique é do popup, nunca golpe
			# #267: como o Sims, o clique vai até / interage com o que está sob a mira (o centro da tela com o cursor preso) ou sob o cursor livre: a pessoa, o móvel, o prédio;
			# #1361: o golpe é guarda (botão direito) + clique, ou o clique em quem já está na briga; correr nunca vira golpe. O motor valida o alcance (AD-197j)
			var at: Vector2 = app.aim_point() if app.rig.cursor_captured else event.position
			click(app, at)
		else:
			app._pick(event.position, event.double_click)
