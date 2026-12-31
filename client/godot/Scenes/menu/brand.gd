extends RefCounted
## #1374: a logo na tela de título, no lugar das letras. O rótulo continua lá (texto e tamanho), só não se desenha.

const LOGO := "res://icon/logo.svg"
const SHARP := 3.0 ## o desenho tem 442 de largura: três vezes isso fica nítido em 4K
const HEIGHT := 92.0

static var _drawn: WeakRef ## o título e a introdução usam a mesma, desenhada uma vez


## Lida do arquivo, sem importação (`importer="keep"`): o título abre também numa cópia recém-baixada, que nunca passou pelo editor.
static func texture() -> Texture2D:
	var ready: Texture2D = _drawn.get_ref() if _drawn != null else null
	if ready != null:
		return ready
	var image := Image.new()
	if image.load_svg_from_string(FileAccess.get_file_as_string(LOGO), SHARP) != OK:
		return null
	image.fix_alpha_edges()
	ready = ImageTexture.create_from_image(image)
	_drawn = weakref(ready)
	return ready


static func over(label: Label) -> TextureRect:
	label.self_modulate.a = 0.0
	label.custom_minimum_size.y = HEIGHT
	var logo := TextureRect.new()
	logo.name = "logo"
	logo.texture = texture()
	logo.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	logo.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	logo.mouse_filter = Control.MOUSE_FILTER_IGNORE
	logo.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	label.add_child(logo)
	return logo
