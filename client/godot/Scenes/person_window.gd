extends PanelContainer
## #1308: "quem eu sou", numa janela só (Tab): Mochila, Minha história, Carreira, Vida e Ficha. Abre na última aba usada. No alto ficam as ações da
## pessoa que existem agora (trocar de corpo, cuidar de si, entrar na mente, poderes, viajar no tempo) e a fila, cada item com o seu ✕.
## Só desenha: o conteúdo é o que o motor disse a `player_hud.gd` e `player_frame.gd`, e cada botão é um pedido a ele.

const SuspicionView := preload("res://Scenes/suspicion_view.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const LifeMenu := preload("res://Scenes/life_menu.gd")
const FavorCards := preload("res://Scenes/favor_cards.gd") ## #1444
const TABS: Array[Array] = [["backpack", "Mochila"], ["goals", "Minha história"], ["favors", "Pedidos"], ["career", "Carreira"], ["life", "Vida"], ["card", "Ficha"]]
const WIDTH := 720.0
const MARGIN := 28.0 ## px livres até a borda da tela
const BAD := Color("ff9a8a")

var frame ## player_frame.gd
var hud = null ## player_hud.gd, posto por quem abre
var actions_of: Callable = func() -> Array: return [] ## o app liga: as ações da pessoa agora ([{id, text, run, on}])
var tab := "backpack"
var tab_buttons := {}
var pages := {}
var actions: HFlowContainer
var queue_row: HFlowContainer
var pin: CheckButton
var scroll: ScrollContainer
var life_page: VBoxContainer
var life_box: VBoxContainer
var card_box: VBoxContainer
var foot: Label
var doubt: Label ## #1462: quem suspeita, por quê e o que vem depois
var access: Label ## #1462: até onde quem possui alcança a mente da pessoa
var _title: Label
var _box: VBoxContainer


func _init(p_frame) -> void:
	frame = p_frame
	visible = false
	mouse_filter = Control.MOUSE_FILTER_STOP
	var back := StyleBoxFlat.new()
	back.bg_color = Color(0.05, 0.06, 0.09, 0.95)
	back.set_corner_radius_all(12)
	back.set_content_margin_all(16)
	add_theme_stylebox_override("panel", back)
	set_anchors_and_offsets_preset(Control.PRESET_CENTER)
	grow_horizontal = Control.GROW_DIRECTION_BOTH
	grow_vertical = Control.GROW_DIRECTION_BOTH
	custom_minimum_size.x = WIDTH
	minimum_size_changed.connect(func() -> void: fit.call_deferred()) # o texto que quebra em linhas só sabe a altura depois de desenhado
	_box = VBoxContainer.new()
	_box.add_theme_constant_override("separation", 10)
	add_child(_box)
	_title = _line(_box, "", 20, Color("ffe9a6"))
	access = _line(_box, "", 14, Color("c9b6f2"))
	access.visible = false
	doubt = _line(_box, "", 14, SuspicionView.AMBER)
	doubt.visible = false
	actions = _flow()
	queue_row = _flow()
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 6)
	_box.add_child(row)
	var group := ButtonGroup.new()
	for pair in TABS:
		var button := Kit.button(pair[1], row, show_tab.bind(pair[0]))
		button.toggle_mode = true
		button.button_group = group
		button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		tab_buttons[pair[0]] = button
	scroll = ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.follow_focus = true
	_box.add_child(scroll)
	var holder := VBoxContainer.new()
	holder.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.add_child(holder)
	life_page = _page_box() # #1444: o que a vida pede e quer, as contas, a casa, a saúde e, embaixo, o que dá para pedir ou decidir
	life_page.add_child(frame.goals.life)
	life_page.add_child(frame.career_panel.home)
	life_box = _page_box()
	life_page.add_child(life_box)
	card_box = _page_box()
	pages = {"backpack": frame.inventory, "goals": frame.goals, "favors": frame.goals.favors_box, "career": frame.career_panel, "life": life_page, "card": card_box}
	for id in pages:
		var page: Control = pages[id]
		if page is PanelContainer:
			page.add_theme_stylebox_override("panel", StyleBoxEmpty.new())
		page.visible = false
		page.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		page.minimum_size_changed.connect(fit)
		holder.add_child(page)
	frame.goals.favor_answered.connect(_answer_favor) # #1444
	frame.goals.favors_changed.connect(_count_favors)
	frame.goals.favor_arrived.connect(_favor_arrived)
	foot = _line(_box, "", 13, Color(1, 1, 1, 0.6))
	foot.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER


