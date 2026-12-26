extends Control
## #46: o modo construir do criador: desenhar a planta de um prédio (cômodos, paredes, portas, escada, andares e móveis do catálogo do lugar).
## A cada mudança o servidor confere o desenho e diz o que falta; só se conclui com uma planta que serve.

signal done(plan: Dictionary)
signal cleared() ## voltar à planta que o jogo escolhe
signal cancelled()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const PlanDraft := preload("res://Scenes/creator/plan_draft.gd")
const PlanCanvas := preload("res://Scenes/creator/plan_canvas.gd")
const TemplateShelf := preload("res://Scenes/creator/template_shelf.gd")
const WorldEditor := preload("res://Scenes/world_editor.gd")
const NumText := preload("res://Scenes/num_text.gd")
const PeriodArt := preload("res://Scenes/menu/period_art.gd")
const CHECK_WAIT := 0.25 ## segundos parado antes de perguntar ao servidor

const TOOLS := [["room", "Cômodo", "Pinta as células com o cômodo escolhido"], ["erase", "Apagar", "Tira células do prédio (o contorno vale para todos os andares)"],
	["wall", "Parede", "Clique na linha entre duas células: põe ou tira uma parede"], ["door", "Porta", "Clique na linha entre dois cômodos: põe ou tira a porta"],
	["street", "Porta da rua", "Clique na célula da entrada, na borda do térreo"], ["stair", "Escada", "Clique na célula da escada"],
	["piece", "Móvel", "Clique para pôr o móvel escolhido; clique num móvel para girá-lo"], ["drop", "Tirar móvel", "Clique no móvel"]]

var api
var scenario := "" ## o rascunho do mundo: o servidor confere os móveis e cômodos contra ele
var draft := PlanDraft.new()
var catalog: Dictionary = {}
var kinds: Array[String] = []
var level := 0
var tool := "room"
var error := ""
var posts := 0 ## postos de trabalho que os móveis do desenho dão (dito pelo servidor)

var canvas: PlanCanvas
var heading: Label
var status: Label
var counts: Label
var done_button: Button
var width_spin: SpinBox
var depth_spin: SpinBox
var room_pick: OptionButton
var kind_pick: OptionButton
var piece_pick: OptionButton
var facing := 0
var fresh := "" ## a letra do cômodo novo já escolhido e ainda sem célula pintada
var level_row: HBoxContainer
var shelf: TemplateShelf
var tool_buttons: Dictionary = {}
var _check_at := 0.0
var _generation := 0


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var shade := ColorRect.new()
	shade.color = Color("0b1020")
	shade.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(shade)
	var box := Kit.screen(self, 1040)
	box.add_theme_constant_override("separation", 8)
	heading = Kit.title("Desenhar a planta", 26, box)
	var row := Kit.row(box, 16)
	_build_tools(row)
	var middle := VBoxContainer.new()
	middle.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(middle)
	level_row = Kit.row(middle, 6)
	canvas = PlanCanvas.new()
	canvas.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	canvas.size_flags_vertical = Control.SIZE_EXPAND_FILL
	canvas.draft = draft
	canvas.label_of = piece_name
	canvas.cell_pressed.connect(_on_cell)
	canvas.edge_pressed.connect(_on_edge)
	canvas.left.connect(func(): tool_buttons[tool].grab_focus())
	canvas.tooltip_text = "Pelo teclado: setas andam, Enter faz, Esc volta às ferramentas"
	middle.add_child(canvas)
	status = Kit.text("", box, 16)
	status.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	status.custom_minimum_size.y = 24
	shelf = TemplateShelf.new()
	shelf.kind = "plan"
	shelf.current = func() -> String: return "" if error != "" else block_text()
	shelf.used.connect(func(block: String): open(JSON.parse_string(block)))
	shelf.said.connect(func(text: String, good: bool): _say(text, Kit.OK if good else Kit.ERROR))
	box.add_child(shelf)
	var actions := Kit.row(box)
	for entry in [["Cancelar", func(): cancelled.emit()], ["Deixar o jogo escolher", func(): cleared.emit()], ["Usar esta planta", finish]]:
		done_button = Kit.big_button(entry[0], actions, entry[1], 46)
		done_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	set_process(false)


## Esc fora da folha fecha o editor, como "Cancelar" (na folha, volta às ferramentas).
func _unhandled_input(event: InputEvent) -> void:
	if is_visible_in_tree() and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		cancelled.emit()


