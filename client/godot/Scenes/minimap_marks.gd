extends Control
## #1447: por cima do chão do minimapa: as marcas (sempre de pé), as setas da borda, o norte e o corpo. A lista com nome e distância é `minimap_rows.gd`.
## Cada marca é desenhada uma vez, num nó próprio; andar e girar só muda os nós de lugar.

const Sign := preload("res://Scenes/map_sign.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const MOST := 14 ## marcas no quadro: as mais perto
const APART := Sign.R * 2.4 ## mais juntas que isto, a de mais longe não se desenha
const ALWAYS := ["home", "work", "goal"]


## Um desenho que só se refaz quando `show_as` diz outra coisa.
class Picture extends Node2D:
	var what: Array = []
	var how: Callable

	func show_as(p_what: Array, p_how: Callable) -> void:
		show()
		if p_what != what:
			what = p_what
			how = p_how
			queue_redraw()

	func _draw() -> void:
		if how.is_valid():
			how.call(self)


var marks: Array = []
var map
var moved := false ## o corpo ou a câmera mudou desde o último `settle`
var _icons: Array[Picture] = []
var _arrows: Array[Picture] = []
var _north := Picture.new()
var _me := Picture.new()


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(_north)
	add_child(_me)


func show_marks(p_marks: Array, p_map) -> void:
	map = p_map
	moved = moved or p_marks != marks
	marks = p_marks


## Uma vez por quadro, com o mapa à vista.
func settle() -> void:
	if map == null or not moved:
		return
	moved = false
	var started := Time.get_ticks_usec()
	var found := layout()
	for i in found.size():
		if i == _icons.size():
			_arrows.append(Picture.new())
			_icons.append(Picture.new())
			add_child(_arrows[i])
			add_child(_icons[i])
			_me.move_to_front()
		var mark: Dictionary = found[i].mark
		_icons[i].position = found[i].at
		_icons[i].show_as([mark.kind, mark.name, mark.get("closed", false), TranslationServer.get_locale()], func(on: Picture) -> void:
			Sign.draw_mark(on, Vector2.ZERO, mark, get_theme_default_font()))
		_arrows[i].visible = found[i].has("way")
		if found[i].has("way"):
			_arrows[i].position = found[i].at + found[i].way.normalized() * (Sign.R + 1.0)
			_arrows[i].rotation = found[i].way.angle()
			_arrows[i].show_as([mark.kind], func(on: Picture) -> void: Sign.draw_arrow(on, Vector2.ZERO, 0.0, Sign.COLORS[mark.kind], 6.0))
	for i in range(found.size(), _icons.size()):
		_icons[i].hide()
		_arrows[i].hide()
	_north.position = size / 2.0 + Vector2.UP.rotated(map.view_yaw) * (size.x / 2.0 - 12.0) + Vector2(-5, 5)
	_north.show_as([TranslationServer.get_locale()], func(on: Picture) -> void:
		var font := get_theme_default_font()
		on.draw_string_outline(font, Vector2.ZERO, tr("N"), HORIZONTAL_ALIGNMENT_LEFT, -1, 13, 4, Color(0, 0, 0, 0.9))
		on.draw_string(font, Vector2.ZERO, tr("N"), HORIZONTAL_ALIGNMENT_LEFT, -1, 13, Color.WHITE))
	_me.position = size / 2.0
	_me.rotation = map.view_yaw - map.heading + PI / 2.0
	_me.show_as(["me"], func(on: Picture) -> void: Sign.draw_arrow(on, Vector2.ZERO, 0.0, Color.WHITE, 9.0))
	FrameCost.add("minimap.marks", started)


func _draw() -> void:
	draw_rect(Rect2(Vector2.ZERO, size), Color(0, 0, 0, 0.75), false, 3.0)
	draw_rect(Rect2(Vector2.ZERO, size), Color(1, 1, 1, 0.35), false, 1.0)


## Onde cada marca cai no quadro: [{at, mark, way?}] (`way`: fora dele, para lá). O que é dele sempre aparece; lugar só onde não cobre outra marca.
func layout() -> Array:
	var inner := Rect2(Vector2.ZERO, size).grow(-Sign.R - 3.0)
	var out: Array = []
	for mark in marks:
		var at: Vector2 = map.on_map(mark.at)
		var entry := {"at": at, "mark": mark}
		if not mark.kind in ALWAYS:
			if out.size() >= MOST or not inner.has_point(at) or at.distance_to(size / 2.0) < Sign.R or out.any(func(other): return other.at.distance_to(at) < APART):
				continue
		elif not inner.has_point(at):
			var way: Vector2 = at - size / 2.0
			entry.at = size / 2.0 + way * minf(inner.size.x / 2.0 / maxf(absf(way.x), 0.001), inner.size.y / 2.0 / maxf(absf(way.y), 0.001))
			entry.way = way
		out.append(entry)
	return out
