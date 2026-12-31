extends Control
## Tela de título: nome do jogo sobre o mundo girando ao fundo e poucos botões grandes. "Continuar" só aparece
## quando há um mundo para voltar, já com nome, ano, quantas pessoas vivem nele e o lugar de onde veio (dados de
## `GET /worlds`, AD-175).
## #539 (AD-390): o layout não se mexe depois do 1º quadro. A vaga do Continuar e a do início rápido existem desde o começo (o
## Continuar fica invisível na vaga dele; o início rápido é um botão "Início rápido…" desligado até a sonda dizer o nome), e todos
## os botões têm a mesma altura. Antes "Sandbox: casal" e o Continuar entravam 1–3 s depois e empurravam o resto.

signal continue_pressed()
signal new_world_pressed()
signal my_worlds_pressed()
signal options_pressed()
signal account_pressed() ## #329: "Conta Claude" (a conta do servidor para conversar pelo Claude)
signal quick_start_pressed(period_id: String) ## #252: período que o servidor oferece num botão (cria e abre o mundo direto)
signal quick_new_pressed(period_id: String) ## #539: "Novo" ao lado: outro mundo do período do zero (o botão principal retoma o salvo)
signal quit_pressed()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const CalendarText := preload("res://Scenes/calendar_text.gd") ## #557: "Continuar · ano 1" no primeiro ano, como o relógio
const BUTTON_HEIGHT := 56 ## #539: uma altura só para os botões do título ("Conta Claude" tinha 44)
const CONTINUE_HEIGHT := 72 ## o Continuar tem duas linhas (nome; ano, pessoas e lugar)
const QUICK_NEW_WIDTH := 112
const QUICK_PLACEHOLDER := "Início rápido…"

var continue_slot: Control ## #539: a vaga do Continuar, sempre no layout (o botão aparece e some dentro dela)
var continue_button: Button
var new_world_button: Button
var my_worlds_button: Button
var options_button: Button
var account_button: Button
var quit_button: Button
var quick_buttons: Array[Button] = [] ## um por período `card.quickStart` (ex.: "Sandbox: casal")
var quick_new_buttons: Array[Button] = [] ## #539: o "Novo" de cada um, na mesma linha
var quick_rows: Array[HBoxContainer] = [] ## #539: a linha de cada início rápido (a 1ª existe desde o 1º quadro, ainda sem nome)
var quick_ids: Array[String] = [] ## #539: o período de cada linha ("" = a vaga ainda sem nome)
var _box: VBoxContainer
var status_label: Label
var world_info: Dictionary = {} ## {name, year, population, period}; vazio = sem mundo para continuar


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var box := Kit.screen(self, 560, false)
	_box = box
	var logo := Kit.title("LIVING WORLD", 64, box, Color("fff4d6"))
	logo.autowrap_mode = TextServer.AUTOWRAP_OFF
	logo.add_theme_constant_override("outline_size", 10)
	logo.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.55))
	preload("res://Scenes/menu/brand.gd").over(logo) # #1374
	Kit.title("Um mundo que continua vivo, mesmo quando você só observa", 18, box, Kit.SOFT)
	Kit.spacer(box, 28)
	continue_slot = Control.new()
	continue_slot.name = "continue_slot"
	continue_slot.custom_minimum_size.y = CONTINUE_HEIGHT
	box.add_child(continue_slot)
	continue_button = Kit.big_button("Continuar", continue_slot, func(): continue_pressed.emit(), CONTINUE_HEIGHT)
	continue_button.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	continue_button.visible = false
	new_world_button = Kit.big_button("Novo mundo", box, func(): new_world_pressed.emit(), BUTTON_HEIGHT)
	_quick_row("", QUICK_PLACEHOLDER) # a vaga do início rápido: desligada até o servidor dizer quais há
	my_worlds_button = Kit.big_button("Meus mundos", box, func(): my_worlds_pressed.emit(), BUTTON_HEIGHT)
	options_button = Kit.big_button("Opções", box, func(): options_pressed.emit(), BUTTON_HEIGHT)
	account_button = Kit.big_button("Conta Claude", box, func(): account_pressed.emit(), BUTTON_HEIGHT)
	quit_button = Kit.big_button("Sair", box, func(): quit_pressed.emit(), BUTTON_HEIGHT)
	Kit.spacer(box, 12)
	status_label = Kit.text("Procurando o mundo…", box, 15)
	status_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER


## #252: os períodos de início rápido que o servidor declara (`card.quickStart`): um botão cada, logo abaixo de "Novo mundo".
## `periods` é a lista de `GET /periods`; sem nenhum, nenhum botão. Nada aqui sabe o nome de um período.
## #539: a 1ª linha já está no layout desde o 1º quadro (desligada, "Início rápido…") e só ganha nome e ação aqui; cada linha tem
## o botão principal (retoma o mundo salvo desse período, ou cria um) e o "Novo" (sempre um mundo do zero).
func set_quick_starts(periods: Array) -> void:
	var offered: Array = []
	for item in periods:
		var card: Dictionary = item.get("card", {}) if item is Dictionary else {}
		if bool(card.get("quickStart", false)):
			offered.append([String(item.periodId), String(card.get("name", item.periodId)), _packs_note(card)])
	while quick_rows.size() > maxi(offered.size(), 1):
		var extra: HBoxContainer = quick_rows.pop_back()
		quick_ids.pop_back()
		quick_buttons.pop_back()
		quick_new_buttons.pop_back()
		extra.queue_free()
	for i in offered.size():
		if i >= quick_rows.size():
			_quick_row(offered[i][0], offered[i][1])
		_fill_quick_row(i, offered[i][0], offered[i][1], offered[i][2])
	if offered.is_empty(): # nenhum período de início rápido: a vaga some (só acontece com um servidor sem nenhum)
		quick_rows[0].visible = false
	focus_default()


