extends VBoxContainer
## #1440: o primeiro passo do criador de poderes: "o que ele faz", em cartões, ou um pronto para copiar. Passar por um deles já o mostra na prévia.

signal hovered(power: Dictionary, card: Dictionary)
signal picked(card: Dictionary)
signal copied(ready: Dictionary)

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Model := preload("res://Scenes/creator/power_model.gd")
const Glyph := preload("res://Scenes/creator/power_glyph.gd")
const COLUMNS := 3

var maker: Dictionary = {}
var ready_ones: Array = []
var only_mode := "" ## somando a um poder: só o que age do mesmo jeito
var heading: Label
var grid: GridContainer
var shelf: VBoxContainer
var search: LineEdit
var make_tab: Button
var copy_tab: Button
var _make: ScrollContainer
var _copy: VBoxContainer


func _init() -> void:
	add_theme_constant_override("separation", 10)
	heading = Kit.text("O que ele faz?", self, 20, Color.WHITE)
	var tabs := Kit.row(self, 8)
	make_tab = Kit.button("Começar do zero", tabs, func(): open(false))
	copy_tab = Kit.button("Copiar um pronto", tabs, func(): open(true))
	for tab in [make_tab, copy_tab]:
		tab.toggle_mode = true
		tab.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_make = _scroll(self)
	grid = GridContainer.new()
	grid.columns = COLUMNS
	grid.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	grid.add_theme_constant_override("h_separation", 10)
	grid.add_theme_constant_override("v_separation", 10)
	_make.add_child(grid)
	_copy = VBoxContainer.new()
	_copy.size_flags_vertical = Control.SIZE_EXPAND_FILL
	add_child(_copy)
	search = LineEdit.new()
	search.placeholder_text = "Procurar um poder pronto"
	search.clear_button_enabled = true
	search.text_changed.connect(func(_t): _fill_shelf())
	_copy.add_child(search)
	var scroll := _scroll(_copy)
	shelf = VBoxContainer.new()
	shelf.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.add_child(shelf)


static func _scroll(on: Control) -> ScrollContainer:
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.follow_focus = true
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	on.add_child(scroll)
	return scroll


func setup(p_maker: Dictionary, p_ready: Array) -> void:
	maker = p_maker
	ready_ones = p_ready
	refresh("")


## `mode` vazio: um poder novo. Senão, o que se soma ao que já existe.
func refresh(mode: String) -> void:
	only_mode = mode
	heading.text = "O que ele faz?" if mode == "" else "O que mais ele faz, junto?"
	copy_tab.visible = mode == ""
	for child in grid.get_children():
		grid.remove_child(child)
		child.queue_free()
	for card in maker.cards:
		if mode == "" or card.mode == mode and card.id != "correr":
			_card(card)
	_fill_shelf()
	open(false)


func open(copy: bool) -> void:
	_make.visible = not copy
	_copy.visible = copy
	make_tab.set_pressed_no_signal(not copy)
	copy_tab.set_pressed_no_signal(copy)
	focus_first()


func focus_first() -> void:
	var first := Kit.first_focusable(grid if _make.visible else shelf) if is_visible_in_tree() else null
	if first != null:
		first.grab_focus()


func _card(card: Dictionary) -> void:
	var button := _tile(grid, 132)
	button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	button.set_meta("card", card.id)
	button.pressed.connect(func(): picked.emit(card))
	var matter := Model.by_id(maker.matters, String(card.matter) if card.get("matter") != null else "")
	var row := _inside(button)
	row.add_child(Glyph.make(String(card.icon), 58, matter.get("colors")))
	_words(row, String(card.name), String(card.description))
	var shown := func(): hovered.emit(Model.make(maker, card, String(card.name)), card)
	button.focus_entered.connect(shown)
	button.mouse_entered.connect(shown)


func _fill_shelf() -> void:
	for child in shelf.get_children():
		shelf.remove_child(child)
		child.queue_free()
	var wanted := search.text.strip_edges().to_lower()
	for one in ready_ones:
		if wanted != "" and not wanted in (String(one.name) + " " + String(one.description)).to_lower():
			continue
		var button := _tile(shelf, 70)
		button.pressed.connect(func(): copied.emit(one))
		var power = JSON.parse_string(String(one.block))
		var effect: Dictionary = Model.effect_of(power) if power is Dictionary else {}
		var row := _inside(button)
		row.add_child(Glyph.make(String(one.icon), 44, effect.get("colors")))
		_words(row, String(one.name), String(one.description))
		var shown := func(): hovered.emit(power, {})
		button.focus_entered.connect(shown)
		button.mouse_entered.connect(shown)
	if shelf.get_child_count() == 0:
		Kit.text("Nenhum poder pronto com esse nome.", shelf)


static func _tile(on: Control, height: float) -> Button:
	var button := Button.new()
	button.focus_mode = Control.FOCUS_ALL
	button.custom_minimum_size.y = height
	button.clip_contents = true
	on.add_child(button)
	return button


static func _inside(button: Button) -> HBoxContainer:
	var row := HBoxContainer.new()
	row.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT, Control.PRESET_MODE_MINSIZE, 10)
	row.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_theme_constant_override("separation", 10)
	button.add_child(row)
	return row


static func _words(row: Control, name: String, line: String) -> void:
	var words := VBoxContainer.new()
	words.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	words.alignment = BoxContainer.ALIGNMENT_CENTER
	words.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_child(words)
	for label in [Kit.text(name, words, 18, Kit.GOLD), Kit.text(line, words, 14)]:
		label.mouse_filter = Control.MOUSE_FILTER_IGNORE
