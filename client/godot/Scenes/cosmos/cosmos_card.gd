extends PanelContainer
## #689: a ficha do que foi clicado: nome, tipo e os números que o servidor deu.

const Text := preload("res://Scenes/cosmos/cosmos_text.gd")
const NakedEye := preload("res://Scenes/cosmos/cosmos_naked_eye.gd")
const Voyage := preload("res://Scenes/cosmos/cosmos_voyage.gd")

var view
var shown := {}
var _title: Label
var _kind: Label
var _rows: GridContainer


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_STOP
	custom_minimum_size = Vector2(300, 0)
	visible = false
	minimum_size_changed.connect(reset_size) # o texto que quebra só sabe a altura depois de saber a largura
	var column := VBoxContainer.new()
	add_child(column)
	var head := HBoxContainer.new()
	column.add_child(head)
	_title = Label.new()
	_title.add_theme_font_size_override("font_size", 21)
	_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_title.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	head.add_child(_title)
	var shut := Button.new()
	shut.text = "×"
	shut.tooltip_text = "Fechar a ficha"
	shut.focus_mode = Control.FOCUS_NONE
	shut.pressed.connect(hide_card)
	head.add_child(shut)
	_kind = Label.new()
	_kind.modulate = Color(0.75, 0.84, 1.0)
	column.add_child(_kind)
	column.add_child(HSeparator.new())
	_rows = GridContainer.new()
	_rows.columns = 2
	_rows.add_theme_constant_override("h_separation", 14)
	column.add_child(_rows)


func hide_card() -> void:
	visible = false
	shown = {}


func show_for(what: Dictionary) -> void:
	var lines: Array = []
	var title: String = view.name_of(what)
	var kind := ""
	var restricted: bool = view.host.has_character() and what.kind in ["body", "star", "universe"]
	match "" if restricted else String(what.kind):
		"body":
			if String(what.id).begins_with("incursion:"):
				kind = "Planeta de outro universo"
				for i in view.data.incursions:
					if "incursion:" + i.id == what.id:
						lines = [["Estágio", Text.STAGES.get(i.stage, i.stage)], ["Avanço", Text.number(i.progress * 100.0) + "%"], ["Prazo", Text.span(i.deadline_ms - view.now_ms)]]
			else:
				var b: Dictionary = view.model.body(what.id)
				kind = Text.KINDS.get(b.kind, b.kind)
				lines = Text.body(b, view.model, view.data.events, view.now_ms)
		"star":
			var s: Dictionary = view.data.neighbour(what.id)
			if not s.is_empty():
				kind = Text.KINDS.get(s.kind, s.kind)
				lines = Text.star(s, view.data.events, view.now_ms)
		"universe":
			kind = "Universo"
			for u in view.data.universes:
				if u.id == what.id:
					lines = Text.universe(u, view.data.universes, view.data.incursions, view.data.universe.id, view.data.universe.get("name", ""))
		"craft":
			var c: Dictionary = view.craft_of(what.id)
			if not c.is_empty():
				kind = Voyage.kind(c)
				lines = Voyage.lines(c, view.now_ms)
		"city":
			kind = "Cidade"
			for c in view.host.cities():
				if c.id == what.id:
					lines = [["Moradores", Text.number(c.people)], ["Largura", Text.length(c.half * 2.0)]]
	if restricted:
		kind = "Outro universo" if what.kind == "universe" else "Astro no céu"
		lines = NakedEye.lines(what, view)
	shown = what
	_title.text = title
	_kind.text = kind
	for child in _rows.get_children():
		child.queue_free()
		_rows.remove_child(child)
	for line in lines:
		var name_label := Label.new()
		name_label.text = line[0]
		name_label.modulate = Color(1, 1, 1, 0.65)
		_rows.add_child(name_label)
		var value := Label.new()
		value.text = str(line[1])
		value.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		value.custom_minimum_size.x = 150
		_rows.add_child(value)
	visible = true
	reset_size()


## O relógio anda entre uma leitura do servidor e outra: a ficha de uma nave acompanha, como o nome ao lado dela.
func tick() -> void:
	if not visible or shown.get("kind", "") != "craft":
		return
	var c: Dictionary = view.craft_of(shown.id)
	if c.is_empty():
		return
	var lines := Voyage.lines(c, view.now_ms)
	if lines.size() * 2 != _rows.get_child_count():
		show_for(shown)
		return
	for i in lines.size():
		for side in 2:
			var label: Label = _rows.get_child(i * 2 + side)
			if label.text != str(lines[i][side]):
				label.text = str(lines[i][side])


## O texto inteiro (testes e leitor).
func text() -> String:
	var out := _title.text + "\n" + _kind.text
	for child in _rows.get_children():
		out += "\n" + child.text
	return out
