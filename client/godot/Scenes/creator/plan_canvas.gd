extends Control
## #46: a folha onde se desenha a planta: as células do andar com a cor do cômodo, as paredes, as portas, a escada e os móveis. O clique diz a
## célula e, perto de uma linha, a aresta; quem decide o que muda é o editor (`plan_editor.gd`). Redesenha só quando o desenho muda.
## Pelo teclado: as setas andam de célula em célula (na parede e na porta, a primeira escolhe o lado e a segunda passa por ele), Enter faz, Esc sai da folha.

signal cell_pressed(cell: Vector2i, dragging: bool)
signal edge_pressed(a: Vector2i, b: Vector2i)
signal cell_hovered(cell: Vector2i)
signal left() ## Esc na folha

const Footprint := preload("res://Scenes/furniture_footprint.gd")
const EDGE_REACH := 0.28 ## fração da célula em volta da linha onde o clique vale para a aresta
const ROOM_COLORS: Array[Color] = [Color("8fa6c4"), Color("c9a88a"), Color("93b792"), Color("c49bb8"), Color("c4bd8a"), Color("8cbcbc"), Color("b59a9a"), Color("a3a3c9")]
const PAPER := Color("141a26")
const GRID := Color(1, 1, 1, 0.08)
const WALL := Color("f2efe6")
const DOOR := Color("ffd27a")
const STAIR := Color("6f5b8f")
const PIECE := Color(0.13, 0.12, 0.16, 0.82)

var draft ## PlanDraft
var level := 0
var catalog: Dictionary = {} ## id -> descritor do móvel (o tamanho em células)
var label_of: Callable = func(id: String) -> String: return id
var picks_edges := false ## a ferramenta de agora mexe em parede e porta de dentro
var _hover := Vector2i(-1, -1)
var cursor := Vector2i.ZERO ## a célula do teclado
var side_step := Vector2i.DOWN ## o lado dela que o Enter muda, quando a ferramenta é de aresta
const ARROWS := {"ui_left": Vector2i.LEFT, "ui_right": Vector2i.RIGHT, "ui_up": Vector2i.UP, "ui_down": Vector2i.DOWN}


func _init() -> void:
	custom_minimum_size = Vector2(440, 440)
	mouse_filter = Control.MOUSE_FILTER_STOP
	focus_mode = Control.FOCUS_ALL
	focus_entered.connect(queue_redraw)
	focus_exited.connect(queue_redraw)


## Pixels por célula e o canto do desenho, centrado, com uma célula de rua em volta.
func layout() -> Dictionary:
	var cells: Vector2i = draft.size() + Vector2i(2, 2)
	var side := floorf(minf(size.x / cells.x, size.y / cells.y))
	return {"side": side, "origin": (size - Vector2(cells) * side) / 2.0 + Vector2(side, side)}


func cell_at(point: Vector2) -> Vector2i:
	var at := layout()
	return Vector2i(((point - at.origin) / at.side).floor())


## A aresta mais perto do ponto: as duas células dela, ou vazio longe de qualquer linha.
func edge_at(point: Vector2) -> Array[Vector2i]:
	var at := layout()
	var local: Vector2 = (point - at.origin) / at.side
	var cell := Vector2i(local.floor())
	var inner := local - Vector2(cell)
	var best := EDGE_REACH
	var step := Vector2i.ZERO
	for option in [[inner.x, Vector2i.LEFT], [1.0 - inner.x, Vector2i.RIGHT], [inner.y, Vector2i.UP], [1.0 - inner.y, Vector2i.DOWN]]:
		if option[0] < best:
			best = option[0]
			step = option[1]
	var out: Array[Vector2i] = []
	if step != Vector2i.ZERO:
		out.append(cell)
		out.append(cell + step)
	return out


