extends Control
## Opções em três abas: Geral (tamanho da interface, volume, efeitos, tremor, idioma), Gráficos (tela cheia, vsync, resolução,
## sombras, escala 3D) e Controles (sensibilidade e inversão do mouse, tamanho das legendas, teclas remapeáveis). Cada mudança
## vale na hora e fica guardada nesta máquina (GameSettings). Esc ou "Voltar" fecha. Usada no título e no menu de pausa.
## #574 (AD-395): a página rola dentro da janela (cabe em 1280, 1600 e 1920 como o Personalizar da #539).

signal closed()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const AccountScreen := preload("res://Scenes/menu/claude_account_screen.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const TALK := "Conta Claude" ## o nome que a tela tem no título
const SPACE_IMAGE := "lw_space_image" ## escrita por `cosmos_view.gd`
const SCALE_NAMES: Array[String] = ["Pequena", "Normal", "Grande", "Maior", "Enorme"]
const TAB_NAMES: Array[String] = ["Geral", "Gráficos", "Controles"]
const GENERAL := 0
const GRAPHICS := 1
const CONTROLS := 2
const SUBTITLE_NAMES: Array[String] = ["Pequenas", "Normais", "Grandes", "Enormes"]
const SUBTITLE_SAMPLE := "Marina: Bom dia! O pão da padaria acabou de sair do forno."
const GRAPHICS_NOTE := "Sombras mais simples e escala 3D menor deixam cada quadro mais leve: mais FPS em placas de vídeo modestas."
const APPLYING := "Aplicando…"
const FULLSCREEN_NOTE := "Em tela cheia o jogo usa a resolução do monitor; para mais FPS, baixe a escala 3D."
const LISTEN_TEXT := "Aperte… (Esc cancela)"
const WIDTH := 720.0
const CAPTION_W := 270.0 ## a coluna dos nomes
const KEY_W := 190.0 ## a coluna de cada aparelho

var settings
var api ## #1458: o servidor, para a tela da conta; sem ele o item não aparece
var talk_button: Button ## a conta Claude
var tab_buttons: Array[Button] = []
var pages: Array[VBoxContainer] = []
var current_tab := GENERAL
var scroll: ScrollContainer
var scale_pick: OptionButton
var volume_slider: HSlider
var volume_label: Label
var sfx_slider: HSlider
var music_slider: HSlider ## #540
var music_label: Label
var sfx_label: Label ## #539: o efeito diz a porcentagem como o volume
var shake_check: CheckButton
var flash_check: CheckButton ## #692
var loose_check: CheckButton ## #1192
var speed_lines_slider: Range ## #1164
var speed_view_slider: Range
var speed_lines_label: Label
var speed_view_label: Label
var fight_check: CheckButton ## #929
var fullscreen_check: CheckButton
var vsync_check: CheckButton
var language_pick: OptionButton
var language_note: Label
const LANGUAGE_NOTE := "Por enquanto o jogo só existe em português; outros idiomas virão depois."
var resolution_pick: OptionButton
var resolution_note: Label
var shadows_pick: OptionButton
var view_reach_pick: OptionButton
var render_scale_pick: OptionButton
var space_pick: OptionButton
var image_note: Label
var space_note: Label
var effect_picks := {} ## #1320: efeito -> OptionButton
var sensitivity_slider: HSlider
var sensitivity_label: Label
var zoom_slider: HSlider ## #1376
var tap_slider: HSlider ## #1361
var tap_label: Label
var toggle_check: CheckButton
var zoom_label: Label
var invert_check: CheckButton
var subtitle_pick: OptionButton
var subtitle_sample: Label
var key_buttons := {} ## id da ação -> botão com a tecla
var pad_buttons := {} ## #1308: id da ação -> botão com o do controle
var clear_buttons := {} ## atalho direto -> tirar a tecla
var tap_dodge_check: CheckButton
var direct_button: Button ## mostra os atalhos diretos
var direct_box: VBoxContainer
var key_notice: Label
var restore_keys_button: Button
var listening := "" ## a ação esperando a tecla nova ("" = nenhuma)
var listening_pad := false ## espera o controle, não o teclado
var back_button: Button
var _resolutions: Array[Vector2i] = []
var _title: Label
var _tabs_row: HBoxContainer
var _footer: Control


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	if settings == null:
		settings = GameSettings.load_from()
	var box := Kit.screen(self, WIDTH)
	_title = Kit.title("Opções", 36, box, Kit.GOLD)
	_tabs_row = Kit.row(box, 8)
	_tabs_row.alignment = BoxContainer.ALIGNMENT_CENTER
	var group := ButtonGroup.new()
	for i in TAB_NAMES.size():
		var tab := Kit.button(TAB_NAMES[i], _tabs_row, show_tab.bind(i))
		tab.toggle_mode = true
		tab.button_group = group
		tab.custom_minimum_size.x = 150
		tab_buttons.append(tab)
	scroll = ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.follow_focus = true
	box.add_child(scroll)
	var holder := VBoxContainer.new()
	holder.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.add_child(holder)
	for i in TAB_NAMES.size():
		var page := VBoxContainer.new()
		page.add_theme_constant_override("separation", 12)
		page.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		page.minimum_size_changed.connect(fit)
		holder.add_child(page)
		pages.append(page)
	_build_general(pages[GENERAL])
	_build_graphics(pages[GRAPHICS])
	_build_controls(pages[CONTROLS])
	_footer = Kit.row(box)
	back_button = Kit.big_button("Voltar", _footer, close)
	back_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	get_viewport().size_changed.connect(fit)
	show_tab(GENERAL)
	_refresh_labels()


func _build_general(page: VBoxContainer) -> void:
	scale_pick = OptionButton.new()
	for i in GameSettings.UI_SCALES.size():
		scale_pick.add_item("%s (%d%%)" % [SCALE_NAMES[i], int(round(GameSettings.UI_SCALES[i] * 100))], i)
	scale_pick.select(_nearest(GameSettings.UI_SCALES, settings.ui_scale))
	scale_pick.item_selected.connect(func(i: int): settings.ui_scale = GameSettings.UI_SCALES[i]; _changed())
	_line(page, "Tamanho dos textos e botões", scale_pick)
	var volume := _slider(round(settings.volume * 100), 0, 100, func(v: float): settings.volume = v / 100.0; _changed())
	volume_slider = volume[0]
	volume_label = volume[1]
	_line(page, "Volume", volume[2])
	var music := _slider(round(settings.music_volume * 100), 0, 100, func(v: float): settings.music_volume = v / 100.0; _changed())
	music_slider = music[0]
	music_label = music[1]
	_line(page, "Música", music[2]) # #540
	var sfx := _slider(round(settings.sfx_volume * 100), 0, 100, func(v: float): settings.sfx_volume = v / 100.0; _changed())
	sfx_slider = sfx[0]
	sfx_label = sfx[1]
	_line(page, "Efeitos (passos, golpes)", sfx[2])
	shake_check = _check(settings.shake, func(on: bool): settings.shake = on; _changed())
	_line(page, "Tremor da câmera", shake_check)
	flash_check = _check(settings.reduce_flash, func(on: bool): settings.reduce_flash = on; _changed())
	flash_check.tooltip_text = "Efeitos de poder sem clarão nem tremor (sensibilidade à luz)"
	_line(page, "Reduzir clarões", flash_check)
	var lines := _slider(round(settings.speed_lines * 100), 0, 100, func(v: float): settings.speed_lines = v / 100.0; _changed())
	speed_lines_slider = lines[0]
	speed_lines_label = lines[1]
	_line(page, "Linhas de vento ao correr muito", lines[2])
	var opening := _slider(round(settings.speed_view * 100), 0, 100, func(v: float): settings.speed_view = v / 100.0; _changed())
	speed_view_slider = opening[0]
	speed_view_label = opening[1]
	_line(page, "Movimento da câmera ao correr muito", opening[2])
	loose_check = _check(settings.loose_bodies, func(on: bool): settings.loose_bodies = on; _changed())
	loose_check.tooltip_text = "Quem um golpe ou uma explosão derruba cai com o corpo solto; desligado, a queda é uma pose só (mais leve)"
	_line(page, "Quedas com o corpo solto", loose_check)
	fight_check = _check(settings.fight_focus, func(on: bool): settings.fight_focus = on; _changed())
	fight_check.tooltip_text = "Durante a luta ficam só a saúde, os poderes, o relógio e os avisos; %s mostra tudo" % PlayPrefs.label("person_menu")
	_line(page, "Recolher a interface na luta", fight_check)
	talk_button = Kit.button(TALK, page, func(): show_account(self, get_child(0), api, talk_button.grab_focus))
	talk_button.visible = api != null
	language_pick = OptionButton.new()
	language_pick.add_item("Português (Brasil)")
	language_pick.disabled = true
	language_pick.tooltip_text = LANGUAGE_NOTE
	_line(page, "Idioma", language_pick)
	language_note = Kit.text(LANGUAGE_NOTE, page, 14, Kit.GOLD) # #225: por que está cinza, à vista (antes só numa dica de mouse)
	language_note.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	preload("res://lang/pick.gd").wire(language_pick, language_note, settings) # #1373: liga a escolha


func _build_graphics(page: VBoxContainer) -> void:
	fullscreen_check = _check(settings.fullscreen, func(on: bool): settings.fullscreen = on; _changed())
	_line(page, "Tela cheia", fullscreen_check)
	vsync_check = _check(settings.vsync, func(on: bool): settings.vsync = on; _changed())
	_line(page, "Sincronia vertical", vsync_check)
	resolution_pick = OptionButton.new()
	_resolutions = settings.resolutions_for(DisplayServer.screen_get_size() if DisplayServer.get_name() != "headless" else Vector2i.ZERO)
	for size in _resolutions:
		resolution_pick.add_item("%d × %d" % [size.x, size.y])
	resolution_pick.select(maxi(_resolutions.find(settings.resolution), 0))
	resolution_pick.item_selected.connect(func(i: int): settings.resolution = _resolutions[i]; _changed())
	_line(page, "Resolução da janela", resolution_pick)
	resolution_note = Kit.text(FULLSCREEN_NOTE, page, 14, Kit.GOLD)
	resolution_note.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	shadows_pick = OptionButton.new()
	for name in GameSettings.SHADOW_NAMES:
		shadows_pick.add_item(name)
	shadows_pick.select(clampi(settings.shadows, 0, GameSettings.SHADOW_HIGH))
	shadows_pick.item_selected.connect(func(i: int): settings.shadows = i; _changed())
	_line(page, "Sombras", shadows_pick)
	view_reach_pick = OptionButton.new() # #1616
	for name in GameSettings.Reach.NAMES:
		view_reach_pick.add_item(name)
	view_reach_pick.select(clampi(settings.view_reach, 0, GameSettings.Reach.NAMES.size() - 1))
	view_reach_pick.tooltip_text = "Até onde as casas aparecem inteiras para quem anda pela cidade; mais longe pesa mais"
	view_reach_pick.item_selected.connect(func(i: int): settings.view_reach = i; _changed())
	_line(page, "Alcance de visão", view_reach_pick)
	render_scale_pick = OptionButton.new()
	for value in GameSettings.RENDER_SCALES:
		var tag := " (nítida)" if value >= 1.0 else " (mais leve)" if value <= 0.5 else ""
		render_scale_pick.add_item("%d%%%s" % [int(round(value * 100)), tag])
	render_scale_pick.select(_nearest(GameSettings.RENDER_SCALES, settings.render_scale))
	render_scale_pick.item_selected.connect(func(i: int): settings.render_scale = GameSettings.RENDER_SCALES[i]; _changed())
	_line(page, "Escala da imagem 3D", render_scale_pick)
	image_note = Kit.text("", page, 14) # #1442: o que está mesmo em uso
	image_note.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	space_pick = OptionButton.new()
	for name in GameSettings.Space.NAMES:
		space_pick.add_item(name)
	space_pick.select(clampi(settings.space, 0, GameSettings.Space.HIGH))
	space_pick.item_selected.connect(func(i: int): settings.space = i; _changed())
	_line(page, "Detalhe do espaço", space_pick)
	space_note = Kit.text("", page, 14)
	space_note.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	say_image()
	var again := Timer.new() # a imagem do espaço muda sozinha
	again.wait_time = 0.5
	again.autostart = true
	again.timeout.connect(func(): if is_visible_in_tree(): say_image())
	page.add_child(again)
	Kit.text(GRAPHICS_NOTE, page, 14)
	Kit.title("Efeitos", 20, page, Kit.GOLD) # #1320
	for key: String in GameSettings.Levels.EFFECTS:
		var effect: Dictionary = GameSettings.Levels.EFFECTS[key]
		var pick := OptionButton.new()
		for level: String in effect.levels:
			pick.add_item(level)
		pick.select(GameSettings.Levels.of(key))
		pick.tooltip_text = effect.note
		pick.item_selected.connect(func(i: int): _apply_effect(key, i, pick))
		effect_picks[key] = pick
		_line(page, effect.name, pick)


var _chosen: Array = [] ## [efeito, nível] à espera do aviso


## Vale mesmo com a tela fechada ou solta durante o aviso: o jogador escolheu.
func _apply_chosen() -> void:
	if _chosen.is_empty():
		return
	settings.set_effect(_chosen[0], _chosen[1])
	_chosen = []
	_changed()


func _exit_tree() -> void:
	_apply_chosen()


## Na primeira vez, a placa de vídeo leva segundos para montar o desenho da água de cada nível: o aviso chega à tela antes, senão o jogo parece travado.
func _apply_effect(key: String, level: int, pick: OptionButton) -> void:
	var slow := key == "water" and is_inside_tree()
	var caption := pick.get_item_text(level)
	if slow:
		pick.set_item_text(level, APPLYING)
		pick.disabled = true
		_chosen = [key, level]
		for frame in 2:
			if is_inside_tree():
				await get_tree().process_frame
		_apply_chosen()
	else:
		settings.set_effect(key, level)
		_changed()
	if slow:
		if is_inside_tree():
			await get_tree().process_frame
		pick.set_item_text(level, caption)
		pick.disabled = false


func _build_controls(page: VBoxContainer) -> void:
	var sensitivity := _slider(round(settings.mouse_sensitivity * 100), GameSettings.SENSITIVITY_MIN * 100, GameSettings.SENSITIVITY_MAX * 100,
		func(v: float): settings.mouse_sensitivity = v / 100.0; _changed())
	sensitivity_slider = sensitivity[0]
	sensitivity_label = sensitivity[1]
	_line(page, "Sensibilidade do mouse", sensitivity[2])
	var zoom := _slider(round(settings.zoom_sensitivity * 100), GameSettings.SENSITIVITY_MIN * 100, GameSettings.SENSITIVITY_MAX * 100,
		func(v: float): settings.zoom_sensitivity = v / 100.0; _changed())
	zoom_slider = zoom[0]
	zoom_slider.tooltip_text = "Quanto cada clique da roda aproxima ou afasta, da rua ao espaço (vale também para teclas, touchpad e controle)"
	zoom_label = zoom[1]
	_line(page, "Sensibilidade do zoom", zoom[2])
	invert_check = _check(settings.invert_y, func(on: bool): settings.invert_y = on; _changed())
	_line(page, "Inverter o eixo vertical", invert_check)
	var tap := _slider(settings.tap_ms, PlayPrefs.TAP_MIN, PlayPrefs.TAP_MAX, func(v: float): settings.tap_ms = int(v); _changed())
	tap_slider = tap[0]
	tap_slider.step = 25
	tap_slider.tooltip_text = "Quanto tempo o segundo toque de correr tem para virar supervelocidade"
	tap_label = tap[1]
	_line(page, "Dois toques: tempo", tap[2])
	toggle_check = _check(settings.run_toggles, func(on: bool): settings.run_toggles = on; _changed())
	toggle_check.tooltip_text = "Um toque liga a corrida e outro desliga, sem segurar; dois toques seguidos ligam a supervelocidade"
	_line(page, "Correr sem segurar a tecla", toggle_check)
	tap_dodge_check = _check(settings.tap_dodge, func(on: bool): settings.tap_dodge = on; _changed())
	tap_dodge_check.tooltip_text = "Na briga, dois toques numa direção também esquivam para lá"
	_line(page, "Esquivar com dois toques", tap_dodge_check)
	subtitle_pick = OptionButton.new()
	for i in GameSettings.SUBTITLE_SCALES.size():
		subtitle_pick.add_item("%s (%d%%)" % [SUBTITLE_NAMES[i], int(round(GameSettings.SUBTITLE_SCALES[i] * 100))])
	subtitle_pick.select(_nearest(GameSettings.SUBTITLE_SCALES, settings.subtitle_scale))
	subtitle_pick.item_selected.connect(func(i: int): settings.subtitle_scale = GameSettings.SUBTITLE_SCALES[i]; _changed())
	_line(page, "Tamanho das legendas", subtitle_pick)
	subtitle_sample = Kit.text(SUBTITLE_SAMPLE, page, 15, Color.WHITE) # a fala de exemplo no tamanho escolhido
	Kit.title("Teclas", 20, page, Kit.GOLD)
	key_notice = Kit.text("", page, 15, Kit.GOLD)
	key_notice.visible = false
	var known: Array = PlayPrefs.ACTIONS.map(func(action: Array) -> String: return action[0])
	var pads: Array = PlayPrefs.PAD.map(func(action: Array) -> String: return action[0])
	var grouped := {}
	for group: Array in PlayPrefs.GROUPS:
		var head := Kit.row(page)
		_cell(head, group[0], Kit.GOLD).size_flags_horizontal = Control.SIZE_EXPAND_FILL
		for device in ["Teclado e mouse", "Controle"]:
			_cell(head, device, Kit.SOFT).custom_minimum_size.x = KEY_W
		for id: String in group[1]:
			grouped[id] = true
			_key_row(page, id, id in known and (PlayPrefs.defaults()[id] != KEY_NONE or PlayPrefs.MOUSE.has(id)), id in pads)
	direct_button = Kit.button("", page, func(): direct_box.visible = not direct_box.visible; _direct_text())
	direct_box = VBoxContainer.new()
	direct_box.add_theme_constant_override("separation", 12)
	direct_box.visible = false
	page.add_child(direct_box)
	Kit.text("Tudo isto já tem lugar nas janelas e nas rodas. Ponha uma tecla só no que quiser abrir direto.", direct_box, 14)
	for id: String in known:
		if not grouped.has(id) or PlayPrefs.defaults()[id] == KEY_NONE and not PlayPrefs.MOUSE.has(id):
			_key_row(direct_box, id, true, false)
	_direct_text()
	Kit.text("As setas também andam. Esc e Start abrem o menu. Jogando, os números escolhem na barra e as teclas do grupo Tempo mudam a velocidade; observando, os números também mudam. No controle, os analógicos andam e olham.", page, 14)
	restore_keys_button = Kit.button("Restaurar teclas padrão", page, restore_keys)


func _direct_text() -> void:
	direct_button.text = "Atalhos diretos (opcionais) %s" % ("▴" if direct_box.visible else "▾")
	fit()


func _cell(row: Control, caption: String, color: Color) -> Label:
	var label := Label.new()
	label.text = caption
	label.add_theme_font_size_override("font_size", 16)
	label.add_theme_color_override("font_color", color)
	row.add_child(label)
	return label


## #1308: uma ação, a tecla (ou botão do mouse) e o botão do controle; "–" onde ela não existe.
func _key_row(parent: Control, id: String, keyboard: bool, pad: bool) -> void:
	var row := Kit.row(parent)
	var caption := _cell(row, PlayPrefs.action_name(id), Color.WHITE)
	caption.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	caption.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	caption.custom_minimum_size.x = 200
	for on_pad in [false, true]:
		if not (pad if on_pad else keyboard):
			if parent != direct_box:
				var none := _cell(row, "–", Kit.SOFT)
				none.custom_minimum_size.x = KEY_W
				none.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
			continue
		var key := Button.new()
		key.custom_minimum_size = Vector2(KEY_W, 34)
		key.clip_text = true
		key.focus_mode = Control.FOCUS_ALL
		key.pressed.connect(listen.bind(id, on_pad))
		row.add_child(key)
		(pad_buttons if on_pad else key_buttons)[id] = key
	if parent == direct_box:
		var clear := Kit.button("✕", row, func(): settings.bindings = PlayPrefs.clear(settings.bindings, id); _changed())
		clear.custom_minimum_size = Vector2(38, 34)
		clear.tooltip_text = "Tirar a tecla"
		clear_buttons[id] = clear


func _line(parent: Control, caption: String, control: Control) -> void:
	var row := Kit.row(parent)
	var label := Label.new()
	label.text = caption
	label.custom_minimum_size.x = CAPTION_W
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART # o nome comprido quebra, e os controles ficam na mesma coluna
	label.add_theme_font_size_override("font_size", 17)
	row.add_child(label)
	control.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(control)


## Controle deslizante com a porcentagem ao lado: [slider, rótulo, linha].
func _slider(value: float, low: float, high: float, action: Callable) -> Array:
	var line := HBoxContainer.new()
	var slider := HSlider.new()
	slider.min_value = low
	slider.max_value = high
	slider.step = 5
	slider.value = value
	slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	slider.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	slider.focus_mode = Control.FOCUS_ALL
	slider.value_changed.connect(action)
	line.add_child(slider)
	var label := Label.new()
	label.custom_minimum_size.x = 56
	line.add_child(label)
	return [slider, label, line]


## Interruptor que diz o próprio estado ("Ligada"/"Desligada").
func _check(on: bool, action: Callable) -> CheckButton:
	var check := CheckButton.new()
	check.text = "Ligada" if on else "Desligada"
	check.button_pressed = on
	check.focus_mode = Control.FOCUS_ALL
	check.toggled.connect(action)
	check.toggled.connect(func(now: bool): check.text = "Ligada" if now else "Desligada")
	return check


func _nearest(values: Array[float], value: float) -> int:
	var best := 0
	for i in values.size():
		if absf(values[i] - value) < absf(values[best] - value):
			best = i
	return best


func show_tab(index: int) -> void:
	current_tab = clampi(index, 0, pages.size() - 1)
	_cancel_listen()
	for i in pages.size():
		pages[i].visible = i == current_tab
		tab_buttons[i].set_pressed_no_signal(i == current_tab)
	scroll.scroll_vertical = 0
	fit()


## A página rola num quadro da altura que sobra depois do título, das abas, do Voltar e das margens (cabe em qualquer janela).
func fit() -> void:
	if _footer == null or not is_inside_tree(): # ainda montando as páginas
		return
	var box := scroll.get_parent() as VBoxContainer
	var frame := box.get_parent() as Control
	var panel: StyleBox = frame.get_theme_stylebox("panel")
	var gap := float(box.get_theme_constant("separation"))
	var chrome: float = panel.get_margin(SIDE_TOP) + panel.get_margin(SIDE_BOTTOM) + _title.get_combined_minimum_size().y \
		+ _tabs_row.get_combined_minimum_size().y + _footer.get_combined_minimum_size().y + gap * 3
	var room: float = get_viewport_rect().size.y - Kit.SCREEN_MARGIN * 2 - chrome
	scroll.custom_minimum_size.y = clampf(pages[current_tab].get_combined_minimum_size().y, 120.0, maxf(room, 120.0))


func _changed() -> void:
	settings.apply(get_tree())
	settings.save()
	_refresh_labels()


## #1442: a imagem 3D em uso, do jogo e do espaço (esta desce sozinha se a placa não aguenta), ao lado do que foi escolhido.
func say_image() -> void:
	if image_note == null or not is_inside_tree():
		return
	var root := get_tree().root
	image_note.text = image_text(GameSettings.image_in_use(root), root.size)
	space_note.visible = root.has_meta(SPACE_IMAGE)
	if space_note.visible:
		space_note.text = "No espaço, a imagem se ajusta à placa. " + image_text(root.get_meta(SPACE_IMAGE), root.size)


static func image_text(used: Vector2i, window: Vector2i) -> String:
	return "Em uso: %d × %d de %d × %d (%d%%)" % [used.x, used.y, window.x, window.y, roundi(100.0 * used.y / maxf(window.y, 1.0))]


func _refresh_labels() -> void:
	say_image()
	volume_label.text = "%d%%" % int(round(settings.volume * 100))
	music_label.text = "%d%%" % int(round(settings.music_volume * 100))
	sfx_label.text = "%d%%" % int(round(settings.sfx_volume * 100))
	speed_lines_label.text = "%d%%" % int(round(settings.speed_lines * 100))
	speed_view_label.text = "%d%%" % int(round(settings.speed_view * 100))
	sensitivity_label.text = "%d%%" % int(round(settings.mouse_sensitivity * 100))
	zoom_label.text = "%d%%" % int(round(settings.zoom_sensitivity * 100))
	tap_label.text = "%d ms" % settings.tap_ms
	resolution_pick.disabled = settings.fullscreen
	resolution_note.visible = settings.fullscreen
	subtitle_sample.add_theme_font_size_override("font_size", roundi(get_theme_default_font_size() * settings.subtitle_scale)) # a base é a da conversa
	for pad in [false, true]:
		var buttons: Dictionary = pad_buttons if pad else key_buttons
		var base: Dictionary = PlayPrefs.pad_defaults() if pad else PlayPrefs.defaults()
		var chosen: Dictionary = settings.pad_bindings if pad else settings.bindings
		for id in buttons:
			if id == listening and pad == listening_pad:
				continue
			var code := int(chosen.get(id, base[id]))
			buttons[id].text = PlayPrefs.MOUSE[id] if code == KEY_NONE and not pad and PlayPrefs.MOUSE.has(id) else PlayPrefs.key_name(code)
	for id in clear_buttons:
		clear_buttons[id].disabled = not settings.bindings.has(id)


## Espera a próxima tecla para a ação `id` (apertar de novo o mesmo botão cancela).
func listen(id: String, pad := false) -> void:
	var again := listening == id and listening_pad == pad
	_cancel_listen()
	if again:
		return
	listening = id
	listening_pad = pad
	(pad_buttons if pad else key_buttons)[id].text = LISTEN_TEXT


func _cancel_listen() -> void:
	if listening != "":
		listening = ""
		_refresh_labels()


## Tenta pôr `keycode` na ação que espera: reservada é recusada; a de outra ação do mesmo momento troca as duas. A frase diz o que houve.
func bind_key(keycode: int) -> void:
	var id := listening
	listening = ""
	var result := PlayPrefs.assign(settings.pad_bindings if listening_pad else settings.bindings, id, keycode, listening_pad)
	_notice(String(result.message))
	if bool(result.ok):
		if listening_pad:
			settings.pad_bindings = result.bindings
		else:
			settings.bindings = result.bindings
		_changed()
	else:
		_refresh_labels()


func restore_keys() -> void:
	_cancel_listen()
	settings.bindings = {}
	settings.pad_bindings = {}
	_changed()
	_notice("Teclas de volta ao padrão.")


func _notice(text: String) -> void:
	key_notice.text = text
	key_notice.visible = text != ""


## #1458: a tela das conversas com IA por cima de `parent`; `behind` some enquanto ela está aberta, e `done` diz para onde volta o foco.
static func show_account(parent: Control, behind: Control, server, done: Callable) -> Control:
	var screen := AccountScreen.new()
	screen.api = server
	behind.visible = false
	parent.add_child(screen)
	screen.closed.connect(func():
		screen.queue_free()
		behind.visible = true
		done.call())
	screen.focus_default()
	screen.refresh()
	return screen


func focus_default() -> void:
	talk_button.visible = api != null
	tab_buttons[current_tab].grab_focus()


func close() -> void:
	_cancel_listen()
	closed.emit()


func _input(event: InputEvent) -> void:
	if listening == "" or not visible:
		return
	if event is InputEventKey and event.keycode == KEY_ESCAPE:
		if event.pressed:
			_cancel_listen()
			_notice("Troca cancelada.")
	elif listening_pad and event is InputEventJoypadMotion:
		if not event.axis in [JOY_AXIS_TRIGGER_LEFT, JOY_AXIS_TRIGGER_RIGHT] or event.axis_value < 0.5:
			return
		bind_key(PlayPrefs.PAD_CODE + PlayPrefs.PAD_AXIS + event.axis)
	elif not event.is_pressed() or event.is_echo() or listening_pad != event is InputEventJoypadButton:
		return
	elif event is InputEventMouseButton:
		if event.button_index == MOUSE_BUTTON_LEFT or event.button_index > MOUSE_BUTTON_MIDDLE and event.button_index < MOUSE_BUTTON_XBUTTON1 and not listening.begins_with("zoom"):
			return # o clique é da tela, e a roda gira a lista
		bind_key(PlayPrefs.code_of(event))
	elif event is InputEventKey:
		bind_key(event.keycode if event.keycode != KEY_NONE else DisplayServer.keyboard_get_keycode_from_physical(event.physical_keycode))
	elif event is InputEventJoypadButton:
		bind_key(PlayPrefs.code_of(event))
	else:
		return
	get_viewport().set_input_as_handled() # a tecla é a escolha, não um atalho (nem o Esc fecha as Opções)


func _unhandled_input(event: InputEvent) -> void:
	if visible and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		close()
