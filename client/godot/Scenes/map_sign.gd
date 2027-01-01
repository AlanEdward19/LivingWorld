extends RefCounted
## #1447: o desenho de cada marca dos mapas: cada espécie se conhece pela forma, não só pela cor. Casinha, maleta, caneca, cama, bandeira do destino e, nos
## ofícios, a primeira letra do nome.

const COLORS := {"home": Color("7fd08a"), "work": Color("6cb6ff"), "meal": Color("ffb37a"), "bed": Color("c7b0f5"), "trade": Color("ffd27a"), "goal": Color("ff6b5e")}
const R := 8.0
const INK := Color(0.08, 0.08, 0.1)


static func draw_mark(on: CanvasItem, at: Vector2, mark: Dictionary, font: Font) -> void:
	var color: Color = COLORS[mark.kind]
	if bool(mark.get("closed", false)):
		color = color.darkened(0.45)
	on.draw_circle(at, R + 1.5, Color(0, 0, 0, 0.85), true, -1.0, true)
	if mark.kind == "trade":
		on.draw_rect(Rect2(at - Vector2(R, R) * 0.9, Vector2(R, R) * 1.8), color)
		var letter := on.tr(String(mark.name)).left(1).to_upper()
		var wide := font.get_string_size(letter, HORIZONTAL_ALIGNMENT_LEFT, -1, 13).x
		on.draw_string(font, at + Vector2(-wide / 2.0, 5), letter, HORIZONTAL_ALIGNMENT_LEFT, -1, 13, INK)
		return
	on.draw_circle(at, R, color, true, -1.0, true)
	match String(mark.kind):
		"home":
			on.draw_colored_polygon(PackedVector2Array([at + Vector2(0, -6), at + Vector2(6, 0), at + Vector2(-6, 0)]), INK)
			on.draw_rect(Rect2(at + Vector2(-4, 0), Vector2(8, 5)), INK)
		"work":
			on.draw_rect(Rect2(at + Vector2(-5, -2), Vector2(10, 6)), INK)
			on.draw_rect(Rect2(at + Vector2(-2, -5), Vector2(4, 3)), INK, false, 1.5)
		"meal":
			on.draw_rect(Rect2(at + Vector2(-4, -4), Vector2(6, 8)), INK)
			on.draw_arc(at + Vector2(2.5, 0), 2.5, -PI / 2.0, PI / 2.0, 8, INK, 1.5)
		"bed":
			on.draw_rect(Rect2(at + Vector2(-6, 0), Vector2(12, 3)), INK)
			on.draw_rect(Rect2(at + Vector2(-6, -4), Vector2(2, 8)), INK)
			on.draw_rect(Rect2(at + Vector2(-3, -3), Vector2(4, 2)), INK)
		"goal":
			on.draw_line(at + Vector2(-3, -5), at + Vector2(-3, 6), INK, 1.5)
			on.draw_colored_polygon(PackedVector2Array([at + Vector2(-3, -5), at + Vector2(5, -2), at + Vector2(-3, 1)]), INK)


static func draw_arrow(on: CanvasItem, at: Vector2, angle: float, color: Color, length: float) -> void:
	var tip := Vector2.from_angle(angle)
	var side := tip.orthogonal()
	var shape := PackedVector2Array([at + tip * length, at - tip * length * 0.7 + side * length * 0.7, at - tip * length * 0.3, at - tip * length * 0.7 - side * length * 0.7])
	on.draw_colored_polygon(shape, color)
	shape.append(shape[0])
	on.draw_polyline(shape, Color(0, 0, 0, 0.9), 1.5, true)


## O nome inteiro, ou o que couber dele com reticências.
static func fit(text: String, font: Font, width: float, font_size: int) -> String:
	if font.get_string_size(text, HORIZONTAL_ALIGNMENT_LEFT, -1, font_size).x <= width:
		return text
	while text != "" and font.get_string_size(text + "…", HORIZONTAL_ALIGNMENT_LEFT, -1, font_size).x > width:
		text = text.left(-1)
	return text.strip_edges() + "…"
