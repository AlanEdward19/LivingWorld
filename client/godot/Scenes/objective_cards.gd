extends RefCounted
## #1444: as peças das telas de objetivos (Minha história, Carreira e Vida): cartões, títulos, anéis e barras com o mesmo desenho, para se entender
## de relance. Nenhum texto nem número nasce aqui.

const Ring := preload("res://Scenes/objective_ring.gd")
const GOLD := Color("ffe9a6")
const SOFT := Color(1, 1, 1, 0.68)
const BAD := Color("ff9a8a")
const OK := Color("8fdc9a")


## Um cartão; `accent` acende a borda da esquerda e um fundo leve da mesma cor (o que pede atenção).
static func card(parent: Control, accent := Color.TRANSPARENT) -> VBoxContainer:
	var panel := PanelContainer.new()
	var style := StyleBoxFlat.new()
	var lit := accent.a > 0.0
	style.bg_color = Color(0.13, 0.16, 0.22, 0.95).lerp(Color(accent, 0.95), 0.1 if lit else 0.0)
	style.set_corner_radius_all(10)
	style.set_content_margin_all(12)
	if lit:
		style.border_width_left = 4
		style.border_color = accent
	panel.add_theme_stylebox_override("panel", style)
	panel.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(panel)
	var box := column(panel, 6)
	return box


static func column(parent: Control, separation := 4) -> VBoxContainer:
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", separation)
	box.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(box)
	return box


static func row(parent: Control, separation := 12) -> HBoxContainer:
	var line := HBoxContainer.new()
	line.add_theme_constant_override("separation", separation)
	line.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(line)
	return line


static func grid(parent: Control, columns := 2) -> GridContainer:
	var cells := GridContainer.new()
	cells.columns = columns
	cells.add_theme_constant_override("h_separation", 8)
	cells.add_theme_constant_override("v_separation", 8)
	cells.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	cells.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(cells)
	return cells


static func text(parent: Control, content: String, size := 15, color := Color.WHITE) -> Label:
	var label := Label.new()
	label.text = content
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_color", color)
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.custom_minimum_size.x = 120
	label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(label)
	return label


## O título de uma parte da tela.
static func heading(parent: Control, content: String) -> Label:
	return text(parent, content, 17, GOLD)


## Um anel e, ao lado, o que ele mede: devolve a coluna dos textos.
static func ringed(parent: Control, value: float, inside: String, done := false, side := 46.0, color := Color("ffd27a")) -> VBoxContainer:
	var line := row(parent)
	line.add_child(Ring.new(value, inside, done, side, color))
	var words := column(line, 2)
	words.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	return words


## Um cartão com título e uma linha por aviso; o que começa com ⚠ ou está em `bad` fica em destaque.
static func notes(parent: Control, title: String, lines: Array) -> void:
	if lines.is_empty():
		return
	var box := card(parent)
	heading(box, title)
	for line: String in lines:
		text(box, line, 14, BAD if line.begins_with("⚠") else Color(1, 1, 1, 0.88))