func _flow() -> HFlowContainer:
	var flow := HFlowContainer.new()
	flow.add_theme_constant_override("h_separation", 6)
	flow.add_theme_constant_override("v_separation", 6)
	_box.add_child(flow)
	return flow


static func _page_box() -> VBoxContainer:
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 10)
	return box


static func _line(parent: Control, text: String, size: int, color: Color) -> Label:
	var label := Label.new()
	label.text = text
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_color", color)
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.custom_minimum_size.x = 200
	label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(label)
	return label


# --- abrir, trocar de aba e fechar --------------------------------------------------------------------------------------------------------------


func is_open(id := "") -> bool:
	return visible and (id == "" or tab == id)


## Sem `id`, a última aba. Na aba que já está aberta, fecha.
func toggle(id := "") -> void:
	if is_open(id):
		close()
		return
	if id != "":
		tab = id
	visible = true
	refresh_top()
	show_tab(tab)
	if is_inside_tree():
		tab_buttons[tab].grab_focus()


func close() -> void:
	visible = false
	for page: Control in pages.values():
		page.visible = false # quem lê só a página (`goals.is_open`) a vê fechada


func show_tab(id: String) -> void:
	tab = id
	for key in pages:
		pages[key].visible = visible and key == id
		tab_buttons[key].set_pressed_no_signal(key == id)
	scroll.scroll_vertical = 0
	if id == "card":
		_fill_card()
	elif id == "life":
		_fill_life()
	fit()


func step_tab(way: int) -> void:
	var ids: Array = TABS.map(func(pair: Array) -> String: return pair[0])
	show_tab(ids[posmod(ids.find(tab) + way, ids.size())])
	if is_inside_tree():
		tab_buttons[tab].grab_focus()


## A tecla que a abriu a fecha; Q e E (LB e RB) trocam a aba. Lida antes da interface, que usaria o Tab para pular de botão em botão.
func _input(event: InputEvent) -> void:
	if not is_visible_in_tree() or not event.is_pressed() or event.is_echo():
		return
	var way := 0
	if event is InputEventKey:
		way = {KEY_Q: -1, KEY_E: 1}.get(event.keycode, 0)
	elif event is InputEventJoypadButton:
		way = {JOY_BUTTON_LEFT_SHOULDER: -1, JOY_BUTTON_RIGHT_SHOULDER: 1}.get(event.button_index, 0)
	if PlayPrefs.is_key(event, "person_menu") or event is InputEventJoypadButton and event.button_index == JOY_BUTTON_B:
		_leave()
	elif way != 0:
		step_tab(way)
	else:
		return
	get_viewport().set_input_as_handled()


## Fecha por quem abriu, que também devolve o cursor.
func _leave() -> void:
	if hud != null:
		hud.toggle_tab(tab)
	else:
		close()


## A altura é a do conteúdo, até a da tela; só o que não cabe rola.
func fit() -> void:
	if not is_inside_tree() or not visible:
		return
	var chrome := 0.0
	for part: Control in _box.get_children():
		if part != scroll and part.visible:
			chrome += part.get_combined_minimum_size().y + 10.0
	var room := get_viewport_rect().size.y - MARGIN * 2.0 - 32.0 - chrome
	scroll.custom_minimum_size.y = clampf(pages[tab].get_combined_minimum_size().y, 60.0, maxf(room, 60.0))
	reset_size()
	global_position = ((get_viewport_rect().size - size) / 2.0).round() # `reset_size` cresce só para baixo: a janela fica no meio


# --- o alto: quem é, o que pode e a fila --------------------------------------------------------------------------------------------------------


## #1444: quantos pedidos esperam resposta, na própria aba.
func _count_favors() -> void:
	var count := FavorCards.waiting(frame.goals.favors)
	tab_buttons["favors"].text = "Pedidos" if count == 0 else "Pedidos (%d)" % count


func refresh_top() -> void:
	_count_favors()
	_title.text = frame.name_label.text
	access.text = access_text(hud.mind_access) if hud != null else ""
	access.visible = access.text != ""
	doubt.text = SuspicionView.sheet_text(hud.suspicion.view) if hud != null else ""
	doubt.visible = doubt.text != ""
	foot.text = "%s   troca a aba      %s   fecha" % ["LB / RB" if PlayPrefs.on_pad else "Q / E", PlayPrefs.label("person_menu")]
	_clear(actions)
	for entry: Dictionary in actions_of.call():
		var text: String = entry.text
		if entry.has("on"):
			text += ": sim" if entry.on else ": não"
		Kit.button(text, actions, func(): _run(entry)).name = entry.id
	actions.visible = actions.get_child_count() > 0
	show_queue()


