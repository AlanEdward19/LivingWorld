extends RefCounted
## Tema único da interface: painéis escuros translúcidos, cantos arredondados, botões legíveis.


static func _box(color: Color, radius: int = 8, border: Color = Color(1, 1, 1, 0.08)) -> StyleBoxFlat:
	var style := StyleBoxFlat.new()
	style.bg_color = color
	style.set_corner_radius_all(radius)
	style.set_border_width_all(1)
	style.border_color = border
	style.content_margin_left = 10
	style.content_margin_right = 10
	style.content_margin_top = 6
	style.content_margin_bottom = 6
	return style


static func build() -> Theme:
	var theme := Theme.new()
	theme.default_font_size = 15
	theme.set_stylebox("panel", "PanelContainer", _box(Color(0.07, 0.09, 0.13, 0.82), 10))
	theme.set_stylebox("panel", "Panel", _box(Color(0.07, 0.09, 0.13, 0.82), 10))
	theme.set_color("font_color", "Label", Color("eef2f7"))
	theme.set_color("font_outline_color", "Label", Color(0, 0, 0, 0.5))
	theme.set_constant("outline_size", "Label", 2)
	for state in ["normal", "hover", "pressed", "disabled", "hover_pressed"]:
		var color := Color(0.18, 0.22, 0.3, 0.95)
		if state == "hover":
			color = Color(0.26, 0.32, 0.44, 1.0)
		elif state == "pressed" or state == "hover_pressed":
			color = Color(0.33, 0.5, 0.78, 1.0)
		elif state == "disabled":
			color = Color(0.14, 0.16, 0.2, 0.7)
		theme.set_stylebox(state, "Button", _box(color, 7))
	# Foco visível (teclado e controle): moldura dourada por cima do estado do botão.
	var focus := _box(Color(0, 0, 0, 0), 8, Color("ffd27a"))
	focus.draw_center = false
	focus.set_border_width_all(3)
	for type in ["Button", "LineEdit", "CheckButton", "CheckBox", "OptionButton", "HSlider", "SpinBox"]:
		theme.set_stylebox("focus", type, focus)
	theme.set_color("font_color", "Button", Color("f4f7fb"))
	theme.set_color("font_disabled_color", "Button", Color(1, 1, 1, 0.4))
	theme.set_color("font_pressed_color", "Button", Color("ffffff"))
	theme.set_stylebox("normal", "LineEdit", _box(Color(0.12, 0.15, 0.2, 0.95), 6))
	theme.set_stylebox("panel", "ItemList", _box(Color(0.1, 0.12, 0.17, 0.6), 6))
	theme.set_stylebox("selected", "ItemList", _box(Color(0.3, 0.5, 0.8, 0.9), 4))
	theme.set_stylebox("selected_focus", "ItemList", _box(Color(0.3, 0.5, 0.8, 0.9), 4))
	_popup_menu(theme)
	var track := _box(Color(0.22, 0.26, 0.34, 1.0), 4, Color(0, 0, 0, 0))
	track.content_margin_top = 3
	track.content_margin_bottom = 3
	theme.set_stylebox("slider", "HSlider", track)
	var filled := _box(Color("ffd27a"), 4, Color(0, 0, 0, 0))
	filled.content_margin_top = 3
	filled.content_margin_bottom = 3
	theme.set_stylebox("grabber_area", "HSlider", filled)
	theme.set_stylebox("grabber_area_highlight", "HSlider", filled)
	theme.set_stylebox("background", "ProgressBar", _box(Color(0.16, 0.19, 0.25, 1.0), 4, Color(0, 0, 0, 0)))
	theme.set_stylebox("fill", "ProgressBar", _box(Color("5fb36b"), 4, Color(0, 0, 0, 0)))
	_check_icons(theme)
	return theme


## #1190: as listas que abrem de um botão (o menu ☰, o "Mais" da ficha, os seletores) no mesmo cartão escuro dos painéis, com linha alta
## o bastante para o dedo e o controle, e a tecla de cada item apagada à direita.
static func _popup_menu(theme: Theme) -> void:
	theme.set_stylebox("panel", "PopupMenu", _box(Color(0.07, 0.09, 0.13, 0.97), 10, Color(1, 1, 1, 0.14)))
	var hover := _box(Color(0.24, 0.42, 0.66, 1.0), 6, Color(0, 0, 0, 0))
	theme.set_stylebox("hover", "PopupMenu", hover)
	theme.set_color("font_color", "PopupMenu", Color("eef2f7"))
	theme.set_color("font_hover_color", "PopupMenu", Color.WHITE)
	theme.set_color("font_accelerator_color", "PopupMenu", Color(1, 1, 1, 0.5))
	theme.set_color("font_disabled_color", "PopupMenu", Color(1, 1, 1, 0.35))
	theme.set_constant("v_separation", "PopupMenu", 10)
	theme.set_constant("item_start_padding", "PopupMenu", 10)
	theme.set_constant("item_end_padding", "PopupMenu", 10)