func _gui_input(event: InputEvent) -> void:
	if draft == null:
		return
	if has_focus() and _on_key(event):
		accept_event()
		return
	if event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT:
		if picks_edges:
			var edge := edge_at(event.position)
			if edge.size() == 2:
				edge_pressed.emit(edge[0], edge[1])
		else:
			cell_pressed.emit(cell_at(event.position), false)
		accept_event()
	elif event is InputEventMouseMotion:
		var cell := cell_at(event.position)
		if cell != _hover:
			_hover = cell
			cell_hovered.emit(cell)
			if not picks_edges and event.button_mask & MOUSE_BUTTON_MASK_LEFT:
				cell_pressed.emit(cell, true)
			queue_redraw()


## Setas, Enter e Esc; verdadeiro se a tecla era da folha.
func _on_key(event: InputEvent) -> bool:
	for action in ARROWS:
		if event.is_action_pressed(action, true):
			move_cursor(ARROWS[action])
			return true
	if event.is_action_pressed("ui_accept"):
		if picks_edges:
			edge_pressed.emit(cursor, cursor + side_step)
		else:
			cell_pressed.emit(cursor, false)
		return true
	if event.is_action_pressed("ui_cancel"):
		left.emit()
		return true
	return false


func move_cursor(step: Vector2i) -> void:
	if picks_edges and side_step != step:
		side_step = step
	else:
		cursor = (cursor + step).clamp(Vector2i.ZERO, draft.size() - Vector2i.ONE)
	queue_redraw()


func _draw() -> void:
	draw_rect(Rect2(Vector2.ZERO, size), PAPER)
	if draft == null or draft.data.is_empty():
		return
	var at := layout()
	var side: float = at.side
	var origin: Vector2 = at.origin
	var bounds: Vector2i = draft.size()
	var marks: Array[String] = draft.rooms(level)
	var font := get_theme_default_font()
	for y in bounds.y:
		for x in bounds.x:
			var cell := Vector2i(x, y)
			var box := Rect2(origin + Vector2(cell) * side, Vector2(side, side))
			if draft.inside(level, cell):
				draw_rect(box, ROOM_COLORS[marks.find(draft.letter(level, cell)) % ROOM_COLORS.size()])
			draw_rect(box, GRID, false, 1.0)
	if draft.floors() > 1:
		var stair := Rect2(origin + Vector2(draft.stair_cell()) * side, Vector2(side, side))
		draw_rect(stair, STAIR)
		for i in range(1, 5):
			draw_line(stair.position + Vector2(0, side * i / 5.0), stair.position + Vector2(side, side * i / 5.0), Color(1, 1, 1, 0.5), 1.0)
	_draw_furniture(origin, side, font)
	for y in bounds.y:
		for x in bounds.x:
			var cell := Vector2i(x, y)
			if not draft.inside(level, cell):
				continue
			for step in [Vector2i.LEFT, Vector2i.RIGHT, Vector2i.UP, Vector2i.DOWN]:
				var next: Vector2i = cell + step
				if draft.inside(level, next) and (step == Vector2i.LEFT or step == Vector2i.UP):
					continue # a aresta de dentro é desenhada uma vez só
				var what: String = draft.edge(level, cell, next) if draft.inside(level, next) else "wall"
				if what != "":
					_draw_edge(origin, side, cell, step, what)
	_draw_room_names(origin, side, marks, font)
	if level == 0:
		_draw_street_door(origin, side)
	if draft.inside(level, _hover) and not picks_edges:
		draw_rect(Rect2(origin + Vector2(_hover) * side, Vector2(side, side)), Color(1, 1, 1, 0.55), false, 2.0)
	if has_focus():
		cursor = cursor.clamp(Vector2i.ZERO, bounds - Vector2i.ONE)
		draw_rect(Rect2(origin + Vector2(cursor) * side, Vector2(side, side)).grow(-2.0), DOOR, false, 3.0)
		if picks_edges:
			var ends := _edge_ends(origin, side, cursor, side_step)
			draw_line(ends[0], ends[1], DOOR, 7.0)


