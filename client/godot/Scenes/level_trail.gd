extends Control
## #1444: os níveis do domínio como uma trilha: os já passados cheios, o de agora aceso, os que vêm apagados, e o trecho até o próximo enche com os pontos.
## Os nomes e a posição vêm do motor.

const GOLD := Color("ffd27a")
const OK := Color("8fdc9a")
const DIM := Color(1, 1, 1, 0.22)

var names: Array = []
var at := 0
var fraction := 0.0


func _init(p_names: Array, p_at: int, p_fraction: float) -> void:
	names = p_names
	at = p_at
	fraction = clampf(p_fraction, 0.0, 1.0)
	custom_minimum_size = Vector2(320, 62)
	size_flags_horizontal = Control.SIZE_EXPAND_FILL
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func _draw() -> void:
	if names.is_empty():
		return
	var font := get_theme_default_font()
	var step := size.x / names.size()
	for i in names.size() - 1:
		var from := Vector2(step * (i + 0.5) + 16.0, 20.0)
		var to := Vector2(step * (i + 1.5) - 16.0, 20.0)
		draw_line(from, to, DIM, 6.0, true)
		if i < at:
			draw_line(from, to, OK, 6.0, true)
		elif i == at and fraction > 0.0:
			draw_line(from, from.lerp(to, fraction), GOLD, 6.0, true)
	for i in names.size():
		var middle := Vector2(step * (i + 0.5), 20.0)
		var color := OK if i < at else GOLD if i == at else DIM
		draw_circle(middle, 12.0 if i == at else 9.0, color, true, -1.0, true)
		if i == at:
			draw_arc(middle, 17.0, 0.0, TAU, 40, Color(GOLD, 0.45), 2.0, true)
		if i < at:
			draw_polyline([middle + Vector2(-4, 0), middle + Vector2(-1, 3.5), middle + Vector2(4.5, -3.5)], Color(0.05, 0.1, 0.07), 2.5, true)
		var points := 16 if i == at else 14
		var name := String(names[i])
		var wide := font.get_string_size(name, HORIZONTAL_ALIGNMENT_LEFT, -1, points).x
		draw_string(font, Vector2(middle.x - wide / 2.0, 56.0), name, HORIZONTAL_ALIGNMENT_LEFT, -1, points, Color.WHITE if i == at else Color(1, 1, 1, 0.62))
