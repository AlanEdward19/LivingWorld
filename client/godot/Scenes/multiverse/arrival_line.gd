extends CanvasLayer
## #1453: a chegada dita sem janela: que dia é, o que mudou e como se volta, por cima do lugar, e some sozinha. Não prende o jogo nem o mouse.

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const IN_S := 0.8
const STAY_S := 7.0
const OUT_S := 1.4
const HIGH := 0.17 ## a que altura da tela

var box: VBoxContainer
var _age := 0.0


func _init(title: String, change: String, back: String) -> void:
	name = "ArrivalLine"
	layer = 38
	box = VBoxContainer.new()
	box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.anchor_left = 0.12
	box.anchor_right = 0.88
	box.anchor_top = HIGH
	box.anchor_bottom = HIGH
	box.add_theme_constant_override("separation", 6)
	box.modulate.a = 0.0
	add_child(box)
	for line in [[title, 34, Color.WHITE], [change, 19, Color(1, 1, 1, 0.92)], [back, 17, Kit.GOLD]]:
		if line[0] == "":
			continue
		var label := Kit.title(line[0], line[1], box, line[2])
		label.mouse_filter = Control.MOUSE_FILTER_IGNORE
		label.add_theme_color_override("font_outline_color", Color(0.01, 0.015, 0.04, 0.8))
		label.add_theme_constant_override("outline_size", 8)


func _process(delta: float) -> void:
	_age += delta
	box.modulate.a = clampf(_age / IN_S, 0.0, 1.0) * clampf((IN_S + STAY_S + OUT_S - _age) / OUT_S, 0.0, 1.0)
	if _age > IN_S + STAY_S + OUT_S:
		queue_free()