func _build_tools(parent: Control) -> void:
	var left := VBoxContainer.new()
	left.custom_minimum_size.x = 250
	left.add_theme_constant_override("separation", 6)
	parent.add_child(left)
	width_spin = _side("Largura", left)
	depth_spin = _side("Fundo", left)
	var grid := GridContainer.new()
	grid.columns = 2
	left.add_child(grid)
	var group := ButtonGroup.new()
	for entry in TOOLS:
		var button := Button.new()
		button.text = entry[1]
		button.tooltip_text = entry[2]
		button.toggle_mode = true
		button.button_group = group
		button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		button.pressed.connect(func(): choose_tool(entry[0]); canvas.grab_focus()) # Enter na ferramenta já leva à folha
		grid.add_child(button)
		tool_buttons[entry[0]] = button
	Kit.text("Cômodo", left, 14)
	room_pick = OptionButton.new()
	room_pick.item_selected.connect(_on_room_picked)
	left.add_child(room_pick)
	kind_pick = OptionButton.new()
	kind_pick.tooltip_text = "Para que serve este cômodo"
	kind_pick.item_selected.connect(func(index: int):
		draft.set_kind(level, room_letter(), "" if index == 0 else kinds[index - 1])
		changed())
	left.add_child(kind_pick)
	Kit.text("Móvel", left, 14)
	piece_pick = OptionButton.new()
	piece_pick.item_selected.connect(func(_i): choose_tool("piece"))
	left.add_child(piece_pick)
	counts = Kit.text("", left, 14)


func _side(label_text: String, parent: Control) -> SpinBox:
	var row := Kit.row(parent, 6)
	Kit.text(label_text, row, 14).size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var spin := SpinBox.new()
	var cell: float = PeriodArt.Grid.cell_meters
	spin.step = cell
	spin.min_value = PlanDraft.MIN_SIDE * cell
	spin.max_value = PlanDraft.MAX_SIDE * cell
	spin.suffix = "m"
	spin.custom_arrow_step = cell
	spin.value_changed.connect(func(_v):
		draft.resize(roundi(width_spin.value / cell), roundi(depth_spin.value / cell))
		changed())
	row.add_child(NumText.localize_spin(spin))
	return spin


## `plan`: o bloco `Plan` de partida (vazio = uma sala só). O catálogo sai do rascunho do mundo.
func setup(p_api, p_scenario: String, plan: Dictionary, title_text: String = "Desenhar a planta") -> void:
	api = p_api
	scenario = p_scenario
	catalog = WorldEditor.furniture(scenario)
	kinds = WorldEditor.room_kinds(scenario)
	heading.text = title_text
	canvas.catalog = catalog
	kind_pick.clear()
	kind_pick.add_item("Sem uso certo")
	for kind in kinds:
		kind_pick.add_item(kind.capitalize())
	piece_pick.clear()
	for id in catalog:
		piece_pick.add_item(piece_name(id))
	shelf.api = api
	shelf.load_list()
	choose_tool("room")
	open(plan if not plan.is_empty() else PlanDraft.blank(6, 5, kinds[0] if not kinds.is_empty() else ""))


func open(plan: Variant) -> void:
	if not (plan is Dictionary) or not plan.has("Floors"):
		return
	draft.open(plan)
	level = 0
	fresh = ""
	changed()


func piece_name(id: String) -> String:
	return WorldEditor.piece_name(catalog, id)


func block_text() -> String:
	return WorldEditor.emit(draft.block())


func choose_tool(id: String) -> void:
	tool = id
	for other in tool_buttons: # sem sinal, o grupo não solta a de antes
		tool_buttons[other].set_pressed_no_signal(other == id)
	canvas.picks_edges = id in ["wall", "door"]
	if id in ["street"] and level != 0:
		show_level(0)


func show_level(index: int) -> void:
	level = clampi(index, 0, draft.floors() - 1)
	_sync()


func room_letter() -> String:
	return String(room_pick.get_item_metadata(room_pick.selected)) if room_pick.selected >= 0 else "a"


func _on_room_picked(index: int) -> void:
	if String(room_pick.get_item_metadata(index)) == "": # "+ Cômodo novo": a letra vale quando a primeira célula for pintada
		fresh = draft.free_letter(level)
		if fresh == "":
			_sync_rooms() # acabaram as letras: volta a um cômodo que existe
			return
		room_pick.set_item_text(index, "Cômodo novo (pinte)")
		room_pick.set_item_metadata(index, fresh)
	choose_tool("room")
	_sync_kind()


func _on_cell(cell: Vector2i, dragging: bool) -> void:
	match tool:
		"room":
			draft.paint(level, cell, room_letter())
		"erase":
			draft.paint(level, cell, PlanDraft.OUTSIDE)
		"street":
			if draft.inside(0, cell):
				draft.set_door(cell)
		"stair":
			if draft.floors() > 1 and draft.inside(level, cell):
				draft.set_stair(cell)
		"piece":
			if dragging or not draft.inside(level, cell):
				return
			var there := piece_under(cell)
			if there >= 0:
				draft.turn_piece(there)
			elif piece_pick.selected >= 0:
				draft.add_piece(String(catalog.keys()[piece_pick.selected]), level, cell, facing)
		"drop":
			var index := piece_under(cell)
			if index >= 0:
				draft.remove_piece(index)
	changed()


