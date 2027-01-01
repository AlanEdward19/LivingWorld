extends Control
## #1447: a lista sob o minimapa: o destino, a casa, o trabalho e o lugar mais perto de cada nome, com a distância em linha reta. Só se redesenha quando muda.

const Sign := preload("res://Scenes/map_sign.gd")
const Places := preload("res://Scenes/map_places.gd")
const Marks := preload("res://Scenes/minimap_marks.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const ROW := 20.0
const FONT := 14
const NEAREST := 3 ## quantos lugares a lista diz

var rows: Array = [] ## [{mark, far}]
var key := "" ## a tecla do mapa grande


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func show_rows(marks: Array, p_key: String) -> void:
	var now: Array = shown(marks).map(func(mark): return {"kind": mark.kind, "name": mark.name, "closed": mark.closed, "far": Places.distance_text(mark.meters)})
	if now == rows and key == p_key:
		return
	rows = now
	key = p_key
	queue_redraw()


static func shown(marks: Array) -> Array:
	var out: Array = []
	var names := {}
	for mark in marks:
		if not mark.kind in Marks.ALWAYS:
			if names.has(mark.name) or names.size() >= NEAREST:
				continue
			names[mark.name] = true
		out.append(mark)
	return out


func _draw() -> void:
	draw_rect(Rect2(0, 0, size.x, ROW * rows.size() + ROW), Color(0.03, 0.04, 0.07, 0.6))
	var font := get_theme_default_font()
	var y := 0.0
	for row in rows:
		Sign.draw_mark(self, Vector2(12, y + ROW / 2.0), row, font)
		var far := tr(String(row.far))
		var wide := font.get_string_size(far, HORIZONTAL_ALIGNMENT_LEFT, -1, FONT).x
		var title := tr(String(row.name)) + (" " + tr("(fechado)") if bool(row.closed) else "")
		draw_string(font, Vector2(26, y + 15), Sign.fit(title, font, size.x - 26 - wide - 10, FONT), HORIZONTAL_ALIGNMENT_LEFT, -1, FONT, Color.WHITE)
		draw_string(font, Vector2(size.x - wide - 5, y + 15), far, HORIZONTAL_ALIGNMENT_LEFT, -1, FONT, Kit.GOLD)
		y += ROW
	draw_string(font, Vector2(6, y + 14), tr("%s: mapa grande") % key, HORIZONTAL_ALIGNMENT_LEFT, size.x - 8, 12, Color(1, 1, 1, 0.65))
