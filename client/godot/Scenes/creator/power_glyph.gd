extends Control
## #1440: o desenho de um poder (`power_icons.gd`) como peça de tela.

const Icons := preload("res://Scenes/power/power_icons.gd")

var kind := ""
var colors: Array = [Color("ffb13b"), Color("ff5a1f"), Color("fff3cf")]


static func make(p_kind: String, side: float, tint: Variant = null) -> Control:
	var glyph := new()
	glyph.kind = p_kind
	glyph.custom_minimum_size = Vector2(side, side)
	glyph.mouse_filter = Control.MOUSE_FILTER_IGNORE
	if tint is Array and tint.size() == 3:
		glyph.colors = tint.map(func(c): return Color(String(c)))
	return glyph


## Uma bolinha com as três cores de uma matéria, para o botão dela.
static func dot(tint: Array) -> Texture2D:
	var ramp := Gradient.new()
	ramp.offsets = PackedFloat32Array([0.0, 0.45, 0.88, 1.0])
	ramp.colors = PackedColorArray([Color(String(tint[mini(2, tint.size() - 1)])), Color(String(tint[0])), Color(String(tint[mini(1, tint.size() - 1)])), Color(0, 0, 0, 0)])
	var out := GradientTexture2D.new()
	out.gradient = ramp
	out.fill = GradientTexture2D.FILL_RADIAL
	out.fill_from = Vector2(0.5, 0.5)
	out.fill_to = Vector2(1.0, 0.5)
	out.width = 26
	out.height = 26
	return out


func _draw() -> void:
	Icons.draw(self, kind, size * 0.5, minf(size.x, size.y) * 0.3, colors, 1.0)
