extends Control
## #1371: a folha do jornal, aberta quando o jogador o lê (`study-paper`). As fotos se mexem: cada uma é a pessoa da notícia. Fecha com Esc, com o clique ou ao andar.

const Moving := preload("res://Scenes/pictures/moving_pictures.gd")
const VERB := "study-paper"
const PAPER := Color("e9dcb9")
const INK := Color("2a1f16")
const LEAD := Vector2(300, 375)
const SMALL := Vector2(112, 140)

var _sheet: PanelContainer


## Abre sobre a tela do app; sem jornal ou sem notícia não abre nada.
static func open(host: Node, shown: Dictionary) -> Control:
	close(host)
	if String(shown.get("paper", "")) == "" or shown.get("stories", []).is_empty():
		return null
	var layer := CanvasLayer.new()
	layer.name = "NewsSheet"
	layer.layer = 40
	var made: Control = load("res://Scenes/pictures/news_sheet.gd").new()
	layer.add_child(made)
	made._fill(shown)
	host.add_child(layer)
	return made


static func close(host: Node) -> void:
	var old := host.get_node_or_null("NewsSheet")
	if old != null:
		old.name = "NewsSheetOld" # some no fim do quadro (o dono pode estar saindo da árvore agora)
		old.queue_free()


static func when(days: int) -> String:
	return "hoje" if days <= 0 else ("ontem" if days == 1 else "há %d dias" % days)


func _init() -> void:
	set_anchors_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_STOP


func _fill(shown: Dictionary) -> void:
	var middle := CenterContainer.new()
	middle.set_anchors_preset(Control.PRESET_FULL_RECT)
	middle.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(middle)
	_sheet = PanelContainer.new()
	var style := StyleBoxFlat.new()
	style.bg_color = PAPER
	style.set_content_margin_all(24)
	style.shadow_color = Color(0, 0, 0, 0.5)
	style.shadow_size = 18
	style.border_color = PAPER.darkened(0.25)
	style.set_border_width_all(1)
	_sheet.add_theme_stylebox_override("panel", style)
	_sheet.custom_minimum_size.x = 680
	_sheet.mouse_filter = Control.MOUSE_FILTER_IGNORE
	middle.add_child(_sheet)
	var page := _box(VBoxContainer.new(), _sheet, 10)
	_say(page, String(shown.paper), 40, true)
	_rule(page)
	var stories: Array = shown.stories
	var lead: Dictionary = stories[0]
	var front := _box(HBoxContainer.new(), page, 18)
	_photo(front, lead, LEAD)
	var side := _box(VBoxContainer.new(), front, 8)
	_say(side, String(lead.text), 24)
	_say(side, when(int(lead.days)), 14)
	if stories.size() > 1:
		_rule(page)
		var rest := _box(HBoxContainer.new(), page, 16)
		for i in range(1, mini(4, stories.size())):
			var one := _box(VBoxContainer.new(), rest, 6)
			_photo(one, stories[i], SMALL)
			_say(one, String(stories[i].text), 15)
			_say(one, when(int(stories[i].days)), 12)
	_rule(page)
	_say(page, "Esc ou clique para guardar", 13, true)


func _box(box: BoxContainer, parent: Control, gap: int) -> BoxContainer:
	box.add_theme_constant_override("separation", gap)
	box.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(box)
	return box


func _say(parent: Control, text: String, size: int, middle := false) -> void:
	var label := Label.new()
	label.text = text
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_color", INK)
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.custom_minimum_size.x = 120
	label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER if middle else HORIZONTAL_ALIGNMENT_LEFT
	parent.add_child(label)


func _rule(parent: Control) -> void:
	var line := ColorRect.new()
	line.color = Color(INK, 0.7)
	line.custom_minimum_size.y = 2
	line.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(line)


func _photo(parent: Control, story: Dictionary, size: Vector2) -> void:
	var photo := ColorRect.new()
	photo.custom_minimum_size = size
	photo.size_flags_horizontal = Control.SIZE_SHRINK_BEGIN
	photo.size_flags_vertical = Control.SIZE_SHRINK_BEGIN
	photo.material = Moving.material(story, false, true)
	photo.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(photo)


func _input(event: InputEvent) -> void:
	var out: bool = event is InputEventKey and event.pressed and not event.echo or event is InputEventMouseButton and event.pressed
	if not out:
		return
	if event is InputEventMouseButton or event.keycode == KEY_ESCAPE: # a tecla de andar fecha e ainda anda
		get_viewport().set_input_as_handled()
	get_parent().queue_free()
