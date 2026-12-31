extends Control
## Menu de pausa do jogo (Esc ou ☰): Continuar, estado do mundo, Salvar agora, Opções, Ajuda, Voltar ao menu e Sair.
## Ao abrir, pausa o tempo se o jogador puder (token de admin da sessão) e, ao continuar, devolve como estava. O mundo
## se salva sozinho a cada dia do jogo; "Salvar agora" (AD-175, `POST /world/save`) grava na hora e diz quando.

signal resume_pressed()
signal menu_pressed()
signal quit_pressed()
signal help_pressed()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const OptionsScreen := preload("res://Scenes/menu/options_screen.gd")
const CalendarText := preload("res://Scenes/calendar_text.gd") ## #557: o ano da tela conta a partir de 1
const UiSounds := preload("res://Scenes/menu/ui_sounds.gd")
const AUTO_SAVE := "Seu mundo é salvo sozinho, a cada dia do jogo. Pode sair quando quiser."

const TO_MENU := "Voltar ao menu"
const TO_MENU_SURE := "Sair deste mundo? Aperte de novo"

var app ## App: relógio (clock_panel) e preferências (settings)
var paused_by_us := false ## o tempo corria e este menu pausou: Continuar e Voltar ao menu retomam
var ran_again := false ## #1033: o tempo voltou a andar com este menu aberto
var world_line: Label
var save_line: Label
var continue_button: Button
var save_button: Button
var saving := false
var last_saved_iso := "" ## última gravação conhecida (da lista de mundos ou do Salvar agora)
var options: Control
var switch_button: Button ## #252: "Trocar para Rafael" (o outro da casa; só com alguém encarnado e outro na casa)
var mind_button: Button ## #207: a mente da pessoa possuída (só com posse plena)
var time_button: Button ## #695: "Viajar no tempo" (só em mundo com linhas do tempo)
var menu_button: Button ## #1308: sai do mundo só no segundo aperto
var leave_button: Button ## #222: "Sair do personagem" (só com alguém encarnado)
var talk_button: Button
var account: Control ## #1458: a tela das conversas com IA, aberta daqui
var _box: VBoxContainer
var _head: VBoxContainer
var _scroll: ScrollContainer ## #1442: os botões rolam se a janela não os comporta todos
var _column_root: Control


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_STOP
	visible = false
	var dim := ColorRect.new()
	dim.color = Color(0.02, 0.03, 0.06, 0.6)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(dim)
	var column := Kit.screen(self, 420)
	_column_root = get_child(get_child_count() - 1)
	_head = VBoxContainer.new()
	_head.add_theme_constant_override("separation", 10)
	column.add_child(_head)
	Kit.title("Pausa", 30, _head, Kit.GOLD)
	world_line = Kit.title("", 18, _head, Color.WHITE)
	save_line = Kit.title(AUTO_SAVE, 15, _head, Kit.SOFT)
	_scroll = ScrollContainer.new()
	_scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	_scroll.follow_focus = true
	column.add_child(_scroll)
	_box = VBoxContainer.new()
	_box.add_theme_constant_override("separation", 12)
	_box.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_scroll.add_child(_box)
	_box.minimum_size_changed.connect(fit)
	_head.minimum_size_changed.connect(fit)
	get_viewport().size_changed.connect(fit)
	continue_button = Kit.big_button("Continuar", _box, close)
	switch_button = Kit.big_button("Trocar de pessoa", _box, func():
		await close()
		if app != null and app.player_hud != null:
			await app.player_hud.switch_body(), 42)
	mind_button = Kit.big_button("Entrar na mente", _box, func(): # #207
		await close()
		if app != null and app.player_hud != null:
			app.player_hud.mind_requested.emit(), 42)
	leave_button = Kit.big_button("Sair do personagem", _box, func():
		await close()
		if app != null and app.player_hud != null:
			await app.player_hud.logout(), 42)
	time_button = Kit.big_button("Linhas do tempo", _box, func(): # #695, #1167
		await close()
		app.multiverse.visit(), 42)
	time_button.visible = false
	save_button = Kit.big_button("Salvar agora", _box, save_now, 42)
	Kit.big_button("Opções", _box, show_options, 42)
	talk_button = Kit.big_button(OptionsScreen.TALK, _box, show_account, 42) # #1458
	Kit.big_button("Ajuda e atalhos", _box, func(): close(); help_pressed.emit(), 42)
	Kit.spacer(_box, 8) # #260: sair fica separado do resto e menor (não pesa como Continuar)
	menu_button = Kit.big_button(TO_MENU, _box, _to_menu, 42)
	Kit.big_button("Sair do jogo", _box, func(): visible = false; _hide_hud_notices(false); quit_pressed.emit(), 42)


