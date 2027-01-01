extends Control
## #1453: o desenho de cada preço da viagem (saúde, sono, fome, sede, energia), ao lado do número escrito.

const COLORS := {"health": Color("ff8f86"), "sleep": Color("a9b8ff"), "hunger": Color("ffc37a"), "thirst": Color("7fc8ff"), "spend": Color("ffe27a")}

var kind := ""


func _init(p_kind: String) -> void:
	kind = p_kind
	custom_minimum_size = Vector2(22, 22)
	size_flags_vertical = Control.SIZE_SHRINK_CENTER
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func _draw() -> void:
	var color: Color = COLORS.get(kind, Color.WHITE)
	match kind:
		"health":
			draw_circle(Vector2(7, 8), 4.6, color, true, -1.0, true)
			draw_circle(Vector2(15, 8), 4.6, color, true, -1.0, true)
			draw_colored_polygon(PackedVector2Array([Vector2(2.8, 10), Vector2(19.2, 10), Vector2(11, 20)]), color)
		"sleep":
			draw_circle(Vector2(11, 11), 8.0, color, true, -1.0, true)
			draw_circle(Vector2(14.5, 8.5), 6.6, Color(0.07, 0.09, 0.13), true, -1.0, true)
		"hunger":
			draw_colored_polygon(PackedVector2Array([Vector2(2, 11), Vector2(20, 11), Vector2(17, 17), Vector2(13, 19), Vector2(9, 19), Vector2(5, 17)]), color)
			draw_line(Vector2(8, 8), Vector2(8, 3), color, 1.6, true)
			draw_line(Vector2(14, 8), Vector2(14, 3), color, 1.6, true)
		"thirst":
			draw_circle(Vector2(11, 14), 5.6, color, true, -1.0, true)
			draw_colored_polygon(PackedVector2Array([Vector2(6.2, 11.4), Vector2(11, 2), Vector2(15.8, 11.4)]), color)
		"spend":
			draw_colored_polygon(PackedVector2Array([Vector2(13, 1), Vector2(4, 12), Vector2(10, 12)]), color)
			draw_colored_polygon(PackedVector2Array([Vector2(9, 21), Vector2(18, 9.5), Vector2(11.5, 9.5)]), color)
		_:
			draw_circle(Vector2(11, 11), 5.0, color, true, -1.0, true)