## O móvel desenhado sobre a célula, em qualquer parte dele: a cama ocupa duas (-1 = nenhum).
func piece_under(cell: Vector2i) -> int:
	var at: int = draft.piece_at(level, cell)
	var list: Array = draft.furniture()
	for i in list.size():
		if at < 0 and int(list[i].Floor) == level and cell in PlanCanvas.Footprint.cells(Vector2i(int(list[i].X), int(list[i].Y)),
				PlanCanvas.Footprint.size_of(catalog.get(String(list[i].Id), {})), int(list[i].get("Facing", 0))):
			at = i
	return at


func _on_edge(a: Vector2i, b: Vector2i) -> void:
	draft.set_edge(level, a, b, "" if draft.edge(level, a, b) == tool else tool)
	changed()


## O desenho mudou: refaz a tela e pergunta ao servidor quando a mão para.
func changed() -> void:
	_sync()
	_generation += 1
	error = "conferindo"
	done_button.disabled = true
	_check_at = CHECK_WAIT
	set_process(true)


func _process(delta: float) -> void:
	_check_at -= delta
	if _check_at <= 0.0:
		set_process(false)
		check()


func check() -> void:
	var mine := _generation
	var response: Dictionary = await api.check_creator_block("plan", block_text(), scenario)
	if mine != _generation or not is_instance_valid(status):
		return # o desenho já mudou de novo
	if not response.ok:
		error = "O mundo não respondeu à conferência da planta."
	else:
		var why = response.body.get("error")
		error = "" if why == null else plain(String(why))
		posts = int(response.body.get("workPosts", 0))
		counts.text = "" if error != "" else "Dormem aqui: %d\nTrabalham aqui: %d\nLugares de usar: %d" % [int(response.body.beds), int(response.body.workPosts), int(response.body.usePoints)]
	done_button.disabled = error != ""
	_say("Esta planta serve." if error == "" else error, Kit.OK if error == "" else Kit.ERROR)


## O motivo do servidor sem o caminho do campo ("Plan.Stair: a escada…" → "A escada…").
static func plain(why: String) -> String:
	var text := why.get_slice(": ", 1) if ": " in why else why
	if ": " in why:
		text = why.substr(why.find(": ") + 2)
	return text.substr(0, 1).to_upper() + text.substr(1)


func _say(text: String, color: Color) -> void:
	status.text = text
	status.add_theme_color_override("font_color", color)


func finish() -> void:
	if error == "":
		done.emit(draft.block())


func _sync() -> void:
	var bounds: Vector2i = draft.size()
	width_spin.set_value_no_signal(bounds.x * PeriodArt.Grid.cell_meters)
	depth_spin.set_value_no_signal(bounds.y * PeriodArt.Grid.cell_meters)
	level = clampi(level, 0, draft.floors() - 1)
	if canvas.level != level:
		fresh = "" # o cômodo por pintar era do outro andar
	canvas.level = level
	for child in level_row.get_children():
		child.queue_free()
	for i in draft.floors():
		var button := Kit.button("Térreo" if i == 0 else "%dº andar" % i, level_row, show_level.bind(i))
		button.toggle_mode = true
		button.set_pressed_no_signal(i == level)
	var more := Kit.button("+ Andar", level_row, func(): draft.add_floor(); level = draft.floors() - 1; changed())
	more.disabled = draft.floors() >= PlanDraft.MAX_FLOORS
	var fewer := Kit.button("− Andar", level_row, func(): draft.remove_top_floor(); changed())
	fewer.disabled = draft.floors() == 1
	tool_buttons["stair"].disabled = draft.floors() == 1
	_sync_rooms()
	canvas.queue_redraw()


func _sync_rooms() -> void:
	var kept := room_letter()
	room_pick.clear()
	var marks: Array[String] = draft.rooms(level)
	for i in marks.size():
		var kind: String = draft.kind_of(level, marks[i])
		room_pick.add_item("%d. %s" % [i + 1, kind.capitalize() if kind != "" else "Sem uso certo"])
		room_pick.set_item_metadata(i, marks[i])
	if fresh in marks:
		fresh = ""
	room_pick.add_item("+ Cômodo novo" if fresh == "" else "Cômodo novo (pinte)")
	room_pick.set_item_metadata(marks.size(), fresh)
	room_pick.select(marks.size() if fresh != "" and kept == fresh else maxi(marks.find(kept), 0))
	_sync_kind()


func _sync_kind() -> void:
	kind_pick.select(kinds.find(draft.kind_of(level, room_letter())) + 1)