## #1442: o menu inteiro cabe na janela: o título fica, e os botões rolam (com o foco, no teclado e no controle) só se não couberem.
func fit() -> void:
	if not is_inside_tree():
		return
	var column := _scroll.get_parent() as VBoxContainer
	var panel: StyleBox = (column.get_parent() as Control).get_theme_stylebox("panel")
	var chrome: float = panel.get_margin(SIDE_TOP) + panel.get_margin(SIDE_BOTTOM) + _head.get_combined_minimum_size().y + column.get_theme_constant("separation")
	_scroll.custom_minimum_size.y = clampf(_box.get_combined_minimum_size().y, 0.0, maxf(get_viewport_rect().size.y - Kit.SCREEN_MARGIN * 2 - chrome, 60.0))


## #695: este mundo tem linhas do tempo.
func offer_time_travel() -> void:
	time_button.visible = true


func _to_menu() -> void:
	if menu_button.text == TO_MENU:
		menu_button.text = TO_MENU_SURE
		return
	await _restore_clock()
	visible = false
	_hide_hud_notices(false)
	menu_pressed.emit()


func is_open() -> bool:
	return visible


func toggle() -> void:
	if visible:
		close()
	else:
		await open()


func open() -> void:
	if app != null and app.first_steps != null:
		app.first_steps.close_help() # #222: a pausa não abre por cima da ajuda
	visible = true
	ran_again = false
	_hide_hud_notices(true)
	menu_button.text = TO_MENU
	leave_button.visible = app != null and app.player_hud != null and app.player_hud.is_active
	var next: Dictionary = app.player_hud.next_housemate() if leave_button.visible else {}
	switch_button.visible = not next.is_empty()
	mind_button.visible = app != null and app.player_hud != null and app.player_hud.can_enter_mind()
	switch_button.text = "Trocar para %s" % String(next.get("name", ""))
	Kit.fade_in(self)
	Kit.chain_focus(Kit.focusables(_box))
	continue_button.grab_focus()
	var status: Dictionary = app.clock_panel.status if app != null else {}
	world_line.text = CalendarText.year_text(int(status.year)) if status.has("year") and app.date_known else "" # #1167: quem caiu em outro tempo não lê aqui o ano
	if app != null and app.clock_panel.can_control and status.has("isPaused") and not bool(status.isPaused):
		paused_by_us = true
		await app.clock_panel.command("pause")
	await _read_last_save()
	_show_save_line()


## Quando o mundo aberto foi gravado pela última vez, pela lista de mundos (o item com `isCurrent`).
func _read_last_save() -> void:
	if app == null or app.api == null or not app.api.has_method("saved_worlds"):
		return
	var list: Dictionary = await app.api.saved_worlds()
	if list.ok and list.body is Array:
		for world in list.body:
			if bool(world.get("isCurrent", false)):
				last_saved_iso = String(world.get("lastSavedAtUtc", ""))


func _show_save_line(extra: String = "") -> void:
	var when := saved_ago(last_saved_iso)
	save_line.text = (extra if extra != "" else AUTO_SAVE) + ("\nSalvo pela última vez %s." % when if when != "" else "") + \
		("\nO tempo está parado enquanto este menu está aberto." if paused_by_us else "") + \
		("\nAtenção: o tempo voltou a andar, e o mundo segue com este menu aberto." if ran_again else "")


