extends PanelContainer
## #1308: "o mundo", para quem observa (Tab): as pessoas, as histórias, a cidade e o tempo, na coluna da esquerda. As mesmas ações do ☰
## (`observer_menu.gd`), separadas por assunto, e a lista de pessoas inteira. Não para o mundo: a cena segue à vista e ao alcance do mouse.

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const ActionMenu := preload("res://Scenes/action_menu.gd")
## aba -> [nome, ids do ☰ que ela mostra]
const TABS := {"people": ["Pessoas", []], "stories": ["Histórias", ["reports", "next_event", "watch"]],
	"city": ["Cidade", ["city", "leave_building", "floor_up", "floor_down", "world", "space", "newcomer", "spectate"]],
	"time": ["Tempo", ["time_travel", "hour", "year", "sound", "console"]]}

var app
var tab := "people"
var tab_buttons := {}
var list: VBoxContainer
var foot: Label


func _init(p_app, people: Control) -> void:
	app = p_app
	visible = false
	set_anchors_preset(Control.PRESET_LEFT_WIDE)
	offset_left = 8
	offset_right = 296
	offset_top = 64
	offset_bottom = -272
	custom_minimum_size.x = 316 # a lista de pessoas pede isto; as outras abas ficam na mesma largura
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 6)
	add_child(box)
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 3)
	box.add_child(row)
	var group := ButtonGroup.new()
	for id: String in TABS:
		var button := Button.new()
		button.text = TABS[id][0]
		button.toggle_mode = true
		button.button_group = group
		button.add_theme_font_size_override("font_size", 13)
		button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		button.pressed.connect(show_tab.bind(id))
		row.add_child(button)
		tab_buttons[id] = button
	people.size_flags_vertical = Control.SIZE_EXPAND_FILL
	people.add_theme_stylebox_override("panel", StyleBoxEmpty.new())
	people.custom_minimum_size.x = 0
	box.add_child(people)
	list = VBoxContainer.new()
	list.size_flags_vertical = Control.SIZE_EXPAND_FILL
	list.add_theme_constant_override("separation", 6)
	box.add_child(list)
	foot = Label.new()
	foot.add_theme_font_size_override("font_size", 12)
	foot.modulate.a = 0.7
	foot.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(foot)


func toggle(id := "") -> void:
	if visible and (id == "" or id == tab):
		close()
		return
	visible = true
	show_tab(id if id != "" else tab)
	if is_inside_tree():
		tab_buttons[tab].grab_focus()


func close() -> void:
	visible = false
	app.list_panel.visible = false


func show_tab(id: String) -> void:
	tab = id
	for other: String in tab_buttons:
		tab_buttons[other].set_pressed_no_signal(other == id) # sem sinal, o grupo não solta a aba de antes
	foot.text = "%s troca a aba · %s fecha" % ["LB/RB" if PlayPrefs.on_pad else "Q/E", PlayPrefs.label("watch_window")]
	list.visible = id != "people"
	anchor_bottom = 1.0 if id == "people" else 0.0 # a lista ocupa a coluna; as outras abas só o que têm
	offset_bottom = -272.0 if id == "people" else offset_top
	app.list_panel.visible = id == "people"
	if id == "people" and app.list_panel.rows.is_empty():
		app.list_panel.load_page()
	refresh()


func refresh() -> void:
	for child in list.get_children():
		list.remove_child(child)
		child.queue_free()
	var now: Array = app.observer_menu.entries()
	for id: String in TABS[tab][1]:
		var entry := ActionMenu.find(now, id)
		if entry.is_empty():
			continue
		var button := Kit.button(entry.text + ("" if not entry.has("on") else (": sim" if entry.on else ": não")), list, func():
			await entry.run.call()
			if visible and is_inside_tree():
				refresh.call_deferred())
		button.name = id
		button.clip_text = true
		button.tooltip_text = String(entry.get("tip", entry.text))
	if list.visible and list.get_child_count() == 0:
		var none := Label.new()
		none.text = "Nada aqui neste mundo por enquanto."
		none.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		list.add_child(none)


## O botão clicado com o mouse solta o foco: sem isto o Espaço o apertaria de novo e o Tab só andaria entre botões, em vez de fazerem o que a ajuda diz.
func _watch_focus(event: InputEvent) -> void:
	if app.player_mode or app.modal.active:
		return
	if event is InputEventMouseButton and not event.pressed and event.button_index == MOUSE_BUTTON_LEFT:
		(func() -> void:
			var focus: Control = get_viewport().gui_get_focus_owner() if is_inside_tree() else null
			if focus is BaseButton:
				focus.release_focus()).call_deferred()


func _input(event: InputEvent) -> void:
	_watch_focus(event)
	if not is_visible_in_tree() or not event.is_pressed() or event.is_echo() or app.modal.active:
		return
	var way := 0
	if event is InputEventJoypadButton:
		way = {JOY_BUTTON_LEFT_SHOULDER: -1, JOY_BUTTON_RIGHT_SHOULDER: 1}.get(event.button_index, 0)
	elif event is InputEventKey:
		var focus := get_viewport().gui_get_focus_owner() # com o foco fora daqui, as letras são da cena; num campo de texto, são o texto
		if focus is LineEdit or focus == null or not is_ancestor_of(focus):
			return
		way = {KEY_Q: -1, KEY_E: 1}.get(event.keycode, 0)
		if PlayPrefs.is_key(event, "watch_window"):
			close()
			get_viewport().set_input_as_handled()
			return
	if way != 0:
		var ids := TABS.keys()
		show_tab(ids[posmod(ids.find(tab) + way, ids.size())])
		tab_buttons[tab].grab_focus()
		get_viewport().set_input_as_handled()
