extends Control
## #1447: por cima do chão do minimapa: as marcas (sempre de pé), as setas da borda, o norte, o corpo e a lista com nome e distância. Cada marca se conhece pela
## forma, não só pela cor: casinha, maleta, pessoa e, nas lojas, a primeira letra do nome.

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const COLORS := {"home": Color("7fd08a"), "work": Color("6cb6ff"), "person": Color("ff9d3b"), "shop": Color("ffd27a")}
const R := 8.0
const ROW := 20.0
const FONT := 14
const MOST := 14 ## marcas no quadro: as mais perto
const APART := R * 2.4 ## mais juntas que isto, a de mais longe não se desenha

var marks: Array = []
var map


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func show_marks(p_marks: Array, p_map) -> void:
	marks = p_marks
	map = p_map
	queue_redraw()


func _draw() -> void:
	if map == null:
		return
	draw_rect(Rect2(Vector2.ZERO, size), Color(0, 0, 0, 0.75), false, 3.0)
	draw_rect(Rect2(Vector2.ZERO, size), Color(1, 1, 1, 0.35), false, 1.0)
	for entry in layout():
		if entry.has("way"):
			_arrow(entry.at + entry.way.normalized() * (R + 1.0), entry.way.angle(), COLORS[entry.mark.kind], 6.0)
		_sign(entry.at, entry.mark)
	_north()
	_arrow(size / 2.0, map.view_yaw - map.heading + PI / 2.0, Color.WHITE, 9.0)
	_list()


## Onde cada marca cai no quadro: [{at, mark, way?}] (`way`: fora dele, para lá). O que é dele sempre aparece; loja só onde não cobre outra marca.
func layout() -> Array:
	var inner := Rect2(Vector2.ZERO, size).grow(-R - 3.0)
	var out: Array = []
	for mark in marks:
		var at: Vector2 = map.on_map(mark.at)
		var entry := {"at": at, "mark": mark}
		if mark.kind == "shop":
			if out.size() >= MOST or not inner.has_point(at) or at.distance_to(size / 2.0) < R or out.any(func(other): return other.at.distance_to(at) < APART):
				continue
		elif not inner.has_point(at):
			var way: Vector2 = at - size / 2.0
			entry.at = size / 2.0 + way * minf(inner.size.x / 2.0 / maxf(absf(way.x), 0.001), inner.size.y / 2.0 / maxf(absf(way.y), 0.001))
			entry.way = way
		out.append(entry)
	return out


func _north() -> void:
	var way := Vector2.UP.rotated(map.view_yaw)
	var at := size / 2.0 + way * (size.x / 2.0 - 12.0)
	_text("N", at + Vector2(-5, 5), Color.WHITE)


func _arrow(at: Vector2, angle: float, color: Color, length: float) -> void:
	var tip := Vector2.from_angle(angle)
	var side := tip.orthogonal()
	var shape := PackedVector2Array([at + tip * length, at - tip * length * 0.7 + side * length * 0.7, at - tip * length * 0.3, at - tip * length * 0.7 - side * length * 0.7])
	draw_colored_polygon(shape, color)
	shape.append(shape[0])
	draw_polyline(shape, Color(0, 0, 0, 0.9), 1.5, true)


func _sign(at: Vector2, mark: Dictionary) -> void:
	var color: Color = COLORS[mark.kind]
	if bool(mark.closed):
		color = color.darkened(0.45)
	var ink := Color(0.08, 0.08, 0.1)
	draw_circle(at, R + 1.5, Color(0, 0, 0, 0.85), true, -1.0, true)
	match String(mark.kind):
		"home":
			draw_circle(at, R, color, true, -1.0, true)
			draw_colored_polygon(PackedVector2Array([at + Vector2(0, -6), at + Vector2(6, 0), at + Vector2(-6, 0)]), ink)
			draw_rect(Rect2(at + Vector2(-4, 0), Vector2(8, 5)), ink)
		"work":
			draw_circle(at, R, color, true, -1.0, true)
			draw_rect(Rect2(at + Vector2(-5, -2), Vector2(10, 6)), ink)
			draw_rect(Rect2(at + Vector2(-2, -5), Vector2(4, 3)), ink, false, 1.5)
		"person":
			draw_circle(at, R, color, true, -1.0, true)
			draw_circle(at + Vector2(0, -3), 2.6, ink, true, -1.0, true)
			draw_rect(Rect2(at + Vector2(-4, 1), Vector2(8, 4)), ink)
		_:
			draw_rect(Rect2(at - Vector2(R, R) * 0.9, Vector2(R, R) * 1.8), color)
			var letter := String(mark.name).left(1).to_upper()
			var font := get_theme_default_font()
			var wide := font.get_string_size(letter, HORIZONTAL_ALIGNMENT_LEFT, -1, 13).x
			draw_string(font, at + Vector2(-wide / 2.0, 5), letter, HORIZONTAL_ALIGNMENT_LEFT, -1, 13, ink)


func _list() -> void:
	var rows: Array = map.shown_rows(marks)
	var y := size.y + 6.0
	draw_rect(Rect2(0, y, size.x, ROW * rows.size() + ROW), Color(0.03, 0.04, 0.07, 0.6))
	var font := get_theme_default_font()
	for mark in rows:
		_sign(Vector2(12, y + ROW / 2.0), mark)
		var far: String = map.distance_text(mark.meters)
		var wide := font.get_string_size(far, HORIZONTAL_ALIGNMENT_LEFT, -1, FONT).x
		var title := String(mark.name) + (" (fechado)" if bool(mark.closed) else "")
		draw_string(font, Vector2(26, y + 15), fit(title, font, size.x - 26 - wide - 10), HORIZONTAL_ALIGNMENT_LEFT, -1, FONT, Color.WHITE)
		draw_string(font, Vector2(size.x - wide - 5, y + 15), far, HORIZONTAL_ALIGNMENT_LEFT, -1, FONT, Kit.GOLD)
		y += ROW
	if not map.taken():
		draw_string(font, Vector2(6, y + 14), "M: distância   Shift+M: norte", HORIZONTAL_ALIGNMENT_LEFT, size.x - 8, 12, Color(1, 1, 1, 0.65))


## O nome inteiro, ou o que couber dele com reticências.
static func fit(text: String, font: Font, width: float) -> String:
	if font.get_string_size(text, HORIZONTAL_ALIGNMENT_LEFT, -1, FONT).x <= width:
		return text
	while text != "" and font.get_string_size(text + "…", HORIZONTAL_ALIGNMENT_LEFT, -1, FONT).x > width:
		text = text.left(-1)
	return text.strip_edges() + "…"


func _text(text: String, at: Vector2, color: Color) -> void:
	var font := get_theme_default_font()
	draw_string_outline(font, at, text, HORIZONTAL_ALIGNMENT_LEFT, -1, 13, 4, Color(0, 0, 0, 0.9))
	draw_string(font, at, text, HORIZONTAL_ALIGNMENT_LEFT, -1, 13, color)