## #1033: a pausa acabou sem este jogo pedir: o menu deixa de dizer que o tempo está parado.
func time_ran_again() -> void:
	if visible:
		ran_again = true
		paused_by_us = false
		_show_save_line()


## Grava agora e confirma na tela; erro vira frase, e o salvamento automático continua valendo.
func save_now() -> void:
	if saving or app == null or app.api == null:
		return
	saving = true
	save_button.disabled = true
	save_button.text = "Salvando…"
	var response: Dictionary = await app.api.save_world()
	saving = false
	save_button.disabled = false
	if response.ok and response.body is Dictionary:
		last_saved_iso = String(response.body.get("savedAtUtc", ""))
		save_button.text = "Salvo ✔"
		UiSounds.cue(self, "confirm")
		_show_save_line("Pronto, o mundo está salvo.")
	else:
		save_button.text = "Salvar agora"
		UiSounds.cue(self, "error")
		_show_save_line("Não deu para salvar agora. O mundo continua se salvando sozinho a cada dia do jogo.")


## "agora mesmo", "há 5 minutos", "há 2 horas", "há 3 dias" desde a gravação do servidor; "" sem data.
static func saved_ago(iso: String, now_unix: float = -1.0) -> String:
	if iso == "":
		return ""
	var when := Time.get_unix_time_from_datetime_string(iso.get_slice(".", 0).trim_suffix("Z").get_slice("+", 0))
	var now := now_unix if now_unix >= 0 else Time.get_unix_time_from_system()
	var minutes := int(floor((now - when) / 60.0))
	if minutes < 1:
		return "agora mesmo"
	if minutes < 60:
		return "há %d %s" % [minutes, "minuto" if minutes == 1 else "minutos"]
	if minutes < 60 * 24:
		return "há %d %s" % [minutes / 60, "hora" if minutes / 60 == 1 else "horas"]
	return "há %d %s" % [minutes / 1440, "dia" if minutes / 1440 == 1 else "dias"]


func close() -> void:
	if options != null:
		options.queue_free()
		options = null
		_column_root.visible = true
	if account != null:
		account.queue_free()
		account = null
		_column_root.visible = true
	visible = false
	_hide_hud_notices(false)
	save_button.text = "Salvar agora"
	await _restore_clock()
	resume_pressed.emit()


## #246: os avisos do topo ("Mundo pausado", toasts) ficam sob o painel da pausa e liam como texto sobreposto ao título; somem enquanto ela está aberta.
func _hide_hud_notices(hidden: bool) -> void:
	if app == null:
		return
	if app.toasts != null:
		app.toasts.visible = not hidden
	if app.pause_label != null:
		app.pause_label.modulate.a = 0.0 if hidden else 1.0
	if app.player_hud != null: # a faixa "Mundo pausado: suas ações só andam…" mora no painel do HUD do jogador; a pausa já diz isso
		app.player_hud.modulate.a = 0.0 if hidden else 1.0


func _restore_clock() -> void:
	if paused_by_us and app != null:
		paused_by_us = false
		await app.clock_panel.command("resume")


func show_account() -> void:
	account = OptionsScreen.show_account(self, _column_root, app.api if app != null else null, func():
		account = null
		talk_button.grab_focus())


func show_options() -> void:
	options = OptionsScreen.new()
	options.api = app.api if app != null else null
	options.settings = app.settings if app != null else null
	_column_root.visible = false # a coluna da pausa some enquanto as opções estão abertas
	add_child(options)
	options.focus_default()
	options.closed.connect(func():
		options.queue_free()
		options = null
		_column_root.visible = true
		if app != null and app.player_hud != null and app.player_hud.frame != null:
			app.player_hud.frame.refresh_keys() # #574: a faixa de teclas diz as teclas trocadas nas Opções
		continue_button.grab_focus())


func _unhandled_input(event: InputEvent) -> void:
	if visible and options == null and account == null and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		close()
