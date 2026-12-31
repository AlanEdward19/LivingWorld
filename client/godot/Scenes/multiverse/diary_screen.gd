extends Control
## #1167: o diário das linhas: o que o personagem sabe delas e o que lembra de lá. Só se lê: daqui não se vai a lugar nenhum.

signal closed()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")

var calendar := {}
var traveler := ""
var way := "" ## #1463: como voltar para casa, de quem não tem mais com que
var known: Array = [] ## `GET /multiverse/known`


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_STOP
	var dim := ColorRect.new()
	dim.color = Color(0.015, 0.02, 0.05, 0.78)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(dim)
	var box := Kit.screen(self, 760)
	Kit.title("O que %s sabe das linhas do tempo" % traveler, 26, box, Kit.GOLD)
	if way != "":
		Kit.text(way, box, 17, Color.WHITE)
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.custom_minimum_size.y = minf(460.0, get_viewport_rect().size.y - 300.0)
	box.add_child(scroll)
	var pages := VBoxContainer.new()
	pages.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	pages.add_theme_constant_override("separation", 16)
	scroll.add_child(pages)
	for line in known:
		_page(line, pages)
	if known.size() == 1:
		Kit.text("%s só conhece esta." % traveler, pages, 16)
	Kit.button("Fechar (Esc)", box, func(): closed.emit()).grab_focus()
	Kit.fade_in(self)


func _page(line: Dictionary, parent: Control) -> void:
	var frame := PanelContainer.new()
	parent.add_child(frame)
	var box := VBoxContainer.new()
	frame.add_child(box)
	var marks: Array[String] = []
	if bool(line.isCurrent):
		marks.append("onde está agora")
	if bool(line.isHome):
		marks.append("de onde veio")
	Kit.text(String(line.name) + (" · " + ", ".join(marks) if not marks.is_empty() else ""), box, 20, Color.WHITE)
	for memory in line.memories:
		Kit.text("Há %s: %s" % [Words.span(int(memory.agoMs), calendar), String(memory.text)], box, 16)
	if (line.memories as Array).is_empty():
		Kit.text("Nenhuma lembrança marcante de lá.", box, 15)


func _unhandled_input(event: InputEvent) -> void:
	if not event is InputEventKey:
		return
	if event.is_action_pressed("ui_cancel"):
		closed.emit()
	get_viewport().set_input_as_handled()
