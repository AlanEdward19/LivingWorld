extends PanelContainer
## #1181: o painel de quem administra: as viagens em curso, a chance de cada uma chegar e as ordens. Só nasce com o token de administrador e
## só abre por escolha: aberto, a vista mostra o que ninguém do mundo sabe. Quem decide o efeito e a chance é o motor.

const Voyage := preload("res://Scenes/cosmos/cosmos_voyage.gd")
const Text := preload("res://Scenes/cosmos/cosmos_text.gd")
const EMPTY := "Nenhuma nave a caminho."

var view
var picked := "" ## a viagem escolhida
var said := "" ## a resposta da última ordem
var waiting := false
var _list: VBoxContainer
var _orders: VBoxContainer
var _hazard: OptionButton
var _note: Label
var _buttons: Array[Button] = []


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_STOP
	custom_minimum_size = Vector2(330, 0)
	visible = false
	minimum_size_changed.connect(reset_size) # o texto que quebra só sabe a altura depois de saber a largura
	var column := VBoxContainer.new()
	add_child(column)
	var head := Label.new()
	head.text = "Viagens a caminho"
	head.add_theme_font_size_override("font_size", 19)
	column.add_child(head)
	_list = VBoxContainer.new()
	column.add_child(_list)
	_orders = VBoxContainer.new()
	column.add_child(_orders)
	var row := HBoxContainer.new()
	_orders.add_child(row)
	_button(row, "Abastecer", "Completa o tanque, com folga", {"kind": "refuel"})
	_button(row, "Consertar", "Casco inteiro, ar e comida cheios", {"kind": "repair"})
	_button(row, "Desviar", "Desce longe do mapa: ninguém daqui a vê cair", {"kind": "divert"})
	row = HBoxContainer.new()
	_orders.add_child(row)
	_hazard = OptionButton.new()
	_hazard.focus_mode = Control.FOCUS_NONE
	_hazard.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(_hazard)
	_button(row, "Causar", "O problema escolhido acontece agora", {"kind": "fault"})
	row = HBoxContainer.new()
	_orders.add_child(row)
	_button(row, "Garantir a chegada", "Nada mais dá errado com ela", {"kind": "ensure"})
	_button(row, "Impedir a chegada", "O motor para e ninguém a acha", {"kind": "prevent"})
	_note = Label.new()
	_note.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_note.custom_minimum_size.x = 310
	column.add_child(_note)


func _button(row: Control, text: String, tip: String, order: Dictionary) -> void:
	var button := Button.new()
	button.text = text
	button.tooltip_text = tip
	button.focus_mode = Control.FOCUS_NONE
	button.pressed.connect(func() -> void: give(order))
	row.add_child(button)
	_buttons.append(button)


func craft() -> Dictionary:
	for c in view.data.overseen:
		if c.id == picked:
			return c
	return {}


## Refaz a lista com o que o servidor disse por último.
func fill() -> void:
	if craft().is_empty():
		picked = view.data.overseen[0].id if not view.data.overseen.is_empty() else ""
	for child in _list.get_children():
		_list.remove_child(child)
		child.queue_free()
	for c in view.data.overseen:
		var button := Button.new()
		button.focus_mode = Control.FOCUS_NONE
		button.toggle_mode = true
		button.button_pressed = c.id == picked
		button.alignment = HORIZONTAL_ALIGNMENT_LEFT
		button.text = "%s  ·  chance de chegar: %s" % [c.name, Voyage.percent(c.chance)]
		button.tooltip_text = "Ver e seguir"
		button.pressed.connect(func() -> void:
			picked = c.id
			said = ""
			view.choose({"kind": "craft", "id": c.id})
			fill())
		_list.add_child(button)
	if _hazard.item_count != view.data.hazards.size():
		_hazard.clear()
		for h in view.data.hazards:
			_hazard.add_item(str(h.get("name", h.get("id", ""))))
	_orders.visible = picked != ""
	_note.text = said if said != "" else ("" if picked != "" else EMPTY)
	for button in _buttons:
		button.disabled = waiting
	reset_size()


func give(order: Dictionary) -> void:
	var c := craft()
	if waiting or c.is_empty():
		return
	var body := order.duplicate()
	if body.kind == "fault":
		if _hazard.selected < 0:
			return
		body["hazard"] = view.data.hazards[_hazard.selected].id
	waiting = true
	said = "Mandando…"
	fill()
	var got: Dictionary = await view.data.order(c.id, body)
	if not is_inside_tree():
		return
	waiting = false
	if got.ok and not got.craft.is_empty():
		var now: Dictionary = got.craft
		said = "%s: a chance de chegar era %s e agora é %s. %s" % [Voyage.ORDERS.get(body.kind, body.kind).capitalize().left(1) + Voyage.ORDERS.get(body.kind, body.kind).substr(1), Voyage.percent(got.before), Voyage.percent(now.chance),
			"Chega em %s." % Text.span(now.eta_ms - view.now_ms) if not is_nan(now.eta_ms) else "Assim não chega."]
	else:
		said = "Não deu: " + str(got.get("why", "a resposta não veio inteira"))
	fill()
