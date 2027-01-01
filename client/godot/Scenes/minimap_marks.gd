extends Control
## #1447: por cima do chão do minimapa: as marcas (sempre de pé), as setas da borda, o norte e o corpo. A lista com nome e distância é `minimap_rows.gd`.

const Sign := preload("res://Scenes/map_sign.gd")
const MOST := 14 ## marcas no quadro: as mais perto
const APART := Sign.R * 2.4 ## mais juntas que isto, a de mais longe não se desenha
const ALWAYS := ["home", "work", "goal"]

var marks: Array = []
var map


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func show_marks(p_marks: Array, p_map) -> void:
	map = p_map
	if p_marks != marks:
		marks = p_marks
		queue_redraw()


func _draw() -> void:
	if map == null:
		return
	draw_rect(Rect2(Vector2.ZERO, size), Color(0, 0, 0, 0.75), false, 3.0)
	draw_rect(Rect2(Vector2.ZERO, size), Color(1, 1, 1, 0.35), false, 1.0)
	var font := get_theme_default_font()
	for entry in layout():
		if entry.has("way"):
			Sign.draw_arrow(self, entry.at + entry.way.normalized() * (Sign.R + 1.0), entry.way.angle(), Sign.COLORS[entry.mark.kind], 6.0)
		Sign.draw_mark(self, entry.at, entry.mark, font)
	var north := size / 2.0 + Vector2.UP.rotated(map.view_yaw) * (size.x / 2.0 - 12.0) + Vector2(-5, 5)
	var letter := tr("N")
	draw_string_outline(font, north, letter, HORIZONTAL_ALIGNMENT_LEFT, -1, 13, 4, Color(0, 0, 0, 0.9))
	draw_string(font, north, letter, HORIZONTAL_ALIGNMENT_LEFT, -1, 13, Color.WHITE)
	Sign.draw_arrow(self, size / 2.0, map.view_yaw - map.heading + PI / 2.0, Color.WHITE, 9.0)


## Onde cada marca cai no quadro: [{at, mark, way?}] (`way`: fora dele, para lá). O que é dele sempre aparece; lugar só onde não cobre outra marca.
func layout() -> Array:
	var inner := Rect2(Vector2.ZERO, size).grow(-Sign.R - 3.0)
	var out: Array = []
	for mark in marks:
		var at: Vector2 = map.on_map(mark.at)
		var entry := {"at": at, "mark": mark}
		if not mark.kind in ALWAYS:
			if out.size() >= MOST or not inner.has_point(at) or at.distance_to(size / 2.0) < Sign.R or out.any(func(other): return other.at.distance_to(at) < APART):
				continue
		elif not inner.has_point(at):
			var way: Vector2 = at - size / 2.0
			entry.at = size / 2.0 + way * minf(inner.size.x / 2.0 / maxf(absf(way.x), 0.001), inner.size.y / 2.0 / maxf(absf(way.y), 0.001))
			entry.way = way
		out.append(entry)
	return out
