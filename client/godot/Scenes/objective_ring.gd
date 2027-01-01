extends Control
## #1444: o anel de progresso das telas de objetivos: enche conforme o que falta diminui, com um número curto no meio (ou o visto de pronto).
## Só desenha: a fração e o texto são de quem o cria.

const OK := Color("8fdc9a")

var value := 0.0
var text := ""
var color := Color("ffd27a")
var done := false


func _init(p_value: float, p_text: String, p_done := false, side := 46.0, p_color := Color("ffd27a")) -> void:
	value = clampf(p_value, 0.0, 1.0)
	text = p_text
	done = p_done
	color = OK if p_done else p_color
	custom_minimum_size = Vector2(side, side)
	size_flags_vertical = Control.SIZE_SHRINK_CENTER
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func _draw() -> void:
	var middle := size / 2.0
	var radius := minf(size.x, size.y) / 2.0 - 3.0
	draw_circle(middle, radius, Color(color, 0.22 if done else 0.08))
	draw_arc(middle, radius, 0.0, TAU, 48, Color(1, 1, 1, 0.16), 4.0, true)
	if done or value > 0.0:
		draw_arc(middle, radius, -PI / 2.0, -PI / 2.0 + TAU * (1.0 if done else value), 48, color, 4.0, true)
	if done:
		draw_polyline([middle + Vector2(-0.36, 0.02) * radius, middle + Vector2(-0.08, 0.3) * radius, middle + Vector2(0.4, -0.28) * radius], color, 3.5, true)
		return
	var font := get_theme_default_font()
	var points := int(radius * (0.78 if text.length() <= 3 else 0.62))
	var wide := font.get_string_size(text, HORIZONTAL_ALIGNMENT_LEFT, -1, points).x
	draw_string(font, middle + Vector2(-wide / 2.0, points * 0.36), text, HORIZONTAL_ALIGNMENT_LEFT, -1, points, Color.WHITE)
