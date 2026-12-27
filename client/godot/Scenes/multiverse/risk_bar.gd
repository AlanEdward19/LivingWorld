extends VBoxContainer
## #695: as quatro chances da passagem numa barra só, com o número escrito embaixo (a cor nunca fala sozinha).

const Words := preload("res://Scenes/multiverse/multiverse_text.gd")

var chances: Array = [] ## [texto, cor, parte 0..1]


## De novo com as mesmas chances não refaz nada.
func show_chances(passage: Dictionary) -> void:
	var now := Words.OUTCOMES.map(func(o): return [o[1], o[2], float(passage[o[0]])])
	if now == chances:
		return
	chances = now
	for child in get_children():
		remove_child(child)
		child.queue_free()
	add_theme_constant_override("separation", 6)
	var bar := Control.new()
	bar.custom_minimum_size.y = 18
	bar.draw.connect(func():
		var x := 0.0
		for chance in chances:
			var width: float = chance[2] * bar.size.x
			if width > 0.0:
				bar.draw_rect(Rect2(x, 0, maxf(width - 2.0, 1.0), 18), chance[1])
			x += width)
	add_child(bar)
	var legend := HFlowContainer.new()
	legend.add_theme_constant_override("h_separation", 18)
	add_child(legend)
	for chance in chances:
		var label := Label.new()
		label.text = "%s %d%%" % [chance[0], roundi(chance[2] * 100.0)]
		label.add_theme_font_size_override("font_size", 15)
		label.add_theme_color_override("font_color", chance[1])
		legend.add_child(label)