const CHECK_PX := 18 ## lado da caixa de marcar (cabe na linha do texto de 15 px)
const CHECK_EDGE := Color("c8d2e0") ## a borda da caixa vazia: >= 3:1 sobre o painel escuro (a padrão do Godot, escura, sumia nele: #646)
const CHECK_FILL := Color("ffd27a") ## a caixa marcada: o dourado do foco e das barras
const CHECK_MARK := Color("1a2030")


## #646 (AD-414): a caixa de marcar do tema. A padrão do Godot é um quadrado escuro: sobre o painel escuro do criador o "Dinheiro inicial"
## desmarcado não se via. Vazia: borda clara de 2 px; marcada: dourada com o visto escuro; desligada: as mesmas a 45%. A imagem fica na
## textura (`meta image`) para o teste medir o contraste sem placa de vídeo.
static func _check_icons(theme: Theme) -> void:
	for pair in [["unchecked", false, 1.0], ["checked", true, 1.0], ["unchecked_disabled", false, 0.45], ["checked_disabled", true, 0.45]]:
		var image := check_image(bool(pair[1]), float(pair[2]))
		var texture := DPITexture.create_from_string(check_svg(bool(pair[1]), float(pair[2]))) # #1442: vetor: a de 18 pixels borrava na tela grande
		texture.set_meta("image", image)
		theme.set_icon(String(pair[0]), "CheckBox", texture)
		theme.set_icon(String(pair[0]), "PopupMenu", texture) # #1190: a mesma caixa nas listas (a do Godot, desmarcada, some no escuro)


## O mesmo desenho de `check_image`, em vetor: o motor o refaz no tamanho real da tela.
static func check_svg(checked: bool, alpha: float) -> String:
	var fill := CHECK_FILL if checked else Color(0.1, 0.13, 0.18)
	var box := '<rect x="1" y="1" width="16" height="16" rx="2" fill="#%s" fill-opacity="%s" stroke="#%s" stroke-width="2"/>' % [fill.to_html(false),
		"1" if checked else "0.9", (CHECK_FILL if checked else CHECK_EDGE).to_html(false)]
	var mark := '<path d="M4.5 9.2 L8 12.7 L14.5 5.8" fill="none" stroke="#%s" stroke-width="2.2"/>' % CHECK_MARK.to_html(false) if checked else ""
	return '<svg xmlns="http://www.w3.org/2000/svg" width="%d" height="%d"><g opacity="%s">%s%s</g></svg>' % [CHECK_PX, CHECK_PX, String.num(alpha, 2), box, mark]


static func check_image(checked: bool, alpha: float) -> Image:
	var image := Image.create_empty(CHECK_PX, CHECK_PX, false, Image.FORMAT_RGBA8)
	image.fill(Color(0, 0, 0, 0))
	var last := CHECK_PX - 1
	for y in CHECK_PX:
		for x in CHECK_PX:
			var corner := (x == 0 or x == last) and (y == 0 or y == last) # canto arredondado: o pixel da quina fica vazio
			if corner:
				continue
			var edge := x <= 1 or y <= 1 or x >= last - 1 or y >= last - 1
			var color := CHECK_FILL if checked else (CHECK_EDGE if edge else Color(0.1, 0.13, 0.18, 0.9))
			image.set_pixel(x, y, Color(color, color.a * alpha))
	if checked: # o visto: perna curta descendo e perna longa subindo, 2 px de espessura
		for i in 5:
			_dot(image, 4 + i, 8 + i, alpha)
		for i in 8:
			_dot(image, 8 + i, 12 - i, alpha)
	return image


static func _dot(image: Image, x: int, y: int, alpha: float) -> void:
	for dy in 2:
		var at := Vector2i(x, y + dy)
		if at.x >= 0 and at.y >= 0 and at.x < image.get_width() and at.y < image.get_height():
			image.set_pixelv(at, Color(CHECK_MARK, alpha))