func _quick_row(id: String, label: String) -> void:
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 10)
	_box.add_child(row)
	_box.move_child(row, new_world_button.get_index() + 1 + quick_rows.size())
	var main := Kit.big_button(label, row, func(): pass, BUTTON_HEIGHT)
	main.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var fresh := Kit.big_button("Novo", row, func(): pass, BUTTON_HEIGHT)
	fresh.custom_minimum_size.x = QUICK_NEW_WIDTH
	fresh.add_theme_font_size_override("font_size", 17)
	quick_rows.append(row)
	quick_ids.append(id)
	quick_buttons.append(main)
	quick_new_buttons.append(fresh)
	_fill_quick_row(quick_rows.size() - 1, id, label)


## #812: os pacotes com que o mundo já vem, e onde mudá-los.
static func _packs_note(card: Dictionary) -> String:
	var names: PackedStringArray = []
	for pack in card.get("packs", []):
		names.append(String(pack.name))
	return "" if names.is_empty() else "\nVem com: %s. Para tirar ou pôr pacotes, escolha-o em Novo mundo." % ", ".join(names)


func _fill_quick_row(index: int, id: String, label: String, packs_note := "") -> void:
	var row := quick_rows[index]
	var main := quick_buttons[index]
	var fresh := quick_new_buttons[index]
	quick_ids[index] = id
	row.visible = true
	row.name = "quick_row_" + (id if id != "" else "vaga")
	main.name = "quick_" + id if id != "" else "quick_placeholder"
	main.text = label
	main.disabled = id == ""
	fresh.disabled = id == ""
	main.tooltip_text = "" if id == "" else "Volta ao seu %s salvo (ou cria um, se ainda não há)." % label + packs_note
	fresh.tooltip_text = "" if id == "" else "Começa outro %s do zero; o salvo continua em Meus mundos." % label + packs_note
	for connection in main.pressed.get_connections():
		main.pressed.disconnect(connection.callable)
	for connection in fresh.pressed.get_connections():
		fresh.pressed.disconnect(connection.callable)
	if id != "":
		main.pressed.connect(func(): quick_start_pressed.emit(id))
		fresh.pressed.connect(func(): quick_new_pressed.emit(id))


## #539: enquanto um início rápido está a caminho do servidor, nenhum botão de início rápido aceita outro clique.
func set_quick_busy(busy: bool) -> void:
	for i in quick_buttons.size():
		quick_buttons[i].disabled = busy or quick_ids[i] == ""
		quick_new_buttons[i].disabled = busy or quick_ids[i] == ""


## `info` vazio esconde o Continuar; com mundo, o botão diz qual é.
func set_continue(info: Dictionary) -> void:
	world_info = info
	continue_button.visible = not info.is_empty()
	if not info.is_empty():
		var details: PackedStringArray = []
		if info.has("year"):
			details.append(CalendarText.year_text(int(info.year), false))
		if info.has("population"):
			details.append("%d %s" % [int(info.population), "pessoa" if int(info.population) == 1 else "pessoas"])
		if String(info.get("period", "")) != "":
			details.append(String(info.period))
		var world_name := String(info.get("name", ""))
		continue_button.text = continue_text(world_name, " · ".join(details))
	focus_default()


## #260: "Continuar: Nome\nano 3 · 2 pessoas"; um mundo sem nome de verdade ("Mundo sem nome") não é anunciado como se fosse do jogador.
static func continue_text(world_name: String, details: String) -> String:
	if world_name.strip_edges() == "" or world_name.strip_edges().to_lower() in ["mundo sem nome", "mundo inicial"]:
		return "Continuar\n%s" % details if details != "" else "Continuar"
	return "Continuar: %s\n%s" % [world_name, details]


func set_status(text: String, ok: bool) -> void:
	status_label.text = text
	status_label.add_theme_color_override("font_color", Kit.OK if ok else Kit.SOFT)


func focus_default() -> void:
	if not is_inside_tree():
		return
	var chain: Array = [continue_button, new_world_button]
	for i in quick_buttons.size():
		if quick_rows[i].visible and not quick_buttons[i].disabled:
			chain.append(quick_buttons[i])
	chain.append_array([my_worlds_button, options_button, account_button, quit_button])
	Kit.chain_focus(chain)
	for i in quick_buttons.size(): # o "Novo" fica à direita do botão da linha (setas para os lados); cima e baixo seguem a coluna
		var main := quick_buttons[i]
		var fresh := quick_new_buttons[i]
		main.focus_neighbor_right = main.get_path_to(fresh)
		fresh.focus_neighbor_left = fresh.get_path_to(main)
		if main.focus_neighbor_bottom != NodePath():
			fresh.focus_neighbor_bottom = fresh.get_path_to(main.get_node(main.focus_neighbor_bottom))
			fresh.focus_neighbor_top = fresh.get_path_to(main.get_node(main.focus_neighbor_top))
	(continue_button if continue_button.visible else new_world_button).grab_focus()
