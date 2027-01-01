extends VBoxContainer
## #1369: a vida dupla na escolha do personagem: nenhuma, vigilante ou fora da lei, e o nome que o povo vai conhecer. E a mesma pergunta do nome, em janela, para quem decide virar
## alguém no meio da vida. O motor valida e guarda; aqui só se pergunta.

signal changed

const SIDES := [["", "Nenhuma"], ["vigilant", "Vigilante mascarado"], ["outlaw", "Vilão mascarado"]]
const MAX := 24
const BLANK := "Em branco: o motor sorteia"

var side := OptionButton.new()
var called := LineEdit.new()


func _init() -> void:
	add_theme_constant_override("separation", 6)
	for pair in SIDES:
		side.add_item(pair[1])
	side.tooltip_text = "De dia, a sua vida; de máscara, a outra. O que se faz mascarado cai na fama da máscara, até alguém ligar um ao outro."
	side.item_selected.connect(func(_i: int) -> void:
		called.get_parent().visible = side.selected > 0
		changed.emit())
	called.placeholder_text = BLANK
	called.max_length = MAX
	called.text_changed.connect(func(_t: String) -> void: changed.emit())
	_line("Vida dupla", side)
	_line("Nome da máscara", called)
	called.get_parent().visible = false


func _line(text: String, field: Control) -> void:
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 10)
	var title := Label.new()
	title.text = text
	title.custom_minimum_size = Vector2(190, 0)
	row.add_child(title)
	field.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	field.custom_minimum_size = Vector2(0, 38)
	row.add_child(field)
	add_child(row)


## O bloco `persona` da escolha; {} sem vida dupla.
func value() -> Dictionary:
	if side.selected <= 0:
		return {}
	var out := {"side": SIDES[side.selected][0]}
	if called.text.strip_edges() != "":
		out["name"] = called.text.strip_edges()
	return out


## A janela do nome. Em branco, o motor sorteia; fechar desiste.
static func ask_name(owner: Node, which: String, done: Callable) -> ConfirmationDialog:
	var window := ConfirmationDialog.new()
	window.title = "Virar vigilante" if which == "vigilant" else "Virar vilão"
	window.ok_button_text = "Vestir este nome"
	window.cancel_button_text = "Desistir"
	var box := VBoxContainer.new()
	var ask := Label.new()
	ask.text = "Que nome o povo vai conhecer?"
	box.add_child(ask)
	var field := LineEdit.new()
	field.placeholder_text = BLANK
	field.max_length = MAX
	field.custom_minimum_size = Vector2(320, 40)
	box.add_child(field)
	window.add_child(box)
	window.register_text_enter(field)
	window.confirmed.connect(func() -> void:
		window.queue_free()
		done.call(field.text.strip_edges()))
	window.canceled.connect(window.queue_free)
	owner.add_child(window)
	window.popup_centered()
	field.grab_focus()
	return window
