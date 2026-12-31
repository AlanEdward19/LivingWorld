extends Control
## #695: a árvore das linhas: uma fileira por linha, no mesmo relógio. O traço cheio é o que já foi vivido; o pontilhado, o que falta viver até
## "agora" de lá; o ramo sai da mãe no dia da separação. Clique ou ↑/↓ escolhe.

signal picked(universe: Dictionary)

const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const ROW := 38.0
const NAMES := 330.0 ## a coluna dos nomes
const INDENT := 18.0
const SIDE := 24.0
const TRUNK := Color("5b7fb0")
const BRANCH := Color("c79bff")
const HERE := Color("9fe0a8")

var rows: Array = [] ## [{universe, depth, parent (fileira ou -1)}], na ordem em que se desenham
var selected := -1
var base_id := "" ## a linha com que se compara
var _to := 1.0


func _init() -> void:
	focus_mode = Control.FOCUS_ALL
	size_flags_horizontal = Control.SIZE_EXPAND_FILL
	for changed in [resized, focus_entered, focus_exited]:
		changed.connect(queue_redraw)


## A mãe antes das filhas, e cada filha logo abaixo da mãe; quem não tem mãe na lista é raiz.
static func ordered(universes: Array) -> Array:
	var ids := universes.map(func(u): return String(u.id))
	var out: Array = []
	for u in universes:
		if u.get("parentId") == null or not String(u.parentId) in ids:
			_add(universes, u, 0, -1, out)
	return out


static func _add(universes: Array, universe: Dictionary, depth: int, parent: int, out: Array) -> void:
	var row := out.size()
	out.append({"universe": universe, "depth": depth, "parent": parent})
	for child in universes:
		if child.get("parentId") != null and String(child.parentId) == String(universe.id):
			_add(universes, child, depth + 1, row, out)


func show_lines(universes: Array, keep: String = "") -> void:
	rows = ordered(universes)
	custom_minimum_size = Vector2(640, rows.size() * ROW + 8.0)
	_to = 1.0
	for row in rows:
		_to = maxf(_to, maxf(row.universe.nowMs, row.universe.simulatedToMs))
	selected = -1
	for i in rows.size():
		if String(rows[i].universe.id) == keep or (selected < 0 and keep == "" and bool(rows[i].universe.get("isCurrent", false))):
			select(i)
	if selected < 0 and not rows.is_empty():
		select(0)
	queue_redraw()


func current() -> Dictionary:
	return rows[selected].universe if selected >= 0 else {}


func select(index: int) -> void:
	index = clampi(index, 0, rows.size() - 1)
	if rows.is_empty() or index == selected:
		return
	selected = index
	queue_redraw()
	_keep_in_view.call_deferred() # a lista pode ainda não ter tamanho (a aba acabou de abrir)
	picked.emit(current())


func _keep_in_view() -> void:
	var scroll := get_parent() as ScrollContainer
	if scroll != null and scroll.size.y > ROW:
		scroll.scroll_vertical = int(clampf(scroll.scroll_vertical, (selected + 1) * ROW + 8.0 - scroll.size.y, selected * ROW))


func _gui_input(event: InputEvent) -> void:
	if event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT:
		grab_focus()
		select(int(event.position.y / ROW))
	elif event is InputEventKey and event.pressed and event.keycode in [KEY_UP, KEY_DOWN, KEY_HOME, KEY_END]:
		select({KEY_UP: selected - 1, KEY_DOWN: selected + 1, KEY_HOME: 0, KEY_END: rows.size() - 1}[event.keycode])
	else:
		return
	accept_event()


func x_of(ms: float) -> float:
	return NAMES + ms / _to * maxf(size.x - NAMES - SIDE, 1.0)


func _draw() -> void:
	var font := get_theme_default_font()
	draw_rect(Rect2(Vector2.ZERO, size), Color(0.03, 0.045, 0.08, 0.85))
	if selected >= 0:
		draw_rect(Rect2(0, selected * ROW + 4.0, size.x, ROW), Color(Kit.GOLD, 0.16 if has_focus() else 0.09))
		draw_rect(Rect2(0, selected * ROW + 4.0, 3.0, ROW), Kit.GOLD)
	for i in rows.size():
		var u: Dictionary = rows[i].universe
		var y: float = i * ROW + 4.0 + ROW * 0.5
		var here := bool(u.get("isCurrent", false))
		var color := TRUNK if rows[i].depth == 0 else BRANCH
		var left: float = 14.0 + rows[i].depth * INDENT
		var over: bool = u.get("ended") != null
		var note := "você está aqui" if here else "acabou" if over else ("comparando" if String(u.id) == base_id else "")
		var room := NAMES - left - 12.0 - (104.0 if note != "" else 0.0)
		draw_string(font, Vector2(left, y + 5.0), _fit(font, tr(String(u.name)), room), HORIZONTAL_ALIGNMENT_LEFT, -1, 16, Color.WHITE)
		if note != "":
			draw_string(font, Vector2(NAMES - 112.0, y + 5.0), tr(note), HORIZONTAL_ALIGNMENT_RIGHT, 100, 13, HERE if here else Kit.ERROR if over else Kit.GOLD)
		var start := x_of(maxf(float(u.divergeMs), 0.0))
		var lived := x_of(float(u.simulatedToMs))
		if rows[i].parent >= 0:
			draw_line(Vector2(start, rows[i].parent * ROW + 4.0 + ROW * 0.5), Vector2(start, y), Color(BRANCH, 0.55), 1.5, true)
			draw_circle(Vector2(start, rows[i].parent * ROW + 4.0 + ROW * 0.5), 3.0, BRANCH)
		draw_line(Vector2(start, y), Vector2(maxf(lived, start + 2.0), y), color, 3.0, true)
		if float(u.nowMs) > float(u.simulatedToMs):
			draw_dashed_line(Vector2(lived, y), Vector2(x_of(float(u.nowMs)), y), Color(color, 0.6), 2.0, 5.0)
		draw_circle(Vector2(maxf(lived, start + 2.0), y), 6.0 if here or over else 4.0, HERE if here else Kit.ERROR if over else color)


static func _fit(font: Font, text: String, room: float) -> String:
	if font.get_string_size(text, HORIZONTAL_ALIGNMENT_LEFT, -1, 16).x <= room:
		return text
	while text.length() > 1 and font.get_string_size(text + "…", HORIZONTAL_ALIGNMENT_LEFT, -1, 16).x > room:
		text = text.left(-1)
	return text.strip_edges() + "…"
