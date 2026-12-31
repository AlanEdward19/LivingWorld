extends RefCounted
## #1374: a logo na tela de título, no lugar das letras. O rótulo continua lá (texto e tamanho), só não se desenha.

const LOGO := preload("res://icon/logo.svg")
const HEIGHT := 92.0


static func over(label: Label) -> TextureRect:
	label.self_modulate.a = 0.0
	label.custom_minimum_size.y = HEIGHT
	var logo := TextureRect.new()
	logo.name = "logo"
	logo.texture = LOGO
	logo.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	logo.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	logo.mouse_filter = Control.MOUSE_FILTER_IGNORE
	logo.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	label.add_child(logo)
	return logo