## #1462: o nível com nome, o que ele dá e como chegar ao seguinte; "" para o personagem próprio, que sabe tudo o que ele sabe.
static func access_text(view: Dictionary) -> String:
	if view.is_empty():
		return ""
	var text := "Mente: %s. %s." % [view.get("name", ""), view.get("reach", "")]
	if view.get("next") != null:
		text += "\nPróximo nível: %s (%d de %d)." % [view.next, floori(float(view.get("access", 0))), int(view.get("nextAt", 0))]
	if view.get("how") != null:
		text += " %s." % view.how
	return text


func _run(entry: Dictionary) -> void:
	if entry.has("on"):
		await entry.run.call() # liga e desliga aqui mesmo
		refresh_top()
		return
	_leave()
	entry.run.call()


## A fila de ações do corpo, cada uma com o seu ✕.
func show_queue() -> void:
	_clear(queue_row)
	var list: Array = frame.queue_names
	queue_row.visible = not list.is_empty()
	if list.is_empty():
		return
	var label := Label.new()
	label.text = "Fila:"
	queue_row.add_child(label)
	for i in list.size():
		var button := Kit.button("%s  ✕" % list[i], queue_row, func(): if hud != null: hud.cancel_queued(i))
		button.tooltip_text = "Tirar da fila"


static func _clear(box: Control) -> void:
	for child in box.get_children():
		box.remove_child(child)
		child.queue_free()


# --- Vida e Ficha ------------------------------------------------------------------------------------------------------------------------------


func _fill_life() -> void:
	_clear(life_box)
	if hud == null:
		return
	_line(life_box, "Lendo…", 15, Color(1, 1, 1, 0.7))
	var own: Dictionary = await hud.life_entry()
	if tab != "life" or not visible:
		return
	_clear(life_box)
	if own.is_empty():
		_line(life_box, hud.LIFE_EMPTY, 15, Color(1, 1, 1, 0.8))
		return
	for asked: Dictionary in LifeMenu.entries(own):
		if String(asked.verb) != "life_proposal":
			Kit.button(asked.text, life_box, func(): _ask(asked))
			continue
		_line(life_box, String(asked.text).trim_suffix(" ▸"), 16, Color("ffe9a6"))
		var answers := HFlowContainer.new()
		for reply: Dictionary in LifeMenu.entries(asked): # primeiro o que muda e o prazo, e só depois as respostas
			if reply.get("disabled", false):
				_line(life_box, reply.text, 14, Color(1, 1, 1, 0.85))
			else:
				Kit.button(reply.text, answers, func(): _ask(reply))
		life_box.add_child(answers)


## #1444: a resposta a um pedido vale na hora e a janela fica aberta, com o pedido já mudado.
func _answer_favor(id: int, verb: String) -> void:
	if hud == null:
		return
	await hud.interact({"text": "Pedido", "kind": "favor", "id": id, "verb": verb, "resource": -1})
	await hud.load_goals()


func _favor_arrived(card: Dictionary) -> void:
	if hud != null:
		hud.warning.emit("%s pede a sua ajuda: %s. Responda em Pedidos (%s)." % [String(card.get("who", "")), String(card.get("name", "")).to_lower(), PlayPrefs.label("person_menu")])


func _ask(entry: Dictionary) -> void:
	_leave()
	hud.interact(entry)


## A ficha do corpo por inteiro, e a escolha de deixá-la na tela (vale também na luta).
func _fill_card() -> void:
	_clear(card_box)
	pin = CheckButton.new()
	pin.text = "Fixar na tela"
	pin.button_pressed = frame.focus.pinned()
	pin.toggled.connect(func(on: bool): frame.focus.pin(on))
	card_box.add_child(pin)
	for text in frame.card_lines():
		_line(card_box, text, 15, Color.WHITE)
	for need: Array in frame.need_levels():
		var row := HBoxContainer.new()
		var label := _line(row, need[0], 15, Color.WHITE)
		label.custom_minimum_size.x = 150
		label.size_flags_horizontal = Control.SIZE_SHRINK_BEGIN
		var bar := ProgressBar.new()
		bar.max_value = 100.0
		bar.value = need[1]
		bar.custom_minimum_size.y = 18
		bar.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		bar.mouse_filter = Control.MOUSE_FILTER_IGNORE
		row.add_child(bar)
		card_box.add_child(row)