func _edge_ends(origin: Vector2, side: float, cell: Vector2i, step: Vector2i) -> Array[Vector2]:
	var middle := origin + (Vector2(cell) + Vector2(0.5, 0.5) + Vector2(step) * 0.5) * side
	var along := Vector2(-step.y, step.x) * side * 0.5
	return [middle - along, middle + along]


func _draw_edge(origin: Vector2, side: float, cell: Vector2i, step: Vector2i, what: String) -> void:
	var ends := _edge_ends(origin, side, cell, step)
	if what == "wall":
		draw_line(ends[0], ends[1], WALL, 4.0)
		return
	draw_line(ends[0], ends[0].lerp(ends[1], 0.2), WALL, 4.0)
	draw_line(ends[0].lerp(ends[1], 0.8), ends[1], WALL, 4.0)
	draw_line(ends[0].lerp(ends[1], 0.2), ends[0].lerp(ends[1], 0.8), DOOR, 3.0)


## A porta da rua: o vão dourado no lado que dá para fora e uma seta para a rua.
func _draw_street_door(origin: Vector2, side: float) -> void:
	var door: Vector2i = draft.door_cell()
	for step in [Vector2i.DOWN, Vector2i.RIGHT, Vector2i.UP, Vector2i.LEFT]:
		if draft.inside(0, door + step):
			continue
		var ends := _edge_ends(origin, side, door, step)
		draw_line(ends[0], ends[1], DOOR, 6.0)
		var tip: Vector2 = (ends[0] + ends[1]) / 2.0 + Vector2(step) * side * 0.6
		draw_line((ends[0] + ends[1]) / 2.0, tip, DOOR, 2.0)
		draw_circle(tip, 4.0, DOOR)
		return


func _draw_furniture(origin: Vector2, side: float, font: Font) -> void:
	for piece in draft.furniture():
		if int(piece.Floor) != level:
			continue
		var facing := int(piece.get("Facing", 0))
		var cells: Array[Vector2i] = Footprint.cells(Vector2i(int(piece.X), int(piece.Y)), Footprint.size_of(catalog.get(String(piece.Id), {})), facing)
		var box := Rect2(origin + Vector2(cells[0]) * side, Vector2(side, side))
		for cell in cells:
			box = box.merge(Rect2(origin + Vector2(cell) * side, Vector2(side, side)))
		box = box.grow(-side * 0.1)
		draw_rect(box, PIECE)
		var back := Footprint.turn(0, -1, facing) # a barra marca o fundo do móvel
		var middle := box.get_center() + back * (box.size / 2.0 - Vector2(2, 2))
		var along := Vector2(-back.y, back.x) * (box.size / 2.0)
		draw_line(middle - along, middle + along, DOOR, 3.0)
		var text: String = label_of.call(String(piece.Id))
		draw_string(font, box.position + Vector2(3, box.size.y / 2.0 + 4), tr(text), HORIZONTAL_ALIGNMENT_CENTER, box.size.x - 6, clampi(int(side / 4.5), 8, 12), Color.WHITE)


## O nome do cômodo na primeira célula dele que não tem móvel.
func _draw_room_names(origin: Vector2, side: float, marks: Array[String], font: Font) -> void:
	for mark in marks:
		var kind: String = draft.kind_of(level, mark)
		if kind == "":
			continue
		var spot := _name_cell(mark)
		draw_string_outline(font, origin + Vector2(spot) * side + Vector2(4, 14), tr(kind.capitalize()), HORIZONTAL_ALIGNMENT_LEFT, -1, 13, 4, Color(0, 0, 0, 0.65))
		draw_string(font, origin + Vector2(spot) * side + Vector2(4, 14), tr(kind.capitalize()), HORIZONTAL_ALIGNMENT_LEFT, -1, 13, Color.WHITE)


func _name_cell(mark: String) -> Vector2i:
	var first := Vector2i(-1, -1)
	for y in draft.size().y:
		for x in draft.size().x:
			var cell := Vector2i(x, y)
			if draft.letter(level, cell) != mark:
				continue
			if first.x < 0:
				first = cell
			if draft.piece_at(level, cell) < 0:
				return cell
	return first
